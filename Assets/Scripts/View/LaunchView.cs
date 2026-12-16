using UnityEngine;
using Orbital.Core;
using BodyFlags = Orbital.View.PhysicsBodies.BodyFlags;

namespace Orbital.View
{
    /// <summary>
    /// Multi-stage launches. A pooled rocket (first stage, upper stage, two fairing halves, payload) flies a
    /// gravity-turn path from the pad to its target ring, arriving at orbital speed. Along the way:
    ///  - MECO: the first stage separates and becomes a physics body on a sub-orbital arc; it tumbles,
    ///    falls back into the atmosphere and burns up.
    ///  - Fairing jettison: both halves peel away sideways and fall away tumbling.
    ///  - Orbit insertion: the payload is released into its satellite slot (handed to <see cref="ShellView"/>),
    ///    and the spent upper stage drifts off on a slightly lower orbit as debris.
    /// The debris these parts represent is already counted by the simulation; this is the visual story of it.
    /// </summary>
    public sealed class LaunchView : MonoBehaviour
    {
        private const int PoolSize = 12;
        private const float StageSeparationAt = 0.34f;
        private const float FairingSeparationAt = 0.6f;
        private const float RocketScale = 1.1f;

        // Local layout of the stack (units before RocketScale), +Y = up the rocket.
        private const float Stage1Y = 0.1f, Stage2Y = 0.2625f, FairingY = 0.38125f, FairingX = 0.0156f, PayloadY = 0.37f;

        private struct Rocket
        {
            public Transform root;
            public SpriteRenderer stage1, stage2, fairingL, fairingR, payload, flame;
            public Vector2 p0, p1, p2, p3;
            public float age, duration;
            public int shell, phase; // 0 = first stage burning, 1 = upper stage + fairing, 2 = fairing gone
            public bool reserved, active;
            public Vector2 pos, vel;
        }

        private GameController _controller;
        private ShellView[] _shells;
        private PhysicsBodies _bodies;
        private ParticleFx _fx;
        private readonly Rocket[] _rockets = new Rocket[PoolSize];
        private readonly System.Random _rng = new System.Random(3);

        private static readonly Color ExhaustSmoke = new Color(0.85f, 0.85f, 0.9f, 0.45f);
        private static readonly Color SpentGrey = new Color(0.78f, 0.79f, 0.82f);

        public static LaunchView Create(Transform parent, GameController controller, ShellView[] shells, PhysicsBodies bodies, ParticleFx fx)
        {
            var go = new GameObject("Launches");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<LaunchView>();
            view._controller = controller;
            view._shells = shells;
            view._bodies = bodies;
            view._fx = fx;
            for (int i = 0; i < PoolSize; i++) view._rockets[i] = view.BuildRocket(go.transform);
            return view;
        }

        private Rocket BuildRocket(Transform parent)
        {
            var root = new GameObject("Rocket").transform;
            root.SetParent(parent, false);
            root.localScale = Vector3.one * RocketScale;
            var r = new Rocket
            {
                root = root,
                stage1 = Part(root, "Stage1", ProceduralSprites.Stage1, 0, Stage1Y, 6),
                stage2 = Part(root, "Stage2", ProceduralSprites.Stage2, 0, Stage2Y, 6),
                payload = Part(root, "Payload", ProceduralSprites.Satellite, 0, PayloadY, 5),
                fairingL = Part(root, "FairingL", ProceduralSprites.FairingHalf, -FairingX, FairingY, 7),
                fairingR = Part(root, "FairingR", ProceduralSprites.FairingHalf, FairingX, FairingY, 7),
                flame = Part(root, "Flame", ProceduralSprites.Flame, 0, 0, 5)
            };
            r.fairingR.flipX = true;
            r.payload.transform.localScale = new Vector3(0.35f, 0.35f, 1f); // folded panels inside the fairing
            r.payload.transform.localRotation = Quaternion.Euler(0, 0, 90);
            root.gameObject.SetActive(false);
            return r;
        }

        private static SpriteRenderer Part(Transform root, string name, Sprite sprite, float x, float y, int order)
        {
            var go = new GameObject(name);
            go.transform.SetParent(root, false);
            go.transform.localPosition = new Vector3(x, y, 0);
            var sr = go.AddComponent<SpriteRenderer>();
            sr.sprite = sprite;
            sr.sortingOrder = order;
            return sr;
        }

        /// <summary>Called by the event router for every Launch/AutoLaunch event.</summary>
        public void Fire(int shell)
        {
            int slot = -1;
            for (int i = 0; i < PoolSize; i++)
                if (!_rockets[i].active) { slot = i; break; }
            if (slot < 0) return; // pool exhausted: the satellite just appears in its slot

            ref var r = ref _rockets[slot];
            float ringR = _shells[shell].Radius;
            float re = OrbitalMechanics.EarthRadius;
            float sweep = 1.05f + 0.25f * shell;               // downrange angle travelled during ascent
            float a0 = (float)(_rng.NextDouble() * Mathf.PI * 2);
            float a3 = a0 + sweep;

            r.shell = shell;
            r.duration = 2.4f + 0.45f * shell;
            float vOrbit = OrbitalMechanics.CircularSpeed(ringR);
            // Cubic Bezier: vertical rise off the pad, then a gravity turn that ends tangent to the orbit
            // moving at circular speed (end derivative = 3 * (p3 - p2) / duration = vOrbit).
            r.p0 = OrbitalMechanics.Polar(a0, re * 0.99f);
            r.p1 = r.p0 + OrbitalMechanics.Polar(a0, (ringR - re) * 0.45f);
            r.p3 = OrbitalMechanics.Polar(a3, ringR);
            r.p2 = r.p3 - OrbitalMechanics.Prograde(a3) * (vOrbit * r.duration / 3f);
            r.age = 0;
            r.phase = 0;
            r.active = true;
            r.reserved = _shells[shell].TryReserveArrival();
            r.pos = r.p0;
            r.vel = Vector2.zero;

            r.stage1.gameObject.SetActive(true);
            r.stage2.gameObject.SetActive(true);
            r.fairingL.gameObject.SetActive(true);
            r.fairingR.gameObject.SetActive(true);
            r.payload.gameObject.SetActive(true);
            r.flame.transform.localPosition = new Vector3(0, 0.005f, 0);
            r.flame.transform.localScale = Vector3.one;
            r.root.gameObject.SetActive(true);

            // Pad smoke cloud.
            _fx.SmokeBurst(r.p0, OrbitalMechanics.Polar(a0, 0.05f), 8, 0.25f, ExhaustSmoke);
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            for (int i = 0; i < PoolSize; i++)
            {
                ref var r = ref _rockets[i];
                if (r.active) Step(ref r, dt);
            }
        }

        private void Step(ref Rocket r, float dt)
        {
            r.age += dt;
            float u = Mathf.Clamp01(r.age / r.duration);
            r.pos = Bezier(r.p0, r.p1, r.p2, r.p3, u);
            r.vel = BezierDerivative(r.p0, r.p1, r.p2, r.p3, u) / r.duration;
            Vector2 dir = r.vel.sqrMagnitude > 1e-8f ? r.vel.normalized : r.p0.normalized;
            float rotDeg = OrbitalMechanics.AngleDeg(dir) - 90f;
            r.root.SetPositionAndRotation(r.pos, Quaternion.Euler(0, 0, rotDeg));

            // Engine plume flicker + exhaust trail (smoke lingers in world space, tracing the ascent).
            float flicker = 0.8f + 0.35f * Mathf.PerlinNoise(r.age * 25f, r.shell * 3.1f);
            float plume = r.phase == 0 ? 1f : 0.6f;
            r.flame.transform.localScale = new Vector3(plume * (0.8f + 0.2f * flicker), plume * flicker, 1f);
            Vector2 nozzle = r.flame.transform.position;
            _fx.Smoke(nozzle, -dir * 0.15f + Random2(0.03f), r.phase == 0 ? 0.07f : 0.045f, 1.4f, ExhaustSmoke);

            if (r.phase == 0 && u >= StageSeparationAt) SeparateFirstStage(ref r, dir, rotDeg);
            if (r.phase == 1 && u >= FairingSeparationAt) JettisonFairing(ref r, dir, rotDeg);
            if (u >= 1f) InsertIntoOrbit(ref r, dir, rotDeg);
        }

        private void SeparateFirstStage(ref Rocket r, Vector2 dir, float rotDeg)
        {
            r.phase = 1;
            Vector2 stagePos = r.stage1.transform.position;
            r.stage1.gameObject.SetActive(false);
            // It keeps most of the rocket's speed (minus a separation-spring push), capped below orbital speed,
            // so it arcs up, tumbles over and falls back to burn up.
            Vector2 vel = SubOrbital(stagePos, r.vel * 0.85f - dir * 0.05f);
            _bodies.Spawn(ProceduralSprites.Stage1, stagePos, vel, rotDeg, RandSign() * Rand(60f, 160f),
                RocketScale, 12f, SpentGrey, BodyFlags.Gravity | BodyFlags.BurnsUp);
            _fx.SmokeBurst(stagePos, r.vel * 0.4f, 6, 0.12f, ExhaustSmoke);
            _fx.Sparks(stagePos, r.vel * 0.5f, 6, 0.3f, new Color(1f, 0.8f, 0.5f));
            // Upper-stage ignition: plume moves up to the second stage.
            r.flame.transform.localPosition = new Vector3(0, Stage2Y - 0.0625f + 0.005f, 0);
        }

        private void JettisonFairing(ref Rocket r, Vector2 dir, float rotDeg)
        {
            r.phase = 2;
            Vector2 side = new Vector2(-dir.y, dir.x); // rocket's left
            for (int s = -1; s <= 1; s += 2)
            {
                var part = s < 0 ? r.fairingL : r.fairingR;
                Vector2 pos = part.transform.position;
                part.gameObject.SetActive(false);
                Vector2 vel = SubOrbital(pos, r.vel * 0.85f + side * (s < 0 ? 0.28f : -0.28f));
                _bodies.Spawn(ProceduralSprites.FairingHalf, pos, vel, rotDeg, (s < 0 ? 1f : -1f) * Rand(120f, 280f),
                    RocketScale, 20f, SpentGrey, BodyFlags.Gravity | BodyFlags.BurnsUp, 4, flipX: s > 0);
            }
            _fx.Sparks(r.pos, r.vel, 4, 0.2f, Color.white);
        }

        private void InsertIntoOrbit(ref Rocket r, Vector2 dir, float rotDeg)
        {
            r.active = false;
            r.root.gameObject.SetActive(false);

            // Payload: hand over to its satellite slot (or, above the display cap, let it coast and fade).
            if (r.reserved) _shells[r.shell].CompleteArrival(r.p3);
            else _bodies.Spawn(ProceduralSprites.Satellite, r.p3, r.vel, rotDeg + 90f, 0f, 0.8f, 5f, Color.white,
                BodyFlags.Gravity | BodyFlags.Fades, 3);
            _fx.Flash(r.p3, new Color(0.5f, 0.85f, 1f), 0.3f, 0.35f);

            // Spent upper stage: a small retrograde separation push leaves it on a slightly lower, eccentric
            // orbit, tumbling away from the new satellite. It stays up as a derelict (this is the launch debris):
            // in LEO drag slowly lowers it until it reenters; in GEO it stays forever unless cleaned up.
            Vector2 stagePos = r.stage2.transform.position;
            Vector2 vel = r.vel * 0.965f - r.p3.normalized * 0.04f;
            _bodies.Spawn(ProceduralSprites.Stage2, stagePos, vel, rotDeg, RandSign() * Rand(30f, 90f),
                RocketScale, 1f, SpentGrey, BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.Persistent, 4,
                shell: r.shell, decay: DerelictDecay(r.shell));
            _fx.SmokeBurst(stagePos, r.vel * 0.9f, 3, 0.05f, ExhaustSmoke);
        }

        /// <summary>Visual orbital-decay rate for derelicts, scaled from the shell's simulated drag
        /// (LEO wrecks spiral in over ~2 minutes, MEO over many minutes, GEO never).</summary>
        public float DerelictDecay(int shell) => (float)_controller.Config.shells[shell].dragDecayPerSecond * 0.2f;

        /// <summary>
        /// The scripted ascent path is not itself physical and can exceed orbital speed mid-flight; jettisoned
        /// parts are capped at 80% of local circular speed so they always follow a sub-orbital arc back down.
        /// </summary>
        private static Vector2 SubOrbital(Vector2 pos, Vector2 vel)
        {
            float max = OrbitalMechanics.CircularSpeed(pos.magnitude) * 0.8f;
            float speed = vel.magnitude;
            return speed > max ? vel * (max / speed) : vel;
        }

        private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
        private float RandSign() => _rng.NextDouble() < 0.5 ? -1f : 1f;
        private Vector2 Random2(float mag) => OrbitalMechanics.Polar(Rand(0, Mathf.PI * 2), Rand(0, mag));

        private static Vector2 Bezier(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
        {
            float u = 1 - t;
            return u * u * u * a + 3 * u * u * t * b + 3 * u * t * t * c + t * t * t * d;
        }

        private static Vector2 BezierDerivative(Vector2 a, Vector2 b, Vector2 c, Vector2 d, float t)
        {
            float u = 1 - t;
            return 3 * u * u * (b - a) + 6 * u * t * (c - b) + 3 * t * t * (d - c);
        }
    }
}
