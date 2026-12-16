using System;
using System.Collections.Generic;

namespace Orbital.Core
{
    /// <summary>Mutable per-shell state. Serialized by JsonUtility, so public fields only.</summary>
    [Serializable]
    public class ShellState
    {
        /// <summary>Debris pieces. Fractional so drag/cleanup can remove partial amounts per tick.</summary>
        public double debris;

        /// <summary>
        /// Expiry sim-time of every live satellite, ascending (lifespan only ever grows, so appends keep order).
        /// Count = number of satellites.
        /// </summary>
        public List<double> satelliteExpiry = new List<double>();
        /// <summary>Launch mods (<see cref="LaunchMod"/> bitmask) of each satellite, parallel to satelliteExpiry.</summary>
        public List<int> satelliteMods = new List<int>();

        public int totalLaunches;
        /// <summary>Launches destroyed by debris on the way up.</summary>
        public int launchFailures;
        public int totalCollisions;
        public int satellitesLost;
        public bool runaway;

        /// <summary>Sim time this shell first went runaway (-1 = never). Useful for stats and balance checks.</summary>
        public double firstRunawayTime = -1;

        public int SatelliteCount => satelliteExpiry.Count;
    }
}
