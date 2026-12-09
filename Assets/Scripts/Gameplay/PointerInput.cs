// Domino Spark: one-pointer input that works with the legacy Input Manager, and
// with the Input System package when it is installed and enabled. Touch and
// mouse are merged into a single primary pointer.

using UnityEngine;
#if ENABLE_INPUT_SYSTEM && DOMINO_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace DominoSpark.Gameplay
{
    public static class PointerInput
    {
        public struct State
        {
            public bool Down;      // pressed this frame
            public bool Held;      // currently pressed
            public bool Up;        // released this frame
            public Vector2 Position;
        }

        private static int lastFrame = -1;
        private static State cached;

        /// <summary>Android back button / Escape key.</summary>
        public static bool BackPressed()
        {
#if ENABLE_INPUT_SYSTEM && DOMINO_INPUT_SYSTEM
            var k = Keyboard.current;
            return k != null && k.escapeKey.wasPressedThisFrame;
#else
            return Input.GetKeyDown(KeyCode.Escape);
#endif
        }

        /// <summary>Single-touch mode for the legacy input manager.</summary>
        public static void ConfigureSingleTouch()
        {
#if !(ENABLE_INPUT_SYSTEM && DOMINO_INPUT_SYSTEM)
            Input.multiTouchEnabled = false;
#endif
        }

        public static State Read()
        {
            if (Time.frameCount == lastFrame) return cached;
            lastFrame = Time.frameCount;
            cached = Poll();
            return cached;
        }

#if ENABLE_INPUT_SYSTEM && DOMINO_INPUT_SYSTEM
        private static State Poll()
        {
            var s = new State();
            var ts = Touchscreen.current;
            if (ts != null && (ts.primaryTouch.press.isPressed || ts.primaryTouch.press.wasReleasedThisFrame))
            {
                var t = ts.primaryTouch;
                s.Down = t.press.wasPressedThisFrame;
                s.Held = t.press.isPressed;
                s.Up = t.press.wasReleasedThisFrame;
                s.Position = t.position.ReadValue();
                return s;
            }
            var m = Mouse.current;
            if (m != null)
            {
                s.Down = m.leftButton.wasPressedThisFrame;
                s.Held = m.leftButton.isPressed;
                s.Up = m.leftButton.wasReleasedThisFrame;
                s.Position = m.position.ReadValue();
            }
            return s;
        }
#else
        private static State Poll()
        {
            var s = new State();
            if (Input.touchCount > 0)
            {
                var t = Input.GetTouch(0);
                s.Down = t.phase == TouchPhase.Began;
                s.Up = t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled;
                s.Held = !s.Up;
                s.Position = t.position;
                return s;
            }
            s.Down = Input.GetMouseButtonDown(0);
            s.Held = Input.GetMouseButton(0);
            s.Up = Input.GetMouseButtonUp(0);
            s.Position = Input.mousePosition;
            return s;
        }
#endif
    }
}
