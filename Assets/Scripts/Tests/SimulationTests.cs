using NUnit.Framework;
using Orbital.Core;
using Orbital.Simulation;
using UnityEngine;

namespace Orbital.Tests
{
    public class SimulationTests
    {
        private GameConfig _config;

        [TearDown]
        public void TearDown()
        {
            if (_config != null) Object.DestroyImmediate(_config);
        }

        private SimulationService NewSim(GameConfig config, double debris)
        {
            _config = config;
            var state = GameState.CreateNew(config);
            state.shells[0].debris = debris;
            return new SimulationService(config, state);
        }

        // ------------------------------------------------------------------ launch failures

        private static int LaunchMany(SimulationService sim, int count)
        {
            sim.State.money = 1e300;
            for (int i = 0; i < count; i++)
            {
                sim.State.launchCooldown = 0;
                Assert.IsTrue(sim.Launch(0));
            }
            return sim.State.shells[0].launchFailures;
        }

        [Test]
        public void LaunchFailure_NeverInCleanOrbit()
        {
            var sim = NewSim(TestConfigs.StationaryShell(), 0);
            sim.Config.shells[0].launchDebris = 0;
            Assert.AreEqual(0, sim.GetLaunchFailureChance(0));
            Assert.AreEqual(0, LaunchMany(sim, 200));
            Assert.AreEqual(200, sim.State.shells[0].SatelliteCount);
        }

        [Test]
        public void LaunchFailure_ScalesWithRisk_AndAddsDebrisInsteadOfSatellite()
        {
            var config = TestConfigs.StationaryShell(capacity: 1000);
            config.launchFailureRiskScale = 0.6;
            config.launchFailureMax = 0.5;
            config.launchFailureDebris = 6;
            config.shells[0].launchDebris = 0;
            var sim = NewSim(config, 707); // density 0.707 -> risk 0.5 -> failure chance 0.3
            Assert.AreEqual(0.3, sim.GetLaunchFailureChance(0), 1e-3);

            const int launches = 2000;
            var shell = sim.State.shells[0];
            sim.State.money = 1e300;
            int failures = 0;
            for (int i = 0; i < launches; i++)
            {
                shell.debris = 707; // hold the risk constant
                sim.State.launchCooldown = 0;
                Assert.IsTrue(sim.Launch(0));
                if (shell.launchFailures > failures)
                {
                    failures = shell.launchFailures;
                    Assert.AreEqual(707 + 6.0, shell.debris, 1e-9, "a failure adds its wreckage as debris");
                }
                else Assert.AreEqual(707, shell.debris, 1e-9);
            }
            Assert.AreEqual(0.3, failures / (double)launches, 0.04, "observed failure rate matches the chance");
            Assert.AreEqual(launches - failures, shell.SatelliteCount, "failed launches deliver no satellite");

            sim.State.shells[0].debris = 5000; // risk clamps to 1 -> capped
            Assert.AreEqual(0.5, sim.GetLaunchFailureChance(0), 1e-9);
        }

        // ------------------------------------------------------------------ launch mods and physical strikes

        [Test]
        public void LaunchMods_AddCost_AndCutLaunchDebris()
        {
            var sim = NewSim(TestConfigs.StationaryShell(), 0);
            double cost = sim.GetLaunchCost(0), debris = sim.GetLaunchDebris(0);
            sim.ToggleLaunchMod(LaunchMod.ReusableBooster);
            sim.ToggleLaunchMod(LaunchMod.StageDisposal);
            var c = sim.Config;
            Assert.AreEqual(cost * (1 + c.reusableBoosterCost + c.stageDisposalCost), sim.GetLaunchCost(0), 1e-9);
            Assert.AreEqual(debris * c.reusableBoosterDebrisMultiplier * c.stageDisposalDebrisMultiplier, sim.GetLaunchDebris(0), 1e-9);
            sim.ToggleLaunchMod(LaunchMod.ReusableBooster);
            Assert.IsFalse(sim.HasLaunchMod(LaunchMod.ReusableBooster), "toggling twice removes the mod");
        }

        [Test]
        public void DeorbitKit_SatelliteLeavesNoDebrisAtEndOfLife()
        {
            var sim = NewSim(TestConfigs.StationaryShell(collisionRate: 0), 0);
            sim.Config.shells[0].launchDebris = 0;
            sim.Config.shells[0].satelliteLifespan = 5;
            sim.ToggleLaunchMod(LaunchMod.DeorbitKit);
            LaunchMany(sim, 3);
            sim.Advance(10);
            Assert.AreEqual(0, sim.State.shells[0].SatelliteCount);
            Assert.AreEqual(0, sim.State.shells[0].debris, 1e-9, "kit-equipped satellites deorbit cleanly");
        }

        [Test]
        public void PhysicalStrikes_ShieldSavesSome_UnshieldedAlwaysLost()
        {
            var sim = NewSim(TestConfigs.StationaryShell(), 0);
            sim.Config.shells[0].launchDebris = 0;
            LaunchMany(sim, 50);
            for (int i = 0; i < 50; i++) Assert.AreEqual(StrikeResult.Destroyed, sim.ReportSatelliteStrike(0));
            Assert.AreEqual(StrikeResult.None, sim.ReportSatelliteStrike(0), "no satellites left");
            Assert.AreEqual(50 * sim.Config.fragmentsPerSatelliteHit, sim.State.shells[0].debris, 1e-9);

            sim.State.shells[0].debris = 0; // no launch failures while stocking up
            sim.ToggleLaunchMod(LaunchMod.Shield);
            LaunchMany(sim, 2000);
            int saved = 0;
            for (int i = 0; i < 1000; i++)
                if (sim.ReportSatelliteStrike(0) == StrikeResult.Shielded) saved++;
            Assert.AreEqual(sim.Config.shieldSatelliteSaveChance, saved / 1000.0, 0.05);
            Assert.AreEqual(sim.State.shells[0].satelliteExpiry.Count, sim.State.shells[0].satelliteMods.Count);
        }

        [Test]
        public void PhysicalLaunchStrike_RemovesThatLaunchsSatellite_AndAddsWreckage()
        {
            var sim = NewSim(TestConfigs.StationaryShell(), 0);
            sim.Config.shells[0].launchDebris = 0;
            LaunchMany(sim, 1);
            sim.ToggleLaunchMod(LaunchMod.DeorbitKit);
            LaunchMany(sim, 1);
            Assert.AreEqual(StrikeResult.Destroyed, sim.ReportLaunchStrike(0, (int)LaunchMod.DeorbitKit));
            var shell = sim.State.shells[0];
            Assert.AreEqual(1, shell.SatelliteCount);
            Assert.AreEqual(0, shell.satelliteMods[0], "the satellite with the struck launch's loadout is the one removed");
            Assert.AreEqual(sim.Config.launchFailureDebris, shell.debris, 1e-9);
            Assert.AreEqual(1, shell.launchFailures);
        }

        // ------------------------------------------------------------------ collision probability

        [Test]
        public void CollisionRate_ScalesWithDensitySquared()
        {
            var sim = NewSim(TestConfigs.StationaryShell(capacity: 1000, collisionRate: 2), 250);
            double r1 = sim.GetCollisionRate(0);
            sim.State.shells[0].debris = 500;
            double r2 = sim.GetCollisionRate(0);
            sim.State.shells[0].debris = 1000;
            double r4 = sim.GetCollisionRate(0);

            Assert.AreEqual(2 * 0.25 * 0.25, r1, 1e-12, "rate = collisionRate * (debris/capacity)^2");
            Assert.AreEqual(4.0, r2 / r1, 1e-9, "doubling density quadruples the rate");
            Assert.AreEqual(16.0, r4 / r1, 1e-9);
            Assert.AreEqual(1.0, sim.GetRisk(0), 1e-12, "risk is density^2 clamped to 1");
        }

        [Test]
        public void CollisionRate_ZeroWithoutDebris()
        {
            var sim = NewSim(TestConfigs.StationaryShell(), 0);
            Assert.AreEqual(0, sim.GetCollisionRate(0));
            sim.Advance(60);
            Assert.AreEqual(0, sim.State.shells[0].totalCollisions);
        }

        [Test]
        public void ObservedCollisions_MatchDensitySquaredLaw()
        {
            // Empirical check through the tick loop: collision counts over a long run follow rate * density^2.
            const double seconds = 2000;
            var low = NewSim(TestConfigs.StationaryShell(capacity: 1000, collisionRate: 2), 200);
            low.Advance(seconds);
            int lowCount = low.State.shells[0].totalCollisions;
            Object.DestroyImmediate(_config);

            var high = NewSim(TestConfigs.StationaryShell(capacity: 1000, collisionRate: 2), 400);
            high.Advance(seconds);
            int highCount = high.State.shells[0].totalCollisions;

            double expectedLow = 2 * 0.2 * 0.2 * seconds;   // 160
            double expectedHigh = 2 * 0.4 * 0.4 * seconds;  // 640
            Assert.AreEqual(expectedLow, lowCount, expectedLow * 0.2);
            Assert.AreEqual(expectedHigh, highCount, expectedHigh * 0.12);
            Assert.AreEqual(4.0, (double)highCount / lowCount, 1.0);
        }

        [Test]
        public void SatelliteHit_DestroysSatelliteAndSpawnsFragments()
        {
            // Huge rate => many collision rolls this tick; the first to hit the satellite destroys it,
            // the rest are debris-debris hits that are net-zero in this config.
            var config = TestConfigs.StationaryShell(capacity: 10, collisionRate: 1e5);
            config.fragmentsPerSatelliteHit = 7;
            var sim = NewSim(config, 0.5); // < 2 debris, so only satellite hits are possible
            sim.State.shells[0].satelliteExpiry.Add(1e9);
            sim.Tick();
            Assert.AreEqual(0, sim.State.shells[0].SatelliteCount);
            Assert.AreEqual(7.5, sim.State.shells[0].debris, 1e-9);
            Assert.AreEqual(1, sim.State.shells[0].satellitesLost);
        }

        // ------------------------------------------------------------------ drag

        [Test]
        public void Drag_RemovesFractionPerSecond()
        {
            var config = TestConfigs.StationaryShell(capacity: 1e9, collisionRate: 0);
            config.shells[0].dragDecayPerSecond = 0.01;
            var sim = NewSim(config, 1000);
            sim.Advance(10);
            double dt = config.TickInterval;
            double expected = 1000 * System.Math.Pow(1 - 0.01 * dt, 10 / dt);
            Assert.AreEqual(expected, sim.State.shells[0].debris, 1e-6);
            Assert.AreEqual(1000 * System.Math.Exp(-0.1), sim.State.shells[0].debris, 0.5, "~exponential decay");
        }

        [Test]
        public void Drag_ZeroDecayKeepsDebris()
        {
            var config = TestConfigs.StationaryShell(capacity: 1e9, collisionRate: 0);
            config.shells[0].dragDecayPerSecond = 0; // GEO
            var sim = NewSim(config, 1234);
            sim.Advance(600);
            Assert.AreEqual(1234, sim.State.shells[0].debris, 1e-9);
        }

        [Test]
        public void DefaultShells_DragOrdering()
        {
            var config = ScriptableObject.CreateInstance<GameConfig>();
            _config = config;
            Assert.Greater(config.shells[0].dragDecayPerSecond, config.shells[1].dragDecayPerSecond, "LEO decays faster than MEO");
            Assert.Greater(config.shells[1].dragDecayPerSecond, 0, "MEO decays very slowly");
            Assert.AreEqual(0, config.shells[2].dragDecayPerSecond, "GEO has no drag");
        }

        // ------------------------------------------------------------------ economy / commands

        [Test]
        public void Launch_CostsMoney_AddsSatelliteAndDebris_StartsCooldown()
        {
            _config = ScriptableObject.CreateInstance<GameConfig>();
            var state = GameState.CreateNew(_config);
            state.money = 1000;
            var sim = new SimulationService(_config, state);
            double cost = sim.GetLaunchCost(0);

            Assert.IsTrue(sim.Launch(0));
            Assert.AreEqual(1000 - cost, state.money, 1e-9);
            Assert.AreEqual(1, state.shells[0].SatelliteCount);
            Assert.AreEqual(_config.shells[0].launchDebris, state.shells[0].debris, 1e-9);
            Assert.IsFalse(sim.Launch(0), "cooldown blocks an immediate second launch");
        }

        [Test]
        public void OfflineProgress_IsCapped()
        {
            _config = ScriptableObject.CreateInstance<GameConfig>();
            var sim = new SimulationService(_config, GameState.CreateNew(_config));
            double applied = sim.SimulateOffline(10 * 3600);
            Assert.AreEqual(_config.offlineCapSeconds, applied, 1e-9);
            Assert.AreEqual(_config.offlineCapSeconds, sim.State.simTime, 0.2);
        }

        [Test]
        public void NumberFormatter_Suffixes()
        {
            Assert.AreEqual("950", NumberFormatter.Format(950));
            Assert.AreEqual("1.2K", NumberFormatter.Format(1234));
            Assert.AreEqual("3.4M", NumberFormatter.Format(3.45e6));
            Assert.AreEqual("5.6B", NumberFormatter.Format(5.6e9));
            Assert.AreEqual("123K", NumberFormatter.Format(123456));
        }

        // ------------------------------------------------------------------ balance regression

        [Test]
        public void BalanceTargets_AreMet()
        {
            _config = ScriptableObject.CreateInstance<GameConfig>();
            var dirty = BalanceSimulator.Run(_config, BalanceStrategy.IgnoreCleanup, BalanceSimulator.DefaultCheckpoints);
            var clean = BalanceSimulator.Run(_config, BalanceStrategy.CleanupEarly, BalanceSimulator.DefaultCheckpoints);
            string report = BalanceSimulator.FormatReport(_config, new[] { dirty, clean }) + BalanceTargets.Evaluate(dirty, clean);
            Assert.IsTrue(BalanceTargets.EarlyLaunchesRewarding(dirty), report);
            Assert.IsTrue(BalanceTargets.CrowdingVisibleAt5Min(dirty, clean), report);
            Assert.IsTrue(BalanceTargets.DirtyRunawayNear15Min(dirty), report);
            Assert.IsTrue(BalanceTargets.CleanAvoidsRunaway(clean), report);
            Assert.IsTrue(BalanceTargets.CleanOutEarnsLongTerm(dirty, clean), report);
        }
    }
}
