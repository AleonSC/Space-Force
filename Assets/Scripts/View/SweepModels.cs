using System.Collections.Generic;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Close-up models of the junk that the sweep window shows, about two units long: what the specks on the map look like
    /// from near by. Each comes with the points round which it breaks up.
    /// </summary>
    public sealed class SweepModels
    {
        /// <summary>Pieces a model breaks into (the same number as in Burn.shader).</summary>
        public const int Pieces = 6;

        public sealed class Model
        {
            public string name;
            public Mesh mesh;
            public Vector3 centre;
            /// <summary>Half its length.</summary>
            public float radius;
            /// <summary>Turns z to its shortest side and y to its longest.</summary>
            public Quaternion broadside;
            public Vector3[] points;
            public Vector4[] seeds;
        }

        private static readonly Color White = new Color(0.90f, 0.91f, 0.93f), Grey = new Color(0.56f, 0.58f, 0.62f), Dark = new Color(0.17f, 0.18f, 0.21f);
        private static readonly Color Foil = new Color(0.88f, 0.62f, 0.24f), Copper = new Color(0.70f, 0.38f, 0.22f), Cell = new Color(0.08f, 0.17f, 0.46f);
        private static readonly Color Paint = new Color(0.90f, 0.36f, 0.14f), Steel = new Color(0.72f, 0.74f, 0.78f), Cable = new Color(0.10f, 0.10f, 0.12f);

        /// <summary>Small junk, one of each.</summary>
        public readonly Model[] Junk;
        private readonly Dictionary<Mesh, Model> _tracked = new Dictionary<Mesh, Model>();
        private readonly List<Mesh> _made = new List<Mesh>();

        public SweepModels()
        {
            Junk = new[]
            {
                Make("Solar array shard", SolarShard()), Make("Propellant tank", Tank()), Make("Engine nozzle", Nozzle()), Make("Antenna dish", Dish()),
                Make("Hull panel", HullPanel()), Make("Battery pack", Battery()), Make("Truss section", Truss()), Make("Separation bolt", Bolt())
            };
        }

        /// <summary>The model of a tracked object, from the mesh it has on the map.</summary>
        public Model Tracked(string name, Mesh mesh)
        {
            if (!_tracked.TryGetValue(mesh, out var m)) _tracked[mesh] = m = Describe(name, mesh);
            return m;
        }

        public void Release()
        {
            foreach (var mesh in _made) Object.Destroy(mesh);
            _made.Clear();
        }

        private Model Make(string name, List<WorldSpace.Part> parts)
        {
            var mesh = WorldSpace.Combine(name, parts.ToArray());
            _made.Add(mesh);
            return Describe(name, mesh);
        }

        private static Model Describe(string name, Mesh mesh)
        {
            var points = mesh.vertices;
            var bounds = mesh.bounds;
            var m = new Model { name = name, mesh = mesh, points = points, centre = bounds.center, seeds = new Vector4[Pieces] };
            foreach (var p in points) m.radius = Mathf.Max(m.radius, (p - m.centre).magnitude);
            Vector3 size = bounds.size;
            int longest = size.x >= size.y && size.x >= size.z ? 0 : size.y >= size.z ? 1 : 2;
            int shortest = longest == 0 ? (size.y < size.z ? 1 : 2) : longest == 1 ? (size.x < size.z ? 0 : 2) : size.x < size.y ? 0 : 1;
            m.broadside = Quaternion.LookRotation(Axis(shortest), Axis(longest));
            // Break-up points spread as far apart as they go.
            Vector3 seed = bounds.max;
            for (int i = 0; i < Pieces; i++)
            {
                float best = -1f;
                Vector3 next = points[0];
                foreach (var p in points)
                {
                    float near = i == 0 ? (p - seed).magnitude : float.MaxValue;
                    for (int k = 0; k < i; k++) near = Mathf.Min(near, (p - (Vector3)m.seeds[k]).magnitude);
                    if (near <= best) continue;
                    best = near;
                    next = p;
                }
                m.seeds[i] = Vector3.Lerp(next, m.centre, 0.25f);
            }
            return m;
        }

        private static Vector3 Axis(int i) => i == 0 ? Vector3.right : i == 1 ? Vector3.up : Vector3.forward;

        // ------------------------------------------------------------------ the junk

        /// <summary>Part of a solar array: rows of cells on a dark board in a frame, one corner torn off.</summary>
        private List<WorldSpace.Part> SolarShard()
        {
            var p = new List<WorldSpace.Part>();
            const int columns = 7, rows = 4;
            for (int c = 0; c < columns; c++)
                for (int r = 0; r < rows; r++)
                {
                    int torn = c + r - (columns + rows - 4); // from the corner that came off
                    if (torn > 0) continue;
                    Vector3 at = new Vector3(-0.84f + c * 0.26f, 0, -0.39f + r * 0.26f), tilt = torn == 0 ? new Vector3(14f * (r - 1), 8f, 18f) : Vector3.zero;
                    if (torn == 0) at.y = 0.05f;
                    float shade = 0.75f + 0.6f * WorldSpace.Hash01(c * 31 + r * 7);
                    Add(p, WorldSpace.Cube, at + new Vector3(0, -0.014f, 0), tilt, new Vector3(0.262f, 0.020f, 0.262f), Dark);
                    for (int half = -1; half <= 1; half += 2)
                        Add(p, WorldSpace.Cube, at + new Vector3(half * 0.062f, 0.004f, 0), tilt, new Vector3(0.114f, 0.014f, 0.238f),
                            new Color(Cell.r * shade, Cell.g * shade, Cell.b * shade));
                    Add(p, WorldSpace.Cube, at + new Vector3(0, 0.013f, 0), tilt, new Vector3(0.010f, 0.006f, 0.25f), Steel);
                }
            Strut(p, new Vector3(-0.98f, 0, -0.53f), new Vector3(0.98f, 0, -0.53f), 0.035f, Foil);
            Strut(p, new Vector3(-0.98f, 0, 0.53f), new Vector3(0.12f, 0, 0.53f), 0.035f, Foil);
            Strut(p, new Vector3(0.12f, 0, 0.53f), new Vector3(0.34f, 0.12f, 0.60f), 0.032f, Foil);
            Strut(p, new Vector3(0.98f, 0, -0.53f), new Vector3(0.98f, 0, -0.14f), 0.035f, Foil);
            Strut(p, new Vector3(0.98f, 0, -0.14f), new Vector3(1.08f, 0.10f, 0.02f), 0.032f, Foil);
            Strut(p, new Vector3(-0.98f, 0, -0.55f), new Vector3(-0.98f, 0, 0.55f), 0.05f, Grey);
            Strut(p, new Vector3(-0.2f, -0.045f, -0.53f), new Vector3(-0.2f, -0.045f, 0.53f), 0.04f, Grey);
            for (int side = -1; side <= 1; side += 2)
            {
                Add(p, WorldSpace.Cylinder, new Vector3(-1.02f, 0, side * 0.34f), new Vector3(90, 0, 0), new Vector3(0.10f, 0.06f, 0.10f), Steel);
                Strut(p, new Vector3(-1.02f, 0, side * 0.34f), new Vector3(-1.34f, 0.02f, side * 0.06f), 0.035f, Grey);
            }
            Strut(p, new Vector3(-1.34f, 0.02f, 0.10f), new Vector3(-1.40f, 0.10f, -0.16f), 0.045f, Grey);
            Strut(p, new Vector3(-0.98f, -0.02f, 0.2f), new Vector3(-1.22f, -0.16f, 0.30f), 0.018f, Cable);
            Strut(p, new Vector3(-1.22f, -0.16f, 0.30f), new Vector3(-1.30f, -0.12f, 0.48f), 0.018f, Cable);
            return p;
        }

        /// <summary>A wrapped pressure tank with its bands, valve, pipe and torn mounts.</summary>
        private List<WorldSpace.Part> Tank()
        {
            var p = new List<WorldSpace.Part>();
            var shell = new List<Vector2>();
            for (int i = 0; i <= 7; i++) shell.Add(Round(0.46f, -0.36f, -90f + i * 90f / 7f));
            for (int i = 0; i <= 7; i++) shell.Add(Round(0.46f, 0.36f, i * 90f / 7f));
            Add(p, Lathe(40, shell.ToArray()), Vector3.zero, Vector3.zero, Vector3.one, White);
            foreach (float y in new[] { -0.36f, 0f, 0.36f })
                Add(p, Ring(0.475f, 0.03f, 40), new Vector3(0, y, 0), Vector3.zero, Vector3.one, y == 0f ? Paint : Steel);
            Add(p, Band(0.468f, 0.18f, 40), new Vector3(0, 0.18f, 0), Vector3.zero, Vector3.one, Foil);
            Add(p, Band(0.468f, 0.08f, 40), new Vector3(0, -0.20f, 0), Vector3.zero, Vector3.one, Dark);
            Add(p, WorldSpace.Cylinder, new Vector3(0, 0.86f, 0), Vector3.zero, new Vector3(0.16f, 0.06f, 0.16f), Steel);
            Add(p, WorldSpace.Cylinder, new Vector3(0, 0.95f, 0), Vector3.zero, new Vector3(0.24f, 0.02f, 0.24f), Grey);
            Add(p, WorldSpace.Cylinder, new Vector3(0, -0.86f, 0), Vector3.zero, new Vector3(0.14f, 0.05f, 0.14f), Steel);
            Strut(p, new Vector3(0, 0.98f, 0), new Vector3(0.20f, 1.08f, 0), 0.05f, Copper);
            Strut(p, new Vector3(0.20f, 1.08f, 0), new Vector3(0.50f, 0.80f, 0.06f), 0.05f, Copper);
            Strut(p, new Vector3(0.50f, 0.80f, 0.06f), new Vector3(0.53f, -0.10f, 0.08f), 0.05f, Copper);
            Strut(p, new Vector3(0.53f, -0.10f, 0.08f), new Vector3(0.66f, -0.26f, 0.14f), 0.05f, Copper);
            for (int i = 0; i < 4; i++)
            {
                var turn = Quaternion.Euler(0, 45 + i * 90, 0);
                float reach = i == 2 ? 0.62f : 0.76f;
                Strut(p, turn * new Vector3(0.47f, 0.36f, 0), turn * new Vector3(reach, 0.10f, 0), 0.045f, Grey);
                Strut(p, turn * new Vector3(0.47f, -0.36f, 0), turn * new Vector3(reach, 0.10f, 0), 0.045f, Grey);
                if (i != 2) Add(p, WorldSpace.Cube, turn * new Vector3(0.78f, 0.10f, 0), new Vector3(0, 45 + i * 90, 0), new Vector3(0.05f, 0.16f, 0.16f), Dark);
            }
            return p;
        }

        /// <summary>A small engine: bell with cooling ribs, chamber, injector plate, pump and pipes.</summary>
        private List<WorldSpace.Part> Nozzle()
        {
            var p = new List<WorldSpace.Part>();
            var bell = new List<Vector2>();
            for (int i = 12; i >= 0; i--) bell.Add(new Vector2(0.16f + 0.42f * Mathf.Sqrt(i / 12f), 0.05f - 0.95f * i / 12f));
            Add(p, Lathe(44, bell.ToArray()), Vector3.zero, Vector3.zero, Vector3.one, new Color(0.40f, 0.36f, 0.36f));
            for (int i = 0; i <= 10; i += 2)
                Add(p, Ring(bell[i].x + 0.006f, 0.016f, 44), new Vector3(0, bell[i].y, 0), Vector3.zero, Vector3.one, i == 0 ? Steel : Copper);
            Add(p, Lathe(36, new Vector2(0.16f, 0.05f), new Vector2(0.15f, 0.10f), new Vector2(0.25f, 0.24f), new Vector2(0.25f, 0.48f), new Vector2(0.20f, 0.56f)),
                Vector3.zero, Vector3.zero, Vector3.one, Copper);
            Add(p, WorldSpace.Cylinder, new Vector3(0, 0.55f, 0), Vector3.zero, new Vector3(0.60f, 0.03f, 0.60f), Steel);
            for (int i = 0; i < 10; i++)
            {
                Vector3 at = Quaternion.Euler(0, i * 36, 0) * new Vector3(0.265f, 0.59f, 0);
                Add(p, WorldSpace.Cylinder, at, Vector3.zero, new Vector3(0.04f, 0.022f, 0.04f), Grey);
            }
            Add(p, WorldSpace.Sphere, new Vector3(0, 0.60f, 0), Vector3.zero, new Vector3(0.34f, 0.26f, 0.34f), Grey);
            Add(p, WorldSpace.Cylinder, new Vector3(0, 0.78f, 0), Vector3.zero, new Vector3(0.09f, 0.10f, 0.09f), Steel);
            Add(p, WorldSpace.Cylinder, new Vector3(0.46f, 0.28f, 0), Vector3.zero, new Vector3(0.20f, 0.18f, 0.20f), Dark);
            Add(p, WorldSpace.Cylinder, new Vector3(0.46f, 0.47f, 0), Vector3.zero, new Vector3(0.25f, 0.035f, 0.25f), Foil);
            Strut(p, new Vector3(0.46f, 0.50f, 0), new Vector3(0.20f, 0.68f, 0), 0.07f, Steel);
            Strut(p, new Vector3(0.46f, 0.10f, 0), new Vector3(0.36f, -0.22f, 0), 0.06f, Steel);
            Strut(p, new Vector3(-0.22f, 0.40f, 0.10f), new Vector3(-0.42f, 0.76f, 0.16f), 0.045f, Grey);
            Strut(p, new Vector3(-0.22f, 0.40f, -0.10f), new Vector3(-0.44f, 0.62f, -0.20f), 0.045f, Grey);
            Strut(p, new Vector3(-0.40f, 0.02f, 0.10f), new Vector3(-0.24f, 0.44f, 0.12f), 0.022f, Cable);
            return p;
        }

        /// <summary>A dish with ribs on its back, the feed on three legs, and what is left of its boom.</summary>
        private List<WorldSpace.Part> Dish()
        {
            var p = new List<WorldSpace.Part>();
            var bowl = new Vector2[9];
            for (int i = 0; i < bowl.Length; i++) bowl[i] = new Vector2(0.10f * i, 0.42f * 0.01f * i * i);
            Add(p, Lathe(48, bowl), Vector3.zero, Vector3.zero, Vector3.one, White);
            Add(p, Ring(0.80f, 0.022f, 48), new Vector3(0, bowl[8].y, 0), Vector3.zero, Vector3.one, Grey);
            for (int i = 0; i < 8; i++)
            {
                var turn = Quaternion.Euler(0, i * 45, 0);
                Strut(p, turn * new Vector3(0.12f, -0.10f, 0), turn * new Vector3(0.46f, 0.065f, 0), 0.03f, Grey);
                Strut(p, turn * new Vector3(0.46f, 0.065f, 0), turn * new Vector3(0.78f, 0.245f, 0), 0.026f, Grey);
            }
            for (int i = 0; i < 3; i++)
                Strut(p, Quaternion.Euler(0, 20 + i * 120, 0) * new Vector3(0.70f, 0.21f, 0), new Vector3(0, 0.72f, 0), 0.022f, Dark);
            Add(p, WorldSpace.Cylinder, new Vector3(0, 0.72f, 0), Vector3.zero, new Vector3(0.18f, 0.03f, 0.18f), Steel);
            Add(p, Lathe(24, new Vector2(0.035f, 0.02f), new Vector2(0.05f, 0.20f), new Vector2(0.10f, 0.28f)), Vector3.zero, Vector3.zero, Vector3.one, Foil);
            Add(p, WorldSpace.Cylinder, new Vector3(0, -0.10f, 0), Vector3.zero, new Vector3(0.30f, 0.09f, 0.30f), Foil);
            Add(p, WorldSpace.Cube, new Vector3(0, -0.24f, 0), new Vector3(0, 20, 0), new Vector3(0.24f, 0.14f, 0.20f), Dark);
            Strut(p, new Vector3(0, -0.28f, 0), new Vector3(0.16f, -0.74f, 0.05f), 0.07f, Grey);
            Strut(p, new Vector3(0.16f, -0.74f, 0.05f), new Vector3(0.30f, -0.82f, 0.16f), 0.05f, Grey);
            Strut(p, new Vector3(0.04f, -0.28f, 0.08f), new Vector3(0.05f, -0.62f, 0.20f), 0.018f, Cable);
            return p;
        }

        /// <summary>A curved piece of a rocket's wall: painted skin on ribs and stringers, torn at both ends.</summary>
        private List<WorldSpace.Part> HullPanel()
        {
            var p = new List<WorldSpace.Part>();
            const int strips = 9;
            const float radius = 0.95f;
            for (int i = 0; i < strips; i++)
            {
                float turn = (i - (strips - 1) * 0.5f) * 9.5f;
                var tilt = Quaternion.Euler(turn, 0, 0);
                float low = -0.95f + 0.32f * WorldSpace.Hash01(i * 13 + 5), high = 0.95f - 0.42f * WorldSpace.Hash01(i * 17 + 2);
                Vector3 out1 = tilt * Vector3.up;
                Vector3 at = out1 * radius - Vector3.up * radius * 0.86f + Vector3.right * (low + high) * 0.5f;
                Add(p, WorldSpace.Cube, at, new Vector3(turn, 0, 0), new Vector3(high - low, 0.018f, 0.162f), i == 2 || i == 3 ? Paint : White);
                Add(p, WorldSpace.Cube, at - out1 * 0.022f, new Vector3(turn, 0, 0), new Vector3(high - low - 0.05f, 0.022f, 0.160f), Foil);
                Vector3 edge = Quaternion.Euler(turn + 4.75f, 0, 0) * Vector3.up;
                if (i < strips - 1)
                    Add(p, WorldSpace.Cube, edge * (radius - 0.055f) - Vector3.up * radius * 0.86f, new Vector3(turn + 4.75f, 0, 0), new Vector3(1.25f, 0.06f, 0.022f), Grey);
                for (int k = 0; k < 9; k++)
                {
                    float x = -0.72f + k * 0.18f;
                    if (x < low + 0.03f || x > high - 0.03f) continue;
                    Add(p, WorldSpace.Cube, at + out1 * 0.011f + Vector3.right * (x - (low + high) * 0.5f), new Vector3(turn, 0, 0), new Vector3(0.018f, 0.010f, 0.018f), Dark);
                }
            }
            foreach (float x in new[] { -0.46f, 0f, 0.46f })
                for (int i = 0; i < strips - 1; i++)
                {
                    Vector3 a = Quaternion.Euler((i - 4) * 9.5f, 0, 0) * Vector3.up * 0.86f, b = Quaternion.Euler((i - 3) * 9.5f, 0, 0) * Vector3.up * 0.86f;
                    Vector3 side = new Vector3(x, -radius * 0.86f, 0);
                    Strut(p, a + side, b + side, 0.045f, Steel);
                }
            Strut(p, new Vector3(0.3f, -0.03f, 0.1f), new Vector3(0.62f, -0.20f, 0.18f), 0.022f, Cable);
            Strut(p, new Vector3(0.62f, -0.20f, 0.18f), new Vector3(0.80f, -0.16f, 0.34f), 0.022f, Cable);
            return p;
        }

        /// <summary>A box of electronics with cooling fins, plugs and loose cables.</summary>
        private List<WorldSpace.Part> Battery()
        {
            var p = new List<WorldSpace.Part>();
            Add(p, WorldSpace.Cube, Vector3.zero, Vector3.zero, new Vector3(1.20f, 0.52f, 0.78f), new Color(0.24f, 0.26f, 0.30f));
            Add(p, WorldSpace.Cube, new Vector3(0, -0.28f, 0), Vector3.zero, new Vector3(1.40f, 0.05f, 0.94f), Steel);
            for (int i = 0; i < 11; i++)
                Add(p, WorldSpace.Cube, new Vector3(-0.50f + i * 0.10f, 0.34f, 0), Vector3.zero, new Vector3(0.022f, 0.18f, 0.74f), Grey);
            Add(p, WorldSpace.Cube, new Vector3(0, 0, 0.395f), Vector3.zero, new Vector3(0.70f, 0.26f, 0.012f), Foil);
            Add(p, WorldSpace.Cube, new Vector3(0.12f, 0.02f, 0.403f), Vector3.zero, new Vector3(0.36f, 0.05f, 0.012f), Dark);
            Add(p, WorldSpace.Cube, new Vector3(-0.25f, 0.02f, 0.403f), Vector3.zero, new Vector3(0.12f, 0.12f, 0.012f), Paint);
            for (int i = 0; i < 4; i++)
            {
                Vector3 at = new Vector3(0.61f, 0.09f - (i / 2) * 0.22f, i % 2 == 0 ? -0.18f : 0.16f);
                Add(p, WorldSpace.Cylinder, at, new Vector3(0, 0, 90), new Vector3(0.17f, 0.05f, 0.17f), Steel);
                Add(p, WorldSpace.Cylinder, at + Vector3.right * 0.06f, new Vector3(0, 0, 90), new Vector3(0.11f, 0.04f, 0.11f), Dark);
                Vector3 end = at + new Vector3(0.36f, -0.10f + 0.12f * i, 0.10f - 0.09f * i);
                Strut(p, at + Vector3.right * 0.08f, at + new Vector3(0.22f, 0.02f * i, 0.03f), 0.045f, Cable);
                Strut(p, at + new Vector3(0.22f, 0.02f * i, 0.03f), end, 0.04f, i == 1 ? Paint : Cable);
            }
            for (int x = -1; x <= 1; x += 2)
                for (int z = -1; z <= 1; z += 2)
                    Add(p, WorldSpace.Cylinder, new Vector3(x * 0.63f, -0.24f, z * 0.40f), Vector3.zero, new Vector3(0.07f, 0.03f, 0.07f), Dark);
            Strut(p, new Vector3(-0.70f, -0.28f, 0.40f), new Vector3(-0.98f, -0.40f, 0.44f), 0.05f, Grey);
            Strut(p, new Vector3(-0.70f, -0.28f, -0.36f), new Vector3(-0.92f, -0.22f, -0.50f), 0.05f, Grey);
            return p;
        }

        /// <summary>A length of lattice girder with a scrap of foil blanket still tied to it.</summary>
        private List<WorldSpace.Part> Truss()
        {
            var p = new List<WorldSpace.Part>();
            const float half = 0.22f, step = 0.42f;
            for (int y = -1; y <= 1; y += 2)
                for (int z = -1; z <= 1; z += 2)
                    Strut(p, new Vector3(-1.05f + 0.10f * (y + z), y * half, z * half), new Vector3(1.05f - 0.12f * (y - z), y * half, z * half), 0.045f, White);
            for (int i = 0; i <= 5; i++)
            {
                float x = -1.05f + i * step;
                bool last = i == 5;
                if (i > 0 && !last)
                    for (int k = 0; k < 4; k++) Strut(p, Corner(x, half, k), Corner(x, half, k + 1), 0.032f, Grey);
                if (last) continue;
                for (int k = 0; k < 4; k++)
                    if (i != 4 || k < 2) Strut(p, Corner(x, half, i % 2 == 0 ? k : k + 1), Corner(x + step, half, i % 2 == 0 ? k + 1 : k), 0.024f, Steel);
                if (i > 0)
                    for (int k = 0; k < 4; k++) Add(p, WorldSpace.Cube, Corner(x, half, k), Vector3.zero, new Vector3(0.09f, 0.07f, 0.07f), Dark);
            }
            Add(p, WorldSpace.Cube, new Vector3(-1.06f, 0, 0), Vector3.zero, new Vector3(0.03f, 0.56f, 0.56f), Steel);
            Add(p, WorldSpace.Cylinder, new Vector3(-1.11f, 0, 0), new Vector3(0, 0, 90), new Vector3(0.34f, 0.04f, 0.34f), Dark);
            Add(p, WorldSpace.Cube, new Vector3(0.10f, half + 0.05f, 0.02f), new Vector3(4, 6, 3), new Vector3(0.62f, 0.012f, 0.48f), Foil);
            Add(p, WorldSpace.Cube, new Vector3(0.12f, half + 0.02f, 0.32f), new Vector3(50, 4, 2), new Vector3(0.56f, 0.012f, 0.24f), Foil);
            Add(p, WorldSpace.Cube, new Vector3(0.47f, half + 0.10f, 0.02f), new Vector3(2, 6, 28), new Vector3(0.20f, 0.012f, 0.42f), Foil);
            return p;
        }

        /// <summary>One of the bolts that hold a rocket's stages together: hexagonal head, thread, nut and washers.</summary>
        private List<WorldSpace.Part> Bolt()
        {
            var p = new List<WorldSpace.Part>();
            Add(p, Lathe(6, new Vector2(0f, 0.66f), new Vector2(0.36f, 0.66f), new Vector2(0.36f, 0.92f), new Vector2(0.30f, 0.98f), new Vector2(0f, 0.98f)),
                Vector3.zero, Vector3.zero, Vector3.one, Steel);
            Add(p, WorldSpace.Cylinder, new Vector3(0, 0.63f, 0), Vector3.zero, new Vector3(0.84f, 0.03f, 0.84f), Grey);
            Add(p, WorldSpace.Cylinder, new Vector3(0, 0.01f, 0), Vector3.zero, new Vector3(0.36f, 0.62f, 0.36f), Steel);
            for (int i = 0; i < 13; i++)
                Add(p, Ring(0.185f, 0.024f, 28), new Vector3(0, 0.12f - i * 0.072f, 0), new Vector3(3, 0, 0), Vector3.one, Grey);
            Add(p, Lathe(6, new Vector2(0.19f, -0.32f), new Vector2(0.34f, -0.32f), new Vector2(0.34f, -0.06f), new Vector2(0.19f, -0.06f)),
                Vector3.zero, new Vector3(0, 17, 0), Vector3.one, Foil);
            Add(p, WorldSpace.Cylinder, new Vector3(0, -0.02f, 0), Vector3.zero, new Vector3(0.72f, 0.022f, 0.72f), Dark);
            Strut(p, new Vector3(0, -0.62f, 0), new Vector3(0.05f, -0.90f, 0.02f), 0.24f, new Color(0.30f, 0.27f, 0.26f)); // where it blew apart
            Strut(p, new Vector3(0.02f, -0.70f, 0.05f), new Vector3(-0.10f, -0.98f, 0.10f), 0.10f, Dark);
            return p;
        }

        // ------------------------------------------------------------------ shapes

        private static Vector3 Corner(float x, float half, int k)
        {
            k &= 3;
            return new Vector3(x, k == 0 || k == 3 ? half : -half, k < 2 ? half : -half);
        }

        private static Vector2 Round(float radius, float middle, float degrees) =>
            new Vector2(radius * Mathf.Cos(degrees * Mathf.Deg2Rad), middle + radius * Mathf.Sin(degrees * Mathf.Deg2Rad));

        private static void Add(List<WorldSpace.Part> p, Mesh mesh, Vector3 at, Vector3 euler, Vector3 scale, Color color) =>
            p.Add(new WorldSpace.Part(mesh, WorldSpace.TRS(at, euler, scale), color));

        private static void Strut(List<WorldSpace.Part> p, Vector3 from, Vector3 to, float thick, Color color) =>
            p.Add(new WorldSpace.Part(WorldSpace.Cube, Matrix4x4.TRS((from + to) * 0.5f, Quaternion.FromToRotation(Vector3.up, to - from),
                new Vector3(thick, (to - from).magnitude, thick)), color));

        /// <summary>A thin hoop round the y axis.</summary>
        private Mesh Ring(float radius, float thick, int segments) => Lathe(segments,
            new Vector2(radius - thick, 0), new Vector2(radius, -thick), new Vector2(radius + thick, 0), new Vector2(radius, thick), new Vector2(radius - thick, 0));

        /// <summary>Which way a stretch of a profile faces: outwards where it goes up.</summary>
        private static Vector2 Facing(Vector2[] profile, int i)
        {
            Vector2 along = (profile[i + 1] - profile[i]).normalized;
            return new Vector2(along.y, -along.x);
        }

        private static Vector2 Smooth(Vector2 a, Vector2 b) => Vector2.Dot(a, b) > 0.75f ? (a + b).normalized : a;

        /// <summary>A strip round the y axis.</summary>
        private Mesh Band(float radius, float height, int segments) => Lathe(segments, new Vector2(radius, -height * 0.5f), new Vector2(radius, height * 0.5f));

        /// <summary>
        /// Turns a profile (distance from the y axis, height; upwards along the outside) round that axis. The burn shader
        /// draws both sides, so it needs no thickness. Gentle bends are smooth; six segments or fewer keep their edges.
        /// </summary>
        private Mesh Lathe(int segments, params Vector2[] profile)
        {
            bool hard = segments <= 6;
            var verts = new List<Vector3>();
            var normals = new List<Vector3>();
            var tris = new List<int>();
            for (int i = 0; i + 1 < profile.Length; i++)
            {
                Vector2 a = profile[i], b = profile[i + 1], flat = Facing(profile, i);
                Vector2 low = Smooth(flat, i > 0 ? Facing(profile, i - 1) : flat), high = Smooth(flat, i + 2 < profile.Length ? Facing(profile, i + 1) : flat);
                for (int j = 0; j < segments; j++)
                {
                    float from = j * Mathf.PI * 2f / segments, to = (j + 1) * Mathf.PI * 2f / segments, mid = (from + to) * 0.5f;
                    int v = verts.Count;
                    for (int c = 0; c < 4; c++)
                    {
                        float angle = c % 2 == 0 ? from : to, facing = hard ? mid : angle;
                        Vector2 at = c < 2 ? a : b, slope = c < 2 ? low : high;
                        verts.Add(new Vector3(at.x * Mathf.Cos(angle), at.y, at.x * Mathf.Sin(angle)));
                        normals.Add(new Vector3(slope.x * Mathf.Cos(facing), slope.y, slope.x * Mathf.Sin(facing)));
                    }
                    // Front faces where the normals point.
                    bool flip = Vector3.Dot(Vector3.Cross(verts[v + 3] - verts[v], verts[v + 2] - verts[v + 1]), normals[v]) < 0f;
                    tris.Add(v); tris.Add(flip ? v + 2 : v + 1); tris.Add(flip ? v + 1 : v + 2);
                    tris.Add(v + 1); tris.Add(flip ? v + 2 : v + 3); tris.Add(flip ? v + 3 : v + 2);
                }
            }
            var mesh = new Mesh { name = "Turned" };
            mesh.SetVertices(verts);
            mesh.SetNormals(normals);
            mesh.SetTriangles(tris, 0);
            _made.Add(mesh);
            return mesh;
        }
    }
}
