using UnityEngine;
using BodyFlags = Orbital.View.PhysicsBodies.BodyFlags;
using DerelictKind = Orbital.View.PhysicsBodies.DerelictKind;

namespace Orbital.View
{
    /// <summary>
    /// Plays the simulation's collisions as physical events. The sim resolves a collision instantly; the view
    /// replays it over ~half a second:
    ///  1. The target keeps moving: a satellite (held as a <see cref="ShellView"/> ghost), an existing wreck or
    ///     fragment, or a piece of the debris cloud.
    ///  2. An impactor (a real debris body on a crossing, eccentric orbit, back-integrated under gravity so it
    ///     arrives on time) streaks in.
    ///  3. Impact. What happens depends on what was hit:
    ///     - satellite or wreck: breaks apart into a cloud of fragments;
    ///     - a large fragment: shatters into a few smaller fragments;
    ///     - a fragment below <see cref="VaporiseBelowSize"/>: completely destroyed (vaporised), no remnants.
    ///     Fragments carry the target's orbital momentum plus a breakup kick and part of the impactor's momentum,
    ///     so they spread onto new orbits and stay there as persistent debris.
    ///  Dodges: the impactor misses by a hair while the satellite fires an avoidance burn; the impactor stays in
    ///  orbit as a fragment.
    /// </summary>
    public sealed class CollisionView : MonoBehaviour
    {
        private const int MaxImpacts = 40;
        private const float ImpactDelay = 0.6f;
        /// <summary>Fragments smaller than this (sprite scale) are vaporised when hit instead of shattering.</summary>
        public const float VaporiseBelowSize = 0.6f;
        /// <summary>
        /// Weight of a cloud particle vs. a wreck/fragment when choosing what a debris collision hits. Bodies are the
        /// big, tracked objects, so they get hit preferentially; the more of them there are, the more they grind
        /// each other down (shatter, then vaporise).
        /// </summary>
        private const float CloudParticleWeight = 0.25f;

        private enum Kind { Satellite, Debris, Dodge, Shield }

        private struct Impact
        {
            public bool active;
            public Kind kind;
            public int shell, ghost, slot;
            public int impactor; public long impactorSerial;
            public int target; public long targetSerial; // -1 = a debris-cloud particle
            public float hitTime;
            public Vector2 hitPos;
            public bool burnFired;
        }

        /// <summary>Contact radius of a satellite's bus (the panels are thin and glancing).</summary>
        public const float SatelliteRadius = 0.035f;
        private readonly int[] _overlaps = new int[8];

        private Orbital.Core.GameController _controller;
        private ShellView[] _shells;
        private PhysicsBodies _bodies;
        private ParticleFx _fx;
        private readonly Impact[] _impacts = new Impact[MaxImpacts];
        private readonly System.Random _rng = new System.Random(17);

        private static readonly Color SatFragmentA = new Color(0.95f, 0.78f, 0.35f);  // gold foil
        private static readonly Color SatFragmentB = new Color(0.45f, 0.55f, 0.9f);   // solar cells
        private static readonly Color SatFragmentC = new Color(0.85f, 0.86f, 0.9f);   // aluminium
        private static readonly Color WreckFragment = new Color(0.78f, 0.79f, 0.82f);
        private static readonly Color ImpactorColor = new Color(1f, 0.6f, 0.35f);
        private static readonly Color DodgeColor = new Color(0.45f, 0.9f, 1f);

        public static CollisionView Create(Transform parent, Orbital.Core.GameController controller, ShellView[] shells, PhysicsBodies bodies, ParticleFx fx)
        {
            var go = new GameObject("Collisions");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<CollisionView>();
            view._controller = controller;
            view._shells = shells;
            view._bodies = bodies;
            view._fx = fx;
            bodies.OnImpact = view.BodyImpact;
            return view;
        }

        // ------------------------------------------------------------------ entry points (event router)

        public void SatelliteDestroyed(int shell)
        {
            var view = _shells[shell];
            float now = ShellView.Now;
            if (!view.DetachSatellite(_rng, out float phase, out float radius, out float omega))
            {
                // Nothing drawn to hit (all satellites still riding rockets): break up somewhere on the ring.
                Vector2 p = OrbitalMechanics.Polar(Rand(0, Mathf.PI * 2), view.Radius);
                BreakUp(shell, p, OrbitalMechanics.CircularVelocity(p), Vector2.zero, 10, 0.5f, 1.4f, 0.45f, SatColor);
                return;
            }

            int slot = FreeSlot();
            int ghost = slot >= 0 ? view.AddGhost(phase, radius, omega) : -1;
            if (ghost < 0)
            {
                // Too many simultaneous impacts (deep runaway): resolve immediately where the satellite is.
                Vector2 p = OrbitalMechanics.Polar(phase + omega * now, radius);
                BreakUp(shell, p, OrbitalMechanics.CircularVelocity(p), Vector2.zero, 10, 0.5f, 1.4f, 0.45f, SatColor);
                return;
            }

            float hitTime = now + ImpactDelay;
            Vector2 hit = view.GhostPosition(ghost, hitTime);
            int imp = LaunchImpactor(hit, view.GhostVelocity(ghost, hitTime), 0f);
            _impacts[slot] = new Impact
            {
                active = true, kind = Kind.Satellite, shell = shell, ghost = ghost, hitTime = hitTime, hitPos = hit,
                impactor = imp, impactorSerial = _bodies.SerialOf(imp), target = -1
            };
        }

        public void DebrisCollision(int shell)
        {
            var view = _shells[shell];
            int slot = FreeSlot();
            if (slot < 0) return;

            int target = -1;
            Vector2 hit, targetVel;
            int bodies = _bodies.CountDerelicts(shell);
            if (bodies > 0 && _rng.NextDouble() < bodies / (bodies + CloudParticleWeight * view.VisibleDebris))
                target = _bodies.PickDerelict(shell);
            if (target >= 0)
            {
                hit = _bodies.Predict(target, ImpactDelay);
                Vector2 later = _bodies.Predict(target, ImpactDelay + 0.02f);
                targetVel = (later - hit) / 0.02f;
            }
            else if (view.VisibleDebris > 0)
            {
                view.DebrisState(_rng.Next(view.VisibleDebris), out Vector2 pos, out Vector2 vel);
                hit = pos + vel * ImpactDelay; // short-horizon prediction is close enough for a cloud particle
                targetVel = vel;
            }
            else return;

            int imp = LaunchImpactor(hit, targetVel, 0f);
            _impacts[slot] = new Impact
            {
                active = true, kind = Kind.Debris, shell = shell, hitTime = ShellView.Now + ImpactDelay, hitPos = hit,
                impactor = imp, impactorSerial = _bodies.SerialOf(imp),
                target = target, targetSerial = _bodies.SerialOf(target)
            };
        }

        /// <summary>Simulated hit on a shielded satellite that survived: the impactor is stopped by the shield.</summary>
        public void ShieldHit(int shell)
        {
            var view = _shells[shell];
            int slot = FreeSlot();
            int sat = view.RandomVisibleSlot(_rng);
            if (slot < 0 || sat < 0) return;
            float hitTime = ShellView.Now + ImpactDelay;
            Vector2 hit = view.SlotPosition(sat, hitTime);
            int imp = LaunchImpactor(hit, view.SlotVelocity(sat, hitTime), 0f);
            _impacts[slot] = new Impact
            {
                active = true, kind = Kind.Shield, shell = shell, slot = sat, hitTime = hitTime, hitPos = hit,
                impactor = imp, impactorSerial = _bodies.SerialOf(imp), target = -1
            };
        }

        public void Dodge(int shell)
        {
            var view = _shells[shell];
            int slot = FreeSlot();
            int sat = view.RandomVisibleSlot(_rng);
            if (slot < 0 || sat < 0) return;
            float hitTime = ShellView.Now + ImpactDelay;
            Vector2 hit = view.SlotPosition(sat, hitTime);
            // Aim to miss by a hair: the near-miss is the point.
            int imp = LaunchImpactor(hit, view.SlotVelocity(sat, hitTime), 0.1f);
            _impacts[slot] = new Impact
            {
                active = true, kind = Kind.Dodge, shell = shell, slot = sat, hitTime = hitTime, hitPos = hit,
                impactor = imp, impactorSerial = _bodies.SerialOf(imp), target = -1
            };
        }

        // ------------------------------------------------------------------ physical contacts

        /// <summary>Two bodies met at speed: both take the hit (wrecks break up, fragments shatter or vaporise).</summary>
        private void BodyImpact(int a, int b)
        {
            _bodies.GetState(a, out Vector2 pa, out Vector2 va, out _, out _, out _);
            _bodies.GetState(b, out Vector2 pb, out Vector2 vb, out _, out _, out _);
            int sa = _bodies.ShellOf(a), sb = _bodies.ShellOf(b);
            _fx.Flash((pa + pb) * 0.5f, Color.white, 0.25f, 0.12f);
            HitDerelict(sa >= 0 ? sa : NearestShell(pa.magnitude), a, vb);
            HitDerelict(sb >= 0 ? sb : NearestShell(pb.magnitude), b, va);
        }

        /// <summary>
        /// Debris that touches a satellite collides with it. The simulation decides the outcome (a shielded
        /// satellite may survive); either way the debris piece takes the hit itself.
        /// </summary>
        private void SatelliteContacts(float now)
        {
            var sim = _controller.Sim;
            for (int s = 0; s < _shells.Length; s++)
            {
                var view = _shells[s];
                for (int k = 0; k < view.VisibleSatellites; k++)
                {
                    Vector2 p = view.SlotPosition(k, now);
                    int n = _bodies.Overlapping(p, SatelliteRadius, _overlaps);
                    if (n == 0) continue;
                    Vector2 v = view.SlotVelocity(k, now);
                    int body = -1;
                    for (int j = 0; j < n && body < 0; j++)
                    {
                        _bodies.GetState(_overlaps[j], out Vector2 bp, out Vector2 bv, out _, out _, out _);
                        if (Vector2.Dot(bp - p, bv - v) < 0f) body = _overlaps[j]; // approaching
                    }
                    if (body < 0) continue;

                    _bodies.GetState(body, out _, out Vector2 bodyVel, out _, out _, out _);
                    _bodies.MarkHit(body);
                    var result = sim.ReportSatelliteStrike(s);
                    if (result == Orbital.Core.StrikeResult.Destroyed)
                    {
                        view.RemoveSlot(k);
                        _fx.Flash(p, new Color(1f, 0.85f, 0.55f), 0.85f, 0.45f);
                        _fx.Flash(p, Color.white, 0.3f, 0.15f);
                        _fx.SmokeBurst(p, v * 0.95f, 5, 0.1f, new Color(0.55f, 0.5f, 0.5f, 0.5f));
                        BreakUp(s, p, v, bodyVel, 10, 0.5f, 1.4f, 0.45f, SatColor);
                        HitDerelict(ShellOrNearest(body), body, v);
                        break; // slots were reshuffled: check the rest of this shell next frame
                    }
                    if (result == Orbital.Core.StrikeResult.Shielded) ShieldFlash(p, v);
                    HitDerelict(ShellOrNearest(body), body, v);
                }
            }
        }

        /// <summary>A body collided with something else (e.g. a rocket moving at <paramref name="otherVel"/>).</summary>
        public void StrikeBody(int body, Vector2 otherVel) => HitDerelict(ShellOrNearest(body), body, otherVel);

        /// <summary>A shield stops a piece of debris: a cyan bubble lights up around the satellite.</summary>
        public void ShieldFlash(Vector2 pos, Vector2 vel)
        {
            _fx.Flash(pos, new Color(0.45f, 0.85f, 1f), 0.5f, 0.35f);
            _fx.Flash(pos, Color.white, 0.18f, 0.12f);
            _fx.Sparks(pos, vel, 12, 0.5f, new Color(0.6f, 0.9f, 1f));
        }

        private int ShellOrNearest(int body)
        {
            int s = _bodies.ShellOf(body);
            if (s >= 0) return s;
            _bodies.GetState(body, out Vector2 p, out _, out _, out _, out _);
            return NearestShell(p.magnitude);
        }

        private int NearestShell(float radius)
        {
            int best = 0;
            for (int i = 1; i < _shells.Length; i++)
                if (Mathf.Abs(_shells[i].Radius - radius) < Mathf.Abs(_shells[best].Radius - radius)) best = i;
            return best;
        }

        // ------------------------------------------------------------------ animation

        private void Update()
        {
            float now = ShellView.Now;
            SatelliteContacts(now);
            for (int i = 0; i < MaxImpacts; i++)
            {
                ref var im = ref _impacts[i];
                if (!im.active) continue;
                var view = _shells[im.shell];

                if (im.kind == Kind.Dodge)
                {
                    if (!im.burnFired && now >= im.hitTime - 0.3f && im.slot < view.VisibleSatellites)
                    {
                        // Avoidance burn: thruster puff and a cyan glint on the satellite.
                        im.burnFired = true;
                        Vector2 p = view.SlotPosition(im.slot, now);
                        Vector2 v = view.SlotVelocity(im.slot, now);
                        _fx.Flash(p, DodgeColor, 0.22f, 0.4f);
                        _fx.Smoke(p, v * 0.9f - p.normalized * 0.12f, 0.05f, 0.8f, new Color(0.8f, 0.95f, 1f, 0.6f));
                        _fx.Smoke(p, v * 0.9f - p.normalized * 0.08f, 0.04f, 0.7f, new Color(0.8f, 0.95f, 1f, 0.5f));
                    }
                    if (now >= im.hitTime + 0.15f)
                    {
                        // The missed impactor is just another piece of debris now: it stays in orbit.
                        im.active = false;
                        if (_bodies.IsAlive(im.impactor, im.impactorSerial))
                            _bodies.MakeFragment(im.impactor, Shard(), Rand(0.5f, 0.8f), im.shell);
                    }
                    continue;
                }

                if (now < im.hitTime) continue;
                im.active = false;

                Vector2 impactorVel = Vector2.zero;
                if (_bodies.IsAlive(im.impactor, im.impactorSerial))
                {
                    _bodies.GetState(im.impactor, out _, out impactorVel, out _, out _, out _);
                    _bodies.Destroy(im.impactor); // the impactor is consumed in the collision
                }

                if (im.kind == Kind.Shield)
                {
                    Vector2 p = im.slot < view.VisibleSatellites ? view.SlotPosition(im.slot, now) : im.hitPos;
                    ShieldFlash(p, im.slot < view.VisibleSatellites ? view.SlotVelocity(im.slot, now) : impactorVel);
                }
                else if (im.kind == Kind.Satellite)
                {
                    Vector2 pos = view.GhostPosition(im.ghost, now);
                    Vector2 vel = view.GhostVelocity(im.ghost, now);
                    view.RemoveGhost(im.ghost);
                    _fx.Flash(pos, new Color(1f, 0.85f, 0.55f), 0.85f, 0.45f);
                    _fx.Flash(pos, Color.white, 0.3f, 0.15f);
                    _fx.SmokeBurst(pos, vel * 0.95f, 5, 0.1f, new Color(0.55f, 0.5f, 0.5f, 0.5f));
                    BreakUp(im.shell, pos, vel, impactorVel, 10, 0.5f, 1.4f, 0.45f, SatColor);
                }
                else if (im.target >= 0 && _bodies.IsAlive(im.target, im.targetSerial))
                {
                    HitDerelict(im.shell, im.target, impactorVel);
                }
                else
                {
                    // Debris-cloud piece (or a target that reentered meanwhile): the resulting pieces are part of the
                    // cloud itself (the sim adds them to its debris count, so more particles appear), so only the
                    // impact is drawn here.
                    Vector2 vel = OrbitalMechanics.CircularVelocity(im.hitPos);
                    _fx.Flash(im.hitPos, new Color(1f, 0.45f, 0.3f), 0.4f, 0.3f);
                    _fx.Sparks(im.hitPos, vel, 12, 0.7f, new Color(1f, 0.55f, 0.3f));
                }
            }
        }

        /// <summary>A wreck or fragment is struck: wrecks break up, big fragments shatter, small ones vaporise.</summary>
        private void HitDerelict(int shell, int target, Vector2 impactorVel)
        {
            _bodies.GetState(target, out Vector2 pos, out Vector2 vel, out float size, out DerelictKind kind, out Color color);
            _bodies.Destroy(target);

            if (kind == DerelictKind.Wreck)
            {
                _fx.Flash(pos, new Color(1f, 0.8f, 0.5f), 0.7f, 0.4f);
                _fx.SmokeBurst(pos, vel * 0.95f, 4, 0.1f, new Color(0.55f, 0.5f, 0.5f, 0.5f));
                BreakUp(shell, pos, vel, impactorVel, 7, 0.6f, 1.2f, 0.4f, WreckColor);
            }
            else if (size < VaporiseBelowSize)
            {
                // Small enough to be completely destroyed: a bright flash and a puff of glowing vapour, nothing left.
                _fx.Flash(pos, new Color(1f, 0.95f, 0.8f), 0.35f, 0.25f);
                _fx.Sparks(pos, vel, 14, 0.6f, new Color(1f, 0.85f, 0.5f));
            }
            else
            {
                // Shatter into a few smaller pieces (each roughly half the size: the next hit may vaporise them).
                _fx.Flash(pos, new Color(1f, 0.5f, 0.3f), 0.45f, 0.3f);
                int n = 2 + _rng.Next(2);
                for (int k = 0; k < n; k++)
                    SpawnFragment(shell, pos, vel, impactorVel, size * Rand(0.45f, 0.7f), 0.3f, color);
                _fx.Sparks(pos, vel, 8, 0.6f, new Color(1f, 0.6f, 0.3f));
            }
        }

        // ------------------------------------------------------------------ helpers

        private delegate Color ColorPicker(int i);
        private static Color SatColor(int i) => i % 3 == 0 ? SatFragmentA : i % 3 == 1 ? SatFragmentB : SatFragmentC;
        private static Color WreckColor(int i) => i % 4 == 0 ? SatFragmentA : WreckFragment;

        private void BreakUp(int shell, Vector2 pos, Vector2 vel, Vector2 impactorVel, int count,
            float minSize, float maxSize, float kick, ColorPicker colors)
        {
            _fx.Sparks(pos, vel, 8 + count * 2, 1.0f, new Color(1f, 0.65f, 0.25f));
            for (int i = 0; i < count; i++)
                SpawnFragment(shell, pos, vel, impactorVel, Rand(minSize, maxSize), kick, colors(i));
        }

        private void SpawnFragment(int shell, Vector2 pos, Vector2 vel, Vector2 impactorVel, float size, float kick, Color color)
        {
            // Momentum: the target's orbit + random breakup velocity (smaller pieces fly faster) + part of the
            // impactor's momentum. Fragments persist on their new orbits; low ones reenter and burn up.
            float k = kick * Rand(0.2f, 1f) / Mathf.Sqrt(Mathf.Max(0.3f, size));
            Vector2 v = vel + OrbitalMechanics.Polar(Rand(0, Mathf.PI * 2), k) + impactorVel * 0.1f;
            _bodies.Spawn(Shard(), pos, v, Rand(0, 360), RandSign() * Rand(180f, 720f) / size,
                size, 1f, color, BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.Persistent, 4,
                shell: shell, kind: DerelictKind.Fragment);
        }

        /// <summary>
        /// Launches an impactor on a real orbit: orbital speed, flight path 20-45 degrees off the target's
        /// (an eccentric orbit crossing the ring), back-integrated under gravity so it reaches the aim point
        /// exactly at impact time. offset > 0 makes it a near miss.
        /// </summary>
        private int LaunchImpactor(Vector2 hit, Vector2 targetVel, float missOffset)
        {
            float speed = OrbitalMechanics.CircularSpeed(hit.magnitude) * Rand(0.95f, 1.02f);
            Vector2 baseDir = targetVel.sqrMagnitude > 1e-6f ? targetVel.normalized : OrbitalMechanics.CircularVelocity(hit).normalized;
            Vector2 dir = OrbitalMechanics.Rotate(baseDir, RandSign() * Rand(20f, 45f) * Mathf.Deg2Rad);
            Vector2 aim = hit + new Vector2(-dir.y, dir.x) * missOffset;
            PhysicsBodies.Backtrack(aim, dir * speed, ImpactDelay, out Vector2 start, out Vector2 startVel);
            return _bodies.Spawn(ProceduralSprites.Streak, start, startVel, OrbitalMechanics.AngleDeg(startVel), 0f, 1.3f,
                ImpactDelay + 5f, ImpactorColor, BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.AlignToVelocity, 8);
        }

        private Sprite Shard()
        {
            var shards = ProceduralSprites.Fragments;
            return shards[_rng.Next(shards.Length)];
        }

        private int FreeSlot()
        {
            for (int i = 0; i < MaxImpacts; i++)
                if (!_impacts[i].active) return i;
            return -1;
        }

        private float Rand(float min, float max) => min + (float)_rng.NextDouble() * (max - min);
        private float RandSign() => _rng.NextDouble() < 0.5 ? -1f : 1f;
    }
}
