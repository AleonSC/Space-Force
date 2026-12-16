using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The Earth (procedural texture, turning at the simulation's rotation rate), its atmosphere, the launch
    /// site, the sun, a star field and one guide ring per orbital band coloured by that band's collision risk.
    /// </summary>
    public sealed class EarthView : MonoBehaviour
    {
        private GameController _controller;
        private OrbitCamera _camera;
        private Transform _earth, _site;
        private LineRenderer[] _rings, _bandEdges;
        private const int RingSegments = 160;
        private int _framedShell = -1;

        public static EarthView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("Earth");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<EarthView>();
            v._controller = controller;
            v._camera = camera;
            v.Build();
            return v;
        }

        private void Build()
        {
            var cfg = _controller.Config;
            float R = (float)cfg.earthRadius;

            var earth = new GameObject("Globe");
            earth.transform.SetParent(transform, false);
            earth.transform.localScale = Vector3.one * (2 * R);
            earth.AddComponent<MeshFilter>().sharedMesh = WorldSpace.Sphere;
            var mat = WorldSpace.Lit(Color.white, 0.25f, 0f);
            mat.mainTexture = BuildEarthTexture(512, 256);
            earth.AddComponent<MeshRenderer>().sharedMaterial = mat;
            _earth = earth.transform;

            // Atmosphere: the reentry radius, where drag finishes things off.
            var atmo = new GameObject("Atmosphere");
            atmo.transform.SetParent(transform, false);
            atmo.transform.localScale = Vector3.one * (2 * (float)cfg.reentryRadius);
            atmo.AddComponent<MeshFilter>().sharedMesh = WorldSpace.Sphere;
            atmo.AddComponent<MeshRenderer>().sharedMaterial = WorldSpace.Unlit(new Color(0.35f, 0.65f, 1f, 0.07f));

            var site = new GameObject("LaunchSite");
            site.transform.SetParent(transform, false);
            site.transform.localScale = Vector3.one * 0.035f;
            site.AddComponent<MeshFilter>().sharedMesh = WorldSpace.Sphere;
            site.AddComponent<MeshRenderer>().sharedMaterial = WorldSpace.Lit(new Color(1f, 0.6f, 0.2f), 0.5f, 0f, new Color(1f, 0.45f, 0.1f));
            _site = site.transform;

            SetupLighting();
            BuildStars();

            int n = cfg.shells.Length;
            _rings = new LineRenderer[n];
            _bandEdges = new LineRenderer[n];
            for (int s = 0; s < n; s++)
            {
                _rings[s] = WorldSpace.Line("Band " + cfg.shells[s].name, transform, Color.white, 0.01f, true);
                Circle(_rings[s], (float)cfg.shells[s].ringRadius);
                _bandEdges[s] = WorldSpace.Line("Edge " + cfg.shells[s].name, transform, Color.white, 0.005f, true);
                Circle(_bandEdges[s], (float)cfg.shells[s].outerRadius);
            }
        }

        private static void Circle(LineRenderer lr, float r)
        {
            lr.positionCount = RingSegments;
            for (int i = 0; i < RingSegments; i++)
            {
                float a = i * Mathf.PI * 2 / RingSegments;
                lr.SetPosition(i, new Vector3(Mathf.Cos(a) * r, 0, Mathf.Sin(a) * r));
            }
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            double t = _controller.RenderTime;
            float angle = (float)(sim.Physics.EarthRotationRate * t * Mathf.Rad2Deg);
            _earth.localRotation = Quaternion.AngleAxis(-angle, Vector3.up); // ccw about north, seen from above
            _site.localPosition = WorldSpace.ToUnity(sim.SitePosition(t)) * 1.003f;
            _site.localScale = Vector3.one * _camera.PixelsAt(_site.position, 9f);

            float width = 0.0022f * _camera.Distance;
            int selected = sim.State.selectedShell;
            if (selected != _framedShell)
            {
                // Real proportions span 1 to 8 Earth radii: frame the band being played.
                _framedShell = selected;
                _camera.FrameRadius((float)_controller.Config.shells[selected].outerRadius);
            }
            for (int s = 0; s < _rings.Length; s++)
            {
                bool sel = s == selected;
                Color c = ViewColors.Risk(sim.GetRisk(s));
                if (sim.State.shells[s].runaway) c = Color.Lerp(c, Color.white, 0.3f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f)));
                c.a = sel ? 0.55f : 0.22f;
                _rings[s].startColor = _rings[s].endColor = c;
                _rings[s].widthMultiplier = width * (sel ? 1.6f : 1f);
                c.a = sel ? 0.18f : 0.06f;
                _bandEdges[s].startColor = _bandEdges[s].endColor = c;
                _bandEdges[s].widthMultiplier = width * 0.6f;
            }
        }

        private static void SetupLighting()
        {
            Light sun = null;
#if UNITY_2022_2_OR_NEWER
            foreach (var l in Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
#else
            foreach (var l in Object.FindObjectsOfType<Light>())
#endif
                if (l.type == LightType.Directional) { sun = l; break; }
            if (sun == null) sun = new GameObject("Sun").AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1f, 0.97f, 0.92f);
            sun.intensity = 1.15f;
            sun.shadows = LightShadows.None;
            sun.transform.rotation = Quaternion.Euler(38f, -50f, 0f);
            RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
            RenderSettings.ambientLight = new Color(0.16f, 0.18f, 0.24f);
        }

        private void BuildStars()
        {
            const int count = 1800;
            var rng = new System.Random(7);
            var verts = new Vector3[count];
            var colors = new Color[count];
            var idx = new int[count];
            for (int i = 0; i < count; i++)
            {
                double u = rng.NextDouble() * 2 - 1, phi = rng.NextDouble() * Mathf.PI * 2, s = System.Math.Sqrt(1 - u * u);
                verts[i] = new Vector3((float)(s * System.Math.Cos(phi)), (float)u, (float)(s * System.Math.Sin(phi))) * 300f;
                float b = 0.25f + 0.75f * (float)System.Math.Pow(rng.NextDouble(), 3);
                colors[i] = new Color(b * 0.9f, b * 0.95f, b, 1f);
                idx[i] = i;
            }
            var mesh = new Mesh { name = "Stars", vertices = verts, colors = colors };
            mesh.SetIndices(idx, MeshTopology.Points, 0);
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * 700f);
            var go = new GameObject("Stars");
            go.transform.SetParent(transform, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = WorldSpace.Unlit(Color.white);
        }

        /// <summary>Equirectangular Earth-like texture: noise continents, ice caps, cloud wisps (seam-free).</summary>
        private static Texture2D BuildEarthTexture(int w, int h)
        {
            var tex = new Texture2D(w, h, TextureFormat.RGB24, true) { name = "EarthProcedural", wrapMode = TextureWrapMode.Repeat };
            var px = new Color32[w * h];
            var ocean = new Color(0.04f, 0.16f, 0.36f);
            var shallow = new Color(0.08f, 0.32f, 0.52f);
            var land = new Color(0.20f, 0.40f, 0.16f);
            var desert = new Color(0.62f, 0.54f, 0.34f);
            var ice = new Color(0.92f, 0.95f, 0.98f);
            for (int y = 0; y < h; y++)
            {
                float lat = ((y + 0.5f) / h - 0.5f) * Mathf.PI;
                for (int x = 0; x < w; x++)
                {
                    float lon = (x + 0.5f) / w * Mathf.PI * 2;
                    var p = new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon));
                    float n = Fbm(p * 1.6f, 5);
                    float dry = Fbm(p * 3.1f + new Vector3(9, 3, 1), 3);
                    float clouds = Fbm(p * 4.5f + new Vector3(-4, 7, 2), 4);
                    Color c;
                    if (n < 0.5f) c = Color.Lerp(ocean, shallow, Mathf.InverseLerp(0.38f, 0.5f, n));
                    else c = Color.Lerp(land, desert, Mathf.Clamp01((dry - 0.45f) * 4f) * (1 - Mathf.Abs(lat) / 1.2f));
                    float polar = Mathf.Abs(lat) / (Mathf.PI * 0.5f);
                    if (polar > 0.86f + (n - 0.5f) * 0.1f) c = ice;
                    float cl = Mathf.Clamp01((clouds - 0.56f) * 3.5f);
                    c = Color.Lerp(c, Color.white, cl * 0.75f);
                    px[y * w + x] = c;
                }
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        private static float Fbm(Vector3 p, int octaves)
        {
            float sum = 0, amp = 0.5f, norm = 0;
            for (int o = 0; o < octaves; o++)
            {
                // Three orthogonal 2D slices of Perlin noise: continuous over the sphere (no seam at the date line).
                float v = (Mathf.PerlinNoise(p.x + 31.4f, p.y + 12.7f) + Mathf.PerlinNoise(p.y + 5.2f, p.z + 47.1f) +
                           Mathf.PerlinNoise(p.z + 21.9f, p.x + 3.3f)) / 3f;
                sum += v * amp;
                norm += amp;
                amp *= 0.5f;
                p *= 2.03f;
            }
            float r = sum / norm;
            return Mathf.Clamp01((r - 0.5f) * 2.2f + 0.5f);
        }
    }
}
