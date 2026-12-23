using System;

namespace Orbital.Simulation
{
    /// <summary>
    /// Short-term goals between upgrades. Each milestone is a measurable target read from the simulation, so the UI
    /// can show progress towards the next one and celebrate it when reached. Cosmetic: no rewards, so the
    /// headless balance runs are unaffected. Reached ones are remembered in <c>GameState.milestones</c> (a bit each,
    /// at most 31 entries; append new ones at the end so saved bits keep their meaning).
    /// </summary>
    public static class Milestones
    {
        public readonly struct Entry
        {
            public readonly string title;
            /// <summary>Short goal text for the "next goal" strip.</summary>
            public readonly string goal;
            public readonly double target;
            public readonly Func<SimulationService, double> progress;
            /// <summary>Entries with the same group are shown one after another (the next goal is the first unreached one).</summary>
            public readonly int group;

            public Entry(int group, string title, string goal, double target, Func<SimulationService, double> progress)
            {
                this.group = group;
                this.title = title;
                this.goal = goal;
                this.target = target;
                this.progress = progress;
            }
        }

        private static double TotalSatellites(SimulationService sim)
        {
            int n = 0;
            for (int s = 0; s < sim.ShellCount; s++) n += sim.GetSatelliteCount(s);
            return n;
        }

        private static double Sats(SimulationService sim, int shell) => shell < sim.ShellCount ? sim.GetSatelliteCount(shell) : 0;

        /// <summary>Largest satellite count in a band whose risk is under 5%: a busy band kept clean.</summary>
        private static double CleanFleet(SimulationService sim)
        {
            int best = 0;
            for (int s = 0; s < sim.ShellCount; s++)
                if (sim.GetRisk(s) < 0.05 && !sim.State.shells[s].runaway) best = Math.Max(best, sim.GetSatelliteCount(s));
            return best;
        }

        /// <summary>Company size on the way to the Moon; it stays short of the target until the Moon is really open.</summary>
        private static double MoonProgress(SimulationService sim) =>
            sim.State.moonOpen ? 1e7 : Math.Min(0.99, sim.State.totalEarned / sim.Config.moonUnlockEarned) * 1e7;

        private static double MoonBuildings(SimulationService sim)
        {
            int n = 0;
            foreach (var b in sim.State.moonBase) if (b.level > 0) n++;
            return n;
        }

        public static readonly Entry[] All =
        {
            new Entry(0, "First satellite in orbit", "Put a satellite in orbit", 1, TotalSatellites),
            new Entry(0, "Constellation: 10 satellites", "Have 10 satellites in orbit", 10, TotalSatellites),
            new Entry(0, "Network: 25 satellites", "Have 25 satellites in orbit", 25, TotalSatellites),
            new Entry(0, "Mega-constellation: 50 satellites", "Have 50 satellites in orbit", 50, TotalSatellites),
            new Entry(0, "Orbital empire: 100 satellites", "Have 100 satellites in orbit", 100, TotalSatellites),
            new Entry(1, "Reached MEO", "Put a satellite in MEO", 1, s => Sats(s, 1)),
            new Entry(1, "Reached GEO", "Put a satellite in GEO", 1, s => Sats(s, 2)),
            new Entry(2, "First $1K earned", "Earn $1K in total", 1e3, s => s.State.totalEarned),
            new Entry(2, "$100K earned", "Earn $100K in total", 1e5, s => s.State.totalEarned),
            new Entry(2, "Millionaire: $1M earned", "Earn $1M in total", 1e6, s => s.State.totalEarned),
            new Entry(2, "$100M earned", "Earn $100M in total", 1e8, s => s.State.totalEarned),
            new Entry(3, "Asteroid wrangler", "Mine an asteroid [M]", 1, s => s.State.asteroidsRecovered),
            new Entry(3, "Asteroid miner: 5 mined", "Mine 5 asteroids", 5, s => s.State.asteroidsRecovered),
            new Entry(4, "Clean operator: 15 sats under 5% risk", "15 satellites in one band under 5% risk", 15, CleanFleet),
            new Entry(4, "Sustainable: 40 sats under 5% risk", "40 satellites in one band under 5% risk", 40, CleanFleet),
            new Entry(2, "Billionaire: $1B earned", "Earn $1B in total", 1e9, s => s.State.totalEarned),
            new Entry(5, "The Moon is within reach [B]", "Earn $10M, with a GEO satellite", 1e7, MoonProgress),
            new Entry(5, "Touchdown: first Moon building", "Land a building on the Moon [B]", 1, MoonBuildings),
            new Entry(5, "Moon base: three sites", "Build at three places on the Moon", 3, MoonBuildings),
        };

        public static bool IsReached(SimulationService sim, int i) => All[i].progress(sim) >= All[i].target;

        public static bool IsMarked(int mask, int i) => (mask & (1 << i)) != 0;

        /// <summary>
        /// The goal to show next: the first unmarked entry of the group that is closest to done (by progress
        /// fraction), so the strip always points at something reachable soon. -1 when all are done.
        /// </summary>
        public static int Next(SimulationService sim)
        {
            int mask = sim.State.milestones, best = -1;
            double bestFrac = -1;
            int seenGroups = 0;
            for (int i = 0; i < All.Length; i++)
            {
                int bit = 1 << All[i].group;
                if ((seenGroups & bit) != 0 || IsMarked(mask, i)) continue;
                seenGroups |= bit;
                double frac = Math.Min(1, All[i].progress(sim) / All[i].target);
                if (frac > bestFrac) { bestFrac = frac; best = i; }
            }
            return best;
        }
    }
}
