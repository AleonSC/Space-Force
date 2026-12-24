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
    /// behind it. Tracers come up from the guns on the ground: some fly past, as often as the guns really miss, until one hits
    /// and the piece breaks up; then the camera cuts to the next one. Smaller junk drifts past, and is shot at for all the
    /// other rounds the sweep fires, so the picture keeps pace with the count. Each shot starts where its target is, and then
    /// runs in slow motion. Large tracked objects get one round each, and what happens is what the simulation says.
    /// With Laser Weapons it is a beam instead: it stays on the piece and burns through it.
    /// Nothing here changes the simulation. It draws only while the window is open.
    /// </summary>
    [DefaultExecutionOrder(110)] // after everything has moved
    public sealed class SweepCam : MonoBehaviour
    {
        public enum Stage { Searching, Aiming, Firing, Missed, Destroyed }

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
        private const float AimTime = 0.55f, BreakTime = 1.05f, MissTime = 0.75f;
        /// <summary>Seconds that a round is in the picture before it gets to its target, and between two rounds.</summary>
        private const float Flight = 0.36f, RoundGap = 0.60f;
        private const int MostRounds = 5;
        /// <summary>Seconds that a beam takes to burn through its target, and between two beams.</summary>
        private const float BurnTime = 0.85f, BeamGap = 1f;
        /// <summary>Speed (a second) and length of a round's streak, and how far past its target it is seen, in model units.</summary>
        private const float RoundSpeed = 62f, Streak = 4.2f, PastTarget = 14f;

        private const int Drifters = 9, Shots = 4, RingSegments = 64, LinePoints = 14;
        private const float ShotFlight = 0.20f, ShotBurn = 0.12f, ShotTime = 0.42f;

        private static readonly Color Tracer = new Color(1f, 0.56f, 0.16f), TracerCore = new Color(1f, 0.92f, 0.70f);
        private static readonly Color Beam = new Color(1f, 0.20f, 0.30f), BeamCore = new Color(1f, 0.80f, 0.86f), Plasma = new Color(0.62f, 0.72f, 1f);
        private static readonly Color Glare = new Color(1f, 0.70f, 0.72f, 0.55f), RedGlare = new Color(1f, 0.14f, 0.20f, 0.07f);
        private static readonly Color Fire = new Color(1f, 0.52f, 0.18f), Hot = new Color(1f, 0.86f, 0.62f);
        private static readonly Color BlastGlare = new Color(1f, 0.80f, 0.55f, 0.42f), FireGlare = new Color(1f, 0.40f, 0.12f, 0.24f);
        private static readonly Color Vapour = new Color(0.55f, 0.50f, 0.50f, 0.20f);

        private static readonly int HitId = Shader.PropertyToID("_Hit"), BurntId = Shader.PropertyToID("_Burnt"), HeatId = Shader.PropertyToID("_Heat");
        private static readonly int CrackId = Shader.PropertyToID("_Crack"), CrumbleId = Shader.PropertyToID("_Crumble"), PieceId = Shader.PropertyToID("_Piece");
        private static readonly int DashesId = Shader.PropertyToID("_Dashes"), NoiseId = Shader.PropertyToID("_Noise"), SeedsId = Shader.PropertyToID("_Seeds");
        private static readonly int FlashId = Shader.PropertyToID("_Flash"), FlashColorId = Shader.PropertyToID("_FlashColor");

        /// <summary>A small piece passing by. <see cref="shot"/>: seconds since a round was fired at it, negative if none was;
        /// <see cref="miss"/>: the round flies past, on the side <see cref="past"/>.</summary>
        private struct Drifter
        {
            public SweepModels.Model model;
            public Vector3 at, velocity, axis; // in the view: right, up, away (model units)
            public Quaternion turn;
            public float scale, spin, shot, wait;
            public int line; // of the round, while it can be seen
            public bool miss, beam; // it is a laser's
            public Vector3 past;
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
        private Material _burn, _haloMaterial, _coreMaterial, _pulseMaterial;
        private MaterialPropertyBlock _props;
        private ParticleSystem _light, _smoke, _sparks;
        private LineRenderer _halo, _core, _pulses, _ring;
        private readonly LineRenderer[] _shots = new LineRenderer[Shots];

        // The target.
        private SweepModels.Model _model;
        private OrbitalElements _orbit; // as it was when the camera cut to it
        private double _clock; // game time in the picture
        private int _objectId; // of a tracked object; 0 = a small piece
        private bool _waiting; // aims at a large object until the sweep takes its next shot
        private float _fireAt; // when the first round is fired
        private bool _laser; // it is shot at with lasers, not guns
        private int _rounds, _round; // how many are fired, the last of which hits if...
        private bool _willHit;
        private Vector3 _past; // where a round that misses goes past, from the middle of the target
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
        private bool _nextHit;
        private float _shotsDue, _missesDue, _shotTimer, _shotGap;
        private float _plumeDue, _sparksDue, _smokeDue; // of what a beam burns off
        private readonly Drifter[] _drifters = new Drifter[Drifters];
        private float _shake;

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

            _haloMaterial = WorldSpace.Glow(2.2f);
            _coreMaterial = WorldSpace.Glow(6f);
            _pulseMaterial = WorldSpace.Glow(5f, 1f, 7f);
            _pulseMaterial.SetFloat("_DashFloor", 0f);
            _halo = Line("Round", Tracer, _haloMaterial);
            _core = Line("Core", TracerCore, _coreMaterial);
            _pulses = Line("Pulses", BeamCore, _pulseMaterial);
            for (int i = 0; i < Shots; i++) _shots[i] = Line("Shot", Tracer, _coreMaterial);
            _ring = WorldSpace.Line("Shockwave", _stage, Hot, true, _haloMaterial);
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
            _shotsDue = _missesDue = 0f;
        }

        /// <summary>The sweep has just destroyed these pieces of a band (the list is the caller's to reuse), and missed others.</summary>
        public void Swept(int shell, List<OrbitalElements> pieces, double removed, double missed)
        {
            if (!_camera.enabled || shell != _controller.State.selectedShell) return;
            foreach (var el in pieces) Consider(el);
            // As much of the junk going past is shot at over the half second until the next report.
            _shotsDue = Mathf.Min(_shotsDue + (float)removed, 12f);
            _missesDue = Mathf.Min(_missesDue + (float)missed, 12f);
            _shotGap = 0.5f / Mathf.Max(1f, _shotsDue + _missesDue);
        }

        /// <summary>The sweep has just taken its shot at a tracked object.</summary>
        public void Fired(int shell, int id, bool hit)
        {
            if (!_camera.enabled || shell != _controller.State.selectedShell) return;
            _nextObject = id;
            _nextHit = hit;
        }

        /// <summary>Keeps the piece with the best light on it as the next target.</summary>
        private void Consider(in OrbitalElements el)
        {
            // Where it will be while it is shot at: low orbits cross from day to night within seconds.
            double now = _controller.RenderTime;
            float score = Mathf.Min(Light(el, now + AimTime * SlowMotion), Light(el, now + (AimTime + Flight + RoundGap + BreakTime) * SlowMotion));
            if (_nextFound && score <= _nextScore) return;
            _nextFound = true;
            _nextScore = score;
            _next = el;
        }

        /// <summary>Best with the sun low: the piece is lit from the side and the tracers stand out against a dim Earth.</summary>
        private float Light(in OrbitalElements el, double t) => -Mathf.Abs(
            Vector3.Dot(WorldSpace.ToUnity(el.PositionAt(t, _controller.Sim.Physics)).normalized, SpaceBackdrop.SunDirection) - 0.22f);

        // ------------------------------------------------------------------ targets

        private void FindTarget()
        {
            var sim = _controller.Sim;
            int shell = sim.State.selectedShell;
            if (_nextObject != 0 && (sim.TryGetObject(_nextObject, out var shot) || sim.TryGetWreck(_nextObject, out shot)))
            {
                bool inSight = _waiting && _objectId == _nextObject;
                _nextObject = 0;
                if (!inSight) CutTo(shot);
                StartFiring(inSight ? _time : AimTime, 1, _nextHit);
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
                int pick = _rng.Next(_models.Junk.Length - (_last >= 0 ? 1 : 0));
                if (_last >= 0 && pick >= _last) pick++; // never the same twice in a row
                _last = pick;
                Cut(_models.Junk[pick]);
                int rounds = 1; // as many misses first as the guns really have
                while (rounds < MostRounds && _rng.NextDouble() >= sim.HitChance) rounds++;
                StartFiring(AimTime, rounds, true);
                return;
            }
            // Only large objects are left: take aim at one until the sweep has its next shot ready.
            foreach (var o in sim.State.objects)
                if (o.IsDebris && o.shell == shell && o.id != _objectId) { CutTo(o); _waiting = true; return; }
        }

        private void CutTo(SpaceObject o)
        {
            _objectId = o.id;
            _orbit = o.orbit;
            if (o.kind == ObjectKind.Fragment) { Cut(_models.Junk[o.id % _models.Junk.Length]); return; }
            Cut(_models.Tracked(NameOf(o), _objects.ModelOf(o)));
        }

        private void StartFiring(float at, int rounds, bool hit)
        {
            _waiting = false;
            _fireAt = at;
            _laser = _controller.Sim.HasLasers;
            _halo.startColor = _laser ? Beam : Tracer; // SetLine gives the whole line the colour of its start
            _core.startColor = _laser ? BeamCore : TracerCore;
            _rounds = rounds;
            _willHit = hit;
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
            _waiting = false;
            _round = -1;
            _scale = 1.15f / Mathf.Max(0.1f, model.radius);
            // It turns slowly, and shows its broad side, a little from above or below, while it is shot at.
            _axis = RandomDir();
            _spin = Range(9f, 18f);
            var pose = Quaternion.Euler(Range(28f, 46f) * (_rng.Next(2) == 0 ? -1f : 1f), Range(-26f, 26f), 0f) * Quaternion.AngleAxis(Range(0f, 360f), Vector3.forward);
            _turn = Quaternion.AngleAxis(-_spin * (AimTime + Flight + RoundGap), _axis) * pose * Quaternion.Inverse(model.broadside);
            _noise = Range(0f, 50f);
            _heading = SunAside * (_rng.Next(2) == 0 ? -1f : 1f);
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

            // The guns stand on the ground below, to the side the picture has room for.
            float aside = Mathf.Min(0.30f, 0.5f * Mathf.Acos(Mathf.Clamp(1f / (float)r, -1f, 1f))) * Mathf.Rad2Deg;
            _site = Quaternion.AngleAxis(_heading > 0f ? aside : -aside, heading) * up * 1.003f;

            _stage.position = target;
            ShootTarget(target, view, dt);
            Drift(target, view, dt);
            Aim(target, view, dt);
        }

        private float LastArrival => _fireAt + (_rounds - 1) * Gap + Arrival;

        /// <summary>Seconds between two shots, and from a shot to its end: the round is there, or the beam has burnt through.</summary>
        private float Gap => _laser ? BeamGap : RoundGap;
        private float Arrival => _laser ? BurnTime : Flight;

        private bool Finished() => _waiting
            ? _nextObject != 0 || _time > AimTime && _nextFound && _controller.State.sweeping || !_controller.Sim.TryGetObject(_objectId, out _)
            : _time > LastArrival + (_willHit ? BreakTime : MissTime);

        /// <summary>Shots go past the target until one hits, and breaks it up.</summary>
        private void ShootTarget(Vector3 target, Quaternion view, float dt)
        {
            float size = _scale * Unit;
            var turn = view * Quaternion.AngleAxis(_spin * _time, _axis) * _turn;
            Vector3 toSource = (_site - target).normalized;
            float t = _waiting ? -1f : _time - LastArrival; // since the last round got there
            if (t < 0f || !_willHit)
            {
                State = _waiting || _time < _fireAt ? Stage.Aiming : t < 0f ? Stage.Firing : Stage.Missed;
                if (State != Stage.Aiming && _laser) { Burn(target, turn, view, size, dt); return; }
                Draw(_model, Placed(target, turn, _model.centre, size), Vector3.zero, 0f, 0f, 0f, 0f, -1);
                Flash(target, 0f);
                if (State == Stage.Aiming) { _halo.enabled = _core.enabled = _pulses.enabled = false; Progress = 0f; }
                else FlyRounds(target, turn, view, toSource);
                return;
            }

            if (State != Stage.Destroyed) BreakUp(toSource);
            State = Stage.Destroyed;
            Progress = 1f;
            if (_laser) ShowBeam(_site, target + Local(turn, _hit) * Unit, Mathf.Clamp01(1f - t / 0.18f) * Flicker);
            else FlyRounds(target, turn, view, toSource);
            float gone = Mathf.Clamp01(t / BreakTime);
            Flash(target, 5.5f * Mathf.Exp(-t * 5f));
            for (int i = 0; i < SweepModels.Pieces; i++)
            {
                // Slowed down as if filmed: fast at first, so that it reads as a blast. It goes on the way the round went.
                float flown = 1.1f * (1f - Mathf.Exp(-t * 2.6f)) + t * 0.45f;
                Vector3 seed = _model.seeds[i];
                Vector3 away = turn * ((seed - _model.centre).normalized * (0.45f + 0.45f * WorldSpace.Hash01(i + _last * 7)) + (seed - _hit).normalized * 0.2f) + view * _throw[i] - toSource * 0.35f;
                var tumble = view * Quaternion.AngleAxis(_tumble[i].magnitude * t, _tumble[i]) * Quaternion.Inverse(view) * turn;
                Vector3 at = target + (Local(turn, seed) + away * flown) * Unit;
                float crumble = Mathf.Clamp01(Mathf.InverseLerp(0.08f + 0.16f * WorldSpace.Hash01(i * 3 + 1), 0.95f, gone)) * 1.2f;
                Draw(_model, Placed(at, tumble, seed, size), _hit, (0.30f + 0.35f * t) * _model.radius, 1.1f * Mathf.Exp(-t * 2.2f), 1.4f * Mathf.Exp(-t * 2.6f), crumble, i);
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

        /// <summary>The shot that is on its way (one at a time): seconds since it was fired, and whether it hits.</summary>
        private float Shot(Vector3 target, Quaternion turn, Quaternion view, out bool hits)
        {
            float t = _time - _fireAt;
            int round = Mathf.Clamp((int)(t / Gap), 0, _rounds - 1);
            hits = _willHit && round == _rounds - 1;
            if (round != _round)
            {
                // Fired: a flash at the gun, a place to hit, and a side to go past on.
                _round = round;
                _hit = HitPoint(turn, target, view);
                float a = Range(0f, Mathf.PI * 2f);
                _past = new Vector3(Mathf.Cos(a), Mathf.Sin(a) * 0.8f, 0f) * Range(1.35f, 2.1f);
                Emit(_light, (_site - target) / Unit, Vector3.zero, (_site - transform.position).magnitude * PixelAngle * 16f / Unit, 0.12f, _laser ? Glare : Hot);
                if (_laser && hits) Emit(_light, Local(turn, _hit), Vector3.zero, 1.8f, 0.14f, Glare);
            }
            return t - round * Gap;
        }

        /// <summary>The beam that is on: it heats up its target and burns into it, or shines past.</summary>
        private void Burn(Vector3 target, Quaternion turn, Quaternion view, float size, float dt)
        {
            float t = Shot(target, turn, view, out bool hits), done = Mathf.Clamp01(t / BurnTime), flicker = Flicker;
            var matrix = Placed(target, turn, _model.centre, size);
            Progress = done;
            if (!hits)
            {
                Draw(_model, matrix, Vector3.zero, 0f, 0f, 0f, 0f, -1);
                Flash(target, 0f);
                Vector3 past = target + view * _past * Unit;
                ShowBeam(_site, past + (past - _site).normalized * (PastTarget * Unit), Mathf.Clamp01((0.45f - t) / 0.2f) * flicker);
                return;
            }
            Vector3 hit = target + Local(turn, _hit) * Unit, toSource = (_site - hit).normalized;
            float heat = Mathf.Clamp01(t / 0.2f) * (0.75f + 0.45f * done);
            Draw(_model, matrix, _hit, (0.10f + 0.52f * done * done) * _model.radius, heat, done * done * 1.1f, 0f, -1);
            ShowBeam(_site, hit, flicker);
            Flash(hit + toSource * (0.25f * Unit), flicker * (0.9f + 1.1f * done));
            Ablate(Local(turn, _hit), toSource, flicker, 0.6f + 0.8f * done, dt);
            _shake = 0.10f * done;
        }

        private float Flicker => 0.82f + 0.36f * Mathf.PerlinNoise(_time * 23f, _noise);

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
                Emit(_sparks, at, (toSource * 0.7f + RandomDir()) * Range(1.5f, 6.5f), Range(0.022f, 0.050f), Range(0.25f, 0.8f), Hot);
            for (_smokeDue += dt * 22f; _smokeDue >= 1f; _smokeDue--)
                Emit(_smoke, at, (toSource + RandomDir() * 0.6f) * Range(0.5f, 1.3f), Range(0.5f, 1.0f), Range(0.6f, 1.2f), Vapour);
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

        /// <summary>The round that is on its way.</summary>
        private void FlyRounds(Vector3 target, Quaternion turn, Quaternion view, Vector3 toSource)
        {
            float t = Shot(target, turn, view, out bool hits);
            Vector3 at = target + (hits ? Local(turn, _hit) : view * _past) * Unit;
            float left = (Flight - t) * RoundSpeed;
            bool seen = FlyRound(_halo, at, toSource, left, hits, 0.34f, 7f, 0.7f);
            FlyRound(_core, at, toSource, left, hits, 0.11f, 3f, 1f);
            if (State != Stage.Destroyed) Progress = Mathf.Clamp01(t / Flight);
            if (!hits && seen && left < 0f) _shake = Mathf.Max(_shake, 0.07f); // close
        }

        /// <summary>Draws the streak of a round that still has <paramref name="left"/> model units to go; less than none once it
        /// has gone past. False when it is out of sight, or all in what it hit.</summary>
        private bool FlyRound(LineRenderer line, Vector3 at, Vector3 toSource, float left, bool hits, float width, float pixels, float alpha)
        {
            float head = hits ? Mathf.Max(0f, left) : left, tail = Mathf.Min(left + Streak, (_site - at).magnitude / Unit);
            line.enabled = hits ? tail > 0f : left > -PastTarget;
            if (!line.enabled) return false;
            SetLine(line, at + toSource * (tail * Unit), at + toSource * (head * Unit), width, pixels, alpha * (1f - Mathf.Clamp01(-left / PastTarget)));
            return true;
        }

        private void BreakUp(Vector3 toSource)
        {
            Emit(_light, Vector3.zero, Vector3.zero, 5.5f, 0.16f, BlastGlare);
            Emit(_light, Vector3.zero, Vector3.zero, 3.4f, 0.50f, FireGlare);
            for (int i = 0; i < 110; i++)
            {
                Vector3 v = RandomDir() * Range(1.2f, 8.5f) - toSource * 1.5f;
                Emit(_sparks, v * 0.05f, v, Range(0.022f, 0.060f), Range(0.35f, 1.25f), i % 3 == 0 ? Fire : Hot);
            }
            for (int i = 0; i < 36; i++)
            {
                Vector3 v = RandomDir() * Range(0.5f, 3.2f);
                Emit(_light, v * 0.12f, v, Range(0.25f, 0.70f), Range(0.25f, 0.75f), i % 4 == 0 ? Hot : Fire);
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
                scale = Range(0.16f, 0.34f), spin = Range(20f, 90f), shot = -1f, line = -1
            };
            // Not in front of the target.
            if (Mathf.Abs(d.at.x) < 1.6f && Mathf.Abs(d.at.y) < 1.4f) d.at.y += d.at.y < 0f ? -1.5f : 1.5f;
            return d;
        }

        private void Drift(Vector3 target, Quaternion view, float dt)
        {
            _shotTimer -= dt;
            if (_shotTimer <= 0f && _time > 0.2f && Mathf.Max(_shotsDue, _missesDue) >= 1f)
            {
                bool miss = _missesDue > _shotsDue; // whichever there is more of to show
                if (Shoot(miss))
                {
                    if (miss) _missesDue -= 1f; else _shotsDue -= 1f;
                    _shotTimer = _shotGap;
                }
            }

            for (int i = 0; i < Drifters; i++)
            {
                ref var d = ref _drifters[i];
                if (d.wait > 0f)
                {
                    if ((d.wait -= dt) <= 0f) d = NewDrifter(false);
                    continue;
                }
                d.at += d.velocity * dt;
                if (Mathf.Abs(d.at.x) > (Distance + d.at.z) * 0.66f)
                {
                    if (d.line >= 0) _shots[d.line].enabled = false;
                    d = NewDrifter(false);
                    continue;
                }
                var turn = Quaternion.AngleAxis(d.spin * _time, d.axis) * d.turn;
                Vector3 middle = view * d.at;
                Vector3 at = target + middle * Unit;
                var matrix = Placed(at, turn, d.model.centre, d.scale * Unit);
                if (d.shot < 0f) { Draw(d.model, matrix, Vector3.zero, 0f, 0f, 0f, 0f, -1); continue; }

                float arrival = d.beam ? ShotBurn : ShotFlight;
                bool before = d.shot < arrival;
                d.shot += dt;
                float t = d.shot;
                if (d.line >= 0)
                {
                    Vector3 to = d.miss ? at + view * d.past * Unit : at;
                    if (d.beam)
                    {
                        float fade = Mathf.Clamp01(1f - (t - ShotBurn) / 0.16f);
                        SetLine(_shots[d.line], _site, to, 0.10f * fade + 0.02f, 4.5f, fade);
                        if (!d.miss) Emit(_light, middle, view * d.velocity, 2.4f * d.scale * fade, 0.05f, RedGlare);
                        if (fade <= 0f) { _shots[d.line].enabled = false; d.line = -1; }
                    }
                    else if (!FlyRound(_shots[d.line], to, (_site - at).normalized, (ShotFlight - t) * RoundSpeed, !d.miss, 0.10f, 2.6f, 1f)) d.line = -1;
                }
                if (d.miss || t < arrival)
                {
                    Draw(d.model, matrix, Vector3.zero, 0f, 0f, 0f, 0f, -1);
                    if (d.miss && d.line < 0) d.shot = -1f;
                    continue;
                }
                if (before)
                {
                    Vector3 drift = view * d.velocity;
                    Emit(_light, middle, drift, 1.0f, 0.12f, BlastGlare);
                    Emit(_light, middle, drift, 0.7f, 0.40f, FireGlare);
                    for (int n = 0; n < 16; n++) Emit(_sparks, middle, drift + RandomDir() * Range(0.6f, 3.6f), Range(0.018f, 0.040f), Range(0.25f, 0.7f), Hot);
                    for (int n = 0; n < 6; n++) Emit(_light, middle, drift + RandomDir() * Range(0.2f, 1f), Range(0.12f, 0.3f), Range(0.25f, 0.5f), Fire);
                }
                t -= arrival;
                Draw(d.model, matrix, d.model.centre, 0f, 0.5f, 1.4f, Mathf.Clamp01(t / ShotTime) * 1.2f, -1);
                if (t < ShotTime) continue;
                if (d.line >= 0) _shots[d.line].enabled = false;
                d.wait = Range(0.05f, 0.5f);
            }
        }

        /// <summary>Fires at one of the passing pieces. False if no line to draw it with, or no piece in view, is free.</summary>
        private bool Shoot(bool miss)
        {
            int line = -1, best = -1;
            for (int i = 0; i < Shots; i++) if (!_shots[i].enabled) line = i;
            if (line < 0) return false;
            int start = _rng.Next(Drifters);
            for (int n = 0; n < Drifters && best < 0; n++)
            {
                ref readonly var d = ref _drifters[(start + n) % Drifters];
                if (d.shot < 0f && d.wait <= 0f && Mathf.Abs(d.at.x) < (Distance + d.at.z) * 0.46f) best = (start + n) % Drifters;
            }
            if (best < 0) return false;
            ref var target = ref _drifters[best];
            target.shot = 0f;
            target.line = line;
            target.miss = miss;
            target.beam = _controller.Sim.HasLasers;
            _shots[line].startColor = target.beam ? Beam : Tracer;
            float a = Range(0f, Mathf.PI * 2f);
            target.past = new Vector3(Mathf.Cos(a), Mathf.Sin(a), 0f) * Range(0.5f, 1.0f);
            _shots[line].enabled = true;
            return true;
        }

        // ------------------------------------------------------------------ camera

        private void Aim(Vector3 target, Quaternion view, float dt)
        {
            float settle = 1f - Mathf.Exp(-_time * 6f), close = Mathf.Clamp01((_time - AimTime) / 1.25f);
            float distance = Mathf.Lerp(Distance * 1.7f, Distance, settle) * (State == Stage.Destroyed ? 1f : 1f - 0.12f * close);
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

        /// <summary>The point of the model that sticks out most towards the guns, on the side that the camera sees.</summary>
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

        /// <summary>The light of the blast on everything near it.</summary>
        private void Flash(Vector3 at, float strength)
        {
            _burn.SetVector(FlashId, new Vector4(at.x, at.y, at.z, 1f / (4.5f * Unit)));
            _burn.SetVector(FlashColorId, new Vector4(1.0f, 0.50f, 0.34f, 0f) * strength);
        }

        /// <summary>Size of a pixel of the picture, as a share of its distance.</summary>
        private float PixelAngle => 2f * Mathf.Tan(FieldOfView * 0.5f * Mathf.Deg2Rad) / Mathf.Max(1, _picture != null ? _picture.height : 200);

        /// <summary>Places a line of light. Its width is in model units, but it is at least so many pixels.</summary>
        private void SetLine(LineRenderer line, Vector3 from, Vector3 to, float width, float pixels, float alpha)
        {
            float pixel = PixelAngle * pixels;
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
            foreach (var m in new[] { _burn, _haloMaterial, _coreMaterial, _pulseMaterial }) Object.Destroy(m);
        }
    }
}
