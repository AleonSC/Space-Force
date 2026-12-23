using Orbital.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Orbital.View
{
    /// <summary>
    /// Perspective camera orbiting a pivot. Overview: the pivot is the Earth's centre, seen from above the equator so
    /// the continents, the day/night line and the orbital bands all show; dragging orbits it freely in any direction
    /// (no pole limit, can roll over the top). A new game opens with a short swoop into this view. Close-up: the pivot
    /// is a moving target (see <see cref="LaunchCam"/>) and the camera chases it from close range. Drag (left or right
    /// mouse, outside the UI) to rotate, scroll to zoom, R to reset. The projection is shifted so the pivot sits in
    /// the middle of the area between the UI panels.
    /// </summary>
    public sealed class OrbitCamera : MonoBehaviour
    {
        // Insets are in canvas units. The canvas is 1920x1080 at 16:9 and grows sideways on wider screens, upwards on
        // narrower ones.
        private const float CanvasWidth = 1920f, CanvasHeight = 1080f, CanvasAspect = CanvasWidth / CanvasHeight;

        private const float DefaultPitch = 30f, DefaultYaw = -90f;
        private const float MaxPitch = 89.5f; // close-up only; the overview orbit is unlimited
        private const float MinDistance = 1.25f;
        /// <summary>Extra room around the framed band.</summary>
        private const float FrameMargin = 1.15f;
        private const float FollowDistance = 0.32f, FollowMin = 0.08f, FollowMax = 2.5f;
        /// <summary>Seconds to fly between overview and close-up.</summary>
        private const float TransitionTime = 1.1f;
        /// <summary>Opening swoop: seconds, how much further out it starts, and how far round (degrees).</summary>
        private const float IntroTime = 3.2f, IntroPull = 1.5f, IntroTurn = 50f;

        private Camera _camera;
        private static readonly Quaternion DefaultRotation = Quaternion.Euler(DefaultPitch, DefaultYaw, 0);
        // Overview orientation as a quaternion so the orbit has no gimbal lock or pitch limit.
        private Quaternion _rotation = DefaultRotation;
        private float _distance, _targetDistance, _defaultDistance, _maxDistance;
        private float _lastAspect = -1, _intro;
        private float _left, _right, _top, _bottom; // edges covered by the interface
        private bool _insetsChanged;
        private bool _dragging;
        private Vector2 _lastMouse;
        private PostFx _post;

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
            float usableHalfHeight = Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * UsableHeight;
            _targetDistance = Mathf.Clamp(radius * FrameMargin / usableHalfHeight, MinDistance, _maxDistance);
            _defaultDistance = _targetDistance;
        }

        /// <summary>
        /// Tells the camera how much of each edge the interface covers (canvas units). The view centres on what is left
        /// and zooms with its height, so putting panels away makes the planet bigger.
        /// </summary>
        public void SetInsets(float left, float right, float top, float bottom)
        {
            if (Mathf.Abs(left - _left) + Mathf.Abs(right - _right) + Mathf.Abs(top - _top) + Mathf.Abs(bottom - _bottom) < 0.05f) return;
            float before = UsableHeight;
            _left = left;
            _right = right;
            _top = top;
            _bottom = bottom;
            _insetsChanged = true;
            float k = before / UsableHeight;
            _distance = Mathf.Max(MinDistance, _distance * k);
            _targetDistance = Mathf.Max(MinDistance, _targetDistance * k);
            _defaultDistance = Mathf.Max(MinDistance, _defaultDistance * k);
            _overviewDistance = Mathf.Max(MinDistance, _overviewDistance * k);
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
            cam.farClipPlane = 700f;
            cam.allowHDR = true;
            cam.allowMSAA = true;
            cam.renderingPath = RenderingPath.Forward;
            if (QualitySettings.antiAliasing < 4) QualitySettings.antiAliasing = 4;

            var rig = cam.gameObject.GetComponent<OrbitCamera>();
            if (rig == null) rig = cam.gameObject.AddComponent<OrbitCamera>();
            rig._camera = cam;
            rig._post = PostFx.Attach(cam);
            rig._intro = 0f;
            rig._rotation = DefaultRotation;
            // Allow zooming out to well past the widest asteroid orbit; start framed on LEO (EarthView reframes on band change).
            double widest = config.asteroidOrbitMax * (1 + config.asteroidMaxEccentricity) / (1 - config.asteroidMaxEccentricity);
            rig._maxDistance = (float)widest * FrameMargin / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.7f;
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
            _post.Kick = _trauma;
            _intro = Mathf.MoveTowards(_intro, 1f, Mathf.Min(dt, 0.05f) / IntroTime); // a slow first frame does not skip it
            Apply(false);
        }

        private void HandleInput()
        {
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            bool down = GameInput.DragHeld;
            if (!_dragging && down && !overUi && GameInput.DragStarted)
            {
                _dragging = true;
                _lastMouse = GameInput.MousePosition;
            }
            if (_dragging)
            {
                if (!down) _dragging = false;
                else
                {
                    Vector2 d = GameInput.MousePosition - _lastMouse;
                    _lastMouse = GameInput.MousePosition;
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
            float scroll = GameInput.Scroll;
            if (!overUi && Mathf.Abs(scroll) > 0.01f)
            {
                float f = Mathf.Pow(0.88f, scroll);
                if (_following) _followTargetDistance = Mathf.Clamp(_followTargetDistance * f, FollowMin, FollowMax);
                else _targetDistance = Mathf.Clamp(_targetDistance * f, MinDistance, _maxDistance);
            }
            if (GameInput.Down(KeyCode.R) && !_following)
            {
                _rotation = DefaultRotation;
                _targetDistance = _defaultDistance;
            }
        }

        private void Apply(bool snap)
        {
            // Overview pose around the Earth's centre, close-up pose around the target; blend between them.
            float away = (1f - _intro) * (1f - _intro) * (1f - _intro); // the opening swoop: fast, then settling
            var overRot = Quaternion.AngleAxis(IntroTurn * away, Vector3.up) * _rotation;
            Vector3 overPos = overRot * new Vector3(0, 0, -_distance * (1f + IntroPull * away));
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

            if (snap || _insetsChanged || !Mathf.Approximately(_camera.aspect, _lastAspect))
            {
                _insetsChanged = false;
                _lastAspect = _camera.aspect;
                Vector2 offset = ViewOffset(_lastAspect);
                _post.ViewCentre = new Vector2(0.5f, 0.5f) + offset;
                _camera.ResetProjectionMatrix();
                var p = _camera.projectionMatrix;
                // Shift the projection centre to the middle of the usable area (NDC offset = -m02 / -m12).
                p.m02 = -2f * offset.x;
                p.m12 = -2f * offset.y;
                _camera.projectionMatrix = p;
            }
        }

        /// <summary>Middle of the area between the panels, relative to the middle of the screen (viewport units).</summary>
        private Vector2 ViewOffset(float aspect)
        {
            float width = CanvasWidth * Mathf.Max(1f, aspect / CanvasAspect), height = CanvasHeight * Mathf.Max(1f, CanvasAspect / aspect);
            return new Vector2((_left - _right) * 0.5f / width, (_bottom - _top) * 0.5f / height);
        }

        /// <summary>Part of the screen's height left free by the bars. Narrow screens count as 16:9: there the width limits the view.</summary>
        private float UsableHeight => 1f - (_top + _bottom) / CanvasHeight;

        private static float Smooth(float x) => x * x * (3f - 2f * x);
    }
}
