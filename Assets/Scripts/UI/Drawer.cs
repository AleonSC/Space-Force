using Orbital.Core;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// A panel docked to a screen edge. Its tab slides it out of the way and back; while it is away the tab stays at the
    /// edge with the panel's icon and one key figure (<see cref="Peek"/>). The choice is remembered between sessions.
    /// </summary>
    public sealed class Drawer
    {
        public enum Side { Left, Right, Top, Bottom }

        /// <summary>How far the tab sticks out while the panel is open.</summary>
        public static float TabThin => ScreenLayout.Touch ? 20f : 15f;
        private const float TabThick = 32f, TabLength = 58f;
        /// <summary>How far past the edge a panel that is not in use waits, so that its tab is out of sight too.</summary>
        private const float Beyond = 48f;
        private const float Speed = 11f;

        public readonly RectTransform Panel;
        /// <summary>Text on the tab while the panel is away (null without one).</summary>
        public readonly BufferedText Peek;
        /// <summary>False slides the panel away completely, tab included (for panels that belong to a mode).</summary>
        public bool InUse = true;

        private readonly string _pref;
        private readonly Side _side;
        private readonly float _margin, _peekSize;
        private readonly Vector2 _away; // unit vector towards the edge
        private readonly RectTransform _tab, _chevron, _icon;
        private readonly CanvasGroup _closedGroup;
        private Vector2 _home;
        private float _along; // where the tab sits
        private float _open, _present, _delay;

        /// <param name="panel">Already placed where it sits when open.</param>
        /// <param name="margin">Gap between the open panel and its edge of the screen.</param>
        /// <param name="along">Where the tab sits: from the panel's top (left and right sides) or its middle (top and bottom).</param>
        /// <param name="peekSize">Room for the figure on the tab, 0 for none.</param>
        /// <param name="delay">Seconds before it first slides in.</param>
        public Drawer(string name, RectTransform panel, Side side, float margin, Icon icon, float along, float peekSize, float delay)
        {
            Panel = panel;
            _pref = "OrbitalPanelHidden." + name;
            _side = side;
            _margin = margin;
            _peekSize = peekSize;
            _delay = delay;
            _home = panel.anchoredPosition;
            Collapsed = PlayerPrefs.GetInt(_pref, 0) == 1;
            _away = side == Side.Left ? Vector2.left : side == Side.Right ? Vector2.right : side == Side.Top ? Vector2.up : Vector2.down;

            UIFactory.Button("Tab", panel, UIFactory.GlassColor, Toggle, out var bg);
            bg.material = UITheme.Glass;
            bg.raycastPadding = Vector4.one * (ScreenLayout.Touch ? -12f : -7f); // easier to hit than it looks
            UIFactory.Border(bg, UIFactory.Hex(0x5B86B8, 0.6f));
            _tab = bg.rectTransform;
            // Hangs off the panel's inner side.
            var point = new Vector2(0.5f - _away.x * 0.5f, 0.5f - _away.y * 0.5f);
            if (!Horizontal) point.y = 1f;
            _tab.anchorMin = _tab.anchorMax = point;
            _tab.pivot = Horizontal ? new Vector2(0.5f, 0.5f + _away.y * 0.5f) : new Vector2(0.5f + _away.x * 0.5f, 1f);
            _along = Horizontal ? along : -along;

            var closed = UIFactory.Rect("Closed", _tab);
            UIFactory.Stretch(closed);
            _closedGroup = closed.gameObject.AddComponent<CanvasGroup>();
            _closedGroup.blocksRaycasts = false;
            _icon = UIFactory.Glyph("Icon", closed, icon, UIFactory.Cyan).rectTransform;
            UIFactory.Pin(_icon, Horizontal ? new Vector2(0, 0.5f) : new Vector2(0.5f, 1), Horizontal ? 11 : 0, Horizontal ? 0 : -9, 18, 18);
            if (peekSize > 0)
            {
                var t = UIFactory.Display("Peek", closed, Horizontal ? 15 : 12.5f, UIFactory.Gold, Horizontal ? TextAlignmentOptions.MidlineLeft : TextAlignmentOptions.Center);
                t.textWrappingMode = TextWrappingModes.NoWrap;
                if (Horizontal) UIFactory.Stretch(t.rectTransform, 37, 0, 26, 0);
                else UIFactory.Place(t.rectTransform, 0, 30, TabThick, 18);
                Peek = new BufferedText(t, 128);
            }
            _chevron = UIFactory.Glyph("Chevron", _tab, Icon.Chevron, UIFactory.DimTextColor).rectTransform;
            UIFactory.Pin(_chevron, new Vector2(0.5f, 0.5f), 0, 0, 12, 12);
            Tip.Attach(bg, side == Side.Left ? Tip.Side.Right : side == Side.Right ? Tip.Side.Left : side == Side.Top ? Tip.Side.Below : Tip.Side.Above,
                () => (Collapsed ? "Show " : "Hide ") + name + Tip.Dim("  [H] all"));
            Place();
        }

        /// <summary>Put away by the player.</summary>
        public bool Collapsed { get; private set; }

        /// <summary>How much of it is on screen, 0..1.</summary>
        public float Open => _open;

        /// <summary>0 while not in use, 1 while in use (open or put away), and in between as it comes and goes.</summary>
        public float Present => _present;

        private bool Horizontal => _side == Side.Top || _side == Side.Bottom;

        /// <summary>The middle of the tab, in screen pixels.</summary>
        public Vector2 TabCentre => _tab.TransformPoint(_tab.rect.center);

        public void Toggle()
        {
            SetCollapsed(!Collapsed);
            GameAudio.Play(Sfx.Click, 0.5f);
        }

        public void SetCollapsed(bool collapsed)
        {
            if (Collapsed == collapsed) return;
            Collapsed = collapsed;
            PlayerPrefs.SetInt(_pref, collapsed ? 1 : 0);
        }

        public void Update(float dt)
        {
            dt = Mathf.Min(dt, 0.05f); // a slow frame does not skip the slide
            if (_delay > 0f) { _delay -= dt; return; }
            float open = InUse && !Collapsed ? 1f : 0f, present = InUse ? 1f : 0f;
            bool on = InUse || _present > 0f;
            if (Panel.gameObject.activeSelf != on) Panel.gameObject.SetActive(on);
            if (_open == open && _present == present) return;
            float k = 1f - Mathf.Exp(-dt * Speed);
            _open = Mathf.Abs(open - _open) < 0.002f ? open : Mathf.Lerp(_open, open, k);
            _present = Mathf.Abs(present - _present) < 0.002f ? present : Mathf.Lerp(_present, present, k);
            Place();
        }

        /// <summary>
        /// Moves the panel along its edge: <paramref name="at"/> is the anchored position on that axis. A panel as wide as
        /// the screen moves only its tab.
        /// </summary>
        public void MoveAlong(float at)
        {
            bool wide = Panel.anchorMin.x != Panel.anchorMax.x;
            float now = wide ? _along : Horizontal ? _home.x : _home.y;
            if (Mathf.Abs(now - at) < 0.05f) return;
            if (wide) _along = at;
            else if (Horizontal) _home.x = at;
            else _home.y = at;
            Place();
        }

        /// <summary>Strip beside the panel's edge of the screen that is kept clear, such as for a camera cutout.</summary>
        private float Inset => _side == Side.Left ? ScreenLayout.Left : _side == Side.Right ? ScreenLayout.Right : _side == Side.Top ? ScreenLayout.Top : ScreenLayout.Bottom;

        /// <summary>Puts panel and tab where they belong (again, after the screen has changed).</summary>
        public void Place()
        {
            float away = 1f - _open;
            var size = Panel.rect.size;
            // The panel goes on through the strip that is kept clear, but the tab stops short of it (and overlaps the panel by a pixel).
            float inset = Inset * away;
            var tab = _away * (1f - inset * _present);
            _tab.anchoredPosition = Horizontal ? new Vector2(_along, tab.y) : new Vector2(tab.x, _along);
            float travel = (Horizontal ? size.y : size.x) + _margin + Inset;
            Panel.anchoredPosition = _home + _away * (travel * away + Beyond * (1f - _present));

            float length = Mathf.Lerp(TabLength, _peekSize > 0 && !Horizontal ? TabLength + 20f : Horizontal ? 62f + _peekSize : TabLength, away);
            float thick = Mathf.Lerp(TabThin, TabThick, away);
            _tab.sizeDelta = Horizontal ? new Vector2(length, thick) : new Vector2(thick, length);
            _closedGroup.alpha = Mathf.Clamp01(away * 2f - 1f);
            // Points at the edge while open, back into the view while away.
            float towards = Mathf.Atan2(_away.y, _away.x) * Mathf.Rad2Deg;
            _chevron.localRotation = Quaternion.Euler(0, 0, towards + 180f * away);
            _chevron.anchoredPosition = Horizontal ? new Vector2((length * 0.5f - 15f) * away, 0) : new Vector2(0, -(length * 0.5f - 13f) * away);
        }
    }
}
