using System.IO;
using NUnit.Framework;
using Orbital.Core;
using Orbital.Simulation;
using UnityEngine;

namespace Orbital.Tests
{
    public class SaveSystemTests
    {
        private GameConfig _config;
        private string _path;

        [SetUp]
        public void SetUp()
        {
            _config = ScriptableObject.CreateInstance<GameConfig>();
            _path = Path.Combine(Path.GetTempPath(), "orbital_test_" + System.Guid.NewGuid().ToString("N") + ".json");
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_config);
            if (File.Exists(_path)) File.Delete(_path);
        }

        private GameState PlayedState()
        {
            var state = GameState.CreateNew(_config);
            state.money = 5000;
            var sim = new SimulationService(_config, state);
            sim.Launch(0);
            sim.Advance(16);
            // A satellite with a shield that is switched off again.
            var sat = state.objects.Find(o => o.kind == ObjectKind.Satellite);
            Assert.IsTrue(sim.UseModule(sat.id, LaunchMod.Shield));
            Assert.IsTrue(sim.UseModule(sat.id, LaunchMod.Shield));
            Assert.IsTrue(sat.shieldOff);
            sim.SelectFamily(2);
            sim.ToggleLaunchMod(LaunchMod.Shield);
            sim.ToggleLaunchMod(LaunchMod.DeorbitKit);
            sim.ToggleLaunchMod(LaunchMod.ReusableBooster); // still on its way home when saved
            sim.Launch(0);
            sim.BuyUpgrade(_config.FindUpgradeIndex("launch_cooldown"));
            sim.SelectShell(1);
            sim.Advance(12.3);
            // A mining ship on its way to an asteroid.
            state.asteroidTimer = 0;
            sim.Advance(1);
            state.launchCooldown = 0;
            Assert.IsTrue(sim.LaunchMission(sim.PlanMission(state.asteroids[0], MissionPriority.Fastest)));
            // A building on the Moon, and a cargo ship flying past the edge of its gravity.
            state.moonOpen = true;
            state.moonBase[0].level = 2;
            state.money = 1e12;
            state.launchCooldown = 0;
            Assert.IsTrue(sim.SendMoonCargo(sim.PlanMoonFlight(1, MissionPriority.Fastest)));
            sim.Advance(0.5);
            state.lastSaveUnixSeconds = 1700000000;
            return state;
        }

        [Test]
        public void Json_RoundTrip_PreservesState()
        {
            var original = PlayedState();
            var loaded = SaveSystem.FromJson(SaveSystem.ToJson(original));
            AssertEquivalent(original, loaded);
        }

        [Test]
        public void File_RoundTrip_PreservesState()
        {
            var original = PlayedState();
            Assert.IsTrue(SaveSystem.TrySave(original, _path));
            Assert.IsTrue(SaveSystem.TryLoad(out var loaded, _path));
            AssertEquivalent(original, loaded);
        }

        [Test]
        public void LoadedState_ContinuesIdentically()
        {
            // Determinism: a saved+loaded game evolves exactly like the original (RNG state is saved).
            var a = PlayedState();
            var b = SaveSystem.FromJson(SaveSystem.ToJson(a));
            var simA = new SimulationService(_config, a);
            var simB = new SimulationService(_config, b);
            simA.Advance(120);
            simB.Advance(120);
            Assert.AreEqual(a.money, b.money, 1e-6);
            Assert.AreEqual(a.shells[0].UntrackedTotal, b.shells[0].UntrackedTotal, 1e-9);
            Assert.AreEqual(a.objects.Count, b.objects.Count);
            Assert.AreEqual(a.rngState, b.rngState);
        }

        [Test]
        public void MoonCargo_LandsAtTheSameTime_WhenLoadedOnTheWay()
        {
            var a = PlayedState();
            var ship = a.launches.Find(l => l.IsLunar);
            var simA = new SimulationService(_config, a);
            simA.Advance(ship.leaveTime + 1 - a.simTime); // in orbit round the Moon
            var b = SaveSystem.FromJson(SaveSystem.ToJson(a));
            var simB = new SimulationService(_config, b);
            var copy = b.launches.Find(l => l.IsLunar);
            Assert.AreEqual(3, copy.phase);
            simA.MoonShipAt(ship, a.simTime + 3, out var p, out _, out _);
            simB.MoonShipAt(copy, a.simTime + 3, out var q, out _, out _);
            Assert.Less((p - q).Length, 1e-9);
            simB.Advance(ship.landTime - b.simTime + 0.2);
            Assert.AreEqual(1, b.moonBase[1].level);
        }

        [Test]
        public void OlderSave_StartsWithAnEmptyMoon()
        {
            var state = PlayedState();
            state.moonBase = null;
            state.moonOpen = false;
            state.launches.RemoveAll(l => l.IsLunar);
            foreach (var l in state.launches) l.moonCargo = null;
            var loaded = SaveSystem.FromJson(SaveSystem.ToJson(state));
            var sim = new SimulationService(_config, loaded);
            Assert.AreEqual(_config.moonBuildings.Length, loaded.moonBase.Count);
            sim.Advance(5);
            Assert.AreEqual(0, sim.GetMoonLevel(0));
        }

        [Test]
        public void Load_MissingOrCorruptFile_ReturnsFalse()
        {
            Assert.IsFalse(SaveSystem.TryLoad(out _, _path));
            File.WriteAllText(_path, "{ not json");
            Assert.IsFalse(SaveSystem.TryLoad(out _, _path), "corrupt JSON is reported as no save (warning logged)");
        }

        [Test]
        public void Normalize_HandlesConfigChanges()
        {
            var state = PlayedState();
            state.upgrades.Insert(0, new UpgradeLevel { id = "removed_upgrade", level = 3 });
            state.upgrades.RemoveAt(state.upgrades.Count - 1);
            state.Normalize(_config);
            Assert.AreEqual(_config.upgrades.Length, state.upgrades.Count);
            for (int i = 0; i < _config.upgrades.Length; i++)
                Assert.AreEqual(_config.upgrades[i].id, state.upgrades[i].id);
            Assert.AreEqual(1, state.upgrades[_config.FindUpgradeIndex("launch_cooldown")].level);
        }

        private static void AssertEquivalent(GameState a, GameState b)
        {
            Assert.IsNotNull(b);
            Assert.AreEqual(a.version, b.version);
            Assert.AreEqual(a.money, b.money, 1e-6);
            Assert.AreEqual(a.totalEarned, b.totalEarned, 1e-6);
            Assert.AreEqual(a.simTime, b.simTime, 1e-6);
            Assert.AreEqual(a.lastSaveUnixSeconds, b.lastSaveUnixSeconds);
            Assert.AreEqual(a.selectedShell, b.selectedShell);
            Assert.AreEqual(a.launchCooldown, b.launchCooldown, 1e-6);
            Assert.AreEqual(a.rngState, b.rngState);
            Assert.AreEqual(a.launchMods, b.launchMods);
            Assert.AreEqual(a.shells.Length, b.shells.Length);
            for (int i = 0; i < a.shells.Length; i++)
            {
                CollectionAssert.AreEqual(a.shells[i].untracked, b.shells[i].untracked);
                Assert.AreEqual(a.shells[i].totalLaunches, b.shells[i].totalLaunches);
                Assert.AreEqual(a.shells[i].runaway, b.shells[i].runaway);
            }
            Assert.AreEqual(a.selectedFamily, b.selectedFamily);
            Assert.AreEqual(a.nextId, b.nextId);
            Assert.AreEqual(a.objects.Count, b.objects.Count);
            for (int k = 0; k < a.objects.Count; k++)
            {
                var x = a.objects[k]; var y = b.objects[k];
                Assert.AreEqual(x.id, y.id);
                Assert.AreEqual(x.kind, y.kind);
                Assert.AreEqual(x.mods, y.mods);
                Assert.AreEqual(x.orbit.a, y.orbit.a);
                Assert.AreEqual(x.orbit.m0, y.orbit.m0);
                Assert.AreEqual(x.orbit.raan, y.orbit.raan);
                Assert.AreEqual(x.expiry, y.expiry);
                Assert.AreEqual(x.lifespan, y.lifespan);
                Assert.AreEqual(x.shieldOff, y.shieldOff);
            }
            Assert.AreEqual(a.launches.Count, b.launches.Count);
            for (int k = 0; k < a.launches.Count; k++)
            {
                Assert.AreEqual(a.launches[k].targetAsteroid, b.launches[k].targetAsteroid);
                Assert.AreEqual(a.launches[k].coast, b.launches[k].coast);
                Assert.AreEqual(a.launches[k].apogeeRadius, b.launches[k].apogeeRadius);
                Assert.AreEqual(a.launches[k].landTime, b.launches[k].landTime);
                Assert.AreEqual(a.launches[k].payout, b.launches[k].payout);
                Assert.AreEqual(a.launches[k].IsLunar, b.launches[k].IsLunar);
                Assert.AreEqual(a.launches[k].meetRadius, b.launches[k].meetRadius);
                Assert.AreEqual(a.launches[k].arrivalTime, b.launches[k].arrivalTime);
            }
            Assert.AreEqual(1, a.homebound.Count);
            Assert.AreEqual(a.homebound.Count, b.homebound.Count);
            for (int k = 0; k < a.homebound.Count; k++)
            {
                Assert.AreEqual(a.homebound[k].landTime, b.homebound[k].landTime);
                Assert.AreEqual(a.homebound[k].flight.ascentEnd, b.homebound[k].flight.ascentEnd);
            }
            Assert.AreEqual(a.asteroids.Count, b.asteroids.Count);
            for (int k = 0; k < a.asteroids.Count; k++)
            {
                Assert.AreEqual(a.asteroids[k].id, b.asteroids[k].id);
                Assert.AreEqual(a.asteroids[k].orbit.a, b.asteroids[k].orbit.a);
                Assert.AreEqual(a.asteroids[k].arrival, b.asteroids[k].arrival);
                Assert.AreEqual(a.asteroids[k].diameter, b.asteroids[k].diameter);
                Assert.AreEqual(a.asteroids[k].mined, b.asteroids[k].mined);
            }
            Assert.AreEqual(a.asteroidTimer, b.asteroidTimer);
            Assert.AreEqual(a.asteroidRngState, b.asteroidRngState);
            Assert.AreEqual(a.moonOpen, b.moonOpen);
            Assert.AreEqual(a.moonBase.Count, b.moonBase.Count);
            for (int i = 0; i < a.moonBase.Count; i++)
            {
                Assert.AreEqual(a.moonBase[i].id, b.moonBase[i].id);
                Assert.AreEqual(a.moonBase[i].level, b.moonBase[i].level);
            }
            Assert.AreEqual(a.upgrades.Count, b.upgrades.Count);
            for (int i = 0; i < a.upgrades.Count; i++)
            {
                Assert.AreEqual(a.upgrades[i].id, b.upgrades[i].id);
                Assert.AreEqual(a.upgrades[i].level, b.upgrades[i].level);
            }
        }
    }
}
