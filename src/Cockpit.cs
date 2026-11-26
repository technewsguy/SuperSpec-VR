// A simple cockpit for the windscreen (driver's seat) view, built from basic shapes: steering wheel that turns with
// your steering, dashboard, and an instrument pod with speed and rev gauges. The car models have no interior, and
// everything is drawn with copies of the player car's own toon material (cel shading + black outline), so the
// shapes match the game's look. It hangs off the driver's head position, so it fits every car.
using System;
using UnityEngine;

namespace SuperSpecVR
{
    internal class Cockpit
    {
        private readonly GameObject _root;
        private readonly Transform _wheelSpin, _speedNeedle, _rpmNeedle, _cage, _lat;
        public readonly float SeatX;   // driver seat centre, car space (negative = left)
        public readonly System.Collections.Generic.List<Camera> MirrorCams = new System.Collections.Generic.List<Camera>();
        private Transform _rearGlass;
        private readonly Transform[] _mirrorGlass = new Transform[2];
        private readonly Vector3[] _mirrorBase = new Vector3[2];
        internal static Vector3 MirrorOffset = Vector3.zero;
        internal static float[] CageTune;   // dev tuning (left mirror; the right one is mirrored)
        private Transform _gps, _strip, _joker, _notice, _countdown;
        private Mesh _gpsMesh, _stripMesh, _jokerMesh, _noticeMesh, _countdownMesh;
        private Material _gpsMat, _stripMat, _jokerMat, _noticeMat, _countdownMat;
        private int _mirrorTurn;
        private readonly Material _dark, _dash, _face, _needle, _accent, _shell, _fabric;

        public GameObject Root => _root;

        public Cockpit(Transform car, Material template, Color bodyColor, int layer, Bounds body)
        {
            _dark = Mat(template, new Color(0.13f, 0.13f, 0.15f), 15f);
            _dash = Mat(template, new Color(0.22f, 0.22f, 0.25f), 20f);
            _face = Mat(template, new Color(0.95f, 0.95f, 0.92f), 8f);
            _needle = Mat(template, new Color(1f, 0.25f, 0.1f), 0f);
            _accent = Mat(template, bodyColor, 12f);
            _shell = Mat(template, new Color(0.08f, 0.08f, 0.09f), 15f);
            _fabric = Mat(template, new Color(0.30f, 0.30f, 0.33f), 0f);

            _root = new GameObject("SSVR_Cockpit");
            _root.transform.SetParent(car, false);
            // Heights and depths below are relative to your head; sideways positions are the car's (x = 0 is its
            // middle), via this node.
            _lat = Node("Lateral", _root.transform, Vector3.zero, Quaternion.identity);
            const float seatW = 0.52f;
            float legX = body.extents.x * 0.76f;
            SeatX = -Mathf.Max(seatW / 2f + 0.07f, legX - 0.03f - seatW / 2f);   // out to the cage
            float inner = 2f * legX - 0.06f;   // width inside the cage: dash, footwell and floor stay inside the body

            // Steering wheel: pivot tilted like a real column (top leans away from you), spinning part inside it.
            var wheel = Node("Wheel", _lat, new Vector3(SeatX, -0.22f, 0.40f), Quaternion.Euler(25f, 0f, 0f));
            _wheelSpin = Node("Spin", wheel, Vector3.zero, Quaternion.identity);
            var rim = new GameObject("Rim");
            rim.transform.SetParent(_wheelSpin, false);
            rim.AddComponent<MeshFilter>().sharedMesh = Torus(0.17f, 0.022f, 20, 6);
            Finish(rim.AddComponent<MeshRenderer>(), _dark);
            Box("SpokeL", _wheelSpin, new Vector3(-0.085f, 0f, 0.005f), new Vector3(0.17f, 0.03f, 0.018f), Quaternion.identity, _dark);
            Box("SpokeR", _wheelSpin, new Vector3(0.085f, 0f, 0.005f), new Vector3(0.17f, 0.03f, 0.018f), Quaternion.identity, _dark);
            Box("SpokeD", _wheelSpin, new Vector3(0f, -0.085f, 0.005f), new Vector3(0.03f, 0.17f, 0.018f), Quaternion.identity, _dark);
            Cyl("Hub", _wheelSpin, new Vector3(0f, 0f, 0f), 0.09f, 0.03f, Quaternion.Euler(90f, 0f, 0f), _accent);
            Box("Mark", _wheelSpin, new Vector3(0f, 0.17f, -0.01f), new Vector3(0.02f, 0.035f, 0.05f), Quaternion.identity, _accent);   // top-centre stripe
            Cyl("Column", wheel, new Vector3(0f, 0f, 0.16f), 0.045f, 0.28f, Quaternion.Euler(90f, 0f, 0f), _dark);

            // Dashboard across the car, in front of the wheel, and the instrument pod behind the wheel.
            // Shallow enough to stay behind the windscreen base and under the hood line (it showed through outside).
            Box("Dash", _lat, new Vector3(0f, -0.325f, 0.595f), new Vector3(inner - 0.06f, 0.15f, 0.19f), Quaternion.identity, _dash);
            Box("Footwell", _lat, new Vector3(0f, -0.55f, 0.67f), new Vector3(inner - 0.06f, 0.34f, 0.05f), Quaternion.Euler(-20f, 0f, 0f), _dark);
            // Instrument pod behind the wheel, its face turned to the driver's eyes (which are above it).
            var podPos = new Vector3(SeatX, -0.21f, 0.62f);
            var pod = Node("Pod", _lat, podPos, Quaternion.LookRotation(new Vector3(0f, podPos.y, podPos.z)));
            Box("PodBox", pod, Vector3.zero, new Vector3(0.36f, 0.12f, 0.09f), Quaternion.identity, _dash);
            _speedNeedle = Gauge("Speed", pod, new Vector3(-0.085f, 0f, -0.047f));
            _rpmNeedle = Gauge("Rpm", pod, new Vector3(0.085f, 0f, -0.047f));

            // Bucket seats: yours under you (you see its bolsters looking down), an empty one with a harness beside you.
            Box("Floor", _lat, new Vector3(0f, -0.74f, 0.12f), new Vector3(inner - 0.06f, 0.03f, 1.0f), Quaternion.identity, _dark);   // hides the wheels below
            Box("Tunnel", _lat, new Vector3(0f, -0.66f, 0.35f), new Vector3(0.12f, 0.14f, 0.8f), Quaternion.identity, _dash);
            Seat("DriverSeat", _lat, new Vector3(SeatX, -0.62f, 0.02f), seatW, false);
            Seat("PassengerSeat", _lat, new Vector3(-SeatX, -0.62f, 0.02f), seatW, true);

            // Roll cage, in the car's space (sized from the body), under the root so it shakes with the cockpit.
            _cage = Node("Cage", _root.transform, Vector3.zero, Quaternion.identity);
            Cage(_cage, body, Mat(template, Color.Lerp(bodyColor, Color.white, 0.15f), 12f));
            if (Plugin.SideMirrors.Value) { Mirror(0, -1f, body); Mirror(1, 1f, body); }

            // GPS screen in the middle of the dash (the game's minimap) and the race standings strip on the passenger side.
            _gps = Screen("Gps", new Vector3(0f, -0.185f, 0.60f), Quaternion.Euler(18f, 12f, 0f), out _gpsMesh, out _gpsMat);
            Box("GpsBezel", _gps, new Vector3(0f, 0f, 0.012f), new Vector3(1.12f, 1.14f, 0.02f), Quaternion.identity, _dark);   // scaled with the screen
            // Glovebox spot: flat on the dash's rear face (box centre z 0.66, depth 0.32 -> face at 0.50), passenger side.
            _strip = Screen("Standings", new Vector3(-SeatX + 0.09f, -0.31f, 0.497f), Quaternion.identity, out _stripMesh, out _stripMat);
            // The race info box (lap time, laps, joker, position) where a car stereo would be: on the dash face, centre console.
            _joker = Screen("InfoBox", new Vector3(0.05f, -0.31f, 0.496f), Quaternion.identity, out _jokerMesh, out _jokerMat);
            // Notifications (status messages, countdown) along the top of the windscreen, far enough out to read easily.
            var noticePos = new Vector3(SeatX, 0.30f, 1.2f);
            _notice = Screen("Notices", noticePos, Quaternion.LookRotation(new Vector3(0f, noticePos.y, noticePos.z)), out _noticeMesh, out _noticeMat);
            _countdown = Screen("Countdown", noticePos, Quaternion.LookRotation(new Vector3(0f, noticePos.y, noticePos.z)), out _countdownMesh, out _countdownMat);
            foreach (var m in new[] { _noticeMat, _countdownMat })   // drawn over the car body (it sits out past the windscreen)
            {
                m.SetFloat("unity_GUIZTestMode", (float)UnityEngine.Rendering.CompareFunction.Always);
                m.renderQueue = 4000;
            }

            // Fewer draw calls: everything that doesn't move becomes one mesh per material.
            var skip = new System.Collections.Generic.HashSet<IntPtr> { wheel.Pointer, _speedNeedle.Pointer, _rpmNeedle.Pointer, _gps.Pointer, _strip.Pointer, _notice.Pointer, _countdown.Pointer, _joker.Pointer };
            foreach (var g in _mirrorGlass) if (g != null) skip.Add(g.parent.Pointer);
            if (_rearGlass != null) skip.Add(_rearGlass.Pointer);
            int before = Combine(_lat, skip) + Combine(_cage, skip);
            Plugin.L.LogInfo("Cockpit: merged " + before + " static parts.");

            SetLayer(_root.transform, layer);
        }

        // Head = the driver camera position in the car's space; steer -1..1; speed/rpm 0..1.
        public void Update(Vector3 head, float steer, float speed01, float rpm01)
        {
            _root.transform.localPosition = head;
            _root.transform.localRotation = Quaternion.identity;
            _cage.localPosition = -head;   // the cage belongs to the car, not to where your seat is
            _lat.localPosition = new Vector3(-head.x, 0f, 0f);
            // Mirrors: each camera renders every other frame (one small extra view per frame).
            for (int i = 0; i < 2; i++)
                if (_mirrorGlass[i] != null)
                {
                    var m = _mirrorGlass[i].parent;
                    m.localPosition = _mirrorBase[i] + new Vector3(i == 0 ? MirrorOffset.x : -MirrorOffset.x, MirrorOffset.y, MirrorOffset.z);
                    // The glass turns to face your eyes, so it covers the mirror's face as you see it.
                    Vector3 toGlass = m.localPosition - head;
                    if (toGlass.sqrMagnitude > 1e-4f) _mirrorGlass[i].localRotation = Quaternion.LookRotation(toGlass);
                }
            // Mirrors take turns with one rest frame: at most one extra (small) view per frame.
            _mirrorTurn = (_mirrorTurn + 1) % (MirrorCams.Count + 1);
            for (int i = 0; i < MirrorCams.Count; i++) if (MirrorCams[i] != null) MirrorCams[i].enabled = i == _mirrorTurn;
            if (_rearGlass != null)
            {
                Vector3 toGlass = _rearGlass.localPosition - head;
                if (toGlass.sqrMagnitude > 1e-4f) _rearGlass.localRotation = Quaternion.LookRotation(toGlass);
            }
            _wheelSpin.localRotation = Quaternion.Euler(0f, 0f, -Mathf.Clamp(steer, -1f, 1f) * 120f);
            _speedNeedle.localRotation = Quaternion.Euler(0f, 0f, 120f - 240f * Mathf.Clamp01(speed01));
            _rpmNeedle.localRotation = Quaternion.Euler(0f, 0f, 120f - 240f * Mathf.Clamp01(rpm01));
        }

        public void SetActive(bool on) { if (_root.activeSelf != on) _root.SetActive(on); }

        // What the dash screens show: a texture and the part of it (uv). Height sets the screen size in meters.
        public void SetGps(Texture tex, Rect uv) => Show(_gps, _gpsMesh, _gpsMat, tex, uv, 0.12f);
        public void SetStandings(Texture tex, Rect uv) => Show(_strip, _stripMesh, _stripMat, tex, uv, 0.06f);
        public void SetInfo(Texture tex, Rect uv) => Show(_joker, _jokerMesh, _jokerMat, tex, uv, 0.14f);
        // The status and countdown panels span the whole screen; their text sits in the middle half.
        public void SetNotices(Texture tex, Rect uv) => Show(_notice, _noticeMesh, _noticeMat, tex, MiddleHalf(uv), 0.2f);
        public void SetCountdown(Texture tex, Rect uv) => Show(_countdown, _countdownMesh, _countdownMat, tex, MiddleHalf(uv), 0.24f);
        private static Rect MiddleHalf(Rect r) => r.width > 0f ? new Rect(r.x + r.width * 0.25f, r.y, r.width * 0.5f, r.height) : r;

        private static void Show(Transform t, Mesh mesh, Material mat, Texture tex, Rect uv, float height)
        {
            bool on = tex != null && uv.width > 0.001f && uv.height > 0.001f;
            if (t.gameObject.activeSelf != on) t.gameObject.SetActive(on);
            if (!on) return;
            if (mat.mainTexture != tex) mat.mainTexture = tex;
            mesh.uv = new[] { new Vector2(uv.xMin, uv.yMin), new Vector2(uv.xMin, uv.yMax), new Vector2(uv.xMax, uv.yMax), new Vector2(uv.xMax, uv.yMin) };
            float aspect = uv.width * tex.width / Mathf.Max(1f, uv.height * tex.height);
            t.localScale = new Vector3(height * aspect, height, 1f);
        }

        private Transform Screen(string name, Vector3 pos, Quaternion rot, out Mesh mesh, out Material mat, Transform parent = null)
        {
            var t = Node(name, parent ?? _lat, pos, rot);
            mesh = new Mesh { name = "SSVR_" + name };
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f) };
            mesh.uv = new[] { Vector2.zero, Vector2.up, Vector2.one, Vector2.right };
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            var q = new GameObject("Glass");
            q.transform.SetParent(t, false);
            q.AddComponent<MeshFilter>().sharedMesh = mesh;
            mat = new Material(Shader.Find("UI/Default"));
            var r = q.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            t.gameObject.SetActive(false);
            return t;
        }

        // ---- shapes ----

        private Transform Gauge(string name, Transform parent, Vector3 pos)
        {
            var g = Node(name, parent, pos, Quaternion.identity);
            Cyl("Face", g, Vector3.zero, 0.13f, 0.01f, Quaternion.Euler(90f, 0f, 0f), _face);
            Cyl("Bezel", g, new Vector3(0f, 0f, 0.004f), 0.145f, 0.012f, Quaternion.Euler(90f, 0f, 0f), _dark);
            var pivot = Node("Needle", g, new Vector3(0f, 0f, -0.008f), Quaternion.identity);
            Box("Bar", pivot, new Vector3(0f, 0.03f, 0f), new Vector3(0.008f, 0.06f, 0.004f), Quaternion.identity, _needle);
            return pivot;
        }

        // Rally bucket seat: low cushion between bolsters, a reclined shell back with tall side wings, a headrest with
        // side wings and harness slots; optionally a 4-point harness lying on it.
        private void Seat(string name, Transform parent, Vector3 pos, float w, bool harness)
        {
            var seat = Node(name, parent, pos, Quaternion.identity);
            Box("Cushion", seat, new Vector3(0f, 0f, 0.02f), new Vector3(w - 0.08f, 0.08f, 0.44f), Quaternion.Euler(-6f, 0f, 0f), _fabric);
            Box("Base", seat, new Vector3(0f, -0.07f, 0.0f), new Vector3(w, 0.07f, 0.48f), Quaternion.identity, _shell);
            Box("BolsterL", seat, new Vector3(-w / 2f + 0.03f, 0.05f, 0.02f), new Vector3(0.07f, 0.14f, 0.46f), Quaternion.identity, _shell);
            Box("BolsterR", seat, new Vector3(w / 2f - 0.03f, 0.05f, 0.02f), new Vector3(0.07f, 0.14f, 0.46f), Quaternion.identity, _shell);

            var back = Node("Back", seat, new Vector3(0f, -0.02f, -0.22f), Quaternion.Euler(-14f, 0f, 0f));   // reclined
            Box("Shell", back, new Vector3(0f, 0.38f, -0.03f), new Vector3(w, 0.78f, 0.06f), Quaternion.identity, _shell);
            Box("Pad", back, new Vector3(0f, 0.3f, 0.01f), new Vector3(w - 0.12f, 0.5f, 0.04f), Quaternion.identity, _fabric);
            Box("WingL", back, new Vector3(-w / 2f + 0.035f, 0.26f, 0.05f), new Vector3(0.07f, 0.48f, 0.18f), Quaternion.identity, _shell);
            Box("WingR", back, new Vector3(w / 2f - 0.035f, 0.26f, 0.05f), new Vector3(0.07f, 0.48f, 0.18f), Quaternion.identity, _shell);
            Box("HeadL", back, new Vector3(-0.13f, 0.66f, 0.06f), new Vector3(0.05f, 0.2f, 0.18f), Quaternion.identity, _shell);
            Box("HeadR", back, new Vector3(0.13f, 0.66f, 0.06f), new Vector3(0.05f, 0.2f, 0.18f), Quaternion.identity, _shell);
            Box("HeadPad", back, new Vector3(0f, 0.68f, 0.01f), new Vector3(0.2f, 0.16f, 0.04f), Quaternion.identity, _fabric);
            Box("Stripe", back, new Vector3(0f, 0.775f, -0.03f), new Vector3(w, 0.03f, 0.065f), Quaternion.identity, _accent);
            Box("SlotL", back, new Vector3(-0.07f, 0.56f, 0.012f), new Vector3(0.06f, 0.025f, 0.05f), Quaternion.identity, _dark);
            Box("SlotR", back, new Vector3(0.07f, 0.56f, 0.012f), new Vector3(0.06f, 0.025f, 0.05f), Quaternion.identity, _dark);
            if (!harness) return;
            // Shoulder straps from the slots down the backrest, lap belt across the cushion, a buckle in the middle.
            Box("StrapL", back, new Vector3(-0.06f, 0.33f, 0.04f), new Vector3(0.045f, 0.46f, 0.012f), Quaternion.Euler(0f, 0f, -4f), _accent);
            Box("StrapR", back, new Vector3(0.06f, 0.33f, 0.04f), new Vector3(0.045f, 0.46f, 0.012f), Quaternion.Euler(0f, 0f, 4f), _accent);
            Box("LapBelt", seat, new Vector3(0f, 0.05f, -0.1f), new Vector3(w - 0.1f, 0.012f, 0.05f), Quaternion.Euler(-6f, 0f, 0f), _accent);
            Box("Buckle", seat, new Vector3(0f, 0.06f, -0.1f), new Vector3(0.07f, 0.02f, 0.07f), Quaternion.identity, _face);
        }

        // Tubes follow the inside of a typical hatchback shell: main hoop behind the seats, front pillars up the
        // windscreen edges, roof rails, X door bars, rear stays. Proportions come from the body's bounding box.
        private void Cage(Transform t, Bounds b, Material m)
        {
            float hx = b.extents.x, len = b.size.z;
            // Fitted on the beetle so the front bars follow the windscreen pillars (proportions carry to the other cars).
            // Checked from two head positions, so the bars sit on the inner edge of the pillars in 3D, not just from one spot.
            float legX = hx * 0.78f, topX = hx * 0.573f, doorX = legX;   // door bars in line with the legs, inside the door skins
            float yTop = b.max.y - 0.12f, yFoot = b.min.y + 0.32f, yDash = yFoot + 0.49f, yShoulder = yTop - 0.16f;
            float zHoop = b.center.z - 0.22f * len, zRoof = b.center.z + 0.073f * len, zDash = b.center.z + 0.161f * len, zRear = b.center.z - 0.4f * len;
            // Dev tuning (car space, absolute): zRoof, zDash, topX, legX, yTop, yDash, zHoop.
            var o = CageTune;
            if (o != null && o.Length >= 7)
            {
                if (o[0] != 0f) zRoof = o[0]; if (o[1] != 0f) zDash = o[1]; if (o[2] != 0f) topX = o[2]; if (o[3] != 0f) legX = o[3];
                if (o[4] != 0f) yTop = o[4]; if (o[5] != 0f) yDash = o[5]; if (o[6] != 0f) zHoop = o[6];
                doorX = legX; yShoulder = yTop - 0.16f;
            }
            Plugin.L.LogInfo(string.Format("Cage: zRoof {0:F2} zDash {1:F2} topX {2:F2} legX {3:F2} yTop {4:F2} yDash {5:F2} zHoop {6:F2} (body {7} size {8})",
                zRoof, zDash, topX, legX, yTop, yDash, zHoop, b.center.ToString("F2"), b.size.ToString("F2")));
            for (int side = -1; side <= 1; side += 2)
            {
                float s = side;
                // Main hoop leg + shoulder bend.
                Tube(t, new Vector3(s * legX, yFoot, zHoop), new Vector3(s * legX, yShoulder, zHoop), m);
                Tube(t, new Vector3(s * legX, yShoulder, zHoop), new Vector3(s * topX, yTop, zHoop), m);
                // Front pillar: footwell leg, then up along the windscreen edge to the roof.
                Tube(t, new Vector3(s * legX, yFoot, zDash), new Vector3(s * legX, yDash, zDash), m);
                Tube(t, new Vector3(s * legX, yDash, zDash), new Vector3(s * topX, yTop, zRoof), m);
                // Roof rail.
                Tube(t, new Vector3(s * topX, yTop, zRoof), new Vector3(s * topX, yTop, zHoop), m);
                // X door bars.
                Tube(t, new Vector3(s * doorX, yFoot + 0.08f, zDash - 0.05f), new Vector3(s * doorX, yDash - 0.02f, zHoop + 0.05f), m);
                Tube(t, new Vector3(s * doorX, yDash - 0.02f, zDash - 0.05f), new Vector3(s * doorX, yFoot + 0.08f, zHoop + 0.05f), m);
                // Rear stay.
                Tube(t, new Vector3(s * topX, yTop, zHoop), new Vector3(s * legX * 0.9f, yFoot + 0.15f, zRear), m);
            }
            Tube(t, new Vector3(-topX, yTop, zHoop), new Vector3(topX, yTop, zHoop), m);     // hoop top
            Tube(t, new Vector3(-topX, yTop, zRoof), new Vector3(topX, yTop, zRoof), m);     // windscreen header
            Tube(t, new Vector3(-legX, yFoot + 0.05f, zHoop), new Vector3(topX, yTop, zHoop), m);   // hoop diagonal
        }

        // Side mirror on the outside of the windscreen pillar: a glass showing a small camera looking back along the
        // car (flipped, as a mirror is), in a dark housing.
        private void Mirror(int i, float side, Bounds b)
        {
            Vector3 pos = new Vector3(side * b.extents.x * 0.98f, b.min.y + 0.62f * b.size.y, b.center.z + 0.17f * b.size.z);
            Vector3 back = new Vector3(side * 0.12f, -0.02f, -1f).normalized;   // what it shows: behind, a little outwards
            var m = Node("Mirror" + i, _cage, pos, Quaternion.identity);
            var rt = new RenderTexture(384, 224, 16, RenderTextureFormat.ARGB32);
            rt.name = "SSVR_Mirror" + i;
            rt.Create();
            var camGo = new GameObject("SSVR_MirrorCam" + i);
            camGo.transform.SetParent(m, false);
            camGo.transform.localRotation = Quaternion.LookRotation(back);
            var cam = camGo.AddComponent<Camera>();
            cam.targetTexture = rt;
            cam.fieldOfView = 18f;
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 100f;
            // Small things (default layer props, crowd) only up close: a mirror is small, far detail is wasted.
            var cull = new float[32];
            for (int l = 0; l < 32; l++) cull[l] = 100f;
            cull[0] = 30f;
            cam.layerCullDistances = cull;
            cam.layerCullSpherical = true;
            cam.depth = 40f;   // before the eyes
            cam.useOcclusionCulling = false;
            cam.allowMSAA = false;
            cam.stereoTargetEye = StereoTargetEyeMask.None;
            MirrorCams.Add(cam);
            // Glass faces roughly back towards the driver; the housing sits behind it.
            var glass = Node("Glass", m, Vector3.zero, Quaternion.LookRotation(new Vector3(side * 0.35f, 0f, 1f)));
            var quad = new GameObject("Quad");
            quad.transform.SetParent(glass, false);
            quad.transform.localScale = new Vector3(0.15f, 0.09f, 1f);
            var mesh = new Mesh();
            mesh.vertices = new[] { new Vector3(-0.5f, -0.5f, 0f), new Vector3(-0.5f, 0.5f, 0f), new Vector3(0.5f, 0.5f, 0f), new Vector3(0.5f, -0.5f, 0f) };
            mesh.uv = new[] { new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(0f, 1f), new Vector2(0f, 0f) };   // flipped left-right
            mesh.colors = new[] { Color.white, Color.white, Color.white, Color.white };
            mesh.triangles = new[] { 0, 1, 2, 0, 2, 3 };
            mesh.RecalculateBounds();
            quad.AddComponent<MeshFilter>().sharedMesh = mesh;
            var mat = new Material(Shader.Find("UI/Default"));
            mat.mainTexture = rt;
            var r = quad.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mirrorGlass[i] = glass;
            _mirrorBase[i] = pos;
        }

        // Merges every MeshRenderer under node (except the skipped subtrees) into one mesh per material, parented to node.
        private static int Combine(Transform node, System.Collections.Generic.HashSet<IntPtr> skip)
        {
            var byMat = new System.Collections.Generic.Dictionary<IntPtr, System.Collections.Generic.List<CombineInstance>>();
            var mats = new System.Collections.Generic.Dictionary<IntPtr, Material>();
            var parts = new System.Collections.Generic.List<GameObject>();
            Matrix4x4 toNode = node.worldToLocalMatrix;
            Collect(node, node, skip, byMat, mats, parts, toNode);
            foreach (var kv in byMat)
            {
                var mesh = new Mesh { name = "SSVR_CockpitMerged" };
                mesh.indexFormat = UnityEngine.Rendering.IndexFormat.UInt32;
                mesh.CombineMeshes(kv.Value.ToArray(), true, true);
                var go = new GameObject("Merged");
                go.transform.SetParent(node, false);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                Finish(go.AddComponent<MeshRenderer>(), mats[kv.Key]);
            }
            foreach (var go in parts) UnityEngine.Object.Destroy(go);
            return parts.Count;
        }

        private static void Collect(Transform t, Transform node, System.Collections.Generic.HashSet<IntPtr> skip,
            System.Collections.Generic.Dictionary<IntPtr, System.Collections.Generic.List<CombineInstance>> byMat,
            System.Collections.Generic.Dictionary<IntPtr, Material> mats, System.Collections.Generic.List<GameObject> parts, Matrix4x4 toNode)
        {
            if (skip.Contains(t.Pointer)) return;
            var mf = t.GetComponent<MeshFilter>();
            var mr = t.GetComponent<MeshRenderer>();
            if (t != node && mf != null && mr != null && mf.sharedMesh != null && mr.sharedMaterial != null)
            {
                var m = mr.sharedMaterial;
                if (!byMat.TryGetValue(m.Pointer, out var list)) { byMat[m.Pointer] = list = new System.Collections.Generic.List<CombineInstance>(); mats[m.Pointer] = m; }
                list.Add(new CombineInstance { mesh = mf.sharedMesh, transform = toNode * t.localToWorldMatrix });
                parts.Add(t.gameObject);
            }
            for (int i = 0; i < t.childCount; i++) Collect(t.GetChild(i), node, skip, byMat, mats, parts, toNode);
        }

        private const float TubeDia = 0.045f;
        private static void Tube(Transform parent, Vector3 a, Vector3 b, Material m)
        {
            Vector3 d = b - a;
            if (d.sqrMagnitude < 1e-6f) return;
            Prim(PrimitiveType.Cylinder, "Tube", parent, (a + b) * 0.5f, new Vector3(TubeDia, d.magnitude * 0.5f, TubeDia), Quaternion.FromToRotation(Vector3.up, d), m);
            Prim(PrimitiveType.Sphere, "Joint", parent, a, Vector3.one * TubeDia, Quaternion.identity, m);
            Prim(PrimitiveType.Sphere, "Joint", parent, b, Vector3.one * TubeDia, Quaternion.identity, m);
        }

        private static Transform Node(string name, Transform parent, Vector3 pos, Quaternion rot)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            return go.transform;
        }

        private static void Box(string name, Transform parent, Vector3 pos, Vector3 size, Quaternion rot, Material m)
            => Prim(PrimitiveType.Cube, name, parent, pos, size, rot, m);

        // Unity's cylinder is 2 units tall along Y: scale y = length / 2.
        private static void Cyl(string name, Transform parent, Vector3 pos, float diameter, float length, Quaternion rot, Material m)
            => Prim(PrimitiveType.Cylinder, name, parent, pos, new Vector3(diameter, length * 0.5f, diameter), rot, m);

        private static void Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Quaternion rot, Material m)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            var col = go.GetComponent<Collider>();
            if (col != null) UnityEngine.Object.DestroyImmediate(col);   // never touch the car's physics
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            go.transform.localScale = scale;
            Finish(go.GetComponent<MeshRenderer>(), m);
        }

        private static void Finish(MeshRenderer r, Material m)
        {
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = true;
        }

        private static Material Mat(Material template, Color c, float outline)
        {
            var m = new Material(template);
            m.name = "SSVR_Cockpit";
            if (m.HasProperty("_AlbedoColor")) m.SetColor("_AlbedoColor", c);
            if (m.HasProperty("_RenderFace")) m.SetFloat("_RenderFace", 2f);
            if (m.HasProperty("_OutlineSize")) m.SetFloat("_OutlineSize", outline);
            m.SetShaderPassEnabled("MKToonOutline", outline > 0f);
            foreach (var pass in new[] { "UniversalForwardOnly", "UniversalForward", "DepthOnly", "DepthNormals" }) m.SetShaderPassEnabled(pass, true);
            return m;
        }

        private static void SetLayer(Transform t, int layer)
        {
            t.gameObject.layer = layer;
            for (int i = 0; i < t.childCount; i++) SetLayer(t.GetChild(i), layer);
        }

        // A ring around the local Z axis (faces the driver), low-poly to match the game.
        private static Mesh Torus(float radius, float tube, int segments, int sides)
        {
            var verts = new Vector3[segments * sides];
            var normals = new Vector3[segments * sides];
            var tris = new int[segments * sides * 6];
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var dir = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f);
                for (int j = 0; j < sides; j++)
                {
                    float b = j * Mathf.PI * 2f / sides;
                    var n = dir * Mathf.Cos(b) + Vector3.forward * Mathf.Sin(b);
                    verts[i * sides + j] = dir * radius + n * tube;
                    normals[i * sides + j] = n;
                }
            }
            int k = 0;
            for (int i = 0; i < segments; i++)
                for (int j = 0; j < sides; j++)
                {
                    int a0 = i * sides + j, a1 = i * sides + (j + 1) % sides;
                    int b0 = ((i + 1) % segments) * sides + j, b1 = ((i + 1) % segments) * sides + (j + 1) % sides;
                    tris[k++] = a0; tris[k++] = b0; tris[k++] = a1;
                    tris[k++] = a1; tris[k++] = b0; tris[k++] = b1;
                }
            var mesh = new Mesh { name = "SSVR_WheelRim" };
            mesh.vertices = verts;
            mesh.normals = normals;
            mesh.triangles = tris;
            mesh.RecalculateBounds();
            return mesh;
        }
    }
}
