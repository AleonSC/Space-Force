using System.Collections.Generic;
using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Models of the cleanup tools. Ships are about as wide as a satellite: they fly towards +Z, with +Y away from the Earth.
    /// The Ground Laser stands on y = 0.
    /// </summary>
    public static class ShipModels
    {
        private static readonly Color White = new Color(0.92f, 0.94f, 0.97f), Grey = new Color(0.55f, 0.58f, 0.62f), Dark = new Color(0.16f, 0.17f, 0.20f);
        private static readonly Color Cell = new Color(0.10f, 0.20f, 0.52f), Engine = new Color(0.30f, 0.29f, 0.30f), Scorch = new Color(0.36f, 0.33f, 0.31f);
        private static readonly Color Amber = new Color(0.95f, 0.45f, 0.12f), Lime = new Color(0.30f, 0.78f, 0.50f), Concrete = new Color(0.62f, 0.63f, 0.66f);

        /// <summary>Self light of living ships: their lamps and engines glow green.</summary>
        public static readonly Color Glow = new Color(0.35f, 1.5f, 0.8f);

        public static Mesh Build(Payload payload, bool alive)
        {
            var p = new List<WorldSpace.Part>();
            if (payload == Payload.HunterShip) Hunter(p, alive); else Sweeper(p, alive);
            return WorldSpace.Combine((alive ? "" : "Dead") + payload, p.ToArray());
        }

        /// <summary>A lean hull with swept wings round one long gun.</summary>
        private static void Hunter(List<WorldSpace.Part> p, bool alive)
        {
            Color hull = alive ? White : Grey, trim = alive ? Lime : Scorch, cells = alive ? Cell : Dark;
            Block(p, 0, 0, -0.10f, 0.26f, 0.20f, 0.70f, hull);
            Block(p, 0, 0.02f, 0.30f, 0.18f, 0.14f, 0.20f, Dark);
            Block(p, 0, 0.115f, -0.12f, 0.10f, 0.03f, 0.56f, trim);
            Tube(p, 0, -0.02f, 0.46f, 0.15f, 0.12f, Dark); // the breech, the barrel and its muzzle brake
            Tube(p, 0, -0.02f, 0.66f, 0.08f, 0.32f, Grey);
            Tube(p, 0, -0.02f, 0.60f, 0.11f, 0.02f, trim);
            Tube(p, 0, -0.02f, 0.90f, 0.13f, 0.035f, Dark);
            Tube(p, 0, -0.02f, 0.99f, 0.13f, 0.02f, Dark);
            Ball(p, 0, 0.13f, 0.20f, 0.07f, White, alive ? 1f : 0f); // the sight
            for (int side = -1; side <= 1; side += 2)
            {
                var sweep = new Vector3(0, side * 28f, side * -6f);
                p.Add(new WorldSpace.Part(WorldSpace.Cube, WorldSpace.TRS(new Vector3(side * 0.42f, 0, -0.24f), sweep, new Vector3(0.66f, 0.03f, 0.30f)), hull));
                p.Add(new WorldSpace.Part(WorldSpace.Cube, WorldSpace.TRS(new Vector3(side * 0.44f, 0.018f, -0.25f), sweep, new Vector3(0.52f, 0.02f, 0.22f)), cells, alive ? 0.05f : 0f));
                Block(p, side * 0.70f, 0.03f, -0.40f, 0.03f, 0.18f, 0.24f, trim);
                Tube(p, side * 0.09f, 0, -0.50f, 0.13f, 0.06f, Engine);
                if (alive) Ball(p, side * 0.09f, 0, -0.57f, 0.10f, White, 0.9f);
            }
        }

        /// <summary>A stubby tug behind a wide open scoop.</summary>
        private static void Sweeper(List<WorldSpace.Part> p, bool alive)
        {
            Color hull = alive ? White : Grey, trim = alive ? Lime : Scorch, cells = alive ? Cell : Dark;
            Block(p, 0, 0, -0.22f, 0.40f, 0.34f, 0.46f, hull);
            Block(p, 0, 0.18f, -0.22f, 0.30f, 0.03f, 0.36f, trim);
            Block(p, 0, 0, 0.04f, 0.26f, 0.22f, 0.08f, Dark);
            const int plates = 8;
            for (int i = 0; i < plates; i++) // the scoop: plates in a cone that opens forward
            {
                var turn = Quaternion.Euler(0, 0, i * 360f / plates);
                var place = Matrix4x4.TRS(turn * new Vector3(0, 0.34f, 0.30f), turn * Quaternion.Euler(-32, 0, 0), new Vector3(0.30f, 0.025f, 0.46f));
                p.Add(new WorldSpace.Part(WorldSpace.Cube, place, i % 2 == 0 ? Grey : hull));
                var lip = Matrix4x4.TRS(turn * new Vector3(0, 0.465f, 0.495f), turn, new Vector3(0.38f, 0.035f, 0.035f));
                p.Add(new WorldSpace.Part(WorldSpace.Cube, lip, trim, alive ? 0.8f : 0f));
            }
            for (int side = -1; side <= 1; side += 2)
            {
                Block(p, side * 0.48f, 0, -0.30f, 0.56f, 0.016f, 0.30f, Grey);
                Block(p, side * 0.48f, 0.01f, -0.30f, 0.50f, 0.02f, 0.25f, cells, alive ? 0.05f : 0f);
                Tube(p, side * 0.11f, 0, -0.49f, 0.16f, 0.06f, Engine);
                if (alive) Ball(p, side * 0.11f, 0, -0.56f, 0.12f, White, 0.9f);
            }
        }

        // ------------------------------------------------------------------ Ground Laser

        /// <summary>Where the barrel turns, above the ground, and how far its lens is from there.</summary>
        public const float BarrelHeight = 0.42f, BarrelLength = 0.62f;

        /// <summary>The station without its barrel: another power dome round it with every level.</summary>
        public static Mesh Station(int level)
        {
            var p = new List<WorldSpace.Part>();
            Drum(p, 0, 0.02f, 0, 1.30f, 0.03f, Concrete);
            Drum(p, 0, 0.012f, 0, 1.38f, 0.02f, Amber);
            Drum(p, 0, 0.14f, 0, 0.56f, 0.10f, White);
            Drum(p, 0, 0.25f, 0, 0.60f, 0.015f, Lime);
            for (int side = -1; side <= 1; side += 2) Block(p, side * 0.17f, 0.36f, 0, 0.07f, 0.24f, 0.18f, Grey); // the yoke
            for (int i = 0; i < level; i++)
            {
                float a = (i * 90f + 45f) * Mathf.Deg2Rad, x = Mathf.Cos(a) * 0.46f, z = Mathf.Sin(a) * 0.46f;
                Drum(p, x, 0.07f, z, 0.24f, 0.05f, Grey);
                Ball(p, x, 0.12f, z, 0.23f, White);
                Ball(p, x, 0.23f, z, 0.05f, Amber, 1f);
            }
            return WorldSpace.Combine("GroundLaser" + level, p.ToArray());
        }

        /// <summary>The barrel, along +Z from where it turns.</summary>
        public static Mesh Barrel()
        {
            var p = new List<WorldSpace.Part>();
            Block(p, 0, 0, -0.06f, 0.24f, 0.22f, 0.30f, White);
            Tube(p, 0, 0, 0.28f, 0.14f, 0.24f, Grey);
            Tube(p, 0, 0, 0.20f, 0.18f, 0.03f, Amber);
            Tube(p, 0, 0, 0.54f, 0.20f, 0.05f, Dark);
            Ball(p, 0, 0, BarrelLength, 0.15f, White, 1f);
            return WorldSpace.Combine("GroundLaserBarrel", p.ToArray());
        }

        // ------------------------------------------------------------------ pieces

        private static void Block(List<WorldSpace.Part> p, float x, float y, float z, float sx, float sy, float sz, Color color, float glow = 0f) =>
            p.Add(new WorldSpace.Part(WorldSpace.Cube, WorldSpace.TRS(new Vector3(x, y, z), Vector3.zero, new Vector3(sx, sy, sz)), color, glow));

        private static void Ball(List<WorldSpace.Part> p, float x, float y, float z, float size, Color color, float glow = 0f) =>
            p.Add(new WorldSpace.Part(WorldSpace.Sphere, WorldSpace.TRS(new Vector3(x, y, z), Vector3.zero, Vector3.one * size), color, glow));

        /// <summary>Cylinder along the flight direction; <paramref name="half"/> is half its length.</summary>
        private static void Tube(List<WorldSpace.Part> p, float x, float y, float z, float width, float half, Color color) =>
            p.Add(new WorldSpace.Part(WorldSpace.Cylinder, WorldSpace.TRS(new Vector3(x, y, z), new Vector3(90, 0, 0), new Vector3(width, half, width)), color));

        /// <summary>Cylinder standing up.</summary>
        private static void Drum(List<WorldSpace.Part> p, float x, float y, float z, float width, float half, Color color) =>
            p.Add(new WorldSpace.Part(WorldSpace.Cylinder, WorldSpace.TRS(new Vector3(x, y, z), Vector3.zero, new Vector3(width, half, width)), color));
    }
}
