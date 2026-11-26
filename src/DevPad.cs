// Development aid: drives a virtual gamepad from a command file, so menus and races can be tested without anyone at
// the controls (synthetic Windows key presses don't reach Unity's Input System).
// Only with [Debug] DevCommands = true in the config. Write lines to BepInEx\ssvr_cmd.txt; the mod runs them in order and deletes the file:
//   a / b / x / y / start / select / up / down / left / right   tap that button (0.15 s)
//   hold <seconds> <rt> <lt> <steer>                            hold triggers (0..1) and steering (-1..1)
//   rhold <seconds> <x> <y>                                     hold the right stick
//   urp [key value]                                             log / change pipeline settings (see UrpTweaks)
//   wait <seconds>                                              pause
//   shot                                                        F12 screenshot (VR stereo + desktop)
//   look <pitch> [yaw]                                          pretend the head is at the recentered spot looking this way
//   look off                                                    use the real head pose again (automatic 3 s after the script ends)
//   eyeshadows on|off                                           performance experiment
//   desktop game|eye                                            what the desktop window shows in races
//   follow on|off                                               put the eyes exactly at the game's camera (debugging)
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;

namespace SuperSpecVR
{
    internal static class DevPad
    {
        private const int BtnNorth = 4, BtnEast = 5, BtnSouth = 6, BtnWest = 7, BtnStart = 12, BtnSelect = 13;
        private const int DpadUp = 0, DpadDown = 1, DpadLeft = 2, DpadRight = 3;
        private static readonly Queue<string> _q = new Queue<string>();
        private static InputDevice _pad;
        private static float _until, _next, _lastCmd;
        private static uint _buttons;
        private static Vector2 _left, _right;
        private static float _lt, _rt;
        internal static bool ShotRequested, HudDump, RebuildCockpit;
        private static float ShotAt = -1f;
        internal static Quaternion? LookOverride;
        internal static Vector3 LookPos;   // with look: head offset (m) from the recentered spot
        internal static bool Follow, Magenta, NoEyeShadows;
        internal static bool? DesktopGame;

        private static string CmdFile => Path.Combine(BepInEx.Paths.BepInExRootPath, "ssvr_cmd.txt");

        public static void Update()
        {
            if (!Plugin.DevCommands.Value) return;
            float now = Time.realtimeSinceStartup;
            if (now >= _next && _q.Count == 0)
            {
                _next = now + 0.25f;
                try
                {
                    if (File.Exists(CmdFile))
                    {
                        foreach (var l in File.ReadAllLines(CmdFile)) if (l.Trim().Length > 0) _q.Enqueue(l.Trim());
                        File.Delete(CmdFile);
                    }
                }
                catch (Exception e) { Plugin.L.LogWarning("Dev commands: " + e.Message); }
            }
            if (ShotAt > 0f && now >= ShotAt) { ShotAt = -1f; ShotRequested = true; }
            if (now < _until) { Send(); return; }
            if (_buttons != 0 || _left != Vector2.zero || _right != Vector2.zero || _lt != 0f || _rt != 0f) { _buttons = 0; _left = _right = Vector2.zero; _lt = _rt = 0f; Send(); _until = now + 0.1f; return; }
            if (_q.Count == 0)
            {
                // "look" is for unattended screenshots only: once the script is done, give the head back to whoever is
                // wearing the headset.
                if (LookOverride.HasValue && now > _lastCmd + 3f) { LookOverride = null; Plugin.L.LogInfo("Dev script done: real head tracking again."); }
                return;
            }
            _lastCmd = now;
            string cmd = _q.Dequeue();
            Plugin.L.LogInfo("Dev command: " + cmd);
            var p = cmd.Split(' ');
            float F(int i, float d) => p.Length > i && float.TryParse(p[i], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v) ? v : d;
            switch (p[0])
            {
                case "a": Tap(1u << BtnSouth); break;
                case "b": Tap(1u << BtnEast); break;
                case "x": Tap(1u << BtnWest); break;
                case "y": Tap(1u << BtnNorth); break;
                case "camview": Plugin.CameraView.Value = (int)F(1, 0f); break;
                case "hood": Plugin.HoodForward.Value = F(1, Plugin.HoodForward.Value); Plugin.HoodHeight.Value = F(2, Plugin.HoodHeight.Value); Plugin.HoodSide.Value = F(3, Plugin.HoodSide.Value); break;
                case "start": Tap(1u << BtnStart); break;
                case "select": Tap(1u << BtnSelect); break;
                case "up": Tap(1u << DpadUp); break;
                case "down": Tap(1u << DpadDown); break;
                case "left": Tap(1u << DpadLeft); break;
                case "right": Tap(1u << DpadRight); break;
                case "hold": _rt = F(2, 0f); _lt = F(3, 0f); _left = new Vector2(F(4, 0f), 0f); _until = now + F(1, 1f); Send(); break;
                case "rhold": _right = new Vector2(F(2, 0f), F(3, 0f)); _until = now + F(1, 1f); Send(); break;
                case "casters": UrpTweaks.Casters(); break;
                case "trim": Plugin.L.LogInfo("Trimmed " + UrpTweaks.TrimCasters(F(1, 1.5f)) + " shadow casters."); break;
                case "urp": if (p.Length > 2) UrpTweaks.Set(p[1], p[2]); else UrpTweaks.Log(); break;
                case "wait": _until = now + F(1, 1f); break;
                case "shot": ShotRequested = true; break;
                case "cage": { var v = new float[7]; for (int i = 0; i < 7; i++) v[i] = F(i + 1, 0f); Cockpit.CageTune = v; RebuildCockpit = true; break; }
                case "status":   // show/hide a HUD status message: status Status_FinalLap on|off
                    foreach (var o in UnityEngine.Object.FindObjectsOfType(Il2CppInterop.Runtime.Il2CppType.Of<RectTransform>()))
                    { var t = o.TryCast<RectTransform>(); if (t != null && p.Length > 1 && t.name == p[1]) t.gameObject.SetActive(p.Length < 3 || p[2] != "off"); }
                    break;
                case "mirror": Cockpit.MirrorOffset = new Vector3(F(1, 0f), F(2, 0f), F(3, 0f)); break;
                case "hud": HudDump = true; break;
                case "mirrors": Plugin.Mirrors.Value = p.Length < 2 || p[1] != "off"; break;
                case "bodycheck": VrRenderer.s_bodyCheck = (int)F(1, 10f); break;
                case "steershot": _left = new Vector2(F(1, 0f), 0f); _until = now + 0.6f; Send(); ShotAt = now + 0.4f; break;
                case "follow": Follow = p.Length < 2 || p[1] != "off"; break;
                case "eyeshadows": NoEyeShadows = p.Length > 1 && p[1] == "off"; break;
                case "desktop": DesktopGame = p.Length > 1 && p[1] == "game"; break;
                case "magenta": Magenta = p.Length < 2 || p[1] != "off"; break;
                case "look": LookOverride = p.Length > 1 && p[1] == "off" ? (Quaternion?)null : Quaternion.Euler(F(1, 0f), F(2, 0f), 0f); LookPos = new Vector3(F(3, 0f), F(4, 0f), F(5, 0f)); break;
                default: Plugin.L.LogWarning("Unknown dev command: " + cmd); break;
            }
        }

        private static void Tap(uint b) { _buttons = b; _until = Time.realtimeSinceStartup + 0.15f; Send(); }

        private static void Send()
        {
            if (_pad == null) { _pad = InputSystem.AddDevice("Gamepad", "SSVR Dev Pad"); Plugin.L.LogInfo("Dev pad added (device " + _pad.deviceId + ")."); }
            VrGamepad.QueueStateFor(_pad, _buttons, _left, _right, _lt, _rt);
        }
    }
}
