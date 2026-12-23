using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>Multiplies a graphic's vertex colours by a top-to-bottom gradient.</summary>
    public sealed class VerticalShade : BaseMeshEffect
    {
        public Color top = Color.white, bottom = Color.white;

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!IsActive() || vh.currentVertCount == 0) return;
            var v = default(UIVertex);
            float lo = float.MaxValue, hi = float.MinValue;
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref v, i);
                lo = Mathf.Min(lo, v.position.y);
                hi = Mathf.Max(hi, v.position.y);
            }
            for (int i = 0; i < vh.currentVertCount; i++)
            {
                vh.PopulateUIVertex(ref v, i);
                Color c = v.color;
                v.color = c * Color.Lerp(bottom, top, Mathf.InverseLerp(lo, hi, v.position.y));
                vh.SetUIVertex(v, i);
            }
        }
    }

    /// <summary>Button feel: a soft highlight under the pointer, a small dip while pressed.</summary>
    public sealed class PointerFeedback : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerDownHandler, IPointerUpHandler
    {
        private Button _button;
        private Image _light;
        private bool _inside, _down;
        private float _hover, _press;

        public void Init(Button button, UITheme.Cut cut)
        {
            _button = button;
            _light = UIFactory.Plate("Highlight", transform, UIFactory.Clear, cut);
            UIFactory.Stretch(_light.rectTransform);
        }

        public void OnPointerEnter(PointerEventData e) => _inside = true;
        public void OnPointerExit(PointerEventData e) => _inside = _down = false;
        public void OnPointerDown(PointerEventData e) => _down = true;
        public void OnPointerUp(PointerEventData e) => _down = false;
        private void OnDisable() => _inside = _down = false;

        private void Update()
        {
            bool live = _button.interactable;
            float hover = live && _inside ? 1f : 0f, press = live && _down ? 1f : 0f;
            if (hover == _hover && press == _press) return;
            float dt = Time.unscaledDeltaTime;
            _hover = Mathf.MoveTowards(_hover, hover, dt * 9f);
            _press = Mathf.MoveTowards(_press, press, dt * 14f);
            _light.color = new Color(0.75f, 0.9f, 1f, 0.13f * _hover);
            transform.localScale = Vector3.one * (1f - 0.03f * _press);
        }
    }

    /// <summary>Slides and fades a panel into place when the game opens, then removes itself.</summary>
    public sealed class SlideIn : MonoBehaviour
    {
        private const float Duration = 0.7f;

        private RectTransform _rt;
        private CanvasGroup _group;
        private Vector2 _home, _from;
        private float _t;

        public static void Play(RectTransform rt, Vector2 from, float delay)
        {
            var s = rt.gameObject.AddComponent<SlideIn>();
            s._rt = rt;
            s._home = rt.anchoredPosition;
            s._from = from;
            s._t = -delay;
            s._group = rt.GetComponent<CanvasGroup>();
            if (s._group == null) s._group = rt.gameObject.AddComponent<CanvasGroup>();
            s.Apply(0f);
        }

        private void Update()
        {
            _t += Mathf.Min(Time.unscaledDeltaTime, 0.05f); // a slow first frame does not skip it
            float k = Mathf.Clamp01(_t / Duration);
            Apply(1f - (1f - k) * (1f - k) * (1f - k));
            if (k >= 1f) Destroy(this);
        }

        private void Apply(float k)
        {
            _rt.anchoredPosition = _home + _from * (1f - k);
            _group.alpha = k;
        }
    }

    /// <summary>A bright band that sweeps across a plate now and then. Its parent needs a <see cref="RectMask2D"/>.</summary>
    public sealed class Sheen : MonoBehaviour
    {
        private const float Period = 3.6f, Sweep = 0.9f;

        private RectTransform _rt, _parent;
        private Image _image;

        /// <summary>Whether it runs at all.</summary>
        public bool On { get; set; }

        public static Sheen Create(Transform parent, Color color)
        {
            var img = UIFactory.Panel("Sheen", parent, color, UITheme.Dot);
            var s = img.gameObject.AddComponent<Sheen>();
            s._image = img;
            s._rt = img.rectTransform;
            s._parent = (RectTransform)parent;
            s._rt.anchorMin = s._rt.anchorMax = new Vector2(0, 0.5f);
            s._rt.sizeDelta = new Vector2(110, 260);
            return s;
        }

        private void Update()
        {
            float t = Mathf.Repeat(Time.unscaledTime, Period) / Sweep;
            bool show = On && t < 1f;
            if (_image.enabled != show) _image.enabled = show;
            if (show) _rt.anchoredPosition = new Vector2(Mathf.Lerp(-80f, _parent.rect.width + 80f, t * t * (3f - 2f * t)), 0f);
        }
    }
}
