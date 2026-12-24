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
        /// <summary>Price of the rocket to this shell (lowest-delta-v plane). Every launch also pays a crowding fee.</summary>
        public double launchCost = 10;
        /// <summary>Objects in the shell that make the crowding fee as high as the price of the rocket (see
        /// <see cref="GameConfig.crowdingPower"/>).</summary>
        public double crowdingScale = 10;
        public double incomePerSatellite = 1;
        /// <summary>Money spent per manual Clean of this shell (cleanup missions are not free).</summary>
        public double cleanCost = 15;
        /// <summary>Base satellite lifespan in seconds.</summary>
        public double satelliteLifespan = 180;

        /// <summary>Income multiplier of each orbital plane (index = inclination family).</summary>
        public double[] planeIncome = { 1, 1, 1 };

        // ---- Geometry ----
        /// <summary>Operational orbit radius: satellites are placed here.</summary>
        public double ringRadius = 1.9;
        /// <summary>Satellites get altitudes this far apart around the ring (0 = all exactly on it).</summary>
        public double slotSpread = 0.04;
        /// <summary>Launches in the lowest plane turn onto the equator on arrival (geostationary).</summary>
        public bool equatorial;
        public double innerRadius = 1.15;
        public double outerRadius = 2.2;

        // ---- Debris ----
        /// <summary>Small untracked debris shed per launch (bolts, separation hardware), besides the tracked stages.</summary>
        public double launchDebris = 1;
        /// <summary>Average time (s) small debris stays up before drag brings it down; 0 = it stays forever.</summary>
        public double debrisDecayTime;
        /// <summary>Thickness of the layer around the ring that holds the band's debris; 0 = it fills the whole band.</summary>
        public double trafficThickness;

        // ---- Cleanup ships ----
        /// <summary>How far the laser of a Hunter Ship reaches (Upgrades add to it).</summary>
        public double hunterRange = 0.4;
        /// <summary>Cleanup ships fly this much above or below the ring. High up, everything keeps pace with the ring, so
        /// a ship on it would never meet anything new; this one drifts right round it.</summary>
        public double shipOffset;

        public double Thickness => outerRadius - innerRadius;

        /// <summary>Lowest and highest radius where the band's debris flies.</summary>
        public double DebrisInner => trafficThickness > 0 ? ringRadius - trafficThickness * 0.5 : innerRadius;
        public double DebrisOuter => trafficThickness > 0 ? ringRadius + trafficThickness * 0.5 : outerRadius;
        /// <summary>Volume the band's debris is spread over (sets how dense it is).</summary>
        public double DebrisVolume => 4.0 / 3.0 * Math.PI * (Math.Pow(DebrisOuter, 3) - Math.Pow(DebrisInner, 3));

        public double PlaneIncome(int family) => planeIncome != null && family < planeIncome.Length ? planeIncome[family] : 1;

        public ShellConfig Clone() => (ShellConfig)MemberwiseClone();
    }
}
