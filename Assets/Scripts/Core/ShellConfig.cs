using System;

namespace Orbital.Core
{
    /// <summary>Balance and display data for one orbital shell (LEO, MEO, GEO).</summary>
    [Serializable]
    public class ShellConfig
    {
        public string name = "LEO";

        // ---- Economy ----
        /// <summary>Cost of the first launch into this shell.</summary>
        public double launchCost = 10;
        /// <summary>Launch cost multiplier per satellite currently in the shell ("slot pricing").</summary>
        public double launchCostGrowth = 1.05;
        /// <summary>Money per second each satellite earns, before multipliers.</summary>
        public double incomePerSatellite = 1;
        /// <summary>Base satellite lifespan in seconds.</summary>
        public double satelliteLifespan = 180;

        // ---- Debris ----
        /// <summary>Debris pieces shed per launch (spent stages, fairings) before upgrades.</summary>
        public double launchDebris = 3;
        /// <summary>Debris count at which density = 1 (risk 100%).</summary>
        public double capacity = 400;
        /// <summary>Expected collisions per second at density 1. Actual rate = this * density^2.</summary>
        public double collisionRate = 1;
        /// <summary>Fraction of debris removed per second by atmospheric drag.</summary>
        public double dragDecayPerSecond = 0.003;

        // ---- View only ----
        /// <summary>Ring radius in world units.</summary>
        public float ringRadius = 2f;
        /// <summary>Seconds for a satellite to complete one visual orbit.</summary>
        public float visualOrbitPeriod = 12f;

        public ShellConfig Clone() => (ShellConfig)MemberwiseClone();
    }
}
