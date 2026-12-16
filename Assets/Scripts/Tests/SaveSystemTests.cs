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
            sim.Advance(5);
            sim.ToggleLaunchMod(LaunchMod.Shield);
            sim.ToggleLaunchMod(LaunchMod.DeorbitKit);
            sim.Launch(0);
            sim.BuyUpgrade(_config.FindUpgradeIndex("launch_cooldown"));
            sim.SelectShell(1);
            sim.Advance(3.3);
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
            Assert.AreEqual(a.shells[0].debris, b.shells[0].debris, 1e-6);
            Assert.AreEqual(a.rngState, b.rngState);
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
                Assert.AreEqual(a.shells[i].debris, b.shells[i].debris, 1e-6);
                Assert.AreEqual(a.shells[i].totalLaunches, b.shells[i].totalLaunches);
                Assert.AreEqual(a.shells[i].runaway, b.shells[i].runaway);
                Assert.AreEqual(a.shells[i].satelliteExpiry.Count, b.shells[i].satelliteExpiry.Count);
                for (int k = 0; k < a.shells[i].satelliteExpiry.Count; k++)
                    Assert.AreEqual(a.shells[i].satelliteExpiry[k], b.shells[i].satelliteExpiry[k], 1e-6);
                CollectionAssert.AreEqual(a.shells[i].satelliteMods, b.shells[i].satelliteMods);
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
