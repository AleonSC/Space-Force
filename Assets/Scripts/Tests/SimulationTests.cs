using System;
using NUnit.Framework;
using Orbital.Core;
using Orbital.Physics;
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
            if (_config != null) UnityEngine.Object.DestroyImmediate(_config);
        }

        private SimulationService NewSim(GameConfig config, Action<GameState> setup = null)
        {
            _config = config;
            var state = GameState.CreateNew(config);
            state.money = 1e12;
            setup?.Invoke(state);
            return new SimulationService(config, state);
        }

        private static int Count(SimulationService sim, ObjectKind kind)
        {
            int n = 0;
            foreach (var o in sim.State.objects) if (o.kind == kind) n++;
            return n;
        }

        private static SpaceObject Debris(int id, OrbitalElements orbit, double born = -100) => new SpaceObject
        {
            id = id, kind = ObjectKind.Fragment, orbit = orbit, mass = 100, radius = 0.004, ballistic = 0, born = born, size = 2
        };

        // ------------------------------------------------------------------ launches

        [Test]
        public void Launch_FliesAscentTransferAndInsertion_LeavingHardwareInOrbit()
        {
            var sim = NewSim(TestConfigs.Default());
            sim.SelectFamily(1);
            double money = sim.State.money, cost = sim.GetLaunchCost(0);
            Assert.IsTrue(sim.Launch(0));
            Assert.AreEqual(money - cost, sim.State.money, 1e-6);
            Assert.IsFalse(sim.Launch(0), "cooldown blocks an immediate second launch");
            Assert.AreEqual(1, sim.GetInFlightCount(0));
            Assert.AreEqual(0, sim.GetSatelliteCount(0), "the satellite only counts once it arrives");

            var plan = sim.State.launches[0];
            sim.Advance(_config.ascentTime + 0.2);
            Assert.AreEqual(1, Count(sim, ObjectKind.Rocket));
            Assert.AreEqual(1, Count(sim, ObjectKind.Booster), "first stage stays in orbit");
            sim.Advance(plan.fairingTime - sim.State.simTime + 0.2);
            Assert.AreEqual(2, Count(sim, ObjectKind.Fairing));
            sim.Advance(plan.arrivalTime - sim.State.simTime + 0.2);

            Assert.AreEqual(1, sim.GetSatelliteCount(0));
            Assert.AreEqual(0, sim.GetInFlightCount(0));
            Assert.AreEqual(1, Count(sim, ObjectKind.UpperStage));
            SpaceObject sat = null;
            foreach (var o in sim.State.objects) if (o.kind == ObjectKind.Satellite) sat = o;
            Assert.AreEqual(_config.shells[0].ringRadius, sat.orbit.a, 0.03, "inserted at the ring");
            Assert.Less(sat.orbit.e, 1e-6, "circular");
            Assert.AreEqual(_config.FamilyInclination(1), sat.orbit.i, 1e-6, "in the chosen plane");
        }

        [Test]
        public void LaunchMods_BoosterFliesHome_DisposalBurnsUpperStage_CostsAdd()
        {
            var sim = NewSim(TestConfigs.Default());
            double baseCost = sim.GetLaunchCost(0), baseDebris = sim.GetLaunchDebris(0);
            sim.ToggleLaunchMod(LaunchMod.ReusableBooster);
            sim.ToggleLaunchMod(LaunchMod.StageDisposal);
            Assert.AreEqual(baseCost * (1 + _config.reusableBoosterCost + _config.stageDisposalCost), sim.GetLaunchCost(0), 1e-9);
            Assert.AreEqual(baseDebris - 2, sim.GetLaunchDebris(0), 1e-9);
            sim.Launch(0);
            sim.Advance(20);
            Assert.AreEqual(1, sim.GetSatelliteCount(0));
            Assert.AreEqual(0, Count(sim, ObjectKind.Booster));
            Assert.AreEqual(0, Count(sim, ObjectKind.UpperStage));
        }

        [Test]
        public void PolarLaunches_CostMore_RocketEquation()
        {
            var sim = NewSim(TestConfigs.Default());
            Assert.AreEqual(1.0, sim.GetFamilyCostFactor(0, 0), 1e-12, "due east is the cheapest plane");
            Assert.Greater(sim.GetFamilyCostFactor(0, 2), sim.GetFamilyCostFactor(0, 1));
            double dv = sim.GetLaunchDeltaV(0, 2) - sim.GetLaunchDeltaV(0, 0);
            Assert.AreEqual(Math.Exp(dv / _config.exhaustVelocity), sim.GetFamilyCostFactor(0, 2), 1e-12);
        }

        // ------------------------------------------------------------------ untracked debris field

        [Test]
        public void DebrisCollisionRate_ScalesWithDensitySquared()
        {
            var sim = NewSim(TestConfigs.Default(), s => s.shells[0].untracked[0] = 200);
            double r1 = sim.GetCollisionRate(0);
            sim.State.shells[0].untracked[0] = 400;
            Assert.AreEqual(4.0, sim.GetCollisionRate(0) / r1, 1e-9);
            sim.State.shells[0].untracked[0] = 0;
            Assert.AreEqual(0, sim.GetCollisionRate(0));
        }

        [Test]
        public void DebrisInDifferentPlanes_CollidesFaster()
        {
            var same = NewSim(TestConfigs.Default(), s => s.shells[0].untracked[0] = 300);
            double sameRate = same.GetCollisionRate(0);
            var mixed = NewSim(TestConfigs.Default(), s => { s.shells[0].untracked[0] = 150; s.shells[0].untracked[2] = 150; });
            Assert.Greater(mixed.GetCollisionRate(0), sameRate * 1.5, "crossing planes means higher relative speed");
        }

        [Test]
        public void Drag_ClearsLeoDebris_HigherBandsNever()
        {
            var sim = NewSim(TestConfigs.Default(), s => { for (int i = 0; i < 3; i++) s.shells[i].untracked[0] = 10; });
            sim.Advance(240);
            Assert.Less(sim.GetUntrackedDebris(0), 6, "LEO is inside the atmosphere");
            Assert.AreEqual(10, sim.GetUntrackedDebris(1), 1e-9, "MEO is above it: debris stays (as in real life)");
            Assert.AreEqual(10, sim.GetUntrackedDebris(2), 1e-9, "so does GEO");
        }

        // ------------------------------------------------------------------ tracked objects

        [Test]
        public void Conjunction_TwoCrossingObjectsCollideAndBreakUp()
        {
            var cfg = TestConfigs.NoPrecession();
            var k = cfg.Physics;
            double r = 2.6, n = Math.Sqrt(k.mu / (r * r * r));
            var a = new OrbitalElements { a = r, e = 0, i = 0, raan = 0, argp = 0, m0 = -n * 1.0, epoch = 0 };
            var b = new OrbitalElements { a = r, e = 0, i = Math.PI / 2, raan = 0, argp = 0, m0 = -n * 1.0, epoch = 0 };
            a.UpdateRates(k); b.UpdateRates(k);
            var sim = NewSim(cfg, s => { s.objects.Add(Debris(1, a)); s.objects.Add(Debris(2, b)); s.nextId = 3; });
            Assert.AreEqual(2, sim.State.objects.Count);
            sim.Advance(1.5);
            Assert.IsFalse(sim.TryGetObject(1, out _), "both objects broke up where their orbits crossed");
            Assert.IsFalse(sim.TryGetObject(2, out _));
            Assert.Greater(sim.State.shells[1].totalCollisions, 0);
            Assert.Greater(sim.GetDebris(1), 0, "the breakup left debris");
        }

        [Test]
        public void Satellites_AreLostToDebrisFlux_ShieldsSave()
        {
            void Setup(GameState s, int mods)
            {
                s.shells[0].untracked[0] = 4000;
                s.shells[0].untracked[2] = 4000;
                for (int i = 0; i < 100; i++)
                {
                    var el = new OrbitalElements { a = 1.12, e = 0, i = 0.5, raan = i * 0.3, argp = 0, m0 = i, epoch = 0 };
                    s.objects.Add(new SpaceObject { id = i + 1, kind = ObjectKind.Satellite, orbit = el, shell = 0, mass = 500,
                        radius = 0.008, expiry = 1e9, born = -10, mods = mods });
                }
                s.nextId = 200;
            }
            var bare = NewSim(TestConfigs.Default(), s => Setup(s, 0));
            bare.Advance(20);
            int lostBare = 100 - bare.GetSatelliteCount(0);
            Assert.Greater(lostBare, 5, "dense debris destroys satellites");
            Assert.Greater(bare.GetRisk(0), 0.5);

            var cfg = TestConfigs.Default();
            cfg.shieldSatelliteSaveChance = 1;
            var shielded = NewSim(cfg, s => Setup(s, (int)LaunchMod.Shield));
            shielded.Advance(20);
            Assert.AreEqual(100, shielded.GetSatelliteCount(0), "perfect shields stop every small-debris hit");
        }

        [Test]
        public void LifespanUpgrades_RaiseRisk_ButNotTheIncomePenalty()
        {
            var cfg = TestConfigs.Default();
            var sim = NewSim(cfg, s => { s.shells[0].untracked[0] = 300; s.shells[0].untracked[2] = 300; });
            sim.Tick();
            double risk = sim.GetRisk(0), health = sim.GetHealth(0), mult = sim.SustainabilityMultiplier;
            Assert.Less(mult, 1, "debris costs income");

            int buses = cfg.FindUpgradeIndex("sat_lifespan");
            sim.State.upgrades[buses].level = cfg.upgrades[buses].maxLevel;
            sim.Mods.Recompute(cfg, sim.State);

            Assert.Greater(sim.GetRisk(0), risk, "a longer life means more exposure before end of life");
            Assert.AreEqual(health, sim.GetHealth(0), 1e-12, "health measures the orbit, not the bus lifespan");
            sim.Tick();
            Assert.AreEqual(mult, sim.SustainabilityMultiplier, 0.02, "lifespan upgrades do not cut income");
        }

        [Test]
        public void HeldClean_SweepsAtTheClickRate_AndCostsPerSecond()
        {
            var cfg = TestConfigs.Default();
            var sim = NewSim(cfg, s => { s.money = 10000; s.shells[1].untracked[0] = 200; }); // MEO: no drag to blur the count
            sim.SelectShell(1);
            sim.SetSweeping(true);
            sim.Advance(cfg.manualCleanCooldown * 2);
            sim.SetSweeping(false);
            Assert.AreEqual(200 - 2 * cfg.manualCleanAmount, sim.GetUntrackedDebris(1), 0.5, "two Cleans' worth of debris");
            Assert.AreEqual(10000 - 2 * cfg.shells[1].cleanCost, sim.State.money, 1e-6, "paid by the second");
            double left = sim.GetUntrackedDebris(1);
            sim.Advance(1);
            Assert.AreEqual(left, sim.GetUntrackedDebris(1), 1e-9, "released: sweeping stops");
        }

        [Test]
        public void CleanSeparation_CatchesFairings()
        {
            var cfg = TestConfigs.Default();
            int index = cfg.FindUpgradeIndex("reusable_boosters");
            var sim = NewSim(cfg, s => s.upgrades[index].level = cfg.upgrades[index].maxLevel);
            double keep = sim.Mods.launchDebrisMultiplier;
            Assert.Less(keep, 1);
            Assert.AreEqual(cfg.shells[0].launchDebris * keep + 2 * keep + 2, sim.GetLaunchDebris(0, 0), 1e-9);
            int fairings = 0, launches = 20;
            for (int k = 0; k < launches; k++)
            {
                sim.State.launchCooldown = 0;
                Assert.IsTrue(sim.Launch(0));
                var plan = sim.State.launches[sim.State.launches.Count - 1];
                sim.Advance(plan.fairingTime - sim.State.simTime + 0.15);
                foreach (var o in sim.State.objects) if (o.kind == ObjectKind.Fairing && o.born >= plan.t0) fairings++;
                sim.Advance(plan.arrivalTime - sim.State.simTime + 0.2);
            }
            Assert.Less(fairings, launches, "most fairing halves are caught");
        }

        [Test]
        public void CleanupUpgrades_AppearOnceDebrisIsAProblem()
        {
            var cfg = TestConfigs.Default();
            int nets = cfg.FindUpgradeIndex("nets"), radar = cfg.FindUpgradeIndex("radar");
            var sim = NewSim(cfg);
            Assert.IsFalse(sim.IsUpgradeRevealed(nets));
            Assert.IsTrue(sim.IsUpgradeRevealed(radar), "only the Cleanup tab hides");

            sim.State.objects.Add(new SpaceObject { id = 500, kind = ObjectKind.Satellite, shell = 0, mass = 500, radius = 0.003, expiry = 1e9, born = -10,
                orbit = new OrbitalElements { a = 1.12, e = 0, i = 0.5, raan = 0, argp = 0, m0 = 0, epoch = 0 } });
            sim.State.nextId = 501;
            sim.State.shells[0].untracked[0] = 3000;
            long cursor = sim.Events.Head;
            sim.Tick();
            Assert.IsTrue(sim.IsUpgradeRevealed(nets));
            Assert.AreEqual(1, CountEvents(sim, cursor, SimEventType.CleanupRevealed));
        }

        [Test]
        public void RetiredSolarArrays_FoldIntoHardenedBuses()
        {
            var cfg = TestConfigs.Default();
            _config = cfg;
            int buses = cfg.FindUpgradeIndex("sat_lifespan");
            var state = GameState.CreateNew(cfg);
            state.upgrades[buses].level = 1;
            state.upgrades.Add(new UpgradeLevel { id = "solar_arrays", level = 2 });
            state.Normalize(cfg);
            Assert.AreEqual(5, state.upgrades[buses].level, "each Solar Arrays level counts as two");
            Assert.AreEqual(-1, state.upgrades.FindIndex(u => u.id == "solar_arrays"));
        }

        [Test]
        public void DeadSatellite_HoldsOrbit_UnlessDeorbitThrusters_AndCleanupCollectsIt()
        {
            var cfg = TestConfigs.Default();
            int thrusters = System.Array.FindIndex(cfg.upgrades, u => u.effect == UpgradeEffect.DeorbitThrusters);
            SimulationService Make(bool owned) => NewSim(cfg, s =>
            {
                if (owned) s.upgrades[thrusters].level = 1;
                s.objects.Add(new SpaceObject { id = 1, kind = ObjectKind.Satellite, shell = 0, mass = 500, radius = 0.008,
                    orbit = new OrbitalElements { a = 1.12, i = 0.5 }, expiry = 1, born = -10 });
                s.nextId = 10;
            });

            var plain = Make(false);
            plain.Advance(1.2);
            Assert.IsTrue(plain.TryGetObject(1, out var dead));
            Assert.AreEqual(ObjectKind.DeadSatellite, dead.kind);
            double a0 = dead.orbit.a;
            plain.Advance(20);
            Assert.IsTrue(plain.TryGetObject(1, out dead));
            Assert.AreEqual(a0, dead.orbit.a, 1e-12, "no drag on a dead satellite without thrusters");
            Assert.IsTrue(plain.Clean(0), "cleanup can collect it");
            Assert.Less(dead.orbit.Periapsis, cfg.reentryRadius);
            plain.Advance(30);
            Assert.IsFalse(plain.TryGetObject(1, out _), "collected dead satellite reentered");

            var withThrusters = Make(true);
            withThrusters.Advance(1.2);
            Assert.IsTrue(withThrusters.TryGetObject(1, out var decaying));
            a0 = decaying.orbit.a;
            withThrusters.Advance(5);
            if (withThrusters.TryGetObject(1, out decaying)) Assert.Less(decaying.orbit.a, a0, "thrusters: it decays");
        }

        [Test]
        public void ExpiredSatellite_BecomesDebris_UnlessDeorbitKit()
        {
            void Setup(GameState s)
            {
                for (int i = 0; i < 2; i++)
                    s.objects.Add(new SpaceObject { id = i + 1, kind = ObjectKind.Satellite, shell = 0, mass = 500, radius = 0.008,
                        orbit = new OrbitalElements { a = 1.12, i = 0.5, m0 = i * 3 }, expiry = 1, born = -10,
                        mods = i == 0 ? (int)LaunchMod.DeorbitKit : 0 });
                s.nextId = 10;
            }
            var sim = NewSim(TestConfigs.Default(), Setup);
            sim.Advance(1.2);
            Assert.IsTrue(sim.TryGetObject(2, out var dead));
            Assert.AreEqual(ObjectKind.DeadSatellite, dead.kind);
            Assert.AreEqual(_config.expiredSatelliteDebris, sim.GetUntrackedDebris(0), 0.02, "only the dead bus without a kit sheds debris");
            Assert.IsTrue(sim.TryGetObject(1, out var kit));
            Assert.Less(kit.orbit.Periapsis, _config.reentryRadius, "kit fired a deorbit burn");
            sim.Advance(30);
            Assert.IsFalse(sim.TryGetObject(1, out _), "it reentered");
        }

        [Test]
        public void AutoLauncher_CanBeSwitchedOff()
        {
            var cfg = TestConfigs.Default();
            int index = System.Array.FindIndex(cfg.upgrades, u => u.effect == UpgradeEffect.AutoLauncher);
            var sim = NewSim(cfg, s => { s.upgrades[index].level = 1; s.autoLaunchTimer = 0.5; });
            Assert.IsTrue(sim.AutoLaunchActive);
            sim.SetAutoLaunch(false);
            sim.Advance(30);
            Assert.AreEqual(0, sim.State.shells[0].totalLaunches, "paused: no auto launches");
            sim.SetAutoLaunch(true);
            sim.Advance(1);
            Assert.AreEqual(1, sim.State.shells[0].totalLaunches, "resumes with the countdown it had");
        }

        [Test]
        public void NothingEverFliesInsideTheEarth()
        {
            // A busy game (launches to every band and plane, drag, breakups), sampled between ticks like the
            // renderer does: no tracked object may ever be inside the reentry radius, let alone the planet.
            var sim = NewSim(TestConfigs.Default());
            var k = sim.Physics;
            double lowest = double.MaxValue, lowestSat = double.MaxValue;
            for (int tick = 0; tick < 1500; tick++)
            {
                if (tick % 15 == 0)
                {
                    sim.SelectFamily(tick / 15 % 3);
                    sim.Launch(tick % 45 == 0 ? 1 : tick % 150 == 0 ? 2 : 0);
                }
                sim.Tick();
                for (int sub = 0; sub < 4; sub++)
                    foreach (var o in sim.State.objects)
                    {
                        double r = o.orbit.PositionAt(sim.State.simTime + sub * 0.025, k).Length;
                        lowest = Math.Min(lowest, r);
                        if (o.kind == ObjectKind.Satellite) lowestSat = Math.Min(lowestSat, r);
                    }
            }
            Assert.GreaterOrEqual(lowest, _config.reentryRadius - 1e-3, "objects burn up at the reentry radius, never below");
            Assert.Greater(lowestSat, _config.shells[0].innerRadius, "satellites stay in their band");
        }

        [Test]
        public void Version2Save_MovesOrbitsToRealScale()
        {
            var sim = NewSim(TestConfigs.Default(), s =>
            {
                s.version = 2;
                s.objects.Add(new SpaceObject { id = 1, kind = ObjectKind.Satellite, shell = 0, radius = 0.008,
                    orbit = new OrbitalElements { a = 1.9, i = 0.5 }, expiry = 1e9 });
                s.objects.Add(new SpaceObject { id = 2, kind = ObjectKind.Fragment, shell = 2, radius = 0.004,
                    orbit = new OrbitalElements { a = 3.5, e = 0.1, i = 1 } });
                s.nextId = 3;
            });
            Assert.AreEqual(GameState.CurrentVersion, sim.State.version);
            Assert.IsTrue(sim.TryGetObject(1, out var sat));
            Assert.AreEqual(_config.shells[0].ringRadius, sat.orbit.a, 1e-9, "old LEO ring -> new LEO ring");
            Assert.IsTrue(sim.TryGetObject(2, out var frag));
            Assert.AreEqual(_config.shells[2].ringRadius, frag.orbit.a, 1e-9, "old GEO ring -> real GEO");
            Assert.AreEqual(2, frag.shell);
        }

        [Test]
        public void Version1Save_IsMigrated()
        {
            var sim = NewSim(TestConfigs.Default(), s =>
            {
                s.version = 1;
                s.shells[0].debris = 30;
                for (int i = 0; i < 5; i++) s.shells[0].satelliteExpiry.Add(100 + i);
            });
            Assert.AreEqual(GameState.CurrentVersion, sim.State.version);
            Assert.AreEqual(5, sim.GetSatelliteCount(0));
            Assert.AreEqual(30, sim.GetUntrackedDebris(0), 1e-9);
        }

        // ------------------------------------------------------------------ misc

        [Test]
        public void OfflineProgress_IsCapped()
        {
            var sim = NewSim(TestConfigs.Default());
            sim.State.money = 0;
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

        // ------------------------------------------------------------------ asteroids and recovery

        /// <summary>An asteroid already in orbit: circular at radius r, inclination inc (degrees), staying a long time.</summary>
        private static Asteroid AddAsteroid(SimulationService sim, double r, double incDeg, double raan = 1.0)
        {
            var orbit = new OrbitalElements { a = r, e = 0, i = incDeg * Math.PI / 180, raan = raan, argp = 0, m0 = 0, epoch = sim.State.simTime };
            orbit.UpdateRates(sim.Physics);
            var a = new Asteroid
            {
                id = sim.State.nextId++, orbit = orbit, arrival = sim.State.simTime, departure = sim.State.simTime + 10000,
                reward = 1000, entryFactor = 1.6
            };
            sim.State.asteroids.Add(a);
            return a;
        }

        /// <summary>The player's search: for each parking coast, the best launch time in the next Earth turn.</summary>
        private static void BestPlan(SimulationService sim, Asteroid a, out double t0, out double coast, out double miss)
        {
            double inc = Math.Max(sim.MinRecoveryInclination, Math.Min(sim.MaxRecoveryInclination, a.orbit.i));
            double now = sim.State.simTime;
            t0 = now; coast = 0; miss = double.PositiveInfinity;
            for (int k = 0; k < 12; k++)
            {
                double c = sim.ParkingPeriod * k / 12;
                double t = sim.FindBestLaunchTime(a, inc, a.orbit.a, c, now, now + sim.Config.earthRotationPeriod, 0.5, out double m);
                if (m < miss) { miss = m; t0 = t; coast = c; }
            }
        }

        private static int CountEvents(SimulationService sim, long from, SimEventType type)
        {
            int n = 0;
            for (long c = from; c < sim.Events.Head; c++)
                if (sim.Events.Get(c).type == type) n++;
            return n;
        }

        [Test]
        public void Asteroids_FallIn_AreCaptured_AndLeave()
        {
            var config = TestConfigs.Default();
            config.asteroidStayMin = config.asteroidStayMax = 50;
            var sim = NewSim(config);
            long cursor = sim.Events.Head;
            sim.Advance(1);
            Assert.AreEqual(1, sim.State.asteroids.Count, "the first asteroid starts falling in at once");
            var a = sim.State.asteroids[0];
            Assert.AreEqual(sim.TickInterval + config.asteroidFallTime, a.arrival, 1e-6, "spawned on the first tick");
            Assert.IsFalse(a.InOrbitAt(sim.State.simTime));
            Assert.Greater(a.orbit.Periapsis, config.reentryRadius, "captured clear of reentry");
            Assert.Greater(a.reward, 0);

            sim.Advance(config.asteroidFallTime + 0.2);
            Assert.AreEqual(1, CountEvents(sim, cursor, SimEventType.AsteroidCaptured));
            Assert.IsTrue(a.InOrbitAt(sim.State.simTime));
            sim.Advance(a.departure - sim.State.simTime + 0.2);
            Assert.IsFalse(sim.TryGetAsteroid(a.id, out _), "gone after its stay");
            Assert.AreEqual(1, CountEvents(sim, cursor, SimEventType.AsteroidDeparted));
        }

        [Test]
        public void Recovery_FlyingThePredictedWindow_RecoversTheAsteroidAndPays()
        {
            var sim = NewSim(TestConfigs.Default(), s => { s.asteroidTimer = 1e9; s.shells[0].untracked[0] = 40; }); // no random arrivals
            var a = AddAsteroid(sim, 1.25, 40);
            BestPlan(sim, a, out double t0, out double coast, out double miss);
            Assert.LessOrEqual(miss, sim.CaptureRange(a), "a window exists with the planner's settings");

            double inc = a.orbit.i, cost = sim.GetRecoveryCost(a.orbit.a), money = sim.State.money;
            long cursor = sim.Events.Head;
            Assert.IsTrue(sim.LaunchRecovery(a.id, t0, inc, a.orbit.a, coast));
            Assert.AreEqual(money - cost, sim.State.money, 1e-6);
            Assert.IsFalse(sim.LaunchRecovery(a.id, t0, inc, a.orbit.a, coast), "one ship per asteroid");
            Assert.AreEqual(0, sim.GetInFlightCount(0), "recovery ships do not take satellite slots");

            var l = sim.State.launches[0];
            sim.Advance(sim.RecoveryEnd(l) - sim.State.simTime + 0.5);
            Assert.AreEqual(1, CountEvents(sim, cursor, SimEventType.AsteroidRecovered));
            Assert.IsFalse(sim.TryGetAsteroid(a.id, out _));
            Assert.AreEqual(0, sim.State.launches.Count);
            Assert.AreEqual(0, Count(sim, ObjectKind.Rocket), "the ship heads home with its catch");
            double payout = 0;
            int swept = 0;
            for (long c = cursor; c < sim.Events.Head; c++)
            {
                var e = sim.Events.Get(c);
                if (e.type == SimEventType.AsteroidRecovered) { payout = e.value; swept = e.flags; }
            }
            Assert.AreEqual(a.reward * sim.SustainabilityMultiplier, payout, 0.05 * a.reward, "pays the reward times the income multiplier");
            Assert.AreEqual(money - cost + payout, sim.State.money, 1e-3 * money + 1e-6 * money, "payout received (plus a little income)");
            Assert.GreaterOrEqual(swept, 1, "the catch sweeps debris from the asteroid's band");
        }

        [Test]
        public void Recovery_AMiss_DeorbitsTheShip_AndPaysNothing()
        {
            var sim = NewSim(TestConfigs.Default(), s => s.asteroidTimer = 1e9);
            var a = AddAsteroid(sim, 3.0, 40);
            double apogee = 1.5; // nowhere near the asteroid's orbit
            var plan = sim.PlanRecovery(a.id, sim.State.simTime, a.orbit.i, apogee, 0);
            Assert.Greater(sim.PredictMiss(plan, a, out _), sim.CaptureRange(a));

            long cursor = sim.Events.Head;
            Assert.IsTrue(sim.LaunchRecovery(a.id, sim.State.simTime, a.orbit.i, apogee, 0));
            var l = sim.State.launches[0];
            sim.Advance(sim.RecoveryEnd(l) - sim.State.simTime + 0.5);
            Assert.AreEqual(1, CountEvents(sim, cursor, SimEventType.RecoveryMissed));
            Assert.AreEqual(0, CountEvents(sim, cursor, SimEventType.AsteroidRecovered));
            Assert.IsTrue(sim.TryGetAsteroid(a.id, out _), "the asteroid is still there for another try");
            Assert.AreEqual(0, sim.State.launches.Count);
            Assert.AreEqual(0, Count(sim, ObjectKind.Rocket));
            sim.Advance(30);
            Assert.AreEqual(0, CountEvents(sim, cursor, SimEventType.LaunchLost));
            Assert.GreaterOrEqual(CountEvents(sim, cursor, SimEventType.Reentry), 1, "the ship burns up instead of staying as debris");
        }

        [Test]
        public void Recovery_Coast_MovesTheBurnRoundTheParkingOrbit()
        {
            var sim = NewSim(TestConfigs.Default(), s => s.asteroidTimer = 1e9);
            var a = AddAsteroid(sim, 4.0, 50);
            double quarter = sim.ParkingPeriod / 4;
            var direct = sim.PlanRecovery(a.id, 10, a.orbit.i, 4.0, 0);
            var coasted = sim.PlanRecovery(a.id, 10, a.orbit.i, 4.0, quarter);
            Assert.AreEqual(direct.ascentEnd + quarter, coasted.ascentEnd, 1e-9);
            Assert.AreEqual(direct.perigeeU + Math.PI / 2, coasted.perigeeU, 1e-9, "a quarter period = a quarter turn");
            Assert.AreEqual(direct.raan, coasted.raan, 1e-12, "same plane");
            var apo = sim.TransferOrbit(coasted);
            Assert.AreEqual(4.0, apo.Apoapsis, 1e-9);
        }

        // ------------------------------------------------------------------ balance regression

        [Test]
        public void BalanceTargets_AreMet()
        {
            _config = TestConfigs.Default();
            var dirty = BalanceSimulator.Run(_config, BalanceStrategy.IgnoreCleanup, BalanceSimulator.DefaultCheckpoints);
            var clean = BalanceSimulator.Run(_config, BalanceStrategy.CleanupEarly, BalanceSimulator.DefaultCheckpoints);
            var edge = BalanceSimulator.Run(_config, BalanceStrategy.RideTheEdge, BalanceSimulator.DefaultCheckpoints);
            string report = BalanceSimulator.FormatReport(_config, new[] { dirty, clean, edge }) + BalanceTargets.Evaluate(dirty, clean, edge);
            Assert.IsTrue(BalanceTargets.EarlyLaunchesRewarding(dirty), report);
            Assert.IsTrue(BalanceTargets.CrowdingVisibleAt5Min(dirty, clean), report);
            Assert.IsTrue(BalanceTargets.DirtyRunawayNear15Min(dirty), report);
            Assert.IsTrue(BalanceTargets.CleanAvoidsRunaway(clean), report);
            Assert.IsTrue(BalanceTargets.CleanOutEarnsLongTerm(dirty, clean), report);
            Assert.IsTrue(BalanceTargets.EdgeRidingViable(dirty, clean, edge), report);
        }

        // ------------------------------------------------------------------ pressure, premium, close calls, salvage, rideshare

        private static void AddSatellites(GameState s, int count, int shell = 0, double a = 1.12)
        {
            for (int i = 0; i < count; i++)
            {
                var el = new OrbitalElements { a = a, e = 0, i = 0.5, raan = i * 0.3, argp = 0, m0 = i, epoch = 0 };
                s.objects.Add(new SpaceObject { id = s.nextId++, kind = ObjectKind.Satellite, orbit = el, shell = shell, mass = 500,
                    radius = 0.0031, expiry = 1e9, born = -10 });
            }
        }

        [Test]
        public void Pressure_RisesWithDebris_AndCrossesOneExactlyAtRunaway()
        {
            var sim = NewSim(TestConfigs.Default(), s => s.shells[1].untracked[0] = 0);
            Assert.AreEqual(0, sim.GetPressure(1));
            double last = 0;
            bool crossed = false;
            for (int n = 50; n <= 20000; n = (int)(n * 1.5))
            {
                sim.State.shells[1].untracked[0] = n;
                sim.State.shells[1].untracked[2] = n;
                double p = sim.GetPressure(1);
                Assert.Greater(p, last, "more debris, more pressure");
                last = p;
                // The meter and the Kessler criterion agree: pressure > 1 exactly when the runaway test passes.
                double total = sim.GetDebris(1);
                bool runawayTest = total >= _config.runawayMinimumDebris &&
                                   sim.GetDebrisGrowthRate(1) > total * Math.Log(2) / _config.runawayDoublingTime;
                Assert.AreEqual(runawayTest, p > 1, "n = " + n);
                crossed |= p > 1;
            }
            Assert.IsTrue(crossed, "enough debris reaches the runaway line");
        }

        [Test]
        public void PressureWarning_FiresOncePerApproach()
        {
            var sim = NewSim(TestConfigs.Default());
            int Warnings()
            {
                int w = 0;
                for (long c = sim.Events.ClampCursor(0); c < sim.Events.Head; c++)
                    if (sim.Events.Get(c).type == SimEventType.PressureCritical) w++;
                return w;
            }
            // Find a MEO debris load just under the runaway line but over the warning (MEO has no drag to move it).
            double n = 100;
            while (true)
            {
                sim.State.shells[1].untracked[0] = n;
                double p = sim.GetPressure(1);
                if (p >= _config.pressureWarning && p < 1) break;
                n *= p < _config.pressureWarning ? 1.01 : 0.995;
            }
            sim.Tick();
            sim.Tick();
            Assert.AreEqual(1, Warnings(), "warns once, not every tick");
            sim.State.shells[1].untracked[0] = 1;
            sim.Tick();
            sim.State.shells[1].untracked[0] = n;
            sim.Tick();
            Assert.AreEqual(2, Warnings(), "re-armed after cooling off");
        }

        [Test]
        public void HotPremium_PaysForRisk_ButNotInRunaway()
        {
            var cfg = TestConfigs.Default();
            var sim = NewSim(cfg, s => AddSatellites(s, 10));
            sim.Tick();
            Assert.AreEqual(0, sim.GetHotPremium(0), "a clean band pays the base rate");
            double baseIncome = sim.GetShellIncome(0);

            sim.State.shells[0].untracked[0] = 100;
            sim.State.shells[0].untracked[2] = 100;
            sim.Tick(); // the flux updates on the tick
            Assert.IsFalse(sim.State.shells[0].runaway, "pressure " + sim.GetPressure(0));
            baseIncome = sim.GetSatelliteCount(0) * cfg.shells[0].incomePerSatellite;
            double risk = sim.GetRisk(0);
            Assert.Greater(risk, cfg.hotRiskStart);
            double premium = sim.GetHotPremium(0);
            Assert.Greater(premium, 0);
            Assert.LessOrEqual(premium, cfg.hotBandPremium);
            Assert.AreEqual(baseIncome * (1 + premium), sim.GetShellIncome(0), 1e-9);

            sim.State.shells[0].runaway = true;
            Assert.AreEqual(0, sim.GetHotPremium(0), "the premium dies with the band");
        }

        [Test]
        public void CloseCalls_AreFrequent_AndNeverChangeTheOutcome()
        {
            void Setup(GameState s)
            {
                s.shells[0].untracked[0] = 300;
                s.shells[0].untracked[2] = 300;
                AddSatellites(s, 40);
            }
            var shown = NewSim(TestConfigs.Default(), Setup);
            var silent = NewSim(TestConfigs.Default(), Setup);
            silent.Events.Enabled = false;
            int calls = 0, lost = 0;
            for (int t = 0; t < 300; t++)
            {
                long head = shown.Events.Head;
                shown.Tick();
                silent.Tick();
                for (long c = head; c < shown.Events.Head; c++)
                {
                    var type = shown.Events.Get(c).type;
                    if (type == SimEventType.CloseCall) calls++;
                    if (type == SimEventType.SatelliteDestroyed) lost++;
                }
            }
            Assert.Greater(calls, 3 * Math.Max(1, lost), "near misses outnumber hits");
            Assert.Greater(shown.GetCloseCallsPerMinute(0), 0);
            Assert.AreEqual(silent.State.rngState, shown.State.rngState, "close calls use their own random stream");
            Assert.AreEqual(silent.GetSatelliteCount(0), shown.GetSatelliteCount(0));
        }

        [Test]
        public void SalvageContracts_RefundCleanup_AndPayBounties()
        {
            var cfg = TestConfigs.Default();
            int salvage = cfg.FindUpgradeIndex("salvage");
            Assert.GreaterOrEqual(salvage, 0);
            var sim = NewSim(cfg, s =>
            {
                s.money = 10000;
                s.objects.Add(new SpaceObject { id = 1, kind = ObjectKind.DeadSatellite, shell = 1, mass = 500, radius = 0.008,
                    orbit = new OrbitalElements { a = 4.17, i = 0.5 }, born = -10 });
                s.nextId = 10;
                s.shells[1].untracked[0] = 100;
            });
            double fullCost = sim.GetCleanCost(1);
            sim.State.upgrades[salvage].level = 2;
            sim.Mods.Recompute(cfg, sim.State);
            Assert.AreEqual(fullCost * (1 - 2 * cfg.upgrades[salvage].valuePerLevel), sim.GetCleanCost(1), 1e-9, "refund cuts the cost");

            double baseBounty = 2 * cfg.salvageBountyFactor * cfg.shells[1].launchCost;
            Assert.AreEqual(baseBounty, sim.GetSalvageBounty(1), baseBounty, "base bounty, up to double in a hot band");
            double money = sim.State.money;
            Assert.IsTrue(sim.Clean(1));
            double earned = sim.State.shells[1].salvageEarned;
            Assert.GreaterOrEqual(earned, baseBounty - 1e-9, "the dead bus pays its bounty");
            Assert.AreEqual(money - sim.GetCleanCost(1) + earned, sim.State.money, 1e-6);
        }

        [Test]
        public void Rideshare_PutsSeveralShortLivedSatellitesUp_AndLeavesMoreDebris()
        {
            var cfg = TestConfigs.Default();
            var sim = NewSim(cfg);
            double baseCost = sim.GetLaunchCost(0), baseDebris = sim.GetLaunchDebris(0);
            sim.ToggleLaunchMod(LaunchMod.Rideshare);
            Assert.AreEqual(baseCost * (1 + cfg.rideshareCost), sim.GetLaunchCost(0), 1e-9);
            Assert.Less(sim.GetLaunchCost(0) / cfg.rideshareSatellites, baseCost, "cheaper per satellite");
            Assert.AreEqual(baseDebris + cfg.rideshareDebris, sim.GetLaunchDebris(0), 1e-9);

            Assert.IsTrue(sim.Launch(0));
            Assert.AreEqual(cfg.rideshareSatellites, sim.GetInFlightCount(0), "slot pricing counts every payload");
            sim.Advance(20);
            Assert.AreEqual(cfg.rideshareSatellites, sim.GetSatelliteCount(0));
            foreach (var o in sim.State.objects)
            {
                if (o.kind != ObjectKind.Satellite) continue;
                Assert.AreEqual(cfg.shells[0].ringRadius, o.orbit.a, 0.03);
                Assert.Less(o.orbit.e, 1e-6);
                Assert.AreEqual(o.born + cfg.shells[0].satelliteLifespan * cfg.rideshareLifespan, o.expiry, 1.0, "smallsats die young");
            }
        }

        // ------------------------------------------------------------------ satellite modules

        /// <summary>One MEO satellite (no drag, no debris) with the given modules.</summary>
        private static void OneSatellite(GameState s, int mods, double life = 100)
        {
            var el = new OrbitalElements { a = 4.17, e = 0, i = 0.5, raan = 0, argp = 0, m0 = 0, epoch = 0 };
            s.objects.Add(new SpaceObject { id = 1, kind = ObjectKind.Satellite, orbit = el, shell = 1, mass = 500,
                radius = 0.003, lifespan = life, expiry = life, born = -10, mods = mods });
            s.nextId = 100;
        }

        [Test]
        public void Shield_BurnsLifeFaster_SolarAndIonOffsetIt()
        {
            const int Shield = (int)LaunchMod.Shield, Solar = (int)LaunchMod.SolarPanels, Ion = (int)LaunchMod.IonDrive;
            double Lifetime(int mods)
            {
                var sim = NewSim(TestConfigs.Default(), s => OneSatellite(s, mods));
                double promised = sim.GetLifeLeft(sim.State.objects[0]);
                while (sim.GetSatelliteCount(1) > 0 && sim.State.simTime < 1000) sim.Tick();
                Assert.AreEqual(promised, sim.State.simTime, 0.3, "the life shown is the life it gets");
                return sim.State.simTime;
            }
            var cfg = TestConfigs.Default();
            double plain = Lifetime(0);
            Assert.AreEqual(100, plain, 0.3);
            Assert.AreEqual(100 / cfg.shieldDrain, Lifetime(Shield), 0.3);
            Assert.Greater(Lifetime(Solar), plain, "solar panels on their own extend life");
            Assert.Greater(Lifetime(Shield | Solar), Lifetime(Shield), "solar panels offset part of the shield");
            Assert.GreaterOrEqual(Lifetime(Shield | Solar | Ion), plain, "with the ion drive too, the shield is fully offset");
            UnityEngine.Object.DestroyImmediate(cfg);
        }

        [Test]
        public void UseModule_FitsForMoney_ThenSwitchesTheShieldForFree()
        {
            var sim = NewSim(TestConfigs.Default(), s => OneSatellite(s, 0));
            var sat = sim.State.objects[0];
            double cost = sim.GetModuleCost(sat, LaunchMod.Shield);
            Assert.Greater(cost, 0);

            sim.State.money = cost * 0.5;
            Assert.IsFalse(sim.UseModule(1, LaunchMod.Shield), "not enough money");
            Assert.AreEqual(0, sat.mods);

            sim.State.money = 1e6;
            Assert.IsTrue(sim.UseModule(1, LaunchMod.Shield));
            Assert.AreEqual(1e6 - cost, sim.State.money, 1e-6);
            Assert.IsTrue(sat.ShieldOn);
            Assert.AreEqual(_config.shieldDrain, sim.GetDrain(sat), 1e-12);

            Assert.IsTrue(sim.UseModule(1, LaunchMod.Shield), "off");
            Assert.IsFalse(sat.ShieldOn);
            Assert.AreEqual(1, sim.GetDrain(sat), 1e-12, "a shield that is off costs no life");
            Assert.IsTrue(sim.UseModule(1, LaunchMod.Shield), "on again");
            Assert.AreEqual(1e6 - cost, sim.State.money, 1e-6, "switching is free");

            Assert.IsTrue(sim.UseModule(1, LaunchMod.SolarPanels));
            double money = sim.State.money;
            Assert.IsFalse(sim.UseModule(1, LaunchMod.SolarPanels), "solar panels are fitted once");
            Assert.AreEqual(money, sim.State.money);
            Assert.IsFalse(sim.UseModule(1, LaunchMod.ReusableBooster), "not a satellite module");
            Assert.IsFalse(sim.UseModule(77, LaunchMod.Shield), "no such satellite");
        }

        [Test]
        public void ShieldSwitchedOff_StopsNothing()
        {
            var cfg = TestConfigs.Default();
            cfg.shieldSatelliteSaveChance = 1;
            var sim = NewSim(cfg, s =>
            {
                s.shells[0].untracked[0] = s.shells[0].untracked[2] = 4000;
                for (int i = 0; i < 100; i++)
                    s.objects.Add(new SpaceObject { id = i + 1, kind = ObjectKind.Satellite, shell = 0, mass = 500, radius = 0.008, expiry = 1e9, born = -10,
                        mods = (int)LaunchMod.Shield, shieldOff = i < 50,
                        orbit = new OrbitalElements { a = 1.12, e = 0, i = 0.5, raan = i * 0.3, argp = 0, m0 = i, epoch = 0 } });
                s.nextId = 200;
            });
            sim.Advance(20);
            int off = 0, on = 0;
            foreach (var o in sim.State.objects)
                if (o.kind == ObjectKind.Satellite) { if (o.shieldOff) off++; else on++; }
            Assert.AreEqual(50, on, "every shield that is on holds");
            Assert.Less(off, 50, "the others are lost to debris");
        }

        [Test]
        public void Fleet_FitsEverySatelliteInTheBand_AndSwitchesAllShields()
        {
            var sim = NewSim(TestConfigs.Default());
            sim.Launch(0);
            sim.Advance(10);
            sim.ToggleLaunchMod(LaunchMod.Rideshare);
            sim.Launch(0);
            sim.Advance(10);
            int sats = sim.GetSatelliteCount(0);
            Assert.AreEqual(1 + _config.rideshareSatellites, sats);

            double cost = sim.GetFleetModuleCost(0, LaunchMod.Shield, out int missing), sum = 0;
            foreach (var o in sim.State.objects) if (o.kind == ObjectKind.Satellite) sum += sim.GetModuleCost(o, LaunchMod.Shield);
            Assert.AreEqual(sats, missing);
            Assert.AreEqual(sum, cost, 1e-6, "the fleet price is the sum of the single prices");
            Assert.IsFalse(sim.FitFleet(1, LaunchMod.Shield), "nothing to fit in an empty band");

            double money = sim.State.money;
            Assert.IsTrue(sim.FitFleet(-1, LaunchMod.Shield));
            Assert.AreEqual(money - cost, sim.State.money, 1e-3);
            Assert.AreEqual(sats, sim.CountShields(-1, out int on));
            Assert.AreEqual(sats, on);
            sim.SetFleetShields(0, false);
            sim.CountShields(0, out on);
            Assert.AreEqual(0, on);
            Assert.IsFalse(sim.FitFleet(0, LaunchMod.Shield), "all fitted already");
        }

        [Test]
        public void NewLaunches_CarryTheChosenModules()
        {
            var sim = NewSim(TestConfigs.Default());
            double cost = sim.GetLaunchCost(0);
            sim.ToggleLaunchMod(LaunchMod.Shield);
            sim.ToggleLaunchMod(LaunchMod.SolarPanels);
            Assert.AreEqual(cost * (1 + _config.shieldCost + _config.solarPanelsCost), sim.GetLaunchCost(0), 1e-9);
            sim.Launch(0);
            sim.Advance(10);
            SpaceObject sat = null;
            foreach (var o in sim.State.objects) if (o.kind == ObjectKind.Satellite) sat = o;
            Assert.IsTrue(sat.ShieldOn);
            Assert.IsTrue(LaunchMods.Has(sat.mods, LaunchMod.SolarPanels));
            Assert.Greater(sim.GetLifeFraction(sat), 0.9);
            Assert.LessOrEqual(sim.GetLifeFraction(sat), 1);
        }
    }
}
