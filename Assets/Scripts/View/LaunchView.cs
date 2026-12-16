using UnityEngine;
using Orbital.Core;
using BodyFlags = Orbital.View.PhysicsBodies.BodyFlags;

namespace Orbital.View
{
    /// <summary>
    /// Multi-stage launches flown with real orbital mechanics, so everything the rocket sheds stays in orbit:
    ///  1. Powered ascent (first stage): lift-off and pitch-over into a low parking altitude
    ///     (<see cref="ParkingRadius"/>), ending horizontal at the perigee speed of a Hohmann transfer orbit.
    ///  2. Staging: the first stage separates there with the rocket's velocity, so it stays on that same
    ///     elliptical orbit (perigee at parking altitude, apogee near the target ring), trailing the rocket.
    ///  3. Transfer coast: a brief upper-stage burn, then the rocket coasts, integrated under the same gravity
    ///     as every other body. The fairing halves are jettisoned mid-coast and follow neighbouring ellipses.
    ///  4. Circularisation at apogee: the upper stage burns, the payload is released into its satellite slot,
    ///     and the spent upper stage drifts off on a slightly lower orbit.
    ///  Failure: when the simulation rolls a failed launch (risk grows with the shell's debris), a debris impactor
    ///  strikes the rocket mid-transfer and it breaks up into persistent wrecks and fragments.
    /// Trajectories are planned one launch ahead per shell (<see cref="GetPlan"/>), so the hold-to-preview path
    /// (<see cref="LaunchPreview"/>) is exactly the flight the next launch will take.
    /// Launch mods change the flight: a debris shield shows as a bubble, a reusable booster flies back and
    /// lands at the pad instead of staying in orbit, and stage disposal burns the upper stage back into the
    /// atmosphere after insertion.
    /// Contacts: any debris the rocket touches collides with it; the simulation decides whether it survives
    /// (shield) or the launch is lost, and the rocket breaks up.
    /// All other jettisoned hardware becomes persistent wrecks. Where an orbit dips into the drag of LEO it
    /// slowly decays; at GEO nothing does. The simulation already counts this debris; this shows it.
    /// </summary>
    public sealed class LaunchView : MonoBehaviour
    {
        private const int PoolSize = 20;
        /// <summary>Parking-orbit radius where the first stage separates (just above the atmosphere).</summary>
        public const float ParkingRadius = 1.55f;
        private const float AscentTime = 1.3f;
        private const float AscentDownrange = 0.55f; // radians travelled during the powered ascent
        private const float FairingJettisonAt = 0.25f; // fraction of the transfer coast
        private const float BurnTime = 0.4f;
        private const float RocketScale = 1.1f;
        /// <summary>Retrograde push of the separation springs on the first stage.</summary>
        public const float StagePush = 0.04f;
        private const float ImpactDelay = 0.6f;

        // Local layout of the stack (units before RocketScale), +Y = up the rocket.
        private const float Stage1Y = 0.1f, Stage2Y = 0.2625f, FairingY = 0.38125f, FairingX = 0.0156f, PayloadY = 0.37f;

        private enum Phase { Ascent, Coast }

        private struct Rocket
        {
            public Transform root;
            public SpriteRenderer stage1, stage2, fairingL, fairingR, payload, flame;
            public Vector2 p0, p1, p2, p3;
            public Vector2 pos, vel;
            public float age, coastTime, transferTime, burnTimer;
            public int shell;
            public Phase phase;
            public bool fairingOn, circularising, reserved, active;
            public bool failed, impactorLaunched;
            public float failTime;
            public int impactor; public long impactorSerial;
            public int mods;
            public SpriteRenderer shield;
            // Reusable booster fly-back (its own objects: it outlives the rocket's root).
            public Transform booster;
            public SpriteRenderer boosterFlame;
            public bool boosterActive;
            public float boosterT;
            public Vector2 b0, b1, b2, b3;
        }

        /// <summary>A planned ascent: Bezier control points of the powered arc, then a Hohmann transfer coast.</summary>
        public struct Plan
        {
            public Vector2 p0, p1, p2, p3;
            /// <summary>Velocity at main-engine cut-off (transfer perigee).</summary>
            public Vector2 burnoutVelocity;
            public float ascentTime, transferTime, fairingJettisonTime;
        }

        private GameController _controller;
        private ShellView[] _shells;
        private PhysicsBodies _bodies;
        private ParticleFx _fx;
        private readonly Rocket[] _rockets = new Rocket[PoolSize];
        private readonly System.Random _rng = new System.Random(3);
        private float[] _plannedAngle;
        private readonly int[] _overlaps = new int[8];
        private CollisionView _collisions;
        private const float BoosterReturnTime = 2.6f;
        private const float RocketRadius = 0.05f;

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
            view._plannedAngle = new float[shells.Length];
            for (int i = 0; i < shells.Length; i++) view._plannedAngle[i] = view.Rand(0f, Mathf.PI * 2f);
            return view;
        }

        /// <summary>The trajectory the next launch into <paramref name="shell"/> will fly.</summary>
        public Plan GetPlan(int shell)
        {
            float ringR = _shells[shell].Radius;
            float transferA = (ParkingRadius + ringR) * 0.5f;
            float perigeeSpeed = Mathf.Sqrt(OrbitalMechanics.Mu * (2f / ParkingRadius - 1f / transferA));
            float a0 = _plannedAngle[shell];
            float a1 = a0 + AscentDownrange;
            var plan = new Plan { ascentTime = AscentTime };
            // Cubic Bezier ascent: vertical rise off the pad, pitch-over, ending horizontal (prograde) at the
            // parking radius with exactly the transfer orbit's perigee speed: 3 * (p3 - p2) / T = perigee velocity.
            plan.p0 = OrbitalMechanics.Polar(a0, OrbitalMechanics.EarthRadius * 0.99f);
            plan.p1 = plan.p0 + OrbitalMechanics.Polar(a0, 0.25f);
            plan.p3 = OrbitalMechanics.Polar(a1, ParkingRadius);
            plan.burnoutVelocity = OrbitalMechanics.Prograde(a1) * perigeeSpeed;
            plan.p2 = plan.p3 - plan.burnoutVelocity * (AscentTime / 3f);
            plan.transferTime = Mathf.PI * Mathf.Sqrt(transferA * transferA * transferA / OrbitalMechanics.Mu);
            plan.fairingJettisonTime = plan.transferTime * FairingJettisonAt;
            return plan;
        }

        public static Vector2 AscentPoint(in Plan p, float u) => Bezier(p.p0, p.p1, p.p2, p.p3, u);

        /// <summary>One unpowered integration step, identical for the rocket, the preview and debris bodies.</summary>
        public static void CoastStep(ref Vector2 pos, ref Vector2 vel, float dt)
        {
            const int sub = 3;
            float h = dt / sub;
            for (int s = 0; s < sub; s++)
            {
                vel += OrbitalMechanics.Gravity(pos) * h;
                pos += vel * h;
            }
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
            r.shield = Part(root, "Shield", ProceduralSprites.Glow, 0, 0.25f, 8);
            r.shield.color = new Color(0.45f, 0.85f, 1f, 0.3f);
            r.shield.transform.localScale = Vector3.one * 0.32f;

            var booster = new GameObject("Booster").transform;
            booster.SetParent(parent, false);
            booster.localScale = Vector3.one * RocketScale;
            Part(booster, "Body", ProceduralSprites.Stage1, 0, 0, 6);
            r.boosterFlame = Part(booster, "Flame", ProceduralSprites.Flame, 0, -0.095f, 5);
            r.booster = booster;
            booster.gameObject.SetActive(false);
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

        /// <summary>
        /// Called by the event router for every Launch/AutoLaunch event. <paramref name="failed"/>: the simulation
        /// decided debris destroys this launch, at <paramref name="failAt"/> (0..1) of the transfer coast.
        /// </summary>
        /// <summary>Lets launches resolve debris they run into (set once both views exist).</summary>
        public void SetCollisions(CollisionView collisions) => _collisions = collisions;

        public void Fire(int shell, bool failed = false, float failAt = 0.5f, int mods = 0)
        {
            int slot = -1;
            for (int i = 0; i < PoolSize; i++)
                if (!_rockets[i].active) { slot = i; break; }
            var plan = GetPlan(shell);
            _plannedAngle[shell] = Rand(0f, Mathf.PI * 2f); // the next launch gets a new pad position
            if (slot < 0) return; // pool exhausted: the satellite just appears in its slot

            ref var r = ref _rockets[slot];
            r.p0 = plan.p0; r.p1 = plan.p1; r.p2 = plan.p2; r.p3 = plan.p3;
            r.transferTime = plan.transferTime;
            r.failed = failed;
            r.failTime = plan.transferTime * Mathf.Clamp(failAt, 0.05f, 0.95f);
            r.impactorLaunched = false;
            r.impactor = -1;
            r.mods = mods;
            r.shell = shell;
            r.age = 0;
            r.coastTime = 0;
            r.burnTimer = 0;
            r.phase = Phase.Ascent;
            r.fairingOn = true;
            r.circularising = false;
            r.active = true;
            r.reserved = !failed && _shells[shell].TryReserveArrival();
            r.pos = r.p0;
            r.vel = Vector2.zero;

            r.stage1.gameObject.SetActive(true);
            r.stage2.gameObject.SetActive(true);
            r.fairingL.gameObject.SetActive(true);
            r.fairingR.gameObject.SetActive(true);
            r.payload.gameObject.SetActive(true);
            r.flame.gameObject.SetActive(true);
            r.flame.transform.localPosition = new Vector3(0, 0.005f, 0);
            r.flame.transform.localScale = Vector3.one;
            r.shield.gameObject.SetActive(LaunchMods.Has(mods, LaunchMod.Shield));
            r.root.gameObject.SetActive(true);

            _fx.SmokeBurst(r.p0, r.p0.normalized * 0.05f, 8, 0.25f, ExhaustSmoke); // pad cloud
        }

        private void Update()
        {
            float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
            for (int i = 0; i < PoolSize; i++)
            {
                ref var r = ref _rockets[i];
                if (r.active) Step(ref r, dt);
                if (r.boosterActive) StepBooster(ref r, dt);
            }
        }

        /// <summary>Reusable booster: boost-back burn, unpowered arc back down, landing burn at the pad.</summary>
        private void StepBooster(ref Rocket r, float dt)
        {
            r.boosterT += dt / BoosterReturnTime;
            float u = Mathf.Clamp01(r.boosterT);
            Vector2 pos = Bezier(r.b0, r.b1, r.b2, r.b3, u);
            Vector2 vel = BezierDerivative(r.b0, r.b1, r.b2, r.b3, u);
            // Engine first along the direction of travel (sprite +Y points up the stage).
            float rot = OrbitalMechanics.AngleDeg(vel.sqrMagnitude > 1e-8f ? vel : -r.b3) + 90f;
            r.booster.SetPositionAndRotation(pos, Quaternion.Euler(0, 0, rot));
            bool burning = u < 0.18f || u > 0.72f;
            if (r.boosterFlame.gameObject.activeSelf != burning) r.boosterFlame.gameObject.SetActive(burning);
            if (burning)
                _fx.Smoke(r.boosterFlame.transform.position, vel / BoosterReturnTime * 0.3f, 0.05f, 1f, ExhaustSmoke);
            if (u >= 1f)
            {
                r.boosterActive = false;
                r.booster.gameObject.SetActive(false);
                _fx.SmokeBurst(r.b3, r.b3.normalized * 0.04f, 8, 0.12f, ExhaustSmoke); // touchdown
            }
        }

        private void Step(ref Rocket r, float dt)
        {
            bool burning;
            if (r.phase == Phase.Ascent)
            {
                r.age += dt;
                float u = Mathf.Clamp01(r.age / AscentTime);
                r.pos = Bezier(r.p0, r.p1, r.p2, r.p3, u);
                r.vel = BezierDerivative(r.p0, r.p1, r.p2, r.p3, u) / AscentTime;
                burning = true;
                if (u >= 1f) Stage(ref r);
            }
            else
            {
                // Unpowered coast on the transfer ellipse: same integrator and gravity as every debris body.
                float radialBefore = Vector2.Dot(r.pos, r.vel);
                CoastStep(ref r.pos, ref r.vel, dt);
                r.coastTime += dt;
                if (r.failed)
                {
                    if (!r.impactorLaunched && r.coastTime >= r.failTime - ImpactDelay) LaunchImpactor(ref r);
                    if (r.coastTime >= r.failTime)
                    {
                        BreakUp(ref r);
                        return;
                    }
                }
                if (r.fairingOn && r.coastTime >= r.transferTime * FairingJettisonAt) JettisonFairing(ref r);
                // Light the engine just before apogee for the circularisation burn.
                if (!r.failed && !r.circularising && r.coastTime >= r.transferTime - BurnTime)
                {
                    r.circularising = true;
                    r.burnTimer = BurnTime + 0.15f;
                }
                r.burnTimer -= dt;
                burning = r.burnTimer > 0f;
                bool pastApogee = radialBefore > 0f && Vector2.Dot(r.pos, r.vel) <= 0f && r.coastTime > r.transferTime * 0.5f;
                if (pastApogee || r.coastTime > r.transferTime * 1.5f)
                {
                    InsertIntoOrbit(ref r);
                    return;
                }
            }

            if (DebrisContact(ref r)) return;

            Vector2 dir = r.vel.sqrMagnitude > 1e-8f ? r.vel.normalized : r.p0.normalized;
            r.root.SetPositionAndRotation(r.pos, Quaternion.Euler(0, 0, OrbitalMechanics.AngleDeg(dir) - 90f));

            // Engine plume only while burning; exhaust smoke traces the powered arcs in world space.
            if (r.flame.gameObject.activeSelf != burning) r.flame.gameObject.SetActive(burning);
            if (burning)
            {
                float flicker = 0.8f + 0.35f * Mathf.PerlinNoise(Time.unscaledTime * 25f, r.shell * 3.1f);
                float plume = r.phase == Phase.Ascent ? 1f : 0.6f;
                r.flame.transform.localScale = new Vector3(plume * (0.8f + 0.2f * flicker), plume * flicker, 1f);
                _fx.Smoke(r.flame.transform.position, r.vel * 0.6f - dir * 0.15f + Random2(0.03f),
                    r.phase == Phase.Ascent ? 0.07f : 0.045f, 1.4f, ExhaustSmoke);
            }
        }

        /// <summary>
        /// Debris touching the rocket collides with it. Returns true if the launch was destroyed.
        /// </summary>
        private bool DebrisContact(ref Rocket r)
        {
            if (_collisions == null) return false;
            float radius = LaunchMods.Has(r.mods, LaunchMod.Shield) ? RocketRadius * 1.4f : RocketRadius;
            int hits = _bodies.Overlapping(r.pos, radius, _overlaps);
            for (int k = 0; k < hits; k++)
            {
                int body = _overlaps[k];
                _bodies.GetState(body, out Vector2 bp, out Vector2 bv, out _, out _, out _);
                if (Vector2.Dot(bp - r.pos, bv - r.vel) >= 0f) continue; // separating
                _bodies.MarkHit(body);
                bool destroyed;
                if (r.failed) destroyed = true; // the sim already wrote this launch off: this is the hit that does it
                else
                {
                    var result = _controller.Sim.ReportLaunchStrike(r.shell, r.mods);
                    destroyed = result == StrikeResult.Destroyed;
                    if (result == StrikeResult.Shielded) _collisions.ShieldFlash(r.pos, r.vel);
                }
                _collisions.StrikeBody(body, r.vel);
                if (destroyed)
                {
                    if (r.reserved) _shells[r.shell].CancelArrival();
                    r.reserved = false;
                    if (r.impactor >= 0 && _bodies.IsAlive(r.impactor, r.impactorSerial)) _bodies.Destroy(r.impactor);
                    r.impactor = -1;
                    BreakUp(ref r);
                    return true;
                }
            }
            return false;
        }

        /// <summary>Main-engine cut-off at the parking radius: the first stage separates and stays in orbit.</summary>
        private void Stage(ref Rocket r)
        {
            r.phase = Phase.Coast;
            r.pos = r.p3;
            r.vel = BezierDerivative(r.p0, r.p1, r.p2, r.p3, 1f) / AscentTime; // exactly the transfer perigee velocity
            Vector2 dir = r.vel.normalized;
            float rotDeg = OrbitalMechanics.AngleDeg(dir) - 90f;
            r.root.SetPositionAndRotation(r.pos, Quaternion.Euler(0, 0, rotDeg));

            Vector2 stagePos = r.stage1.transform.position;
            r.stage1.gameObject.SetActive(false);
            if (LaunchMods.Has(r.mods, LaunchMod.ReusableBooster))
            {
                // Boost-back: the stage flips, burns back towards the launch site and lands on the pad.
                r.boosterActive = true;
                r.boosterT = 0f;
                r.b0 = stagePos;
                r.b1 = stagePos + r.vel * (BoosterReturnTime * 0.12f);
                r.b3 = r.p0;
                r.b2 = r.p0 + r.p0.normalized * 0.6f;
                r.booster.gameObject.SetActive(true);
                r.booster.SetPositionAndRotation(stagePos, Quaternion.Euler(0, 0, rotDeg));
            }
            else
            {
                // Separation springs push it slightly back: it is still faster than circular at perigee, so it
                // stays on a (slightly smaller) ellipse, trailing the rocket.
                SpawnWreck(ProceduralSprites.Stage1, stagePos, r.vel - dir * StagePush, rotDeg, RandSign() * Rand(15f, 45f));
            }
            _fx.SmokeBurst(stagePos, r.vel * 0.9f, 5, 0.06f, ExhaustSmoke);
            _fx.Sparks(stagePos, r.vel, 6, 0.25f, new Color(1f, 0.8f, 0.5f));

            // Upper-stage ignition (transfer injection burn), plume moves up to the second stage.
            r.flame.transform.localPosition = new Vector3(0, Stage2Y - 0.0625f + 0.005f, 0);
            r.burnTimer = BurnTime;
        }

        private void JettisonFairing(ref Rocket r)
        {
            r.fairingOn = false;
            Vector2 dir = r.vel.normalized;
            Vector2 left = new Vector2(-dir.y, dir.x);
            float rotDeg = OrbitalMechanics.AngleDeg(dir) - 90f;
            for (int s = -1; s <= 1; s += 2)
            {
                var part = s < 0 ? r.fairingL : r.fairingR;
                Vector2 pos = part.transform.position;
                part.gameObject.SetActive(false);
                // Gentle sideways push: the halves drift apart onto neighbouring ellipses.
                Vector2 vel = r.vel + left * (s < 0 ? 0.03f : -0.03f) - dir * 0.01f;
                SpawnWreck(ProceduralSprites.FairingHalf, pos, vel, rotDeg, (s < 0 ? 1f : -1f) * Rand(60f, 140f), flipX: s > 0);
            }
            _fx.Sparks(r.pos, r.vel, 4, 0.15f, Color.white);
        }

        private void InsertIntoOrbit(ref Rocket r)
        {
            r.active = false;
            r.root.gameObject.SetActive(false);
            Vector2 circular = OrbitalMechanics.CircularVelocity(r.pos);
            float rotDeg = OrbitalMechanics.AngleDeg(circular) - 90f;

            // Payload: released into its satellite slot (or, above the display cap, left as a free body).
            if (r.reserved) _shells[r.shell].CompleteArrival(r.pos);
            else _bodies.Spawn(ProceduralSprites.Satellite, r.pos, circular, rotDeg + 90f, 0f, 0.8f, 5f, Color.white,
                BodyFlags.Gravity | BodyFlags.Fades, 3);
            _fx.Flash(r.pos, new Color(0.5f, 0.85f, 1f), 0.3f, 0.35f);

            // Spent upper stage: a small retrograde separation push leaves it on a slightly lower orbit.
            Vector2 stagePos = r.stage2.transform.position;
            if (LaunchMods.Has(r.mods, LaunchMod.StageDisposal))
            {
                // Disposal burn: a deep retrograde burn drops its periapsis into the atmosphere; it reenters and burns up.
                Vector2 v = circular * 0.55f;
                _bodies.Spawn(ProceduralSprites.Stage2, stagePos, v, rotDeg, RandSign() * Rand(20f, 60f), RocketScale, 90f,
                    SpentGrey, BodyFlags.Gravity | BodyFlags.BurnsUp, 4);
                _fx.Sparks(stagePos, v + circular.normalized * 0.2f, 10, 0.25f, new Color(1f, 0.75f, 0.4f));
                _fx.SmokeBurst(stagePos, v, 4, 0.06f, ExhaustSmoke);
            }
            else SpawnWreck(ProceduralSprites.Stage2, stagePos, circular * 0.985f - r.pos.normalized * 0.02f, rotDeg,
                RandSign() * Rand(30f, 90f));
            _fx.SmokeBurst(stagePos, circular * 0.95f, 3, 0.05f, ExhaustSmoke);
        }

        /// <summary>
        /// A debris impactor on a crossing orbit, back-integrated so it meets the rocket at the failure time.
        /// </summary>
        private void LaunchImpactor(ref Rocket r)
        {
            r.impactorLaunched = true;
            Vector2 pos = r.pos, vel = r.vel;
            float lead = Mathf.Max(0f, r.failTime - r.coastTime);
            for (float t = 0; t < lead; t += 1f / 120f) CoastStep(ref pos, ref vel, Mathf.Min(1f / 120f, lead - t));
            float speed = OrbitalMechanics.CircularSpeed(pos.magnitude) * Rand(0.95f, 1.05f);
            Vector2 dir = OrbitalMechanics.Rotate(OrbitalMechanics.CircularVelocity(pos).normalized,
                RandSign() * Rand(25f, 60f) * Mathf.Deg2Rad);
            if (_rng.NextDouble() < 0.3) dir = -dir; // some debris is on a retrograde orbit: a head-on strike
            PhysicsBodies.Backtrack(pos, dir * speed, Mathf.Max(lead, 0.05f), out Vector2 start, out Vector2 startVel);
            r.impactor = _bodies.Spawn(ProceduralSprites.Streak, start, startVel, OrbitalMechanics.AngleDeg(startVel), 0f, 1.3f,
                lead + 5f, new Color(1f, 0.6f, 0.35f), BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.AlignToVelocity, 8);
            r.impactorSerial = r.impactor >= 0 ? _bodies.SerialOf(r.impactor) : 0;
        }

        /// <summary>Debris strike: the rocket and its payload break up; every piece stays in orbit as debris.</summary>
        private void BreakUp(ref Rocket r)
        {
            r.active = false;
            r.root.gameObject.SetActive(false);
            int shell = NearestShell(r.pos.magnitude);
            Vector2 impactVel = Vector2.zero;
            if (r.impactor >= 0 && _bodies.IsAlive(r.impactor, r.impactorSerial))
            {
                _bodies.GetState(r.impactor, out _, out impactVel, out _, out _, out _);
                var shards = ProceduralSprites.Fragments;
                _bodies.MakeFragment(r.impactor, shards[_rng.Next(shards.Length)], 0.7f, shell);
            }

            _fx.Flash(r.pos, new Color(1f, 0.7f, 0.35f), 0.9f, 0.55f);
            _fx.Sparks(r.pos, r.vel, 40, 1.6f, new Color(1f, 0.65f, 0.25f));
            _fx.SmokeBurst(r.pos, r.vel * 0.9f, 10, 0.12f, new Color(0.6f, 0.6f, 0.65f, 0.5f));

            // Large hardware survives as tumbling wrecks; the payload and tanks shred into fragments.
            Vector2 dir = r.vel.normalized;
            float rotDeg = OrbitalMechanics.AngleDeg(dir) - 90f;
            SpawnWreck(ProceduralSprites.Stage2, r.stage2.transform.position, r.vel + Kick(0.12f) + impactVel * 0.05f,
                rotDeg, RandSign() * Rand(90f, 240f));
            if (r.fairingOn)
            {
                SpawnWreck(ProceduralSprites.FairingHalf, r.fairingL.transform.position, r.vel + Kick(0.2f), rotDeg, Rand(120f, 300f));
                SpawnWreck(ProceduralSprites.FairingHalf, r.fairingR.transform.position, r.vel + Kick(0.2f), rotDeg, -Rand(120f, 300f), flipX: true);
            }
            var pieces = ProceduralSprites.Fragments;
            for (int i = 0; i < 9; i++)
            {
                float size = Rand(0.5f, 1.3f);
                Color c = i % 3 == 0 ? new Color(0.95f, 0.78f, 0.35f) : i % 3 == 1 ? new Color(0.45f, 0.55f, 0.9f) : SpentGrey;
                _bodies.Spawn(pieces[_rng.Next(pieces.Length)], r.pos, r.vel + Kick(0.3f / Mathf.Sqrt(size)) + impactVel * 0.1f,
                    Rand(0, 360), RandSign() * Rand(180f, 720f) / size, size, 1f, c,
                    BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.Persistent, 4, shell: shell, kind: PhysicsBodies.DerelictKind.Fragment);
            }
        }

        private Vector2 Kick(float max) => OrbitalMechanics.Polar(Rand(0, Mathf.PI * 2), Rand(max * 0.2f, max));

        /// <summary>Jettisoned hardware: a persistent wreck attributed to the ring nearest its altitude.</summary>
        private void SpawnWreck(Sprite sprite, Vector2 pos, Vector2 vel, float rotDeg, float spinDeg, bool flipX = false)
        {
            _bodies.Spawn(sprite, pos, vel, rotDeg, spinDeg, RocketScale, 1f, SpentGrey,
                BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.Persistent, 4, flipX, NearestShell(pos.magnitude));
        }

        private int NearestShell(float radius)
        {
            int best = 0;
            for (int i = 1; i < _shells.Length; i++)
                if (Mathf.Abs(_shells[i].Radius - radius) < Mathf.Abs(_shells[best].Radius - radius)) best = i;
            return best;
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
