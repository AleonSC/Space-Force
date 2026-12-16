using System;
using System.Collections.Generic;

namespace Orbital.Core
{
    /// <summary>Mutable per-shell state. Serialized by JsonUtility, so public fields only.</summary>
    [Serializable]
    public class ShellState
    {
        /// <summary>
        /// Untracked (small) debris in this shell, per inclination family. Fractional so drag and cleanup can
        /// remove partial amounts per tick. Tracked objects live in GameState.objects.
        /// </summary>
        public double[] untracked = Array.Empty<double>();

        public int totalLaunches;
        /// <summary>Launches destroyed by debris on the way up.</summary>
        public int launchFailures;
        public int totalCollisions;
        public int satellitesLost;
        public bool runaway;
        /// <summary>The critical-pressure warning has fired and not re-armed yet.</summary>
        public bool pressureWarned;
        /// <summary>Money earned from salvage bounties in this shell.</summary>
        public double salvageEarned;

        /// <summary>Sim time this shell first went runaway (-1 = never). Useful for stats and balance checks.</summary>
        public double firstRunawayTime = -1;

        // ---- Save version 1 (2D model), read only when migrating ----
        public double debris;
        public List<double> satelliteExpiry = new List<double>();
        public List<int> satelliteMods = new List<int>();

        public double UntrackedTotal
        {
            get
            {
                double sum = 0;
                for (int f = 0; f < untracked.Length; f++) sum += untracked[f];
                return sum;
            }
        }
    }
}
