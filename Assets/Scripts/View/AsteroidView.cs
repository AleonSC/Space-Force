using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// Draws the simulation's asteroids (<see cref="GameState.asteroids"/>). Before its capture time an asteroid
    /// falls in on a hyperbolic path that ends exactly at the start of its orbit (integrated backwards from that
    /// point, so it always arrives where the simulation says), then a short capture phase blends it onto its orbit,
    /// shedding dust. It shrinks away before it leaves. Runs on render time (follows pause and game speed).
    /// </summary>
    public sealed class AsteroidView : MonoBehaviour
    {
        private const int MaxDrawn = 64;
        private const int Variants = 4;
        private const float CaptureDuration = 1.6f;
        private const float GrowTime = 1f, FadeTime = 3f;
        private const int MaxSubsteps = 4096;

        /// <summary>The fall-in path of one asteroid: a leapfrog integration, stepped to the render time.</summary>
        private sealed class Rock
        {
            public Vector3 pos, vel, spinAxis;
            public double time;
            public float spinRate, sizePx;
            public int variant;
        }

        private GameController _controller;
        private OrbitCamera _camera;
        private EffectsView _fx;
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
            if (t >= a.arrival)
            {
                a.orbit.StateAt(t, _controller.Sim.Physics, out _, out Vec3d v);
                vel = WorldSpace.ToUnity(v);
            }
            else vel = r.vel;
            diameterMeters = r.sizePx * 14f;
            string phase = t < a.arrival ? "Inbound, falling towards Earth"
                : t < a.arrival + CaptureDuration ? "Being captured into orbit"
                : a.departure - t < FadeTime ? "Drifting away"
                : "Captured in orbit";
            var sim = _controller.Sim;
            status = phase + "\nRecovery pays $" + NumberFormatter.Format(sim.GetRecoveryPayout(a)) + ", sweeps " +
                     NumberFormatter.Format(sim.GetRecoverySweep(a)) + " debris  [M] to plan";
            return true;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        private static readonly Color DustColor = new Color(0.62f, 0.56f, 0.5f, 0.55f);

        /// <summary>Unity-space position of asteroid <paramref name="id"/> as drawn this frame (for markers).</summary>
        public bool TryGetDrawnPosition(int id, out Vector3 pos) => _drawn.TryGetValue(id, out pos);

        public static AsteroidView Create(Transform parent, GameController controller, OrbitCamera camera, EffectsView fx)
        {
            var go = new GameObject("Asteroids");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<AsteroidView>();
            v._controller = controller;
            v._camera = camera;
            v._fx = fx;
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

        /// <summary>A new rock starts at its capture point with its inbound (hyperbolic) velocity, at the capture time.</summary>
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
                sizePx = 6f + Hash(a.id, 5) * 9f,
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
                if (t >= a.arrival + CaptureDuration) pos = WorldSpace.ToUnity(a.orbit.PositionAt(t, k));
                else
                {
                    Integrate(r, t);
                    pos = r.pos;
                    if (t >= a.arrival)
                    {
                        // Capture: blend the free path onto the orbit, shedding dust.
                        float w = Mathf.SmoothStep(0f, 1f, (float)((t - a.arrival) / CaptureDuration));
                        pos = Vector3.Lerp(r.pos, WorldSpace.ToUnity(a.orbit.PositionAt(t, k)), w);
                        if (!_controller.Paused && Random.value < 0.4f)
                            _fx.Burst(pos, r.vel * 0.3f, 1, 0.01f, DustColor, 0.25f, 0.9f);
                    }
                }
                _drawn[a.id] = pos;

                float scale = Mathf.Clamp01((float)((t - fallStart) / GrowTime)) * Mathf.Clamp01((float)((a.departure - t) / FadeTime));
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
        /// backwards. The first call runs backwards from the capture point to the start of the fall.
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
