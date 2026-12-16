using System.Collections.Generic;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// A banner that slides in at the top of the orbit view for moments worth stopping on: milestones reached,
    /// a band turning dangerous. Messages queue and show one at a time.
    /// </summary>
    public sealed class Banner
    {
        private const float In = 0.25f, Hold = 2.8f, Out = 0.45f;

        private struct Message
        {
            public string kicker, body;
            public Color color;
            public Sfx? sound;
        }

        private readonly RectTransform _rt;
        private readonly CanvasGroup _group;
        private readonly Image _bg, _accent;
        private readonly Outline _border;
        private readonly TextMeshProUGUI _kicker, _body;
        private readonly Queue<Message> _queue = new Queue<Message>();
        private readonly Vector2 _home;
        private float _t = -1f;

        public Banner(RectTransform root, float centerX, float top)
        {
            _bg = UIFactory.Panel("Banner", root, UIFactory.Hex(0x0B111C, 0.95f));
            _bg.raycastTarget = false;
            _border = UIFactory.Border(_bg, UIFactory.Gold, 2f);
            _rt = _bg.rectTransform;
            _rt.anchorMin = _rt.anchorMax = new Vector2(0.5f, 1);
            _rt.pivot = new Vector2(0.5f, 1);
            _home = new Vector2(centerX, -top);
            _rt.anchoredPosition = _home;
            _rt.sizeDelta = new Vector2(500, 66);
            _group = _bg.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            _group.interactable = false;

            _accent = UIFactory.Panel("Accent", _rt, UIFactory.Gold);
            _accent.raycastTarget = false;
            var art = _accent.rectTransform;
            art.anchorMin = Vector2.zero;
            art.anchorMax = new Vector2(0, 1);
            art.pivot = new Vector2(0, 0.5f);
            art.sizeDelta = new Vector2(6, 0);

            _kicker = UIFactory.Text("Kicker", _rt, 12, UIFactory.Gold, TextAlignmentOptions.TopLeft);
            _kicker.characterSpacing = 8;
            UIFactory.Stretch(_kicker.rectTransform, 22, 10, 16, 36);
            _body = UIFactory.Text("Body", _rt, 22, UIFactory.TextColor, TextAlignmentOptions.BottomLeft);
            UIFactory.Stretch(_body.rectTransform, 22, 26, 16, 8);
            _bg.gameObject.SetActive(false);
        }

        public void Show(string kicker, string body, Color color, Sfx? sound)
        {
            // Drop duplicates of what is already queued (e.g. warnings flickering at a threshold).
            foreach (var m in _queue) if (m.body == body) return;
            _queue.Enqueue(new Message { kicker = kicker, body = body, color = color, sound = sound });
        }

        public void Update(float dt)
        {
            if (_t < 0f)
            {
                if (_queue.Count == 0) return;
                var m = _queue.Dequeue();
                _kicker.text = m.kicker;
                _kicker.color = m.color;
                _body.text = m.body;
                _accent.color = m.color;
                _border.effectColor = m.color;
                _bg.gameObject.SetActive(true);
                if (m.sound.HasValue) GameAudio.Play(m.sound.Value, 0.8f);
                _t = 0f;
            }

            _t += dt;
            // Hurry along when more are waiting.
            float hold = _queue.Count > 0 ? Hold * 0.6f : Hold;
            float alpha, slide, scale = 1f;
            if (_t < In)
            {
                float k = _t / In;
                alpha = k;
                slide = (1f - k) * (1f - k) * 30f;
                scale = Mathf.Lerp(1.12f, 1f, k);
            }
            else if (_t < In + hold)
            {
                alpha = 1f;
                slide = 0f;
            }
            else if (_t < In + hold + Out)
            {
                float k = (_t - In - hold) / Out;
                alpha = 1f - k;
                slide = -k * 12f;
            }
            else
            {
                _t = -1f;
                _bg.gameObject.SetActive(false);
                return;
            }
            _group.alpha = alpha;
            _rt.anchoredPosition = _home + new Vector2(0, slide);
            _rt.localScale = Vector3.one * scale;
        }
    }
}
