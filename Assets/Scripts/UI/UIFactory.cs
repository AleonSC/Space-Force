using Orbital.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Builds the interface from code (no prefabs, no inspector wiring): glass panels, cut-corner plates with outlines
    /// and glows, buttons that react to the pointer, icons, meters and gauges, in one palette.
    /// </summary>
    public static class UIFactory
    {
        // Palette. One colour per meaning: cyan = selected/info, amber = launch/cost, green = healthy, red = danger.
        public static readonly Color Clear = new Color(0, 0, 0, 0);
        public static readonly Color GlassColor = Hex(0x0A1424, 0.96f);
        public static readonly Color RowColor = Hex(0x122036, 0.62f);
        public static readonly Color SelectedRowColor = Hex(0x16405E, 0.72f);
        public static readonly Color LineColor = Hex(0x2B3D5A, 0.75f);
        public static readonly Color StrongLineColor = Hex(0x3C5478, 0.85f);
        public static readonly Color TrackColor = Hex(0x1B2A44, 0.9f);
        public static readonly Color SegmentColor = Hex(0x0C1728, 0.75f);
        public static readonly Color SegmentOnColor = Hex(0x1E4E70, 0.85f);
        public static readonly Color TextColor = Hex(0xEAF2FC);
        public static readonly Color DimTextColor = Hex(0xB3C2D8);
        public static readonly Color LabelColor = Hex(0x8AA0C0);
        public static readonly Color Cyan = Hex(0x4FD8FF);
        public static readonly Color Gold = Hex(0xFFD27A);
        public static readonly Color Amber = Hex(0xFF9A2E);
        public static readonly Color Green = Hex(0x5CF0AE);
        public static readonly Color Red = Hex(0xFF5F5F);
        public static readonly Color Ink = Hex(0x1C0F02); // text on amber and gold

        public static Color Hex(int rgb, float alpha = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

        public static Color Alpha(Color c, float a) => new Color(c.r, c.g, c.b, a);

        public static Canvas CreateCanvas(Transform parent)
        {
            var go = new GameObject("UI Canvas");
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = ScreenLayout.Reference;
            // Never smaller than the reference in either direction, so the panels cannot collide on odd aspect ratios.
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        /// <summary>Creates an EventSystem if none exists, reading from the same input backend as <see cref="Core.GameInput"/>.</summary>
        public static void EnsureEventSystem()
        {
            if (Object.FindAnyObjectByType<EventSystem>() != null) return;
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
#if ENABLE_INPUT_SYSTEM
            go.AddComponent<UnityEngine.InputSystem.UI.InputSystemUIInputModule>();
#else
            go.AddComponent<StandaloneInputModule>();
#endif
        }

        // ------------------------------------------------------------------ placing

        public static RectTransform Rect(string name, Transform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            return (RectTransform)go.transform;
        }

        /// <summary>Anchors to the parent's top-left and places at (x, y) pixels down/right with size (w, h).</summary>
        public static RectTransform Place(RectTransform rt, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0, 1);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>Pins to one point of the parent (0..1), with the same point as pivot, moved by (x, y) and sized (w, h).</summary>
        public static RectTransform Pin(RectTransform rt, Vector2 point, float x, float y, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = rt.pivot = point;
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        /// <summary>Stretches to fill the parent with the given insets.</summary>
        public static RectTransform Stretch(RectTransform rt, float left = 0, float top = 0, float right = 0, float bottom = 0)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        // ------------------------------------------------------------------ shapes

        /// <summary>A plain rectangle (or any other sprite).</summary>
        public static Image Panel(string name, Transform parent, Color color, Sprite sprite = null, bool clickable = false)
        {
            var img = Rect(name, parent).gameObject.AddComponent<Image>();
            img.sprite = sprite != null ? sprite : UITheme.White;
            img.type = img.sprite.border.sqrMagnitude > 0 ? Image.Type.Sliced : Image.Type.Simple;
            img.color = color;
            img.raycastTarget = clickable;
            return img;
        }

        /// <summary>A plate with two cut corners.</summary>
        public static Image Plate(string name, Transform parent, Color color, UITheme.Cut cut = UITheme.Cut.Small, bool clickable = false) =>
            Panel(name, parent, color, UITheme.Plate(cut), clickable);

        /// <summary>A frosted-glass panel with a lit top edge and an outline. Blocks clicks from reaching the scene.</summary>
        public static Image Glass(string name, Transform parent, UITheme.Cut cut = UITheme.Cut.Large, bool clickable = true)
        {
            var img = Plate(name, parent, GlassColor, cut, clickable);
            img.material = UITheme.Glass;
            Shade(img, new Color(1.55f, 1.5f, 1.45f), new Color(0.72f, 0.74f, 0.8f));
            Border(img, Hex(0x5B86B8, 0.42f), cut);
            return img;
        }

        /// <summary>Outline of a plate: recolour the returned image to restyle it.</summary>
        public static Image Border(Graphic plate, Color color, UITheme.Cut cut = UITheme.Cut.Small)
        {
            var img = Panel("Border", plate.transform, color, UITheme.Frame(cut));
            Stretch(img.rectTransform);
            return img;
        }

        /// <summary>Light spilling out around a plate: recolour the returned image to turn it up or down.</summary>
        public static Image Glow(Graphic plate, Color color, UITheme.Cut cut = UITheme.Cut.Small)
        {
            var img = Panel("Glow", plate.transform, color, UITheme.Glow(cut));
            const float r = -UITheme.GlowReach;
            Stretch(img.rectTransform, r, r, r, r);
            return img;
        }

        /// <summary>Multiplies a graphic's colour from top to bottom.</summary>
        public static void Shade(Graphic g, Color top, Color bottom)
        {
            var s = g.gameObject.AddComponent<VerticalShade>();
            s.top = top;
            s.bottom = bottom;
        }

        public static Image Glyph(string name, Transform parent, Icon icon, Color color) => Panel(name, parent, color, UIIcons.Get(icon));

        // ------------------------------------------------------------------ text

        /// <summary>Body text.</summary>
        public static TextMeshProUGUI Text(string name, Transform parent, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft, string initial = "") =>
            MakeText(name, parent, UIFonts.Body, size, color, align, initial);

        /// <summary>Titles and big numbers.</summary>
        public static TextMeshProUGUI Display(string name, Transform parent, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft, string initial = "") =>
            MakeText(name, parent, UIFonts.Display, size, color, align, initial);

        /// <summary>Small spaced-out capitals above a section or a figure.</summary>
        public static TextMeshProUGUI Label(string name, Transform parent, string text, float size = 12f)
        {
            var t = MakeText(name, parent, UIFonts.Display, size, LabelColor, TextAlignmentOptions.TopLeft, text);
            t.characterSpacing = 9;
            return t;
        }

        private static TextMeshProUGUI MakeText(string name, Transform parent, TMP_FontAsset font, float size, Color color,
            TextAlignmentOptions align, string initial)
        {
            var tmp = Rect(name, parent).gameObject.AddComponent<TextMeshProUGUI>();
            if (font != null) tmp.font = font;
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            tmp.richText = true;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.text = Wording.For(initial);
            return tmp;
        }

        // ------------------------------------------------------------------ controls

        /// <summary>A plate that can be clicked: brightens under the pointer and dips when pressed.</summary>
        public static Button Button(string name, Transform parent, Color color, UnityAction onClick, out Image background,
            UITheme.Cut cut = UITheme.Cut.Small)
        {
            background = Plate(name, parent, color, cut, true);
            var button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            var colors = button.colors;
            colors.normalColor = colors.highlightedColor = colors.pressedColor = colors.selectedColor = Color.white; // PointerFeedback does these
            colors.disabledColor = new Color(0.42f, 0.44f, 0.5f, 0.75f);
            button.colors = colors;
            var nav = button.navigation;
            nav.mode = Navigation.Mode.None; // arrow keys and Tab belong to the game
            button.navigation = nav;
            background.gameObject.AddComponent<PointerFeedback>().Init(button, cut);
            if (onClick != null)
            {
                var control = background.gameObject;
                button.onClick.AddListener(() => { if (!Tip.WasRead(control)) onClick(); });
            }
            if (ScreenLayout.Touch) background.raycastPadding = Vector4.one * -3f; // fingers are not precise
            // Deselect after clicking, otherwise Space (the Launch hotkey) would also "submit" this button again.
            button.onClick.AddListener(ClearSelection);
            return button;
        }

        private static void ClearSelection()
        {
            var es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(null);
        }

        /// <summary>Dark cover that slides off a plate as a cooldown elapses (see <see cref="SetCover"/>).</summary>
        public static Image Cover(Transform parent, Color color, UITheme.Cut cut = UITheme.Cut.Small)
        {
            var cover = Plate("Cover", parent, color, cut);
            Stretch(cover.rectTransform);
            SetCover(cover, 0f);
            return cover;
        }

        /// <summary>Shows the cover over the right-hand <paramref name="share"/> (0..1) of its plate.</summary>
        public static void SetCover(Image cover, float share)
        {
            share = Mathf.Clamp01(share);
            bool on = share > 0.002f;
            if (cover.enabled != on) cover.enabled = on;
            var rt = cover.rectTransform;
            if (on && Mathf.Abs(rt.anchorMin.x - (1f - share)) > 0.001f) rt.anchorMin = new Vector2(1f - share, 0f);
        }
    }

    /// <summary>A labelled on/off button: icon, name, shortcut key; lights up in its accent colour while on.</summary>
    public sealed class ToggleChip
    {
        public readonly RectTransform Root;
        private readonly Image _bg, _border, _icon;
        private readonly Color _accent;

        public ToggleChip(Transform parent, string label, string key, Icon icon, Color accent, UnityAction onClick)
        {
            _accent = accent;
            UIFactory.Button(label, parent, UIFactory.SegmentColor, onClick, out _bg);
            Root = _bg.rectTransform;
            _border = UIFactory.Border(_bg, UIFactory.StrongLineColor);
            _icon = UIFactory.Glyph("Icon", Root, icon, UIFactory.DimTextColor);
            UIFactory.Pin(_icon.rectTransform, new Vector2(0, 0.5f), 11, 0, 19, 19);
            var t = UIFactory.Text("Label", Root, 14.5f, UIFactory.TextColor, TextAlignmentOptions.Midline,
                label + (ScreenLayout.Touch ? "" : " <size=12><color=#8AA0C0>[" + key + "]</color></size>"));
            t.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(t.rectTransform, 32, 0, 6, 0);
        }

        /// <summary>For small screens: the name in small letters under the icon.</summary>
        public ToggleChip(Transform parent, string label, Icon icon, Color accent, UnityAction onClick)
        {
            _accent = accent;
            UIFactory.Button(label, parent, UIFactory.SegmentColor, onClick, out _bg);
            Root = _bg.rectTransform;
            _border = UIFactory.Border(_bg, UIFactory.StrongLineColor);
            _icon = UIFactory.Glyph("Icon", Root, icon, UIFactory.DimTextColor);
            UIFactory.Pin(_icon.rectTransform, new Vector2(0.5f, 1), 0, -5, 19, 19);
            var t = UIFactory.Text("Label", Root, 12, UIFactory.TextColor, TextAlignmentOptions.Bottom, label);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(t.rectTransform, 0, 0, 0, 3);
        }

        public void Set(bool on)
        {
            Tint(_bg, on ? UIFactory.Alpha(_accent, 0.2f) : UIFactory.SegmentColor);
            Tint(_border, on ? _accent : UIFactory.StrongLineColor);
            Tint(_icon, on ? _accent : UIFactory.DimTextColor);
        }

        private static void Tint(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }
    }

    /// <summary>A rounded progress bar.</summary>
    public sealed class Meter
    {
        public readonly RectTransform Track;
        private readonly Image _fill;
        private float _value = -1f;

        public Meter(string name, Transform parent, Color color)
        {
            var track = UIFactory.Panel(name, parent, UIFactory.TrackColor, UITheme.Pill);
            Track = track.rectTransform;
            _fill = UIFactory.Panel("Fill", Track, color, UITheme.Pill);
            UIFactory.Stretch(_fill.rectTransform);
            Set(0f);
        }

        public void Set(float value)
        {
            value = Mathf.Clamp01(value);
            if (Mathf.Abs(value - _value) < 0.0005f) return;
            _value = value;
            _fill.enabled = value > 0f;
            _fill.rectTransform.anchorMax = new Vector2(value, 1f);
        }

        public Color Color { set { if (_fill.color != value) _fill.color = value; } }
    }

    /// <summary>A ring that fills clockwise, with a figure in the middle.</summary>
    public sealed class Gauge
    {
        public readonly RectTransform Root;
        public readonly BufferedText Value;
        private readonly Image _fill, _glow;
        private float _shown;

        public Gauge(string name, Transform parent, float textSize)
        {
            Root = UIFactory.Rect(name, parent);
            _glow = UIFactory.Panel("Glow", Root, UIFactory.Clear, UITheme.Dot);
            UIFactory.Stretch(_glow.rectTransform, -10, -10, -10, -10);
            UIFactory.Stretch(UIFactory.Panel("Track", Root, UIFactory.TrackColor, UITheme.Ring).rectTransform);
            _fill = UIFactory.Panel("Fill", Root, Color.white, UITheme.Ring);
            UIFactory.Stretch(_fill.rectTransform);
            _fill.type = Image.Type.Filled;
            _fill.fillMethod = Image.FillMethod.Radial360;
            _fill.fillOrigin = (int)Image.Origin360.Top;
            _fill.fillClockwise = true;
            _fill.fillAmount = 0f;
            var t = UIFactory.Display("Value", Root, textSize, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(t.rectTransform);
            Value = new BufferedText(t, 64);
        }

        /// <summary>Eases towards <paramref name="value"/> (0..1).</summary>
        public void Set(float value, Color color, float glow = 0f)
        {
            _shown = Mathf.Lerp(_shown, Mathf.Clamp01(value), 0.35f);
            if (Mathf.Abs(_fill.fillAmount - _shown) > 0.001f) _fill.fillAmount = _shown;
            if (_fill.color != color) _fill.color = color;
            var g = UIFactory.Alpha(color, glow * 0.35f);
            if (_glow.color != g) _glow.color = g;
        }
    }
}
