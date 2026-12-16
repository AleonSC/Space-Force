using Orbital.Core;
using UnityEngine;
using BodyFlags = Orbital.View.PhysicsBodies.BodyFlags;

namespace Orbital.View
{
    /// <summary>
    /// Single consumer of the simulation's event stream for world visuals. Runs after the simulation ticks
    /// and before the views render, translating each event into a visual action:
    /// launches -> rockets, collisions -> impacts, dodges -> avoidance burns, expiry -> a dead satellite
    /// tumbling off its slot, clean deorbit -> a retro-burn and reentry, cleaning -> laser beams.
    /// </summary>
    [DefaultExecutionOrder(-50)]
    public sealed class VisualEventRouter : MonoBehaviour
    {
        private GameController _controller;
        private ShellView[] _shells;
        private LaunchView _launches;
        private CollisionView _collisions;
        private CleanupBeams _beams;
        private PhysicsBodies _bodies;
        private ParticleFx _fx;
        private long _cursor;
        private readonly System.Random _rng = new System.Random(29);

        public static VisualEventRouter Create(Transform parent, GameController controller, ShellView[] shells,
            LaunchView launches, CollisionView collisions, CleanupBeams beams, PhysicsBodies bodies, ParticleFx fx)
        {
            var go = new GameObject("VisualEventRouter");
            go.transform.SetParent(parent, false);
            var r = go.AddComponent<VisualEventRouter>();
            r._controller = controller;
            r._shells = shells;
            r._launches = launches;
            r._collisions = collisions;
            r._beams = beams;
            r._bodies = bodies;
            r._fx = fx;
            r._cursor = controller.Sim.Events.Head; // startup/offline events are not replayed visually
            return r;
        }

        private void Update()
        {
            var events = _controller.Sim.Events;
            _cursor = events.ClampCursor(_cursor);
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                switch (e.type)
                {
                    case SimEventType.Launch:
                    case SimEventType.AutoLaunch: _launches.Fire(e.shell); break;
                    case SimEventType.SatelliteDestroyed: _collisions.SatelliteDestroyed(e.shell); break;
                    case SimEventType.DebrisCollision: _collisions.DebrisCollision(e.shell); break;
                    case SimEventType.Dodge: _collisions.Dodge(e.shell); break;
                    case SimEventType.SatelliteExpired: Expire(e.shell); break;
                    case SimEventType.SatelliteDeorbited: Deorbit(e.shell); break;
                    case SimEventType.ManualClean: _beams.Volley(e.shell); break;
                }
            }
            LimitDerelicts();
        }

        /// <summary>
        /// Derelicts are a visible sample of the shell's real debris. Keep their number in line with it:
        /// at most one wreck per <see cref="DebrisPerDerelict"/> debris (and a hard cap), so cleaning a shell
        /// also clears its wrecks and a huge cascade does not exhaust the body pool.
        /// </summary>
        private void LimitDerelicts()
        {
            const int DebrisPerDerelict = 4, MaxPerShell = 25;
            for (int s = 0; s < _shells.Length; s++)
            {
                int limit = Mathf.Min(MaxPerShell, (int)(_controller.State.shells[s].debris / DebrisPerDerelict));
                int guard = 0;
                while (_bodies.CountDerelicts(s) > limit && guard++ < 4) _bodies.RetireOldestDerelict(s);
            }
        }

        /// <summary>End of life without deorbit tech: the dead satellite stays in orbit as a tumbling derelict.</summary>
        private void Expire(int shell)
        {
            if (!_shells[shell].DetachSatellite(_rng, out float phase, out float radius, out float omega)) return;
            float a = phase + omega * ShellView.Now;
            Vector2 pos = OrbitalMechanics.Polar(a, radius);
            Vector2 vel = OrbitalMechanics.Prograde(a) * (omega * radius) + OrbitalMechanics.Polar((float)_rng.NextDouble() * 6.283f, 0.03f);
            _bodies.Spawn(ProceduralSprites.Satellite, pos, vel, a * Mathf.Rad2Deg, ((float)_rng.NextDouble() - 0.5f) * 80f,
                0.8f, 1f, new Color(0.55f, 0.55f, 0.58f), BodyFlags.Gravity | BodyFlags.BurnsUp | BodyFlags.Persistent, 3,
                shell: shell, decay: _launches.DerelictDecay(shell));
        }

        /// <summary>Clean deorbit: a retrograde burn drops the periapsis into the atmosphere; it then burns up on reentry.</summary>
        private void Deorbit(int shell)
        {
            if (!_shells[shell].DetachSatellite(_rng, out float phase, out float radius, out float omega)) return;
            float a = phase + omega * ShellView.Now;
            Vector2 pos = OrbitalMechanics.Polar(a, radius);
            Vector2 prograde = OrbitalMechanics.Prograde(a);
            // Enough delta-v to put periapsis well inside the atmosphere from any shell.
            Vector2 vel = prograde * (omega * radius * 0.55f);
            _bodies.Spawn(ProceduralSprites.Satellite, pos, vel, a * Mathf.Rad2Deg, 25f, 0.8f, 40f, Color.white,
                BodyFlags.Gravity | BodyFlags.BurnsUp, 3);
            _fx.Smoke(pos, prograde * 0.3f, 0.06f, 0.9f, new Color(0.8f, 0.95f, 1f, 0.6f));
            _fx.Flash(pos, new Color(0.5f, 0.9f, 1f), 0.2f, 0.3f);
        }
    }
}
