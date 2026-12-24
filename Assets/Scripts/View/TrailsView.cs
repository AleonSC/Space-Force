using Orbital.Core;
using Orbital.Physics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Orbital.View
{
    /// <summary>
    /// Ribbons of light behind satellites and rockets: the stretch of orbit each one has just flown, fading out.
    /// Computed from the orbits themselves (so they stay right at any game speed) into a single mesh.
    /// </summary>
    [DefaultExecutionOrder(60)] // after the camera has moved
    public sealed class TrailsView : MonoBehaviour
    {
        private const int MaxTrails = 220, Segments = 14, VertsPer = (Segments + 1) * 2;
        /// <summary>Trail length as a fraction of a full orbit.</summary>
        private const double OrbitShare = 0.075;

        private static readonly Color SatelliteColor = new Color(0.22f, 0.72f, 1f), RocketColor = new Color(1f, 0.55f, 0.18f),
            ShipColor = new Color(0.32f, 1f, 0.6f);

        private GameController _controller;
        private OrbitCamera _camera;
        private Mesh _mesh;
        private readonly Vector3[] _verts = new Vector3[MaxTrails * VertsPer];
        private readonly Color[] _colors = new Color[MaxTrails * VertsPer];
        private int[] _indices;
        private int _shown = -1;

        public static TrailsView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var mesh = new Mesh { name = "Trails", indexFormat = IndexFormat.UInt32 };
            mesh.MarkDynamic();
            var v = WorldSpace.MeshObject("Trails", parent, mesh, WorldSpace.Glow(1.1f)).gameObject.AddComponent<TrailsView>();
            v._controller = controller;
            v._camera = camera;
            v._mesh = mesh;

            var uv = new Vector2[v._verts.Length];
            v._indices = new int[MaxTrails * Segments * 6];
            for (int t = 0, k = 0; t < MaxTrails; t++)
            for (int i = 0; i <= Segments; i++)
            {
                int b = t * VertsPer + i * 2;
                uv[b] = new Vector2((float)i / Segments, 0);
                uv[b + 1] = new Vector2((float)i / Segments, 1);
                if (i == Segments) continue;
                v._indices[k++] = b; v._indices[k++] = b + 1; v._indices[k++] = b + 2;
                v._indices[k++] = b + 2; v._indices[k++] = b + 1; v._indices[k++] = b + 3;
            }
            mesh.vertices = v._verts;
            mesh.uv = uv;
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 150f); // never culled: they reach to the Moon
            return v;
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var objects = sim.State.objects;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            Vector3 cam = _camera.transform.position;
            float pixel = _camera.PixelAngle * 1.5f * WorldSpace.GlowWidth;
            int selected = sim.State.selectedShell;

            int satellites = 0;
            for (int s = 0; s < sim.ShellCount; s++) satellites += sim.GetSatelliteCount(s);
            int every = 1 + satellites / MaxTrails; // busy skies: every second (third...) satellite

            int used = 0;
            for (int n = 0; n < objects.Count && used < MaxTrails; n++)
            {
                var o = objects[n];
                bool rocket = o.kind == ObjectKind.Rocket;
                if (!rocket && (o.kind != ObjectKind.Satellite || !o.IsShip && o.id % every != 0)) continue;

                double span = System.Math.Min(o.orbit.Period * OrbitShare, System.Math.Max(0, t - o.born)); // no trail from before it flew
                Color color = rocket ? RocketColor : o.IsShip ? ShipColor : SatelliteColor;
                float strength = rocket ? 0.9f : o.IsShip ? 0.7f : o.shell == selected ? 0.42f : 0.2f;
                int b = used * VertsPer;
                Vector3 previous = Vector3.zero;
                for (int i = 0; i <= Segments; i++)
                {
                    Vector3 p = WorldSpace.ToUnity(o.orbit.PositionAt(t - span * i / Segments, k));
                    Vector3 view = p - cam;
                    Vector3 along = i == 0 ? p - WorldSpace.ToUnity(o.orbit.PositionAt(t - span / Segments, k)) : previous - p;
                    float fade = 1f - (float)i / Segments;
                    Vector3 side = Vector3.Cross(along, view).normalized * (OrbitCamera.SizeDistance(p, view.magnitude) * pixel * 0.5f * (0.35f + 0.65f * fade));
                    _verts[b + i * 2] = p - side;
                    _verts[b + i * 2 + 1] = p + side;
                    color.a = strength * fade * fade;
                    _colors[b + i * 2] = _colors[b + i * 2 + 1] = color;
                    previous = p;
                }
                used++;
            }

            _mesh.SetVertices(_verts, 0, _verts.Length, MeshUpdateFlags.DontRecalculateBounds);
            _mesh.SetColors(_colors, 0, _colors.Length, MeshUpdateFlags.DontRecalculateBounds);
            if (used == _shown) return;
            _shown = used;
            _mesh.SetIndices(_indices, 0, used * Segments * 6, MeshTopology.Triangles, 0, false);
        }
    }
}
