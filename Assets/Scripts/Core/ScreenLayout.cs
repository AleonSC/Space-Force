using UnityEngine;
// These two answer for the simulated phone in the editor's Device Simulator, and are the ordinary ones elsewhere.
using Application = UnityEngine.Device.Application;
using Screen = UnityEngine.Device.Screen;

namespace Orbital.Core
{
    /// <summary>
    /// What kind of screen the game is on: a computer or tablet with the full interface, or a phone with the compact one,
    /// and how much of its edges a camera cutout or rounded corner takes. All lengths are in canvas units.
    /// </summary>
    public static class ScreenLayout
    {
        /// <summary>Smallest canvas each interface fits on. The canvas grows in one direction to match the screen's shape.</summary>
        private static readonly Vector2 Full = new Vector2(1920f, 1080f), Small = new Vector2(1240f, 560f);
        /// <summary>Screens less high than this (mm) get the compact interface.</summary>
        private const float SmallScreen = 125f;
        /// <summary>A usual phone (mm). Larger ones show more, instead of the same things larger.</summary>
        private const float Phone = 72f;
        private const float MaxGrowth = 1.25f;
        /// <summary>Fingers are not still: a touch that moves less than this (mm) is still a tap.</summary>
        private const float TapSlop = 1.8f;

        /// <summary>A phone or tablet: controls are worded for fingers, and hints about keys are left out.</summary>
        public static bool Touch { get; private set; }
        /// <summary>The interface for small screens.</summary>
        public static bool Compact { get; private set; }

        /// <summary>The canvas is at least this large in both directions.</summary>
        public static Vector2 Reference { get; private set; } = Full;
        /// <summary>Parts of the canvas to keep clear at each edge.</summary>
        public static float Left { get; private set; }
        public static float Right { get; private set; }
        public static float Top { get; private set; }
        public static float Bottom { get; private set; }

        /// <summary>
        /// Height of the screen for things that are drawn a number of pixels large. A phone counts as a coarse screen,
        /// because its own pixels are too fine to see.
        /// </summary>
        public static float PixelHeight => Mathf.Max(1f, Compact ? Mathf.Min(Screen.height, 640f) : Screen.height);

        /// <summary>How far (pixels) a finger or the mouse may move before a press becomes a drag.</summary>
        public static float DragThreshold => Touch ? Mathf.Max(10f, TapSlop / _height * Mathf.Min(Screen.width, Screen.height)) : 10f;

        private static float _height = Phone; // mm
        private static Vector2Int _size;
        private static Rect _safe;

        /// <summary>Finds out what the game runs on. Once, at the start, before anything changes the resolution.</summary>
        public static void Init()
        {
            Touch = Application.isMobilePlatform;
            float width = Mathf.Max(Screen.width, Screen.height), height = Mathf.Min(Screen.width, Screen.height), dpi = Screen.dpi;
            _height = dpi > 0f ? height / dpi * 25.4f : Phone;
            // No tablet is this long, so then the density is wrong, as on some devices.
            if (_height >= SmallScreen && width > 1.9f * height) _height = Phone;
            Compact = Touch && _height < SmallScreen;
            _size = default;
            Refresh();
            TouchInput.Reset(Touch);
        }

        /// <summary>Follows changes of the screen (turned around, folded open). True if anything is different now.</summary>
        public static bool Refresh()
        {
            var size = new Vector2Int(Screen.width, Screen.height);
            var safe = Screen.safeArea;
            if (size.x <= 0 || size.y <= 0 || size == _size && safe == _safe) return false;
            _size = size;
            _safe = safe;
            safe = Rect.MinMaxRect(Mathf.Max(0, safe.xMin), Mathf.Max(0, safe.yMin), Mathf.Min(size.x, safe.xMax), Mathf.Min(size.y, safe.yMax));
            if (!Touch || safe.width < size.x * 0.5f || safe.height < size.y * 0.5f) safe = new Rect(0, 0, size.x, size.y);
            var smallest = Compact ? Small * Mathf.Clamp(_height / Phone, 1f, MaxGrowth) : Full;
            Reference = new Vector2(smallest.x * size.x / safe.width, smallest.y * size.y / safe.height);
            float unit = Mathf.Max(Reference.x / size.x, Reference.y / size.y); // canvas units in a pixel
            Left = safe.xMin * unit;
            Right = (size.x - safe.xMax) * unit;
            Bottom = safe.yMin * unit;
            Top = (size.y - safe.yMax) * unit;
            return true;
        }
    }
}
