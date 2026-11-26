// Index (and other SteamVR) controllers as a gamepad. The game only understands gamepads and the keyboard, so the mod
// reads the motion controllers through SteamVR Input (inputctions.json, rebindable in SteamVR's controller settings)
// and feeds them to the game as a virtual gamepad named "VR Controllers".
//
//   Left thumbstick  -> left stick (steer, menus)            Right thumbstick -> right stick (move the chase camera)
//   Right trigger    -> right trigger (accelerate)           Left trigger     -> left trigger (brake / reverse)
//   Right A          -> A / Cross (accept)                   Right B          -> B / Circle (back)
//   Left B           -> Start / Options (pause)              Right stick click-> recenter the view
//   Left A           -> Y / Triangle (switch camera view)
using System;
using System.IO;
using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using Valve.VR;

namespace SuperSpecVR
{
    internal static class VrGamepad
    {
        // GamepadState button bits
        private const int BtnNorth = 4, BtnEast = 5, BtnSouth = 6, BtnWest = 7, BtnLeftStick = 8, BtnRightStick = 9,
                          BtnLeftShoulder = 10, BtnRightShoulder = 11, BtnStart = 12, BtnSelect = 13;
        private const int EventSize = 24 + 28;   // StateEvent header (InputEvent 20 + format 4) + GamepadState (28)

        private static bool _ok;
        private static ulong _set;
        private static ulong _stickL, _stickR, _clickL, _clickR, _trigL, _trigR, _aL, _aR, _bL, _bR;
        private static VRActiveActionSet_t[] _active;
        private static InputDevice _pad;
        private static IntPtr _buf;
        private static bool _wasActive, _recenterHeld;
        private static readonly uint DigitalSize = (uint)Marshal.SizeOf(typeof(InputDigitalActionData_t));
        private static readonly uint AnalogSize = (uint)Marshal.SizeOf(typeof(InputAnalogActionData_t));
        private static readonly uint ActiveSetSize = (uint)Marshal.SizeOf(typeof(VRActiveActionSet_t));

        internal static bool RecenterRequested;

        public static void Init(string manifestPath)
        {
            try
            {
                var input = OpenVR.Input;
                if (input == null || !File.Exists(manifestPath)) { Plugin.L.LogWarning("VR controllers unavailable (no " + manifestPath + ")."); return; }
                var e = input.SetActionManifestPath(manifestPath);
                if (e != EVRInputError.None) { Plugin.L.LogWarning("SteamVR Input: SetActionManifestPath failed: " + e); return; }
                input.GetActionSetHandle("/actions/ssvr", ref _set);
                input.GetActionHandle("/actions/ssvr/in/stick_l", ref _stickL);
                input.GetActionHandle("/actions/ssvr/in/stick_r", ref _stickR);
                input.GetActionHandle("/actions/ssvr/in/stickclick_l", ref _clickL);
                input.GetActionHandle("/actions/ssvr/in/stickclick_r", ref _clickR);
                input.GetActionHandle("/actions/ssvr/in/trigger_l", ref _trigL);
                input.GetActionHandle("/actions/ssvr/in/trigger_r", ref _trigR);
                input.GetActionHandle("/actions/ssvr/in/a_l", ref _aL);
                input.GetActionHandle("/actions/ssvr/in/a_r", ref _aR);
                input.GetActionHandle("/actions/ssvr/in/b_l", ref _bL);
                input.GetActionHandle("/actions/ssvr/in/b_r", ref _bR);
                _active = new[] { new VRActiveActionSet_t { ulActionSet = _set } };
                if (_buf == IntPtr.Zero) _buf = Marshal.AllocHGlobal(EventSize);
                _ok = true;
                Plugin.L.LogInfo("VR controllers: SteamVR Input ready (" + manifestPath + ").");
            }
            catch (Exception ex) { Plugin.L.LogWarning("VR controllers unavailable: " + ex.Message); }
        }

        private static bool Digital(ulong h, out bool active)
        {
            var d = new InputDigitalActionData_t();
            bool ok = OpenVR.Input.GetDigitalActionData(h, ref d, DigitalSize, 0) == EVRInputError.None;
            active = ok && d.bActive;
            return active && d.bState;
        }

        private static Vector2 Analog(ulong h, out bool active)
        {
            var d = new InputAnalogActionData_t();
            bool ok = OpenVR.Input.GetAnalogActionData(h, ref d, AnalogSize, 0) == EVRInputError.None;
            active = ok && d.bActive;
            return active ? new Vector2(d.x, d.y) : Vector2.zero;
        }

        public static void Update()
        {
            if (!_ok) return;
            try
            {
                OpenVR.Input.UpdateActionState(_active, ActiveSetSize);
                Vector2 sl = Analog(_stickL, out bool actL), sr = Analog(_stickR, out bool actR);
                float tl = Analog(_trigL, out _).x, tr = Analog(_trigR, out _).x;
                bool aL = Digital(_aL, out _), aR = Digital(_aR, out _), bL = Digital(_bL, out _), bR = Digital(_bR, out _);
                bool cL = Digital(_clickL, out _), cR = Digital(_clickR, out _);
                bool active = actL || actR;   // a VR controller is on and bound

                if (cR && !_recenterHeld) RecenterRequested = true;
                _recenterHeld = cR;

                if (active && _pad == null)
                {
                    _pad = InputSystem.AddDevice("Gamepad", "VR Controllers");
                    Plugin.L.LogInfo("VR controllers connected as a gamepad (device " + _pad.deviceId + ").");
                }
                if (_pad == null) return;
                if (!active && !_wasActive) return;   // controllers off: leave the pad idle (released)
                _wasActive = active;

                uint buttons = 0;
                if (aR) buttons |= 1u << BtnSouth;
                if (bR) buttons |= 1u << BtnEast;
                if (aL) buttons |= 1u << BtnNorth;   // Y / Triangle: switch camera view
                if (bL) buttons |= 1u << BtnStart;
                if (cL) buttons |= 1u << BtnSelect;
                QueueState(buttons, sl, sr, tl, tr);
            }
            catch (Exception ex) { Plugin.L.LogWarning("VR controllers: " + ex.Message); _ok = false; }
        }

        // Writes a GamepadState event by hand (header + 28-byte state) and queues it for the game's input system.
        private static void QueueState(uint buttons, Vector2 left, Vector2 right, float lt, float rt) => QueueStateFor(_pad, buttons, left, right, lt, rt);

        internal static unsafe void QueueStateFor(InputDevice pad, uint buttons, Vector2 left, Vector2 right, float lt, float rt)
        {
            if (_buf == IntPtr.Zero) _buf = Marshal.AllocHGlobal(EventSize);
            byte* p = (byte*)_buf;
            for (int i = 0; i < EventSize; i++) p[i] = 0;
            // InputEvent: type 0, size 4, device 6, time 8, event id 16; then the state format at 20 and the state at 24.
            // FourCCs are stored as (c0 << 24 | c1 << 16 | c2 << 8 | c3).
            *(int*)(p + 0) = 0x53544154;                      // 'STAT'
            *(ushort*)(p + 4) = EventSize;
            *(ushort*)(p + 6) = (ushort)pad.deviceId;
            *(double*)(p + 8) = InputState.currentTime;
            *(int*)(p + 16) = 0;
            *(int*)(p + 20) = 0x47504144;                     // 'GPAD'
            *(uint*)(p + 24) = buttons;
            *(float*)(p + 28) = left.x; *(float*)(p + 32) = left.y;
            *(float*)(p + 36) = right.x; *(float*)(p + 40) = right.y;
            *(float*)(p + 44) = lt; *(float*)(p + 48) = rt;
            InputSystem.QueueEvent(new InputEventPtr((InputEvent*)p));
        }
    }
}
