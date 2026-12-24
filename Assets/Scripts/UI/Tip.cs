using System;
using Orbital.Core;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Gives a control a tooltip, shown by <see cref="TipLayer"/> while the pointer rests on it, or while a finger holds it
    /// down. A press that was held to read the tip does not also click the control.
    /// </summary>
    public sealed class Tip : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public enum Side { Above, Below, Left, Right }

        /// <summary>The tip under the pointer, if any.</summary>
        public static Tip Hovered { get; private set; }

        /// <summary>Which side of the control it opens on.</summary>
        public Side Where { get; private set; }
        /// <summary>Builds the text (asked again a few times a second while shown, so figures stay live).</summary>
        public Func<string> Text { get; private set; }

        /// <summary>No tip under a finger: the control is made to be held for something else.</summary>
        public bool MouseOnly { get; private set; }

        public static void Attach(Graphic control, Side side, Func<string> text, bool mouseOnly = false)
        {
            var tip = control.gameObject.AddComponent<Tip>();
            tip.Where = side;
            tip.Text = text;
            tip.MouseOnly = mouseOnly;
        }

        private static GameObject _read;

        /// <summary>A finger has held the control long enough to read its tip.</summary>
        internal void Read() => _read = GetComponent<HoldButton>() == null ? gameObject : null; // holding those means something already

        /// <summary>True once if the press that just ended on <paramref name="control"/> was for its tip.</summary>
        public static bool WasRead(GameObject control)
        {
            bool read = _read != null && _read == control;
            _read = null;
            return read;
        }

        /// <summary>Secondary text.</summary>
        public static string Dim(string s) => "<color=#8AA0C0>" + s + "</color>";

        public void OnPointerEnter(PointerEventData e)
        {
            Hovered = this;
            _read = null;
        }
        public void OnPointerExit(PointerEventData e) => Leave();
        private void OnDisable() => Leave();

        private void Leave()
        {
            if (Hovered == this) Hovered = null;
        }
    }

    /// <summary>Draws the tooltip of the control under the pointer, over all panels.</summary>
    public sealed class TipLayer
    {
        /// <summary>For a finger: how long to hold, and how long the tip stays after it is lifted.</summary>
        private const float HoldDelay = 0.45f, Linger = 2.5f;
        private const float Delay = 0.3f, RefreshInterval = 0.2f, MaxWidth = 300f, PadX = 14f, PadY = 9f, Gap = 17f, Edge = 8f;

        private readonly RectTransform _root, _box;
        private readonly CanvasGroup _group;
        private readonly TextMeshProUGUI _text;
        private readonly Vector3[] _corners = new Vector3[4];
        private Tip _shown;
        private float _wait, _refresh, _linger;

        public TipLayer(RectTransform root)
        {
            _root = root;
            var glass = UIFactory.Glass("Tip", root, UITheme.Cut.Small, false);
            _box = glass.rectTransform;
            _box.anchorMin = _box.anchorMax = new Vector2(0.5f, 0.5f);
            _group = glass.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            _group.interactable = false;
            _text = UIFactory.Text("Text", _box, 14, UIFactory.TextColor);
            _text.lineSpacing = 6;
            UIFactory.Stretch(_text.rectTransform, PadX, PadY, PadX, PadY);
            _box.gameObject.SetActive(false);
        }

        public void Update(float dt)
        {
            bool touch = TouchInput.Active;
            var tip = touch ? Held(dt) : Tip.Hovered;
            if (tip != _shown)
            {
                // Once one is up, its neighbours open at once.
                _wait = touch ? HoldDelay : _shown != null && _group.alpha > 0.5f && tip != null ? 0f : Delay;
                _shown = tip;
                _refresh = 0f;
                if (_wait > 0f) _group.alpha = 0f;
            }
            if (tip == null || (_wait -= dt) > 0f)
            {
                if (_box.gameObject.activeSelf) _box.gameObject.SetActive(false);
                return;
            }
            if (!_box.gameObject.activeSelf)
            {
                _box.gameObject.SetActive(true);
                if (touch) tip.Read();
            }
            _group.alpha = Mathf.MoveTowards(_group.alpha, 1f, dt * 9f);
            _refresh -= dt;
            if (_refresh <= 0f)
            {
                _refresh = RefreshInterval;
                string s = Wording.For(tip.Text());
                if (_text.text != s) _text.text = s;
                var size = _text.GetPreferredValues(s, MaxWidth, 0);
                _box.sizeDelta = new Vector2(Mathf.Ceil(Mathf.Min(size.x, MaxWidth)) + 1f + PadX * 2, Mathf.Ceil(size.y) + PadY * 2);
            }
            Place(tip);
        }

        /// <summary>The control held by a finger, or the last one for a moment after it is let go.</summary>
        private Tip Held(float dt)
        {
            var tip = Tip.Hovered;
            bool up = _box.gameObject.activeSelf && _shown != null;
            if (tip != null && TouchInput.Down && !tip.MouseOnly)
            {
                _linger = Linger;
                return up && tip == _shown || !TouchInput.Strayed ? tip : null; // not while scrolling a list
            }
            if (!up || TouchInput.Began || !_shown.isActiveAndEnabled) return null;
            return (_linger -= dt) > 0f ? _shown : null;
        }

        private void Place(Tip tip)
        {
            ((RectTransform)tip.transform).GetWorldCorners(_corners); // bottom-left, top-left, top-right, bottom-right
            Vector2 lo = _root.InverseTransformPoint(_corners[0]), hi = _root.InverseTransformPoint(_corners[2]), mid = (lo + hi) * 0.5f;
            Vector2 at, pivot;
            switch (tip.Where)
            {
                case Tip.Side.Above: at = new Vector2(mid.x, hi.y + Gap); pivot = new Vector2(0.5f, 0); break;
                case Tip.Side.Below: at = new Vector2(mid.x, lo.y - Gap); pivot = new Vector2(0.5f, 1); break;
                case Tip.Side.Left: at = new Vector2(lo.x - Gap, mid.y); pivot = new Vector2(1, 0.5f); break;
                default: at = new Vector2(hi.x + Gap, mid.y); pivot = new Vector2(0, 0.5f); break;
            }
            // Keep all of it on screen.
            Vector2 size = _box.sizeDelta, half = _root.rect.size * 0.5f - new Vector2(Edge, Edge);
            at.x = Mathf.Clamp(at.x, -half.x + size.x * pivot.x, half.x - size.x * (1 - pivot.x));
            at.y = Mathf.Clamp(at.y, -half.y + size.y * pivot.y, half.y - size.y * (1 - pivot.y));
            _box.pivot = pivot;
            _box.anchoredPosition = at;
        }
    }
}
