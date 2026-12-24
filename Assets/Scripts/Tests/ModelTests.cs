using NUnit.Framework;
using Orbital.Core;
using Orbital.View;
using UnityEngine;

namespace Orbital.Tests
{
    /// <summary>The models from Blender arrive in the game whole, the right way round, at the right size, and light enough.</summary>
    public class ModelTests
    {
        private static readonly string[] InTwoSizes =
        {
            "Satellite0", "Satellite1", "Satellite2", "Satellite3", "DeadSatellite0", "DeadSatellite1", "DeadSatellite2", "DeadSatellite3",
            "HunterShip", "DeadHunterShip", "GunHunterShip", "DeadGunHunterShip", "SweeperShip", "DeadSweeperShip",
            "Rocket", "RocketWithBoosters", "SideBooster", "Booster", "BoosterWings", "UpperStage", "Fairing", "CargoLander"
        };
        private static readonly string[] InOneSize = { "Fragment", "GroundLaser1", "GroundLaser2", "GroundLaser3", "GroundLaser4", "GroundLaserBarrel" };

        private static int Triangles(Mesh mesh) => mesh.triangles.Length / 3;

        [Test]
        public void EveryModelIsThereWithItsColours([ValueSource(nameof(InTwoSizes))] string name)
        {
            foreach (bool map in new[] { false, true }) Check(name, map);
        }

        [Test]
        public void ModelsInOneSizeAreThere([ValueSource(nameof(InOneSize))] string name) => Check(name, false);

        private static void Check(string name, bool map)
        {
            var mesh = ShipModels.Load(name, map); // logs an error, which fails the test, if it is missing
            Assert.AreEqual(mesh.vertexCount, mesh.colors.Length, name + ": a colour in every vertex");
            Assert.AreEqual(mesh.vertexCount, mesh.normals.Length, name + ": a normal in every vertex");
        }

        [Test]
        public void EveryLevelOfTheMoonBaseHasAModelAndAddsToIt()
        {
            var config = TestConfigs.Default();
            foreach (MoonBuildingDefinition building in config.moonBuildings)
            {
                int before = 0;
                for (int level = 1; level <= building.maxLevel; level++)
                {
                    string name = building.id + level;
                    Check(name, false);
                    var mesh = ShipModels.Load(name);
                    Assert.Greater(Triangles(mesh), before, name + ": something new to see");
                    Assert.Less(Triangles(mesh), 8000, name);
                    Assert.AreEqual(-0.108f, mesh.bounds.min.y, 0.01f, name + ": reaches the ground where it curves away");
                    Assert.Less(mesh.bounds.max.x, 0.75f, name + ": stays on its plot");
                    before = Triangles(mesh);
                }
            }
            Object.DestroyImmediate(config);
        }

        [Test]
        public void MapVersionsAreLight([ValueSource(nameof(InTwoSizes))] string name)
        {
            Assert.Less(Triangles(ShipModels.Load(name)), 4000);
            Assert.Less(Triangles(ShipModels.Load(name, true)), 600);
            Assert.Less(Triangles(ShipModels.Load(name, true)) * 4, Triangles(ShipModels.Load(name)));
        }

        [Test]
        public void ModelsFaceTheRightWayAtTheRightSize()
        {
            foreach (var name in new[] { "HunterShip", "GunHunterShip" })
            {
                var hunter = ShipModels.Load(name).bounds; // its laser or gun points forwards, its wings to the sides
                Assert.AreEqual(0.98f, hunter.max.z, 0.05f, name);
                Assert.AreEqual(-0.76f, hunter.min.z, 0.05f, name);
                Assert.AreEqual(0.75f, hunter.max.x, 0.05f, name);
            }

            var satellite = ShipModels.Load("Satellite0").bounds; // beacon away from the Earth, dish towards it
            Assert.AreEqual(0.50f, satellite.max.y, 0.05f);
            Assert.AreEqual(-0.38f, satellite.min.y, 0.05f);

            Assert.AreEqual(0.79f, ShipModels.Load("Rocket").bounds.max.y, 0.05f);
            Assert.AreEqual(-0.52f, ShipModels.Load("CargoLander").bounds.min.y, 0.01f); // its feet: ObjectsView.LanderFeet
            Assert.AreEqual(ShipModels.BarrelLength, ShipModels.Load("GroundLaserBarrel").bounds.max.z, 0.02f);
        }

        [Test]
        public void LampsGlowOnlyWhileAShipLives()
        {
            foreach (var name in new[] { "HunterShip", "GunHunterShip", "SweeperShip", "Satellite0" })
                foreach (bool map in new[] { false, true })
                {
                    Assert.Greater(Brightest(ShipModels.Load(name, map)), 0.9f, name);
                    Assert.AreEqual(0f, Brightest(ShipModels.Load("Dead" + name, map)), "Dead" + name);
                }
        }

        private static float Brightest(Mesh mesh)
        {
            float glow = 0;
            foreach (var c in mesh.colors) glow = Mathf.Max(glow, c.a);
            return glow;
        }
    }
}
