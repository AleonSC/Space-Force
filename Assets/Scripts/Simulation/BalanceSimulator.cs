using System;
using System.Collections.Generic;
using System.Text;
using Orbital.Core;

namespace Orbital.Simulation
{
    /// <summary>Scripted player behaviours used to check the balance targets headlessly.</summary>
    public enum BalanceStrategy
    {
        /// <summary>Launches and buys launch/satellite upgrades only; never cleans or tracks.</summary>
        IgnoreCleanup,
        /// <summary>Same economy, but clicks Clean, buys cleanup/avoidance/deorbit early and avoids risky shells.</summary>
        CleanupEarly,
        /// <summary>Greedy player who launches flat out into hot bands for the premium, and sweeps a band only when
        /// its risk climbs past the middle of the hot zone.</summary>
        RideTheEdge
    }

    /// <summary>State of a run at one checkpoint.</summary>
    public struct BalanceSnapshot
    {
        public double time;
        public double money;
        public double totalEarned;
        public double incomePerSecond;
        public double sustainability;
        public double[] debris;
        public double[] risk;
        public int[] satellites;
        public int[] ships;
        public bool[] runaway;
        public double[] pressure;
        /// <summary>Crowding fee as a fraction of the rocket's price.</summary>
        public double[] crowdingFee;
    }

    public sealed class BalanceResult
    {
        public BalanceStrategy strategy;
        public List<BalanceSnapshot> snapshots = new List<BalanceSnapshot>();
        /// <summary>First time each shell went runaway (seconds), or -1.</summary>
        public double[] firstRunaway;
        public int[] satellitesLost;
        public int launches;
        public int cleans;
        public int upgradesBought;
        /// <summary>Collision warnings acted on.</summary>
        public int warningsHandled;
        /// <summary>Hunter Ships and Sweeper Ships launched by hand.</summary>
        public int shipsLaunched;
        /// <summary>The player is busy with a warning until then.</summary>
        public double busyUntil;
    }

    /// <summary>
    /// Runs <see cref="SimulationService"/> headlessly under a scripted strategy and records checkpoints.
    /// Shared by the Editor menu (Tools > Orbital > Run Balance Sim) and tests, so the numbers reported
    /// are produced by exactly the game's simulation code.
    /// The bot acts at most once per tick per action type, i.e. it plays like a fast, attentive human.
    /// </summary>
    public static class BalanceSimulator
    {
        public static readonly double[] DefaultCheckpoints = { 120, 300, 900, 1800 };

        public static BalanceResult Run(GameConfig config, BalanceStrategy strategy, double[] checkpoints, uint seed = 12345)
        {
            var state = GameState.CreateNew(config);
            state.rngState = seed == 0 ? 1u : seed;
            var sim = new SimulationService(config, state);
            sim.Events.Enabled = false;

            var result = new BalanceResult { strategy = strategy };
            double end = 0;
            foreach (var c in checkpoints) end = Math.Max(end, c);
            int next = 0;

            while (state.simTime < end - 1e-9)
            {
                Act(sim, strategy, result);
                sim.Tick();
                while (next < checkpoints.Length && state.simTime >= checkpoints[next] - 1e-6)
                {
                    result.snapshots.Add(Snapshot(sim));
                    next++;
                }
            }

            int n = state.shells.Length;
            result.firstRunaway = new double[n];
            result.satellitesLost = new int[n];
            for (int i = 0; i < n; i++)
            {
                result.firstRunaway[i] = state.shells[i].firstRunawayTime;
                result.satellitesLost[i] = state.shells[i].satellitesLost;
            }
            return result;
        }

        private static void Act(SimulationService sim, BalanceStrategy strategy, BalanceResult result)
        {
            var state = sim.State;
            var cfg = sim.Config;
            bool clean = strategy == BalanceStrategy.CleanupEarly;
            if (strategy != BalanceStrategy.IgnoreCleanup) React(sim, result);
            if (strategy == BalanceStrategy.RideTheEdge)
            {
                ActEdge(sim, result);
                return;
            }

            // 1. Clean strategy clicks Clean on the riskiest shell once risk is noticeable (and it can afford it).
            if (clean)
            {
                int worst = -1;
                double worstRisk = 0.01;
                for (int i = 0; i < sim.ShellCount; i++)
                {
                    double r = sim.GetRisk(i);
                    if (r > worstRisk) { worstRisk = r; worst = i; }
                }
                // Cleaning costs money now: only spend when it leaves a healthy buffer for launches.
                if (worst >= 0 && sim.State.money >= sim.GetCleanCost(worst) * 5 && sim.Clean(worst)) result.cleans++;
            }

            // 2. Target shell: best income per launch cost (clean strategy discounts risky shells).
            int target = 0;
            double bestRoi = double.MinValue;
            for (int i = 0; i < sim.ShellCount; i++)
            {
                double risk = sim.GetRisk(i);
                if (clean && risk > 0.25) continue;
                double roi = cfg.shells[i].incomePerSatellite / sim.GetLaunchCost(i);
                if (clean) roi *= 1 - risk;
                if (roi > bestRoi) { bestRoi = roi; target = i; }
            }
            sim.SelectShell(target);
            sim.SetAutoLaunchShell(target);

            // 3. Upgrades: clean strategy buys needed cleanup first; otherwise cheapest allowed affordable upgrade,
            //    but only if it costs no more than a few launches' worth (so the bot keeps launching).
            int pick = -1;
            if (clean)
            {
                double cheapest = double.MaxValue;
                for (int u = 0; u < cfg.upgrades.Length; u++)
                {
                    var def = cfg.upgrades[u];
                    if (!IsAutoCleanup(def.effect) || !sim.CanAffordUpgrade(u)) continue;
                    bool needed = false;
                    for (int i = 0; i < (def.effect == UpgradeEffect.GroundLaser ? SimulationService.LaserBand + 1 : sim.ShellCount); i++)
                        if ((sim.GetRisk(i) > 0.04 || sim.GetSatelliteCount(i) > 0 && sim.GetRisk(i) > 0.01)) needed = true;
                    double cost = sim.GetUpgradeCost(u);
                    if (needed && cost < cheapest) { cheapest = cost; pick = u; }
                }
            }
            if (pick < 0)
            {
                double maxRisk = 0;
                for (int i = 0; i < sim.ShellCount; i++) maxRisk = Math.Max(maxRisk, sim.GetRisk(i));
                double cheapest = double.MaxValue;
                for (int u = 0; u < cfg.upgrades.Length; u++)
                {
                    if (!Allowed(cfg.upgrades[u], clean, maxRisk) || !sim.CanAffordUpgrade(u)) continue;
                    double cost = sim.GetUpgradeCost(u);
                    if (cost < cheapest) { cheapest = cost; pick = u; }
                }
                if (pick >= 0 && sim.GetUpgradeCost(pick) > 6 * sim.GetLaunchCost(target)) pick = -1;
            }
            if (pick >= 0 && sim.BuyUpgrade(pick)) result.upgradesBought++;

            // 4. Manual launch whenever possible: a cleanup ship where one is needed, else a satellite.
            if (clean && LaunchShip(sim, result, true)) return;
            if (sim.Launch(target)) result.launches++;
        }

        /// <summary>Sends a Hunter Ship (or, with <paramref name="sweepers"/>, a Sweeper Ship) to the first band with more debris
        /// than its ships can keep up with, one at a time.</summary>
        private static bool LaunchShip(SimulationService sim, BalanceResult result, bool sweepers)
        {
            for (int i = 0; i < sim.ShellCount; i++)
            {
                if (sim.GetSatelliteCount(i) == 0 || sim.GetShipsInFlight(i) > 0) continue;
                Payload ship;
                if (sim.GetLargeDebris(i) >= LargePerHunter * (sim.GetShipCount(i, Payload.HunterShip) + 1) && sim.CanLaunch(i, Payload.HunterShip)) ship = Payload.HunterShip;
                else if (sweepers && sim.GetUntrackedDebris(i) >= SmallPerSweeper * (sim.GetShipCount(i, Payload.SweeperShip) + 1) && sim.CanLaunch(i, Payload.SweeperShip)) ship = Payload.SweeperShip;
                else continue;
                if (!sim.Launch(i, ship)) continue;
                result.shipsLaunched++;
                return true;
            }
            return false;
        }

        private const int LargePerHunter = 2, SmallPerSweeper = 20;

        /// <summary>Acts on a collision warning the way a person would: a few seconds after it comes, and one at a time. Pulls
        /// the debris down if that is cheap by now, else moves the satellite.</summary>
        private static void React(SimulationService sim, BalanceResult result)
        {
            if (sim.State.simTime < result.busyUntil) return;
            foreach (var w in sim.Warnings)
            {
                if (w.time - sim.State.simTime > sim.Config.warningTime - 4) continue;
                bool cheap = sim.GetPullDownCost(w.threat) * 5 <= sim.State.money;
                if (!(cheap && sim.PullDown(w.threat.id)) && !sim.Dodge(w.satellite.id)) continue;
                result.warningsHandled++;
                result.busyUntil = sim.State.simTime + 3;
                return;
            }
        }

        /// <summary>Edge rider: start sweeping above this risk, stop below EdgeLow.</summary>
        private const double EdgeHigh = 0.35, EdgeLow = 0.2;

        /// <summary>Edge rider: the dirty economy, plus held sweeps and cleanup purchases timed by the pressure meter.</summary>
        private static void ActEdge(SimulationService sim, BalanceResult result)
        {
            var cfg = sim.Config;
            // Best-ROI band that is not in runaway (an edge rider never launches into a cascade).
            int target = 0;
            double bestRoi = double.MinValue;
            for (int i = 0; i < sim.ShellCount; i++)
            {
                if (sim.State.shells[i].runaway) continue;
                double roi = cfg.shells[i].incomePerSatellite * (1 + sim.GetHotPremium(i)) / sim.GetLaunchCost(i);
                if (roi > bestRoi) { bestRoi = roi; target = i; }
            }

            // Sweep the riskiest band once it runs past the target heat, until it has cooled back into the hot zone.
            int hottest = 0;
            for (int i = 1; i < sim.ShellCount; i++)
                if (sim.GetRisk(i) > sim.GetRisk(hottest)) hottest = i;
            double p = sim.GetRisk(hottest);
            bool sweep = !sim.State.shells[hottest].runaway && sim.GetDebris(hottest) >= 1 &&
                         (p > EdgeHigh || sim.State.sweeping && sim.State.selectedShell == hottest && p > EdgeLow);
            sim.SetSweeping(sweep);
            sim.SelectShell(sweep ? hottest : target);
            sim.SetAutoLaunchShell(target);
            if (sweep) result.cleans++;

            // Upgrades: cheapest affordable, salvage and cleanup included once revealed, capped like the other bots.
            int pick = -1;
            double cheapest = double.MaxValue;
            for (int u = 0; u < cfg.upgrades.Length; u++)
            {
                // Sweeping small debris automatically would flatten the heat it farms, so it does that by hand. Hunter Ships
                // are worth it: large wrecks add more to the crowding fee than to the heat.
                var effect = cfg.upgrades[u].effect;
                if (!sim.IsUpgradeRevealed(u) || !sim.CanAffordUpgrade(u) || effect == UpgradeEffect.GroundLaser ||
                    effect == UpgradeEffect.SweeperShips || effect == UpgradeEffect.AsteroidIncome) continue;
                double cost = sim.GetUpgradeCost(u);
                if (cost < cheapest) { cheapest = cost; pick = u; }
            }
            if (pick >= 0 && sim.GetUpgradeCost(pick) > 6 * sim.GetLaunchCost(target)) pick = -1;
            if (pick >= 0 && sim.BuyUpgrade(pick)) result.upgradesBought++;

            if (sweep || LaunchShip(sim, result, false)) return;
            if (sim.Launch(target)) result.launches++;
        }

        private static bool IsAutoCleanup(UpgradeEffect effect) =>
            effect == UpgradeEffect.GroundLaser || effect == UpgradeEffect.HunterShips || effect == UpgradeEffect.SweeperShips;

        private static bool Allowed(UpgradeDefinition def, bool clean, double maxRisk)
        {
            if (def.effect == UpgradeEffect.AsteroidIncome) return false; // these players do not mine asteroids
            // The clean strategy buys debris-mitigation upgrades early, and avoidance/cleanup once risk is noticeable.
            if (clean) return maxRisk > 0.04 || (def.effect != UpgradeEffect.DodgeChance && def.category != UpgradeCategory.Cleanup);
            // The dirty strategy ignores anything that only helps orbital health.
            switch (def.effect)
            {
                case UpgradeEffect.GroundLaser:
                case UpgradeEffect.HunterShips:
                case UpgradeEffect.SweeperShips:
                case UpgradeEffect.CleanupEfficiency:
                case UpgradeEffect.ManualCleanPower:
                case UpgradeEffect.GunAccuracy:
                case UpgradeEffect.LaserWeapons:
                case UpgradeEffect.DodgeChance:
                case UpgradeEffect.DeorbitChance:
                case UpgradeEffect.LaunchDebrisReduction:
                case UpgradeEffect.SatelliteSize:
                    return false;
                default:
                    return true;
            }
        }

        private static BalanceSnapshot Snapshot(SimulationService sim)
        {
            int n = sim.ShellCount;
            var snap = new BalanceSnapshot
            {
                time = sim.State.simTime,
                money = sim.State.money,
                totalEarned = sim.State.totalEarned,
                incomePerSecond = sim.IncomePerSecond,
                sustainability = sim.SustainabilityMultiplier,
                debris = new double[n],
                risk = new double[n],
                satellites = new int[n],
                ships = new int[n],
                runaway = new bool[n],
                pressure = new double[n],
                crowdingFee = new double[n]
            };
            for (int i = 0; i < n; i++)
            {
                snap.debris[i] = sim.GetDebris(i);
                snap.risk[i] = sim.GetRisk(i);
                snap.satellites[i] = sim.GetSatelliteCount(i);
                snap.ships[i] = sim.GetShipCount(i);
                snap.runaway[i] = sim.State.shells[i].runaway;
                snap.pressure[i] = sim.GetPressure(i);
                snap.crowdingFee[i] = sim.GetCrowdingFee(i);
            }
            return snap;
        }

        /// <summary>Human-readable report for both strategies.</summary>
        public static string FormatReport(GameConfig config, BalanceResult[] results)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== Orbital balance sim ===");
            foreach (var r in results)
            {
                sb.Append("--- ").Append(r.strategy).Append(" (launches ").Append(r.launches)
                  .Append(", ships ").Append(r.shipsLaunched).Append(", upgrades ").Append(r.upgradesBought).Append(", cleans ").Append(r.cleans).AppendLine(") ---");
                foreach (var s in r.snapshots)
                {
                    sb.Append("t=").Append((s.time / 60).ToString("0.#")).Append("m  earned=").Append(NumberFormatter.Format(s.totalEarned))
                      .Append(" money=").Append(NumberFormatter.Format(s.money))
                      .Append(" income=").Append(NumberFormatter.Format(s.incomePerSecond)).Append("/s")
                      .Append(" sustain=x").Append(s.sustainability.ToString("0.00"));
                    for (int i = 0; i < s.debris.Length; i++)
                    {
                        sb.Append(" | ").Append(config.shells[i].name).Append(" sats=").Append(s.satellites[i]).Append(" ships=").Append(s.ships[i])
                          .Append(" debris=").Append(Math.Floor(s.debris[i]))
                          .Append(" risk=").Append((s.risk[i] * 100).ToString("0")).Append('%')
                          .Append(" pressure=").Append((s.pressure[i] * 100).ToString("0")).Append('%')
                          .Append(" crowding fee=x").Append(s.crowdingFee[i].ToString("0.0"));
                        if (s.runaway[i]) sb.Append(" RUNAWAY");
                    }
                    sb.AppendLine();
                }
                sb.Append("first runaway:");
                for (int i = 0; i < r.firstRunaway.Length; i++)
                    sb.Append(' ').Append(config.shells[i].name).Append('=')
                      .Append(r.firstRunaway[i] < 0 ? "never" : (r.firstRunaway[i] / 60).ToString("0.0") + "m")
                      .Append(" (lost ").Append(r.satellitesLost[i]).Append(" sats)");
                sb.AppendLine();
            }
            return sb.ToString();
        }
    }
}
