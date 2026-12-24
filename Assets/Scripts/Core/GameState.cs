using System;
using System.Collections.Generic;

namespace Orbital.Core
{
    /// <summary>Level of one upgrade, keyed by id so config reordering does not break saves.</summary>
    [Serializable]
    public class UpgradeLevel
    {
        public string id;
        public int level;
    }

    /// <summary>
    /// Entire saveable game state. Plain C# (no UnityEngine types) so the simulation runs headlessly.
    /// The array order of <see cref="upgrades"/> and <see cref="shells"/> matches GameConfig after <see cref="Normalize"/>.
    /// </summary>
    [Serializable]
    public class GameState
    {
        public const int CurrentVersion = 5;

        public int version = CurrentVersion;
        public double money;
        public double totalEarned;
        /// <summary>Simulated seconds since the game started.</summary>
        public double simTime;
        /// <summary>Wall-clock time of the last save (Unix seconds, UTC). Used for offline progress.</summary>
        public long lastSaveUnixSeconds;

        public ShellState[] shells = Array.Empty<ShellState>();
        /// <summary>Every tracked object in orbit.</summary>
        public List<SpaceObject> objects = new List<SpaceObject>();
        /// <summary>Launches between lift-off and orbit insertion.</summary>
        public List<LaunchRecord> launches = new List<LaunchRecord>();
        /// <summary>Reusable core stages between separation and landing. They steer clear of traffic: no collisions.</summary>
        public List<HomeboundBooster> homebound = new List<HomeboundBooster>();
        /// <summary>Asteroids falling in, in orbit or flying off again.</summary>
        public List<Asteroid> asteroids = new List<Asteroid>();
        /// <summary>Countdown to the next asteroid arrival.</summary>
        public double asteroidTimer;
        public int nextId = 1;
        /// <summary>Inclination family for manual and auto launches.</summary>
        public int selectedFamily;
        public List<UpgradeLevel> upgrades = new List<UpgradeLevel>();

        /// <summary>The Moon can be flown to (see GameConfig.moonUnlockEarned).</summary>
        public bool moonOpen;
        /// <summary>Levels of the Moon base's buildings, in the order of GameConfig.moonBuildings.</summary>
        public List<UpgradeLevel> moonBase = new List<UpgradeLevel>();

        /// <summary>Target shell for manual launches / manual clean.</summary>
        public int selectedShell;
        /// <summary>Launch loadout: <see cref="LaunchMod"/> bitmask fitted to every launch.</summary>
        public int launchMods;
        /// <summary>What the player launches (the auto-launcher sends satellites, and replaces worn-out ships).</summary>
        public Payload selectedPayload;
        public double launchCooldown;
        public double cleanCooldown;
        public double autoLaunchTimer;
        /// <summary>Player switched the auto-launcher off (false by default, so older saves keep it running).</summary>
        public bool autoLaunchPaused;
        /// <summary>Target shell of the auto-launcher (-1 = none yet: older saves take the selected shell).</summary>
        public int autoLaunchShell = -1;
        /// <summary>When Collision Avoidance can move the next satellite.</summary>
        public double autoDodgeReadyAt;
        /// <summary>Debris has become a problem once: the Cleanup upgrades are shown.</summary>
        public bool cleanupRevealed;
        /// <summary>The player is holding Clean (sweeping the selected shell). Not saved.</summary>
        [NonSerialized] public bool sweeping;
        /// <summary>Sweep time towards the next tracked object pushed down, in units of manualCleanCooldown.</summary>
        public double sweepProgress;
        /// <summary>Milestones already celebrated (bit i = Milestones.All[i]). Cosmetic only.</summary>
        public int milestones;
        /// <summary>Asteroids mined so far (for milestones).</summary>
        public int asteroidsRecovered;

        /// <summary>Xorshift RNG state; stored so a loaded game continues deterministically.</summary>
        public uint rngState = 2463534242u;
        /// <summary>Separate stream for asteroid arrivals, so they do not shift the debris/collision rolls.</summary>
        public uint asteroidRngState = 88675123u;
        /// <summary>Separate stream for close-call alerts (display only), so they never shift the collision rolls.</summary>
        public uint alertRngState = 521288629u;

        public static GameState CreateNew(GameConfig config)
        {
            var state = new GameState { money = config.startingMoney, asteroidTimer = config.asteroidFirstArrival };
            state.Normalize(config);
            return state;
        }

        /// <summary>
        /// Makes the state match the config: correct shell count, one upgrade entry per config upgrade
        /// in config order (unknown ids dropped, missing ones added at level 0), no null lists.
        /// Call after loading or after the config changes.
        /// </summary>
        public void Normalize(GameConfig config)
        {
            if (shells == null || shells.Length != config.shells.Length)
            {
                var resized = new ShellState[config.shells.Length];
                for (int i = 0; i < resized.Length; i++)
                    resized[i] = shells != null && i < shells.Length && shells[i] != null ? shells[i] : new ShellState();
                shells = resized;
            }
            for (int i = 0; i < shells.Length; i++)
            {
                if (shells[i] == null) shells[i] = new ShellState();
                if (shells[i].satelliteExpiry == null) shells[i].satelliteExpiry = new List<double>();
                if (shells[i].untracked == null || shells[i].untracked.Length != config.FamilyCount)
                {
                    var resized = new double[config.FamilyCount];
                    if (shells[i].untracked != null)
                        for (int f = 0; f < resized.Length && f < shells[i].untracked.Length; f++) resized[f] = shells[i].untracked[f];
                    shells[i].untracked = resized;
                }
                if (shells[i].satelliteMods == null) shells[i].satelliteMods = new List<int>();
                var mods = shells[i].satelliteMods; // older saves: no mods
                while (mods.Count < shells[i].satelliteExpiry.Count) mods.Add(0);
                if (mods.Count > shells[i].satelliteExpiry.Count) mods.RemoveRange(shells[i].satelliteExpiry.Count, mods.Count - shells[i].satelliteExpiry.Count);
            }

            var old = upgrades ?? new List<UpgradeLevel>();
            var ordered = new List<UpgradeLevel>(config.upgrades.Length);
            foreach (var def in config.upgrades)
            {
                int level = Math.Min(WithRetired(old, def.id, SavedLevel(old, def.id)), def.maxLevel);
                ordered.Add(new UpgradeLevel { id = def.id, level = level });
            }
            upgrades = ordered;

            var built = moonBase ?? new List<UpgradeLevel>(); // older saves: nothing there
            moonBase = new List<UpgradeLevel>(config.moonBuildings.Length);
            foreach (var def in config.moonBuildings)
            {
                var had = built.Find(b => b != null && b.id == def.id);
                moonBase.Add(new UpgradeLevel { id = def.id, level = had == null ? 0 : Math.Max(0, Math.Min(def.maxLevel, had.level)) });
            }

            if (selectedShell < 0 || selectedShell >= shells.Length) selectedShell = 0;
            if (autoLaunchShell < 0 || autoLaunchShell >= shells.Length) autoLaunchShell = selectedShell;
            if (selectedFamily < 0 || selectedFamily >= config.FamilyCount) selectedFamily = 0;
            if (selectedPayload < 0 || (int)selectedPayload >= Payloads.Count) selectedPayload = Payload.Satellite;
            if (objects == null) objects = new List<SpaceObject>();
            if (launches == null) launches = new List<LaunchRecord>();
            if (asteroids == null) asteroids = new List<Asteroid>();
            asteroids.RemoveAll(a => a == null);
            objects.RemoveAll(o => o == null);
            launches.RemoveAll(l => l == null);
            if (homebound == null) homebound = new List<HomeboundBooster>(); // older saves
            homebound.RemoveAll(b => b == null || b.flight == null);
            if (nextId < 1) nextId = 1;
            if (rngState == 0) rngState = 2463534242u;
            if (asteroidRngState == 0) asteroidRngState = 88675123u;
            if (alertRngState == 0) alertRngState = 521288629u;
            if (double.IsNaN(money) || double.IsInfinity(money)) money = 0;
        }

        public int GetUpgradeLevel(int index) => upgrades[index].level;

        private static int SavedLevel(List<UpgradeLevel> saved, string id)
        {
            foreach (var u in saved)
                if (u != null && u.id == id) return Math.Max(0, u.level);
            return 0;
        }

        /// <summary>
        /// Level of upgrade <paramref name="id"/> after folding in the upgrades that were merged into it. A retired id
        /// is only in saves from before its merge (loading drops it), so this counts once.
        /// </summary>
        private static int WithRetired(List<UpgradeLevel> saved, string id, int level)
        {
            switch (id)
            {
                case "sat_lifespan": // Solar Arrays: lifespan +100% per level, twice a Long-Life Buses level
                    return level + 2 * SavedLevel(saved, "solar_arrays");
                case "sat_deorbit": // Drag Sails now come with the first level
                    return Math.Max(level, Math.Min(1, SavedLevel(saved, "deorbit_thrusters")));
                case "avoidance": // Radar Network: two levels cost about as much as one of the merged upgrade
                    return Math.Max(level, SavedLevel(saved, "radar") / 2);
                case "sweepers": // Debris Tugs, which did the same in MEO and GEO; the merged upgrade starts at their price
                    if (!saved.Exists(u => u != null && u.id == "tugs")) return level;
                    return Math.Max(level > 0 ? level + 2 : 0, SavedLevel(saved, "tugs"));
                case "laser": // Capture Nets used to clear small debris in LEO: three levels cost more than the first laser
                    bool before = saved.Exists(u => u != null && u.id == "radar");
                    return before && SavedLevel(saved, "nets") >= 3 ? Math.Max(level, 1) : level;
                default:
                    return level;
            }
        }
    }
}
