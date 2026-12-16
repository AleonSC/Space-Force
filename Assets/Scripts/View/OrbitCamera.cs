using Orbital.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Orbital.View
{
    /// <summary>
    /// Perspective camera orbiting a pivot. Overview: the pivot is the Earth's centre, nearly top-down over the
    /// north pole, and dragging orbits it freely in any direction (no pole limit, can roll over the top). Close-up: the pivot is a moving target (see <see cref="LaunchCam"/>) and the camera chases
    /// it from close range. Drag (left or right mouse, outside the UI) to rotate, scroll to zoom, R to reset.
    /// The projection is shifted so the pivot sits in the middle of the area between the UI panels.
    /// </summary>
    public sealed class OrbitCamera : MonoBehaviour
    {
        // Screen fractions occupied by UI (matches UIController's 1920x1080 reference layout).
        private const float LeftPanelFraction = 320f / 1920f;
        private const float RightPanelFraction = 380f / 1920f;
        private const float TopBarFraction = 72f / 1080f;
        private const float BottomBarFraction = 172f / 1080f; // action dock
        private const float UsableHeightFraction = 1f - TopBarFraction - BottomBarFraction;

        private const float DefaultPitch = 72f, DefaultYaw = -90f;
        private const float MaxPitch = 89.5f; // close-up only; the overview orbit is unlimited
        private const float MinDistance = 1.25f;
        /// <summary>Extra room around the framed band.</summary>
        private const float FrameMargin = 1.15f;
        private const float FollowDistance = 0.32f, FollowMin = 0.08f, FollowMax = 2.5f;
        /// <summary>Seconds to fly between overview and close-up.</summary>
        private const float TransitionTime = 1.1f;

        private Camera _camera;
        private static readonly Quaternion DefaultRotation = Quaternion.Euler(DefaultPitch, DefaultYaw, 0);
        // Overview orientation as a quaternion so the orbit has no gimbal lock or pitch limit.
        private Quaternion _rotation = DefaultRotation;
        private float _distance, _targetDistance, _defaultDistance, _maxDistance;
        private float _lastAspect = -1;
#if ENABLE_LEGACY_INPUT_MANAGER
        private bool _dragging;
        private Vector3 _lastMouse;
#endif

        // Close-up state: the overview pose is kept so leaving restores it.
        private bool _following;
        private Vector3 _target;
        private float _blend; // 0 = overview, 1 = close-up
        private Quaternion _overviewRotation = DefaultRotation;
        private float _overviewDistance;
        private float _followYaw, _followPitch, _followDistance = FollowDistance, _followTargetDistance = FollowDistance;
        private Vector3 _switchOffset; // decays to zero after a Retarget

        // Screen shake: "trauma" (0..1) added by big events, decays over time; the shake is trauma squared, so
        // small bumps stay subtle and big ones kick. Applied as a small rotation, so it reads the same at any zoom.
        private const float MaxShakeDegrees = 1.6f, TraumaDecay = 1.4f;
        private float _trauma;

        public Camera Camera => _camera;
        public bool IsFollowing => _following;

        /// <summary>Distance from the camera to the Earth's centre (line widths scale with it).</summary>
        public float Distance => _camera != null ? _camera.transform.position.magnitude : _distance;

        /// <summary>World size of one screen pixel at distance 1 (multiply by the distance to an object).</summary>
        public float PixelAngle => 2f * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, Screen.height);

        /// <summary>World size that is <paramref name="pixels"/> pixels tall at point <paramref name="p"/>.</summary>
        public float PixelsAt(Vector3 p, float pixels) => (transform.position - p).magnitude * PixelAngle * pixels;

        /// <summary>
        /// Size of the object the launch cam is chasing: shown as a model a few percent of the view tall, while
        /// everything else stays at its pixel size (so the real spacing between objects stays visible).
        /// </summary>
        public float HeroSize => 0.048f * _followDistance * Smooth(_blend);

        /// <summary>Zooms the overview so a sphere of this radius fills the usable area.</summary>
        public void FrameRadius(float radius)
        {
            float usableHalfHeight = Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * UsableHeightFraction;
            _targetDistance = Mathf.Clamp(radius * FrameMargin / usableHalfHeight, MinDistance, _maxDistance);
            _defaultDistance = _targetDistance;
        }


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
            cam.nearClipPlane = 0.01f;
            cam.farClipPlane = 400f;

            var rig = cam.gameObject.GetComponent<OrbitCamera>();
            if (rig == null) rig = cam.gameObject.AddComponent<OrbitCamera>();
            rig._camera = cam;
            float outer = 0;
            foreach (var s in config.shells) outer = Mathf.Max(outer, (float)s.outerRadius);
            // Allow zooming out to well past the outermost band; start framed on LEO (EarthView reframes on band change).
            float usableHalfHeight = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * UsableHeightFraction;
            rig._maxDistance = outer * FrameMargin / usableHalfHeight * 1.6f;
            rig.FrameRadius((float)config.shells[0].outerRadius);
            rig._distance = rig._targetDistance;
            rig.Apply(true);
            return rig;
        }

        // ------------------------------------------------------------------ close-up API

        /// <summary>
        /// Starts (or keeps) chasing a target. <paramref name="outward"/> and <paramref name="velocity"/> pick a
        /// good first angle (behind and above the target, Earth below) when the chase starts.
        /// </summary>
        public void Follow(Vector3 target, Vector3 velocity)
        {
            _target = target;
            if (_following) return;
            _following = true;
            _overviewRotation = _rotation;
            _overviewDistance = _targetDistance;
            Vector3 outward = target.sqrMagnitude > 1e-6f ? target.normalized : Vector3.up;
            Vector3 back = velocity.sqrMagnitude > 1e-8f ? -velocity.normalized : Vector3.Cross(outward, Vector3.up).normalized;
            Vector3 offset = (outward * 0.75f + back * 0.65f).normalized; // pivot -> camera
            _followPitch = Mathf.Asin(Mathf.Clamp(offset.y, -1f, 1f)) * Mathf.Rad2Deg;
            _followYaw = Mathf.Atan2(-offset.x, -offset.z) * Mathf.Rad2Deg;
            _followDistance = _followTargetDistance = FollowDistance;
        }

        /// <summary>Moves the chased point without changing the angle (call every frame while following).</summary>
        public void UpdateTarget(Vector3 target) => _target = target;

        /// <summary>Switches to a different target: the camera glides over instead of jumping.</summary>
        public void Retarget(Vector3 target)
        {
            _switchOffset += _target - target;
            _target = target;
        }

        /// <summary>Adds screen shake (0..1; 0.1 = a nudge, 0.5 = a hit, 1 = a catastrophe).</summary>
        public void Shake(float trauma) => _trauma = Mathf.Clamp01(_trauma + trauma);

        public void StopFollow()
        {
            if (!_following) return;
            _following = false;
            _rotation = _overviewRotation;
            _targetDistance = _overviewDistance;
        }

        // ------------------------------------------------------------------ update

        private void LateUpdate()
        {
            HandleInput();
            float dt = Time.unscaledDeltaTime;
            float k = 1f - Mathf.Exp(-dt * 10f);
            _distance = Mathf.Lerp(_distance, _targetDistance, k);
            _followDistance = Mathf.Lerp(_followDistance, _followTargetDistance, k);
            _switchOffset *= Mathf.Exp(-dt * 3f);
            _blend = Mathf.MoveTowards(_blend, _following ? 1f : 0f, dt / TransitionTime);
            _trauma = Mathf.Max(0f, _trauma - dt * TraumaDecay);
            Apply(false);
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
                    if (_following)
                    {
                        _followYaw -= d.x * k;
                        _followPitch = Mathf.Clamp(_followPitch - d.y * k, -MaxPitch, MaxPitch);
                    }
                    else
                    {
                        // Rotate about the camera's own up and right axes: a free trackball orbit.
                        _rotation = (_rotation
                            * Quaternion.AngleAxis(-d.x * k, Vector3.up)
                            * Quaternion.AngleAxis(-d.y * k, Vector3.right)).normalized;
                    }
                }
            }
            float scroll = Input.mouseScrollDelta.y;
            if (!overUi && Mathf.Abs(scroll) > 0.01f)
            {
                float f = Mathf.Pow(0.88f, scroll);
                if (_following) _followTargetDistance = Mathf.Clamp(_followTargetDistance * f, FollowMin, FollowMax);
                else _targetDistance = Mathf.Clamp(_targetDistance * f, MinDistance, _maxDistance);
            }
            if (Input.GetKeyDown(KeyCode.R) && !_following)
            {
                _rotation = DefaultRotation;
                _targetDistance = _defaultDistance;
            }
#endif
        }

        private void Apply(bool snap)
        {
            // Overview pose around the Earth's centre, close-up pose around the target; blend between them.
            var overRot = _rotation;
            Vector3 overPos = overRot * new Vector3(0, 0, -_distance);
            var followRot = Quaternion.Euler(_followPitch, _followYaw, 0);
            Vector3 target = _target + _switchOffset;
            Vector3 followPos = target + followRot * new Vector3(0, 0, -_followDistance);
            // Never inside the Earth.
            if (followPos.magnitude < 1.03f) followPos = followPos.normalized * 1.03f;

            float b = Smooth(_blend);
            Vector3 pivot = Vector3.Lerp(Vector3.zero, target, b);
            Vector3 pos = Vector3.Lerp(overPos, followPos, b);
            // Arc out during the transition instead of cutting through the planet.
            pos += pos.normalized * (Mathf.Sin(b * Mathf.PI) * 1.2f);
            transform.position = pos;
            Vector3 up = Vector3.Slerp(overRot * Vector3.up, followRot * Vector3.up, b);
            Vector3 look = pivot - pos;
            if (look.sqrMagnitude > 1e-10f) transform.rotation = Quaternion.LookRotation(look, up);
            if (_trauma > 0f)
            {
                float shake = _trauma * _trauma * MaxShakeDegrees, t = Time.unscaledTime * 22f;
                transform.rotation *= Quaternion.Euler(
                    shake * (Mathf.PerlinNoise(t, 0.1f) * 2f - 1f),
                    shake * (Mathf.PerlinNoise(0.3f, t) * 2f - 1f),
                    shake * 0.6f * (Mathf.PerlinNoise(t, 5.7f) * 2f - 1f));
            }

            if (snap || !Mathf.Approximately(_camera.aspect, _lastAspect))
            {
                _lastAspect = _camera.aspect;
                _camera.ResetProjectionMatrix();
                var p = _camera.projectionMatrix;
                // Shift the projection centre to the middle of the usable area (NDC offset = -m02 / -m12).
                float cx = (LeftPanelFraction + (1f - LeftPanelFraction - RightPanelFraction) * 0.5f) - 0.5f;
                float cy = (BottomBarFraction + UsableHeightFraction * 0.5f) - 0.5f;
                p.m02 = -2f * cx;
                p.m12 = -2f * cy;
                _camera.projectionMatrix = p;
            }
        }

        private static float Smooth(float x) => x * x * (3f - 2f * x);
    }
}
