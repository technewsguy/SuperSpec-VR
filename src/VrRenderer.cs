// Renders each eye with its own camera into a texture and hands the frames to SteamVR directly (the approach that
// worked for NSLT-VR and Rolling Quest VR). Unity has no VR support compiled into this game, so the mod drives SteamVR:
//   onBeforeRender (main thread): latest head pose -> place the eye cameras
//   URP renders the eye cameras into their textures along with everything else
//   end of frame: Submit both textures + WaitGetPoses on Unity's render thread (GL.IssuePluginEvent)
//
// Views:
//   Race, chase (default) -> you ride with the game's own camera (Cinemachine), scaled by ChaseScale, in stereo.
//   Race, table (F9)      -> the whole track is a model on a table in front of you (bounds from the minimap camera).
//                            Right stick turns / resizes it.
//   Menus                 -> you stand where the game's camera is (MenuScale), with the menus on a floating screen.
using System;
using System.Collections;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx.Unity.IL2CPP.Utils.Collections;
using Il2CppInterop.Runtime;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.Rendering.Universal;
using Valve.VR;

namespace SuperSpecVR
{
    public class VrRenderer : MonoBehaviour
    {
        public VrRenderer(IntPtr ptr) : base(ptr) { }

        private delegate void RenderEventFn(int eventId);
        private static readonly RenderEventFn s_fn = OnRenderEvent;
        private static readonly IntPtr s_fnPtr = Marshal.GetFunctionPointerForDelegate(s_fn);
        private static readonly IntPtr[] s_tex = new IntPtr[2];
        private static VRTextureBounds_t s_bounds;
        private static volatile bool s_quitting;
        internal static int s_bodyCheck;
        private static int s_submits, s_submitErrors;
        private static EVRCompositorError s_lastErr;
        private static readonly TrackedDevicePose_t[] s_poseBuf = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        private static readonly TrackedDevicePose_t[] s_gameBuf = new TrackedDevicePose_t[0];

        private readonly TrackedDevicePose_t[] _render = new TrackedDevicePose_t[OpenVR.k_unMaxTrackedDeviceCount];
        private readonly TrackedDevicePose_t[] _game = new TrackedDevicePose_t[0];
        private readonly Camera[] _eyes = new Camera[2];
        private readonly Camera[] _uiEyes = new Camera[2];
        private readonly RenderTexture[] _rt = new RenderTexture[2];
        private readonly Vector3[] _eyePos = new Vector3[2];
        private readonly float[][] _tan = new float[2][];
        private GameObject _root;
        private UiPanel _ui;
        private Camera _game3d;
        private bool _ok, _initTried, _hookedBeforeRender, _inputWarned, _uiInEye;
        private float _nextLog = 10f, _nextScan, _nextBounds;
        private int _frames;

        // ---- Race track ----
        private Bounds _track;
        private bool _hasTrack;
        private string _trackScene;
        private float _shadowDistance = -1f;
        private int _shadowCascades = 1;
        private bool _inChase;

        private void Start()
        {
            try
            {
                Application.add_onBeforeRender(DelegateSupport.ConvertDelegate<UnityAction>(new Action(BeforeRender)));
                _hookedBeforeRender = true;
                Plugin.L.LogInfo("Hooked Application.onBeforeRender");
            }
            catch (Exception e) { Plugin.L.LogWarning("onBeforeRender unavailable (" + e.Message + "); updating in LateUpdate instead"); }
            HookCinemachine();
            try { this.StartCoroutine(EndOfFrameLoop().WrapToIl2Cpp()); }
            catch (Exception e) { Plugin.L.LogError("End-of-frame coroutine failed: " + e); }
        }

        private void LateUpdate()
        {
            if (!_hookedBeforeRender) BeforeRender();
        }

        // Cinemachine moves the game camera in its own LateUpdate, which may run after ours. Placing the eyes again
        // right after it has moved the camera keeps the chase view from lagging a frame behind (judder).
        private bool _cmHooked;
        private void HookCinemachine()
        {
            try
            {
                var ev = Cinemachine.CinemachineCore.CameraUpdatedEvent;
                ev.AddListener(DelegateSupport.ConvertDelegate<UnityAction<Cinemachine.CinemachineBrain>>(
                    new Action<Cinemachine.CinemachineBrain>(b => { if (_ok && !s_quitting && b != null && b.OutputCamera == _game3d) BeforeRender(); })));
                _cmHooked = true;
                Plugin.L.LogInfo("Hooked Cinemachine camera updates.");
            }
            catch (Exception e) { Plugin.L.LogWarning("Cinemachine hook unavailable (" + e.Message + "); the chase view may lag a frame."); }
        }

        private void InitVR()
        {
            _initTried = true;
            var err = EVRInitError.None;
            OpenVR.Init(ref err, EVRApplicationType.VRApplication_Scene);
            if (err != EVRInitError.None) { Plugin.L.LogError("OpenVR.Init failed: " + err); return; }
            OpenVR.Compositor.SetTrackingSpace(ETrackingUniverseOrigin.TrackingUniverseSeated);
            uint w = 0, h = 0;
            OpenVR.System.GetRecommendedRenderTargetSize(ref w, ref h);
            float rs = Mathf.Clamp(Plugin.RenderScale.Value, 0.3f, 2f);
            w = (uint)(w * rs); h = (uint)(h * rs);

            _root = new GameObject("SSVR_Root");
            DontDestroyOnLoad(_root);
            _ui = new UiPanel(_root.transform);
            for (int i = 0; i < 2; i++)
            {
                var eye = i == 0 ? EVREye.Eye_Left : EVREye.Eye_Right;
                _rt[i] = new RenderTexture((int)w, (int)h, 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                _rt[i].name = "SSVR_" + eye;
                _rt[i].Create();
                s_tex[i] = _rt[i].GetNativeTexturePtr();

                var go = new GameObject("SSVR_" + eye);
                go.transform.SetParent(_root.transform, false);
                var c = go.AddComponent<Camera>();
                c.targetTexture = _rt[i];
                c.stereoTargetEye = StereoTargetEyeMask.None;
                c.nearClipPlane = 0.02f;
                c.depth = 50 + i;
                c.useOcclusionCulling = false;   // the eyes sit far outside the area the game baked occlusion data for
                _eyes[i] = c;

                var ugo = new GameObject("SSVR_UI_" + eye);
                ugo.transform.SetParent(go.transform, false);
                var uc = ugo.AddComponent<Camera>();
                uc.targetTexture = _rt[i];
                uc.stereoTargetEye = StereoTargetEyeMask.None;
                uc.clearFlags = CameraClearFlags.Depth;
                uc.cullingMask = 1 << UiPanel.PanelLayer;
                uc.nearClipPlane = 0.02f;
                uc.farClipPlane = 100f;
                uc.depth = 60 + i;
                uc.allowHDR = false;
                _uiEyes[i] = uc;
                // URP: a second Base camera on the same texture clears it (even with "depth only"), wiping the world.
                // Draw the screen as an Overlay camera stacked on the eye camera instead.
                try
                {
                    var ud = uc.GetUniversalAdditionalCameraData();
                    ud.renderType = CameraRenderType.Overlay;
                    ud.renderPostProcessing = false;
                    c.GetUniversalAdditionalCameraData().cameraStack.Add(uc);
                }
                catch (Exception e)
                {
                    // Fallback: the eye camera draws the screen itself (it is always on top: ZTest Always, queue 4001).
                    Plugin.L.LogWarning("Overlay camera unavailable (" + e.Message + "); the eye cameras draw the screen.");
                    uc.enabled = false;
                    _uiInEye = true;
                }

                float l = 0, r = 0, t = 0, b = 0;
                OpenVR.System.GetProjectionRaw(eye, ref l, ref r, ref t, ref b);
                _tan[i] = new[] { l, r, t, b };
                var m = OpenVR.System.GetEyeToHeadTransform(eye);
                _eyePos[i] = new Vector3(m.m3, m.m7, -m.m11);
            }
            // Unity renders into textures bottom-up on D3D11; SteamVR reads them top-down.
            s_bounds = new VRTextureBounds_t { uMin = 0f, uMax = 1f, vMin = 1f, vMax = 0f };
            _ok = true;
            Plugin.L.LogInfo(string.Format("VR ready: {0}x{1} per eye, ipd {2:0.000} m", w, h, _eyePos[1].x - _eyePos[0].x));
            VrGamepad.Init(Path.Combine(Path.GetDirectoryName(typeof(Plugin).Assembly.Location), "input", "actions.json"));
        }

        // The camera that draws the world on the desktop: of the enabled on-screen cameras, the one drawing the most
        // layers (the game stacks a UI-only camera and a "BaseCamera" for the world; the minimap draws into a texture).
        private string _ccLogged;
        private Camera FindGameCamera()
        {
            Camera best = null;
            int bestBits = -1;
            foreach (var c in Camera.allCameras)
            {
                if (c == null || c.name.StartsWith("SSVR_") || c.targetTexture != null || !c.isActiveAndEnabled) continue;
                int bits = 0;
                for (uint m = (uint)MaskOf(c); m != 0; m &= m - 1) bits++;
                if (bits > bestBits || (bits == bestBits && c.depth > best.depth)) { best = c; bestBits = bits; }
            }
            try
            {
                foreach (var o in FindObjectsOfType(Il2CppType.Of<CameraController>()))
                {
                    var cc = o.TryCast<CameraController>();
                    string n = cc != null && cc._camera != null ? cc._camera.name : "-";
                    if (n != _ccLogged) { _ccLogged = n; Plugin.L.LogInfo("CameraController camera: '" + n + "'"); }
                    break;
                }
            }
            catch (Exception) { }
            return best;
        }

        // The track's extent, from the game's minimap camera (it frames exactly the track).
        private void UpdateTrackBounds()
        {
            string scene = UnityEngine.SceneManagement.SceneManager.GetActiveScene().name;
            bool found = false;
            Bounds b = default;
            try
            {
                foreach (var o in FindObjectsOfType(Il2CppType.Of<MiniMapCamera>()))
                {
                    var mm = o.TryCast<MiniMapCamera>();
                    if (mm == null || !mm.isActiveAndEnabled) continue;
                    b = mm.GetBounds();
                    found = b.size.sqrMagnitude > 1f;
                    if (found) break;
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("Minimap bounds: " + e.Message); }
            if (!found) { if (_hasTrack) Plugin.L.LogInfo("Track gone: menu view."); _hasTrack = false; _trackScene = null; return; }
            bool changed = !_hasTrack || scene != _trackScene || (b.center - _track.center).magnitude > 0.05f * _track.size.magnitude
                           || Mathf.Abs(b.size.magnitude - _track.size.magnitude) > 0.05f * _track.size.magnitude;
            if (!changed) return;
            _track = b; _hasTrack = true; _trackScene = scene;
            try { int t = UrpTweaks.TrimCasters(Plugin.ChaseShadowMinSize.Value); if (t > 0) Plugin.L.LogInfo("Stopped " + t + " small objects casting shadows."); }
            catch (Exception e) { Plugin.L.LogWarning("Trimming shadow casters: " + e.Message); }
            Plugin.L.LogInfo("Track in '" + scene + "': center " + b.center + " size " + b.size + "");
        }

        // ---- Behind-the-car camera ----
        private SuperSpecVehicle _car;
        private Transform _carTr;
        private Rigidbody _carRb;
        private float _nextCarScan, _chaseYaw, _chaseY;
        private int _chaseFrame = -1;
        private bool _chaseReset = true, _camAdjusted;
        private string _stickFrom;

        private static int View => Mathf.Clamp(Plugin.CameraView.Value, 0, 2);
        private static readonly string[] ViewNames = { "far chase", "near chase", "windscreen" };

        private void CycleCameraView()
        {
            Plugin.CameraView.Value = (View + 1) % 3;
            Plugin.L.LogInfo("Camera view: " + ViewNames[View]);
            // In the driver's seat a few centimeters matter: start it from where your head is now.
            if (View == 2 && OpenVR.Chaperone != null) Recenter();
        }

        private void Recenter()
        {
            OpenVR.Chaperone.ResetZeroPose(ETrackingUniverseOrigin.TrackingUniverseSeated);
            _ui?.Recenter();
            Plugin.L.LogInfo("Recentered.");
        }

        // A button pressed this frame on any gamepad (PS4/Xbox pads, the VR controllers' virtual pad).
        private static bool PadButton(Func<UnityEngine.InputSystem.Gamepad, UnityEngine.InputSystem.Controls.ButtonControl> b)
        {
            try { foreach (var pad in UnityEngine.InputSystem.Gamepad.all) if (b(pad).wasPressedThisFrame) return true; }
            catch (Exception) { }
            return false;
        }

        // Y / Triangle on any pad (the VR controllers' left lower button is mapped to it) or the keyboard key.
        private bool CameraButtonPressed()
        {
            if (KeyDown(Plugin.KeyCamera.Value)) return true;
            return PadButton(p => p.buttonNorth);
        }

        // The cartoon outline is a slightly bigger black shell drawn around each car body (MK Toon "+ Outline" shaders).
        // From the bumper camera, inside the car, that shell hides everything, so the player's car loses it there.
        private readonly System.Collections.Generic.List<Material> _carOutlineMats = new System.Collections.Generic.List<Material>();
        private readonly System.Collections.Generic.List<Material> _carWindowMats = new System.Collections.Generic.List<Material>();
        private static readonly string[] s_drawPasses = { "UniversalForwardOnly", "UniversalForward", "SRPDefaultUnlit", "DepthOnly", "DepthNormals", "MKToonOutline" };
        private string _outlineLightMode;
        private bool _carOutlineOn = true;

        private void SetupCarOutline(SuperSpecVehicle v)
        {
            _carOutlineMats.Clear(); _carWindowMats.Clear(); _carOutlineOn = true;
            foreach (var r in v.GetComponentsInChildren<Renderer>())
            {
                bool has = false;
                foreach (var m in r.sharedMaterials) if (m != null && m.shader != null && m.shader.name.Contains("Outline")) has = true;
                if (!has) continue;
                var mf = r.GetComponent<MeshFilter>();
                bool isBody = mf != null && mf.sharedMesh != null && mf.sharedMesh.subMeshCount >= 3;   // the body has paint + textured layers; wheels have 2
                foreach (var m in r.materials)   // per-car copies: the other cars keep their outlines
                {
                    // The body's textured layer draws the opaque grey windows (plus seats, sun strip, decals).
                    if (m != null && m.mainTexture != null && isBody) _carWindowMats.Add(m);
                    if (m == null || m.shader == null || !m.shader.name.Contains("Outline")) continue;
                    _carOutlineMats.Add(m);
                    if (_outlineLightMode == null)
                    {
                        var lightMode = new UnityEngine.Rendering.ShaderTagId("LightMode");
                        for (int i = 0; i < m.passCount; i++)
                        {
                            string tag = m.shader.FindPassTagValue(i, lightMode).name;
                            Plugin.L.LogInfo("  outline shader pass " + i + " '" + m.GetPassName(i) + "' LightMode '" + tag + "'");
                            if (m.GetPassName(i).IndexOf("outline", StringComparison.OrdinalIgnoreCase) >= 0 && !string.IsNullOrEmpty(tag)) _outlineLightMode = tag;
                        }
                    }
                }
            }
            BuildCockpit(v);
            Plugin.L.LogInfo("Player car: " + _carOutlineMats.Count + " outlined materials, outline pass '" + _outlineLightMode + "', " + _carWindowMats.Count + " window/interior materials.");
        }

        private Cockpit _cockpit;
        private const float CockpitEyeHeight = 0.69f, CockpitEyeForward = -0.04f;
        private static readonly Vector3 BodyRest = new Vector3(0f, 0.03f, 0f);   // the body's average offset when the game isn't shaking it   // where the cockpit expects the driver's eyes (car space)
        private float _maxSpeed = 1f, _minRpm, _maxRpm = 1f;

        // Template: the body's main paint material (outlined toon shader, no texture); its colour accents the cockpit.
        private void BuildCockpit(SuperSpecVehicle v)
        {
            _cockpit = null;
            try
            {
                Material template = null; int layer = _carTr.gameObject.layer;
                Bounds body = new Bounds(new Vector3(0f, 0.25f, 0f), new Vector3(1.64f, 1.3f, 2.73f));
                foreach (var r in v.GetComponentsInChildren<MeshRenderer>())
                {
                    var mf = r.GetComponent<MeshFilter>();
                    if (mf == null || mf.sharedMesh == null || mf.sharedMesh.subMeshCount < 3) continue;   // the body
                    foreach (var m in r.sharedMaterials)
                        if (m != null && m.mainTexture == null && m.shader != null && m.shader.name.Contains("Outline")) { template = m; break; }
                    layer = r.gameObject.layer;
                    // The body's extent in the car's space, unrotated (mesh bounds through the body transform's rest pose).
                    // Measured in the body's rest pose: the game animates the body (shake, squat, settling on the grid), and a
                    // snapshot of that would move the cage up or down from race to race.
                    var mb = mf.sharedMesh.bounds;
                    var bt = v._bodyTr;
                    Vector3 c;
                    if (bt != null && bt.parent != null)
                    {
                        Vector3 inBody = bt.InverseTransformPoint(r.transform.TransformPoint(mb.center));
                        c = _carTr.InverseTransformPoint(bt.parent.TransformPoint(BodyRest + inBody));
                    }
                    else c = _carTr.InverseTransformPoint(r.transform.TransformPoint(mb.center));
                    body = new Bounds(c, Vector3.Scale(mb.size, r.transform.lossyScale));
                    break;
                }
                if (template == null) { Plugin.L.LogWarning("Cockpit: no body material found."); return; }

                Color bodyColor = template.HasProperty("_AlbedoColor") ? template.GetColor("_AlbedoColor") : Color.red;
                _cockpit = new Cockpit(_carTr, template, bodyColor, layer, body);
                _cockpit.SetActive(false);
                var perf = v.vehiclePerformanceData;
                if (perf != null) { _maxSpeed = Mathf.Max(1f, perf.maxSpeed); _minRpm = perf.minRpm; _maxRpm = Mathf.Max(_minRpm + 1f, perf.maxRpm); }
                Plugin.L.LogInfo("Cockpit built (paint '" + template.name + "', max speed " + _maxSpeed + ", rpm " + _minRpm + "-" + _maxRpm + ").");
            }
            catch (Exception e) { Plugin.L.LogWarning("Cockpit: " + e); }
        }

        private int _cockpitFrame = -10;
        private bool _hudRestored = true;

        // Outside the cockpit (other views, menus after quitting a race, no car), the floating screen shows the whole
        // HUD again and the minimap comes back.
        private void RestoreHudIfIdle()
        {
            if (Time.frameCount - _cockpitFrame <= 1 || _hudRestored || _ui == null) return;
            _ui.CockpitMiniMap(false, out _);
            _ui.CockpitParts(false, out _, out _, out _, out _);
            _hudRestored = true;
        }

        private void UpdateCockpit(bool show)
        {
            _cockpitFrame = Time.frameCount;
            _hudRestored = !show;
            if (_ui != null)
            {
                // The minimap and standings live on the dashboard in the cockpit (back on the floating screen otherwise).
                var map = _ui.CockpitMiniMap(show && _cockpit != null, out Rect mapUv);
                _ui.CockpitParts(show && _cockpit != null, out Rect standUv, out Rect infoUv, out Rect statusUv, out Rect countUv);
                if (show && _cockpit != null)
                {
                    _cockpit.SetGps(map, mapUv);
                    _cockpit.SetStandings(_ui.Texture, standUv);
                    _cockpit.SetInfo(_ui.Texture, infoUv);
                    _cockpit.SetNotices(_ui.Texture, statusUv);
                    _cockpit.SetCountdown(_ui.Texture, countUv);
                }
            }
            if (_cockpit == null) return;
            try
            {
                if (_cockpit.Root == null) { _cockpit = null; return; }
                _cockpit.SetActive(show);
                if (!show || _car == null) return;
                float speed = Mathf.Abs(_car.CurrentSpeed) / _maxSpeed;
                float rpm = (_car._currentRpm - _minRpm) / (_maxRpm - _minRpm);
                // The cockpit is fixed to the car (built around a standard driver's eye point), so moving your seat with
                // the right stick moves you relative to the dashboard instead of dragging it along.
                _cockpit.Update(new Vector3(_cockpit.SeatX, CockpitEyeHeight, CockpitEyeForward), _car._steerInput, speed, rpm);
                // Mirror cameras draw what the eyes draw (same renderer and layers), without shadows or effects.
                foreach (var mc in _cockpit.MirrorCams)
                {
                    if (mc == null || _game3d == null) continue;
                    if (!Plugin.Mirrors.Value) { mc.enabled = false; continue; }
                    mc.cullingMask = MaskOf(_game3d) & ~(1 << UiPanel.PanelLayer);
                    mc.clearFlags = _game3d.clearFlags == CameraClearFlags.Skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                    mc.backgroundColor = _game3d.backgroundColor;
                    CopyPostProcessing(_game3d, mc);
                    var d = mc.GetUniversalAdditionalCameraData();
                    if (d != null)
                    {
                        if (d.renderShadows) d.renderShadows = false;
                        if (d.renderPostProcessing) d.renderPostProcessing = false;
                        d.requiresDepthOption = CameraOverrideOption.Off;
                        d.requiresColorOption = CameraOverrideOption.Off;
                    }
                }
                SteadyBody();
            }
            catch (Exception e) { Plugin.L.LogWarning("Cockpit update: " + e.Message); _cockpit = null; }
        }

        // The game shakes and rocks the visible body (engine vibration, squat, roll) relative to the physics object the
        // driver's camera and cockpit ride on. From inside that makes the shell jitter around you: hold it level at a
        // smoothed height instead. Runs after the game's own update each frame, so the chase views keep the animation.
        private float _bodyY = float.NaN;
        private void SteadyBody()
        {
            var bt = _car._bodyTr;
            if (bt == null || bt.parent == null) return;
            float k = Mathf.Clamp01(Plugin.CockpitShake.Value);
            Vector3 p = bt.localPosition;
            Quaternion r = bt.localRotation;
            if (float.IsNaN(_bodyY)) _bodyY = p.y;
            _bodyY += (p.y - _bodyY) * (1f - Mathf.Exp(-1.5f * Time.deltaTime));
            Vector3 rest = new Vector3(p.x, _bodyY, p.z);
            Vector3 pos = rest + (p - rest) * k;
            Quaternion rot = Quaternion.Slerp(Quaternion.identity, r, k);
            bt.localPosition = pos;
            bt.localRotation = rot;
            // The cockpit is part of the car's interior: it shakes with the body (your view doesn't).
            if (_cockpit == null) return;
            var parent = bt.parent;
            var root = _cockpit.Root.transform;
            Vector3 inParent = parent.InverseTransformPoint(root.position);
            root.position = parent.TransformPoint(rot * (inParent - rest) + pos);
            root.rotation = parent.rotation * rot * Quaternion.Inverse(parent.rotation) * root.rotation;
        }

        private void SetCarOutline(bool on)
        {
            if (on == _carOutlineOn || _outlineLightMode == null) return;
            _carOutlineOn = on;
            foreach (var m in _carOutlineMats)
            {
                if (m == null) continue;
                m.SetShaderPassEnabled(_outlineLightMode, on);
                // Inside the car you look at the body from behind: draw both sides so doors, pillars and roof are there.
                if (m.HasProperty("_RenderFace")) m.SetFloat("_RenderFace", on ? 2f : 0f);   // 2 = cull back faces, 0 = two-sided
            }
            // Windscreen view: the solid windows go (so you can look out of the side windows); the shadow stays.
            foreach (var m in _carWindowMats)
                if (m != null) foreach (var pass in s_drawPasses) m.SetShaderPassEnabled(pass, on);
        }

        // The player's car: the vehicle no AI drives (single player).
        private bool PlayerCar()
        {
            try { if (_car != null && _carTr != null && _carTr.gameObject.activeInHierarchy) return true; }
            catch (Exception) { }
            _car = null; _carTr = null; _carRb = null;
            if (Time.realtimeSinceStartup < _nextCarScan) return false;
            _nextCarScan = Time.realtimeSinceStartup + 1f;
            try
            {
                foreach (var o in FindObjectsOfType(Il2CppType.Of<SuperSpecVehicle>()))
                {
                    var v = o.TryCast<SuperSpecVehicle>();
                    if (v == null || v._isAI || !v.isActiveAndEnabled) continue;
                    _car = v; _carTr = v._tr != null ? v._tr : v.transform; _carRb = v._rb;
                    _chaseReset = true;
                    Plugin.L.LogInfo("Player car: '" + v.name + "' at " + _carTr.position + (_carRb != null ? " interpolation " + _carRb.interpolation : ""));
                    try
                    {
                        SetupCarOutline(v);
                        if (View == 2 && OpenVR.Chaperone != null) Recenter();   // race starts in the driver's seat
                    }
                    catch (Exception e) { Plugin.L.LogWarning("Car outline: " + e.Message); }
                    return true;
                }
            }
            catch (Exception e) { Plugin.L.LogWarning("Player car: " + e.Message); }
            return false;
        }

        // A level camera behind the car and above it that swings round after the car's heading (smoothed, so slides
        // and wobbles don't whip the world around you). ChasePitch tips it down towards the car.
        private void BehindCar(out Vector3 pos, out Quaternion rot)
        {
            Vector3 car = _carTr.position;
            Vector3 fwd = _carTr.forward; fwd.y = 0f;
            float yaw = fwd.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(fwd).eulerAngles.y : _chaseYaw;
            if (_chaseFrame != Time.frameCount)   // BeforeRender can run twice a frame: smooth once
            {
                float dt = _chaseFrame < 0 ? 0f : Time.deltaTime;
                _chaseFrame = Time.frameCount;
                if (_chaseReset) { _chaseYaw = yaw; _chaseY = car.y; _chaseReset = false; }
                float k = 1f - Mathf.Exp(-Mathf.Max(0.1f, Plugin.ChaseTurnSpeed.Value) * dt);
                _chaseYaw += Mathf.DeltaAngle(_chaseYaw, yaw) * k;
                _chaseY += (car.y - _chaseY) * (1f - Mathf.Exp(-6f * dt));   // soak up bumps
            }
            SetCarOutline(View != 2);
            UpdateCockpit(View == 2);
            if (View == 2)
            {
                // Bumper/hood: rides with the car, no lag; the horizon stays level (car pitch/roll would rock the world).
                Quaternion carYaw = Quaternion.Euler(0f, yaw, 0f);
                rot = carYaw;
                pos = _carTr.TransformPoint(new Vector3(Plugin.HoodSide.Value, Plugin.HoodHeight.Value, Plugin.HoodForward.Value));
                _chaseYaw = yaw;   // so switching back to a chase view starts behind the car
                return;
            }
            Quaternion yawRot = Quaternion.Euler(0f, _chaseYaw, 0f);
            rot = yawRot * Quaternion.Euler(Plugin.ChasePitch.Value, 0f, 0f);
            float dist = View == 1 ? Plugin.NearDistance.Value : Plugin.ChaseDistance.Value;
            float high = View == 1 ? Plugin.NearHeight.Value : Plugin.ChaseHeight.Value;
            pos = new Vector3(car.x, _chaseY, car.z) - yawRot * Vector3.forward * dist + Vector3.up * high;
        }

        // URP fades shadows out beyond a distance in world units; from above the table the track is far away in game units.
        private void KeepShadows(float needed, float cap = 0f)
        {
            try
            {
                var asset = UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline?.TryCast<UniversalRenderPipelineAsset>();
                if (asset == null) return;
                if (_shadowDistance < 0f)
                {
                    _shadowDistance = asset.shadowDistance; _shadowCascades = asset.shadowCascadeCount;
                    Plugin.L.LogInfo("Game shadows: distance " + _shadowDistance + ", cascades " + _shadowCascades);
                }
                float want = Mathf.Max(_shadowDistance, needed);
                int cascades = _shadowCascades;
                if (cap > 0f) { want = Mathf.Min(want, cap); cascades = Mathf.Clamp(Plugin.ChaseShadowCascades.Value, 1, _shadowCascades); }
                if (Mathf.Abs(asset.shadowDistance - want) > 1f) asset.shadowDistance = want;
                if (asset.shadowCascadeCount != cascades) asset.shadowCascadeCount = cascades;
            }
            catch (Exception e) { if (_shadowDistance != -2f) { _shadowDistance = -2f; Plugin.L.LogWarning("Shadow distance: " + e.Message); } }
        }

        private void CameraControls()
        {
            if (!_hasTrack) return;
            {
                // Chase view: right stick up/down = camera closer/farther, left/right = lower/higher.
                Vector2 r = Vector2.zero;
                try { foreach (var pad in UnityEngine.InputSystem.Gamepad.all) { Vector2 v = pad.rightStick.ReadValue(); if (v.sqrMagnitude > r.sqrMagnitude) { r = v; _stickFrom = pad.displayName; } } } catch (Exception) { }
                float t = Time.unscaledDeltaTime;
                bool moved = false;
                if (View == 2) return;   // the driver's seat is fixed: no stick adjustment (R3 recenters)
                if (Plugin.ChaseGameCamera.Value)
                {
                    if (Mathf.Abs(r.y) > 0.25f) { Plugin.ChaseScale.Value = Mathf.Clamp(Plugin.ChaseScale.Value * Mathf.Exp(r.y * 0.8f * t), 0.5f, 30f); moved = true; }
                }
                else
                {
                    if (Mathf.Abs(r.y) > 0.25f)
                    {
                        if (View == 2) Plugin.HoodForward.Value = Mathf.Clamp(Plugin.HoodForward.Value + r.y * 1f * t, -3f, 3f);   // up = forward
                        else
                        {
                            var dE = View == 1 ? Plugin.NearDistance : Plugin.ChaseDistance;
                            var hE = View == 1 ? Plugin.NearHeight : Plugin.ChaseHeight;
                            float f = Mathf.Exp(-r.y * 0.8f * t);   // up = closer
                            float d = Mathf.Clamp(dE.Value * f, 1f, 40f);
                            hE.Value = Mathf.Clamp(hE.Value * d / dE.Value, 0f, 30f);
                            dE.Value = d;
                        }
                        moved = true;
                    }
                    if (Mathf.Abs(r.x) > 0.25f)
                    {
                        var hE = View == 2 ? Plugin.HoodHeight : View == 1 ? Plugin.NearHeight : Plugin.ChaseHeight;
                        hE.Value = Mathf.Clamp(hE.Value + r.x * (View == 2 ? 0.5f : 2f) * t, View == 2 ? -1f : 0f, 30f);
                        moved = true;
                    }
                }
                if (moved) { if (!_camAdjusted) Plugin.L.LogInfo("Right stick " + r + " from " + _stickFrom); _camAdjusted = true; }
                else if (_camAdjusted)
                {
                    _camAdjusted = false;
                    Plugin.L.LogInfo(string.Format("Camera {0}: far {1:0.0}/{2:0.0} near {3:0.0}/{4:0.0} bumper {5:0.00}/{6:0.00} (right stick of {7})", ViewNames[View],
                        Plugin.ChaseDistance.Value, Plugin.ChaseHeight.Value, Plugin.NearDistance.Value, Plugin.NearHeight.Value, Plugin.HoodForward.Value, Plugin.HoodHeight.Value, _stickFrom));
                }
                return;
            }
        }

        // The game uses only the new Input System; the old UnityEngine.Input class throws (natively) when read.
        private static bool KeyDown(UnityEngine.InputSystem.Key k)
        {
            var kb = UnityEngine.InputSystem.Keyboard.current;
            return kb != null && kb[k].wasPressedThisFrame;
        }

        private void Update()
        {
            if (!_initTried && Time.realtimeSinceStartup > 5f) InitVR();
            if (!_ok) return;
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = -1;   // SteamVR's WaitGetPoses paces the game
            Application.runInBackground = true;
            float now = Time.realtimeSinceStartup;
            if (now >= _nextScan)
            {
                _nextScan = now + 0.5f;
                var cam = FindGameCamera();
                if (cam != _game3d)
                {
                    _game3d = cam;
                    if (cam != null) Plugin.L.LogInfo("Following camera '" + cam.name + "' ortho=" + cam.orthographic + " clear=" + cam.clearFlags + " mask=0x" + cam.cullingMask.ToString("X"));
                }
                try
                {
                    // SteamVR often starts the game without desktop focus; keep the pad working regardless.
                    var settings = UnityEngine.InputSystem.InputSystem.settings;
                    if (settings != null && settings.backgroundBehavior != UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus)
                        settings.backgroundBehavior = UnityEngine.InputSystem.InputSettings.BackgroundBehavior.IgnoreFocus;
                }
                catch (Exception e) { if (!_inputWarned) { _inputWarned = true; Plugin.L.LogWarning("Input focus behavior: " + e.Message); } }
                if (now >= _nextBounds) { _nextBounds = now + 1f; UpdateTrackBounds(); }
                LogSceneChanges();
                _ui?.Scan();
                UiPanel.KeepOffGameCameras();
            }
            VrGamepad.Update();
            if ((KeyDown(Plugin.KeyRecenter.Value) || VrGamepad.RecenterRequested || PadButton(p => p.rightStickButton)) && OpenVR.Chaperone != null) Recenter();
            VrGamepad.RecenterRequested = false;
            DevPad.Update();
            if (DevPad.HudDump) { DevPad.HudDump = false; UiPanel.FindHud(); }
            if (DevPad.RebuildCockpit && _car != null)
            {
                DevPad.RebuildCockpit = false;
                if (_cockpit != null && _cockpit.Root != null) UnityEngine.Object.Destroy(_cockpit.Root);
                BuildCockpit(_car);
            }
            if (KeyDown(UnityEngine.InputSystem.Key.F12) || DevPad.ShotRequested) { DevPad.ShotRequested = false; Screenshot(); }
            if (_hasTrack && _car != null && CameraButtonPressed()) CycleCameraView();
            CameraControls();
            if (now >= _nextLog)
            {
                _nextLog = now + 10f;
                Plugin.L.LogInfo(string.Format("fps={0:0} frames/10s={1} submits={2} errors={3} last={4} view={5}",
                    1f / Mathf.Max(0.0001f, Time.smoothDeltaTime), _frames, s_submits, s_submitErrors, s_lastErr, _hasTrack ? "race" : "menu"));
                _frames = 0;
                LogTiming();
            }
            UpdateDesktop();
            RestoreHudIfIdle();
        }

        // After all LateUpdates (Cinemachine has moved the game camera), right before Unity renders.
        private void BeforeRender()
        {
            if (!_ok || s_quitting) return;
            OpenVR.Compositor.GetLastPoses(_render, _game);
            Vector3 headPos = Vector3.zero;
            Quaternion headRot = Quaternion.identity;
            if (_render[0].bPoseIsValid) ToUnity(_render[0].mDeviceToAbsoluteTracking, out headPos, out headRot);
            if (DevPad.LookOverride.HasValue) { headPos = DevPad.LookPos; headRot = DevPad.LookOverride.Value; }

            float scale = Mathf.Max(0.01f, Plugin.MenuScale.Value);
            _inChase = _hasTrack && !DevPad.Follow;
            if (DevPad.Follow && _game3d != null)
            {
                headPos = Vector3.zero; headRot = Quaternion.identity;
                _root.transform.SetPositionAndRotation(_game3d.transform.position, _game3d.transform.rotation);
                _root.transform.localScale = Vector3.one;
                scale = 1f;
            }
            else if (_hasTrack && _game3d != null)
            {
                // Chase: ride with the game's camera. Its tilt is applied too (unless levelled), so looking straight ahead
                // shows exactly what the game shows. ChaseScale scales your head movement and eye separation: bigger = the
                // track reads as a detailed model with stronger 3D; the framing stays the game's.
                scale = Mathf.Max(0.1f, Plugin.ChaseScale.Value);
                if (!Plugin.ChaseGameCamera.Value && PlayerCar())
                {
                    BehindCar(out Vector3 pos, out Quaternion rot);
                    _root.transform.SetPositionAndRotation(pos, rot);
                }
                else
                {
                    Quaternion camRot = _game3d.transform.rotation;
                    if (Plugin.ChaseLevel.Value) { Vector3 f = camRot * Vector3.forward; f.y = 0f; camRot = f.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(f) : Quaternion.identity; }
                    _root.transform.rotation = camRot;
                    _root.transform.position = _game3d.transform.position;
                }
                _root.transform.localScale = Vector3.one * scale;
                KeepShadows(0f, Plugin.ChaseShadowDistance.Value);   // behind the car, far shadows cost more than they show
            }
            else if (_game3d != null)
            {
                // Menus: stand at the game camera, level with the horizon (a tilted camera would tilt the world).
                Vector3 f = _game3d.transform.forward; f.y = 0f;
                _root.transform.rotation = f.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(f) : Quaternion.identity;
                _root.transform.position = _game3d.transform.position;
                _root.transform.localScale = Vector3.one * scale;
            }
            bool race = _inChase && _car != null;
            _ui?.SetSpread(race ? Plugin.HudSpread.Value : 1f);
            _ui?.Place(headPos, headRot, race);
            for (int i = 0; i < 2; i++)
            {
                var c = _eyes[i];
                c.transform.localPosition = headPos + headRot * _eyePos[i];
                c.transform.localRotation = headRot;
                if (_game3d != null)
                {
                    c.cullingMask = _uiInEye ? MaskOf(_game3d) | (1 << UiPanel.PanelLayer) : MaskOf(_game3d) & ~(1 << UiPanel.PanelLayer);
                    c.clearFlags = _game3d.clearFlags == CameraClearFlags.Skybox ? CameraClearFlags.Skybox : CameraClearFlags.SolidColor;
                    Color bg = _game3d.backgroundColor; bg.a = 1f;
                    c.backgroundColor = bg;
                    CopyPostProcessing(_game3d, c);
                }
                if (UrpTweaks.EyeMsaa.HasValue) c.allowMSAA = UrpTweaks.EyeMsaa.Value;
                if (UrpTweaks.EyeHdr.HasValue) c.allowHDR = UrpTweaks.EyeHdr.Value;
                if (DevPad.Magenta) { c.clearFlags = CameraClearFlags.SolidColor; c.backgroundColor = Color.magenta; }
                // Clip planes are in world units: scale them with the rig so close-up detail isn't cut.
                c.nearClipPlane = 0.02f * scale;
                c.farClipPlane = Mathf.Max(_game3d != null ? _game3d.farClipPlane : 1000f, 50f * scale);
                c.projectionMatrix = Projection(_tan[i], c.nearClipPlane, c.farClipPlane);
                _uiEyes[i].nearClipPlane = 0.02f * scale;
                _uiEyes[i].farClipPlane = 100f * scale;
                _uiEyes[i].projectionMatrix = Projection(_tan[i], _uiEyes[i].nearClipPlane, _uiEyes[i].farClipPlane);
            }
            _frames++;
        }

        // In races the game's own camera costs as much as both eyes together (full window, post-processing), so by
        // default it stops drawing the world and the desktop window shows the left eye instead.
        private int _savedMask;
        private int MaskOf(Camera c) => c == _maskedCam ? _savedMask : c.cullingMask;   // its real mask while paused
        private Camera _maskedCam;
        private GameObject _mirror;
        private void UpdateDesktop()
        {
            bool showGame = DevPad.DesktopGame ?? Plugin.DesktopShowsGame.Value;
            bool eyeOnDesktop = _hasTrack && !showGame && _game3d != null && !DevPad.Follow;
            if (eyeOnDesktop && _maskedCam != _game3d)
            {
                if (_maskedCam != null) _maskedCam.cullingMask = _savedMask;
                _maskedCam = _game3d; _savedMask = _game3d.cullingMask; _game3d.cullingMask = 0;
                Plugin.L.LogInfo("Desktop shows the left eye (game camera '" + _game3d.name + "' paused).");
            }
            else if (!eyeOnDesktop && _maskedCam != null)
            {
                _maskedCam.cullingMask = _savedMask; _maskedCam = null;
                Plugin.L.LogInfo("Desktop shows the game camera.");
            }
            if (_mirror == null && _rt[0] != null)
            {
                _mirror = new GameObject("SSVR_EyeMirror");
                DontDestroyOnLoad(_mirror);
                var cv = _mirror.AddComponent<Canvas>();
                cv.renderMode = RenderMode.ScreenSpaceOverlay;
                cv.sortingOrder = 32766;   // under the menus/HUD mirror
                var img = new GameObject("SSVR_EyeMirror_Image");
                img.transform.SetParent(_mirror.transform, false);
                var raw = img.AddComponent<UnityEngine.UI.RawImage>();
                raw.texture = _rt[0];
                raw.raycastTarget = false;
                var rt = img.GetComponent<RectTransform>();
                rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
                rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            }
            if (_mirror != null)
            {
                if (_mirror.activeSelf != eyeOnDesktop) _mirror.SetActive(eyeOnDesktop);
                if (eyeOnDesktop)
                {
                    // The eye image is square: show its middle band at the window's shape.
                    float band = Mathf.Clamp01((float)Screen.height / Mathf.Max(1, Screen.width) * _rt[0].width / _rt[0].height);
                    _mirror.GetComponentInChildren<UnityEngine.UI.RawImage>().uvRect = new Rect(0f, 0.5f - band / 2f, 1f, band);
                }
            }
        }
        private void LogTiming()
        {
            try
            {
                var t = new Compositor_FrameTiming { m_nSize = (uint)Marshal.SizeOf(typeof(Compositor_FrameTiming)) };
                if (OpenVR.Compositor.GetFrameTiming(ref t, 0))
                    Plugin.L.LogInfo(string.Format("timing: gpu {0:0.0} ms (pre-submit {1:0.0}), cpu {2:0.0} ms, presents {3}, reprojection flags 0x{4:X}, unity frame {5:0.0} ms",
                        t.m_flTotalRenderGpuMs, t.m_flPreSubmitGpuMs, t.m_flClientFrameIntervalMs, t.m_nNumFramePresents, t.m_nReprojectionFlags, Time.unscaledDeltaTime * 1000f));
            }
            catch (Exception e) { Plugin.L.LogWarning("timing: " + e.Message); }
        }

        private bool _ppWarned;
        private void CopyPostProcessingInner(Camera from, Camera to)
        {
            var src = from.GetUniversalAdditionalCameraData();
            var dst = to.GetUniversalAdditionalCameraData();
            if (src == null || dst == null) return;
            bool pp = src.renderPostProcessing && Plugin.PostProcessing.Value;
            if (dst.renderPostProcessing != pp) dst.renderPostProcessing = pp;
            if (dst.volumeLayerMask != src.volumeLayerMask) dst.volumeLayerMask = src.volumeLayerMask;
            bool sh = src.renderShadows && !DevPad.NoEyeShadows && !(_inChase && !Plugin.ChaseShadows.Value);
            if (dst.renderShadows != sh) dst.renderShadows = sh;
            // The game's world camera uses its own renderer from the pipeline asset (a new camera gets the default one,
            // which drew only the sky here).
            if (dst.m_RendererIndex != src.m_RendererIndex) { dst.SetRenderer(src.m_RendererIndex); Plugin.L.LogInfo("Eye camera renderer index -> " + src.m_RendererIndex); }
        }
        private void CopyPostProcessing(Camera from, Camera to)
        {
            if (_ppWarned) return;
            try { CopyPostProcessingInner(from, to); }
            catch (Exception e) { _ppWarned = true; Plugin.L.LogWarning("Post-processing copy disabled: " + e.Message); }
        }

        private IEnumerator EndOfFrameLoop()
        {
            while (true)
            {
                yield return new WaitForEndOfFrame();
                if (_ok && !s_quitting) GL.IssuePluginEvent(s_fnPtr, 1);   // after this frame's rendering is queued
                if (s_bodyCheck > 0 && _car != null && _car._bodyTr != null) { s_bodyCheck--; Plugin.L.LogInfo("end of frame body " + _car._bodyTr.localPosition.ToString("F3") + " " + _car._bodyTr.localEulerAngles.ToString("F1")); }
            }
        }

        // Unity's render thread.
        private static void OnRenderEvent(int id)
        {
            if (s_quitting) return;
            try
            {
                var comp = OpenVR.Compositor;
                if (comp == null) return;
                for (int i = 0; i < 2; i++)
                {
                    var tex = new Texture_t { handle = s_tex[i], eType = ETextureType.DirectX, eColorSpace = EColorSpace.Auto };
                    var e = comp.Submit(i == 0 ? EVREye.Eye_Left : EVREye.Eye_Right, ref tex, ref s_bounds, EVRSubmitFlags.Submit_Default);
                    if (e != EVRCompositorError.None) { s_submitErrors++; s_lastErr = e; } else s_submits++;
                }
                comp.PostPresentHandoff();
                comp.WaitGetPoses(s_poseBuf, s_gameBuf);
            }
            catch (Exception) { s_submitErrors++; }
        }

        // Valve's convention (hellovr ComposeProjection): in a y-up projection, OpenVR's "bottom" is the upper edge.
        // (This game's interop has no Matrix4x4 indexer, so the fields are set directly: mRC = row R, column C.)
        private static Matrix4x4 Projection(float[] tan, float n, float f)
        {
            float l = tan[0], r = tan[1], top = tan[3], bottom = tan[2];
            var m = new Matrix4x4();
            m.m00 = 2f / (r - l);
            m.m02 = (r + l) / (r - l);
            m.m11 = 2f / (top - bottom);
            m.m12 = (top + bottom) / (top - bottom);
            m.m22 = -(f + n) / (f - n);
            m.m23 = -2f * f * n / (f - n);
            m.m32 = -1f;
            return m;
        }

        // OpenVR is right-handed (-z forward); Unity is left-handed (+z forward): flip z.
        internal static void ToUnity(HmdMatrix34_t p, out Vector3 pos, out Quaternion rot)
        {
            pos = new Vector3(p.m3, p.m7, -p.m11);
            Vector3 fwd = new Vector3(-p.m2, -p.m6, p.m10);   // column 2 with z flipped
            Vector3 up = new Vector3(p.m1, p.m5, -p.m9);      // column 1 with z flipped
            rot = Quaternion.LookRotation(fwd, up);
        }

        // Investigation: log every root canvas and camera whenever the set changes.
        private string _sig = "";
        private void LogSceneChanges()
        {
            var sb = new System.Text.StringBuilder();
            foreach (var cv in FindObjectsOfType<Canvas>())
            {
                if (cv == null || !cv.isRootCanvas) continue;
                sb.AppendFormat("\n   canvas '{0}' mode={1} cam={2} order={3} active={4}", cv.name, cv.renderMode,
                    cv.worldCamera != null ? cv.worldCamera.name : "-", cv.sortingOrder, cv.gameObject.activeInHierarchy && cv.enabled);
            }
            foreach (var c in Camera.allCameras)
            {
                if (c.name.StartsWith("SSVR_")) continue;
                sb.AppendFormat("\n   camera '{0}' depth={1} mask=0x{2:X} clear={3} rt={4} ortho={5} rect={6}", c.name, c.depth, c.cullingMask,
                    c.clearFlags, c.targetTexture != null ? c.targetTexture.name : "-", c.orthographic, c.rect);
            }
            string s = sb.ToString();
            if (s == _sig) return;
            _sig = s;
            Plugin.L.LogInfo("Scene '" + UnityEngine.SceneManagement.SceneManager.GetActiveScene().name + "':" + s);
        }

        // F12: SteamVR stereo screenshot (exactly what was submitted) + the desktop window, into BepInEx\ssvr_shots.
        private int _shot;
        private void Screenshot()
        {
            try
            {
                string dir = Path.Combine(BepInEx.Paths.BepInExRootPath, "ssvr_shots");
                Directory.CreateDirectory(dir);
                string b = Path.Combine(dir, DateTime.Now.ToString("HHmmss") + "_" + (_shot++).ToString("00"));
                uint handle = 0;
                var e = OpenVR.Screenshots != null ? OpenVR.Screenshots.TakeStereoScreenshot(ref handle, b + "_vr_preview", b + "_vr") : EVRScreenshotError.RequestFailed;
                ScreenCapture.CaptureScreenshot(b + "_desktop.png");
                // The left eye texture itself, and where its camera is.
                var tmp = RenderTexture.GetTemporary(_rt[0].width, _rt[0].height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
                Graphics.Blit(_rt[0], tmp);
                var prev = RenderTexture.active; RenderTexture.active = tmp;
                var tex = new Texture2D(tmp.width, tmp.height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, tmp.width, tmp.height), 0, 0); tex.Apply();
                RenderTexture.active = prev; RenderTexture.ReleaseTemporary(tmp);
                File.WriteAllBytes(b + "_lefteye.png", ImageConversion.EncodeToPNG(tex));
                var c = _eyes[0];
                Plugin.L.LogInfo("Left eye: pos " + c.transform.position + " fwd " + c.transform.forward + " near " + c.nearClipPlane + " far " + c.farClipPlane
                    + " mask 0x" + c.cullingMask.ToString("X") + " clear " + c.clearFlags + " enabled " + c.isActiveAndEnabled + " scale " + _root.transform.localScale.x);
                try { var d = c.GetUniversalAdditionalCameraData(); Plugin.L.LogInfo("Left eye URP: type " + d.renderType + " pp " + d.renderPostProcessing + " stack " + (d.cameraStack != null ? d.cameraStack.Count : -1)); } catch (Exception ex) { Plugin.L.LogWarning("URP data: " + ex.Message); }
                Plugin.L.LogInfo("Screenshot " + b + ": " + e);
            }
            catch (Exception ex) { Plugin.L.LogError("Screenshot failed: " + ex.Message); }
        }

        private void OnApplicationQuit()
        {
            s_quitting = true;
            _ok = false;
        }
    }
}
