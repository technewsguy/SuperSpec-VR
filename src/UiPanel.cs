// Menus and HUD in VR: the game's screen-space canvases are redirected to a hidden capture camera that draws them
// into a texture, shown on a floating screen in front of you. Only the VR eyes see the screen: it sits on layer 31,
// and the mod removes that layer from every game camera. (Ported from Rolling Quest VR.)
using System;
using UnityEngine;

namespace SuperSpecVR
{
    internal class UiPanel
    {
        internal const int PanelLayer = 31;

        // Keeps the screen's layer out of the game's own cameras (desktop view, 3D-UI cameras, ...).
        public static void KeepOffGameCameras()
        {
            int bit = 1 << PanelLayer;
            foreach (var c in Camera.allCameras)
                if (c != null && !c.name.StartsWith("SSVR_") && (c.cullingMask & bit) != 0) c.cullingMask &= ~bit;
        }
        private const int TexW = 1920, TexH = 1080;   // the game's UI layout size
        // The texture has room for the HUD spread out by up to _maxSpread; the capture camera draws into the middle
        // 1/_maxSpread of it for menus and into all of it in races, so the canvases get a bigger screen with elements
        // at their normal size: corner/edge elements move outwards, centered ones stay put.
        private readonly float _maxSpread;
        private float _spread = 1f;
        private readonly System.Collections.Generic.Dictionary<int, Vector2> _refRes = new System.Collections.Generic.Dictionary<int, Vector2>();
        private UnityEngine.UI.RawImage _desktopImage;

        private RenderTexture _tex;
        private Camera _cam;
        private GameObject _panel;
        private Material _mat;
        private bool _placed;
        private Vector3 _anchor;
        private float _yaw, _targetYaw;
        private readonly System.Collections.Generic.HashSet<int> _converted = new System.Collections.Generic.HashSet<int>();

        public UiPanel(Transform root)
        {
            _maxSpread = Mathf.Clamp(Plugin.HudSpread.Value, 1f, 3f);
            _tex = new RenderTexture(Mathf.RoundToInt(TexW * _maxSpread), Mathf.RoundToInt(TexH * _maxSpread), 24, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            _tex.name = "SSVR_UI";
            _tex.Create();

            // Capture camera, parked far from the level so it only sees the canvases we put in front of it.
            var go = new GameObject("SSVR_UICam");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.transform.position = new Vector3(0f, -5000f, 0f);
            _cam = go.AddComponent<Camera>();
            _cam.targetTexture = _tex;
            _cam.clearFlags = CameraClearFlags.SolidColor;
            _cam.backgroundColor = new Color(0f, 0f, 0f, 0f);
            _cam.cullingMask = ~0;
            _cam.nearClipPlane = 0.05f;
            _cam.farClipPlane = 50f;
            _cam.depth = 30f;
            _cam.allowHDR = false;
            _cam.allowMSAA = false;
            _cam.stereoTargetEye = StereoTargetEyeMask.None;
            ApplyViewport();

            Shader shader = Shader.Find("UI/Default");
            Plugin.L.LogInfo("UI panel shader: " + (shader != null ? shader.name : "<none>"));
            _mat = new Material(shader);
            _mat.mainTexture = _tex;
            _mat.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);   // always on top
            _mat.renderQueue = 4001;

            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f) };
            mesh.uv = new[] { new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(1f, 0f) };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            _panel = new GameObject("SSVR_Panel");
            _panel.layer = PanelLayer;
            _panel.transform.SetParent(root, false);
            _panel.AddComponent<MeshFilter>().sharedMesh = mesh;
            _mesh = mesh;
            var r = _panel.AddComponent<MeshRenderer>();
            r.sharedMaterial = _mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;

            if (Plugin.DesktopUi.Value) CreateDesktopMirror();
        }

        private const string DesktopCanvasName = "SSVR_DesktopUI";

        // The desktop window still shows the game's own camera view; this puts the menus/HUD back on top of it, as a
        // full-window image of the same texture the VR screen shows.
        private void CreateDesktopMirror()
        {
            var go = new GameObject(DesktopCanvasName);
            UnityEngine.Object.DontDestroyOnLoad(go);
            var cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.ScreenSpaceOverlay;
            cv.sortingOrder = 32767;
            var img = new GameObject("SSVR_DesktopUI_Image");
            img.transform.SetParent(go.transform, false);
            var raw = img.AddComponent<UnityEngine.UI.RawImage>();
            raw.texture = _tex;
            raw.raycastTarget = false;
            _desktopImage = raw;
            ApplyViewport();
            var rt = img.GetComponent<RectTransform>();
            rt.anchorMin = Vector2.zero; rt.anchorMax = Vector2.one;
            rt.offsetMin = Vector2.zero; rt.offsetMax = Vector2.zero;
            Plugin.L.LogInfo("Desktop window shows the menus/HUD too.");
        }

        // Every half second: move any new screen-space canvas (overlay, or drawn by one of the game's UI cameras) onto the
        // capture camera. (With split-screen, every player's HUD would land on the one screen; the prototype is single-player.)
        public void Scan()
        {
            foreach (var cv in UnityEngine.Object.FindObjectsOfType<Canvas>())
            {
                if (cv == null || !cv.isRootCanvas || cv.renderMode == RenderMode.WorldSpace || cv.name.StartsWith("SSVR_")) continue;   // never the mod's own desktop canvases
                if (cv.renderMode == RenderMode.ScreenSpaceCamera && cv.worldCamera == _cam) continue;
                cv.renderMode = RenderMode.ScreenSpaceCamera;
                cv.worldCamera = _cam;
                cv.planeDistance = 1f;
                if (_converted.Add(cv.GetInstanceID())) Plugin.L.LogInfo("UI canvas '" + cv.name + "' -> VR screen");
            }
            foreach (var cv in UnityEngine.Object.FindObjectsOfType<Canvas>())
                if (cv != null && cv.isRootCanvas && cv.worldCamera == _cam) KeepElementSize(cv);
        }

        // Investigation: the HUD's element tree (names, rects, images).
        public void Dump()
        {
            foreach (var cv in UnityEngine.Object.FindObjectsOfType<Canvas>())
                if (cv != null && cv.isRootCanvas && cv.renderMode == RenderMode.WorldSpace)
                {
                    Plugin.L.LogInfo("WORLD canvas '" + cv.name + "' at " + cv.transform.position + " layer " + cv.gameObject.layer + " parent " + (cv.transform.parent != null ? cv.transform.parent.name : "-") + " cam " + (cv.worldCamera != null ? cv.worldCamera.name : "-") + " scale " + cv.transform.lossyScale);
                    DumpNode(cv.transform, 0);
                }
        }
        public static void FindHud()
        {
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.UI.RawImage>()))
            {
                var r = o.TryCast<UnityEngine.UI.RawImage>();
                if (r != null && r.isActiveAndEnabled) Plugin.L.LogInfo("RAW " + Path(r.transform) + " tex " + (r.texture != null ? r.texture.name : "-") + " canvas " + (r.canvas != null ? r.canvas.name + "/" + r.canvas.rootCanvas.name + " " + r.canvas.rootCanvas.renderMode : "-"));
            }
            int n = 0;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.UI.Image>()))
            {
                var r = o.TryCast<UnityEngine.UI.Image>();
                if (r == null || !r.isActiveAndEnabled || r.sprite == null) continue;
                string sn = r.sprite.name;
                if (sn.Contains("procedural") || sn.Contains("GLU_Art")) continue;
                if (n++ > 25) break;
                Plugin.L.LogInfo("IMG " + Path(r.transform) + " sprite " + sn + " canvas " + (r.canvas != null ? r.canvas.rootCanvas.name + " " + r.canvas.rootCanvas.renderMode + " cam " + (r.canvas.rootCanvas.worldCamera != null ? r.canvas.rootCanvas.worldCamera.name : "-") : "-"));
            }
        }
        private static string Path(Transform t) { string p = t.name; while (t.parent != null) { t = t.parent; p = t.name + "/" + p; } return p; }

        private static void DumpNode(Transform t, int depth)
        {
            if (depth > 6) return;
            var rt = t.TryCast<RectTransform>();
            string info = rt != null ? " anchor " + rt.anchorMin.ToString("F2") + "-" + rt.anchorMax.ToString("F2") + " pos " + rt.anchoredPosition.ToString("F0") + " size " + rt.sizeDelta.ToString("F0") : "";
            var raw = t.GetComponent<UnityEngine.UI.RawImage>();
            if (raw != null) info += " RawImage " + (raw.texture != null ? raw.texture.name : "-");
            var img = t.GetComponent<UnityEngine.UI.Image>();
            if (img != null) info += " Image " + (img.sprite != null ? img.sprite.name : "-");
            var lg = t.GetComponent<UnityEngine.UI.HorizontalLayoutGroup>();
            if (lg != null) info += " HLayout";
            Plugin.L.LogInfo(new string(' ', depth * 2) + t.name + (t.gameObject.activeSelf ? "" : " (off)") + info + (t.childCount > 0 ? " [" + t.childCount + "]" : ""));
            for (int i = 0; i < t.childCount && i < 12; i++) DumpNode(t.GetChild(i), depth + 1);
        }

        // A canvas that scales with screen size would grow its elements with the bigger screen; scale its reference
        // resolution by the same factor so they keep their size and only move apart.
        private void KeepElementSize(Canvas cv)
        {
            var sc = cv.GetComponent<UnityEngine.UI.CanvasScaler>();
            if (sc == null || sc.uiScaleMode != UnityEngine.UI.CanvasScaler.ScaleMode.ScaleWithScreenSize) return;
            int id = sc.GetInstanceID();
            if (!_refRes.TryGetValue(id, out Vector2 orig)) { orig = sc.referenceResolution; _refRes[id] = orig; }
            Vector2 want = orig * _spread;
            if ((sc.referenceResolution - want).sqrMagnitude > 0.5f) sc.referenceResolution = want;
        }

        // Spread the HUD (races) or not (menus).
        public void SetSpread(float spread)
        {
            spread = Mathf.Clamp(spread, 1f, _maxSpread);
            if (Mathf.Abs(spread - _spread) < 0.001f) return;
            _spread = spread;
            ApplyViewport();
            // The camera only clears its own viewport: wipe what the bigger HUD left around a smaller one.
            var prev = RenderTexture.active;
            RenderTexture.active = _tex;
            GL.Clear(true, true, new Color(0f, 0f, 0f, 0f));
            RenderTexture.active = prev;
            foreach (var cv in UnityEngine.Object.FindObjectsOfType<Canvas>())
                if (cv != null && cv.isRootCanvas && cv.worldCamera == _cam) KeepElementSize(cv);
            Plugin.L.LogInfo("HUD spread " + _spread.ToString("0.0#"));
        }

        private void ApplyViewport()
        {
            float f = _spread / _maxSpread, m = (1f - f) * 0.5f;
            var r = new Rect(m, m, f, f);
            if (_cam != null) _cam.rect = r;
            if (_desktopImage != null) _desktopImage.uvRect = r;
        }

        // The screen floats in front of you at eye level (in the view rig's space, so it turns with the game camera)
        // and turns to face you again when you look well away from it.
        public void Place(Vector3 headPos, Quaternion headRot, bool fixedAhead)
        {
            float headYaw = headRot.eulerAngles.y;
            // In races the screen stays straight ahead (the view already turns with the car), so you can glance at the
            // spread-out HUD's corners without it swinging after you.
            if (fixedAhead) headYaw = 0f;
            float dt = Time.unscaledDeltaTime;
            if (!_placed) { _anchor = headPos; _yaw = _targetYaw = headYaw; _placed = true; }
            if (Mathf.Abs(Mathf.DeltaAngle(_targetYaw, headYaw)) > Plugin.UiFollowAngle.Value) _targetYaw = headYaw;
            _yaw = Mathf.LerpAngle(_yaw, _targetYaw, 1f - Mathf.Exp(-4f * dt));
            _anchor = Vector3.Lerp(_anchor, headPos, 1f - Mathf.Exp(-2f * dt));
            float w = Mathf.Max(0.1f, Plugin.UiWidth.Value);
            Quaternion yaw = Quaternion.Euler(0f, _yaw, 0f);
            _panel.transform.localPosition = _anchor + yaw * new Vector3(0f, Plugin.UiHeight.Value, Mathf.Max(0.2f, Plugin.UiDistance.Value));
            _panel.transform.localRotation = yaw;
            w *= _maxSpread;   // the menus' part of the texture keeps the configured width
            _panel.transform.localScale = new Vector3(w, w * TexH / TexW, 1f);
        }

        public void Recenter() { _placed = false; }

        // ---- Cockpit: the minimap and standings move onto the dashboard ----
        public RenderTexture Texture => _tex;
        private UnityEngine.UI.RawImage _miniMap;
        private RectTransform _standings, _joker, _status, _countdown;
        private readonly System.Collections.Generic.List<Transform> _covers = new System.Collections.Generic.List<Transform>();   // full-screen panels over the HUD
        private float _nextHudFind;
        private Mesh _mesh;
        private readonly Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3> _corners = new Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppStructArray<Vector3>(4);   // filled in by the game side

        private void FindHudParts()
        {
            if ((_miniMap != null && _standings != null && _joker != null && _status != null && _countdown != null) || Time.realtimeSinceStartup < _nextHudFind) return;
            _nextHudFind = Time.realtimeSinceStartup + 1f;
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<UnityEngine.UI.RawImage>()))
            {
                var r = o.TryCast<UnityEngine.UI.RawImage>();
                if (r != null && r.texture != null && r.texture.name == "MiniMapRenderTexture" && r.canvas != null && r.canvas.rootCanvas.worldCamera == _cam) _miniMap = r;
            }
            foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>()))
            {
                var t = o.TryCast<RectTransform>();
                if (t == null) continue;
                var parent = t.parent;
                if (t.name == "PositionPanel" && t.gameObject.activeInHierarchy) _standings = t;
                else if (t.name == "InfoPanel" && parent != null && parent.name == "Container (0)") _joker = t;   // player 1's timer box
                else if (t.name == "StatusPanel") _status = t;
                else if (t.name == "CountdownPanel") _countdown = t;
                else if ((t.name == "Loading" || t.name == "Results" || t.name == "PausePanel") && !_covers.Contains(t)) _covers.Add(t);
            }
        }

        // The minimap: its texture and the part the HUD shows. Hidden from the floating screen while in the cockpit.
        public Texture CockpitMiniMap(bool cockpit, out Rect uv)
        {
            FindHudParts();
            uv = default;
            if (_miniMap == null) return null;
            if (_miniMap.enabled == cockpit) _miniMap.enabled = !cockpit;
            uv = _miniMap.uvRect;
            return _miniMap.texture;
        }

        // Where HUD parts are in the HUD texture (uv); in the cockpit the floating screen leaves them out.
        public void CockpitParts(bool cockpit, out Rect standings, out Rect info, out Rect status, out Rect countdown)
        {
            FindHudParts();
            standings = info = status = countdown = default;
            // While loading, paused or showing results, the floating screen shows everything (a full-screen panel covers the HUD).
            foreach (var c in _covers)
                if (c != null && c.gameObject.activeInHierarchy && Covering(c))
                {
                    if (_lastCover != c.name) { _lastCover = c.name; Plugin.L.LogInfo("HUD covered by '" + c.name + "'"); }
                    SetHoles(null); return;
                }
            if (_lastCover != null) { _lastCover = null; Plugin.L.LogInfo("HUD uncovered"); }
            standings = UvOf(_standings); info = UvOf(_joker); status = UvOf(_status); countdown = UvOf(_countdown);
            if (cockpit) SetHoles(new[] { standings, info, status, countdown });
            else SetHoles(null);
        }

        private string _lastCover = "";
        // A panel counts as covering the HUD if it's visible: active, and not faded out by a CanvasGroup.
        private static bool Covering(Transform t)
        {
            // Menu screens stay active and show/hide their "Panel" child (by activating it or fading its CanvasGroup).
            var target = t.Find("Panel") ?? t;
            if (!target.gameObject.activeInHierarchy) return false;
            for (var p = target; p != null; p = p.parent)
            {
                var g = p.GetComponent<CanvasGroup>();
                if (g != null && g.alpha < 0.05f) return false;
            }
            return true;
        }

        private Rect UvOf(RectTransform t)
        {
            if (t == null || !t.gameObject.activeInHierarchy) return default;
            t.GetWorldCorners(_corners);
            Rect cr = _cam.rect;
            float x0 = 1f, y0 = 1f, x1 = 0f, y1 = 0f;
            foreach (var c in _corners)
            {
                Vector3 vp = _cam.WorldToViewportPoint(c);
                float u = cr.x + vp.x * cr.width, v = cr.y + vp.y * cr.height;
                x0 = Mathf.Min(x0, u); x1 = Mathf.Max(x1, u); y0 = Mathf.Min(y0, v); y1 = Mathf.Max(y1, v);
            }
            return x1 > x0 && y1 > y0 ? Rect.MinMaxRect(Mathf.Clamp01(x0), Mathf.Clamp01(y0), Mathf.Clamp01(x1), Mathf.Clamp01(y1)) : default;
        }

        // The floating screen as a grid of quads that skips the given holes (uv), so parts of the HUD can be shown elsewhere.
        private string _holeKey = "";
        private void SetHoles(Rect[] holes)
        {
            var list = new System.Collections.Generic.List<Rect>();
            if (holes != null) foreach (var h in holes) if (h.width > 0f && h.height > 0f) list.Add(h);
            var key = new System.Text.StringBuilder();
            foreach (var h in list) key.Append(h.xMin.ToString("F4")).Append(',').Append(h.yMin.ToString("F4")).Append(',').Append(h.xMax.ToString("F4")).Append(',').Append(h.yMax.ToString("F4")).Append(';');
            if (key.ToString() == _holeKey) return;
            _holeKey = key.ToString();
            var xs = new System.Collections.Generic.SortedSet<float> { 0f, 1f };
            var ys = new System.Collections.Generic.SortedSet<float> { 0f, 1f };
            foreach (var h in list) { xs.Add(h.xMin); xs.Add(h.xMax); ys.Add(h.yMin); ys.Add(h.yMax); }
            var xa = new System.Collections.Generic.List<float>(xs); var ya = new System.Collections.Generic.List<float>(ys);
            var quads = new System.Collections.Generic.List<Rect>();
            for (int i = 0; i + 1 < xa.Count; i++)
                for (int j = 0; j + 1 < ya.Count; j++)
                {
                    var cell = Rect.MinMaxRect(xa[i], ya[j], xa[i + 1], ya[j + 1]);
                    bool inHole = false;
                    foreach (var h in list) if (h.Contains(cell.center)) { inHole = true; break; }
                    if (!inHole && cell.width > 0f && cell.height > 0f) quads.Add(cell);
                }
            var v = new Vector3[quads.Count * 4]; var uv = new Vector2[quads.Count * 4]; var col = new Color[quads.Count * 4]; var tri = new int[quads.Count * 6];
            for (int i = 0; i < quads.Count; i++)
            {
                var q = quads[i];
                uv[i * 4] = new Vector2(q.xMin, q.yMin); uv[i * 4 + 1] = new Vector2(q.xMin, q.yMax); uv[i * 4 + 2] = new Vector2(q.xMax, q.yMax); uv[i * 4 + 3] = new Vector2(q.xMax, q.yMin);
                for (int k = 0; k < 4; k++) { v[i * 4 + k] = new Vector3(uv[i * 4 + k].x - 0.5f, uv[i * 4 + k].y - 0.5f, 0f); col[i * 4 + k] = Color.white; }
                tri[i * 6] = i * 4; tri[i * 6 + 1] = i * 4 + 1; tri[i * 6 + 2] = i * 4 + 2; tri[i * 6 + 3] = i * 4; tri[i * 6 + 4] = i * 4 + 2; tri[i * 6 + 5] = i * 4 + 3;
            }
            _mesh.Clear();
            _mesh.vertices = v; _mesh.uv = uv; _mesh.colors = col; _mesh.triangles = tri;
            _mesh.RecalculateBounds();
        }

    }
}
