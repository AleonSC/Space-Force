using System;

namespace Orbital.Core
{
    /// <summary>
    /// Optional hardware fitted to every launch (manual and auto), chosen in the launch loadout.
    /// Each adds a fraction of the base launch cost. Stored as a bitmask on the state and per satellite.
    /// Satellite modules (<see cref="LaunchMods.Modules"/>) can also be fitted to a satellite already in orbit.
    /// </summary>
    [Flags]
    public enum LaunchMod
    {
        None = 0,
        /// <summary>Satellite module. Energy shield: survives most debris hits, but burns lifespan faster while it is
        /// on (<see cref="SpaceObject.shieldOff"/> switches it). Protects the rocket on the way up too.</summary>
        Shield = 1,
        /// <summary>The first stage flies back and lands instead of staying in orbit: less launch debris.</summary>
        ReusableBooster = 2,
        /// <summary>The upper stage burns back into the atmosphere after insertion: less launch debris.</summary>
        StageDisposal = 4,
        /// <summary>The satellite deorbits itself at end of life instead of becoming debris.</summary>
        DeorbitKit = 8,
        /// <summary>Several smallsats on one rocket: cheaper per satellite, but shorter-lived and a dispenser's worth of extra debris.</summary>
        Rideshare = 16,
        /// <summary>Satellite module. A second pair of solar wings: lifespan runs down slower.</summary>
        SolarPanels = 32,
        /// <summary>Satellite module. Efficient station-keeping engine: lifespan runs down slower.</summary>
        IonDrive = 64
    }

    public static class LaunchMods
    {
        public const int Count = 7;
        public static LaunchMod At(int index) => (LaunchMod)(1 << index);

        /// <summary>Hardware on the satellite itself, managed per satellite in the satellite tracker.</summary>
        public static readonly LaunchMod[] Modules = { LaunchMod.Shield, LaunchMod.SolarPanels, LaunchMod.IonDrive };
        /// <summary>The rest: how a launch is flown, chosen in the launch dock.</summary>
        public static readonly LaunchMod[] Mission = { LaunchMod.ReusableBooster, LaunchMod.StageDisposal, LaunchMod.DeorbitKit, LaunchMod.Rideshare };

        public static bool IsModule(LaunchMod mod) => Array.IndexOf(Modules, mod) >= 0;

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
                case LaunchMod.SolarPanels: return "Solar Panels";
                case LaunchMod.IonDrive: return "Ion Drive";
                default: return mod.ToString();
            }
        }
    }
}
