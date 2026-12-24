using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace Orbital.Core
{
    /// <summary>
    /// Keyboard and mouse for the whole game, through whichever input backend the project has switched on
    /// (Project Settings > Player > Active Input Handling): the Input System, or the older Input Manager.
    /// </summary>
    public static class GameInput
    {
#if ENABLE_INPUT_SYSTEM
        public static bool Held(KeyCode key) => TryKey(key, out var k) && k.isPressed;
        public static bool Down(KeyCode key) => TryKey(key, out var k) && k.wasPressedThisFrame;
        public static bool Up(KeyCode key) => TryKey(key, out var k) && k.wasReleasedThisFrame;

        public static Vector2 MousePosition => Mouse.current != null ? Mouse.current.position.ReadValue() : new Vector2(-1f, -1f);
        /// <summary>Wheel notches this frame, up positive.</summary>
        public static float Scroll => Mouse.current != null ? Mathf.Clamp(Mouse.current.scroll.ReadValue().y, -3f, 3f) : 0f;

        /// <summary>Left or right mouse button held.</summary>
        public static bool DragHeld => Mouse.current != null && (Mouse.current.leftButton.isPressed || Mouse.current.rightButton.isPressed);
        /// <summary>Left or right mouse button pressed this frame.</summary>
        public static bool DragStarted => Mouse.current != null &&
            (Mouse.current.leftButton.wasPressedThisFrame || Mouse.current.rightButton.wasPressedThisFrame);

        /// <summary>Middle mouse button (the wheel) held.</summary>
        public static bool OrbitHeld => Mouse.current != null && Mouse.current.middleButton.isPressed;
        /// <summary>Middle mouse button pressed this frame.</summary>
        public static bool OrbitStarted => Mouse.current != null && Mouse.current.middleButton.wasPressedThisFrame;

        private static bool TryKey(KeyCode code, out UnityEngine.InputSystem.Controls.KeyControl control)
        {
            var key = Map(code);
            var keyboard = Keyboard.current;
            control = keyboard != null && key != Key.None ? keyboard[key] : null;
            return control != null;
        }

        private static Key Map(KeyCode code)
        {
            if (code >= KeyCode.A && code <= KeyCode.Z) return Key.A + (code - KeyCode.A);
            if (code >= KeyCode.Alpha1 && code <= KeyCode.Alpha9) return Key.Digit1 + (code - KeyCode.Alpha1);
            switch (code)
            {
                case KeyCode.Space: return Key.Space;
                case KeyCode.Escape: return Key.Escape;
                case KeyCode.Tab: return Key.Tab;
                case KeyCode.Return: return Key.Enter;
                case KeyCode.KeypadEnter: return Key.NumpadEnter;
                case KeyCode.LeftShift: return Key.LeftShift;
                case KeyCode.RightShift: return Key.RightShift;
                case KeyCode.LeftBracket: return Key.LeftBracket;
                case KeyCode.RightBracket: return Key.RightBracket;
                case KeyCode.Semicolon: return Key.Semicolon;
                case KeyCode.Quote: return Key.Quote;
                case KeyCode.Comma: return Key.Comma;
                case KeyCode.Period: return Key.Period;
                case KeyCode.Minus: return Key.Minus;
                case KeyCode.Equals: return Key.Equals;
                default: return Key.None;
            }
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        public static bool Held(KeyCode key) => Input.GetKey(key);
        public static bool Down(KeyCode key) => Input.GetKeyDown(key);
        public static bool Up(KeyCode key) => Input.GetKeyUp(key);

        public static Vector2 MousePosition => Input.mousePosition;
        public static float Scroll => Input.mouseScrollDelta.y;
        public static bool DragHeld => Input.GetMouseButton(0) || Input.GetMouseButton(1);
        public static bool DragStarted => Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1);
        public static bool OrbitHeld => Input.GetMouseButton(2);
        public static bool OrbitStarted => Input.GetMouseButtonDown(2);
#else
        public static bool Held(KeyCode key) => false;
        public static bool Down(KeyCode key) => false;
        public static bool Up(KeyCode key) => false;
        public static Vector2 MousePosition => new Vector2(-1f, -1f);
        public static float Scroll => 0f;
        public static bool DragHeld => false;
        public static bool DragStarted => false;
        public static bool OrbitHeld => false;
        public static bool OrbitStarted => false;
#endif
    }
}
