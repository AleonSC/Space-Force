using Orbital.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// Random 3D asteroids that drift in from just beyond the edge of the current view, fall towards Earth and
    /// get captured into orbit. Entry speed sets how deep they go: each rock is aimed so its periapsis is lower
    /// the faster it arrives (slow ones settle out near the view's edge, fast ones dive close to Earth). At
    /// periapsis a short capture phase bleeds off the excess speed, shedding dust, and leaves it on a
    /// near-circular orbit at that depth. Runs on game time (follows pause and game speed).
    /// Purely cosmetic: does not touch the simulation.
    /// </summary>
    public sealed class AsteroidView : MonoBehaviour
    {
        private const int MaxAsteroids = 32;
        private const int Variants = 4;
        /// <summary>Entry speed as a multiple of circular speed at the spawn radius.</summary>
        private const float MinSpeedFactor = 1.0f, MaxSpeedFactor = 1.9f;
        /// <summary>Capture radius for the slowest arrival, as a fraction of the spawn radius.</summary>
        private const float HighestOrbitFraction = 0.75f;
        /// <summary>Lowest capture radius (just above the reentry altitude).</summary>
        private const float LowestOrbit = 1.08f;
        private const float MinSpawnInterval = 1.2f, MaxSpawnInterval = 3.5f;
        private const float CaptureDuration = 1.6f;
        private const float GrowTime = 1f, FadeTime = 1.5f;

        private enum Phase { Inactive, Incoming, Capturing, Orbiting, Leaving }

        private struct Rock
        {
            public Vector3 pos, vel, spinAxis;
            public float spin, spinRate, sizePx, age, phaseTime, prevRadialSpeed;
            public int variant;
            public Phase phase;
        }

        private GameController _controller;
        private OrbitCamera _camera;
        private EffectsView _fx;
        private readonly Rock[] _rocks = new Rock[MaxAsteroids];
        private readonly System.Random _rng = new System.Random();
        private Mesh[] _meshes;
        private Material _material;
        private readonly Matrix4x4[][] _matrices = new Matrix4x4[Variants][];
        private readonly int[] _counts = new int[Variants];
        private float _nextSpawn = 1f;
        private float _mu;

        /// <summary>The live asteroid field (for hover info), or null.</summary>
        public static AsteroidView Current { get; private set; }

        public int Capacity => MaxAsteroids;

        /// <summary>Read-only view of one asteroid for UI. Returns false for an empty slot.</summary>
        public bool TryGet(int index, out Vector3 pos, out Vector3 vel, out float diameterMeters, out string status)
        {
            ref var r = ref _rocks[index];
            pos = r.pos;
            vel = r.vel;
            diameterMeters = r.sizePx * 14f;
            switch (r.phase)
            {
                case Phase.Incoming: status = "Inbound, falling towards Earth"; break;
                case Phase.Capturing: status = "Being captured into orbit"; break;
                case Phase.Orbiting: status = "Captured in orbit"; break;
                case Phase.Leaving: status = "Drifting away"; break;
                default: status = null; return false;
            }
            return true;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
        }

        private static readonly Color DustColor = new Color(0.62f, 0.56f, 0.5f, 0.55f);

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
                v._matrices[i] = new Matrix4x4[MaxAsteroids];
            }
            v._material = WorldSpace.Lit(new Color(0.52f, 0.47f, 0.43f), 0.12f, 0.05f);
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
            for (int i = 0; i < verts.Length; i++)
            {
                Vector3 d = verts[i].normalized;
                float r = 1f;
                for (int k = 0; k < lumps; k++)
                {
                    float c = Vector3.Dot(d, dirs[k]);
                    if (c > 0.55f) r += amps[k] * Mathf.SmoothStep(0f, 1f, (c - 0.55f) / 0.45f);
                }
                r += 0.04f * Mathf.Sin(d.x * 9f + seed) * Mathf.Sin(d.y * 7f) * Mathf.Sin(d.z * 8f - seed);
                verts[i] = Vector3.Scale(d * (0.5f * r), stretch);
            }
            var mesh = new Mesh { name = "Asteroid" + seed, vertices = verts, triangles = src.triangles, uv = src.uv };
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return mesh;
        }

        private float Rand(float a, float b) => a + (float)_rng.NextDouble() * (b - a);

        private Vector3 RandomDir()
        {
            float u = Rand(-1f, 1f), phi = Rand(0f, Mathf.PI * 2f), s = Mathf.Sqrt(1 - u * u);
            return new Vector3(s * Mathf.Cos(phi), u, s * Mathf.Sin(phi));
        }

        /// <summary>Half-width of the view at Earth's distance: asteroids start just past it.</summary>
        private float ViewRadius()
        {
            var cam = _camera.Camera;
            float half = _camera.Distance * Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
            return half * Mathf.Max(1f, cam.aspect);
        }

        private void Spawn()
        {
            int slot = -1;
            for (int i = 0; i < MaxAsteroids; i++)
                if (_rocks[i].phase == Phase.Inactive) { slot = i; break; }
            if (slot < 0)
            {
                // Full: retire the oldest orbiting rock; the next spawn takes its slot.
                int oldest = -1;
                for (int i = 0; i < MaxAsteroids; i++)
                    if (_rocks[i].phase == Phase.Orbiting && (oldest < 0 || _rocks[i].age > _rocks[oldest].age)) oldest = i;
                if (oldest >= 0) { _rocks[oldest].phase = Phase.Leaving; _rocks[oldest].phaseTime = 0; }
                return;
            }

            float r0 = Mathf.Max(1.6f, ViewRadius() * 1.15f);
            float vc = Mathf.Sqrt(_mu / r0);
            float t = (float)_rng.NextDouble();
            float speed = vc * Mathf.Lerp(MinSpeedFactor, MaxSpeedFactor, t);
            // Faster arrival = deeper capture.
            float rp = Mathf.Lerp(r0 * HighestOrbitFraction, LowestOrbit, t) * Rand(0.96f, 1.04f);
            rp = Mathf.Max(rp, LowestOrbit);

            // Aim: tangential speed whose angular momentum gives periapsis rp.
            // Energy: vp^2 = v0^2 + 2 mu (1/rp - 1/r0); momentum: r0 * vt = rp * vp.
            float vp = Mathf.Sqrt(speed * speed + 2f * _mu * (1f / rp - 1f / r0));
            float vt = Mathf.Min(rp * vp / r0, speed);
            float vr = Mathf.Sqrt(Mathf.Max(0f, speed * speed - vt * vt));

            // Arrival direction: anywhere, but favouring low latitudes so most orbits sit near the bands' plane.
            Vector3 radial = RandomDir();
            radial.y *= 0.5f;
            radial.Normalize();
            // Orbit normal near the equatorial one; most go with the traffic (prograde = normal -up), some against it.
            Vector3 normal = (Vector3.down + RandomDir() * 0.45f).normalized;
            if (_rng.NextDouble() < 0.2) normal = -normal;
            Vector3 tangential = Vector3.Cross(normal, radial);
            if (tangential.sqrMagnitude < 1e-4f) tangential = Vector3.Cross(Vector3.down, radial);
            tangential.Normalize();

            ref var r = ref _rocks[slot];
            r.pos = radial * r0;
            r.vel = -radial * vr + tangential * vt;
            r.prevRadialSpeed = -vr;
            r.spinAxis = RandomDir();
            r.spin = Rand(0f, 360f);
            r.spinRate = Rand(-120f, 120f);
            r.sizePx = Rand(5f, 16f);
            r.variant = _rng.Next(Variants);
            r.age = 0;
            r.phaseTime = 0;
            r.phase = Phase.Incoming;
        }

        private void LateUpdate()
        {
            float dt = _controller.Paused ? 0f : Mathf.Min(Time.unscaledDeltaTime, 0.05f) * _controller.TimeScale;

            _nextSpawn -= dt;
            if (_nextSpawn <= 0)
            {
                Spawn();
                _nextSpawn = Rand(MinSpawnInterval, MaxSpawnInterval);
            }

            for (int v = 0; v < Variants; v++) _counts[v] = 0;
            Vector3 camPos = _camera.transform.position;
            float pixel = _camera.PixelAngle;

            for (int i = 0; i < MaxAsteroids; i++)
            {
                ref var r = ref _rocks[i];
                if (r.phase == Phase.Inactive) continue;

                if (dt > 0) Step(ref r, dt);

                float scale = 1f;
                if (r.phase == Phase.Incoming) scale = Mathf.Clamp01(r.age / GrowTime);
                else if (r.phase == Phase.Leaving)
                {
                    scale = 1f - r.phaseTime / FadeTime;
                    if (scale <= 0) { r.phase = Phase.Inactive; continue; }
                }
                float size = (r.pos - camPos).magnitude * pixel * r.sizePx * scale;
                var rot = Quaternion.AngleAxis(r.spin, r.spinAxis);
                _matrices[r.variant][_counts[r.variant]++] = Matrix4x4.TRS(r.pos, rot, Vector3.one * size);
            }

            for (int v = 0; v < Variants; v++)
                if (_counts[v] > 0)
                    Graphics.DrawMeshInstanced(_meshes[v], 0, _material, _matrices[v], _counts[v], null, ShadowCastingMode.Off, true);
        }

        private void Step(ref Rock r, float dt)
        {
            // Sub-step so low orbits stay accurate at high game speed (~600 steps per orbit).
            float rad = Mathf.Max(r.pos.magnitude, 1f);
            float maxH = 0.012f * rad * Mathf.Sqrt(rad / _mu);
            int n = Mathf.Clamp(Mathf.CeilToInt(dt / maxH), 1, 64);
            float h = dt / n;
            for (int s = 0; s < n; s++)
            {
                float r2 = Mathf.Max(r.pos.sqrMagnitude, 0.01f);
                r.vel += r.pos * (-_mu / (r2 * Mathf.Sqrt(r2))) * h;
                if (r.phase == Phase.Capturing)
                {
                    // Bleed velocity towards a circular orbit at the current radius, in the same orbital plane.
                    float pr = r.pos.magnitude;
                    Vector3 normal = Vector3.Cross(r.pos, r.vel);
                    Vector3 dir = Vector3.Cross(normal, r.pos).normalized;
                    Vector3 circ = dir * Mathf.Sqrt(_mu / pr);
                    r.vel = Vector3.Lerp(r.vel, circ, 1f - Mathf.Exp(-3f * h));
                }
                r.pos += r.vel * h;
            }
            r.age += dt;
            r.phaseTime += dt;
            r.spin += r.spinRate * dt;

            float radialSpeed = Vector3.Dot(r.vel, r.pos.normalized);
            switch (r.phase)
            {
                case Phase.Incoming:
                    // Periapsis reached (radial speed turns outward): start the capture.
                    if (r.prevRadialSpeed < 0 && radialSpeed >= 0)
                    {
                        r.phase = Phase.Capturing;
                        r.phaseTime = 0;
                        _fx.Flash(r.pos, DustColor, 0.8f, 0.4f);
                    }
                    else if (r.age > 300f) { r.phase = Phase.Leaving; r.phaseTime = 0; }
                    break;
                case Phase.Capturing:
                    if (_rng.NextDouble() < 0.4)
                        _fx.Burst(r.pos, r.vel * 0.3f, 1, 0.01f, DustColor, 0.25f, 0.9f);
                    if (r.phaseTime >= CaptureDuration) { r.phase = Phase.Orbiting; r.phaseTime = 0; }
                    break;
            }
            r.prevRadialSpeed = radialSpeed;
        }
    }
}
