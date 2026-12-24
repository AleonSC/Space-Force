using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// The close-up behind the sweep window: a second camera that flies beside the debris the sweep is hitting. On the map
    /// a piece is a speck, so here it gets a detailed model at its real place in orbit, with the real Earth, sun and sky
    /// behind it. The beam comes up from the ground, heats and eats into the piece until it breaks up; then the camera cuts
    /// to the next one. Smaller junk drifts past, and one of those is shot for every other piece the sweep removes, so the
    /// picture keeps pace with the count. Each shot starts where its target is, and then runs in slow motion. Large tracked objects are not destroyed: the beam pushes them out of orbit.
    /// Nothing here changes the simulation. It draws only while the window is open.
    /// </summary>
    [DefaultExecutionOrder(110)] // after everything has moved
    public sealed class SweepCam : MonoBehaviour
    {
        public enum Stage { Searching, Aiming, Burning, Destroyed, Pushed }

        /// <summary>World size of one model unit. Far larger than life (as everything on the map is), so floats stay exact.</summary>
        private const float Unit = 0.01f;
        private const float FieldOfView = 34f, Distance = 5.6f;
        /// <summary>How far below the target the Earth's edge shows, in degrees.</summary>
        private const float Horizon = 3.5f;
        /// <summary>Degrees that the camera stands aside from the line to the sun, so the light falls across the target.</summary>
        private const float SunAside = 58f;
        /// <summary>
        /// Game seconds that pass in the picture per second, whatever the game speed: at full speed a low orbit takes a
        /// few seconds, and at x8 only one.
        /// </summary>
        private const double SlowMotion = 0.4;
        private const float AimTime = 0.55f, BurnTime = 1.25f, BreakTime = 1.05f, PushTime = 2.6f;

        private const int Drifters = 9, Shots = 4, RingSegments = 64, LinePoints = 14;
        private const float ShotBurn = 0.12f, ShotTime = 0.42f;

        private static readonly Color Beam = new Color(1f, 0.20f, 0.30f), BeamCore = new Color(1f, 0.80f, 0.86f);
        private static readonly Color Fire = new Color(1f, 0.52f, 0.18f), Hot = new Color(1f, 0.86f, 0.62f), Plasma = new Color(0.62f, 0.72f, 1f);
        private static readonly Color Glare = new Color(1f, 0.70f, 0.72f, 0.55f), RedGlare = new Color(1f, 0.14f, 0.20f, 0.07f);
        private static readonly Color BlastGlare = new Color(1f, 0.80f, 0.55f, 0.42f), FireGlare = new Color(1f, 0.40f, 0.12f, 0.24f);
        private static readonly Color Vapour = new Color(0.55f, 0.50f, 0.50f, 0.20f);

        private static readonly int HitId = Shader.PropertyToID("_Hit"), BurntId = Shader.PropertyToID("_Burnt"), HeatId = Shader.PropertyToID("_Heat");
        private static readonly int CrackId = Shader.PropertyToID("_Crack"), CrumbleId = Shader.PropertyToID("_Crumble"), PieceId = Shader.PropertyToID("_Piece");
        private static readonly int NoiseId = Shader.PropertyToID("_Noise"), SeedsId = Shader.PropertyToID("_Seeds");
        private static readonly int FlashId = Shader.PropertyToID("_Flash"), FlashColorId = Shader.PropertyToID("_FlashColor"), DashesId = Shader.PropertyToID("_Dashes");

        /// <summary>A small piece passing by; shot down at <see cref="shot"/> seconds, unless that is negative.</summary>
        private struct Drifter
        {
            public SweepModels.Model model;
            public Vector3 at, velocity, axis; // in the view: right, up, away (model units)
            public Quaternion turn;
            public float scale, spin, shot, wait;
            public int beam;
        }

        private GameController _controller;
        private OrbitCamera _main;
        private SpaceBackdrop _sky;
        private EarthView _earth;
        private ObjectsView _objects;
        private DebrisCloudView _debris;
        private readonly System.Random _rng = new System.Random(41);

        private Camera _camera;
        private RenderTexture _picture;
        private Transform _stage;
        private SweepModels _models;
        private Material _burn, _beamMaterial, _coreMaterial, _pulseMaterial;
        private MaterialPropertyBlock _props;
        private ParticleSystem _light, _smoke, _sparks;
        private LineRenderer _halo, _core, _pulses, _ring;
        private readonly LineRenderer[] _shots = new LineRenderer[Shots];

        // The target.
        private SweepModels.Model _model;
        private OrbitalElements _orbit; // as it was when the camera cut to it
        private double _clock; // game time in the picture
        private int _objectId; // of a tracked object; 0 = a small piece
        private bool _pushing;
        private int _shell = -1, _last = -1;
        private float _time, _scale, _spin, _heading, _noise;
        private Quaternion _turn;
        private Vector3 _axis, _hit, _site;
        private readonly Vector3[] _throw = new Vector3[SweepModels.Pieces], _tumble = new Vector3[SweepModels.Pieces];

        // What the sweep has hit since, for the next cut.
        private bool _nextFound;
        private float _nextScore;
        private OrbitalElements _next;
        private int _nextObject;
        private float _shotsDue, _shotTimer, _shotGap;
        private readonly Drifter[] _drifters = new Drifter[Drifters];
        private float _plumeDue, _sparksDue, _smokeDue, _shake;

        /// <summary>What the camera sees (null until <see cref="SetSize"/>).</summary>
        public Texture Picture => _picture;
        public Stage State { get; private set; }
        /// <summary>Name of what is in the crosshairs.</summary>
        public string TargetName => _model != null ? _model.name : "";
        public bool HasTarget => _model != null;
        /// <summary>How far the job is done, 0..1.</summary>
        public float Progress { get; private set; }
        /// <summary>Middle of the target in the picture (0..1), and half its size as a share of the picture's height.</summary>
        public Vector2 TargetAt { get; private set; }
        public float TargetSize { get; private set; }
        public double AltitudeKm { get; private set; }
        /// <summary>Speed of the target in its orbit (km/s).</summary>
        public double Speed { get; private set; }
        /// <summary>Seconds since the camera cut to this target.</summary>
        public float SinceCut => _time;

        public static SweepCam Create(Transform parent, GameController controller, OrbitCamera main, SpaceBackdrop sky, EarthView earth, ObjectsView objects,
            DebrisCloudView debris)
        {
            var go = new GameObject("SweepCam");
            go.transform.SetParent(parent, false);
            var camera = go.AddComponent<Camera>();
            camera.enabled = false;
            camera.clearFlags = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.cullingMask = 1 << WorldSpace.BackdropLayer | 1 << WorldSpace.StageLayer;
            camera.fieldOfView = FieldOfView;
            camera.nearClipPlane = 0.004f;
            camera.farClipPlane = 700f;
            camera.renderingPath = RenderingPath.Forward;
            camera.allowHDR = true;
            camera.allowMSAA = true;
            camera.depth = main.Camera.depth - 1f;
            PostFx.AttachToPicture(camera);

            var v = go.AddComponent<SweepCam>();
            v._camera = camera;
            v._controller = controller;
            v._main = main;
            v._sky = sky;
            v._earth = earth;
            v._objects = objects;
            v._debris = debris;
            v.Build(parent);
            return v;
        }

        private void Build(Transform parent)
        {
            _stage = new GameObject("SweepStage").transform;
            _stage.SetParent(parent, false);
            _models = new SweepModels();
            _props = new MaterialPropertyBlock();
            _burn = new Material(WorldSpace.GetShader("Burn"));
            _light = Particles("Light", WorldSpace.Sprite(Color.white, 2.6f, 4f), 800);
            _smoke = Particles("Smoke", WorldSpace.Sprite(Color.white, 0.5f, 2.2f, true), 300);
            _sparks = Particles("Sparks", WorldSpace.Sprite(Color.white, 6f, 5f), 900);
            var streaks = _sparks.GetComponent<ParticleSystemRenderer>();
            streaks.renderMode = ParticleSystemRenderMode.Stretch;
            streaks.lengthScale = 1.2f;
            streaks.velocityScale = 0.05f;

            _beamMaterial = WorldSpace.Glow(2.2f);
            _coreMaterial = WorldSpace.Glow(6f);
            _pulseMaterial = WorldSpace.Glow(5f, 1f, 7f);
            _pulseMaterial.SetFloat("_DashFloor", 0f);
            _halo = Line("Beam", Beam, _beamMaterial);
            _core = Line("Core", BeamCore, _coreMaterial);
            _pulses = Line("Pulses", BeamCore, _pulseMaterial);
            for (int i = 0; i < Shots; i++) _shots[i] = Line("Shot", Beam, _coreMaterial);
            _ring = WorldSpace.Line("Shockwave", _stage, Hot, true, _beamMaterial);
            _ring.positionCount = RingSegments;
            _ring.enabled = false;
            WorldSpace.SetLayer(_stage, WorldSpace.StageLayer);
        }

        private ParticleSystem Particles(string name, Material material, int max)
        {
            var ps = EffectsView.BuildParticles(_stage, name, material, max);
            var main = ps.main;
            main.simulationSpace = ParticleSystemSimulationSpace.Local; // they fly along with the target
            return ps;
        }

        private LineRenderer Line(string name, Color color, Material material)
        {
            var line = WorldSpace.Line(name, _stage, color, false, material);
            line.positionCount = LinePoints;
            line.enabled = false;
            return line;
        }

        // ------------------------------------------------------------------ the window and the sweep

        /// <summary>Size of the picture in pixels.</summary>
        public void SetSize(int width, int height)
        {
            if (_picture != null && _picture.width == width && _picture.height == height) return;
            ReleasePicture();
            // The camera only works in HDR (which bloom needs) if its target does.
            var format = SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf) ? RenderTextureFormat.ARGBHalf : RenderTextureFormat.Default;
            _picture = new RenderTexture(width, height, 24, format) { name = "SweepPicture", antiAliasing = QualitySettings.antiAliasing >= 4 ? 4 : 2, filterMode = FilterMode.Bilinear };
            _camera.targetTexture = _picture;
        }

        /// <summary>Starts or stops drawing. It starts on a piece of the band that is being swept.</summary>
        public void Watch(bool on)
        {
            if (_camera.enabled == on) return;
            _camera.enabled = on;
            _model = null;
            _objectId = 0;
            ForgetHits();
            State = Stage.Searching;
            if (on) return;
            ClearStage();
        }

        private void ForgetHits()
        {
            _nextFound = false;
            _nextObject = 0;
            _shotsDue = 0f;
        }

        /// <summary>The sweep has just removed these pieces from a band (the list is the caller's to reuse).</summary>
        public void Swept(int shell, List<OrbitalElements> pieces, double removed)
        {
            if (!_camera.enabled || shell != _controller.State.selectedShell) return;
            foreach (var el in pieces) Consider(el);
            // As many of the junk going past are shot over the half second until the next report.
            _shotsDue = Mathf.Min(_shotsDue + (float)removed, 12f);
            _shotGap = 0.5f / Mathf.Max(1f, _shotsDue);
        }

        /// <summary>Cleanup has just sent a tracked object down into the atmosphere.</summary>
        public void PushedDown(int shell, int id)
        {
            if (_camera.enabled && shell == _controller.State.selectedShell) _nextObject = id;
        }

        /// <summary>Keeps the piece with the best light on it as the next target.</summary>
        private void Consider(in OrbitalElements el)
        {
            // Where it will be while it burns: low orbits cross from day to night within seconds.
            double now = _controller.RenderTime;
            float score = Mathf.Min(Light(el, now + AimTime * SlowMotion), Light(el, now + (AimTime + BurnTime + BreakTime) * SlowMotion));
            if (_nextFound && score <= _nextScore) return;
            _nextFound = true;
            _nextScore = score;
            _next = el;
        }

        /// <summary>Best with the sun low: the piece is lit from the side and the beam stands out against a dim Earth.</summary>
        private float Light(in OrbitalElements el, double t) => -Mathf.Abs(
            Vector3.Dot(WorldSpace.ToUnity(el.PositionAt(t, _controller.Sim.Physics)).normalized, SpaceBackdrop.SunDirection) - 0.22f);

        // ------------------------------------------------------------------ targets

        private void FindTarget()
        {
            var sim = _controller.Sim;
            int shell = sim.State.selectedShell;
            if (_nextObject != 0 && sim.TryGetObject(_nextObject, out var falling))
            {
                _nextObject = 0;
                CutTo(falling, true);
                return;
            }
            _nextObject = 0;
            if (!sim.State.sweeping) return; // the job is over: the last picture stays
            // None reported yet, or all of them in the dark: any other small piece of the band does as well.
            for (int i = 0; i < 24 && (!_nextFound || _nextScore < -0.3f); i++)
                if (_debris.PickVisible(shell, _rng, out var el)) Consider(el);
                else break;
            if (_nextFound)
            {
                _nextFound = false;
                _orbit = _next;
                _objectId = 0;
                _pushing = false;
                int pick = _rng.Next(_models.Junk.Length - (_last >= 0 ? 1 : 0));
                if (_last >= 0 && pick >= _last) pick++; // never the same twice in a row
                _last = pick;
                Cut(_models.Junk[pick]);
                return;
            }
            // Only large objects are left: take aim at one until the sweep has gathered enough to push it.
            foreach (var o in sim.State.objects)
                if (o.IsDebris && o.shell == shell && o.id != _objectId) { CutTo(o, false); return; }
        }

        private void CutTo(SpaceObject o, bool pushing)
        {
            _objectId = o.id;
            _orbit = o.orbit;
            _pushing = pushing;
            if (o.kind == ObjectKind.Fragment) { Cut(_models.Junk[o.id % _models.Junk.Length]); return; }
            Cut(_models.Tracked(NameOf(o), _objects.ModelOf(o)));
        }

        private static string NameOf(SpaceObject o)
        {
            switch (o.kind)
            {
                case ObjectKind.DeadSatellite: return Payloads.IsShip(o.payload) ? "Dead " + Payloads.Name(o.payload) : "Dead satellite";
                case ObjectKind.Booster: return "Spent core stage";
                case ObjectKind.UpperStage: return "Spent upper stage";
                case ObjectKind.Fairing: return "Payload fairing";
                default: return "Fragment";
            }
        }

        private void Cut(SweepModels.Model model)
        {
            ClearStage();
            _model = model;
            _time = 0f;
            _clock = _controller.RenderTime;
            State = Stage.Aiming;
            _scale = 1.15f / Mathf.Max(0.1f, model.radius);
            // It turns slowly, and shows its broad side, a little from above or below, while it burns.
            _axis = RandomDir();
            _spin = Range(9f, 18f);
            var pose = Quaternion.Euler(Range(28f, 46f) * (_rng.Next(2) == 0 ? -1f : 1f), Range(-26f, 26f), 0f) * Quaternion.AngleAxis(Range(0f, 360f), Vector3.forward);
            _turn = Quaternion.AngleAxis(-_spin * (AimTime + BurnTime * 0.6f), _axis) * pose * Quaternion.Inverse(model.broadside);
            _noise = Range(0f, 50f);
            _heading = SunAside * (_rng.Next(2) == 0 ? -1f : 1f);
            _plumeDue = _sparksDue = _smokeDue = 0f;
            for (int i = 0; i < SweepModels.Pieces; i++)
            {
                _throw[i] = RandomDir() * 0.35f;
                _tumble[i] = RandomDir() * Range(40f, 150f);
            }
            for (int i = 0; i < Drifters; i++) _drifters[i] = NewDrifter(true);
        }

        private void ClearStage()
        {
            _light.Clear();
            _smoke.Clear();
            _sparks.Clear();
            _halo.enabled = _core.enabled = _pulses.enabled = _ring.enabled = false;
            foreach (var line in _shots) line.enabled = false;
            _shake = 0f;
            Progress = 0f;
        }

        // ------------------------------------------------------------------ every frame

        private void LateUpdate()
        {
            if (!_camera.enabled) return;
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            _time += dt;
            _clock += dt * SlowMotion;
            int shell = _controller.State.selectedShell;
            if (_shell != shell && _controller.State.sweeping)
            {
                // On to another band.
                _shell = shell;
                _model = null;
                _objectId = 0;
                ClearStage();
                ForgetHits();
            }
            if (_model == null || Finished()) FindTarget();
            if (_model == null) { State = Stage.Searching; return; }

            Vec3d place = _orbit.PositionAt(_clock, _controller.Sim.Physics);
            Vector3 target = WorldSpace.ToUnity(place);
            double r = place.Length;
            AltitudeKm = PhysicsConstants.AltitudeKm(r);
            Speed = System.Math.Sqrt(PhysicsConstants.EarthMuKm / PhysicsConstants.EarthRadiusKm * System.Math.Max(0, 2 / r - 1 / _orbit.a));

            Vector3 up = target.normalized;
            Vector3 fromSun = Vector3.ProjectOnPlane(-SpaceBackdrop.SunDirection, up);
            fromSun = fromSun.sqrMagnitude > 1e-4f ? fromSun.normalized : Vector3.Cross(up, Vector3.right).normalized;
            Vector3 heading = Quaternion.AngleAxis(_heading, up) * fromSun;
            float down = (Mathf.Asin(1f / Mathf.Max(1.0001f, (float)r)) * Mathf.Rad2Deg + Horizon) * Mathf.Deg2Rad;
            var view = Quaternion.LookRotation(Mathf.Sin(down) * heading - Mathf.Cos(down) * up, up);

            // The laser stands on the ground below, to the side the picture has room for.
            float aside = Mathf.Min(0.30f, 0.5f * Mathf.Acos(Mathf.Clamp(1f / (float)r, -1f, 1f))) * Mathf.Rad2Deg;
            _site = Quaternion.AngleAxis(_heading > 0f ? aside : -aside, heading) * up * 1.003f;

            _stage.position = target;
            if (_pushing) Push(target, up, view, dt);
            else BurnUp(target, view, dt);
            Drift(target, view, dt);
            Aim(target, view, dt);
        }

        private bool Finished() => _objectId != 0 && !_pushing
            ? _nextObject != 0 || _time > AimTime && _nextFound && _controller.State.sweeping || !_controller.Sim.TryGetObject(_objectId, out _)
            : _time > AimTime + (_pushing ? PushTime : BurnTime + BreakTime);

        /// <summary>A small piece: burnt through, then broken up.</summary>
        private void BurnUp(Vector3 target, Quaternion view, float dt)
        {
            float size = _scale * Unit;
            var turn = view * Quaternion.AngleAxis(_spin * _time, _axis) * _turn;
            if (_objectId != 0 || _time < AimTime)
            {
                State = Stage.Aiming; // a large object waits here for its push
                Draw(_model, Placed(target, turn, _model.centre, size), Vector3.zero, 0f, 0f, 0f, 0f, -1);
                ShowBeam(target, target, 0f);
                Flash(target, 0f);
                return;
            }

            float t = _time - AimTime;
            if (State == Stage.Aiming)
            {
                _hit = HitPoint(turn, target, view);
                State = Stage.Burning;
                Emit(_light, Local(turn, _hit), Vector3.zero, 1.8f, 0.14f, Glare);
            }
            Vector3 hit = target + Local(turn, _hit) * Unit;
            Vector3 toSource = (_site - hit).normalized;
            float flicker = 0.82f + 0.36f * Mathf.PerlinNoise(_time * 23f, _noise);

            if (t < BurnTime)
            {
                float done = t / BurnTime, heat = Mathf.Clamp01(t / 0.25f) * (0.75f + 0.45f * done);
                Progress = done;
                Draw(_model, Placed(target, turn, _model.centre, size), _hit, (0.10f + 0.52f * done * done) * _model.radius, heat, done * done * 1.1f, 0f, -1);
                ShowBeam(_site, hit, flicker);
                Flash(hit + toSource * (0.25f * Unit), flicker * (0.9f + 1.1f * done));
                Ablate(Local(turn, _hit), toSource, flicker, 0.6f + 0.8f * done, dt);
                _shake = 0.10f * done;
                return;
            }

            t -= BurnTime;
            Progress = 1f;
            if (State == Stage.Burning) BreakUp(turn, toSource);
            State = Stage.Destroyed;
            float gone = Mathf.Clamp01(t / BreakTime), glow = Mathf.Exp(-t * 5f);
            ShowBeam(_site, hit, Mathf.Clamp01(1f - t / 0.18f) * flicker);
            Flash(target, 5.5f * glow);
            for (int i = 0; i < SweepModels.Pieces; i++)
            {
                // Slowed down as if filmed: fast at first, so that it reads as a blast.
                float flown = 1.1f * (1f - Mathf.Exp(-t * 2.6f)) + t * 0.45f;
                Vector3 seed = _model.seeds[i];
                Vector3 away = turn * ((seed - _model.centre).normalized * (0.45f + 0.45f * WorldSpace.Hash01(i + _last * 7)) + (seed - _hit).normalized * 0.2f) + view * _throw[i];
                var tumble = view * Quaternion.AngleAxis(_tumble[i].magnitude * t, _tumble[i]) * Quaternion.Inverse(view) * turn;
                Vector3 at = target + (Local(turn, seed) + away * flown) * Unit;
                float crumble = Mathf.Clamp01(Mathf.InverseLerp(0.08f + 0.16f * WorldSpace.Hash01(i * 3 + 1), 0.95f, gone)) * 1.2f;
                Draw(_model, Placed(at, tumble, seed, size), _hit, (0.62f + 0.35f * t) * _model.radius, 1.1f * Mathf.Exp(-t * 1.4f), 1.4f * Mathf.Exp(-t * 1.8f), crumble, i);
                if (gone < 0.75f && _rng.NextDouble() < dt * 26f)
                    Emit(_light, (at - target) / Unit + RandomDir() * 0.15f, away * 0.8f + RandomDir() * 0.3f, Range(0.10f, 0.26f), Range(0.3f, 0.7f), Fire);
            }
            if (_ring.enabled = t < 0.5f)
            {
                float grown = 1f - Mathf.Pow(1f - t / 0.5f, 3f);
                Color c = Hot;
                c.a = (1f - t / 0.5f) * 0.28f;
                _ring.startColor = _ring.endColor = c;
                _ring.widthMultiplier = (0.26f - 0.18f * grown) * Unit;
                for (int i = 0; i < RingSegments; i++)
                {
                    float a = i * Mathf.PI * 2f / RingSegments;
                    _ring.SetPosition(i, target + view * new Vector3(Mathf.Cos(a), Mathf.Sin(a) * 0.85f, 0f) * (grown * 3.4f * Unit));
                }
            }
        }

        /// <summary>A large object: the beam boils metal off one side, and the recoil slows it down until it drops.</summary>
        private void Push(Vector3 target, Vector3 up, Quaternion view, float dt)
        {
            float t = Mathf.Max(0f, _time - AimTime), done = Mathf.Clamp01(t / PushTime), size = _scale * Unit;
            var turn = view * Quaternion.AngleAxis(_spin * _time + 34f * done * done * PushTime, _axis) * _turn;
            Vector3 middle = target - up * (4.4f * Mathf.Pow(done, 5f) * Unit);
            var matrix = Placed(middle, turn, _model.centre, size);
            Progress = done;
            if (_time < AimTime)
            {
                Draw(_model, matrix, Vector3.zero, 0f, 0f, 0f, 0f, -1);
                ShowBeam(target, target, 0f);
                Flash(target, 0f);
                return;
            }
            if (State == Stage.Aiming)
            {
                _hit = HitPoint(turn, target, view);
                Emit(_light, Local(turn, _hit), Vector3.zero, 1.8f, 0.14f, Glare);
            }
            State = done < 0.72f ? Stage.Burning : Stage.Pushed;
            Vector3 at = (middle - target) / Unit + Local(turn, _hit), hit = target + at * Unit;
            Vector3 toSource = (_site - hit).normalized;
            float on = Mathf.Clamp01((0.74f - done) / 0.05f), flicker = on * (0.82f + 0.36f * Mathf.PerlinNoise(_time * 23f, _noise));
            Draw(_model, matrix, _hit, 0.05f + 0.10f * done, Mathf.Clamp01(t / 0.3f) * Mathf.Lerp(0.35f, 1f, on), 0f, 0f, -1);
            ShowBeam(_site, hit, flicker);
            Flash(hit + toSource * (0.25f * Unit), flicker * 2f);
            if (on > 0f) Ablate(at, toSource, flicker, 1.3f, dt);
            _shake = 0.06f * on;
        }

        /// <summary>Metal boiling off where the beam hits: a jet of glowing vapour back along the beam, and sparks.</summary>
        private void Ablate(Vector3 at, Vector3 toSource, float flicker, float strength, float dt)
        {
            Emit(_light, at, Vector3.zero, (0.55f + 0.25f * strength) * flicker, 0.05f, Glare);
            Emit(_light, at, Vector3.zero, (1.5f + 0.8f * strength) * flicker, 0.05f, RedGlare);
            for (_plumeDue += dt * 85f * strength; _plumeDue >= 1f; _plumeDue--)
            {
                Vector3 v = (toSource + RandomDir() * 0.42f) * Range(1.4f, 4.6f) * strength;
                Emit(_light, at + v * 0.02f, v, Range(0.16f, 0.42f), Range(0.14f, 0.42f), Color.Lerp(Fire, Plasma, (float)_rng.NextDouble() * 0.55f));
            }
            for (_sparksDue += dt * 120f * strength; _sparksDue >= 1f; _sparksDue--)
            {
                Vector3 v = (toSource * 0.7f + RandomDir()) * Range(1.5f, 6.5f);
                Emit(_sparks, at, v, Range(0.022f, 0.050f), Range(0.25f, 0.8f), Hot);
            }
            for (_smokeDue += dt * 22f; _smokeDue >= 1f; _smokeDue--)
                Emit(_smoke, at, (toSource + RandomDir() * 0.6f) * Range(0.5f, 1.3f), Range(0.5f, 1.0f), Range(0.6f, 1.2f), Vapour);
        }

        private void BreakUp(Quaternion turn, Vector3 toSource)
        {
            Emit(_light, Vector3.zero, Vector3.zero, 5.5f, 0.16f, BlastGlare);
            Emit(_light, Vector3.zero, Vector3.zero, 3.4f, 0.50f, FireGlare);
            for (int i = 0; i < 110; i++)
            {
                Vector3 v = RandomDir() * Range(1.2f, 8.5f);
                Emit(_sparks, v * 0.05f, v, Range(0.022f, 0.060f), Range(0.35f, 1.25f), i % 3 == 0 ? Fire : Hot);
            }
            for (int i = 0; i < 36; i++)
            {
                Vector3 v = RandomDir() * Range(0.5f, 3.2f);
                Emit(_light, v * 0.12f, v, Range(0.25f, 0.70f), Range(0.25f, 0.75f), i % 4 == 0 ? Plasma : Fire);
            }
            for (int i = 0; i < 16; i++)
            {
                Vector3 v = RandomDir() * Range(0.2f, 1.1f) - toSource * 0.3f;
                Emit(_smoke, v * 0.3f, v, Range(0.8f, 1.8f), Range(0.8f, 1.5f), Vapour);
            }
            _shake = 0.55f;
        }

        // ------------------------------------------------------------------ the junk around it

        private Drifter NewDrifter(bool anywhere)
        {
            float away = Range(1.5f, 11f), edge = (Distance + away) * 0.62f, side = _rng.Next(4) == 0 ? -1f : 1f;
            var d = new Drifter
            {
                model = _models.Junk[_rng.Next(_models.Junk.Length)],
                at = new Vector3(anywhere ? Range(-edge, edge) : -edge * side, Range(-0.24f, 0.30f) * (Distance + away), away),
                velocity = new Vector3(side * Range(0.35f, 1.0f), Range(-0.12f, 0.12f), Range(-0.1f, 0.1f)),
                axis = RandomDir(), turn = Quaternion.Euler(Range(0, 360), Range(0, 360), Range(0, 360)),
                scale = Range(0.16f, 0.34f), spin = Range(20f, 90f), shot = -1f, beam = -1
            };
            // Not in front of the target.
            if (Mathf.Abs(d.at.x) < 1.6f && Mathf.Abs(d.at.y) < 1.4f) d.at.y += d.at.y < 0f ? -1.5f : 1.5f;
            return d;
        }

        private void Drift(Vector3 target, Quaternion view, float dt)
        {
            _shotTimer -= dt;
            if (_shotsDue >= 1f && _shotTimer <= 0f && _time > 0.2f && Shoot()) { _shotsDue -= 1f; _shotTimer = _shotGap; }

            for (int i = 0; i < Drifters; i++)
            {
                ref var d = ref _drifters[i];
                if (d.wait > 0f)
                {
                    if ((d.wait -= dt) <= 0f) d = NewDrifter(false);
                    continue;
                }
                d.at += d.velocity * dt;
                if (Mathf.Abs(d.at.x) > (Distance + d.at.z) * 0.66f) { d = NewDrifter(false); continue; }
                var turn = Quaternion.AngleAxis(d.spin * _time, d.axis) * d.turn;
                Vector3 middle = view * d.at;
                Vector3 at = target + middle * Unit;
                var matrix = Placed(at, turn, d.model.centre, d.scale * Unit);
                if (d.shot < 0f) { Draw(d.model, matrix, Vector3.zero, 0f, 0f, 0f, 0f, -1); continue; }

                bool before = d.shot < ShotBurn;
                d.shot += dt;
                float t = d.shot;
                var beam = _shots[d.beam];
                float fade = Mathf.Clamp01(1f - (t - ShotBurn) / 0.16f);
                SetLine(beam, _site, at, 0.10f * fade + 0.02f, 4.5f, fade);
                Emit(_light, middle, view * d.velocity, 2.4f * d.scale * fade, 0.05f, RedGlare);
                if (before && t >= ShotBurn)
                {
                    Vector3 drift = view * d.velocity;
                    Emit(_light, middle, drift, 1.0f, 0.12f, BlastGlare);
                    Emit(_light, middle, drift, 0.7f, 0.40f, FireGlare);
                    for (int n = 0; n < 16; n++) Emit(_sparks, middle, drift + RandomDir() * Range(0.6f, 3.6f), Range(0.018f, 0.040f), Range(0.25f, 0.7f), Hot);
                    for (int n = 0; n < 6; n++) Emit(_light, middle, drift + RandomDir() * Range(0.2f, 1f), Range(0.12f, 0.3f), Range(0.25f, 0.5f), Fire);
                }
                float left = Mathf.Clamp01((t - ShotBurn * 0.5f) / (ShotTime - ShotBurn * 0.5f));
                Draw(d.model, matrix, d.model.centre, 0f, 0.5f, 1.4f, left * 1.2f, -1);
                if (t < ShotTime) continue;
                beam.enabled = false;
                d.wait = Range(0.05f, 0.5f);
            }
        }

        /// <summary>Fires at one of the passing pieces. False if no beam or no piece in view is free.</summary>
        private bool Shoot()
        {
            int beam = -1, best = -1;
            for (int i = 0; i < Shots; i++) if (!_shots[i].enabled) beam = i;
            if (beam < 0) return false;
            int start = _rng.Next(Drifters);
            for (int n = 0; n < Drifters && best < 0; n++)
            {
                ref readonly var d = ref _drifters[(start + n) % Drifters];
                if (d.shot < 0f && d.wait <= 0f && Mathf.Abs(d.at.x) < (Distance + d.at.z) * 0.46f) best = (start + n) % Drifters;
            }
            if (best < 0) return false;
            _drifters[best].shot = 0f;
            _drifters[best].beam = beam;
            _shots[beam].enabled = true;
            return true;
        }

        // ------------------------------------------------------------------ camera

        private void Aim(Vector3 target, Quaternion view, float dt)
        {
            float settle = 1f - Mathf.Exp(-_time * 6f), burn = Mathf.Clamp01((_time - AimTime) / BurnTime);
            float distance = Mathf.Lerp(Distance * 1.7f, Distance, settle) * (State == Stage.Destroyed ? 1f : 1f - 0.12f * burn);
            _shake = Mathf.Max(0f, _shake - dt * 0.9f);
            // Held by hand: it wanders a little, and shudders with the blast.
            var wander = new Vector2(Mathf.PerlinNoise(_time * 0.7f, _noise) - 0.5f, Mathf.PerlinNoise(_noise, _time * 0.8f) - 0.5f) * 1.6f;
            var shudder = new Vector2(Mathf.PerlinNoise(_time * 31f, 3f) - 0.5f, Mathf.PerlinNoise(7f, _time * 29f) - 0.5f) * (4f * _shake);
            var rotation = view * Quaternion.Euler(wander.y + shudder.y, wander.x + shudder.x + 4f * (settle - 1f), 0f);
            transform.SetPositionAndRotation(target - view * Vector3.forward * (distance * Unit), rotation);

            Vector3 seen = _camera.WorldToViewportPoint(target);
            TargetAt = new Vector2(seen.x, seen.y);
            TargetSize = 1.15f / (distance * 2f * Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad));
        }

        // The sky and the air are drawn by both cameras, but from where each of them is.
        private void OnPreCull()
        {
            _sky.ViewFrom(transform.position);
            _earth.ViewFrom(transform.position);
        }

        private void OnPostRender()
        {
            _sky.ViewFrom(_main.transform.position);
            _earth.ViewFrom(_main.transform.position);
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>From the middle of the target to a point of its model, in model units but in world directions.</summary>
        private Vector3 Local(Quaternion turn, Vector3 point) => turn * (point - _model.centre) * _scale;

        /// <summary>A model turned round one of its own points, which is at <paramref name="at"/>.</summary>
        private static Matrix4x4 Placed(Vector3 at, Quaternion turn, Vector3 point, float size) => Matrix4x4.TRS(at - turn * point * size, turn, Vector3.one * size);

        /// <summary>The point of the model that sticks out most towards the laser, on the side that the camera sees.</summary>
        private Vector3 HitPoint(Quaternion turn, Vector3 target, Quaternion view)
        {
            Vector3 dir = Quaternion.Inverse(turn) * ((_site - target).normalized - view * Vector3.forward * 0.9f).normalized;
            float best = float.MinValue;
            Vector3 hit = _model.centre;
            foreach (var p in _model.points)
            {
                Vector3 q = p - _model.centre;
                float along = Vector3.Dot(q, dir), score = along - 1.1f * (q - dir * along).magnitude;
                if (score <= best) continue;
                best = score;
                hit = p;
            }
            return hit;
        }

        private void Draw(SweepModels.Model model, in Matrix4x4 matrix, Vector3 hit, float burnt, float heat, float crack, float crumble, int piece)
        {
            _props.SetVector(HitId, hit);
            _props.SetFloat(BurntId, burnt);
            _props.SetFloat(HeatId, heat);
            _props.SetFloat(CrackId, crack);
            _props.SetFloat(CrumbleId, crumble);
            _props.SetFloat(PieceId, piece);
            _props.SetFloat(NoiseId, _noise);
            _props.SetVectorArray(SeedsId, model.seeds);
            Graphics.DrawMesh(model.mesh, matrix, _burn, WorldSpace.StageLayer, _camera, 0, _props, ShadowCastingMode.Off, false);
        }

        /// <summary>The light of the burn on everything near it.</summary>
        private void Flash(Vector3 at, float strength)
        {
            _burn.SetVector(FlashId, new Vector4(at.x, at.y, at.z, 1f / (4.5f * Unit)));
            _burn.SetVector(FlashColorId, new Vector4(1.0f, 0.50f, 0.34f, 0f) * strength);
        }

        private void ShowBeam(Vector3 from, Vector3 to, float strength)
        {
            bool on = strength > 0.01f;
            _halo.enabled = _core.enabled = _pulses.enabled = on;
            if (!on) return;
            SetLine(_halo, from, to, 0.62f * strength, 11f * strength, 0.75f * strength);
            SetLine(_core, from, to, 0.17f * strength, 5f * strength, strength);
            SetLine(_pulses, from, to, 0.30f, 0f, 0.8f * strength);
            _pulseMaterial.SetFloat(DashesId, (to - from).magnitude / (3.2f * Unit)); // the pulses are as long in every band
        }

        /// <summary>Places a line of light. Its width is in model units, but far away (at the laser) it stays at least so many pixels.</summary>
        private void SetLine(LineRenderer line, Vector3 from, Vector3 to, float width, float pixels, float alpha)
        {
            float pixel = 2f * Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, _picture != null ? _picture.height : 200) * pixels;
            Vector3 eye = transform.position;
            // More points towards the target: seen this close, a single stretch would be distorted by its perspective.
            for (int i = 0; i < LinePoints; i++)
            {
                float left = 1f - i / (LinePoints - 1f);
                line.SetPosition(i, Vector3.LerpUnclamped(to, from, left * left * left));
            }
            line.startWidth = Mathf.Max(width * Unit, (from - eye).magnitude * pixel);
            line.endWidth = Mathf.Max(width * Unit, (to - eye).magnitude * pixel);
            Color c = line.startColor;
            c.a = Mathf.Clamp01(alpha);
            line.startColor = line.endColor = c;
        }

        /// <summary>One particle; place, speed and size in model units, seen from the target.</summary>
        private static void Emit(ParticleSystem system, Vector3 at, Vector3 velocity, float size, float life, Color color) =>
            EffectsView.Emit(system, at * Unit, velocity * Unit, size * Unit, life, color);

        private float Range(float min, float max) => min + (max - min) * (float)_rng.NextDouble();

        private Vector3 RandomDir()
        {
            float y = Range(-1f, 1f), a = Range(0f, Mathf.PI * 2f), s = Mathf.Sqrt(1f - y * y);
            return new Vector3(s * Mathf.Cos(a), y, s * Mathf.Sin(a));
        }

        private void ReleasePicture()
        {
            if (_picture == null) return;
            _camera.targetTexture = null;
            _picture.Release();
            Object.Destroy(_picture);
            _picture = null;
        }

        private void OnDestroy()
        {
            ReleasePicture();
            _models.Release();
            foreach (var m in new[] { _burn, _beamMaterial, _coreMaterial, _pulseMaterial }) Object.Destroy(m);
        }
    }
}
