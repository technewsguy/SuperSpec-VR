// SuperSpec Rallycross VR - BepInEx 6 (IL2CPP) plugin entry point.
using System;
using System.IO;
using System.Runtime.InteropServices;
using BepInEx;
using BepInEx.Configuration;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using Il2CppInterop.Runtime.Injection;
using UnityEngine;

namespace SuperSpecVR
{
    [BepInPlugin("superspecvr.mod", "SuperSpec Rallycross VR", Plugin.Version)]
    public class Plugin : BasePlugin
    {
        public const string Version = "0.1.0";
        internal static ManualLogSource L;
        internal static ConfigEntry<bool> EnableVR, DesktopUi;
        internal static ConfigEntry<float> MenuScale, RenderScale;
        internal static ConfigEntry<bool> PostProcessing, DesktopShowsGame, ChaseShadows;
        internal static ConfigEntry<float> HudSpread, UiWidth, UiDistance, UiHeight, UiFollowAngle;
        internal static ConfigEntry<UnityEngine.InputSystem.Key> KeyRecenter, KeyCamera;
        internal static ConfigEntry<bool> DevCommands, ChaseLevel, ChaseGameCamera, Mirrors, SideMirrors;
        internal static ConfigEntry<int> CameraView;
        internal static ConfigEntry<float> NearDistance, NearHeight, HoodForward, HoodHeight, HoodSide, CockpitShake;
        internal static ConfigEntry<int> ChaseShadowCascades;
        internal static ConfigEntry<float> ChaseShadowMinSize, ChaseShadowDistance, ChaseScale, ChaseDistance, ChaseHeight, ChasePitch, ChaseTurnSpeed;

        [DllImport("kernel32", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern IntPtr LoadLibrary(string path);

        public override void Load()
        {
            L = Log;
            EnableVR = Config.Bind("General", "EnableVR", true, "false = play the normal flat game.");
            ChaseScale = Config.Bind("View", "ChaseScale", 1f, "Chase view: how big you are relative to the track. 1 = your head moves 1:1 with the world (most comfortable); bigger = the cars look like toys, but head movement is amplified, which can cause motion sickness.");
            ChaseLevel = Config.Bind("View", "ChaseLevelHorizon", false, "With ChaseUsesGameCamera: true = keep the horizon level (look down with your head to see the car); false = tilt the view like the game's camera, so looking straight ahead shows the car.");
            ChaseGameCamera = Config.Bind("View", "ChaseUsesGameCamera", false, "true = ride with the game's own camera instead of following behind your car.");
            CameraView = Config.Bind("View", "CameraView", 0, "Race camera: 0 = far chase, 1 = near chase, 2 = windscreen (driver's view over the hood). Y / Triangle (left X/A on VR controllers, C on the keyboard) cycles through them.");
            NearDistance = Config.Bind("View", "NearDistance", 7f, "Near chase camera: distance behind the car (game meters). The right stick adjusts it in that view.");
            NearHeight = Config.Bind("View", "NearHeight", 2.8f, "Near chase camera: height above the car (game meters).");
            HoodForward = Config.Bind("View", "HoodForward", -0.04f, "Windscreen camera: how far forward of the car's middle (game meters). The right stick adjusts it in that view.");
            HoodHeight = Config.Bind("View", "HoodHeight", 0.69f, "Windscreen camera: height above the car's origin (game meters).");
            HoodSide = Config.Bind("View", "HoodSide", -0.33f, "Windscreen camera: sideways offset (game meters; negative = left seat, positive = right seat, 0 = middle).");
            CockpitShake = Config.Bind("View", "CockpitShake", 0.25f, "Windscreen view: how much of the game's body shake/rock you see from inside (0 = none, 1 = all of it). Your view itself stays steady; the car shakes around you.");
            SideMirrors = Config.Bind("View", "SideMirrors", false, "Windscreen view: reflective glass on the side mirrors (placed for the beetle; other cars' mirrors are elsewhere, so it may not line up).");
            Mirrors = Config.Bind("View", "Mirrors", true, "Windscreen view: mirror cameras for SideMirrors; false if you need the frame time.");
            ChaseDistance = Config.Bind("View", "ChaseDistance", 6f, "Far chase camera: distance behind the car (game meters). The right stick adjusts it in that view.");
            ChaseHeight = Config.Bind("View", "ChaseHeight", 2.5f, "Far chase camera: height above the car (game meters).");
            ChasePitch = Config.Bind("View", "ChasePitch", 10f, "Behind-the-car camera: how far it tips down towards the car (degrees; 0 = level horizon).");
            ChaseTurnSpeed = Config.Bind("View", "ChaseTurnSpeed", 3f, "Behind-the-car camera: how quickly it swings round after the car turns (lower = smoother, higher = tighter).");
            RenderScale = Config.Bind("Graphics", "RenderScale", 0.7f, "Eye image resolution relative to SteamVR's recommendation (lower = faster).");
            PostProcessing = Config.Bind("Graphics", "PostProcessing", false, "Use the game's post-processing in the headset. Its depth of field is focused for the game's own camera, so it blurs the table.");
            ChaseShadows = Config.Bind("Graphics", "ChaseShadows", true, "Chase view: draw shadows in the headset. With ShadowMinSize trimming the small props they stay within 90 fps on an RX 6600 XT; false saves a little more.");
            ChaseShadowMinSize = Config.Bind("Graphics", "ShadowMinSize", 1.5f, "Objects smaller than this (game meters, across their bounding box) stop casting shadows: grass, flowers, stones. Their shadows are barely visible but cost a lot drawn for two eyes. 0 = leave the game's shadows alone.");
            ChaseShadowDistance = Config.Bind("Graphics", "ChaseShadowDistance", 40f, "Chase view: shadows are drawn up to this far (game meters). The game uses 90; less is faster. 0 = the game's.");
            ChaseShadowCascades = Config.Bind("Graphics", "ChaseShadowCascades", 1, "Chase view: shadow cascades (1-4; fewer is faster, the game's count is the maximum).");
            DesktopShowsGame = Config.Bind("Graphics", "DesktopShowsGameCamera", false, "true = the desktop window keeps the game's own race camera (costs about half the frame rate); false = it shows the left eye.");
            MenuScale = Config.Bind("Camera", "MenuScale", 1f, "Outside races you stand where the game's camera is; bigger = the scene looks smaller.");
            HudSpread = Config.Bind("UI", "HudSpread", 1.4f, "In races, the HUD's corner and edge elements (timer, positions, minimap) sit this many times farther from the middle of your view, at their normal size, so they don't cover the track. 1 = like the flat game. Up to 3 (restart after changing).");
            UiWidth = Config.Bind("UI", "Width", 1.6f, "Width of the floating menu/HUD screen (meters).");
            UiDistance = Config.Bind("UI", "Distance", 1.4f, "Distance of the floating screen from your head (meters).");
            UiHeight = Config.Bind("UI", "VerticalOffset", 0.05f, "Height of the floating screen relative to eye level (meters).");
            UiFollowAngle = Config.Bind("UI", "FollowAngle", 35f, "When you look more than this many degrees away, the screen turns to face you again.");
            DesktopUi = Config.Bind("UI", "ShowOnDesktop", true, "Also show the menus and HUD in the desktop window.");
            KeyRecenter = Config.Bind("Keys", "Recenter", UnityEngine.InputSystem.Key.F8, "Recenter the VR view.");
            KeyCamera = Config.Bind("Keys", "CameraView", UnityEngine.InputSystem.Key.C, "Cycle the race camera (far chase, near chase, bumper).");
            DevCommands = Config.Bind("Debug", "DevCommands", false, "Development only: run test commands from BepInEx\\ssvr_cmd.txt (see DevPad.cs).");
            if (!EnableVR.Value) { L.LogInfo("EnableVR=false: flat game."); return; }

            // openvr_api.dll ships next to this plugin; load it so the C# bindings' DllImport("openvr_api") finds it.
            string dir = Path.GetDirectoryName(typeof(Plugin).Assembly.Location);
            if (LoadLibrary(Path.Combine(dir, "openvr_api.dll")) == IntPtr.Zero) L.LogError("Couldn't load openvr_api.dll from " + dir);

            ClassInjector.RegisterTypeInIl2Cpp<VrRenderer>();
            var go = new GameObject("SSVR_Renderer");
            UnityEngine.Object.DontDestroyOnLoad(go);
            go.hideFlags = HideFlags.HideAndDontSave;
            go.AddComponent<VrRenderer>();
            L.LogInfo("SuperSpec Rallycross VR " + Version + " loaded.");
            CheckSteamVRSection();
        }

        // Steam drops the game from SteamVR's VR library tab when Valve updates its store info. If so, the uninstaller
        // copy waits in the background for Steam to close and lists it again (see installer\SteamVRTag.cs).
        private static void CheckSteamVRSection()
        {
            var t = new System.Threading.Thread(() =>
            {
                try
                {
                    if (Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Wine") != null) return;
                    if (SteamVRTag.IsTagged() != false) return;
                    string helper = Path.Combine(Paths.GameRootPath, "SuperSpec-VR Uninstall.exe");
                    if (!File.Exists(helper)) return;
                    SteamVRTag.StartWaiter(helper);
                    L.LogInfo("Steam dropped the game from SteamVR's VR tab; it's listed again after Steam closes.");
                }
                catch (Exception e) { L.LogWarning("Steam VR tab check failed: " + e.Message); }
            });
            t.IsBackground = true; t.Start();
        }
    }
}
