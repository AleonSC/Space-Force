using System.Collections.Generic;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Models of the Moon base's buildings, about one unit across, standing on y = 0. Every level adds something to see.
    /// </summary>
    public static class MoonBaseModels
    {
        private static readonly Color White = new Color(0.90f, 0.92f, 0.95f), Grey = new Color(0.52f, 0.55f, 0.60f), Dark = new Color(0.17f, 0.18f, 0.21f);
        private static readonly Color Foil = new Color(0.86f, 0.62f, 0.26f), Cell = new Color(0.10f, 0.20f, 0.52f), Amber = new Color(0.95f, 0.45f, 0.12f);
        private static readonly Color Ice = new Color(0.66f, 0.86f, 0.98f), Lamp = new Color(1f, 0.86f, 0.55f), Plot = new Color(0.36f, 0.37f, 0.40f);

        private static Mesh _dish;

        public static Mesh Build(string id, int level)
        {
            var p = new List<WorldSpace.Part>();
            // A levelled plot, deep enough to reach the ground where it curves away.
            Add(p, WorldSpace.Cylinder, 0, -0.040f, 0, 1.34f, 0.060f, 1.34f, Plot);
            Add(p, WorldSpace.Cylinder, 0, -0.048f, 0, 1.40f, 0.060f, 1.40f, Amber);
            switch (id)
            {
                case "ice_mine": IceMine(p, level); break;
                case "solar_field": SolarField(p, level); break;
                case "far_side_radar": Radar(p, level); break;
                default:
                    for (int i = 0; i < level; i++) Dome(p, i == 0 ? 0 : 0.36f * Mathf.Cos(i * 1.6f), i == 0 ? 0 : 0.36f * Mathf.Sin(i * 1.6f), i == 0 ? 0.4f : 0.26f);
                    break;
            }
            return WorldSpace.Combine(id + level, p.ToArray());
        }

        /// <summary>A drill tower over the crater floor, tanks of melted ice, a habitat; more towers and tanks by level.</summary>
        private static void IceMine(List<WorldSpace.Part> p, int level)
        {
            Tower(p, 0, 0, 0.74f);
            Dome(p, -0.34f, 0.10f, 0.30f);
            Block(p, 0.20f, 0.06f, -0.22f, 0.26f, 0.12f, 0.16f, Grey);            // where the ice is melted
            Block(p, 0.10f, 0.05f, -0.10f, 0.05f, 0.04f, 0.22f, Dark);
            int tanks = 1 + level;
            for (int i = 0; i < tanks; i++)
            {
                float x = 0.40f + (i % 3) * 0.13f - 0.10f, z = 0.02f + (i / 3) * 0.17f;
                Add(p, WorldSpace.Cylinder, x, 0.10f, z, 0.11f, 0.085f, 0.11f, Ice, 0.10f);
                Add(p, WorldSpace.Sphere, x, 0.185f, z, 0.11f, 0.07f, 0.11f, White);
            }
            if (level >= 2) { Tower(p, -0.08f, 0.40f, 0.56f); Block(p, 0.02f, 0.05f, 0.24f, 0.05f, 0.04f, 0.26f, Dark); }
            if (level >= 3) Dome(p, -0.44f, -0.20f, 0.22f);
            if (level >= 4) { Tower(p, -0.20f, -0.42f, 0.62f); Block(p, 0f, 0.06f, -0.44f, 0.22f, 0.12f, 0.12f, Grey); }
            if (level >= 5) { Mast(p, 0.30f, 0.44f, 0.62f); Dome(p, -0.52f, 0.36f, 0.18f); }
        }

        /// <summary>Rows of panels tilted to the sun round a mast that beams the power up; a row more each level.</summary>
        private static void SolarField(List<WorldSpace.Part> p, int level)
        {
            Mast(p, 0, 0, 0.66f);
            Block(p, 0.10f, 0.05f, 0, 0.14f, 0.10f, 0.12f, Grey);
            float[] rows = { 0.20f, -0.20f, 0.40f, -0.40f, 0.60f };
            for (int r = 0; r < level && r < rows.Length; r++)
                for (int c = -1; c <= 1; c++)
                {
                    float x = c * 0.33f, z = rows[r];
                    var tilt = new Vector3(-34, 0, 0);
                    p.Add(new WorldSpace.Part(WorldSpace.Cube, WorldSpace.TRS(new Vector3(x, 0.105f, z), tilt, new Vector3(0.29f, 0.012f, 0.16f)), Foil));
                    for (int k = -1; k <= 1; k++)
                        p.Add(new WorldSpace.Part(WorldSpace.Cube, WorldSpace.TRS(new Vector3(x + k * 0.092f, 0.112f, z), tilt, new Vector3(0.082f, 0.012f, 0.145f)), Cell, 0.10f));
                    Block(p, x, 0.045f, z, 0.018f, 0.09f, 0.018f, Grey);
                }
        }

        /// <summary>A big dish in the quiet of the far side, joined by smaller ones.</summary>
        private static void Radar(List<WorldSpace.Part> p, int level)
        {
            DishOn(p, 0, 0, 0.62f, new Vector3(-28, 24, 0));
            Block(p, 0.38f, 0.055f, 0.22f, 0.20f, 0.11f, 0.13f, White);
            Add(p, WorldSpace.Cube, 0.38f, 0.065f, 0.152f, 0.14f, 0.022f, 0.012f, Lamp, 1f);
            Vector2[] places = { new Vector2(-0.44f, 0.24f), new Vector2(0.42f, -0.26f), new Vector2(-0.38f, -0.34f), new Vector2(0.06f, 0.52f) };
            for (int i = 0; i < level - 1 && i < places.Length; i++) DishOn(p, places[i].x, places[i].y, 0.32f, new Vector3(-28, 24, 0));
        }

        // ------------------------------------------------------------------ pieces

        private static void Tower(List<WorldSpace.Part> p, float x, float z, float height)
        {
            for (int i = 0; i < 4; i++)
            {
                float sx = i % 2 == 0 ? 1 : -1, sz = i < 2 ? 1 : -1;
                var foot = new Vector3(x + sx * 0.085f, 0, z + sz * 0.085f);
                var top = new Vector3(x + sx * 0.025f, height, z + sz * 0.025f);
                Beam(p, foot, top, 0.018f, White);
                float next = sx * sz; // cross-braces from this leg to the one beside it
                for (int k = 0; k < 3; k++)
                {
                    float a = k / 3f, b = (k + 1) / 3f;
                    var from = Vector3.Lerp(foot, top, a);
                    var to = Vector3.Lerp(new Vector3(x + sx * 0.085f * (next > 0 ? -1 : 1), 0, z + sz * 0.085f * (next > 0 ? 1 : -1)),
                        new Vector3(x + sx * 0.025f * (next > 0 ? -1 : 1), height, z + sz * 0.025f * (next > 0 ? 1 : -1)), b);
                    Beam(p, from, to, 0.010f, Grey);
                }
            }
            Add(p, WorldSpace.Cylinder, x, height * 0.46f, z, 0.028f, height * 0.46f, 0.028f, Dark);  // the drill
            Add(p, WorldSpace.Cube, x, height, z, 0.09f, 0.04f, 0.09f, Amber);
            Add(p, WorldSpace.Sphere, x, height + 0.045f, z, 0.04f, 0.04f, 0.04f, new Color(1f, 0.35f, 0.25f), 1f);
        }

        private static void Mast(List<WorldSpace.Part> p, float x, float z, float height)
        {
            Add(p, WorldSpace.Cylinder, x, height * 0.5f, z, 0.03f, height * 0.5f, 0.03f, White);
            Add(p, WorldSpace.Cylinder, x, height, z, 0.13f, 0.012f, 0.13f, Foil);
            Add(p, WorldSpace.Sphere, x, height + 0.03f, z, 0.045f, 0.045f, 0.045f, new Color(0.5f, 0.9f, 1f), 1f);
        }

        /// <summary>A habitat: half a sphere with a lit band of windows and an airlock.</summary>
        private static void Dome(List<WorldSpace.Part> p, float x, float z, float size)
        {
            Add(p, WorldSpace.Sphere, x, 0, z, size, size * 1.05f, size, White);
            Add(p, WorldSpace.Cylinder, x, size * 0.20f, z, size * 0.965f, size * 0.022f, size * 0.965f, Lamp, 0.9f);
            Add(p, WorldSpace.Cylinder, x, size * 0.03f, z, size * 1.08f, size * 0.03f, size * 1.08f, Grey);
            Block(p, x, size * 0.14f, z - size * 0.52f, size * 0.26f, size * 0.28f, size * 0.2f, Foil);
        }

        private static void DishOn(List<WorldSpace.Part> p, float x, float z, float size, Vector3 aim)
        {
            float height = size * 0.62f;
            Add(p, WorldSpace.Cylinder, x, height * 0.44f, z, size * 0.11f, height * 0.44f, size * 0.11f, Grey);
            Add(p, WorldSpace.Cylinder, x, 0.015f, z, size * 0.42f, 0.015f, size * 0.42f, Dark);
            var turn = Quaternion.Euler(aim);
            var centre = new Vector3(x, height, z);
            p.Add(new WorldSpace.Part(DishMesh, Matrix4x4.TRS(centre, turn, Vector3.one * size), White));
            p.Add(new WorldSpace.Part(DishMesh, Matrix4x4.TRS(centre + turn * new Vector3(0, size * 0.01f, 0), turn, new Vector3(size * 0.6f, size * 0.36f, size * 0.6f)), Grey));
            var focus = centre + turn * new Vector3(0, size * 0.36f, 0);
            for (int i = 0; i < 3; i++) Beam(p, centre + turn * (Quaternion.Euler(0, i * 120, 0) * new Vector3(size * 0.40f, size * 0.16f, 0)), focus, size * 0.014f, Grey);
            p.Add(new WorldSpace.Part(WorldSpace.Sphere, Matrix4x4.TRS(focus, turn, Vector3.one * (size * 0.07f)), Amber, 0.7f));
        }

        private static void Beam(List<WorldSpace.Part> p, Vector3 from, Vector3 to, float thick, Color color)
        {
            Vector3 d = to - from;
            p.Add(new WorldSpace.Part(WorldSpace.Cube, Matrix4x4.TRS((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, d), new Vector3(thick, d.magnitude, thick)), color));
        }

        private static void Block(List<WorldSpace.Part> p, float x, float y, float z, float sx, float sy, float sz, Color color) =>
            Add(p, WorldSpace.Cube, x, y, z, sx, sy, sz, color);

        private static void Add(List<WorldSpace.Part> p, Mesh mesh, float x, float y, float z, float sx, float sy, float sz, Color color, float glow = 0f) =>
            p.Add(new WorldSpace.Part(mesh, WorldSpace.TRS(new Vector3(x, y, z), Vector3.zero, new Vector3(sx, sy, sz)), color, glow));

        /// <summary>A bowl opening upwards, one unit across, with an inside and an outside.</summary>
        private static Mesh DishMesh
        {
            get
            {
                if (_dish != null) return _dish;
                const int rings = 6, segments = 28, row = segments + 1, side = (rings + 1) * row;
                var verts = new Vector3[side * 2];
                var normals = new Vector3[side * 2];
                var tris = new int[rings * segments * 12];
                for (int i = 0, t = 0; i <= rings; i++)
                    for (int j = 0; j <= segments; j++)
                    {
                        float r = 0.5f * i / rings, a = j * Mathf.PI * 2f / segments;
                        int v = i * row + j;
                        verts[v] = verts[v + side] = new Vector3(r * Mathf.Cos(a), r * r * 0.8f, r * Mathf.Sin(a));
                        normals[v] = new Vector3(-1.6f * r * Mathf.Cos(a), 1f, -1.6f * r * Mathf.Sin(a)).normalized;
                        normals[v + side] = -normals[v];
                        if (i == rings || j == segments) continue;
                        tris[t++] = v; tris[t++] = v + 1; tris[t++] = v + row;                    // inside
                        tris[t++] = v + row; tris[t++] = v + 1; tris[t++] = v + row + 1;
                        tris[t++] = v + side; tris[t++] = v + side + row; tris[t++] = v + side + 1; // outside
                        tris[t++] = v + side + row; tris[t++] = v + side + row + 1; tris[t++] = v + side + 1;
                    }
                _dish = new Mesh { name = "Dish", vertices = verts, normals = normals, triangles = tris };
                return _dish;
            }
        }
    }
}
