using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// Draws the simulation's asteroids (<see cref="GameState.asteroids"/>). An asteroid falls in on a hyperbola whose
    /// lowest point is the start of its orbit (integrated backwards from there, so it always arrives where the
    /// simulation says), slows down there, and at the end of its stay speeds up again and flies off on another one.
    /// Bigger asteroids are drawn bigger. Runs on render time (follows pause and game speed).
    /// </summary>
    public sealed class AsteroidView : MonoBehaviour
    {
        private const int MaxDrawn = 64;
        private const int Variants = 4;
        private const float GrowTime = 6f, FadeTime = 10f;
        private const int MaxSubsteps = 4096;

        /// <summary>The path of one asteroid to or from deep space: a leapfrog integration, stepped to the render time.</summary>
        private sealed class Rock
        {
            public Vector3 pos, vel, spinAxis;
            public double time;
            public float spinRate, sizePx;
            public int variant;
            public bool leaving;
        }

        private GameController _controller;
        private OrbitCamera _camera;
        private readonly Dictionary<int, Rock> _rocks = new Dictionary<int, Rock>();
        private readonly List<int> _stale = new List<int>();
        private readonly Dictionary<int, Vector3> _drawn = new Dictionary<int, Vector3>();
        private Mesh[] _meshes;
        private Material _material;
        private readonly Matrix4x4[][] _matrices = new Matrix4x4[Variants][];
        private readonly int[] _counts = new int[Variants];
        private float _mu;

        /// <summary>The live asteroid field (for hover info), or null.</summary>
        public static AsteroidView Current { get; private set; }

        /// <summary>Number of asteroid indices <see cref="TryGet"/> accepts (the simulation's asteroid list).</summary>
        public int Capacity => _controller.Sim.State.asteroids.Count;

        /// <summary>Read-only view of asteroid <paramref name="index"/> (in the simulation's list) as drawn this frame.</summary>
        public bool TryGet(int index, out Vector3 pos, out Vector3 vel, out float diameterMeters, out string status)
        {
            pos = vel = default;
            diameterMeters = 0;
            status = null;
            var list = _controller.Sim.State.asteroids;
            if (index < 0 || index >= list.Count) return false;
            var a = list[index];
            if (!_drawn.TryGetValue(a.id, out pos) || !_rocks.TryGetValue(a.id, out var r)) return false;
            double t = _controller.RenderTime;
            if (a.InOrbitAt(t))
            {
                a.orbit.StateAt(t, _controller.Sim.Physics, out _, out Vec3d v);
                vel = WorldSpace.ToUnity(v);
            }
            else vel = r.vel;
            diameterMeters = (float)a.diameter;
            var sim = _controller.Sim;
            status = t < a.arrival ? "Falling in, in orbit in " + NumberFormatter.Clock(a.arrival - t)
                : t >= a.departure ? "Leaving for deep space"
                : "In orbit, leaves in " + NumberFormatter.Clock(a.departure - t);
            if (a.mined) status += "\nMined out";
            else if (sim.GetMission(a.id) != null) status += "\nA mining ship is on its way";
            else if (t < a.departure) status += "\nOre worth $" + NumberFormatter.Format(sim.GetOreValue(a)) + "  [M] to mine it";
            return true;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        /// <summary>Unity-space position of asteroid <paramref name="id"/> as drawn this frame (for markers).</summary>
        public bool TryGetDrawnPosition(int id, out Vector3 pos) => _drawn.TryGetValue(id, out pos);

        public static AsteroidView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("Asteroids");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<AsteroidView>();
            v._controller = controller;
            v._camera = camera;
            v._mu = (float)controller.Sim.Physics.mu;
            Current = v;
            v._meshes = new Mesh[Variants];
            for (int i = 0; i < Variants; i++)
            {
                v._meshes[i] = MakeRockMesh(i);
                v._matrices[i] = new Matrix4x4[MaxDrawn];
            }
            v._material = WorldSpace.Lit(Color.white, 0.1f, null, 0.12f);
            return v;
        }

        /// <summary>A lumpy, cratered rock: a sphere with its vertices pushed in/out by smooth directional noise.
        /// Displacement depends only on vertex direction, so the sphere's seam vertices stay welded.</summary>
        private static Mesh MakeRockMesh(int seed)
        {
            var src = WorldSpace.Sphere;
            var verts = src.vertices;
            var rng = new System.Random(7000 + seed * 31);
            const int lumps = 9;
            var dirs = new Vector3[lumps];
            var amps = new float[lumps];
            for (int k = 0; k < lumps; k++)
            {
                dirs[k] = new Vector3((float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1, (float)rng.NextDouble() * 2 - 1).normalized;
                amps[k] = (float)(rng.NextDouble() * 0.5 - 0.22); // mostly dents (craters), some bulges
            }
            var stretch = new Vector3(1f + (float)rng.NextDouble() * 0.5f, 0.75f + (float)rng.NextDouble() * 0.2f, 0.85f + (float)rng.NextDouble() * 0.2f);
            var colors = new Color[verts.Length];
            Color high = new Color(0.56f, 0.49f, 0.43f), low = new Color(0.27f, 0.23f, 0.21f);
            bool linear = QualitySettings.activeColorSpace == ColorSpace.Linear;
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 d = verts[i].normalized;
                float r = 1f;
                for (int k = 0; k < lumps; k++)
                {
                    float dot = Vector3.Dot(d, dirs[k]);
                    if (dot > 0.55f) r += amps[k] * Mathf.SmoothStep(0f, 1f, (dot - 0.55f) / 0.45f);
                }
                r += 0.04f * Mathf.Sin(d.x * 9f + seed) * Mathf.Sin(d.y * 7f) * Mathf.Sin(d.z * 8f - seed);
                verts[i] = Vector3.Scale(d * (0.5f * r), stretch);
                Color c = Color.Lerp(low, high, Mathf.InverseLerp(0.8f, 1.08f, r)); // dark crater floors, lighter ridges
                colors[i] = linear ? c.linear : c;
            }
            var mesh = new Mesh { name = "Asteroid" + seed, vertices = verts, triangles = src.triangles, colors = colors };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private static float Hash(int id, int salt)
        {
            uint x = (uint)(id * 73856093) ^ (uint)(salt * 19349663);
            x ^= x << 13; x ^= x >> 17; x ^= x << 5;
            return (x & 0xffffff) / (float)0x1000000;
        }

        /// <summary>Drawn size: 7 pixels at 300 m, about 24 at 10 km (at true scale none would be visible).</summary>
        private static float PixelSize(double diameter) => 7f + 11f * Mathf.Log10(Mathf.Max(1f, (float)diameter / 300f));

        /// <summary>Puts a rock on the hyperbola it leaves on: the orbit's own direction at that moment, at escape speed and a bit.</summary>
        private void Leave(Rock r, Asteroid a)
        {
            var k = _controller.Sim.Physics;
            a.orbit.StateAt(a.departure, k, out Vec3d p, out Vec3d v);
            r.pos = WorldSpace.ToUnity(p);
            r.vel = WorldSpace.ToUnity(v.Normalized * (System.Math.Sqrt(2 * k.mu / p.Length) * 1.06));
            r.time = a.departure;
            r.leaving = true;
        }

        /// <summary>A new rock starts where its orbit begins, with its inbound (hyperbolic) velocity, at the arrival time.</summary>
        private Rock NewRock(Asteroid a)
        {
            var k = _controller.Sim.Physics;
            a.orbit.StateAt(a.arrival, k, out Vec3d p, out Vec3d v);
            var spin = new Vector3(Hash(a.id, 1) * 2 - 1, Hash(a.id, 2) * 2 - 1, Hash(a.id, 3) * 2 - 1);
            return new Rock
            {
                pos = WorldSpace.ToUnity(p),
                vel = WorldSpace.ToUnity(v * a.entryFactor),
                time = a.arrival,
                spinAxis = spin.sqrMagnitude > 1e-4f ? spin.normalized : Vector3.up,
                spinRate = (Hash(a.id, 4) * 2 - 1) * 120f,
                sizePx = PixelSize(a.diameter),
                variant = (int)(Hash(a.id, 6) * Variants) % Variants
            };
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            for (int v = 0; v < Variants; v++) _counts[v] = 0;
            Vector3 camPos = _camera.transform.position;
            float pixel = _camera.PixelAngle;
            float game = (float)t;

            foreach (var key in _rocks.Keys) _stale.Add(key);
            var list = sim.State.asteroids;
            for (int i = 0; i < list.Count; i++)
            {
                var a = list[i];
                _stale.Remove(a.id);
                if (!_rocks.TryGetValue(a.id, out var r)) _rocks[a.id] = r = NewRock(a);
                double fallStart = a.arrival - sim.Config.asteroidFallTime;
                if (t < fallStart) continue;

                Vector3 pos;
                if (a.InOrbitAt(t)) pos = WorldSpace.ToUnity(a.orbit.PositionAt(t, k));
                else
                {
                    if (t >= a.departure && !r.leaving) Leave(r, a);
                    Integrate(r, t);
                    pos = r.pos;
                }
                _drawn[a.id] = pos;

                double gone = a.departure + sim.Config.asteroidFallTime;
                float scale = Mathf.Clamp01((float)((t - fallStart) / GrowTime)) * Mathf.Clamp01((float)((gone - t) / FadeTime));
                if (scale <= 0) continue;
                int vi = r.variant;
                if (_counts[vi] >= MaxDrawn) continue;
                float size = (pos - camPos).magnitude * pixel * r.sizePx * scale;
                var rot = Quaternion.AngleAxis(r.spinRate * game, r.spinAxis);
                _matrices[vi][_counts[vi]++] = Matrix4x4.TRS(pos, rot, Vector3.one * size);
            }
            foreach (int id in _stale) { _rocks.Remove(id); _drawn.Remove(id); }
            _stale.Clear();

            for (int v = 0; v < Variants; v++)
                if (_counts[v] > 0)
                    Graphics.DrawMeshInstanced(_meshes[v], 0, _material, _matrices[v], _counts[v], null, ShadowCastingMode.Off, false);
        }

        /// <summary>
        /// Leapfrog (time-reversible) two-body steps from the rock's time to <paramref name="t"/>, forwards or
        /// backwards. The first call runs backwards from the start of the orbit to the start of the fall.
        /// </summary>
        private void Integrate(Rock r, double t)
        {
            double span = t - r.time;
            if (System.Math.Abs(span) < 1e-6) return;
            float rad = Mathf.Max(r.pos.magnitude, 1f);
            float maxH = 0.01f * rad * Mathf.Sqrt(rad / _mu);
            int n = Mathf.Clamp(Mathf.CeilToInt((float)System.Math.Abs(span) / maxH), 1, MaxSubsteps);
            float h = (float)(span / n);
            for (int s = 0; s < n; s++)
            {
                r.vel += Accel(r.pos) * (0.5f * h);
                r.pos += r.vel * h;
                r.vel += Accel(r.pos) * (0.5f * h);
            }
            r.time = t;
        }

        private Vector3 Accel(Vector3 p)
        {
            float r2 = Mathf.Max(p.sqrMagnitude, 0.01f);
            return p * (-_mu / (r2 * Mathf.Sqrt(r2)));
        }
    }
}
