using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace KombiShift2.Gameplay
{
    // One place for driving and menu input: keyboard plus any connected gamepad (analogue triggers and stick).
    // Gamepad: RT throttle, LT brake/reverse, left stick steer, A handbrake/board, B look back, X repair,
    // Y end trip at terminal / restart from pause, View camera, Menu pause, LB/RB indicators,
    // d-pad up lights, right wipers, left cancel indicators, down reset onto the road, right stick look,
    // left-stick click horn, right-stick click HUD detail. Keyboard extras: Z hazards, H horn, F mirror, U HUD detail.
    public static class KombiInput
    {
        const float Deadzone = .12f;
#if ENABLE_INPUT_SYSTEM
        static Gamepad Pad => Gamepad.current;
        static float Axis(float value) => Mathf.Abs(value) < Deadzone ? 0f : value;
#endif
        static bool Key(KeyCode key) => Input.GetKey(key);
        static bool KeyDown(KeyCode key) => Input.GetKeyDown(key);

        public static float Throttle
        {
            get
            {
                float value = Key(KeyCode.W) || Key(KeyCode.UpArrow) ? 1f : 0f;
#if ENABLE_INPUT_SYSTEM
                if (Pad != null) value = Mathf.Max(value, Axis(Pad.rightTrigger.ReadValue()));
#endif
                return value;
            }
        }
        public static float Brake
        {
            get
            {
                float value = Key(KeyCode.S) || Key(KeyCode.DownArrow) ? 1f : 0f;
#if ENABLE_INPUT_SYSTEM
                if (Pad != null) value = Mathf.Max(value, Axis(Pad.leftTrigger.ReadValue()));
#endif
                return value;
            }
        }
        public static float Steer
        {
            get
            {
                float value = 0f;
                if (Key(KeyCode.A) || Key(KeyCode.LeftArrow)) value -= 1f;
                if (Key(KeyCode.D) || Key(KeyCode.RightArrow)) value += 1f;
#if ENABLE_INPUT_SYSTEM
                if (value == 0f && Pad != null) value = Axis(Pad.leftStick.ReadValue().x);
#endif
                return Mathf.Clamp(value, -1f, 1f);
            }
        }
        public static bool ThrottleHeld => Throttle > .2f;
        public static bool Handbrake => Key(KeyCode.Space) || Held(p => p.buttonSouth.isPressed);
        public static bool LookBack => Key(KeyCode.B) || Held(p => p.buttonEast.isPressed);
        public static bool PausePressed => KeyDown(KeyCode.Escape) || Pressed(p => p.startButton.wasPressedThisFrame);
        public static bool RestartPressed => KeyDown(KeyCode.R) || Pressed(p => p.buttonNorth.wasPressedThisFrame);
        public static bool EndTripPressed => KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter) || Pressed(p => p.buttonNorth.wasPressedThisFrame);
        public static bool RepairPressed => KeyDown(KeyCode.T) || Pressed(p => p.buttonWest.wasPressedThisFrame);
        public static bool CameraPressed => KeyDown(KeyCode.C) || Pressed(p => p.selectButton.wasPressedThisFrame);
        public static bool ResetPressed => KeyDown(KeyCode.Backspace) || Pressed(p => p.dpad.down.wasPressedThisFrame);
        public static bool LightsPressed => KeyDown(KeyCode.L) || Pressed(p => p.dpad.up.wasPressedThisFrame);
        public static bool WipersPressed => KeyDown(KeyCode.V) || Pressed(p => p.dpad.right.wasPressedThisFrame);
        public static bool LeftIndicatorPressed => KeyDown(KeyCode.Q) || Pressed(p => p.leftShoulder.wasPressedThisFrame);
        public static bool RightIndicatorPressed => KeyDown(KeyCode.E) || Pressed(p => p.rightShoulder.wasPressedThisFrame);
        public static bool CancelIndicatorsPressed => KeyDown(KeyCode.X) || Pressed(p => p.dpad.left.wasPressedThisFrame);
        public static bool HudDetailPressed => KeyDown(KeyCode.U) || Pressed(p => p.rightStickButton.wasPressedThisFrame);
        public static bool HazardPressed => KeyDown(KeyCode.Z);
        public static bool HornHeld => Key(KeyCode.H) || Held(p => p.leftStickButton.isPressed);
        public static bool MirrorPressed => KeyDown(KeyCode.F);
        // Menus.
        public static bool ConfirmPressed => KeyDown(KeyCode.Return) || KeyDown(KeyCode.KeypadEnter) || Pressed(p => p.buttonSouth.wasPressedThisFrame);
        public static bool BackPressed => KeyDown(KeyCode.Escape) || Pressed(p => p.buttonEast.wasPressedThisFrame);
        public static bool SecondaryPressed => Pressed(p => p.buttonWest.wasPressedThisFrame);
        public static bool TertiaryPressed => Pressed(p => p.buttonNorth.wasPressedThisFrame);
        public static int NavigateVertical => (KeyDown(KeyCode.DownArrow) || Pressed(p => p.dpad.down.wasPressedThisFrame) ? 1 : 0) - (KeyDown(KeyCode.UpArrow) || Pressed(p => p.dpad.up.wasPressedThisFrame) ? 1 : 0);
        public static int NavigateHorizontal => (KeyDown(KeyCode.RightArrow) || KeyDown(KeyCode.Tab) || Pressed(p => p.dpad.right.wasPressedThisFrame) ? 1 : 0) - (KeyDown(KeyCode.LeftArrow) || Pressed(p => p.dpad.left.wasPressedThisFrame) ? 1 : 0);
        // Camera look from the right stick, in degrees per second (mouse look is handled by the camera).
        public static Vector2 Look
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                if (Pad != null) { var v = Pad.rightStick.ReadValue(); return new Vector2(Axis(v.x), Axis(v.y)) * 140f; }
#endif
                return Vector2.zero;
            }
        }
        public static bool GamepadConnected
        {
            get
            {
#if ENABLE_INPUT_SYSTEM
                return Pad != null;
#else
                return false;
#endif
            }
        }
#if ENABLE_INPUT_SYSTEM
        static bool Held(System.Func<Gamepad, bool> read) => Pad != null && read(Pad);
        static bool Pressed(System.Func<Gamepad, bool> read) => Pad != null && read(Pad);
#else
        static bool Held(System.Func<object, bool> read) => false;
        static bool Pressed(System.Func<object, bool> read) => false;
#endif
    }
}
