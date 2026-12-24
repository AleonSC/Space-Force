using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.EnhancedTouch;
using FingerTouch = UnityEngine.InputSystem.EnhancedTouch.Touch;
#endif

namespace Orbital.Core
{
    /// <summary>
    /// Fingers on the screen, through the same input backend as <see cref="GameInput"/>. A finger that comes down on the
    /// interface belongs to it until it is lifted; the others move the view: one drags, two drag and pinch, and short
    /// touches are taps. Worked out once a frame, when first asked.
    /// </summary>
    public static class TouchInput
    {
        /// <summary>Longest a tap lasts, and longest between the two of a double tap (seconds).</summary>
        private const float TapTime = 0.35f, DoubleTapTime = 0.35f;

        private struct Finger
        {
            public int id;
            public Vector2 start, at, moved;
            public float since;
            public bool onUi, strayed, ended, seen;
        }

        private static readonly List<Finger> Fingers = new List<Finger>(10);
        private static readonly List<RaycastResult> Hits = new List<RaycastResult>();
        private static PointerEventData _pointer;
        private static EventSystem _pointerFor;
        private static int _frame = -1, _count;
        private static bool _active, _began, _several, _tapped, _doubleTapped;
        private static Vector2 _drag, _tapAt, _lastTapAt, _mouse;
        private static float _pinch = 1f, _lastTap = -1f;

        /// <summary>The player is using fingers, not a mouse. Moving a mouse ends it.</summary>
        public static bool Active { get { Poll(); return _active; } }
        /// <summary>A finger is on the screen, on the interface or beside it.</summary>
        public static bool Down { get { Poll(); return Fingers.Count > 0; } }
        /// <summary>A finger came down this frame.</summary>
        public static bool Began { get { Poll(); return _began; } }
        /// <summary>A finger that is down has moved too far to be pressing something.</summary>
        public static bool Strayed
        {
            get
            {
                Poll();
                foreach (var f in Fingers) if (f.strayed) return true;
                return false;
            }
        }

        /// <summary>Fingers that move the view.</summary>
        public static int Count { get { Poll(); return _count; } }
        /// <summary>How far they moved the view this frame (pixels).</summary>
        public static Vector2 Drag { get { Poll(); return _drag; } }
        /// <summary>How much further apart two of them are than last frame (1 = the same).</summary>
        public static float Pinch { get { Poll(); return _pinch; } }
        /// <summary>The view was tapped twice in the same place.</summary>
        public static bool DoubleTapped { get { Poll(); return _doubleTapped; } }

        /// <summary>The view was tapped this frame, at <paramref name="at"/> (pixels).</summary>
        public static bool Tapped(out Vector2 at)
        {
            Poll();
            at = _tapAt;
            return _tapped;
        }

        public static void Reset(bool active)
        {
            Fingers.Clear();
            _active = active;
            _frame = -1;
            _lastTap = -1f;
            _mouse = GameInput.MousePosition;
        }

        private static void Poll()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            for (int i = Fingers.Count - 1; i >= 0; i--)
            {
                var f = Fingers[i];
                if (f.ended) { Fingers.RemoveAt(i); continue; }
                f.seen = false;
                Fingers[i] = f;
            }
            if (Fingers.Count == 0) _several = false;
            _began = _tapped = _doubleTapped = false;
            Read();
            for (int i = Fingers.Count - 1; i >= 0; i--)
                if (!Fingers[i].seen) Fingers.RemoveAt(i); // gone without a word, such as when the game was in the background

            var mouse = GameInput.MousePosition;
            if (Fingers.Count > 0) _active = true;
            else if ((mouse - _mouse).sqrMagnitude > 4f) _active = false;
            _mouse = mouse;
            MoveView();
        }

        private static void MoveView()
        {
            _drag = Vector2.zero;
            _pinch = 1f;
            _count = 0;
            Finger a = default, b = default;
            foreach (var f in Fingers)
            {
                if (f.onUi) continue;
                if (++_count == 1) a = f;
                else if (_count == 2) b = f;
            }
            if (_count >= 2)
            {
                _several = true;
                _drag = (a.moved + b.moved) * 0.5f;
                float now = (a.at - b.at).magnitude, before = (a.at - a.moved - b.at + b.moved).magnitude;
                if (now > 1f && before > 1f) _pinch = now / before;
            }
            else if (_count == 1)
            {
                if (a.strayed || _several) _drag = a.moved;
                else if (a.ended && Time.unscaledTime - a.since < TapTime) Tap(a.at);
            }
        }

        private static void Tap(Vector2 at)
        {
            _tapped = true;
            _tapAt = at;
            float now = Time.unscaledTime;
            _doubleTapped = _lastTap >= 0f && now - _lastTap < DoubleTapTime && (at - _lastTapAt).magnitude < ScreenLayout.DragThreshold * 4f;
            _lastTap = _doubleTapped ? -1f : now;
            _lastTapAt = at;
        }

        private static void Track(int id, Vector2 at, bool began, bool ended)
        {
            int i = Fingers.Count - 1;
            while (i >= 0 && Fingers[i].id != id) i--;
            if (i >= 0 && began) { Fingers.RemoveAt(i); i = -1; } // the number of a finger that was lifted is used again
            if (i < 0)
            {
                _began = true;
                i = Fingers.Count;
                Fingers.Add(new Finger { id = id, start = at, at = at, since = Time.unscaledTime, onUi = OnUi(at) });
            }
            var f = Fingers[i];
            f.seen = true;
            f.moved = at - f.at;
            f.at = at;
            f.ended = ended;
            f.strayed |= (at - f.start).magnitude > ScreenLayout.DragThreshold;
            Fingers[i] = f;
        }

        private static bool OnUi(Vector2 at)
        {
            var events = EventSystem.current;
            if (events == null) return false;
            if (_pointerFor != events) _pointer = new PointerEventData(_pointerFor = events);
            _pointer.position = at;
            Hits.Clear();
            events.RaycastAll(_pointer, Hits);
            return Hits.Count > 0;
        }

#if ENABLE_INPUT_SYSTEM
        private static void Read()
        {
            if (Touchscreen.current == null) return;
            if (!EnhancedTouchSupport.enabled) EnhancedTouchSupport.Enable();
            foreach (var t in FingerTouch.activeTouches) Track(t.touchId, t.screenPosition, t.began, t.ended);
        }
#elif ENABLE_LEGACY_INPUT_MANAGER
        private static void Read()
        {
            for (int i = 0; i < Input.touchCount; i++)
            {
                var t = Input.GetTouch(i);
                Track(t.fingerId, t.position, t.phase == TouchPhase.Began, t.phase == TouchPhase.Ended || t.phase == TouchPhase.Canceled);
            }
        }
#else
        private static void Read() { }
#endif
    }
}
