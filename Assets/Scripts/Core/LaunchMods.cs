using System;

namespace Orbital.Core
{
    /// <summary>
    /// Optional hardware fitted to every launch (manual and auto), chosen in the launch loadout.
    /// Each adds a fraction of the base launch cost. Stored as a bitmask on the state and per satellite.
    /// </summary>
    [Flags]
    public enum LaunchMod
    {
        None = 0,
        /// <summary>Whipple shielding: far fewer launch failures, and the satellite can survive debris hits.</summary>
        Shield = 1,
        /// <summary>The first stage flies back and lands instead of staying in orbit: less launch debris.</summary>
        ReusableBooster = 2,
        /// <summary>The upper stage burns back into the atmosphere after insertion: less launch debris.</summary>
        StageDisposal = 4,
        /// <summary>The satellite deorbits itself at end of life instead of becoming debris.</summary>
        DeorbitKit = 8,
        /// <summary>Several smallsats on one rocket: cheaper per satellite, but shorter-lived and a dispenser's worth of extra debris.</summary>
        Rideshare = 16
    }

    public static class LaunchMods
    {
        public const int Count = 5;
        public static LaunchMod At(int index) => (LaunchMod)(1 << index);
        public static bool Has(int mask, LaunchMod mod) => (mask & (int)mod) != 0;

        public static string Name(LaunchMod mod)
        {
            switch (mod)
            {
                case LaunchMod.Shield: return "Debris Shield";
                case LaunchMod.ReusableBooster: return "Reusable Booster";
                case LaunchMod.StageDisposal: return "Stage Disposal";
                case LaunchMod.DeorbitKit: return "Deorbit Kit";
                case LaunchMod.Rideshare: return "Rideshare";
                default: return mod.ToString();
            }
        }
    }
}
