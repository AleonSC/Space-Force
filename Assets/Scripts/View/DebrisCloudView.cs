using Orbital.Physics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// The untracked debris population. The simulation only knows a count per band and inclination family,
    /// so this view keeps a stable set of representative orbits per (band, family) bin (inside the band,
    /// near the family's inclination, random node and phase) and shows as many of them as the bin holds.
    /// Each one is propagated like a real orbit (Kepler plus J2 drift), so the cloud flows and precesses.
    /// </summary>
    public sealed class DebrisCloudView : MonoBehaviour
    {
        private const int MaxPerBin = 900;
        private const int Batch = 1023;

        private Orbital.Core.GameController _controller;
        private OrbitCamera _camera;
        private OrbitalElements[][] _slots; // [shell * families + family]
        private int[] _generated;
        private System.Random[] _rngs;
        private Mesh _mesh;
        private Material _material;
        private Matrix4x4[] _matrices = new Matrix4x4[256];
        private readonly Matrix4x4[] _batch = new Matrix4x4[Batch];
        private Quaternion[] _spins;

        public static DebrisCloudView Create(Transform parent, Orbital.Core.GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("UntrackedDebris");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<DebrisCloudView>();
            v._controller = controller;
            v._camera = camera;
            int bins = controller.Config.shells.Length * controller.Config.FamilyCount;
            v._slots = new OrbitalElements[bins][];
            v._generated = new int[bins];
            v._rngs = new System.Random[bins];
            for (int b = 0; b < bins; b++)
            {
                v._slots[b] = new OrbitalElements[MaxPerBin];
                v._rngs[b] = new System.Random(1000 + b * 7919);
            }
            v._mesh = WorldSpace.Cube;
            v._material = WorldSpace.Lit(new Color(0.62f, 0.6f, 0.58f), 0.2f, 0.4f, new Color(0.08f, 0.07f, 0.06f));
            v._spins = new Quaternion[64];
            var rng = new System.Random(3);
            for (int i = 0; i < v._spins.Length; i++)
                v._spins[i] = Quaternion.Euler((float)rng.NextDouble() * 360, (float)rng.NextDouble() * 360, (float)rng.NextDouble() * 360);
            return v;
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var cfg = sim.Config;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            int families = cfg.FamilyCount;
            // ~1.6 px per piece wherever it is, so the real gaps between pieces show at every zoom.
            float pixel = _camera.PixelAngle * 1.6f;
            Vector3 camPos = _camera.transform.position;
            int total = 0;

            for (int s = 0; s < sim.State.shells.Length; s++)
            {
                var untracked = sim.State.shells[s].untracked;
                for (int f = 0; f < families; f++)
                {
                    int bin = s * families + f;
                    int show = Mathf.Min(MaxPerBin, Mathf.RoundToInt((float)untracked[f]));
                    while (_generated[bin] < show) Generate(bin, s, f, k);
                    var slots = _slots[bin];
                    if (_matrices.Length < total + show) System.Array.Resize(ref _matrices, Mathf.NextPowerOfTwo(total + show));
                    for (int i = 0; i < show; i++)
                    {
                        Vector3 p = WorldSpace.ToUnity(slots[i].PositionAt(t, k));
                        _matrices[total++] = Matrix4x4.TRS(p, _spins[i & 63], Vector3.one * ((p - camPos).magnitude * pixel));
                    }
                }
            }

            for (int start = 0; start < total; start += Batch)
            {
                int n = Mathf.Min(Batch, total - start);
                System.Array.Copy(_matrices, start, _batch, 0, n);
                Graphics.DrawMeshInstanced(_mesh, 0, _material, _batch, n, null, ShadowCastingMode.Off, false);
            }
        }

        private void Generate(int bin, int shell, int family, in PhysicsConstants k)
        {
            var rng = _rngs[bin];
            var sc = _controller.Config.shells[shell];
            double lo = System.Math.Max(sc.innerRadius, _controller.Config.reentryRadius + 0.03);
            double hi = System.Math.Min(sc.outerRadius, sc.ringRadius + (sc.ringRadius - sc.innerRadius));
            // Bias toward the ring (where the traffic that made the debris lives).
            double u = rng.NextDouble() - rng.NextDouble();
            double a = sc.ringRadius + u * (u > 0 ? hi - sc.ringRadius : sc.ringRadius - lo);
            double inc = _controller.Config.FamilyInclination(family) + (rng.NextDouble() - 0.5) * 0.08;
            var el = new OrbitalElements
            {
                a = a, e = rng.NextDouble() * 0.03, i = inc,
                raan = rng.NextDouble() * System.Math.PI * 2, argp = rng.NextDouble() * System.Math.PI * 2,
                m0 = rng.NextDouble() * System.Math.PI * 2, epoch = 0
            };
            el.UpdateRates(k);
            _slots[bin][_generated[bin]++] = el;
        }
    }
}
