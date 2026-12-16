using Orbital.Core;
using Orbital.Physics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// Draws every tracked object (satellites, dead satellites, stages, fairings, fragments, rockets on their
    /// transfer orbits) with GPU instancing, propagating each one's orbital elements to the render time, plus
    /// the flight phases the simulation does not track: ascents and reusable-booster fly-backs.
    /// Meshes are drawn larger than the collision radii (scaled with zoom) so they stay readable.
    /// </summary>
    public sealed class ObjectsView : MonoBehaviour
    {
        private const int Batch = 1023;
        /// <summary>Pixels per unit of mesh scale: a satellite (panels ~2 units wide) is ~6 px across.</summary>
        private const float PixelsPerUnitScale = 3f;

        private sealed class Kind
        {
            public Mesh mesh;
            public Material material;
            public float scale;
            public Matrix4x4[] matrices = new Matrix4x4[64];
            public int count;

            public void Add(in Matrix4x4 m)
            {
                if (count == matrices.Length) System.Array.Resize(ref matrices, count * 2);
                matrices[count++] = m;
            }
        }

        private GameController _controller;
        private OrbitCamera _camera;
        private EffectsView _fx;
        private Kind[] _kinds;
        private Kind _ascent, _returning, _shield;
        private Matrix4x4[] _batch = new Matrix4x4[Batch];
        private float _exhaustTimer;

        public static ObjectsView Create(Transform parent, GameController controller, OrbitCamera camera, EffectsView fx)
        {
            var go = new GameObject("Objects");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<ObjectsView>();
            v._controller = controller;
            v._camera = camera;
            v._fx = fx;
            v.Build();
            return v;
        }

        private void Build()
        {
            var cube = WorldSpace.Cube;
            var cyl = WorldSpace.Cylinder;
            var sph = WorldSpace.Sphere;
            Mesh satellite = WorldSpace.Combine("Satellite",
                (cube, WorldSpace.TRS(Vector3.zero, Vector3.zero, new Vector3(0.36f, 0.36f, 0.5f))),
                (cube, WorldSpace.TRS(new Vector3(0.62f, 0, 0), Vector3.zero, new Vector3(0.85f, 0.02f, 0.34f))),
                (cube, WorldSpace.TRS(new Vector3(-0.62f, 0, 0), Vector3.zero, new Vector3(0.85f, 0.02f, 0.34f))),
                (cyl, WorldSpace.TRS(new Vector3(0, -0.24f, 0), Vector3.zero, new Vector3(0.22f, 0.04f, 0.22f))));
            Mesh rocket = WorldSpace.Combine("Rocket",
                (cyl, WorldSpace.TRS(Vector3.zero, Vector3.zero, new Vector3(0.22f, 0.55f, 0.22f))),
                (sph, WorldSpace.TRS(new Vector3(0, 0.55f, 0), Vector3.zero, new Vector3(0.22f, 0.42f, 0.22f))));
            Mesh booster = WorldSpace.Combine("Booster",
                (cyl, WorldSpace.TRS(Vector3.zero, Vector3.zero, new Vector3(0.26f, 0.7f, 0.26f))),
                (cube, WorldSpace.TRS(new Vector3(0, -0.6f, 0), new Vector3(0, 45, 0), new Vector3(0.5f, 0.12f, 0.04f))),
                (cube, WorldSpace.TRS(new Vector3(0, -0.6f, 0), new Vector3(0, -45, 0), new Vector3(0.5f, 0.12f, 0.04f))));
            Mesh stage = WorldSpace.Combine("UpperStage",
                (cyl, WorldSpace.TRS(Vector3.zero, Vector3.zero, new Vector3(0.24f, 0.32f, 0.24f))),
                (cyl, WorldSpace.TRS(new Vector3(0, -0.38f, 0), Vector3.zero, new Vector3(0.14f, 0.07f, 0.14f))));
            Mesh fairing = WorldSpace.Combine("Fairing",
                (cube, WorldSpace.TRS(Vector3.zero, Vector3.zero, new Vector3(0.24f, 0.6f, 0.05f))),
                (cube, WorldSpace.TRS(new Vector3(0, 0.36f, 0.03f), new Vector3(30, 0, 0), new Vector3(0.2f, 0.2f, 0.05f))));
            Mesh fragment = WorldSpace.Combine("Fragment",
                (cube, WorldSpace.TRS(Vector3.zero, new Vector3(20, 35, 10), new Vector3(0.5f, 0.18f, 0.3f))),
                (cube, WorldSpace.TRS(new Vector3(0.12f, 0.08f, 0), new Vector3(-30, 10, 50), new Vector3(0.28f, 0.1f, 0.22f))));

            var count = System.Enum.GetValues(typeof(ObjectKind)).Length;
            _kinds = new Kind[count];
            _kinds[(int)ObjectKind.Satellite] = new Kind { mesh = satellite, scale = 1f,
                material = WorldSpace.Lit(new Color(0.82f, 0.88f, 0.95f), 0.6f, 0.5f, new Color(0.05f, 0.18f, 0.3f)) };
            _kinds[(int)ObjectKind.DeadSatellite] = new Kind { mesh = satellite, scale = 1f,
                material = WorldSpace.Lit(new Color(0.34f, 0.32f, 0.31f), 0.2f, 0.3f) };
            _kinds[(int)ObjectKind.Booster] = new Kind { mesh = booster, scale = 1.1f,
                material = WorldSpace.Lit(new Color(0.78f, 0.74f, 0.7f), 0.3f, 0.1f) };
            _kinds[(int)ObjectKind.UpperStage] = new Kind { mesh = stage, scale = 0.9f,
                material = WorldSpace.Lit(new Color(0.66f, 0.66f, 0.68f), 0.4f, 0.4f) };
            _kinds[(int)ObjectKind.Fairing] = new Kind { mesh = fairing, scale = 1.2f,
                material = WorldSpace.Lit(new Color(0.9f, 0.88f, 0.84f), 0.3f, 0f) };
            _kinds[(int)ObjectKind.Fragment] = new Kind { mesh = fragment, scale = 1.3f,
                material = WorldSpace.Lit(new Color(0.78f, 0.5f, 0.36f), 0.3f, 0.5f, new Color(0.12f, 0.04f, 0.02f)) };
            var rocketMat = WorldSpace.Lit(Color.white, 0.5f, 0.2f, new Color(0.25f, 0.1f, 0.02f));
            _kinds[(int)ObjectKind.Rocket] = new Kind { mesh = rocket, scale = 1.2f, material = rocketMat };
            _ascent = new Kind { mesh = rocket, scale = 1.5f, material = rocketMat };
            _returning = new Kind { mesh = booster, scale = 1.1f, material = _kinds[(int)ObjectKind.Booster].material };
            _shield = new Kind { mesh = WorldSpace.Sphere, scale = 2.1f, material = WorldSpace.Unlit(new Color(0.4f, 0.85f, 1f, 0.16f)) };
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var state = sim.State;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            // Objects are drawn a few pixels across wherever they are (like a tracking map), so the true
            // spacing between them shows; only the launch cam's target is drawn as a large model.
            float pixel = _camera.PixelAngle * PixelsPerUnitScale;
            Vector3 camPos = _camera.transform.position;
            float hero = _camera.HeroSize;
            int heroId = _controller.FollowedObjectId;
            int heroLaunch = _controller.FollowedObjectId < 0 ? _controller.FollowedLaunchId : -1;
            foreach (var kind in _kinds) if (kind != null) kind.count = 0;
            _ascent.count = _returning.count = _shield.count = 0;

            _exhaustTimer += Time.deltaTime;
            bool emit = _exhaustTimer >= 0.03f;
            if (emit) _exhaustTimer = 0;

            var list = state.objects;
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i];
                var kind = _kinds[(int)o.kind];
                if (kind == null) continue;
                o.orbit.StateAt(t, k, out Vec3d pd, out Vec3d vd);
                Vector3 p = WorldSpace.ToUnity(pd), v = WorldSpace.ToUnity(vd);
                float size = (p - camPos).magnitude * pixel;
                if (o.id == heroId) size = Mathf.Max(size, hero);
                Quaternion rot;
                switch (o.kind)
                {
                    case ObjectKind.Satellite:
                        rot = Quaternion.LookRotation(v, p); // panels along the orbit normal, dish to nadir
                        if (LaunchMods.Has(o.mods, LaunchMod.Shield))
                            _shield.Add(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (size * _shield.scale * 0.35f)));
                        break;
                    case ObjectKind.Rocket:
                        rot = Quaternion.FromToRotation(Vector3.up, v);
                        if (emit && t - o.born < 0.6) _fx.Exhaust(p - v.normalized * size * 0.8f, -v.normalized, size);
                        break;
                    default:
                        float h = WorldSpace.Hash01(o.id);
                        rot = Quaternion.Euler(h * 360f + (float)t * (40f + 90f * h), h * 720f + (float)t * 25f, h * 1080f);
                        break;
                }
                kind.Add(Matrix4x4.TRS(p, rot, Vector3.one * (size * kind.scale)));
            }

            // Flights the simulation does not track as objects yet (ascent) or any more (booster fly-back).
            var launches = state.launches;
            for (int i = 0; i < launches.Count; i++)
            {
                var l = launches[i];
                if (l.phase == 0 && t >= l.t0)
                {
                    Vector3 p = Trajectory.Ascent(sim, l, t, out Vector3 dir);
                    float size = (p - camPos).magnitude * pixel;
                    if (l.id == heroLaunch) size = Mathf.Max(size, hero);
                    _ascent.Add(Matrix4x4.TRS(p, Quaternion.FromToRotation(Vector3.up, dir), Vector3.one * (size * _ascent.scale)));
                    if (emit && t < l.ascentEnd - l.coast) _fx.Exhaust(p - dir * size * 1.2f, -dir, size * 1.6f); // engines off while coasting
                    if (LaunchMods.Has(l.mods, LaunchMod.Shield))
                        _shield.Add(Matrix4x4.TRS(p, Quaternion.identity, Vector3.one * (size * _shield.scale * 0.45f)));
                }
                if (l.phase > 0 && LaunchMods.Has(l.mods, LaunchMod.ReusableBooster) && t - l.ascentEnd < Trajectory.BoosterReturnTime)
                {
                    Vector3 p = Trajectory.BoosterReturn(sim, l, t, out Vector3 dir, out float progress);
                    float size = (p - camPos).magnitude * pixel;
                    // Engines first: it flies tail-forward on its way back.
                    _returning.Add(Matrix4x4.TRS(p, Quaternion.FromToRotation(Vector3.down, dir), Vector3.one * (size * _returning.scale)));
                    if (emit && (progress < 0.15f || progress > 0.75f)) _fx.Exhaust(p + dir * size * 0.9f, dir, size);
                }
            }

            foreach (var kind in _kinds) if (kind != null) Draw(kind);
            Draw(_ascent);
            Draw(_returning);
            DrawShields();
        }

        private void Draw(Kind kind)
        {
            for (int start = 0; start < kind.count; start += Batch)
            {
                int n = Mathf.Min(Batch, kind.count - start);
                System.Array.Copy(kind.matrices, start, _batch, 0, n);
                Graphics.DrawMeshInstanced(kind.mesh, 0, kind.material, _batch, n, null, ShadowCastingMode.Off, false);
            }
        }

        /// <summary>Shield bubbles: translucent, gently pulsing.</summary>
        private void DrawShields()
        {
            if (_shield.count == 0) return;
            var c = _shield.material.color;
            c.a = 0.13f + 0.05f * Mathf.Sin(Time.unscaledTime * 4f);
            _shield.material.color = c;
            Draw(_shield);
        }
    }
}
