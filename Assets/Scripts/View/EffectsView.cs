using Orbital.Core;
using System.Collections.Generic;
using Orbital.Physics;
using Orbital.Simulation;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Particle effects (flashes, sparks, exhaust, smoke) and the single consumer of the simulation's event
    /// stream for world visuals: every event carries where it happened, so effects appear at the real spot.
    /// An explosion in orbit always means that things collided: nothing else there may look like one. What a gun hits goes in
    /// a spray of sparks, and what a laser hits burns up in its light, with no fireball and no shockwave.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class EffectsView : MonoBehaviour
    {
        private GameController _controller;
        private OrbitCamera _camera;
        private ParticleSystem _light, _smoke, _sparks;
        private long _cursor;
        private readonly System.Random _rng = new System.Random(29);

        private static readonly Color Fire = new Color(1f, 0.62f, 0.25f);
        private static readonly Color Hot = new Color(1f, 0.9f, 0.6f);
        private static readonly Color Cyan = new Color(0.45f, 0.9f, 1f);
        private static readonly Color Green = new Color(0.4f, 1f, 0.7f);
        private static readonly Color Smoke = new Color(0.62f, 0.64f, 0.70f, 0.32f);
        private static readonly Color Dust = new Color(0.62f, 0.56f, 0.5f, 0.6f);
        private static readonly Color LunarDust = new Color(0.66f, 0.65f, 0.63f, 0.5f);
        private static readonly Color Gold = new Color(1f, 0.85f, 0.4f);
        private static readonly Color Laser = new Color(1f, 0.28f, 0.38f);
        private static readonly Color LaserCore = new Color(1f, 0.85f, 0.9f);
        private static readonly Color Tracer = new Color(1f, 0.66f, 0.24f);
        private static readonly Color TracerCore = new Color(1f, 0.94f, 0.76f);

        /// <summary>Set by the bootstrap: lets cleanup aim at the debris pieces actually removed.</summary>
        public DebrisCloudView Debris { get; set; }
        /// <summary>Set by the bootstrap: the close-up of the sweep, which is told what the sweep hits.</summary>
        public SweepCam SweepCam { get; set; }
        private Material _laserMaterial;

        // Beams (the Ground Laser's, and what a Sweeper Ship draws its catch in with): each reaches out from its source, stays
        // on its target, then fades. Guns (a Hunter Ship's, and the player's own on the ground) fire tracers instead: a short
        // streak that flies to the target, or past it. Laser Weapons turn those into beams too.
        private const float LaserTravel = 0.12f, LaserHold = 0.16f, LaserFade = 0.22f, LaserStagger = 0.07f;
        private const float TracerTravel = 0.24f, TracerLength = 0.22f, TracerPast = 0.4f; // the last two: shares of the way to the target
        private const int MaxLasers = 48;

        private struct Zap
        {
            public OrbitalElements orbit;  // target: an untracked piece...
            public int targetId;           // ...or a tracked object
            public int shipId;             // fired by this ship...
            public bool station;           // ...or by the Ground Laser
            public bool gun, miss;         // a tracer, not a beam; one that goes past
            public bool hunts;             // by a Hunter Ship, which turns to fire
            public Vector3 aside;          // which side it goes past on
            public Vector3 target, site;   // where they were last seen
            public Color color;
            public float start;
            public bool hit;
            public LineRenderer line;
        }

        private readonly List<Zap> _zaps = new List<Zap>();
        private readonly Stack<LineRenderer> _linePool = new Stack<LineRenderer>();
        private readonly List<OrbitalElements> _targets = new List<OrbitalElements>();

        // Shockwaves: camera-facing rings that grow to a fixed screen size, so big events read at every zoom.
        private const int RingSegments = 40, MaxRings = 24;
        private struct Wave
        {
            public Vector3 center, drift;
            public Color color;
            public float start, life, pixels;
            public LineRenderer line;
        }
        private readonly List<Wave> _rings = new List<Wave>();
        private readonly Stack<LineRenderer> _ringPool = new Stack<LineRenderer>();

        // One shot per piece the Sweeper Ships of a band (or, in the last place, the Ground Laser) remove, capped so
        // fast-forward stays readable.
        private const float MaxAutoShotsPerSecond = 6f;
        private double[] _autoPending = System.Array.Empty<double>();
        private float[] _autoBudget = System.Array.Empty<float>();
        private double _lastSimTime = double.NaN;

        // The effects' own clock: it slows down and stops with the game, but never runs faster than real time.
        private float _now, _dt, _speed = 1f;

        public static EffectsView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("Effects");
            go.transform.SetParent(parent, false);
            var fx = go.AddComponent<EffectsView>();
            fx._controller = controller;
            fx._camera = camera;
            fx._light = BuildParticles(go.transform, "Light", WorldSpace.Sprite(Color.white, 3f, 4f), 6000);
            fx._smoke = BuildParticles(go.transform, "Smoke", WorldSpace.Sprite(Color.white, 0.6f, 2.2f, true), 3000);
            fx._sparks = BuildParticles(go.transform, "Sparks", WorldSpace.Sprite(Color.white, 5f, 5f), 3000);
            var streaks = fx._sparks.GetComponent<ParticleSystemRenderer>();
            streaks.renderMode = ParticleSystemRenderMode.Stretch; // sparks draw as streaks along their flight
            streaks.lengthScale = 1.5f;
            streaks.velocityScale = 0.16f;
            fx._laserMaterial = WorldSpace.Glow(3.5f);
            fx._cursor = controller.Sim.Events.Head; // startup/offline events are not replayed visually
            return fx;
        }

        internal static ParticleSystem BuildParticles(Transform parent, string name, Material material, int max)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = max;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.useUnscaledTime = true;
            var emission = ps.emission;
            emission.enabled = false;
            var shape = ps.shape;
            shape.enabled = false;
            var col = ps.colorOverLifetime;
            col.enabled = true;
            var g = new Gradient();
            g.SetKeys(new[] { new GradientColorKey(Color.white, 0), new GradientColorKey(Color.white, 1) },
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.75f, 0.35f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 1.4f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = material;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        // ------------------------------------------------------------------ primitives

        /// <summary>World size of so many pixels at a point; less than that round the Earth when it is far away and tiny.</summary>
        private float Pixels(Vector3 at, float pixels)
        {
            float distance = (_camera.transform.position - at).magnitude;
            return _camera.PixelsAt(at, pixels) * (OrbitCamera.SizeDistance(at, distance) / Mathf.Max(distance, 1e-4f));
        }

        /// <summary>Effect size unit at a point: ~18 px on screen, so blasts read at any zoom.</summary>
        private float Scale(Vector3 at) => Pixels(at, 18f);

        /// <summary>One particle: light, or drifting smoke if <paramref name="color"/> is translucent. None while time stands still: they would pile up.</summary>
        public void Emit(Vector3 pos, Vector3 vel, float size, float life, Color color)
        {
            if (_speed > 0f) Emit(color.a < 0.99f ? _smoke : _light, pos, vel, size, life, color);
        }

        internal static void Emit(ParticleSystem system, Vector3 pos, Vector3 vel, float size, float life, Color color)
        {
            var p = new ParticleSystem.EmitParams
            {
                position = pos, velocity = vel, startSize = size, startLifetime = life, startColor = color,
                applyShapeToPosition = false
            };
            system.Emit(p, 1);
        }

        public void Flash(Vector3 pos, Color color, float size, float life = 0.35f, Vector3 drift = default) => Emit(pos, drift, size * Scale(pos), life, color);

        public void Burst(Vector3 pos, Vector3 baseVel, int count, float speed, Color color, float size = 0.35f, float life = 1.2f)
        {
            float s = Scale(pos);
            speed *= s / 0.15f; // speeds were tuned for a unit of ~0.15 world units
            for (int i = 0; i < count; i++)
            {
                Vector3 d = RandomDir() * (speed * (0.3f + 0.7f * (float)_rng.NextDouble()));
                Emit(pos, baseVel + d, size * s * (0.5f + (float)_rng.NextDouble()), life * (0.6f + 0.8f * (float)_rng.NextDouble()), color);
            }
        }

        /// <summary>Hot streaks thrown out in all directions.</summary>
        private void Sparks(Vector3 pos, int count, float speed, Color color, float life = 0.8f)
        {
            float s = Scale(pos);
            for (int i = 0; i < count; i++)
            {
                Vector3 v = RandomDir() * (speed * s * (0.4f + 1.2f * (float)_rng.NextDouble()));
                Emit(_sparks, pos, v, s * (0.07f + 0.08f * (float)_rng.NextDouble()), life * (0.4f + 0.9f * (float)_rng.NextDouble()), color);
            }
        }

        /// <summary>
        /// Engine flame and smoke; <paramref name="wind"/> is how fast the air around it moves. Without <paramref name="smoke"/>
        /// it is a flame in a vacuum: clear, wide and short.
        /// </summary>
        public void Exhaust(Vector3 pos, Vector3 dir, float objectSize, Vector3 wind = default, bool smoke = true)
        {
            if (!smoke)
            {
                Emit(pos, dir * (objectSize * 9f) + RandomDir() * (objectSize * 1.6f) + wind, objectSize * 0.9f, 0.16f, Hot);
                Emit(pos, dir * (objectSize * 7f) + RandomDir() * (objectSize * 2.4f) + wind, objectSize * 1.3f, 0.24f, Fire);
                return;
            }
            Vector3 jitter = RandomDir() * 0.02f + wind;
            Emit(pos, dir * 0.25f + jitter, objectSize * 1.4f, 0.35f, Hot);
            Emit(pos, dir * 0.12f + jitter, objectSize * 2.2f, 0.9f, Smoke);
        }

        /// <summary>Moon dust blown away flat over the ground by an engine: no air, so it flies straight and does not billow.</summary>
        public void MoonDust(Vector3 ground, Vector3 up, float objectSize, Vector3 drift)
        {
            Vector3 side = Vector3.ProjectOnPlane(RandomDir(), up).normalized;
            Emit(ground + (up + side) * (objectSize * 0.1f), (side + up * 0.12f) * (objectSize * (2f + 2f * (float)_rng.NextDouble())) + drift,
                objectSize * 0.8f, 0.9f, LunarDust);
        }

        /// <summary>Glowing air around something coming in at orbital speed, left behind as a fading streak.</summary>
        public void Plasma(Vector3 pos, Vector3 velocity, float objectSize, float glow)
        {
            Emit(pos, velocity * 0.6f + RandomDir() * objectSize * 0.3f, objectSize * (0.9f + glow), 0.25f, Color.Lerp(Fire, Hot, glow));
            Emit(pos, velocity * 0.1f + RandomDir() * objectSize * 0.2f, objectSize * (0.4f + 0.5f * glow), 0.9f * glow, Fire);
        }

        /// <summary>Smoke rolling away over the ground from a rocket that has just left its pad.</summary>
        public void PadSmoke(Vector3 pos, float objectSize, Vector3 wind)
        {
            Vector3 up = pos.normalized, side = Vector3.ProjectOnPlane(RandomDir(), up).normalized;
            Emit(pos + up * objectSize * 0.15f, side * objectSize * 1.6f + wind, objectSize * 1.5f, 1.1f, Smoke);
        }

        /// <summary>An expanding ring at <paramref name="pos"/> that grows to <paramref name="pixels"/> across and fades, moving at <paramref name="drift"/>.</summary>
        public void Shockwave(Vector3 pos, Color color, float pixels, float life = 0.7f, float delay = 0f, Vector3 drift = default)
        {
            if (_rings.Count >= MaxRings) return;
            var lr = _ringPool.Count > 0 ? _ringPool.Pop() : WorldSpace.Line("Shockwave", transform, color, true);
            lr.positionCount = RingSegments;
            lr.enabled = false;
            _rings.Add(new Wave { center = pos, color = color, start = _now + delay, life = life, pixels = pixels, drift = drift, line = lr });
        }

        private void UpdateShockwaves()
        {
            var camT = _camera.transform;
            Vector3 right = camT.right, up = camT.up;
            for (int i = _rings.Count - 1; i >= 0; i--)
            {
                var w = _rings[i];
                w.center += w.drift * _dt;
                _rings[i] = w;
                float t = (_now - w.start) / w.life;
                if (t < 0f) continue;
                if (t >= 1f)
                {
                    w.line.enabled = false;
                    _ringPool.Push(w.line);
                    _rings.RemoveAt(i);
                    continue;
                }
                float ease = 1f - (1f - t) * (1f - t) * (1f - t); // fast out, slow settle
                float radius = Pixels(w.center, w.pixels * 0.5f * ease);
                var lr = w.line;
                lr.enabled = true;
                for (int k = 0; k < RingSegments; k++)
                {
                    float a = k * Mathf.PI * 2f / RingSegments;
                    lr.SetPosition(k, w.center + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * radius);
                }
                float fade = 1f - t;
                lr.widthMultiplier = Pixels(w.center, Mathf.Lerp(5f, 1.5f, t) * WorldSpace.GlowWidth);
                lr.startColor = lr.endColor = new Color(w.color.r, w.color.g, w.color.b, w.color.a * fade * fade);
            }
        }

        /// <summary>Game seconds per second of the effects' clock, for whatever drifts along with the world.</summary>
        public static float WorldSpeed(GameController controller) => Mathf.Max(1f, controller.TimeScale);

        /// <summary>How fast the Moon moves in the picture (world units per second of the effects' clock).</summary>
        private Vector3 MoonDrift()
        {
            _controller.Sim.Moon.StateAt(_controller.RenderTime, out _, out Vec3d v);
            return WorldSpace.ToUnity(v) * WorldSpeed(_controller);
        }

        /// <summary>Screen shake, softer for events outside the band being played.</summary>
        private void Shake(int shell, float trauma)
        {
            if (shell >= 0 && shell != _controller.Sim.State.selectedShell) trauma *= 0.35f;
            _camera.Shake(trauma);
        }

        private Vector3 RandomDir()
        {
            double u = _rng.NextDouble() * 2 - 1, phi = _rng.NextDouble() * Mathf.PI * 2, s = System.Math.Sqrt(1 - u * u);
            return new Vector3((float)(s * System.Math.Cos(phi)), (float)u, (float)(s * System.Math.Sin(phi)));
        }

        // ------------------------------------------------------------------ events

        private void Update()
        {
            RunClock();
            if (_speed > 0f) ShowEvents(); // what is ordered while time stands still shows when it runs again
            AutoCleanupLasers();
            UpdateLasers();
            UpdateShockwaves();
        }

        private void RunClock()
        {
            float speed = _controller.EffectSpeed;
            _dt = Time.unscaledDeltaTime * speed;
            _now += _dt;
            if (speed == _speed) return;
            _speed = speed;
            SetSpeed(_light);
            SetSpeed(_smoke);
            SetSpeed(_sparks);
        }

        private void SetSpeed(ParticleSystem system)
        {
            var main = system.main;
            main.simulationSpeed = _speed;
        }

        private void ShowEvents()
        {
            var sim = _controller.Sim;
            var events = sim.Events;
            _cursor = events.ClampCursor(_cursor);
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                Vector3 p = WorldSpace.ToUnity(new Vec3d(e.x, e.y, e.z));
                Vector3 outward = p.sqrMagnitude > 1e-6f ? p.normalized : Vector3.up;
                switch (e.type)
                {
                    case SimEventType.Launch:
                    case SimEventType.AutoLaunch:
                        Burst(p * 1.01f, outward * 0.05f, 18, 0.08f, Smoke, 0.5f, 1.6f);
                        Flash(p * 1.01f, Hot, 1.2f, 0.4f);
                        Shockwave(p * 1.01f, new Color(Hot.r, Hot.g, Hot.b, 0.6f), 70f, 0.6f);
                        if (e.type == SimEventType.Launch) Shake(-1, 0.25f);
                        break;
                    case SimEventType.StageSeparation:
                        Burst(p, Vector3.zero, 6, 0.06f, Smoke, 0.3f, 0.8f);
                        break;
                    case SimEventType.BoosterLanded:
                        Burst(p * 1.003f, outward * 0.02f, 8, 0.04f, Dust, 0.3f, 1f);
                        Flash(p * 1.005f, Green, 0.8f, 0.4f);
                        break;
                    case SimEventType.FairingJettison:
                        Burst(p, Vector3.zero, 5, 0.05f, Smoke, 0.25f, 0.7f);
                        break;
                    case SimEventType.OrbitInsertion:
                        Flash(p, Cyan, 1.4f, 0.6f);
                        Burst(p, Vector3.zero, 8, 0.05f, Cyan, 0.2f, 0.7f);
                        Shockwave(p, Cyan, 60f, 0.6f);
                        Shockwave(p, Green, 34f, 0.5f, 0.12f);
                        break;
                    case SimEventType.SatelliteDestroyed:
                    case SimEventType.LaunchLost:
                    case SimEventType.MoonCargoLost:
                    case SimEventType.RecoveryMissed:
                    case SimEventType.Breakup:
                        Flash(p, Hot, 3f, 0.5f);
                        Flash(p, Fire, 2f, 0.9f);
                        Burst(p, Vector3.zero, 14 + Mathf.Min(40, (int)e.value), 0.22f, Fire, 0.3f, 1.5f);
                        Burst(p, Vector3.zero, 12, 0.07f, Smoke, 0.7f, 2.2f);
                        Sparks(p, 18 + Mathf.Min(40, (int)e.value), 4.2f, Hot);
                        bool lost = e.type != SimEventType.Breakup;
                        Shockwave(p, Hot, lost ? 150f : 90f, lost ? 0.9f : 0.7f);
                        if (lost) Shockwave(p, Fire, 90f, 0.8f, 0.1f);
                        Shake(e.shell, lost ? 0.45f : Mathf.Min(0.35f, 0.12f + 0.01f * (float)e.value));
                        break;
                    case SimEventType.DebrisCollision:
                        // The simulation only knows the band: show it on a piece that can be seen, never in empty space.
                        if (Debris == null || !Debris.PickVisible(e.shell, _rng, out var piece)) break;
                        p = WorldSpace.ToUnity(piece.PositionAt(_controller.RenderTime, sim.Physics));
                        Flash(p, Fire, 1f, 0.4f);
                        Burst(p, Vector3.zero, 6, 0.12f, Fire, 0.2f, 0.9f);
                        Sparks(p, 7, 2.4f, Hot, 0.5f);
                        break;
                    case SimEventType.Dodge:
                        Burst(p, Vector3.zero, 5, 0.04f, Cyan, 0.2f, 0.5f);
                        break;
                    case SimEventType.CloseCall:
                        // Near miss: a quick amber blink on the satellite, frequent enough to feel the traffic.
                        Flash(p, Gold, 0.7f, 0.25f);
                        break;
                    case SimEventType.Salvage:
                        Burst(p, Vector3.zero, 10, 0.06f, Gold, 0.25f, 0.9f);
                        break;
                    case SimEventType.ShieldHit:
                        Flash(p, Cyan, 1.8f, 0.4f);
                        Burst(p, Vector3.zero, 8, 0.1f, Cyan, 0.18f, 0.6f);
                        Shockwave(p, Cyan, 50f, 0.4f);
                        break;
                    case SimEventType.ModuleFitted:
                        if (e.id == 0) break; // whole fleet: no single place
                        Flash(p, Cyan, 1.4f, 0.5f);
                        Burst(p, Vector3.zero, 8, 0.05f, Gold, 0.2f, 0.7f);
                        break;
                    case SimEventType.SatelliteExpired:
                        Burst(p, Vector3.zero, 4, 0.02f, Smoke, 0.25f, 1f);
                        break;
                    case SimEventType.GunHit:
                    case SimEventType.GunMiss:
                    {
                        bool hit = e.type == SimEventType.GunHit;
                        var round = new Zap { targetId = e.id, target = p, shipId = e.id2, hunts = e.id2 > 0, gun = !sim.HasLasers, miss = !hit, color = e.id2 > 0 ? Green : OwnColor };
                        if (hit && sim.TryGetWreck(e.id, out var wreck)) { round.targetId = 0; round.orbit = wreck.orbit; } // it is gone already
                        Shoot(round, 0);
                        if (e.id2 > 0) break;
                        if (hit) _hitsDue -= 1; // ManualClean counts it too
                        if (SweepCam != null) SweepCam.Fired(e.shell, e.id, hit);
                        break;
                    }
                    case SimEventType.CleanupDeorbit:
                    case SimEventType.SatelliteDeorbited:
                        Flash(p, e.type == SimEventType.CleanupDeorbit ? Green : Cyan, 1.2f, 0.5f);
                        Burst(p, Vector3.zero, 6, 0.05f, Cyan, 0.2f, 0.8f);
                        break;
                    case SimEventType.AsteroidCaptured:
                        Flash(p, Dust, 1.4f, 0.6f);
                        break;
                    case SimEventType.AsteroidDeparted:
                        Burst(p, Vector3.zero, 8, 0.05f, Dust, 0.3f, 1.2f);
                        break;
                    case SimEventType.AsteroidRecovered:
                        Flash(p, Green, 3f, 0.7f);
                        Flash(p, Gold, 2f, 1f);
                        Burst(p, Vector3.zero, 24, 0.08f, Gold, 0.3f, 1.4f);
                        Sparks(p, 24, 3.4f, Gold, 1.2f);
                        Shockwave(p, Gold, 200f, 1.1f);
                        Shockwave(p, Green, 120f, 0.9f, 0.15f);
                        Shake(-1, 0.3f);
                        break;
                    case SimEventType.MoonOpened:
                    {
                        Vector3 drift = MoonDrift();
                        Flash(p, Gold, 5f, 1.2f, drift);
                        for (int i = 0; i < 3; i++) Shockwave(p, Gold, 90f + 60f * i, 1.4f, 0.35f * i, drift);
                        break;
                    }
                    case SimEventType.MoonLanding:
                    {
                        // It stays with the ground, which moves on with the Moon.
                        Vector3 drift = MoonDrift(), up = (p - WorldSpace.ToUnity(sim.Moon.PositionAt(e.time))).normalized;
                        p = WorldSpace.ToUnity(sim.Moon.PositionAt(_controller.RenderTime) + sim.MoonSite((int)e.value, _controller.RenderTime) * sim.Moon.Radius);
                        float size = Scale(p) * 0.8f;
                        for (int i = 0; i < 50; i++) MoonDust(p, up, size * (0.6f + (float)_rng.NextDouble()), drift);
                        Flash(p + up * size, Hot, 2.4f, 0.5f, drift);
                        Burst(p + up * size, drift, 16, 0.07f, Gold, 0.22f, 1.2f);
                        Shockwave(p, Gold, 170f, 1.1f, 0f, drift);
                        Shockwave(p, Green, 100f, 0.9f, 0.15f, drift);
                        if (_controller.MoonMode || _controller.LaunchCamOn) Shake(-1, 0.3f);
                        break;
                    }
                    case SimEventType.RunawayStarted:
                        Shake(-1, 0.9f);
                        break;
                    case SimEventType.ManualClean:
                        CleanSweep(e.shell, e.value, e.value2);
                        break;
                }
            }
        }

        /// <summary>
        /// Sweeper Ships and the Ground Laser remove debris continuously. Show one shot per piece, aimed at pieces that just
        /// vanished from the cloud when they are in reach.
        /// </summary>
        private void AutoCleanupLasers()
        {
            var sim = _controller.Sim;
            double simTime = sim.State.simTime;
            double dt = double.IsNaN(_lastSimTime) ? 0 : simTime - _lastSimTime;
            _lastSimTime = simTime;
            if (dt <= 0 || Debris == null) return;

            int shells = sim.ShellCount;
            if (_autoPending.Length != shells + 1)
            {
                _autoPending = new double[shells + 1];
                _autoBudget = new float[shells + 1];
            }
            for (int s = 0; s < shells; s++)
                for (int n = ShotsDue(s, s, sim.GetShipCount(s, Payload.SweeperShip) * sim.GetSweeperRate(), dt); n > 0; n--) ShowSweeper(s);
            for (int n = ShotsDue(shells, SimulationService.LaserBand, sim.GetLaserRate(), dt); n > 0; n--) ShowGroundLaser();
        }

        private int ShotsDue(int slot, int shell, double rate, double dt)
        {
            if (rate <= 0 || _controller.Sim.GetUntrackedDebris(shell) < 1) { _autoPending[slot] = 0; return 0; }
            // Real-time shot budget; removals beyond it (fast-forward, big rates) are not shown.
            _autoBudget[slot] = Mathf.Min(2f, _autoBudget[slot] + MaxAutoShotsPerSecond * _dt);
            _autoPending[slot] = System.Math.Min(_autoPending[slot] + rate * dt, 2);
            int shots = Mathf.Min((int)_autoPending[slot], (int)_autoBudget[slot]);
            _autoPending[slot] -= shots;
            _autoBudget[slot] -= shots;
            return shots;
        }

        /// <summary>One of the band's sweepers draws in a piece near it.</summary>
        private void ShowSweeper(int shell)
        {
            var sim = _controller.Sim;
            SpaceObject ship = null;
            int seen = 0;
            foreach (var o in sim.State.objects)
                if (o.IsShip && o.payload == Payload.SweeperShip && o.shell == shell && _rng.Next(++seen) == 0) ship = o;
            if (ship == null) return;
            Vector3 from = PositionOf(ship);
            FindTargets(shell);
            int nearest = -1;
            float best = (float)sim.Config.shells[shell].ringRadius * 0.7f;
            for (int i = 0; i < _targets.Count; i++)
            {
                Vector3 p = PositionOf(_targets[i]);
                float d = (p - from).magnitude;
                if (d >= best || ThroughTheEarth(from, p)) continue;
                best = d;
                nearest = i;
            }
            if (nearest >= 0) Shoot(new Zap { orbit = _targets[nearest], shipId = ship.id, color = Green }, 0);
        }

        /// <summary>The Ground Laser hits a piece that is passing over it.</summary>
        private void ShowGroundLaser()
        {
            var sim = _controller.Sim;
            double t = _controller.RenderTime;
            if (GroundLaserView.Current == null || !GroundLaserView.Current.Built) return;
            foreach (var z in _zaps) if (z.station) return; // it has one barrel
            FindTargets(SimulationService.LaserBand);
            foreach (var el in _targets)
            {
                if (!sim.IsOverLaser(el.PositionAt(t, sim.Physics), t)) continue;
                Shoot(new Zap { orbit = el, station = true, color = Laser }, 0);
                return;
            }
        }

        /// <summary>Pieces of a band to choose a target from: first those that have just vanished.</summary>
        private void FindTargets(int shell)
        {
            _targets.Clear();
            Debris.CaptureVanished(shell, _targets, 8);
            while (_targets.Count < 60 && Debris.PickVisible(shell, _rng, out var el)) _targets.Add(el);
        }

        private Vector3 PositionOf(in OrbitalElements el) => WorldSpace.ToUnity(el.PositionAt(_controller.RenderTime, _controller.Sim.Physics));
        private Vector3 PositionOf(SpaceObject o) => PositionOf(o.orbit);

        private static bool ThroughTheEarth(Vector3 a, Vector3 b)
        {
            Vector3 d = b - a;
            return (a + d * Mathf.Clamp01(-Vector3.Dot(a, d) / Mathf.Max(d.sqrMagnitude, 1e-9f))).sqrMagnitude < 1f;
        }

        // ------------------------------------------------------------------ guns and beams

        private double _hitsDue, _missesDue; // small debris that the player's rounds hit and missed, not shown yet

        private Color OwnColor => _controller.Sim.HasLasers ? Laser : Tracer;

        /// <summary>
        /// The player's guns: a shot for every piece they destroyed (the ones that just vanished from the cloud, topped up
        /// with random visible pieces when rounding hid fewer), and one past some other piece for every one that missed.
        /// </summary>
        private void CleanSweep(int shell, double removed, double missed)
        {
            const int Most = 24;
            _hitsDue = System.Math.Min(_hitsDue + removed, Most);
            _missesDue = System.Math.Min(_missesDue + missed, Most / 2);
            int hits = Mathf.Max(0, (int)_hitsDue), misses = (int)_missesDue;
            _hitsDue -= hits;
            _missesDue -= misses;
            _targets.Clear();
            if (Debris != null && hits > 0) Debris.CaptureVanished(shell, _targets, hits);
            while (Debris != null && _targets.Count < hits && Debris.PickVisible(shell, _rng, out var el)) _targets.Add(el);
            int shots = _targets.Count;
            bool gun = !_controller.Sim.HasLasers;
            for (int i = 0; i < shots; i++) Shoot(new Zap { orbit = _targets[i], gun = gun, color = OwnColor }, i * LaserStagger);
            for (int i = 0; i < misses && Debris != null && Debris.PickVisible(shell, _rng, out var other); i++)
                Shoot(new Zap { orbit = other, gun = gun, miss = true, color = OwnColor }, (i + 0.5f) * LaserStagger * Mathf.Max(1f, shots / (float)misses));
            if (SweepCam != null) SweepCam.Swept(shell, _targets, removed, missed);
        }

        private void Shoot(Zap zap, float delay)
        {
            if (_zaps.Count >= MaxLasers) return;
            zap.start = _now + delay;
            if (zap.shipId > 0 && zap.hunts) _aims[zap.shipId] = (zap.target, zap.start); // a hunter turns to fire
            Follow(ref zap);
            float r = zap.target.magnitude;
            if (r < 1.001f) return;
            bool own = zap.shipId <= 0 && !zap.station; // the player's
            if (!own && zap.site.sqrMagnitude < 0.5f) return; // what fired it is already gone
            if (own)
            {
                // Site on the surface near the sub-target point, well inside the target's horizon so the shot clears Earth.
                Vector3 up = zap.target / r;
                float maxAngle = Mathf.Min(0.35f, 0.6f * Mathf.Acos(Mathf.Clamp(1f / r, -1f, 1f)));
                Vector3 axis = Vector3.Cross(up, RandomDir());
                if (axis.sqrMagnitude < 1e-6f) axis = Vector3.Cross(up, Vector3.right);
                float angle = maxAngle * (0.3f + 0.7f * (float)_rng.NextDouble()) * Mathf.Rad2Deg;
                zap.site = Quaternion.AngleAxis(angle, axis.normalized) * up * 1.003f;
            }
            zap.aside = RandomDir();
            zap.line = _linePool.Count > 0 ? _linePool.Pop() : WorldSpace.Line("CleanupShot", transform, Laser, false, _laserMaterial);
            zap.line.positionCount = 2;
            zap.line.enabled = false;
            _zaps.Add(zap);
        }

        /// <summary>Moves both ends of a shot along with what they are on. One that is gone keeps its last place.</summary>
        private void Follow(ref Zap z)
        {
            var sim = _controller.Sim;
            if (z.targetId <= 0) z.target = PositionOf(z.orbit);
            else if (sim.TryGetObject(z.targetId, out var o)) z.target = PositionOf(o);
            if (z.shipId > 0)
            {
                if (sim.TryGetObject(z.shipId, out var ship)) z.site = PositionOf(ship);
                if (_aims.TryGetValue(z.shipId, out var aim) && aim.start <= z.start) _aims[z.shipId] = (z.target, z.start);
            }
            else if (z.station && GroundLaserView.Current != null)
            {
                GroundLaserView.Current.AimAt(z.target);
                z.site = GroundLaserView.Current.Muzzle;
            }
        }

        /// <summary>A ship's attitude: flying as <paramref name="rot"/>, but nose to its target for as long as it fires.</summary>
        public Quaternion Aimed(int shipId, Vector3 position, Quaternion rot)
        {
            if (!_aims.TryGetValue(shipId, out var aim)) return rot;
            float t = _now - aim.start - LaserTravel - LaserHold - LaserFade;
            if (t > TurnBack) { _aims.Remove(shipId); return rot; }
            float share = Mathf.SmoothStep(0f, 1f, (_now - aim.start) / LaserTravel) * (1f - Mathf.SmoothStep(0f, 1f, t / TurnBack));
            Vector3 to = aim.target - position;
            return to.sqrMagnitude < 1e-10f ? rot : Quaternion.Slerp(rot, Quaternion.LookRotation(to, position), share);
        }

        private const float TurnBack = 0.7f;
        private readonly Dictionary<int, (Vector3 target, float start)> _aims = new Dictionary<int, (Vector3, float)>();

        private void UpdateLasers()
        {
            for (int i = _zaps.Count - 1; i >= 0; i--)
            {
                var z = _zaps[i];
                float t = _now - z.start;
                if (t < 0) continue;
                if (t > (z.gun ? TracerTravel * (1f + (z.miss ? TracerPast : TracerLength)) : LaserTravel + LaserHold + LaserFade))
                {
                    z.line.enabled = false;
                    _linePool.Push(z.line);
                    _zaps.RemoveAt(i);
                    continue;
                }

                Follow(ref z);
                if (z.gun)
                {
                    FlyRound(ref z, t / TracerTravel);
                    _zaps[i] = z;
                    continue;
                }
                Vector3 target = z.miss ? Beside(z) : z.target;
                float reach = Mathf.Clamp01(t / LaserTravel);
                Vector3 tip = Vector3.Lerp(z.site, target, reach);
                float fade = 1f - Mathf.Clamp01((t - LaserTravel - LaserHold) / LaserFade);

                var lr = z.line;
                lr.enabled = true;
                lr.SetPosition(0, z.site);
                lr.SetPosition(1, tip);
                lr.startWidth = Pixels(z.site, 2.6f * WorldSpace.GlowWidth) * fade;
                lr.endWidth = Pixels(tip, 2.0f * WorldSpace.GlowWidth) * fade;
                Color c = Color.Lerp(z.color, LaserCore, 0.35f * fade);
                lr.startColor = new Color(c.r, c.g, c.b, 0.9f * fade);
                lr.endColor = new Color(c.r, c.g, c.b, fade);

                // Muzzle glow where it is fired from while the beam is on.
                if (fade > 0.2f) Emit(z.site, Vector3.zero, Scale(z.site) * 0.45f * fade, 0.06f, z.color);

                if (z.miss) { _zaps[i] = z; continue; } // it lights up nothing
                if (!z.hit)
                {
                    // Lock-on glint on the doomed piece until the beam arrives.
                    Emit(target, Vector3.zero, Scale(target) * 0.3f, 0.05f, LaserCore);
                    if (reach >= 1f)
                    {
                        z.hit = true;
                        Flash(target, LaserCore, 1.3f, 0.25f);
                        Flash(target, z.color, 0.9f, 0.5f);
                    }
                }
                else if (fade > 0.5f)
                {
                    // Sizzle while the beam keeps burning.
                    Emit(target, RandomDir() * Scale(target) * 0.6f, Scale(target) * 0.15f, 0.3f, LaserCore);
                }
                _zaps[i] = z;
            }
        }

        /// <summary>Where a shot that misses goes: past its target, close enough to see that it was meant for it.</summary>
        private Vector3 Beside(in Zap z) => z.target + Vector3.ProjectOnPlane(z.aside, z.target - z.site).normalized * Pixels(z.target, 11f);

        /// <summary>A round at <paramref name="way"/> (0..1) of its way to the target, or past it. The streak it draws runs into
        /// what it hits.</summary>
        private void FlyRound(ref Zap z, float way)
        {
            Vector3 aim = z.miss ? Beside(z) : z.target;
            Vector3 head = Vector3.LerpUnclamped(z.site, aim, z.miss ? way : Mathf.Min(way, 1f)), tail = Vector3.LerpUnclamped(z.site, aim, Mathf.Clamp(way - TracerLength, 0f, z.miss ? 2f : 1f));
            float fade = z.miss ? 1f - Mathf.Clamp01((way - 1f) / TracerPast) : 1f;
            var lr = z.line;
            lr.enabled = true;
            lr.SetPosition(0, tail);
            lr.SetPosition(1, head);
            lr.startWidth = Pixels(tail, 1.2f * WorldSpace.GlowWidth);
            lr.endWidth = Pixels(head, 2.6f * WorldSpace.GlowWidth);
            Color c = Color.Lerp(z.color, TracerCore, 0.35f);
            lr.startColor = new Color(c.r, c.g, c.b, 0.1f * fade);
            lr.endColor = new Color(c.r, c.g, c.b, fade);

            if (way < 0.3f) Emit(z.site, Vector3.zero, Scale(z.site) * 0.6f * (1f - way / 0.3f), 0.06f, TracerCore); // muzzle flash
            if (z.hit || z.miss) return;
            if (way < 1f) { Emit(z.target, Vector3.zero, Scale(z.target) * 0.22f, 0.05f, TracerCore); return; } // the doomed piece
            z.hit = true;
            Flash(z.target, TracerCore, 1.1f, 0.18f);
            Sparks(z.target, 9, 2.2f, Hot, 0.45f);
        }
    }
}
