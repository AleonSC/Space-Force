using UnityEngine;
using BodyFlags = Orbital.View.PhysicsBodies.BodyFlags;

namespace Orbital.View
{
    /// <summary>
    /// Plays the simulation's collisions as visible events. The sim resolves a collision instantly; the view
    /// replays it over ~half a second:
    ///  1. The victim keeps orbiting (a <see cref="ShellView"/> ghost for satellites, a debris piece otherwise).
    ///  2. An impactor streak arrives on a crossing trajectory, timed to meet the victim's predicted position.
    ///  3. Impact: flash, sparks, smoke, and metal fragments launched with the victim's orbital velocity plus
    ///     a random kick and some of the impactor's momentum. The fragments are physics bodies, so they spread
    ///     into new ellipses around the ring (a miniature Kessler cascade) before fading into the debris cloud.
    /// Dodges show the impactor missing while the satellite fires an avoidance burn.
    /// </summary>
    public sealed class CollisionView : MonoBehaviour
    {
        private const int MaxImpacts = 32;
        private const float ImpactDelay = 0.55f;
        private const float ImpactorSpeed = 2.4f;

        private enum Kind { Satellite, Debris, Dodge }

        private struct Impact
        {
            public bool active;
            public Kind kind;
            public int shell, ghost, slot;
            public float hitTime;
            public Vector2 hitPos, impactorVel;
            public bool burnFired;
        }

        private ShellView[] _shells;
        private PhysicsBodies _bodies;
        private ParticleFx _fx;
        private readonly Impact[] _impacts = new Impact[MaxImpacts];
        private readonly System.Random _rng = new System.Random(17);

        private static readonly Color SatFragmentA = new Color(0.95f, 0.78f, 0.35f);  // gold foil
        private static readonly Color SatFragmentB = new Color(0.45f, 0.55f, 0.9f);   // solar cells
        private static readonly Color SatFragmentC = new Color(0.85f, 0.86f, 0.9f);   // aluminium
        private static readonly Color DebrisFragment = new Color(0.75f, 0.45f, 0.4f);
        private static readonly Color ImpactorColor = new Color(1f, 0.55f, 0.3f);
        private static readonly Color DodgeColor = new Color(0.45f, 0.9f, 1f);

        public static CollisionView Create(Transform parent, ShellView[] shells, PhysicsBodies bodies, ParticleFx fx)
        {
            var go = new GameObject("Collisions");
            go.transform.SetParent(parent, false);
            var view = go.AddComponent<CollisionView>();
            view._shells = shells;
            view._bodies = bodies;
            view._fx = fx;
            return view;
        }

        // ------------------------------------------------------------------ entry points (event router)

        public void SatelliteDestroyed(int shell)
        {
            var view = _shells[shell];
            float now = ShellView.Now;
            if (!view.DetachSatellite(_rng, out float phase, out float radius, out float omega))
            {
                // Nothing drawn to hit (all satellites still riding rockets): explode somewhere on the ring.
                Vector2 p = OrbitalMechanics.Polar(Rand(0, Mathf.PI * 2), view.Radius);
                Explode(p, OrbitalMechanics.CircularVelocity(p), Vector2.zero, true);
                return;
            }

            int slot = FreeSlot();
            int ghost = slot >= 0 ? view.AddGhost(phase, radius, omega) : -1;
            if (ghost < 0)
            {
                // Too many simultaneous impacts (deep runaway): resolve immediately where the satellite is.
                Vector2 p = OrbitalMechanics.Polar(phase + omega * now, radius);
                Explode(p, OrbitalMechanics.CircularVelocity(p), Vector2.zero, true);
                return;
            }

            float hitTime = now + ImpactDelay;
            Vector2 hit = view.GhostPosition(ghost, hitTime);
            Vector2 vel = LaunchImpactor(hit, view.GhostVelocity(ghost, hitTime), 0f);
            _impacts[slot] = new Impact { active = true, kind = Kind.Satellite, shell = shell, ghost = ghost, hitTime = hitTime, hitPos = hit, impactorVel = vel };
        }

        public void DebrisCollision(int shell)
        {
            var view = _shells[shell];
            int slot = FreeSlot();
            if (slot < 0 || view.VisibleDebris == 0) return; // purely cosmetic: skip when saturated
            view.DebrisState(_rng.Next(view.VisibleDebris), out Vector2 pos, out Vector2 vel);
            Vector2 hit = pos + vel * ImpactDelay; // short-horizon linear prediction is accurate enough here
            Vector2 impactorVel = LaunchImpactor(hit, vel, 0f);
            _impacts[slot] = new Impact { active = true, kind = Kind.Debris, shell = shell, hitTime = ShellView.Now + ImpactDelay, hitPos = hit, impactorVel = impactorVel };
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
            Vector2 impactorVel = LaunchImpactor(hit, view.SlotVelocity(sat, hitTime), 0.09f);
            _impacts[slot] = new Impact { active = true, kind = Kind.Dodge, shell = shell, slot = sat, hitTime = hitTime, hitPos = hit, impactorVel = impactorVel };
        }

        // ------------------------------------------------------------------ animation

        private void Update()
        {
            float now = ShellView.Now;
            for (int i = 0; i < MaxImpacts; i++)
            {
                ref var im = ref _impacts[i];
                if (!im.active) continue;

                if (im.kind == Kind.Dodge)
                {
                    var view = _shells[im.shell];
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
                    if (now >= im.hitTime) im.active = false;
                    continue;
                }

                if (now < im.hitTime) continue;
                im.active = false;
                if (im.kind == Kind.Satellite)
                {
                    var view = _shells[im.shell];
                    Vector2 pos = view.GhostPosition(im.ghost, now);
                    Vector2 vel = view.GhostVelocity(im.ghost, now);
                    view.RemoveGhost(im.ghost);
                    Explode(pos, vel, im.impactorVel, true);
                }
                else
                {
                    Explode(im.hitPos, OrbitalMechanics.CircularVelocity(im.hitPos), im.impactorVel, false);
                }
            }
        }

        /// <summary>Spawns the incoming debris streak so it reaches hit at hitTime (offset > 0 = near miss).</summary>
        private Vector2 LaunchImpactor(Vector2 hit, Vector2 targetVel, float missOffset)
        {
            // Crossing trajectory: 50-130 degrees off the target's direction of motion (eccentric/retrograde debris).
            float angle = RandSign() * Rand(50f, 130f) * Mathf.Deg2Rad;
            Vector2 dir = OrbitalMechanics.Rotate(targetVel.sqrMagnitude > 1e-6f ? targetVel.normalized : Vector2.right, angle);
            Vector2 vel = dir * ImpactorSpeed;
            Vector2 aim = hit + new Vector2(-dir.y, dir.x) * missOffset;
            Vector2 start = aim - vel * ImpactDelay;
            float life = ImpactDelay + (missOffset > 0 ? 0.6f : 0.02f);
            _bodies.Spawn(ProceduralSprites.Streak, start, vel, OrbitalMechanics.AngleDeg(dir), 0f, 1.6f, life,
                ImpactorColor, missOffset > 0 ? BodyFlags.Fades : BodyFlags.None, 8);
            return vel;
        }

        private void Explode(Vector2 pos, Vector2 vel, Vector2 impactorVel, bool satellite)
        {
            if (satellite)
            {
                _fx.Flash(pos, new Color(1f, 0.85f, 0.55f), 0.85f, 0.45f);
                _fx.Flash(pos, Color.white, 0.3f, 0.15f);
                _fx.Sparks(pos, vel, 26, 1.1f, new Color(1f, 0.65f, 0.25f));
                _fx.SmokeBurst(pos, vel * 0.95f, 5, 0.1f, new Color(0.55f, 0.5f, 0.5f, 0.5f));
                SpawnFragments(pos, vel, impactorVel, 10, 0.45f, true);
            }
            else
            {
                _fx.Flash(pos, new Color(1f, 0.45f, 0.3f), 0.4f, 0.3f);
                _fx.Sparks(pos, vel, 10, 0.7f, new Color(1f, 0.5f, 0.3f));
                SpawnFragments(pos, vel, impactorVel, 4, 0.3f, false);
            }
        }

        private void SpawnFragments(Vector2 pos, Vector2 vel, Vector2 impactorVel, int count, float kick, bool satellite)
        {
            var shards = ProceduralSprites.Fragments;
            for (int i = 0; i < count; i++)
            {
                // Momentum: the victim's orbit + random breakup velocity + a share of the impactor's momentum.
                Vector2 v = vel + OrbitalMechanics.Polar(Rand(0, Mathf.PI * 2), kick * Rand(0.2f, 1f)) + impactorVel * 0.1f;
                Color c = satellite ? (i % 3 == 0 ? SatFragmentA : i % 3 == 1 ? SatFragmentB : SatFragmentC) : DebrisFragment;
                _bodies.Spawn(shards[_rng.Next(shards.Length)], pos, v, Rand(0, 360), RandSign() * Rand(180f, 720f),
                    Rand(0.7f, 1.4f), Rand(5f, 10f), c, BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.Fades, 4);
            }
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
