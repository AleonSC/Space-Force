using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Sets up (or reuses) the main orthographic camera and keeps the GEO ring framed inside the
    /// screen area between the UI panels whatever the aspect ratio.
    /// </summary>
    public sealed class CameraRig : MonoBehaviour
    {
        // Screen fractions occupied by UI (matches UIController's 1920x1080 reference layout).
        private const float LeftPanelFraction = 420f / 1920f;
        private const float RightPanelFraction = 440f / 1920f;
        private const float BottomBarFraction = 150f / 1080f;

        private Camera _camera;
        private float _outerRadius;
        private float _lastAspect = -1;

        public static Camera Create(GameConfig config)
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
            }
            cam.orthographic = true;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.03f, 0.07f);
            cam.nearClipPlane = 0.1f;
            cam.farClipPlane = 100f;

            var rig = cam.gameObject.GetComponent<CameraRig>();
            if (rig == null) rig = cam.gameObject.AddComponent<CameraRig>();
            rig._camera = cam;
            float outer = 0;
            foreach (var s in config.shells) outer = Mathf.Max(outer, s.ringRadius);
            rig._outerRadius = outer + 0.45f;
            rig.Frame();
            return cam;
        }

        private void LateUpdate()
        {
            if (!Mathf.Approximately(_camera.aspect, _lastAspect)) Frame();
        }

        private void Frame()
        {
            _lastAspect = _camera.aspect;
            float usableWidth = 1f - LeftPanelFraction - RightPanelFraction;
            float usableHeight = 1f - BottomBarFraction;
            // Ortho size is half the view height. Fit the ring diameter in both usable dimensions.
            float sizeForWidth = _outerRadius / (usableWidth * _camera.aspect);
            float sizeForHeight = _outerRadius / usableHeight;
            float size = Mathf.Max(sizeForWidth, sizeForHeight);
            _camera.orthographicSize = size;

            // Shift so the origin sits at the centre of the usable area.
            float viewW = size * 2f * _camera.aspect, viewH = size * 2f;
            float centerX = (LeftPanelFraction + usableWidth * 0.5f) - 0.5f;   // screen fraction offset from middle
            float centerY = (BottomBarFraction + usableHeight * 0.5f) - 0.5f;
            transform.position = new Vector3(-centerX * viewW, -centerY * viewH, -10f);
        }
    }
}
