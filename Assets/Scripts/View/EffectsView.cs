using Orbital.Core;
using System.Collections.Generic;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Particle effects (flashes, sparks, exhaust, smoke) and the single consumer of the simulation's event
    /// stream for world visuals: every event carries where it happened, so effects appear at the real spot.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class EffectsView : MonoBehaviour
    {
        private GameController _controller;
        private OrbitCamera _camera;
        private ParticleSystem _ps;
        private long _cursor;
        private readonly System.Random _rng = new System.Random(29);

        private static readonly Color Fire = new Color(1f, 0.62f, 0.25f);
        private static readonly Color Hot = new Color(1f, 0.9f, 0.6f);
        private static readonly Color Cyan = new Color(0.45f, 0.9f, 1f);
        private static readonly Color Green = new Color(0.4f, 1f, 0.7f);
        private static readonly Color Smoke = new Color(0.75f, 0.75f, 0.78f, 0.5f);
        private static readonly Color Dust = new Color(0.62f, 0.56f, 0.5f, 0.6f);
        private static readonly Color Gold = new Color(1f, 0.85f, 0.4f);
        private static readonly Color Laser = new Color(1f, 0.28f, 0.38f);
        private static readonly Color LaserCore = new Color(1f, 0.85f, 0.9f);

        /// <summary>Set by the bootstrap: lets cleanup lasers aim at the debris pieces actually removed.</summary>
        public DebrisCloudView Debris { get; set; }

        // Ground-based cleanup lasers: each shot climbs from a site on the surface, burns its target, then fades.
        private const float LaserTravel = 0.12f, LaserHold = 0.16f, LaserFade = 0.22f, LaserStagger = 0.07f;
        private const int MaxLasers = 48;

        private struct Zap
        {
            public OrbitalElements orbit;  // moving target (untracked piece)
            public bool fixedTarget;       // tracked object: aim at the event position
            public Vector3 target, site;
            public float start;
            public bool hit;
            public LineRenderer line;
        }

        private readonly List<Zap> _zaps = new List<Zap>();
        private readonly Stack<LineRenderer> _linePool = new Stack<LineRenderer>();
        private readonly List<OrbitalElements> _targets = new List<OrbitalElements>();

        // Auto-cleanup lasers: one shot per piece the cleanup tech removes, capped so fast-forward stays readable.
        private const float MaxAutoShotsPerSecond = 6f;
        private double[] _autoPending = System.Array.Empty<double>();
        private float[] _autoBudget = System.Array.Empty<float>();
        private double _lastSimTime = double.NaN;

        public static EffectsView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("Effects");
            go.transform.SetParent(parent, false);
            var fx = go.AddComponent<EffectsView>();
            fx._controller = controller;
            fx._camera = camera;
            fx._ps = BuildParticles(go);
            fx._cursor = controller.Sim.Events.Head; // startup/offline events are not replayed visually
            return fx;
        }

        private static ParticleSystem BuildParticles(GameObject go)
        {
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 8000;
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
                new[] { new GradientAlphaKey(1, 0), new GradientAlphaKey(0.8f, 0.4f), new GradientAlphaKey(0, 1) });
            col.color = g;
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Linear(0, 0.6f, 1, 1.4f));
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = WorldSpace.Unlit(Color.white, WorldSpace.Dot);
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            ps.Play();
            return ps;
        }

        // ------------------------------------------------------------------ primitives

        /// <summary>Effect size unit at a point: ~18 px on screen, so blasts read at any zoom.</summary>
        private float Scale(Vector3 at) => _camera.PixelsAt(at, 18f);

        public void Emit(Vector3 pos, Vector3 vel, float size, float life, Color color)
        {
            var p = new ParticleSystem.EmitParams
            {
                position = pos, velocity = vel, startSize = size, startLifetime = life, startColor = color,
                applyShapeToPosition = false
            };
            _ps.Emit(p, 1);
        }

        public void Flash(Vector3 pos, Color color, float size, float life = 0.35f) => Emit(pos, Vector3.zero, size * Scale(pos), life, color);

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

        public void Exhaust(Vector3 pos, Vector3 dir, float objectSize)
        {
            Vector3 jitter = RandomDir() * 0.02f;
            Emit(pos, dir * 0.25f + jitter, objectSize * 1.4f, 0.35f, Hot);
            Emit(pos, dir * 0.12f + jitter, objectSize * 2.2f, 0.9f, Smoke);
        }

        private Vector3 RandomDir()
        {
            double u = _rng.NextDouble() * 2 - 1, phi = _rng.NextDouble() * Mathf.PI * 2, s = System.Math.Sqrt(1 - u * u);
            return new Vector3((float)(s * System.Math.Cos(phi)), (float)u, (float)(s * System.Math.Sin(phi)));
        }

        // ------------------------------------------------------------------ events

        private void Update()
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
                        break;
                    case SimEventType.StageSeparation:
                        Flash(p, Hot, 0.8f);
                        Burst(p, Vector3.zero, 6, 0.06f, Smoke, 0.3f, 0.8f);
                        break;
                    case SimEventType.FairingJettison:
                        Burst(p, Vector3.zero, 5, 0.05f, Smoke, 0.25f, 0.7f);
                        break;
                    case SimEventType.OrbitInsertion:
                        Flash(p, Cyan, 1.4f, 0.6f);
                        Burst(p, Vector3.zero, 8, 0.05f, Cyan, 0.2f, 0.7f);
                        break;
                    case SimEventType.SatelliteDestroyed:
                    case SimEventType.LaunchLost:
                    case SimEventType.Breakup:
                        Flash(p, Hot, 3f, 0.5f);
                        Flash(p, Fire, 2f, 0.9f);
                        Burst(p, Vector3.zero, 14 + Mathf.Min(40, (int)e.value), 0.22f, Fire, 0.3f, 1.5f);
                        break;
                    case SimEventType.DebrisCollision:
                        Flash(p, Fire, 1f, 0.4f);
                        Burst(p, Vector3.zero, 6, 0.12f, Fire, 0.2f, 0.9f);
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
                        break;
                    case SimEventType.SatelliteExpired:
                        Burst(p, Vector3.zero, 4, 0.02f, Smoke, 0.25f, 1f);
                        break;
                    case SimEventType.CleanupDeorbit:
                        FireLaser(default, true, p, LaserStagger * 2);
                        Flash(p, Green, 1.2f, 0.5f);
                        Burst(p, Vector3.zero, 6, 0.05f, Cyan, 0.2f, 0.8f);
                        break;
                    case SimEventType.SatelliteDeorbited:
                        Flash(p, e.type == SimEventType.CleanupDeorbit ? Green : Cyan, 1.2f, 0.5f);
                        Burst(p, Vector3.zero, 6, 0.05f, Cyan, 0.2f, 0.8f);
                        break;
                    case SimEventType.Reentry:
                        Flash(p, Fire, 1.6f, 0.7f);
                        Burst(p, -outward * 0.05f, 10, 0.06f, Fire, 0.3f, 1.2f);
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
                        break;
                    case SimEventType.ManualClean:
                        CleanSweep(e.shell, e.value);
                        break;
                }
            }
            AutoCleanupLasers();
            UpdateLasers();
        }

        /// <summary>
        /// Cleanup tech removes debris continuously (Mods.cleanupRate per second of sim time). Fire one laser per piece
        /// removed, aimed at pieces that just vanished from the cloud when possible.
        /// </summary>
        private void AutoCleanupLasers()
        {
            var sim = _controller.Sim;
            double simTime = sim.State.simTime;
            double dt = double.IsNaN(_lastSimTime) ? 0 : simTime - _lastSimTime;
            _lastSimTime = simTime;
            if (dt <= 0) return;

            var rates = sim.Mods.cleanupRate;
            if (_autoPending.Length != rates.Length)
            {
                _autoPending = new double[rates.Length];
                _autoBudget = new float[rates.Length];
            }
            for (int s = 0; s < rates.Length; s++)
            {
                double rate = sim.GetEffectiveCleanupRate(s); // nothing fires while cleanup goes unpaid
                if (rate <= 0 || sim.GetUntrackedDebris(s) < 1) { _autoPending[s] = 0; continue; }
                // Real-time shot budget per shell; removals beyond it (fast-forward, big rates) are not shown.
                _autoBudget[s] = Mathf.Min(2f, _autoBudget[s] + MaxAutoShotsPerSecond * Time.unscaledDeltaTime);
                _autoPending[s] = System.Math.Min(_autoPending[s] + rate * dt, 2);
                int shots = Mathf.Min((int)_autoPending[s], (int)_autoBudget[s]);
                if (shots <= 0) continue;
                _autoPending[s] -= shots;
                _autoBudget[s] -= shots;
                _targets.Clear();
                if (Debris != null)
                {
                    Debris.CaptureVanished(s, _targets, shots);
                    while (_targets.Count < shots && Debris.PickVisible(s, _rng, out var el)) _targets.Add(el);
                }
                for (int i = 0; i < _targets.Count; i++)
                    FireLaser(_targets[i], false, Vector3.zero, (float)_rng.NextDouble() * LaserStagger * 2);
            }
        }

        // ------------------------------------------------------------------ cleanup lasers

        /// <summary>
        /// Manual clean: ground lasers fire at the debris pieces the clean removed (the ones that just vanished from
        /// the cloud), topped up with random visible pieces when rounding hid fewer than were removed.
        /// </summary>
        private void CleanSweep(int shell, double removed)
        {
            int want = Mathf.Clamp(Mathf.RoundToInt((float)removed), 1, 24);
            _targets.Clear();
            if (Debris != null)
            {
                Debris.CaptureVanished(shell, _targets, want);
                while (_targets.Count < want && Debris.PickVisible(shell, _rng, out var el)) _targets.Add(el);
            }
            for (int i = 0; i < _targets.Count; i++) FireLaser(_targets[i], false, Vector3.zero, i * LaserStagger);
        }

        private void FireLaser(in OrbitalElements orbit, bool fixedTarget, Vector3 target, float delay)
        {
            if (_zaps.Count >= MaxLasers) return;
            var zap = new Zap { orbit = orbit, fixedTarget = fixedTarget, target = target, start = Time.unscaledTime + delay };
            Vector3 aim = fixedTarget ? target : TargetOf(zap);
            float r = aim.magnitude;
            if (r < 1.001f) return;
            // Site on the surface near the sub-target point, well inside the target's horizon so the beam clears Earth.
            Vector3 up = aim / r;
            float maxAngle = Mathf.Min(0.35f, 0.6f * Mathf.Acos(Mathf.Clamp(1f / r, -1f, 1f)));
            Vector3 axis = Vector3.Cross(up, RandomDir());
            if (axis.sqrMagnitude < 1e-6f) axis = Vector3.Cross(up, Vector3.right);
            float angle = maxAngle * (0.3f + 0.7f * (float)_rng.NextDouble()) * Mathf.Rad2Deg;
            zap.site = Quaternion.AngleAxis(angle, axis.normalized) * up * 1.003f;
            zap.line = _linePool.Count > 0 ? _linePool.Pop() : WorldSpace.Line("CleanupLaser", transform, Laser, 1f, false);
            zap.line.positionCount = 2;
            zap.line.enabled = false;
            _zaps.Add(zap);
        }

        private Vector3 TargetOf(in Zap z) =>
            z.fixedTarget ? z.target : WorldSpace.ToUnity(z.orbit.PositionAt(_controller.RenderTime, _controller.Sim.Physics));

        private void UpdateLasers()
        {
            float now = Time.unscaledTime;
            for (int i = _zaps.Count - 1; i >= 0; i--)
            {
                var z = _zaps[i];
                float t = now - z.start;
                if (t < 0) continue;
                if (t > LaserTravel + LaserHold + LaserFade)
                {
                    z.line.enabled = false;
                    _linePool.Push(z.line);
                    _zaps.RemoveAt(i);
                    continue;
                }

                Vector3 target = TargetOf(z);
                float reach = Mathf.Clamp01(t / LaserTravel);
                Vector3 tip = Vector3.Lerp(z.site, target, reach);
                float fade = 1f - Mathf.Clamp01((t - LaserTravel - LaserHold) / LaserFade);

                var lr = z.line;
                lr.enabled = true;
                lr.SetPosition(0, z.site);
                lr.SetPosition(1, tip);
                lr.startWidth = _camera.PixelsAt(z.site, 3.5f) * fade;
                lr.endWidth = _camera.PixelsAt(tip, 2.5f) * fade;
                Color c = Color.Lerp(Laser, LaserCore, 0.35f * fade);
                lr.startColor = new Color(c.r, c.g, c.b, 0.9f * fade);
                lr.endColor = new Color(c.r, c.g, c.b, fade);

                // Muzzle glow at the ground site while the beam is on.
                if (fade > 0.2f) Emit(z.site, Vector3.zero, Scale(z.site) * 0.45f * fade, 0.06f, Laser);

                if (!z.hit)
                {
                    // Lock-on glint on the doomed piece until the beam arrives.
                    Emit(target, Vector3.zero, Scale(target) * 0.3f, 0.05f, LaserCore);
                    if (reach >= 1f)
                    {
                        z.hit = true;
                        Flash(target, LaserCore, 1.3f, 0.25f);
                        Flash(target, Laser, 0.9f, 0.5f);
                        Burst(target, Vector3.zero, 10, 0.1f, Fire, 0.18f, 0.7f);
                        Burst(target, Vector3.zero, 5, 0.05f, Smoke, 0.25f, 0.9f);
                    }
                }
                else if (fade > 0.5f)
                {
                    // Sizzle while the beam keeps burning.
                    Emit(target, RandomDir() * Scale(target) * 0.6f, Scale(target) * 0.15f, 0.3f, Hot);
                }
                _zaps[i] = z;
            }
        }
    }
}
