using System;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>
    /// The guns: the player's own, which sweep a band by hand, and the one on every Hunter Ship. A round destroys what it
    /// hits, large or small, and leaves nothing behind. But guns miss: Fire Control makes them hit more often, up to
    /// <see cref="GameConfig.maxGunAccuracy"/> and never always. A miss costs as much as a hit: money when sweeping, a
    /// reload for a Hunter Ship. Small debris is only counted, so there the misses are a share of the rounds; each shot at
    /// a large object is rolled.
    /// Laser Weapons replace all of them: lasers work the same way, but fire faster, almost always hit
    /// (<see cref="GameConfig.laserAccuracy"/>) and need no ammunition, so sweeping is free.
    /// </summary>
    public sealed partial class SimulationService
    {
        // The last large objects shot to pieces: they have left the state, but views still show the hit on them.
        private readonly SpaceObject[] _wrecks = new SpaceObject[16];
        private int _wreckCount;

        /// <summary>Chance that a shot hits.</summary>
        public double HitChance => Mods.hitChance;

        /// <summary>Lasers have replaced the player's guns and those of the Hunter Ships.</summary>
        public bool HasLasers => Mods.laserWeapons;

        /// <summary>Rounds per second a held Clean fires, hits and misses.</summary>
        public double GetSweepRounds() => Config.manualCleanAmount * Mods.manualCleanMultiplier / Config.manualCleanCooldown;

        /// <summary>A large object that a gun destroyed a moment ago (<see cref="SimEventType.GunHit"/>), as it was then.</summary>
        public bool TryGetWreck(int id, out SpaceObject wreck)
        {
            foreach (var o in _wrecks)
                if (o != null && o.id == id) { wreck = o; return true; }
            wreck = null;
            return false;
        }

        /// <summary>One shot at the large object at index <paramref name="i"/>. A hit destroys it and collects its bounty: it is
        /// marked dead, for the caller to remove. <paramref name="shipId"/> is the Hunter Ship that fires, 0 the player.</summary>
        private bool FireGun(int i, int shipId = 0)
        {
            var o = State.objects[i];
            Vec3d where = PlaceOf(i);
            bool hit = _rand() < HitChance;
            Push(hit ? SimEventType.GunHit : SimEventType.GunMiss, o.shell, 0, 0, (int)o.kind, o.id, shipId, where);
            if (!hit) return false;
            _wrecks[_wreckCount++ % _wrecks.Length] = o;
            MarkDead(i);
            PayBounty(o, where);
            return true;
        }

        /// <summary>The sweep's shot at a large object of the shell: one that is about to hit a satellite, or else any. True if
        /// it hit. Works between world steps, so what it destroys is taken out at once.</summary>
        private bool ShootLargeDebris(int shell)
        {
            int i = FindSweepTarget(shell);
            if (i < 0) return false;
            EnsureCapacity(State.objects.Count);
            if (!FireGun(i)) return false;
            Compact();
            RefreshCounts();
            if (!_pathsValid) return true;
            _fresh.Clear();
            Rescan(); // it no longer threatens anything
            return true;
        }

        private int FindSweepTarget(int shell)
        {
            var list = State.objects;
            foreach (var hit in _hits)
            {
                int i = hit.threat.shell == shell && CanPullDown(hit.threat) ? IndexOf(hit.threat.id) : -1;
                if (i >= 0) return i;
            }
            int n = list.Count, start = n > 0 ? (int)(_rand() * n) : 0;
            for (int k = 0; k < n; k++)
            {
                int i = (start + k) % n;
                if (list[i].shell == shell && CanPullDown(list[i])) return i;
            }
            return -1;
        }
    }
}
