using Orbital.Core;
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
                    case SimEventType.ShieldHit:
                        Flash(p, Cyan, 1.8f, 0.4f);
                        Burst(p, Vector3.zero, 8, 0.1f, Cyan, 0.18f, 0.6f);
                        break;
                    case SimEventType.SatelliteExpired:
                        Burst(p, Vector3.zero, 4, 0.02f, Smoke, 0.25f, 1f);
                        break;
                    case SimEventType.SatelliteDeorbited:
                    case SimEventType.CleanupDeorbit:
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
                        CleanSweep(e.shell);
                        break;
                }
            }
        }

        /// <summary>Manual clean: sparkles scattered over the band.</summary>
        private void CleanSweep(int shell)
        {
            var sc = _controller.Config.shells[shell];
            for (int i = 0; i < 40; i++)
            {
                float r = (float)(sc.ringRadius + (_rng.NextDouble() - 0.5) * sc.Thickness * 0.5);
                Vector3 d = RandomDir();
                d.y *= 0.35f;
                Vector3 at = d.normalized * r;
                Emit(at, Vector3.zero, 0.5f * Scale(at), 0.6f + (float)_rng.NextDouble() * 0.6f, Green);
            }
        }
    }
}
