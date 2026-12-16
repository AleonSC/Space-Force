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
        public const int CurrentVersion = 1;

        public int version = CurrentVersion;
        public double money;
        public double totalEarned;
        /// <summary>Simulated seconds since the game started.</summary>
        public double simTime;
        /// <summary>Wall-clock time of the last save (Unix seconds, UTC). Used for offline progress.</summary>
        public long lastSaveUnixSeconds;

        public ShellState[] shells = Array.Empty<ShellState>();
        public List<UpgradeLevel> upgrades = new List<UpgradeLevel>();

        /// <summary>Target shell for manual and auto launches / manual clean.</summary>
        public int selectedShell;
        /// <summary>Launch loadout: <see cref="LaunchMod"/> bitmask fitted to every launch.</summary>
        public int launchMods;
        public double launchCooldown;
        public double cleanCooldown;
        public double autoLaunchTimer;

        /// <summary>Xorshift RNG state; stored so a loaded game continues deterministically.</summary>
        public uint rngState = 2463534242u;

        public static GameState CreateNew(GameConfig config)
        {
            var state = new GameState { money = config.startingMoney };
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
                if (shells[i].satelliteMods == null) shells[i].satelliteMods = new List<int>();
                var mods = shells[i].satelliteMods; // older saves: no mods
                while (mods.Count < shells[i].satelliteExpiry.Count) mods.Add(0);
                if (mods.Count > shells[i].satelliteExpiry.Count) mods.RemoveRange(shells[i].satelliteExpiry.Count, mods.Count - shells[i].satelliteExpiry.Count);
            }

            var old = upgrades ?? new List<UpgradeLevel>();
            var ordered = new List<UpgradeLevel>(config.upgrades.Length);
            foreach (var def in config.upgrades)
            {
                int level = 0;
                foreach (var u in old)
                    if (u != null && u.id == def.id) { level = Math.Min(Math.Max(0, u.level), def.maxLevel); break; }
                ordered.Add(new UpgradeLevel { id = def.id, level = level });
            }
            upgrades = ordered;

            if (selectedShell < 0 || selectedShell >= shells.Length) selectedShell = 0;
            if (rngState == 0) rngState = 2463534242u;
            if (double.IsNaN(money) || double.IsInfinity(money)) money = 0;
        }

        public int GetUpgradeLevel(int index) => upgrades[index].level;
    }
}
