using System.Collections.Generic;
using Orbital.Core;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// A banner that opens at the top of the orbit view for moments worth stopping on: milestones reached,
    /// a band turning dangerous. Messages queue and show one at a time.
    /// </summary>
    public sealed class Banner
    {
        private const float In = 0.35f, Hold = 2.8f, Out = 0.45f;
        private static float Width => ScreenLayout.Compact ? 500f : 560f;

        private struct Message
        {
            public string kicker, body;
            public Color color;
            public Icon icon;
            public Sfx? sound;
        }

        private readonly RectTransform _rt;
        private readonly CanvasGroup _group;
        private readonly Image _border, _glow, _wash, _icon, _halo;
        private readonly TextMeshProUGUI _kicker, _body;
        private readonly Queue<Message> _queue = new Queue<Message>();
        private Vector2 _home;
        private float _t = -1f;

        public Banner(RectTransform root, float centerX, float top)
        {
            var glass = UIFactory.Glass("Banner", root, UITheme.Cut.Large, false);
            _rt = UIFactory.Pin(glass.rectTransform, new Vector2(0.5f, 1), centerX, -top, Width, 78);
            _home = _rt.anchoredPosition;
            _group = glass.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            _group.interactable = false;
            _glow = UIFactory.Glow(glass, UIFactory.Gold, UITheme.Cut.Large);
            _wash = UIFactory.Panel("Wash", _rt, UIFactory.Gold, UITheme.FadeRight);
            UIFactory.Stretch(_wash.rectTransform, 1, 15, 160, 1);
            _border = UIFactory.Border(glass, UIFactory.Gold, UITheme.Cut.Large);

            _halo = UIFactory.Panel("Halo", _rt, UIFactory.Gold, UITheme.Dot);
            UIFactory.Place(_halo.rectTransform, 2, -5, 88, 88);
            _icon = UIFactory.Glyph("Icon", _rt, Icon.Star, UIFactory.Gold);
            UIFactory.Place(_icon.rectTransform, 27, 20, 38, 38);
            _kicker = UIFactory.Label("Kicker", _rt, "", 13);
            UIFactory.Stretch(_kicker.rectTransform, 92, 15, 16, 40);
            _body = UIFactory.Display("Body", _rt, ScreenLayout.Compact ? 18 : 21, UIFactory.TextColor, TextAlignmentOptions.TopLeft);
            UIFactory.Stretch(_body.rectTransform, 92, 34, 16, 8);
            glass.gameObject.SetActive(false);
        }

        /// <summary>Horizontal centre, from the middle of the screen.</summary>
        public float CentreX { set => _home.x = value; }

        public void Show(string kicker, string body, Color color, Icon icon, Sfx? sound)
        {
            kicker = Wording.For(kicker);
            // Drop duplicates of what is already queued (e.g. warnings flickering at a threshold).
            foreach (var m in _queue) if (m.body == body) return;
            _queue.Enqueue(new Message { kicker = kicker, body = body, color = color, icon = icon, sound = sound });
        }

        public void Update(float dt)
        {
            if (_t < 0f)
            {
                if (_queue.Count == 0) return;
                var m = _queue.Dequeue();
                _kicker.text = m.kicker;
                _body.text = m.body;
                _icon.sprite = UIIcons.Get(m.icon);
                _kicker.color = _border.color = _icon.color = m.color;
                _glow.color = UIFactory.Alpha(m.color, 0.7f);
                _wash.color = UIFactory.Alpha(m.color, 0.2f);
                _rt.gameObject.SetActive(true);
                if (m.sound.HasValue) GameAudio.Play(m.sound.Value, 0.8f);
                _t = 0f;
            }

            _t += dt;
            // Hurry along when more are waiting.
            float hold = _queue.Count > 0 ? Hold * 0.6f : Hold;
            float alpha = 1f, slide = 0f, open = 1f;
            if (_t < In)
            {
                float k = 1f - _t / In;
                open = 1f - k * k * k; // unfolds from the middle
                alpha = Mathf.Clamp01(_t / In * 2f);
            }
            else if (_t >= In + hold + Out)
            {
                _t = -1f;
                _rt.gameObject.SetActive(false);
                return;
            }
            else if (_t >= In + hold)
            {
                float k = (_t - In - hold) / Out;
                alpha = 1f - k;
                slide = k * 16f;
            }
            _group.alpha = alpha;
            _halo.color = UIFactory.Alpha(_icon.color, 0.22f + 0.12f * Mathf.Sin(_t * 7f));
            _rt.anchoredPosition = _home + new Vector2(0, slide);
            _rt.localScale = new Vector3(open, Mathf.Lerp(0.8f, 1f, open), 1f);
        }
    }
}
