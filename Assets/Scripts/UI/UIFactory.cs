using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Events;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>Small helpers to build UGUI hierarchies from code (no prefabs, no inspector wiring).</summary>
    public static class UIFactory
    {
        // Palette. One colour per meaning: cyan = selected/info, amber = launch/cost, green = healthy, red = danger.
        public static readonly Color TopBarColor = Hex(0x0B111C);
        public static readonly Color PanelColor = Hex(0x080D17, 0.96f);
        public static readonly Color RowColor = Hex(0x0E1522);
        public static readonly Color SelectedRowColor = Hex(0x0F2233);
        public static readonly Color LineColor = Hex(0x1C2636);
        public static readonly Color StrongLineColor = Hex(0x23304A);
        public static readonly Color SegmentColor = Hex(0x141C2A);
        public static readonly Color SegmentOnColor = Hex(0x2A3A55);
        public static readonly Color TextColor = Hex(0xE6ECF5);
        public static readonly Color DimTextColor = Hex(0xA9B4C8);
        public static readonly Color LabelColor = Hex(0x8FA0B8);
        public static readonly Color Cyan = Hex(0x4CC9F0);
        public static readonly Color Gold = Hex(0xFFD27A);
        public static readonly Color Amber = Hex(0xF08A24);
        public static readonly Color Green = Hex(0x5BE0A0);
        public static readonly Color Red = Hex(0xFF6B6B);

        public static Color Hex(int rgb, float alpha = 1f) =>
            new Color(((rgb >> 16) & 0xFF) / 255f, ((rgb >> 8) & 0xFF) / 255f, (rgb & 0xFF) / 255f, alpha);

        /// <summary>Thin border around a graphic (an Outline effect; change its effectColor to restyle).</summary>
        public static Outline Border(Graphic g, Color color, float width = 1f)
        {
            var o = g.gameObject.AddComponent<Outline>();
            o.effectColor = color;
            o.effectDistance = new Vector2(width, -width);
            o.useGraphicAlpha = false;
            return o;
        }

        /// <summary>Small uppercase section label.</summary>
        public static TextMeshProUGUI Label(string name, Transform parent, string text, float size = 13f) =>
            Text(name, parent, size, LabelColor, TextAlignmentOptions.TopLeft, text);

        public static Canvas CreateCanvas(Transform parent)
        {
            var go = new GameObject("UI Canvas");
            go.transform.SetParent(parent, false);
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920, 1080);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            return canvas;
        }

        /// <summary>
        /// Creates an EventSystem if none exists, using the Input System UI module when the project runs
        /// the new Input System exclusively (found by reflection so there is no hard package dependency).
        /// </summary>
        public static void EnsureEventSystem()
        {
#if UNITY_2022_2_OR_NEWER
            if (Object.FindAnyObjectByType<EventSystem>() != null) return;
#else
            if (Object.FindObjectOfType<EventSystem>() != null) return;
#endif
            var go = new GameObject("EventSystem");
            go.AddComponent<EventSystem>();
#if ENABLE_LEGACY_INPUT_MANAGER
            go.AddComponent<StandaloneInputModule>();
#else
            var moduleType = System.Type.GetType("UnityEngine.InputSystem.UI.InputSystemUIInputModule, Unity.InputSystem");
            if (moduleType != null) go.AddComponent(moduleType);
            else go.AddComponent<StandaloneInputModule>();
#endif
        }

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

        /// <summary>Stretches to fill the parent with the given insets.</summary>
        public static RectTransform Stretch(RectTransform rt, float left, float top, float right, float bottom)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(left, bottom);
            rt.offsetMax = new Vector2(-right, -top);
            return rt;
        }

        private static Sprite _white;

        /// <summary>Plain white sprite (Filled images need a sprite to fill).</summary>
        public static Sprite WhiteSprite
        {
            get
            {
                if (_white != null) return _white;
                var tex = new Texture2D(4, 4, TextureFormat.RGBA32, false) { name = "White" };
                var px = new Color32[16];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
                tex.SetPixels32(px);
                tex.Apply();
                _white = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect, new Vector4(1, 1, 1, 1));
                return _white;
            }
        }

        public static Image Panel(string name, Transform parent, Color color)
        {
            var rt = Rect(name, parent);
            var img = rt.gameObject.AddComponent<Image>();
            img.sprite = WhiteSprite;
            img.color = color;
            return img;
        }

        public static TextMeshProUGUI Text(string name, Transform parent, float size, Color color,
            TextAlignmentOptions align = TextAlignmentOptions.TopLeft, string initial = "")
        {
            var rt = Rect(name, parent);
            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            tmp.fontSize = size;
            tmp.color = color;
            tmp.alignment = align;
            tmp.raycastTarget = false;
            tmp.richText = true;
#if UNITY_6000_0_OR_NEWER
            tmp.textWrappingMode = TextWrappingModes.Normal;
#else
            tmp.enableWordWrapping = true;
#endif
            tmp.overflowMode = TextOverflowModes.Overflow;
            tmp.text = initial;
            return tmp;
        }

        public static Button Button(string name, Transform parent, Color color, UnityAction onClick, out Image background)
        {
            background = Panel(name, parent, color);
            var button = background.gameObject.AddComponent<Button>();
            button.targetGraphic = background;
            var colors = button.colors;
            colors.normalColor = Color.white;
            colors.highlightedColor = new Color(1.15f, 1.15f, 1.15f, 1f);
            colors.pressedColor = new Color(0.8f, 0.8f, 0.8f, 1f);
            colors.selectedColor = Color.white;
            colors.disabledColor = new Color(0.45f, 0.45f, 0.5f, 0.8f);
            colors.colorMultiplier = 1f;
            button.colors = colors;
            if (onClick != null) button.onClick.AddListener(onClick);
            // Deselect after clicking, otherwise Space (the Launch hotkey) would also "submit" this button again.
            button.onClick.AddListener(ClearSelection);
            return button;
        }

        private static void ClearSelection()
        {
            var es = EventSystem.current;
            if (es != null) es.SetSelectedGameObject(null);
        }

        /// <summary>Horizontal fill bar: returns the fill image (set fillAmount 0..1 and color).</summary>
        public static Image Bar(string name, Transform parent, Color background, float inset = 2f)
        {
            var bg = Panel(name, parent, background);
            var fill = Panel("Fill", bg.transform, Color.white);
            Stretch(fill.rectTransform, inset, inset, inset, inset);
            fill.type = Image.Type.Filled;
            fill.fillMethod = Image.FillMethod.Horizontal;
            fill.fillOrigin = (int)Image.OriginHorizontal.Left;
            fill.fillAmount = 0;
            fill.raycastTarget = false;
            return fill;
        }

        /// <summary>Dark overlay that shrinks as a cooldown elapses (fillAmount = remaining fraction).</summary>
        public static Image CooldownOverlay(Transform parent)
        {
            var overlay = Panel("Cooldown", parent, new Color(0, 0, 0, 0.55f));
            Stretch(overlay.rectTransform, 0, 0, 0, 0);
            overlay.type = Image.Type.Filled;
            overlay.fillMethod = Image.FillMethod.Horizontal;
            overlay.fillOrigin = (int)Image.OriginHorizontal.Right;
            overlay.fillAmount = 0;
            overlay.raycastTarget = false;
            return overlay;
        }
    }
}
