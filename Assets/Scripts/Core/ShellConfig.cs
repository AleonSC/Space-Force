using System;

namespace Orbital.Core
{
    /// <summary>
    /// One orbital shell (LEO, MEO, GEO): an altitude band of the 3D world plus its economy.
    /// Radii are in Earth radii. Everything inside [innerRadius, outerRadius) belongs to this shell.
    /// </summary>
    [Serializable]
    public class ShellConfig
    {
        public string name = "LEO";

        // ---- Economy ----
        /// <summary>Cost of the first launch into this shell (lowest-delta-v plane).</summary>
        public double launchCost = 10;
        /// <summary>Launch cost multiplier per satellite in (or on the way to) the shell ("slot pricing").</summary>
        public double launchCostGrowth = 1.05;
        public double incomePerSatellite = 1;
        /// <summary>Money spent per manual Clean of this shell (cleanup missions are not free).</summary>
        public double cleanCost = 15;
        /// <summary>Money spent per small debris piece removed by cleanup tech (auto cleanup stops when broke).</summary>
        public double autoCleanCostPerPiece = 1;
        /// <summary>Base satellite lifespan in seconds.</summary>
        public double satelliteLifespan = 180;

        // ---- Geometry ----
        /// <summary>Operational orbit radius: satellites are placed here.</summary>
        public double ringRadius = 1.9;
        public double innerRadius = 1.15;
        public double outerRadius = 2.2;

        // ---- Debris ----
        /// <summary>Small untracked debris shed per launch (bolts, separation hardware), besides the tracked stages.</summary>
        public double launchDebris = 1;

        public double Thickness => outerRadius - innerRadius;
        public double Volume => 4.0 / 3.0 * Math.PI * (outerRadius * outerRadius * outerRadius - innerRadius * innerRadius * innerRadius);

        public ShellConfig Clone() => (ShellConfig)MemberwiseClone();
    }
}
