using Orbital.Core;
using Orbital.Physics;
using UnityEngine;
using UnityEngine.EventSystems;

namespace Orbital.View
{
    /// <summary>
    /// Perspective camera orbiting a pivot. Overview: the pivot is the Earth's centre, seen from above the equator so
    /// the continents, the day/night line and the orbital bands all show; dragging orbits it freely in any direction
    /// (no pole limit, can roll over the top). A new game opens with a short swoop into this view. Moon view: the same
    /// round the Moon, while its base is open; it travels there and back by zooming out and in again. Close-up: the pivot
    /// is a moving target (see <see cref="LaunchCam"/>) and the camera chases it from close range. Drag with the middle
    /// mouse button to orbit freely in every view, from anywhere on the screen; the left and right buttons do the same
    /// outside the UI, but keep the close-up's horizon level. Scroll to zoom, R to reset. On a touch screen one finger
    /// drags, two drag freely and pinch to zoom, and a double tap resets. The projection is shifted so the pivot sits in
    /// the middle of the area between the UI panels.
    /// </summary>
    public sealed class OrbitCamera : MonoBehaviour
    {
        private const float DefaultPitch = 30f, DefaultYaw = -90f;
        private const float MaxPitch = 89.5f; // level drags in the close-up only; every other orbit is unlimited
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
        private bool _dragging, _dragFree; // free: with the middle button
        private Vector2 _lastMouse;
        private PostFx _post;

        // Close-up state: the overview pose is kept so leaving restores it.
        private bool _following;
        private Vector3 _target;
        private float _blend; // 0 = overview, 1 = close-up
        private Quaternion _overviewRotation = DefaultRotation;
        private float _overviewDistance;
        private Quaternion _followRotation = Quaternion.identity, _followHome = Quaternion.identity; // in _followFrame; home = as it started
        private float _followDistance = FollowDistance, _followTargetDistance = FollowDistance;
        private Vector3 _switchOffset; // decays to zero after a Retarget

        // Moon view: its own pivot, which moves and turns under the camera, and its own angle and zoom.
        private const float MoonTravelTime = 2.6f;
        /// <summary>Furthest out: the Earth and the whole flight to the Moon are in sight.</summary>
        private const float MoonMaxDistance = 190f;
        private Vector3 _moon;
        private Quaternion _moonFrame = Quaternion.identity;
        private float _moonRadius = 0.27f, _moonBlend, _moonDistance, _moonTargetDistance;
        private Quaternion _moonRotation = Quaternion.identity, _moonGoal = Quaternion.identity; // in the Moon's own frame
        private bool _moonTurning;
        private int _moonFacing = -1;
        private Quaternion _followFrame = Quaternion.identity;

        /// <summary>A menu covers the view: the camera ignores the mouse.</summary>
        public bool Locked { get; set; }

        /// <summary>The Moon takes the Earth's place in the middle of the overview.</summary>
        public bool MoonSelected { get; set; }

        /// <summary>Which way is up in the close-up: north near the Earth, away from the ground near the Moon.</summary>
        public Vector3 FollowUp { get; set; } = Vector3.up;

        // Screen shake: "trauma" (0..1) added by big events, decays over time; the shake is trauma squared, so
        // small bumps stay subtle and big ones kick. Applied as a small rotation, so it reads the same at any zoom.
        private const float MaxShakeDegrees = 1.6f, TraumaDecay = 1.4f;
        private float _trauma;

        public Camera Camera => _camera;
        public bool IsFollowing => _following;

        /// <summary>Distance from the camera to the Earth's centre (line widths scale with it).</summary>
        public float Distance => _camera != null ? _camera.transform.position.magnitude : _distance;

        /// <summary>World size of one screen pixel (a coarse one on phones) at distance 1 (multiply by the distance to an object).</summary>
        public float PixelAngle => 2f * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) / ScreenLayout.PixelHeight;

        /// <summary>World size that is <paramref name="pixels"/> pixels tall at point <paramref name="p"/>.</summary>
        public float PixelsAt(Vector3 p, float pixels) => (transform.position - p).magnitude * PixelAngle * pixels;

        /// <summary>
        /// Distance that sets the size of something drawn a few pixels across. From out near the Moon, what circles the Earth
        /// would cover it up: beyond this it shrinks with the Earth.
        /// </summary>
        public static float SizeDistance(Vector3 p, float distance) => distance > 30f && p.sqrMagnitude < 144f ? 30f : distance;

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
            _moonDistance *= k;
            _moonTargetDistance *= k;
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
            cam.cullingMask &= ~(1 << WorldSpace.StageLayer);
            // Phones have finer pixels and less to spare.
            if (Application.isMobilePlatform) QualitySettings.antiAliasing = 2;
            else if (QualitySettings.antiAliasing < 4) QualitySettings.antiAliasing = 4;

            var rig = cam.gameObject.GetComponent<OrbitCamera>();
            if (rig == null) rig = cam.gameObject.AddComponent<OrbitCamera>();
            rig._camera = cam;
            rig._post = PostFx.Attach(cam);
            rig._intro = 0f;
            rig._rotation = DefaultRotation;
            // Allow zooming out until the Moon's orbit fits; start framed on LEO (EarthView reframes on band change).
            double widest = MoonOrbit.DistanceKm * (1 + MoonOrbit.Eccentricity) / PhysicsConstants.EarthRadiusKm;
            rig._maxDistance = (float)widest * FrameMargin / Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad) * 1.2f;
            rig.FrameRadius((float)config.shells[0].outerRadius);
            rig._distance = rig._targetDistance;
            rig.Apply(true);
            return rig;
        }

        // ------------------------------------------------------------------ Moon view API

        /// <summary>Where the Moon is and how it is turned (every frame, before this camera moves).</summary>
        public void SetMoon(Vector3 centre, Quaternion frame, float radius)
        {
            _moon = centre;
            _moonFrame = frame;
            _moonRadius = radius;
            if (_moonDistance <= 0f) _moonDistance = _moonTargetDistance = MoonFramed;
        }

        /// <summary>Distance at which the Moon fills most of the usable area.</summary>
        private float MoonFramed => _moonRadius * 1.45f / (Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * UsableHeight);

        /// <summary>
        /// Turns the Moon view to a place on the Moon (a direction in the Moon's own frame), seen at a slant. Does nothing
        /// while <paramref name="id"/> stays the same, so the player can look around.
        /// </summary>
        public void FaceMoon(Vector3 place, int id)
        {
            if (id == _moonFacing) return;
            _moonFacing = id;
            // From a little towards the equator and to the side, north up.
            Vector3 side = Vector3.Cross(Vector3.up, Mathf.Abs(place.y) < 0.95f ? place : Vector3.right).normalized;
            Vector3 from = (place + side * 0.30f + new Vector3(0, -0.62f * place.y, 0) + (Mathf.Abs(place.y) > 0.95f ? Vector3.right * 0.75f : Vector3.up * 0.22f)).normalized;
            _moonGoal = Quaternion.LookRotation(-from, Vector3.up);
            _moonTurning = true;
            if (_moonBlend > 0f) return;
            _moonRotation = _moonGoal; // not there yet: nothing to turn from
            _moonDistance = _moonTargetDistance = MoonFramed;
        }

        // ------------------------------------------------------------------ close-up API

        /// <summary>
        /// Starts (or keeps) chasing a target. <paramref name="outward"/> (away from the ground) and
        /// <paramref name="velocity"/> pick a good first angle (behind and above the target) when the chase starts.
        /// </summary>
        public void Follow(Vector3 target, Vector3 outward, Vector3 velocity)
        {
            _target = target;
            if (_following) return;
            _followFrame = Quaternion.FromToRotation(Vector3.up, FollowUp);
            _following = true;
            _overviewRotation = _rotation;
            _overviewDistance = _targetDistance;
            outward = outward.sqrMagnitude > 1e-6f ? outward.normalized : Vector3.up;
            Vector3 back = velocity.sqrMagnitude > 1e-8f ? -velocity.normalized : Vector3.Cross(outward, Vector3.up).normalized;
            Vector3 offset = Quaternion.Inverse(_followFrame) * (outward * 0.75f + back * 0.65f).normalized; // pivot -> camera
            float pitch = Mathf.Asin(Mathf.Clamp(offset.y, -1f, 1f)) * Mathf.Rad2Deg, yaw = Mathf.Atan2(-offset.x, -offset.z) * Mathf.Rad2Deg;
            _followRotation = _followHome = Quaternion.Euler(pitch, yaw, 0);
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
            _moonBlend = Mathf.MoveTowards(_moonBlend, MoonSelected ? 1f : 0f, Mathf.Min(dt, 0.05f) / MoonTravelTime);
            if (!MoonSelected && _moonBlend <= 0f) _moonFacing = -1;
            _moonDistance = Mathf.Lerp(_moonDistance, _moonTargetDistance, k);
            if (_moonTurning)
            {
                _moonRotation = Quaternion.Slerp(_moonRotation, _moonGoal, 1f - Mathf.Exp(-dt * 3.5f));
                if (Quaternion.Angle(_moonRotation, _moonGoal) < 0.05f) _moonTurning = false;
            }
            var level = Quaternion.FromToRotation(_followFrame * Vector3.up, FollowUp) * _followFrame;
            _followFrame = Quaternion.Slerp(_followFrame, level, 1f - Mathf.Exp(-dt * 2.5f));
            _trauma = Mathf.Max(0f, _trauma - dt * TraumaDecay);
            _post.Kick = _trauma;
            _intro = Mathf.MoveTowards(_intro, 1f, Mathf.Min(dt, 0.05f) / IntroTime); // a slow first frame does not skip it
            Apply(false);
        }

        private void HandleInput()
        {
            if (Locked) { _dragging = false; return; }
            if (TouchInput.Active) HandleTouch();
            else HandleMouse();
            if (GameInput.Down(KeyCode.R)) ResetView();
        }

        private void HandleTouch()
        {
            _dragging = false;
            if (TouchInput.Count > 0)
            {
                Turn(TouchInput.Drag / Mathf.Max(1, Screen.height), TouchInput.Count > 1);
                Zoom(1f / TouchInput.Pinch);
            }
            if (TouchInput.DoubleTapped) ResetView();
        }

        private void HandleMouse()
        {
            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            // The panels have no use for the middle button, so an orbit can start on top of them too.
            bool orbit = GameInput.OrbitStarted;
            if (orbit || !_dragging && !overUi && GameInput.DragStarted)
            {
                _dragging = true;
                _dragFree = orbit;
                _lastMouse = GameInput.MousePosition;
            }
            if (_dragging)
            {
                if (!(_dragFree ? GameInput.OrbitHeld : GameInput.DragHeld)) _dragging = false;
                else
                {
                    Vector2 d = (GameInput.MousePosition - _lastMouse) / Mathf.Max(1, Screen.height); // in screen heights
                    _lastMouse = GameInput.MousePosition;
                    Turn(d, _dragFree);
                }
            }
            float scroll = GameInput.Scroll;
            if (!overUi && Mathf.Abs(scroll) > 0.01f) Zoom(Mathf.Pow(0.88f, scroll));
        }

        /// <summary>Turns the view by a drag, in screen heights.</summary>
        private void Turn(Vector2 d, bool free)
        {
            if (_following) _followRotation = free ? Orbit(_followRotation, d * HalfTurn) : OrbitLevel(_followRotation, d * HalfTurn);
            else if (MoonSelected)
            {
                if (d != Vector2.zero) _moonTurning = false;
                _moonRotation = Orbit(_moonRotation, d * TurnPerScreen(_moonDistance / _moonRadius));
            }
            else _rotation = Orbit(_rotation, d * TurnPerScreen(_distance));
        }

        /// <summary>Multiplies the distance.</summary>
        private void Zoom(float f)
        {
            if (_following) _followTargetDistance = Mathf.Clamp(_followTargetDistance * f, FollowMin, FollowMax);
            else if (MoonSelected) _moonTargetDistance = Mathf.Clamp(_moonTargetDistance * f, _moonRadius * 1.3f, MoonMaxDistance);
            else _targetDistance = Mathf.Clamp(_targetDistance * f, MinDistance, _maxDistance);
        }

        private void ResetView()
        {
            if (_following)
            {
                _followRotation = _followHome;
                _followTargetDistance = FollowDistance;
            }
            else if (MoonSelected)
            {
                _moonTurning = true;
                _moonTargetDistance = MoonFramed;
            }
            else
            {
                _rotation = DefaultRotation;
                _targetDistance = _defaultDistance;
            }
        }

        /// <summary>Degrees the view turns for a drag as long as the screen is high.</summary>
        private const float HalfTurn = 180f;

        /// <summary>
        /// The same for a view of a globe from <paramref name="distance"/> of its radii: close to it the view turns more
        /// slowly, so that the ground stays under the pointer.
        /// </summary>
        private float TurnPerScreen(float distance) =>
            Mathf.Min(HalfTurn, 2f * Mathf.Tan(_camera.fieldOfView * 0.5f * Mathf.Deg2Rad) * (distance - 1f) * Mathf.Rad2Deg);

        /// <summary>Turns about the camera's own up and right axes: a free orbit in any direction, over the poles too.</summary>
        private static Quaternion Orbit(Quaternion rotation, Vector2 degrees) =>
            (rotation * Quaternion.AngleAxis(-degrees.x, Vector3.up) * Quaternion.AngleAxis(-degrees.y, Vector3.right)).normalized;

        /// <summary>Turns round the vertical axis and up or down, but not over the top, so the horizon keeps its tilt.</summary>
        private static Quaternion OrbitLevel(Quaternion rotation, Vector2 degrees)
        {
            float pitch = -Mathf.Asin(Mathf.Clamp((rotation * Vector3.forward).y, -1f, 1f)) * Mathf.Rad2Deg;
            float turn = Mathf.Clamp(pitch - degrees.y, -MaxPitch, MaxPitch) - pitch;
            if ((rotation * Vector3.up).y < 0f) turn = -degrees.y; // upside down after a free orbit
            return (Quaternion.AngleAxis(-degrees.x, Vector3.up) * rotation * Quaternion.AngleAxis(turn, Vector3.right)).normalized;
        }

        private void Apply(bool snap)
        {
            // Overview pose around the Earth's or the Moon's centre, close-up pose around the target; blend between them.
            float away = (1f - _intro) * (1f - _intro) * (1f - _intro); // the opening swoop: fast, then settling
            var overRot = Quaternion.AngleAxis(IntroTurn * away, Vector3.up) * _rotation;
            Vector3 overPos = overRot * new Vector3(0, 0, -_distance * (1f + IntroPull * away));
            Vector3 centre = Vector3.zero;
            if (_moonBlend > 0f)
            {
                // Away from the one, across, and in to the other: far enough out in between to see where it is going.
                float s = Smooth(_moonBlend), from = Mathf.Log(overPos.magnitude), to = Mathf.Log(_moonDistance);
                float rise = Mathf.Max(0f, Mathf.Log(_moon.magnitude * 1.3f) - 0.5f * (from + to));
                float distance = Mathf.Exp(Mathf.Lerp(from, to, s) + rise * Mathf.Sin(s * Mathf.PI));
                centre = Vector3.Lerp(Vector3.zero, _moon, Smooth(Mathf.Clamp01((s - 0.15f) / 0.7f)));
                overRot = Quaternion.Slerp(overRot, _moonFrame * _moonRotation, s);
                overPos = centre + overRot * new Vector3(0, 0, -distance);
            }
            var followRot = _followFrame * _followRotation;
            Vector3 target = _target + _switchOffset;
            Vector3 followPos = target + followRot * new Vector3(0, 0, -_followDistance);
            // Never inside the Earth or the Moon.
            if (followPos.magnitude < 1.03f) followPos = followPos.normalized * 1.03f;
            Vector3 overMoon = followPos - _moon;
            if (overMoon.magnitude < _moonRadius * 1.03f) followPos = _moon + overMoon.normalized * (_moonRadius * 1.03f);

            float b = Smooth(_blend);
            Vector3 pivot = Vector3.Lerp(centre, target, b);
            Vector3 pos = Vector3.Lerp(overPos, followPos, b);
            // Arc out during the transition instead of cutting through the planet.
            float arc = Mathf.Sin(b * Mathf.PI), nearEarth = 1f - Mathf.InverseLerp(8f, 14f, pos.magnitude), nearMoon = 1f - Mathf.InverseLerp(2f, 5f, (pos - _moon).magnitude);
            pos += pos.normalized * (arc * 1.2f * nearEarth) + (pos - _moon).normalized * (arc * 0.3f * nearMoon);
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
            // The canvas grows sideways on screens wider than its reference, upwards on narrower ones.
            Vector2 canvas = ScreenLayout.Reference;
            float shape = canvas.x / canvas.y, width = canvas.x * Mathf.Max(1f, aspect / shape), height = canvas.y * Mathf.Max(1f, shape / aspect);
            return new Vector2((_left - _right) * 0.5f / width, (_bottom - _top) * 0.5f / height);
        }

        /// <summary>
        /// Part of the screen's height left free by the bars. Screens narrower than the canvas reference count as that
        /// shape: there the width limits the view.
        /// </summary>
        private float UsableHeight => 1f - (_top + _bottom) / ScreenLayout.Reference.y;

        private static float Smooth(float x) => x * x * (3f - 2f * x);
    }
}
