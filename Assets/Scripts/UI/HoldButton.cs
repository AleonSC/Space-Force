using UnityEngine;
using UnityEngine.EventSystems;

namespace Orbital.UI
{
    /// <summary>
    /// Tracks a press-and-hold on a UI element. The element's Button still fires on release over it as usual,
    /// so a hold followed by a release launches, and dragging off before releasing cancels.
    /// </summary>
    public sealed class HoldButton : MonoBehaviour, IPointerDownHandler, IPointerUpHandler, IPointerEnterHandler, IPointerExitHandler
    {
        private bool _down, _inside;
        private float _downTime;

        /// <summary>Seconds the pointer has been held down over the element (0 if not held, or dragged off).</summary>
        public float HeldFor => _down && _inside ? Time.unscaledTime - _downTime : 0f;

        public void OnPointerDown(PointerEventData e)
        {
            if (e.button != PointerEventData.InputButton.Left) return;
            _down = true;
            _inside = true;
            _downTime = Time.unscaledTime;
        }

        public void OnPointerUp(PointerEventData e) => _down = false;
        public void OnPointerEnter(PointerEventData e) => _inside = true;
        public void OnPointerExit(PointerEventData e) => _inside = false;
        private void OnDisable() => _down = false;
        private void OnApplicationPause(bool paused) => _down &= !paused; // the release may never arrive
    }
}
