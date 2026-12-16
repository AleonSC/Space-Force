using Orbital.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Orbital.View
{
    /// <summary>
    /// Perspective camera orbiting the Earth. Starts nearly top-down over the north pole; drag (left or right
    /// mouse, outside the UI) to tilt and rotate, scroll to zoom, R to reset. The projection is shifted so the
    /// Earth sits in the middle of the area between the UI panels at any aspect ratio.
    /// </summary>
    public sealed class OrbitCamera : MonoBehaviour
    {
        // Screen fractions occupied by UI (matches UIController's 1920x1080 reference layout).
        private const float LeftPanelFraction = 424f / 1920f;
        private const float RightPanelFraction = 444f / 1920f;
        private const float BottomBarFraction = 162f / 1080f;

        private const float DefaultPitch = 72f, DefaultYaw = -90f;
        private const float MinPitch = 5f, MaxPitch = 89.5f;
        private const float MinDistance = 2.2f;

        private Camera _camera;
        private float _yaw = DefaultYaw, _pitch = DefaultPitch, _distance, _targetDistance, _defaultDistance, _maxDistance;
        private float _lastAspect = -1;
#if ENABLE_LEGACY_INPUT_MANAGER
        private bool _dragging;
        private Vector3 _lastMouse;
#endif

        public Camera Camera => _camera;
        /// <summary>Distance to the Earth's centre: views scale object meshes with it so they stay readable.</summary>
        public float Distance => _distance;

        public static OrbitCamera Create(GameConfig config)
        {
            var cam = Camera.main;
            if (cam == null)
            {
                var go = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = go.AddComponent<Camera>();
            }
            cam.orthographic = false;
            cam.fieldOfView = 38f;
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.01f, 0.015f, 0.035f);
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 400f;

            var rig = cam.gameObject.GetComponent<OrbitCamera>();
            if (rig == null) rig = cam.gameObject.AddComponent<OrbitCamera>();
            rig._camera = cam;
            float outer = 0;
            foreach (var s in config.shells) outer = Mathf.Max(outer, (float)s.ringRadius);
            // Fit the outer ring (plus margin) vertically in the usable area.
            float usableHalfHeight = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * (1f - BottomBarFraction);
            rig._defaultDistance = (outer + 0.5f) / usableHalfHeight;
            rig._maxDistance = rig._defaultDistance * 2.5f;
            rig._distance = rig._targetDistance = rig._defaultDistance;
            rig.Apply();
            return rig;
        }

        private void LateUpdate()
        {
            HandleInput();
            _distance = Mathf.Lerp(_distance, _targetDistance, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 10f));
            Apply();
        }

        private void HandleInput()
        {
#if ENABLE_LEGACY_INPUT_MANAGER
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            bool down = Input.GetMouseButton(0) || Input.GetMouseButton(1);
            if (!_dragging && down && !overUi && (Input.GetMouseButtonDown(0) || Input.GetMouseButtonDown(1)))
            {
                _dragging = true;
                _lastMouse = Input.mousePosition;
            }
            if (_dragging)
            {
                if (!down) _dragging = false;
                else
                {
                    Vector3 d = Input.mousePosition - _lastMouse;
                    _lastMouse = Input.mousePosition;
                    float k = 180f / Mathf.Max(1, Screen.height);
                    _yaw -= d.x * k;
                    _pitch = Mathf.Clamp(_pitch - d.y * k, MinPitch, MaxPitch);
                }
            }
            float scroll = Input.mouseScrollDelta.y;
            if (!overUi && Mathf.Abs(scroll) > 0.01f)
                _targetDistance = Mathf.Clamp(_targetDistance * Mathf.Pow(0.88f, scroll), MinDistance, _maxDistance);
            if (Input.GetKeyDown(KeyCode.R))
            {
                _yaw = DefaultYaw;
                _pitch = DefaultPitch;
                _targetDistance = _defaultDistance;
            }
#endif
        }

        private void Apply()
        {
            var rot = Quaternion.Euler(_pitch, _yaw, 0);
            transform.rotation = rot;
            transform.position = rot * new Vector3(0, 0, -_distance);

            if (!Mathf.Approximately(_camera.aspect, _lastAspect))
            {
                _lastAspect = _camera.aspect;
                _camera.ResetProjectionMatrix();
                var p = _camera.projectionMatrix;
                // Shift the projection centre to the middle of the usable area (NDC offset = -m02 / -m12).
                float cx = (LeftPanelFraction + (1f - LeftPanelFraction - RightPanelFraction) * 0.5f) - 0.5f;
                float cy = (BottomBarFraction + (1f - BottomBarFraction) * 0.5f) - 0.5f;
                p.m02 = -2f * cx;
                p.m12 = -2f * cy;
                _camera.projectionMatrix = p;
            }
        }
    }
}
