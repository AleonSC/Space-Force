using System;
using System.Collections.Generic;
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

        /// <summary>Guns that never miss, for tests about something else.</summary>
        private static GameConfig SureShot(GameConfig config)
        {
            config.gunAccuracy = config.maxGunAccuracy = 1;
            return config;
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
        public void CrowdingFee_CountsWhatIsUpThere_OnTopOfAFixedRocketPrice()
        {
            double ring = TestConfigs.Default().shells[0].ringRadius;
            OrbitalElements At(int i) => new OrbitalElements { a = ring, i = 0.9, raan = i * 0.4, m0 = i };
            SimulationService Band(int satellites, int wrecks) => NewSim(TestConfigs.Default(), s =>
            {
                AddSatellites(s, satellites, 0, ring);
                for (int i = 0; i < wrecks; i++) s.objects.Add(Debris(s.nextId++, At(i)));
            });

            var empty = Band(0, 0);
            double rocket = empty.GetRocketPrice(0), meo = empty.GetLaunchCost(1);
            Assert.AreEqual(rocket, empty.GetLaunchCost(0), 1e-9, "no fee in an empty band");
            Assert.AreEqual(0, empty.GetCrowdingFee(0), 1e-12);

            var busy = Band(20, 0);
            Assert.AreEqual(rocket, busy.GetRocketPrice(0), 1e-9, "the rocket always costs the same");
            Assert.AreEqual(rocket * (1 + busy.GetCrowdingFee(0)), busy.GetLaunchCost(0), 1e-9);
            Assert.AreEqual(meo, busy.GetLaunchCost(1), 1e-9, "other bands are not affected");
            Assert.AreEqual(busy.GetLaunchCost(0), Band(12, 8).GetLaunchCost(0), 1e-9, "wrecks count as much as satellites");
            double last = 0;
            for (int n = 0; n <= 100; n += 5)
            {
                double cost = Band(n, 0).GetLaunchCost(0);
                Assert.Greater(cost, last, "it climbs all the way");
                last = cost;
            }

            // Satellites on their way count from the moment they are paid for.
            Assert.IsTrue(busy.Launch(0));
            Assert.AreEqual(21, busy.GetCrowd(0), 0.2);

            // Small debris counts a little: this much is worth ten satellites.
            var dusty = NewSim(TestConfigs.Default(), s => { AddSatellites(s, 10, 0, ring); s.shells[0].untracked[0] = 200; });
            Assert.AreEqual(Band(20, 0).GetLaunchCost(0), dusty.GetLaunchCost(0), 1e-9);

            // Debris already on its way down does not count.
            var falling = NewSim(TestConfigs.Default(), s =>
                s.objects.Add(Debris(s.nextId++, new OrbitalElements { a = (ring + 1) / 2, e = (ring - 1) / (ring + 1), i = 0.9, m0 = Math.PI })));
            Assert.AreEqual(1, falling.GetTrackedDebris(0));
            Assert.AreEqual(0, falling.GetCrowd(0));
        }

        [Test]
        public void CrowdingFee_IsNotLoweredByACrash_ButIsByCleaningUp()
        {
            for (int shell = 0; shell < 3; shell++)
            {
                // Knock out satellites one at a time; drag is off so that only the crashes and the cleanup move the fee.
                var cfg = TestConfigs.Default();
                foreach (var c in cfg.shells) c.debrisDecayTime = 0;
                double ring = cfg.shells[shell].ringRadius;
                int s0 = shell;
                var sim = NewSim(cfg, s => { AddSatellites(s, 60, s0, ring); s.shells[s0].untracked[2] = 3000; });
                double before = sim.GetLaunchCost(shell);
                for (int t = 0; t < 20000 && sim.State.shells[shell].satellitesLost < 20; t++) sim.Tick();
                Assert.GreaterOrEqual(sim.State.shells[shell].satellitesLost, 20, "some were lost, shell " + shell);
                Assert.GreaterOrEqual(sim.GetLaunchCost(shell), before, "the wreckage keeps launches expensive, shell " + shell);

                double dirty = sim.GetLaunchCost(shell);
                sim.State.cleanCooldown = 0;
                Assert.IsTrue(sim.Clean(shell));
                Assert.Less(sim.GetLaunchCost(shell), dirty, "cleaning up makes them cheaper, shell " + shell);
            }
        }

        [Test]
        public void Satellite_KnockedOutByASlowHit_StaysUpAsADeadOne()
        {
            // In GEO everything moves slowly: a small piece disables a satellite but cannot shatter it.
            var cfg = TestConfigs.Default();
            double ring = cfg.shells[2].ringRadius;
            var sim = NewSim(cfg, s => { AddSatellites(s, 40, 2, ring); s.shells[2].untracked[0] = 3000; });
            for (int t = 0; t < 20000 && sim.State.shells[2].satellitesLost == 0; t++) sim.Tick();
            Assert.AreEqual(1, sim.State.shells[2].satellitesLost);
            Assert.AreEqual(39, sim.GetSatelliteCount(2));
            Assert.AreEqual(1, Count(sim, ObjectKind.DeadSatellite));
            Assert.AreEqual(1, sim.GetLargeDebris(2));
        }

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
            Assert.AreEqual(_config.FamilyInclination(0, 1), sat.orbit.i, 1e-6, "in the chosen plane");
        }

        [Test]
        public void Climb_LeavesThePad_AndGlidesOntoTheOrbit()
        {
            var sim = NewSim(TestConfigs.Default());
            var k = sim.Physics;
            for (int shell = 0; shell < _config.shells.Length; shell++)
                for (int family = 0; family < 3; family++)
                {
                    string which = "shell " + shell + ", plane " + family;
                    var l = sim.PlanLaunch(shell, family, 17.3 + 40 * family);
                    double cutOff = l.ascentEnd - l.coast;
                    Assert.AreEqual(_config.ascentTime, cutOff - l.t0, 1e-9);
                    sim.AscentAt(l, l.t0, out Vec3d p, out Vec3d nose);
                    Assert.Less((p - sim.SitePosition(l.t0)).Length, 1e-9, "starts on the pad, " + which);
                    Assert.AreEqual(1, Vec3d.Dot(nose, p.Normalized), 1e-9, "pointing up, " + which);

                    // No jump in place or speed where the engine stops: a tiny step before it continues the orbit.
                    const double h = 1e-4;
                    sim.ParkingOrbit(l).StateAt(cutOff, k, out Vec3d orbit, out Vec3d speed);
                    sim.AscentAt(l, cutOff, out p, out nose);
                    Assert.Less((p - orbit).Length, 1e-9, "ends on the parking orbit, " + which);
                    sim.AscentAt(l, cutOff - h, out Vec3d before, out _);
                    Assert.Less(((p - before) / h - speed).Length, 2e-3 * speed.Length, "at its speed, " + which);
                    Assert.Greater(Vec3d.Dot(nose, speed.Normalized), 0.999, "along it, " + which);

                    // In between it is always moving on, never jumping.
                    double last = 0;
                    before = sim.SitePosition(l.t0);
                    for (double t = l.t0 + 0.02; t < cutOff; t += 0.02)
                    {
                        double time = sim.GetClimbTime(l, t);
                        Assert.Greater(time, last);
                        last = time;
                        sim.AscentAt(l, t, out p, out _);
                        Assert.Less((p - before).Length, 0.02 * speed.Length * 1.05, "at " + time + " s, " + which);
                        before = p;
                    }
                    Assert.IsFalse(sim.TryGetSideBoosters(l, l.t0 + 1, out _, out _, out _), "side boosters still on");
                    Assert.IsTrue(sim.TryGetSideBoosters(l, cutOff, out _, out _, out _), "side boosters falling");
                    Assert.IsFalse(sim.TryGetSideBoosters(l, cutOff + 1, out _, out _, out _), "side boosters down");
                }
        }

        [Test]
        public void Rocket_NeverStopsOrSkips_AsItEntersOrbit()
        {
            // Frame by frame, as the views draw it: the climb until the rocket is a tracked object, then its orbit.
            const double frame = 1.0 / 60;
            _config = TestConfigs.Default();
            for (int shell = 0; shell < _config.shells.Length; shell++)
            {
                UnityEngine.Object.DestroyImmediate(_config);
                var cfg = TestConfigs.Default();
                var sim = NewSim(cfg, s => s.money = 1e9);
                Assert.IsTrue(sim.Launch(shell));
                var l = sim.State.launches[0];
                sim.Advance(l.ascentEnd - sim.State.simTime - 0.5);
                double part = 0, last = 0;
                Vec3d before = default;
                bool orbiting = false;
                for (int i = 0; i < 60; i++)
                {
                    for (part += frame; part >= sim.TickInterval; part -= sim.TickInterval) sim.Tick();
                    double t = sim.State.simTime + part;
                    Vec3d p;
                    if (l.phase == 0) sim.AscentAt(l, t, out p, out _);
                    else
                    {
                        Assert.IsTrue(sim.TryGetObject(l.rocketId, out var rocket));
                        p = rocket.orbit.PositionAt(t, sim.Physics);
                        orbiting = true;
                    }
                    double step = (p - before).Length;
                    // The burn for the highest band adds a third to the speed.
                    if (i > 1) Assert.That(step / last, Is.InRange(0.95, 1.4), "shell " + shell + ", " + (t - l.ascentEnd) + " s after the burn");
                    before = p;
                    last = step;
                }
                Assert.IsTrue(orbiting);
            }
        }

        [Test]
        public void ReusableBooster_FliesHomeToThePad()
        {
            _config = TestConfigs.Default();
            int bands = _config.shells.Length;
            for (int shell = 0; shell < bands; shell++)
                for (int family = 0; family < 3; family++)
                {
                    string which = "shell " + shell + ", plane " + family;
                    UnityEngine.Object.DestroyImmediate(_config);
                    var cfg = TestConfigs.Default();
                    var sim = NewSim(cfg, s => { s.money = 1e9; s.launchMods = (int)LaunchMod.ReusableBooster; s.selectedFamily = family; });
                    Assert.IsTrue(sim.Launch(shell), which);
                    var l = sim.State.launches[0];
                    sim.Advance(l.ascentEnd - sim.State.simTime + 0.15);
                    Assert.AreEqual(0, Count(sim, ObjectKind.Booster), which);
                    Assert.AreEqual(1, sim.State.homebound.Count, which);
                    var b = sim.State.homebound[0];

                    // It leaves the rocket where the rocket is, without a jump in speed.
                    sim.ParkingOrbit(l).StateAt(l.ascentEnd, sim.Physics, out Vec3d p, out Vec3d v);
                    sim.BoosterAt(b.flight, l.ascentEnd, out Vec3d q, out Vec3d u, out _, out _);
                    Assert.Less((p - q).Length, 1e-6, "starts at the rocket, " + which);
                    Assert.Less((v * sim.Physics.kmPerSecondPerUnit - u).Length, 1e-3, "at its speed, " + which);
                    // Moves on smoothly all the way.
                    for (double t = l.ascentEnd; t < b.landTime; t += 0.05)
                    {
                        sim.BoosterAt(b.flight, t, out q, out _, out _, out _);
                        Assert.Less((q - p).Length, 0.05 * v.Length * 1.05, "at " + t + ", " + which);
                        p = q;
                    }
                    sim.BoosterAt(b.flight, b.landTime, out q, out _, out _, out _);
                    Assert.Less((q - sim.SitePosition(b.landTime)).Length, 1e-6, "lands on the pad, " + which);

                    sim.Advance(b.landTime - sim.State.simTime - 0.2);
                    Assert.AreEqual(1, sim.State.homebound.Count, which);
                    long before = sim.Events.Head;
                    sim.Advance(0.4);
                    Assert.AreEqual(0, sim.State.homebound.Count, which);
                    Assert.AreEqual(1, CountEvents(sim, before, SimEventType.BoosterLanded), which);
                }
        }

        [Test]
        public void Climb_CostsWhatTheLaunchPriceAssumes()
        {
            var sim = NewSim(TestConfigs.Default());
            for (int family = 0; family < 3; family++)
            {
                var l = sim.PlanLaunch(0, family, 0);
                double assumed = OrbitMath.AscentDeltaV(Math.Sqrt(sim.Physics.mu / _config.parkingRadius), l.inclination, _config.LaunchLatitude,
                    _config.ascentLosses, sim.Physics) * sim.Physics.kmPerSecondPerUnit;
                Assert.AreEqual(assumed, sim.GetClimb(l).DeltaV, 0.05, "km/s, plane " + family);
            }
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
        public void Launch_PreviewAndFlightAgree_AndNothingJumps()
        {
            // Every band and plane: the satellite goes exactly where the preview said, and no burn moves anything.
            var sim = NewSim(TestConfigs.Default(), s => s.asteroidTimer = 1e9);
            var k = sim.Physics;
            for (int shell = 0; shell < 3; shell++)
            for (int family = 0; family < 3; family++)
            {
                sim.State.launchCooldown = 0;
                sim.SelectFamily(family);
                var plan = sim.PlanLaunch(shell, family, sim.State.simTime);
                Assert.IsTrue(sim.Launch(shell));
                var l = sim.State.launches[0];
                Assert.AreEqual(plan.arrivalTime, l.arrivalTime, 1e-9);
                Assert.Less((sim.ParkingOrbit(l).PositionAt(l.ascentEnd, k) - sim.TransferOrbit(l).PositionAt(l.ascentEnd, k)).Length, 1e-9, "transfer burn");
                var final = sim.InsertionOrbit(plan, out double trim);
                Assert.Less((final.PositionAt(l.arrivalTime, k) - sim.TransferOrbit(l).PositionAt(l.arrivalTime, k)).Length, 1e-9, "insertion burn");
                sim.Advance(l.arrivalTime - sim.State.simTime + 0.15);
                Assert.AreEqual(0, sim.State.launches.Count);
                SpaceObject sat = null;
                foreach (var o in sim.State.objects) if (o.kind == ObjectKind.Satellite) sat = o;
                double t = sim.State.simTime;
                Assert.Less((final.PositionAt(t, k) - sat.orbit.PositionAt(t, k)).Length, 1e-9, "flew to where the preview showed");
                Assert.AreEqual(_config.FamilyInclination(shell, family), sat.orbit.i, 1e-6);
            }
        }

        [Test]
        public void GeostationarySatellites_HoverOverTheirSlots()
        {
            var sim = NewSim(TestConfigs.Default(), s => s.asteroidTimer = 1e9);
            var k = sim.Physics;
            for (int i = 0; i < 4; i++)
            {
                sim.State.launchCooldown = 0;
                Assert.IsTrue(sim.Launch(2));
                sim.Advance(20);
            }
            sim.Advance(2.5 * _config.earthRotationPeriod);
            double Longitude(SpaceObject o, double t)
            {
                Vec3d p = o.orbit.PositionAt(t, k);
                return Math.Atan2(p.y, p.x) - k.EarthRotationRate * t;
            }
            int sats = 0;
            double first = 0;
            foreach (var o in sim.State.objects)
            {
                if (o.kind != ObjectKind.Satellite) continue;
                double t = sim.State.simTime, lon = Longitude(o, t);
                Assert.Less(o.orbit.e, 1e-6);
                Assert.Less(o.orbit.i, 1e-6, "over the equator");
                Assert.AreEqual(0, Kepler.Wrap(Longitude(o, t + 10 * _config.earthRotationPeriod) - lon), 0.002, "still over the same place ten days later");
                if (sats++ == 0) first = lon;
                else Assert.Greater(Math.Abs(Kepler.Wrap(lon - first)), 0.01, "each has its own slot");
            }
            Assert.AreEqual(4, sats);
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
            Assert.AreEqual(200 - 2 * cfg.manualCleanAmount * cfg.gunAccuracy, sim.GetUntrackedDebris(1), 1e-6, "two Cleans' worth of rounds, less those that missed");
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
            int nets = cfg.FindUpgradeIndex("nets"), avoidance = cfg.FindUpgradeIndex("avoidance");
            var sim = NewSim(cfg);
            Assert.IsFalse(sim.IsUpgradeRevealed(nets));
            Assert.IsTrue(sim.IsUpgradeRevealed(avoidance), "only the Cleanup tab hides");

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
        public void RetiredSolarArrays_FoldIntoLongLifeBuses()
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
        public void RetiredUpgrades_FoldIntoTheOnesTheyMergedWith_Once()
        {
            var cfg = TestConfigs.Default();
            _config = cfg;
            int Level(GameState s, string id) => s.upgrades[cfg.FindUpgradeIndex(id)].level;
            GameState Old(int radar, int avoidance, int sails, int deorbit, int nets, int laser)
            {
                var s = GameState.CreateNew(cfg);
                s.upgrades = new System.Collections.Generic.List<UpgradeLevel>
                {
                    new UpgradeLevel { id = "radar", level = radar }, new UpgradeLevel { id = "avoidance", level = avoidance },
                    new UpgradeLevel { id = "deorbit_thrusters", level = sails }, new UpgradeLevel { id = "sat_deorbit", level = deorbit },
                    new UpgradeLevel { id = "nets", level = nets }, new UpgradeLevel { id = "laser", level = laser }
                };
                s.Normalize(cfg);
                return s;
            }

            var state = Old(4, 1, 1, 0, 6, 0);
            Assert.AreEqual(2, Level(state, "avoidance"), "two Radar levels are worth one of the merged upgrade");
            Assert.AreEqual(1, Level(state, "sat_deorbit"), "Drag Sails owners keep their sails");
            Assert.AreEqual(6, Level(state, "nets"));
            Assert.AreEqual(1, Level(state, "laser"), "something still clears LEO's small debris");
            state = Old(4, 4, 1, 3, 2, 2);
            Assert.AreEqual(4, Level(state, "avoidance"), "never less than before");
            Assert.AreEqual(3, Level(state, "sat_deorbit"));
            Assert.AreEqual(2, Level(state, "laser"));

            // Loading a new save again must not hand out anything.
            state = GameState.CreateNew(cfg);
            state.upgrades[cfg.FindUpgradeIndex("nets")].level = 6;
            state.Normalize(cfg);
            Assert.AreEqual(0, Level(state, "laser"));
        }

        /// <summary>A simulation that owns <paramref name="level"/> levels of one upgrade.</summary>
        private SimulationService WithUpgrade(string id, int level, Action<GameState> setup = null)
        {
            var cfg = TestConfigs.Default();
            return NewSim(cfg, s =>
            {
                s.upgrades[cfg.FindUpgradeIndex(id)].level = level;
                setup?.Invoke(s);
            });
        }

        [Test]
        public void EveryUpgrade_ChangesSomething_AtEveryLevel()
        {
            var cfg = TestConfigs.Default();
            _config = cfg;
            var state = GameState.CreateNew(cfg);
            var mods = new Modifiers();
            string Snapshot()
            {
                mods.Recompute(cfg, state);
                var sb = new System.Text.StringBuilder();
                foreach (var f in typeof(Modifiers).GetFields())
                    sb.Append(f.Name).Append('=').Append(f.GetValue(mods) is double[] a ? string.Join(",", a) : f.GetValue(mods)).Append(' ');
                return sb.ToString();
            }
            // Targeting Data works on the cleanup tools, so own some; every other line must do something by itself.
            state.upgrades[cfg.FindUpgradeIndex("nets")].level = 1;
            for (int u = 0; u < cfg.upgrades.Length; u++)
            {
                int start = state.upgrades[u].level;
                string before = Snapshot();
                for (int level = start + 1; level <= cfg.upgrades[u].maxLevel; level++)
                {
                    state.upgrades[u].level = level;
                    string after = Snapshot();
                    Assert.AreNotEqual(before, after, cfg.upgrades[u].displayName + " level " + level);
                    before = after;
                }
                state.upgrades[u].level = start;
            }
        }

        [Test]
        public void TrafficControl_LowersTheCrowdingFee_NotTheRocketPrice()
        {
            var empty = WithUpgrade("heavy_lift", 15);
            Assert.AreEqual(NewSim(TestConfigs.Default()).GetLaunchCost(0), empty.GetLaunchCost(0), 1e-9, "an empty band costs the same");
            double ring = _config.shells[0].ringRadius;
            var plain = NewSim(TestConfigs.Default(), s => AddSatellites(s, 40, 0, ring));
            var heavy = WithUpgrade("heavy_lift", 15, s => AddSatellites(s, 40, 0, ring));
            double rocket = plain.GetRocketPrice(0);
            Assert.AreEqual(rocket, heavy.GetRocketPrice(0), 1e-9);
            Assert.AreEqual((plain.GetLaunchCost(0) - rocket) * 0.25, heavy.GetLaunchCost(0) - rocket, 1e-6);
        }

        [Test]
        public void GlobalNetwork_PaysForEveryBandWithSatellites()
        {
            var rings = TestConfigs.Default().shells;
            for (int bands = 0; bands <= 3; bands++)
            {
                int n = bands;
                var sim = WithUpgrade("global_network", 10, s => { for (int b = 0; b < n; b++) AddSatellites(s, 2, b, rings[b].ringRadius); });
                Assert.AreEqual(bands, sim.CoveredBands);
                Assert.AreEqual(1 + 0.7 * bands, sim.IncomeMultiplier, 1e-9);
            }
        }

        [Test]
        public void PadTurnaround_SpeedsUpTheAutoLauncherToo()
        {
            var sim = WithUpgrade("auto_launcher", 1);
            Assert.AreEqual(_config.autoLaunchBaseInterval, sim.Mods.autoLaunchInterval, 1e-9);
            Assert.IsTrue(sim.BuyUpgrade(_config.FindUpgradeIndex("launch_cooldown")));
            Assert.AreEqual(_config.autoLaunchBaseInterval * 0.85, sim.Mods.autoLaunchInterval, 1e-9);
            Assert.AreEqual(_config.baseLaunchCooldown * 0.85, sim.GetLaunchCooldownDuration(), 1e-9);
        }

        [Test]
        public void AvoidanceAndCompactBuses_CutHitsByWhatTheirCardsSay()
        {
            void Debris(GameState s) => s.shells[0].untracked[0] = 300;
            double plain = NewSim(TestConfigs.Default(), Debris).GetSatelliteHitRate(0);
            for (int level = 1; level <= 4; level++)
            {
                Assert.AreEqual(plain * (1 - 0.2 * level), WithUpgrade("avoidance", level, Debris).GetSatelliteHitRate(0), 1e-12);
                Assert.AreEqual(plain * (1 - 0.1 * level), WithUpgrade("formation_flying", level, Debris).GetSatelliteHitRate(0), 1e-12);
            }
        }

        [Test]
        public void OnboardDeorbit_AtFull_MakesTheDeorbitKitFree()
        {
            var sim = WithUpgrade("sat_deorbit", 3);
            double bare = sim.GetLaunchCost(1);
            sim.ToggleLaunchMod(LaunchMod.DeorbitKit);
            Assert.AreEqual(bare * (1 + _config.deorbitKitCost), sim.GetLaunchCost(1), 1e-6);
            Assert.IsTrue(sim.BuyUpgrade(_config.FindUpgradeIndex("sat_deorbit")));
            Assert.AreEqual(bare, sim.GetLaunchCost(1), 1e-6, "every satellite deorbits anyway");
        }

        // ------------------------------------------------------------------ cleanup ships and the Ground Laser

        /// <summary>A ship at work in a circular orbit.</summary>
        private static SpaceObject Ship(GameState s, Payload payload, int shell, double a, double inclination = 0.5, double life = 1e9)
        {
            var ship = new SpaceObject { id = s.nextId++, kind = ObjectKind.Satellite, payload = payload, shell = shell, mass = 500, radius = 0.0031,
                orbit = new OrbitalElements { a = a, i = inclination }, lifespan = life, expiry = life, born = -100 };
            s.objects.Add(ship);
            return ship;
        }

        [Test]
        public void Ships_NeedTheirUpgrade_CostMore_AndPayTheSameCrowdingFee()
        {
            var plain = NewSim(TestConfigs.Default());
            Assert.IsTrue(plain.IsUnlocked(Payload.Satellite));
            foreach (var p in new[] { Payload.HunterShip, Payload.SweeperShip })
            {
                Assert.IsFalse(plain.SelectPayload(p));
                Assert.IsFalse(plain.Launch(0, p), "not unlocked");
                var sim = WithUpgrade(p == Payload.HunterShip ? "nets" : "sweepers", 1, s => AddSatellites(s, 30));
                Assert.IsTrue(sim.SelectPayload(p));
                double fee = sim.GetRocketPrice(0) * sim.GetCrowdingFee(0), cost = sim.GetLaunchCost(0, 0, 0, p), money = sim.State.money;
                Assert.AreEqual(sim.GetRocketPrice(0) * _config.PayloadCost(p) + fee, cost, 1e-9);
                Assert.Greater(cost, sim.GetLaunchCost(0));
                Assert.IsTrue(sim.Launch(0, p));
                Assert.AreEqual(money - cost, sim.State.money, 1e-3);
                Assert.AreEqual(1, sim.GetShipsInFlight(0));
                Assert.AreEqual(0, sim.GetInFlightCount(0), "it will not earn");
                Assert.AreEqual(31, sim.GetTraffic(0), "but it crowds the band");
            }
        }

        [Test]
        public void Ships_FlyLikeSatellites_EarnNothing_WearOut_AndBurnUp()
        {
            for (int shell = 0; shell < 3; shell++)
            {
                var sim = WithUpgrade("nets", 1);
                sim.ToggleLaunchMod(LaunchMod.Rideshare); // means nothing to a ship
                double ring = _config.shells[shell].ringRadius, offset = _config.shells[shell].shipOffset;
                for (int k = 0; k < 2; k++)
                {
                    Assert.IsTrue(sim.Launch(shell, Payload.HunterShip));
                    sim.Advance(sim.GetLaunchCooldownDuration() + 0.2);
                }
                while (sim.State.launches.Count > 0) sim.Tick(); // either may get there first
                Assert.AreEqual(2, sim.GetShipCount(shell, Payload.HunterShip), "shell " + shell);
                Assert.AreEqual(0, sim.GetSatelliteCount(shell));
                Assert.AreEqual(0, sim.IncomePerSecond, 1e-9, "ships earn nothing");
                var ships = sim.State.objects.FindAll(o => o.IsShip);
                Assert.AreEqual(2, ships.Count);
                ships.Sort((a, b) => a.orbit.a.CompareTo(b.orbit.a));
                Assert.AreEqual(ring - offset, ships[0].orbit.a, 0.03, "shell " + shell);
                Assert.AreEqual(ring + offset, ships[1].orbit.a, 0.03, "in high bands one drifts each way, shell " + shell);
                double life = sim.GetLifespan(shell, 0, Payload.HunterShip);
                Assert.AreEqual(sim.GetSatelliteLifespan(shell, 0) * _config.shipLifespan, life, 1e-9);
                long cursor = sim.Events.Head;
                sim.Advance(life + 0.5);
                Assert.AreEqual(0, sim.GetShipCount(shell), "shell " + shell);
                Assert.AreEqual(2, CountEvents(sim, cursor, SimEventType.SatelliteDeorbited), "they take themselves down, shell " + shell);
            }
        }

        /// <summary>Large debris spread over MEO, clear of each other. Ids from 1.</summary>
        private static void AddWrecks(GameState s, int count)
        {
            for (int i = 0; i < count; i++)
                s.objects.Add(new SpaceObject { id = 1 + i, kind = ObjectKind.DeadSatellite, shell = 1, mass = 500, radius = 0.003, born = -100,
                    orbit = new OrbitalElements { a = 4.1 + 0.0005 * i, i = 0.5, m0 = i * 2 * Math.PI / count } });
            s.nextId = 1000;
        }

        [Test]
        public void Guns_Miss_FireControlHelps_ButTheyAreNeverPerfect()
        {
            Assert.AreEqual(0.5, WithUpgrade("gunnery", 0).HitChance, 1e-12);
            int top = _config.upgrades[_config.FindUpgradeIndex("gunnery")].maxLevel;
            for (int level = 1; level <= top; level++) Assert.AreEqual(0.5 + 0.07 * level, WithUpgrade("gunnery", level).HitChance, 1e-9);
            Assert.AreEqual(0.85, WithUpgrade("gunnery", top).HitChance, 1e-9, "the best they get");
            var keen = WithUpgrade("gunnery", top, s => _config.upgrades[_config.FindUpgradeIndex("gunnery")].valuePerLevel = 1);
            Assert.AreEqual(_config.maxGunAccuracy, keen.HitChance, 1e-12, "however good the upgrade");
        }

        [Test]
        public void Sweep_CostsTheSame_HitOrMiss_AndClearsMoreWithFireControl()
        {
            foreach (int level in new[] { 0, 5 })
            {
                var sim = WithUpgrade("gunnery", level, s =>
                {
                    s.money = 10000;
                    s.shells[1].untracked[0] = 200;
                    _config.fragmentsPerDebrisHit = 2; // pieces that hit each other do not change the count
                });
                sim.SelectShell(1);
                sim.SetSweeping(true);
                long cursor = sim.Events.Head;
                sim.Advance(10);
                sim.SetSweeping(false);
                sim.Tick();
                double rounds = 10 * sim.GetSweepRounds(), hit = 0, missed = 0;
                for (long e = cursor; e < sim.Events.Head; e++)
                    if (sim.Events.Get(e).type == SimEventType.ManualClean) { hit += sim.Events.Get(e).value; missed += sim.Events.Get(e).value2; }
                Assert.AreEqual(rounds * sim.HitChance, 200 - sim.GetUntrackedDebris(1), 1e-6);
                Assert.AreEqual(rounds, hit + missed, 1e-6, "every round is accounted for");
                Assert.AreEqual(10000 - 5 * _config.shells[1].cleanCost, sim.State.money, 1e-6, "misses are paid for too");
            }
        }

        [Test]
        public void GunHits_DestroyLargeDebris_AndLeaveNothingBehind()
        {
            foreach (int level in new[] { 0, 5 })
            {
                const int Wrecks = 300;
                var sim = WithUpgrade("gunnery", level, s => AddWrecks(s, Wrecks));
                long cursor = sim.Events.Head;
                int hits = 0, shots = 200;
                for (int k = 0; k < shots; k++)
                {
                    sim.State.cleanCooldown = 0;
                    Assert.IsTrue(sim.Clean(1));
                    var e = sim.Events.Get(sim.Events.Head - 2); // the shot, then what the Clean cleared
                    Assert.AreEqual(e.type == SimEventType.GunHit, !sim.TryGetObject(e.id, out _), "only a hit removes it");
                    if (e.type != SimEventType.GunHit) { Assert.AreEqual(SimEventType.GunMiss, e.type); continue; }
                    hits++;
                    Assert.IsTrue(sim.TryGetWreck(e.id, out var wreck) && wreck.id == e.id, "views can still find it");
                }
                Assert.AreEqual(sim.HitChance, hits / (double)shots, 0.1, "level " + level);
                Assert.AreEqual(Wrecks - hits, sim.State.objects.Count, "no fragments");
                Assert.AreEqual(Wrecks - hits, sim.GetLargeDebris(1));
                Assert.AreEqual(0, sim.GetUntrackedDebris(1), "and no small debris");
                sim.Advance(5);
                Assert.AreEqual(Wrecks - hits, sim.State.objects.Count);
            }
        }

        [Test]
        public void Lasers_AlmostAlwaysHit_FireFaster_AndSweepForFree()
        {
            var guns = WithUpgrade("gunnery", 5);
            double rounds = guns.GetSweepRounds(), reload = guns.GetHunterReload();
            Assert.IsFalse(guns.HasLasers);
            Assert.Greater(guns.GetSweepCostRate(1), 0);
            var sim = WithUpgrade("lasers", 1, s =>
            {
                s.money = 0;
                s.shells[1].untracked[0] = 200;
                _config.fragmentsPerDebrisHit = 2; // pieces that hit each other do not change the count
            });
            Assert.IsTrue(sim.HasLasers);
            Assert.AreEqual(0.98, sim.HitChance, 1e-12);
            Assert.AreEqual(rounds * 1.5, sim.GetSweepRounds(), 1e-9);
            Assert.AreEqual(reload / 1.5, sim.GetHunterReload(), 1e-9);
            for (int s = 0; s < sim.ShellCount; s++) Assert.AreEqual(0, sim.GetSweepCostRate(s), "no ammunition to pay for");
            Assert.IsTrue(sim.CanSweep(1), "even without money");
            sim.SelectShell(1);
            sim.SetSweeping(true);
            sim.Advance(10);
            Assert.AreEqual(200 - 10 * rounds * 1.5 * 0.98, sim.GetUntrackedDebris(1), 1e-6);
            Assert.AreEqual(0, sim.State.money, 1e-9);
            sim.SetSweeping(false);
            sim.State.cleanCooldown = 0;
            Assert.IsTrue(sim.Clean(1));
            Assert.AreEqual(0, sim.State.money, 1e-9);
        }

        [Test]
        public void Lasers_NeedTheBestGuns_AndTheGroundLaserNeedsLasers()
        {
            var sim = WithUpgrade("gunnery", 4, s => s.money = 1e9);
            int guns = _config.FindUpgradeIndex("gunnery"), lasers = _config.FindUpgradeIndex("lasers"), ground = _config.FindUpgradeIndex("laser");
            foreach (int locked in new[] { lasers, ground })
            {
                Assert.IsFalse(sim.IsUpgradeUnlocked(locked));
                Assert.IsFalse(sim.CanAffordUpgrade(locked));
                Assert.IsFalse(sim.BuyUpgrade(locked), "however rich");
            }
            Assert.AreEqual(1e9, sim.State.money);
            Assert.IsTrue(sim.BuyUpgrade(guns));
            Assert.IsFalse(sim.BuyUpgrade(ground));
            Assert.IsTrue(sim.BuyUpgrade(lasers));
            Assert.IsTrue(sim.HasLasers);
            Assert.IsTrue(sim.BuyUpgrade(ground));

            // From before lasers had to be unlocked: the station stays, and can still be improved.
            var old = WithUpgrade("laser", 1, s => { s.money = 1e9; s.shells[0].untracked[1] = 500; });
            Assert.IsFalse(old.HasLasers);
            Assert.Greater(old.GetLaserRate(), 0);
            Assert.IsTrue(old.BuyUpgrade(ground));
        }

        [Test]
        public void WhatAnUpgradeNeeds_ExistsAndComesBeforeIt()
        {
            var defs = TestConfigs.Default().upgrades;
            for (int i = 0; i < defs.Length; i++)
            {
                if (string.IsNullOrEmpty(defs[i].requires)) continue;
                int needed = Array.FindIndex(defs, d => d.id == defs[i].requires);
                Assert.IsTrue(needed >= 0 && needed < i, defs[i].id);
                Assert.AreEqual(defs[i].category, defs[needed].category, defs[i].id + ": on the same tab");
                Assert.That(defs[i].requiredLevel, Is.InRange(1, defs[needed].maxLevel), defs[i].id);
            }
        }

        [Test]
        public void HunterShip_Misses_ReloadsAndTriesAgain()
        {
            var sim = WithUpgrade("nets", 1, s =>
            {
                AddWrecks(s, 200);
                Ship(s, Payload.HunterShip, 1, 4.1644);
                _config.shells[1].hunterRange = 20; // everything
            });
            int ship = sim.State.objects.Find(o => o.IsHunter).id, shots = 100;
            long cursor = sim.Events.Head;
            sim.Tick();
            int hits = CountEvents(sim, cursor, SimEventType.GunHit), misses = CountEvents(sim, cursor, SimEventType.GunMiss);
            Assert.AreEqual(1, hits + misses, "one shot");
            cursor = sim.Events.Head;
            sim.Advance(sim.GetHunterReload() - 0.5);
            Assert.AreEqual(0, CountEvents(sim, cursor, SimEventType.GunHit) + CountEvents(sim, cursor, SimEventType.GunMiss), "hit or miss, it reloads");
            for (int k = 1; k < shots; k++)
            {
                cursor = sim.Events.Head;
                sim.State.objects.Find(o => o.id == ship).readyAt = 0;
                sim.Tick();
                hits += CountEvents(sim, cursor, SimEventType.GunHit);
                misses += CountEvents(sim, cursor, SimEventType.GunMiss);
            }
            Assert.AreEqual(shots, hits + misses);
            Assert.AreEqual(0.5, hits / (double)shots, 0.15);
            Assert.AreEqual(200 - hits, sim.GetLargeDebris(1));
        }

        [Test]
        public void HunterShip_ShootsLargeDebrisInRange_ForFree_AndLeavesTheRest()
        {
            const double Ring = 4.1644;
            void Setup(GameState s)
            {
                s.money = 1000;
                s.nextId = 500;
                Ship(s, Payload.HunterShip, 1, Ring);
                for (int i = 0; i < 3; i++) // two ahead of it on its own orbit, one on the far side of the Earth
                    s.objects.Add(new SpaceObject { id = 1 + i, kind = ObjectKind.DeadSatellite, shell = 1, mass = 500, radius = 0.003, born = -100,
                        orbit = new OrbitalElements { a = Ring, i = 0.5, m0 = i == 0 ? 0.3 : i == 1 ? 0.15 : Math.PI } });
                s.shells[1].untracked[0] = 20;
                SureShot(_config);
            }
            var sim = WithUpgrade("nets", 1, Setup);
            bool Destroyed(int id) => !sim.TryGetObject(id, out _);
            long cursor = sim.Events.Head;
            sim.Tick();
            Assert.IsTrue(Destroyed(2), "the nearest first");
            Assert.IsFalse(Destroyed(1), "one shot, then it reloads");
            Assert.AreEqual(1, CountEvents(sim, cursor, SimEventType.GunHit));
            for (long e = cursor; e < sim.Events.Head; e++)
                if (sim.Events.Get(e).type == SimEventType.GunHit) Assert.AreEqual(500, sim.Events.Get(e).id2, "says which ship fired");
            sim.Advance(sim.GetHunterReload() - 0.5);
            Assert.IsFalse(Destroyed(1));
            sim.Advance(1);
            Assert.IsTrue(Destroyed(1));
            sim.Advance(60);
            Assert.IsFalse(Destroyed(3), "out of range");
            Assert.AreEqual(1000, sim.State.money, 1e-6, "running a ship is free");
            Assert.AreEqual(20, sim.GetUntrackedDebris(1), 0.5, "small debris is for the other tools");

            var better = WithUpgrade("nets", 3);
            Assert.AreEqual(sim.GetHunterReload() / 1.6, better.GetHunterReload(), 1e-9);
            Assert.AreEqual(sim.GetHunterRange(1) * 1.3, better.GetHunterRange(1), 1e-9);
        }

        [Test]
        public void HunterShip_ShootsWhatIsAboutToHitSomethingFirst()
        {
            var sim = WithUpgrade("nets", 1, s =>
            {
                OnCollisionCourse(s, 1, 30);
                var ship = Ship(s, Payload.HunterShip, 1, 4.1644);
                ship.orbit = Crossing(0.5, 30, 0);
                ship.orbit.m0 -= 0.25; // follows the satellite it protects
                ship.readyAt = 15;
                s.objects.Add(new SpaceObject { id = 300, kind = ObjectKind.Fragment, shell = 1, mass = 100, radius = 0.003, born = -100, orbit = ship.orbit });
                s.objects[s.objects.Count - 1].orbit.m0 -= 0.05; // closer to the ship than the threat is
                _config.shells[1].hunterRange = 20;
                SureShot(_config);
            });
            sim.Advance(14);
            Assert.AreEqual(1, sim.Warnings.Count);
            sim.Advance(1.5);
            Assert.IsFalse(sim.TryGetObject(101, out _), "the threat");
            Assert.IsTrue(sim.TryGetObject(300, out _), "not the nearest");
            Assert.AreEqual(0, sim.Warnings.Count);
        }

        [Test]
        public void SweeperShip_CollectsTheSmallDebrisOfItsBand()
        {
            var sim = WithUpgrade("sweepers", 1, s =>
            {
                s.money = 1000;
                Ship(s, Payload.SweeperShip, 1, 4.1644);
                s.shells[1].untracked[0] = s.shells[2].untracked[0] = 100;
            });
            Assert.AreEqual(_config.sweeperRate, sim.GetEffectiveCleanupRate(1), 1e-9);
            Assert.AreEqual(0, sim.GetEffectiveCleanupRate(2), "no ship there");
            sim.Advance(20);
            Assert.AreEqual(100 - 20 * _config.sweeperRate, sim.GetUntrackedDebris(1), 0.5);
            Assert.AreEqual(100, sim.GetUntrackedDebris(2), 0.5);
            Assert.AreEqual(1000, sim.State.money, 1e-6);
            Assert.AreEqual(1.6, WithUpgrade("sweepers", 3).GetSweeperRate() / _config.sweeperRate, 1e-9);
        }

        [Test]
        public void GroundLaser_HitsOnlyWhatPassesOverhead_AndIsPaidPerPiece()
        {
            var sim = WithUpgrade("laser", 4, s => { s.money = 1000; s.shells[0].untracked[1] = 4; s.shells[1].untracked[1] = 1000; });
            Assert.AreEqual(0, sim.GetEffectiveCleanupRate(1), "MEO is out of its reach");

            // With little debris about, its rate is the debris overhead: compare with really flying it over the station.
            var rng = new System.Random(5);
            var k = _config.Physics;
            int over = 0, samples = 200000;
            for (int i = 0; i < samples; i++)
            {
                double t = rng.NextDouble() * 1000;
                var el = new OrbitalElements { a = _config.shells[0].ringRadius, i = _config.FamilyInclination(0, 1), raan = rng.NextDouble() * 2 * Math.PI, m0 = rng.NextDouble() * 2 * Math.PI };
                if (sim.IsOverLaser(el.PositionAt(t, k), t)) over++;
            }
            double share = over / (double)samples;
            Assert.That(share, Is.InRange(0.001, 0.2));
            Assert.AreEqual(4 * share / _config.laserDwell, sim.GetLaserRate(), 0.05 * 4 * share / _config.laserDwell);

            // With plenty it works flat out, and only while there is money.
            sim = WithUpgrade("laser", 1, s => { s.money = 1000; s.shells[0].untracked[1] = 5000; });
            foreach (var shell in _config.shells) shell.debrisDecayTime = 0; // only the laser takes debris away
            Assert.AreEqual(3, sim.GetLaserRate(), 1e-9);
            double before = sim.GetUntrackedDebris(0);
            sim.Tick();
            Assert.AreEqual(1000 - 0.3 * _config.laserCostPerPiece, sim.State.money, 1e-6);
            Assert.That(before - sim.GetUntrackedDebris(0), Is.LessThan(0.31));
            sim.State.money = 0;
            Assert.AreEqual(0, sim.GetLaserRate());
            Assert.IsTrue(sim.IsCleanupUnpaid(0));
            Assert.IsFalse(sim.IsCleanupUnpaid(1));
        }

        [Test]
        public void AutoLauncher_ReplacesAShipBeforeItWearsOut_Once()
        {
            var sim = NewSim(TestConfigs.Default(), s =>
            {
                s.upgrades[_config.FindUpgradeIndex("nets")].level = 1;
                s.upgrades[_config.FindUpgradeIndex("auto_launcher")].level = 1;
                Ship(s, Payload.HunterShip, 1, 4.1644, _config.FamilyInclination(1, 1), 200).family = 1;
            });
            sim.Advance(100);
            Assert.AreEqual(0, sim.GetShipsInFlight(1), "too early");
            int most = 0;
            while (sim.State.simTime < 230)
            {
                sim.Tick();
                most = Math.Max(most, sim.GetShipsInFlight(1) + sim.GetShipCount(1));
            }
            Assert.AreEqual(2, most, "one replacement");
            Assert.AreEqual(1, sim.GetShipCount(1));
            Assert.AreEqual(1, sim.State.objects.Find(o => o.IsShip).family, "in the same plane");
            Assert.Greater(sim.GetSatelliteCount(0) + sim.GetInFlightCount(0), 5, "satellites still go up");
        }

        [Test]
        public void Ships_WorkWhileOffline()
        {
            var sim = WithUpgrade("nets", 6, s =>
            {
                s.upgrades[_config.FindUpgradeIndex("sweepers")].level = 1;
                AddSatellites(s, 20, 1, 4.1644);
                foreach (var o in s.objects) o.kind = ObjectKind.DeadSatellite;
                Ship(s, Payload.HunterShip, 1, 4.4644);
                Ship(s, Payload.SweeperShip, 1, 3.8644);
                s.shells[1].untracked[0] = 100;
            });
            sim.SimulateOffline(600);
            Assert.Less(sim.GetTrackedDebris(1), 10);
            Assert.AreEqual(0, sim.GetUntrackedDebris(1), 1);
        }

        [Test]
        public void Version4Save_SwapsItsToolsForShips_Once()
        {
            GameState old = null;
            var sim = NewSim(TestConfigs.Default(), s =>
            {
                old = s;
                s.version = 4;
                s.upgrades[_config.FindUpgradeIndex("nets")].level = 4;
                s.upgrades[_config.FindUpgradeIndex("sweepers")].level = 1;
                s.upgrades.Add(new UpgradeLevel { id = "tugs", level = 2 });
                AddSatellites(s, 3);
                AddSatellites(s, 3, 1, 4.1644);
            });
            Assert.AreEqual(GameState.CurrentVersion, sim.State.version);
            Assert.AreEqual(3, old.upgrades[_config.FindUpgradeIndex("sweepers")].level, "drones cost more than the first ships do");
            for (int shell = 0; shell < 3; shell++)
            {
                Assert.AreEqual(shell < 2 ? 2 : 0, sim.GetShipCount(shell, Payload.HunterShip), "one per three levels, where it has satellites");
                Assert.AreEqual(shell < 2 ? 1 : 0, sim.GetShipCount(shell, Payload.SweeperShip));
            }
            var again = new SimulationService(_config, SaveSystem.FromJson(SaveSystem.ToJson(sim.State)));
            Assert.AreEqual(2, again.GetShipCount(0, Payload.HunterShip), "only once, and they are saved");
            Assert.AreEqual(1, again.GetShipCount(1, Payload.SweeperShip));
        }

        [Test]
        public void DeadSatellite_SinksToDrag_FasterWithASail_AndCleanupDestroysIt()
        {
            var cfg = SureShot(TestConfigs.Default());
            // Sails come with Onboard Deorbit; without its chance to deorbit, every satellite here dies in orbit.
            int sails = cfg.FindUpgradeIndex("sat_deorbit");
            cfg.upgrades[sails].valuePerLevel = 0;
            SimulationService Make(bool owned) => NewSim(cfg, s =>
            {
                if (owned) s.upgrades[sails].level = 1;
                s.objects.Add(new SpaceObject { id = 1, kind = ObjectKind.Satellite, shell = 0, mass = 500, radius = 0.008,
                    orbit = new OrbitalElements { a = 1.12, i = 0.5 }, expiry = 1, born = -10 });
                s.nextId = 10;
            });

            var plain = Make(false);
            plain.Advance(1.2);
            Assert.IsTrue(plain.TryGetObject(1, out var dead));
            Assert.AreEqual(ObjectKind.DeadSatellite, dead.kind);
            Assert.AreEqual(1.12, dead.orbit.a, 0.001, "it starts on the orbit it was holding");
            plain.Advance(8);
            Assert.IsTrue(plain.TryGetObject(1, out dead));
            double sunk = 1.12 - dead.orbit.a;
            Assert.Greater(sunk, 0, "nothing holds it up any more");
            Assert.IsTrue(plain.Clean(0), "cleanup can destroy it");
            Assert.IsFalse(plain.TryGetObject(1, out _), "the dead satellite is gone");

            var withSail = Make(true);
            withSail.Advance(1.2);
            withSail.Advance(8);
            if (withSail.TryGetObject(1, out var sailing)) Assert.Greater(1.12 - sailing.orbit.a, 3 * sunk, "a sail brings it down much faster");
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
            sim.Advance(1.1);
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
        public void AutoLauncher_KeepsItsOwnTarget()
        {
            var cfg = TestConfigs.Default();
            var sim = NewSim(cfg);
            sim.SelectShell(1);
            Assert.IsTrue(sim.BuyUpgrade(cfg.FindUpgradeIndex("auto_launcher")));
            Assert.AreEqual(1, sim.State.autoLaunchShell, "starts with the band selected when it was bought");
            sim.SelectShell(2);
            sim.Advance(cfg.autoLaunchBaseInterval + 0.5);
            Assert.AreEqual(1, sim.State.shells[1].totalLaunches, "selecting another band does not redirect it");
            Assert.AreEqual(0, sim.State.shells[2].totalLaunches);
            sim.SetAutoLaunchShell(0);
            sim.Advance(cfg.autoLaunchBaseInterval + 0.5);
            Assert.AreEqual(1, sim.State.shells[0].totalLaunches);
            sim.SetAutoLaunchShell(99);
            Assert.AreEqual(0, sim.State.autoLaunchShell, "no such band");

            // Saves from before it had its own target go on with the selected band.
            sim.State.autoLaunchShell = -1;
            sim.State.Normalize(cfg);
            Assert.AreEqual(2, sim.State.autoLaunchShell);
        }

        [Test]
        public void AutoLauncher_SaysWhyItWaits()
        {
            var cfg = TestConfigs.Default();
            var sim = NewSim(cfg);
            Assert.AreEqual(AutoLaunchStatus.Locked, sim.GetAutoLaunchStatus());
            Assert.IsTrue(sim.BuyUpgrade(cfg.FindUpgradeIndex("auto_launcher")));
            Assert.AreEqual(AutoLaunchStatus.Counting, sim.GetAutoLaunchStatus());
            sim.SetAutoLaunch(false);
            Assert.AreEqual(AutoLaunchStatus.Off, sim.GetAutoLaunchStatus());
            sim.SetAutoLaunch(true);
            sim.State.autoLaunchTimer = 0;
            Assert.AreEqual(AutoLaunchStatus.Ready, sim.GetAutoLaunchStatus());

            sim.SetAutoLaunchShell(2);
            sim.State.money = sim.GetLaunchCost(2) * 0.9;
            Assert.AreEqual(AutoLaunchStatus.NeedsMoney, sim.GetAutoLaunchStatus());
            sim.Advance(5);
            Assert.AreEqual(0, sim.State.shells[2].totalLaunches);
            sim.State.money = sim.GetLaunchCost(2) * 1.1;
            sim.Tick();
            Assert.AreEqual(1, sim.State.shells[2].totalLaunches, "goes as soon as the money is there");

            // A clean band with more satellites than pay: full, also when there is no money either.
            var full = NewSim(cfg, s => { AddSatellites(s, 45); s.upgrades[cfg.FindUpgradeIndex("auto_launcher")].level = 1; s.autoLaunchTimer = 0; s.money = 0; });
            Assert.AreEqual(AutoLaunchStatus.BandFull, full.GetAutoLaunchStatus());

            // Few satellites, but debris eats the earnings; it goes on once that is gone.
            var dirty = NewSim(cfg, s => { AddSatellites(s, 20); s.upgrades[cfg.FindUpgradeIndex("auto_launcher")].level = 1; s.autoLaunchTimer = 5; s.shells[0].untracked[0] = 3000; });
            dirty.Tick();
            dirty.State.autoLaunchTimer = 0;
            Assert.AreEqual(AutoLaunchStatus.TooMuchDebris, dirty.GetAutoLaunchStatus());
            Assert.AreEqual(0, dirty.GetBandToSweep(0));
            Assert.Less(dirty.GetExpectedEarnings(0), dirty.GetCleanEarnings(0));
            Assert.Greater(dirty.GetLaunchCost(0), dirty.GetCleanLaunchCost(0));
            for (int f = 0; f < cfg.FamilyCount; f++) dirty.State.shells[0].untracked[f] = 0;
            dirty.State.objects.RemoveAll(o => o.IsDebris);
            dirty.State.autoLaunchTimer = 1;
            dirty.Tick();
            dirty.State.autoLaunchTimer = 0;
            Assert.AreEqual(AutoLaunchStatus.Ready, dirty.GetAutoLaunchStatus());
        }

        [Test]
        public void BandToSweep_IsTheOneThatHelpsTheLaunchMost()
        {
            // For several mixes of debris: sweep each band in turn and see which makes the launch pay best for its price.
            var cfg = TestConfigs.Default();
            double[][] mixes = { new double[] { 1500, 0, 0 }, new double[] { 0, 9000, 0 }, new double[] { 400, 9000, 0 }, new double[] { 1500, 9000, 9000 } };
            foreach (var mix in mixes)
                for (int target = 0; target < 3; target++)
                {
                    int best = -1;
                    double most = 0;
                    for (int swept = 0; swept < 3; swept++)
                    {
                        var after = NewSim(cfg, s => { for (int b = 0; b < 3; b++) s.shells[b].untracked[0] = b == swept ? 0 : mix[b]; });
                        double earns = after.GetExpectedEarnings(target) / (1 - after.GetLaunchFailureChance(target)) / after.GetLaunchCost(target);
                        if (earns > most * (1 + 1e-9)) { most = earns; best = swept; }
                    }
                    var sim = NewSim(cfg, s => { for (int b = 0; b < 3; b++) s.shells[b].untracked[0] = mix[b]; });
                    int advised = sim.GetBandToSweep(target);
                    Assert.Greater(mix[advised], 0, "never sends the player to a clean band");
                    Assert.AreEqual(best, advised, $"debris {mix[0]}/{mix[1]}/{mix[2]}, launching to {target}");
                }
        }

        [Test]
        public void AutoLauncher_DoesNotBuySatellitesThatCannotPay()
        {
            var cfg = TestConfigs.Default();
            int index = System.Array.FindIndex(cfg.upgrades, u => u.effect == UpgradeEffect.AutoLauncher);
            var sim = NewSim(cfg, s => s.upgrades[index].level = 1);
            Assert.IsTrue(sim.IsLaunchWorthIt(0));
            sim.Advance(1200);
            // Full, it only replaces satellites that are lost or expire: much of the time it waits.
            int holding = 0;
            for (int s = 0; s < 300; s++)
            {
                sim.Advance(1);
                if (sim.GetAutoLaunchStatus() > AutoLaunchStatus.NeedsMoney || !sim.IsLaunchWorthIt(0)) holding++;
            }
            Assert.Greater(holding, 60, "it stops once the band is full");
            int sats = sim.GetSatelliteCount(0) + sim.GetInFlightCount(0);
            Assert.Greater(sats, 5);
            Assert.Less(sim.GetLaunchCost(0) / 1.09, sim.GetExpectedEarnings(0), "the last one it bought still paid for itself");
            Assert.IsTrue(sim.CanLaunch(0), "the player can still launch by hand");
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
        public void OfflineReport_IsWhatWasEarned_NeverNegative()
        {
            var cfg = TestConfigs.Default();
            int index = System.Array.FindIndex(cfg.upgrades, u => u.effect == UpgradeEffect.AutoLauncher);
            var sim = NewSim(cfg, s => { s.money = 5000; s.upgrades[index].level = 1; }); // the auto-launcher spends most of it
            double earned = sim.State.totalEarned;
            sim.SimulateOffline(120);
            var e = sim.Events.Get(sim.Events.Head - 1);
            Assert.AreEqual(SimEventType.OfflineProgress, e.type);
            Assert.AreEqual(sim.State.totalEarned - earned, e.value2, 1e-9);
            Assert.GreaterOrEqual(e.value2, 0);
            Assert.Less(sim.State.money, 5000 + e.value2, "launches were paid from it");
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

        // ------------------------------------------------------------------ asteroids and mining missions

        /// <summary>A new game whose first asteroid (from this seed) turns up on the first tick.</summary>
        private SimulationService SimWithAsteroid(uint seed, Action<GameState> setup = null)
        {
            var sim = NewSim(TestConfigs.Default(), s =>
            {
                s.asteroidRngState = seed * 2654435761u | 1;
                s.asteroidTimer = 0;
                setup?.Invoke(s);
            });
            sim.Tick();
            sim.State.asteroidTimer = 1e9; // just the one
            return sim;
        }

        private static int CountEvents(SimulationService sim, long from, SimEventType type)
        {
            int n = 0;
            for (long c = from; c < sim.Events.Head; c++)
                if (sim.Events.Get(c).type == type) n++;
            return n;
        }

        [Test]
        public void Asteroids_AreRareBigAndFarOut()
        {
            int close = 0;
            const int N = 400;
            double smallest = 1e9, biggest = 0;
            for (uint seed = 1; seed <= N; seed++)
            {
                var sim = SimWithAsteroid(seed);
                Assert.AreEqual(1, sim.State.asteroids.Count);
                var a = sim.State.asteroids[0];
                smallest = Math.Min(smallest, a.diameter);
                biggest = Math.Max(biggest, a.diameter);
                Assert.Greater(a.orbit.Periapsis, 1.2, "never into the Earth");
                Assert.Greater(a.orbit.Apoapsis, 9.9);
                if (a.orbit.Periapsis < _config.shells[2].outerRadius) close++;
                else Assert.GreaterOrEqual(a.orbit.Periapsis, _config.asteroidOrbitMin - 1e-9, "far beyond GEO");
                Assert.Greater(a.entryFactor * a.entryFactor * (1 + a.orbit.e), 2, "falls in faster than escape speed: from deep space");
                UnityEngine.Object.DestroyImmediate(_config);
            }
            Assert.Greater(close, 0, "now and then one comes close");
            Assert.Less(close, N * 0.1);
            var cfg = TestConfigs.Default();
            _config = cfg;
            Assert.GreaterOrEqual(smallest, cfg.asteroidDiameterMin);
            Assert.Less(smallest, cfg.asteroidDiameterMin * 1.05);
            Assert.Greater(biggest, cfg.asteroidDiameterMax * 0.5);
            Assert.GreaterOrEqual(cfg.asteroidIntervalMin, 300, "many minutes apart");
        }

        [Test]
        public void Asteroid_FallsIn_StaysAWhile_AndLeaves()
        {
            var sim = SimWithAsteroid(3);
            var a = sim.State.asteroids[0];
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.AsteroidSpotted));
            Assert.IsFalse(a.InOrbitAt(sim.State.simTime));
            sim.Advance(_config.asteroidFallTime + 0.2);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.AsteroidCaptured));
            Assert.IsTrue(a.InOrbitAt(sim.State.simTime));
            sim.Advance(a.departure - sim.State.simTime + 0.2);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.AsteroidDeparted));
            Assert.IsNull(sim.PlanMission(a, MissionPriority.Cheapest), "too late");
            sim.Advance(_config.asteroidFallTime + 0.2);
            Assert.IsFalse(sim.TryGetAsteroid(a.id, out _), "out of sight");
        }

        [Test]
        public void Missions_AreFlownByOrbitalMechanics_AndAlwaysMeetTheAsteroid()
        {
            for (uint seed = 1; seed <= 12; seed++)
            {
                var sim = SimWithAsteroid(seed);
                var k = sim.Physics;
                sim.Advance(1 + seed * 23); // some still falling in, some long in orbit
                var a = sim.State.asteroids[0];
                foreach (var priority in new[] { MissionPriority.Cheapest, MissionPriority.Fastest })
                {
                    var plan = sim.PlanMission(a, priority);
                    Assert.IsNotNull(plan, "seed " + seed);
                    var l = plan.flight;
                    Vec3d pad = sim.SitePosition(l.t0 + sim.AscentLag).Normalized;
                    Assert.Less(Math.Abs(Vec3d.Dot(pad, sim.ParkingOrbit(l).Normal(l.t0))), 0.01, "the pad is under the orbit at lift-off");
                    Assert.GreaterOrEqual(Math.Sin(l.inclination), Math.Sin(_config.LaunchLatitude) - 1e-6, "an inclination the pad can reach");
                    double cutOff = l.ascentEnd - l.coast;
                    sim.AscentAt(l, l.t0, out Vec3d start, out _);
                    sim.AscentAt(l, cutOff, out Vec3d end, out _);
                    Assert.Less((start - sim.SitePosition(l.t0)).Length, 1e-9, "the climb starts on the pad");
                    Assert.Less((end - sim.ParkingOrbit(l).PositionAt(cutOff, k)).Length, 1e-4, "and ends on the parking orbit");
                    Assert.Less((sim.ParkingOrbit(l).PositionAt(l.ascentEnd, k) - sim.TransferOrbit(l).PositionAt(l.ascentEnd, k)).Length, 1e-9, "the burn starts where the coast ends");
                    Assert.Less((sim.TransferOrbit(l).PositionAt(l.arrivalTime, k) - a.orbit.PositionAt(l.arrivalTime, k)).Length, 1e-6, "they meet, to within metres");
                    Assert.Greater(l.arrivalTime, a.arrival);
                    Assert.Less(l.leaveTime, a.departure);
                    var home = sim.ReturnOrbit(l, a);
                    Assert.Less((home.PositionAt(l.leaveTime, k) - a.orbit.PositionAt(l.leaveTime, k)).Length, 1e-9);
                    Assert.AreEqual(_config.reentryRadius, home.PositionAt(l.landTime, k).Length, 1e-6, "comes down when the plan says");
                }
                var cheap = sim.PlanMission(a, MissionPriority.Cheapest);
                var fast = sim.PlanMission(a, MissionPriority.Fastest);
                Assert.LessOrEqual(cheap.cost, fast.cost * 1.001);
                Assert.LessOrEqual(fast.flight.landTime, cheap.flight.landTime + 0.01);
                UnityEngine.Object.DestroyImmediate(_config);
            }
            _config = null;
        }

        [Test]
        public void Mission_CostsNow_PaysOnLanding_AndTheAsteroidIsMinedOnce()
        {
            var sim = SimWithAsteroid(5);
            var a = sim.State.asteroids[0];
            var plan = sim.PlanMission(a, MissionPriority.Cheapest);
            double money = sim.State.money = 1e6, ore = sim.GetOreValue(a);
            Assert.Greater(ore, 3 * plan.cost, "worth going for");
            Assert.IsTrue(sim.LaunchMission(plan));
            Assert.AreEqual(money - plan.cost, sim.State.money, 1e-6);
            Assert.IsNull(sim.PlanMission(a, MissionPriority.Cheapest), "one ship per asteroid");
            Assert.AreEqual(0, sim.GetInFlightCount(2), "mining ships do not take satellite slots");

            var l = plan.flight;
            sim.Advance(l.arrivalTime - sim.State.simTime + 0.3);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.MiningStarted));
            Assert.IsTrue(sim.TryGetObject(l.rocketId, out var ship));
            double t = sim.State.simTime;
            ship.orbit.StateAt(t, sim.Physics, out Vec3d p, out Vec3d v);
            a.orbit.StateAt(t, sim.Physics, out Vec3d q, out Vec3d w);
            Assert.Less((p - q).Length + (v - w).Length, 1e-9, "flying alongside the asteroid");

            double before = sim.State.money;
            sim.Advance(l.landTime - sim.State.simTime + 0.2);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.AsteroidRecovered));
            Assert.AreEqual(before + ore, sim.State.money, 1e-6, "paid what was promised at launch");
            Assert.AreEqual(1, sim.State.asteroidsRecovered);
            Assert.AreEqual(0, sim.State.launches.Count);
            Assert.AreEqual(0, Count(sim, ObjectKind.Rocket));
            Assert.IsTrue(a.mined);
            Assert.IsNull(sim.PlanMission(a, MissionPriority.Cheapest), "no ore left");
        }

        [Test]
        public void Ore_GrowsWithSizeAndWithTheCompany()
        {
            var sim = SimWithAsteroid(5);
            var a = sim.State.asteroids[0];
            a.diameter = 500;
            double small = sim.GetOreValue(a);
            a.diameter = 5000;
            Assert.Greater(sim.GetOreValue(a), 3 * small);
            a.diameter = 500;
            AddSatellites(sim.State, 20, 1, 4.1644);
            sim.Advance(0.3);
            Assert.AreEqual(small * sim.IncomePerSecond / _config.asteroidMinimumIncome, sim.GetOreValue(a), 1e-6 * small);
        }

        [Test]
        public void MiningShip_LostToDebris_CanBeReplaced()
        {
            var sim = SimWithAsteroid(5);
            var a = sim.State.asteroids[0];
            var plan = sim.PlanMission(a, MissionPriority.Fastest);
            Assert.IsTrue(sim.LaunchMission(plan));
            sim.Advance(plan.flight.ascentEnd - sim.State.simTime + 0.2);
            Assert.AreEqual(1, Count(sim, ObjectKind.Rocket));
            sim.State.shells[0].untracked[0] = sim.State.shells[0].untracked[2] = 1e8; // a wall of debris in LEO
            sim.Advance(0.5);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.RecoveryMissed));
            Assert.AreEqual(0, sim.State.launches.Count);
            Assert.IsTrue(sim.IsMineable(a), "another ship can be sent");
        }

        // ------------------------------------------------------------------ the Moon

        private SimulationService SimWithMoon(double start = 0, Action<GameState> setup = null) =>
            NewSim(TestConfigs.Default(), s =>
            {
                s.simTime = start;
                s.moonOpen = true;
                setup?.Invoke(s);
            });

        [Test]
        public void Moon_OpensForABigCompanyWithASatelliteInTheHighestBand()
        {
            var sim = NewSim(TestConfigs.Default());
            sim.State.totalEarned = _config.moonUnlockEarned * 2;
            sim.Advance(0.5);
            Assert.IsFalse(sim.State.moonOpen, "nothing in GEO yet");
            Assert.IsNull(sim.PlanMoonFlight(0, MissionPriority.Cheapest));
            AddSatellites(sim.State, 1, 2, _config.shells[2].ringRadius);
            sim.Advance(0.5);
            Assert.IsTrue(sim.State.moonOpen);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.MoonOpened));
            sim.State.objects.Clear();
            sim.Advance(0.5);
            Assert.IsTrue(sim.State.moonOpen, "it stays open");
        }

        [Test]
        public void MoonFlights_FollowOneUnbrokenPath_DownToTheSite()
        {
            foreach (double start in new[] { 0.0, 777, 1900, 2800, 3600 }) // all round the Moon's orbit
            {
                var sim = SimWithMoon(start);
                var k = sim.Physics;
                for (int b = 0; b < _config.moonBuildings.Length; b++)
                    foreach (var priority in new[] { MissionPriority.Cheapest, MissionPriority.Fastest })
                    {
                        string which = _config.moonBuildings[b].id + ", " + priority + " at " + start;
                        var plan = sim.PlanMoonFlight(b, priority);
                        Assert.IsNotNull(plan, which);
                        var l = plan.flight;
                        var path = sim.GetLunarPath(l);
                        Vec3d pad = sim.SitePosition(l.t0 + sim.AscentLag).Normalized;
                        Assert.Less(Math.Abs(Vec3d.Dot(pad, sim.ParkingOrbit(l).Normal(l.t0))), 0.01, which + ": the pad is under the orbit at lift-off");
                        Assert.Less((sim.ParkingOrbit(l).PositionAt(l.ascentEnd, k) - sim.TransferOrbit(l).PositionAt(l.ascentEnd, k)).Length, 1e-9, which);

                        // From the Earth's gravity into the Moon's: same place, same velocity.
                        sim.TransferOrbit(l).StateAt(l.arrivalTime, k, out Vec3d p, out Vec3d v);
                        sim.Moon.StateAt(l.arrivalTime, out Vec3d mp, out Vec3d mv);
                        Assert.AreEqual(sim.Moon.SphereOfInfluence, (p - mp).Length, 1e-6, which);
                        path.At(l.arrivalTime, out Vec3d q, out Vec3d w, out _);
                        Assert.Less((p - mp - q).Length, 1e-7, which);
                        Assert.Less((v - mv - w).Length, 1e-7, which);

                        foreach (double t in new[] { path.CaptureTime, path.DropTime, path.BrakingTime })
                        {
                            path.At(t - 1e-6, out Vec3d before, out _, out _);
                            path.At(t + 1e-6, out Vec3d after, out _, out _);
                            Assert.Less((before - after).Length, 1e-5, which + ": no jump");
                        }
                        Assert.AreEqual(LunarPath.OrbitKm, (path.OrbitRadius - sim.Moon.Radius) * PhysicsConstants.EarthRadiusKm, 0.1, which + ": height of its orbit");
                        for (double t = path.EntryTime; t < path.LandTime; t += 0.05) Assert.GreaterOrEqual(path.HeightAt(t), -1e-9, which + ": above the ground");
                        path.At(path.LandTime, out q, out w, out Vec3d nose);
                        Vec3d site = sim.MoonSite(b, path.LandTime);
                        Assert.Less((q - site * sim.Moon.Radius).Length * PhysicsConstants.EarthRadiusKm, 0.001, which + ": lands on the spot");
                        Assert.Less(w.Length, 1e-6, which + ": softly");
                        Assert.Greater(Vec3d.Dot(nose, site), 0.99, which + ": upright");
                    }
                var cheap = sim.PlanMoonFlight(0, MissionPriority.Cheapest);
                var fast = sim.PlanMoonFlight(0, MissionPriority.Fastest);
                Assert.Less(cheap.TotalDv, fast.TotalDv);
                Assert.Less(fast.flight.landTime, cheap.flight.landTime);
                Assert.Greater(cheap.flight.landTime - cheap.flight.t0, 550);
                Assert.Less(fast.flight.landTime - fast.flight.t0, 500);
                UnityEngine.Object.DestroyImmediate(_config);
            }
            _config = null;
        }

        [Test]
        public void MoonFlights_TheCheapestIsCheaper_AndTheFastestSooner()
        {
            for (double start = 0; start < 3700; start += 170) // at some of these times the best window has the Moon nearly above the pad
            {
                var sim = SimWithMoon(start);
                for (int b = 0; b < _config.moonBuildings.Length; b++)
                {
                    var cheap = sim.PlanMoonFlight(b, MissionPriority.Cheapest);
                    var fast = sim.PlanMoonFlight(b, MissionPriority.Fastest);
                    Assert.Less(cheap.TotalDv, fast.TotalDv, "at " + start);
                    Assert.Less(fast.flight.landTime, cheap.flight.landTime, "at " + start);
                    Assert.Less(sim.GetMoonCost(b, cheap.TotalDv), 1.05 * _config.moonBuildings[b].CostForLevel(0), "at " + start);
                    Assert.Greater(cheap.flight.t0, start + 5, "time to order it");
                }
            }
        }

        [Test]
        public void MoonCargo_AddsItsBonusWhenItLands()
        {
            var sim = SimWithMoon();
            int ice = Array.FindIndex(_config.moonBuildings, b => b.effect == UpgradeEffect.LaunchCostMultiplier);
            var plan = sim.PlanMoonFlight(ice, MissionPriority.Fastest);
            double money = sim.State.money, cost = sim.GetMoonCost(ice, plan.TotalDv), launch = sim.GetLaunchCost(0);
            Assert.IsTrue(sim.SendMoonCargo(plan));
            Assert.AreEqual(money - cost, sim.State.money, 1e-3);
            Assert.IsNull(sim.PlanMoonFlight(ice, MissionPriority.Cheapest), "one ship per site");
            Assert.AreEqual(0, sim.GetInFlightCount(0) + sim.GetInFlightCount(1) + sim.GetInFlightCount(2), "cargo ships do not take satellite slots");

            var l = plan.flight;
            sim.Advance(l.ascentEnd - sim.State.simTime + 0.2);
            Assert.AreEqual(1, Count(sim, ObjectKind.Rocket));
            foreach (var o in sim.State.objects)
                if (o.kind == ObjectKind.Booster) Assert.Less(o.orbit.Apoapsis, 1.5, "the first stage stays in the low orbit");
            sim.Advance(l.arrivalTime - sim.State.simTime + 0.2);
            Assert.AreEqual(0, Count(sim, ObjectKind.Rocket), "gone from Earth orbit");
            Assert.AreEqual(0, Count(sim, ObjectKind.Fairing));
            Assert.AreEqual(1, sim.State.launches.Count);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.MoonReached));
            Assert.AreEqual(launch, sim.GetLaunchCost(0), 1e-6, "no bonus before it lands");
            sim.Advance(l.landTime - sim.State.simTime + 0.2);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.MoonLanding));
            Assert.AreEqual(0, sim.State.launches.Count);
            Assert.AreEqual(1, sim.GetMoonLevel(ice));
            Assert.AreEqual(launch * (1 - _config.moonBuildings[ice].valuePerLevel), sim.GetLaunchCost(0), 1e-6 * launch);
            Assert.Greater(sim.PlanMoonFlight(ice, MissionPriority.Cheapest).building, -1, "the next level can follow");
            Assert.Greater(sim.GetMoonCost(ice, plan.TotalDv), 2 * cost);
            sim.State.moonBase[ice].level = _config.moonBuildings[ice].maxLevel;
            Assert.IsNull(sim.PlanMoonFlight(ice, MissionPriority.Cheapest), "fully built");
        }

        [Test]
        public void MoonCargo_LostToDebris_CanBeReplaced()
        {
            var sim = SimWithMoon();
            var plan = sim.PlanMoonFlight(1, MissionPriority.Fastest);
            Assert.IsTrue(sim.SendMoonCargo(plan));
            sim.Advance(plan.flight.ascentEnd - sim.State.simTime + 0.2);
            sim.State.shells[0].untracked[0] = sim.State.shells[0].untracked[1] = sim.State.shells[0].untracked[2] = 1e8; // a wall of debris in LEO
            sim.Advance(0.5);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.MoonCargoLost));
            Assert.AreEqual(0, CountEvents(sim, 0, SimEventType.LaunchLost));
            Assert.AreEqual(0, sim.State.launches.Count);
            Assert.AreEqual(0, sim.GetMoonLevel(1));
            Assert.IsTrue(sim.CanBuildOnMoon(1), "another ship can be sent");
        }

        [Test]
        public void MoonCargo_LandsWhileOffline()
        {
            var sim = SimWithMoon();
            Assert.IsTrue(sim.SendMoonCargo(sim.PlanMoonFlight(2, MissionPriority.Cheapest)));
            sim.SimulateOffline(3600);
            Assert.AreEqual(1, sim.GetMoonLevel(2));
            Assert.AreEqual(0, sim.State.launches.Count);
        }

        [Test]
        public void FarSideRadar_LowersTheDebrisRisk_EvenWithEveryUpgrade()
        {
            var sim = SimWithMoon(0, s =>
            {
                for (int i = 0; i < _config.upgrades.Length; i++) s.upgrades[i].level = _config.upgrades[i].maxLevel;
                s.shells[0].untracked[0] = 500;
                AddSatellites(s, 10, 0, _config.shells[0].ringRadius);
            });
            int radar = Array.FindIndex(_config.moonBuildings, b => b.effect == UpgradeEffect.HitReduction);
            double before = sim.Mods.AvoidChance;
            Assert.AreEqual(sim.Mods.dodgeChance, before, 1e-12, "no radar, no change");
            sim.State.moonBase[radar].level = 2;
            sim.Mods.Recompute(_config, sim.State);
            double through = Math.Pow(1 - _config.moonBuildings[radar].valuePerLevel, 2);
            Assert.AreEqual((1 - before) * through, 1 - sim.Mods.AvoidChance, 1e-12);
        }

        [Test]
        public void Version3Save_DropsOldAsteroidsAndTheirShips()
        {
            var sim = NewSim(TestConfigs.Default(), s =>
            {
                s.version = 3;
                s.asteroids.Add(new Asteroid { id = 5, orbit = new OrbitalElements { a = 2, i = 0.5 }, arrival = -10, departure = 100, entryFactor = 1.5 });
                s.objects.Add(new SpaceObject { id = 6, kind = ObjectKind.Rocket, orbit = new OrbitalElements { a = 1.5, e = 0.2, i = 0.5 }, launchId = 7 });
                s.objects.Add(new SpaceObject { id = 8, kind = ObjectKind.DeadSatellite, orbit = new OrbitalElements { a = 1.12, i = 0.5 } });
                s.launches.Add(new LaunchRecord { id = 7, rocketId = 6, phase = 1, targetAsteroid = 5, apogeeRadius = 2, arrivalTime = 50 });
                s.nextId = 9;
            });
            Assert.AreEqual(GameState.CurrentVersion, sim.State.version);
            Assert.AreEqual(0, sim.State.asteroids.Count);
            Assert.AreEqual(0, sim.State.launches.Count);
            Assert.AreEqual(1, sim.State.objects.Count, "the ship went with it");
            Assert.AreEqual(1, sim.State.objects[0].ballistic, "dead satellites now feel drag");
            sim.Advance(5);
        }

        // ------------------------------------------------------------------ balance regression

        [Test]
        public void BalanceTargets_AreMet()
        {
            _config = TestConfigs.Default();
            var (dirty, cleans, edges) = BalanceTargets.Run(_config);
            var clean = cleans[0];
            string report = BalanceSimulator.FormatReport(_config, new[] { dirty, clean, edges[0] }) + BalanceTargets.Evaluate(dirty, cleans, edges);
            Assert.IsTrue(BalanceTargets.EarlyLaunchesRewarding(dirty), report);
            Assert.IsTrue(BalanceTargets.CrowdingVisibleAt5Min(dirty, clean), report);
            Assert.IsTrue(BalanceTargets.DirtyRunawayNear15Min(dirty), report);
            Assert.IsTrue(BalanceTargets.CleanAvoidsRunaway(clean), report);
            Assert.IsTrue(BalanceTargets.CleanOutEarnsLongTerm(dirty, clean), report);
            Assert.IsTrue(BalanceTargets.EdgeRidingViable(dirty, cleans, edges), report);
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
            baseIncome = sim.GetSatelliteCount(0) * cfg.shells[0].incomePerSatellite; // all in the basic plane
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
            var cfg = SureShot(TestConfigs.Default());
            int salvage = cfg.FindUpgradeIndex("salvage");
            Assert.GreaterOrEqual(salvage, 0);
            var sim = NewSim(cfg, s =>
            {
                s.money = 10000;
                s.objects.Add(new SpaceObject { id = 1, kind = ObjectKind.DeadSatellite, shell = 1, mass = 500, radius = 0.008,
                    orbit = new OrbitalElements { a = 4.1644, i = 0.5 }, born = -10 });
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
            Assert.AreEqual(cfg.rideshareSatellites, sim.GetInFlightCount(0), "the crowding fee counts every payload");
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

        [Test]
        public void PlanesAndPowerModules_RaiseIncome()
        {
            var cfg = TestConfigs.Default();
            var sim = NewSim(cfg, s =>
            {
                AddSatellites(s, 3, 1, 4.1644);
                s.objects[1].family = 2;
                s.objects[2].mods = (int)(LaunchMod.SolarPanels | LaunchMod.IonDrive);
            });
            double one = cfg.shells[1].incomePerSatellite;
            Assert.AreEqual(one, sim.GetSatelliteIncome(sim.State.objects[0]), 1e-9);
            Assert.AreEqual(one * cfg.shells[1].PlaneIncome(2), sim.GetSatelliteIncome(sim.State.objects[1]), 1e-9);
            Assert.Greater(cfg.shells[1].PlaneIncome(2), 1, "the harder plane pays more");
            Assert.AreEqual(one * (1 + cfg.solarPanelsIncome) * (1 + cfg.ionDriveIncome), sim.GetSatelliteIncome(sim.State.objects[2]), 1e-9);
            double sum = 0;
            foreach (var o in sim.State.objects) sum += sim.GetSatelliteIncome(o);
            Assert.AreEqual(sum, sim.GetShellIncome(1), 1e-9, "the band earns what its satellites earn");
        }

        // ------------------------------------------------------------------ satellite modules

        /// <summary>One MEO satellite (no drag, no debris) with the given modules.</summary>
        private static void OneSatellite(GameState s, int mods, double life = 100)
        {
            var el = new OrbitalElements { a = 4.1644, e = 0, i = 0.5, raan = 0, argp = 0, m0 = 0, epoch = 0 };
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
            sim.Advance(16);
            sim.ToggleLaunchMod(LaunchMod.Rideshare);
            sim.Launch(0);
            sim.Advance(16);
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
            sim.Advance(16);
            SpaceObject sat = null;
            foreach (var o in sim.State.objects) if (o.kind == ObjectKind.Satellite) sat = o;
            Assert.IsTrue(sat.ShieldOn);
            Assert.IsTrue(LaunchMods.Has(sat.mods, LaunchMod.SolarPanels));
            Assert.Greater(sim.GetLifeFraction(sat), 0.9);
            Assert.LessOrEqual(sim.GetLifeFraction(sat), 1);
        }

        // ------------------------------------------------------------------ collision warnings

        /// <summary>A round MEO orbit (no drag, no small debris) that crosses the equator at time <paramref name="at"/>. Two of
        /// them with different inclinations meet there.</summary>
        private static OrbitalElements Crossing(double inclination, double at, double raan) =>
            new OrbitalElements { a = 4.1644, i = inclination, raan = raan, epoch = at };

        /// <summary>Satellite <paramref name="id"/> with a dead one (id + 100) that will hit it at time <paramref name="at"/>.</summary>
        private static void OnCollisionCourse(GameState s, int id, double at, double raan = 0, int mods = 0, double life = 1000)
        {
            s.objects.Add(new SpaceObject { id = id, kind = ObjectKind.Satellite, orbit = Crossing(0.5, at, raan), shell = 1, mass = 500, radius = 0.003,
                lifespan = 1000, expiry = life, born = -100, mods = mods });
            s.objects.Add(new SpaceObject { id = id + 100, kind = ObjectKind.DeadSatellite, orbit = Crossing(1.6, at, raan), shell = 1, mass = 500, radius = 0.003, born = -100 });
            s.nextId = 1000;
        }

        [Test]
        public void CollisionWarning_ComesInTime_AndTellsWhatHappens()
        {
            var sim = NewSim(TestConfigs.Default(), s => OnCollisionCourse(s, 1, 30));
            while (sim.Warnings.Count == 0 && sim.State.simTime < 40) sim.Tick();
            Assert.AreEqual(1, sim.Warnings.Count);
            var w = sim.Warnings[0];
            Assert.AreEqual(1, w.satellite.id);
            Assert.AreEqual(101, w.threat.id);
            Assert.AreEqual(30, w.time, 0.2);
            Assert.AreEqual(_config.warningTime, w.time - sim.State.simTime, 0.2, "the full warning time ahead");
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.CollisionWarning));

            // Nobody acts: it happens just as announced.
            while (sim.GetSatelliteCount(1) > 0 && sim.State.simTime < 40) sim.Tick();
            Assert.AreEqual(w.time, sim.State.simTime, 0.15);
            Assert.AreEqual(0, sim.Warnings.Count);
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.CollisionWarning), "warned once");
        }

        [Test]
        public void CollisionWarning_NotForSatellitesThatWillBeGone()
        {
            var sim = NewSim(TestConfigs.Default(), s => OnCollisionCourse(s, 1, 30, 0, 0, 25));
            sim.Advance(24);
            Assert.AreEqual(0, CountEvents(sim, 0, SimEventType.CollisionWarning), "its life ends before the hit");
        }

        [Test]
        public void Dodge_AvoidsTheHit_CostsLife_AndReturnsToItsOrbit()
        {
            var sim = NewSim(TestConfigs.Default(), s => OnCollisionCourse(s, 1, 30));
            sim.Advance(15);
            var sat = sim.Warnings[0].satellite;
            double expiry = sat.expiry, a = sat.orbit.a, money = sim.State.money;
            Assert.IsTrue(sim.Dodge(1));
            Assert.AreEqual(0, sim.Warnings.Count);
            Assert.AreEqual(expiry - 1000 * _config.dodgeLifeCost, sat.expiry, 1e-9);
            Assert.AreEqual(money, sim.State.money, "fuel, not money");
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.Dodge));
            sim.Advance(sat.orbit.Period + 5);
            Assert.AreEqual(1, sim.GetSatelliteCount(1));
            Assert.IsTrue(sim.TryGetObject(101, out _), "both passed unharmed");
            Assert.AreEqual(a, sat.orbit.a, 0.02 * a);
            Assert.Less(sat.orbit.e, 1e-3, "round again");
            Assert.AreEqual(0, sat.stationAt);
        }

        [Test]
        public void Dodge_NeedsLifeLeft()
        {
            var sim = NewSim(TestConfigs.Default(), s => OnCollisionCourse(s, 1, 30, 0, 0, 100));
            sim.Advance(15); // 85 of 1000 left, a dodge takes 100
            Assert.AreEqual(1, sim.Warnings.Count);
            Assert.IsFalse(sim.CanDodge(sim.Warnings[0].satellite));
            Assert.IsFalse(sim.Dodge(1));
            Assert.AreEqual(1, sim.Warnings.Count);
            Assert.IsFalse(sim.Dodge(101), "debris cannot");
            Assert.IsFalse(sim.Dodge(77), "no such satellite");
        }

        [Test]
        public void PullDown_PaysToRemoveTheThreat()
        {
            var sim = NewSim(TestConfigs.Default(), s => OnCollisionCourse(s, 1, 30));
            sim.Advance(15);
            var threat = sim.Warnings[0].threat;
            double cost = sim.GetPullDownCost(threat);
            Assert.AreEqual(sim.GetLaunchCost(1, threat.family, 0) * _config.pullDownCost, cost, 1e-9);
            sim.State.money = cost * 0.5;
            Assert.IsFalse(sim.PullDown(101), "not enough money");
            sim.State.money = cost * 1.5;
            Assert.IsTrue(sim.PullDown(101));
            Assert.AreEqual(cost * 0.5, sim.State.money, 1e-6);
            Assert.AreEqual(0, sim.Warnings.Count);
            Assert.IsFalse(sim.CanPullDown(threat), "already falling");
            Assert.IsFalse(sim.PullDown(101));
            Assert.IsFalse(sim.PullDown(1), "not a working satellite");
            sim.Advance(60);
            Assert.AreEqual(1, sim.GetSatelliteCount(1));
            Assert.IsFalse(sim.TryGetObject(101, out _), "burned up");
        }

        [Test]
        public void Shield_HoldsAgainstALargeObject()
        {
            var cfg = TestConfigs.Default();
            cfg.shieldSatelliteSaveChance = 1;
            var sim = NewSim(cfg, s => OnCollisionCourse(s, 1, 30));
            sim.Advance(15);
            Assert.IsTrue(sim.UseModule(1, LaunchMod.Shield), "fitted after the warning");
            Assert.AreEqual(1, sim.Warnings.Count, "it will still be hit");
            sim.Advance(16);
            Assert.AreEqual(1, sim.GetSatelliteCount(1));
            Assert.AreEqual(1, CountEvents(sim, 0, SimEventType.ShieldHit));
        }

        [Test]
        public void CollisionAvoidance_DodgesByItself_SoManyAMinute()
        {
            // Three hits, 8 seconds apart.
            foreach (var (level, dodged) in new[] { (0, 0), (1, 1), (4, 3) })
            {
                var sim = WithUpgrade("avoidance", level, s => { for (int i = 0; i < 3; i++) OnCollisionCourse(s, i + 1, 24 + 8 * i, i); });
                sim.Advance(45);
                Assert.AreEqual(dodged, CountEvents(sim, 0, SimEventType.Dodge));
                Assert.AreEqual(dodged, sim.GetSatelliteCount(1));
                TearDown();
            }
        }

        [Test]
        public void Cleanup_TakesWhatIsAboutToHitFirst()
        {
            var sim = NewSim(SureShot(TestConfigs.Default()), s =>
            {
                for (int i = 0; i < 40; i++)
                    s.objects.Add(new SpaceObject { id = 200 + i, kind = ObjectKind.Fragment, orbit = new OrbitalElements { a = 4.3 + i * 0.01, i = 1, m0 = i }, shell = 1, mass = 100, radius = 0.003, born = -100 });
                OnCollisionCourse(s, 1, 30);
            });
            sim.Advance(15);
            Assert.AreEqual(1, sim.Warnings.Count);
            Assert.IsTrue(sim.Clean(1));
            sim.Tick();
            Assert.IsFalse(sim.TryGetObject(101, out _), "the one on its way to the satellite, out of 41");
            Assert.AreEqual(0, sim.Warnings.Count);
        }

        [Test]
        public void LaunchesStagesAndRetiredSatellites_NeverHitWithoutWarning()
        {
            var cfg = TestConfigs.Default();
            foreach (var shell in cfg.shells) shell.satelliteLifespan = 40; // plenty of them die, too
            cfg.maxCollisionsPerTick = 100;
            var sim = NewSim(cfg);
            var due = new Dictionary<int, double>();
            int warnings = 0, hits = 0;
            long cursor = sim.Events.Head;
            for (int i = 0; i < 4000; i++)
            {
                sim.Launch(0);
                foreach (var shell in sim.State.shells) Array.Clear(shell.untracked, 0, shell.untracked.Length); // large objects only
                sim.Tick();
                for (; cursor < sim.Events.Head; cursor++)
                {
                    var e = sim.Events.Get(cursor);
                    if (e.type == SimEventType.CollisionWarning)
                    {
                        warnings++;
                        if ((ObjectKind)e.flags != ObjectKind.Fragment) Assert.Greater(e.value, cfg.warningTime - 0.25, "a " + (ObjectKind)e.flags + " came without warning");
                        due[e.id] = e.time + e.value;
                    }
                    else if (e.type == SimEventType.SatelliteDestroyed && e.id2 > 0)
                    {
                        hits++;
                        Assert.IsTrue(due.TryGetValue(e.id, out double at), "every large hit was announced");
                        Assert.AreEqual(at, e.time, 0.25);
                    }
                    Assert.AreNotEqual(SimEventType.LaunchLost, e.type, "nothing large is in a rocket's way");
                }
            }
            Assert.Greater(warnings, 3);
            Assert.Greater(hits, 3);
        }

        [Test]
        public void Warnings_StopOffline_AndComeBack()
        {
            var sim = NewSim(TestConfigs.Default(), s => OnCollisionCourse(s, 1, 30));
            sim.Advance(12);
            Assert.AreEqual(1, sim.Warnings.Count);
            sim.SimulateOffline(3);
            Assert.AreEqual(0, sim.Warnings.Count, "nothing collides offline");
            sim.Tick();
            Assert.AreEqual(1, sim.Warnings.Count);
            Assert.AreEqual(30, sim.Warnings[0].time, 0.2);
        }

        [Test]
        public void SmallDebrisLosses_AreWhatTheBandCardSays()
        {
            var sim = NewSim(TestConfigs.Default(), s =>
            {
                s.shells[0].untracked[0] = s.shells[0].untracked[2] = 1500;
                for (int i = 0; i < 400; i++)
                    s.objects.Add(new SpaceObject { id = i + 1, kind = ObjectKind.Satellite, shell = 0, mass = 500, radius = 0.008, expiry = 1e9, born = -10,
                        mods = i < 200 ? (int)LaunchMod.Shield : 0, orbit = new OrbitalElements { a = 1.12, i = 0.5, raan = i * 0.3, m0 = i } });
                s.nextId = 1000;
            });
            double expected = 0;
            int lost = 0;
            long cursor = sim.Events.Head;
            for (int i = 0; i < 200; i++)
            {
                sim.Tick();
                expected += sim.GetSmallDebrisLossesPerMinute(0) / 60 * sim.TickInterval;
                for (; cursor < sim.Events.Head; cursor++)
                    if (sim.Events.Get(cursor).type == SimEventType.SatelliteDestroyed && sim.Events.Get(cursor).id2 == 0) lost++;
            }
            Assert.Greater(expected, 30);
            Assert.AreEqual(expected, lost, 4 * Math.Sqrt(expected), "within what chance allows");
        }
    }
}
