using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The Earth (detailed procedural maps: biomes, relief, shiny oceans, a drifting cloud layer; turning at
    /// the simulation's rotation rate), an atmosphere glow on the limb, the launch site, the sun far away in
    /// the light's direction, a star field and one guide ring per orbital band coloured by collision risk.
    /// </summary>
    public sealed class EarthView : MonoBehaviour
    {
        private GameController _controller;
        private OrbitCamera _camera;
        private Transform _earth, _site;
        private LineRenderer[] _rings, _bandEdges;
        private const int RingSegments = 160;
        private int _framedShell = -1;
        /// <summary>Halo quad size relative to the limb radius (the glow extends this far past the horizon).</summary>
        private const float HaloScale = 1.1f;
        private const float SunDistance = 280f;
        private Material _earthMaterial, _cloudMaterial;
        private Texture[] _textures;
        private Transform _clouds, _halo, _sunCore, _sunGlow;
        private System.Threading.Tasks.Task<EarthSurface> _surfaceTask;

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

            var sphere = SphereMesh.Build(256, 128);
            var earth = new GameObject("Globe");
            earth.transform.SetParent(transform, false);
            earth.transform.localScale = Vector3.one * (2 * R);
            earth.AddComponent<MeshFilter>().sharedMesh = sphere;
            _earthMaterial = WorldSpace.Lit(new Color(0.08f, 0.22f, 0.42f), 0.6f, 0f); // ocean blue until the maps are ready
            earth.AddComponent<MeshRenderer>().sharedMaterial = _earthMaterial;
            _earth = earth.transform;

            // Cloud layer: lit, alpha-blended, drifting slowly relative to the ground.
            var clouds = new GameObject("Clouds");
            clouds.transform.SetParent(transform, false);
            clouds.transform.localScale = Vector3.one * (2 * R * 1.006f);
            clouds.AddComponent<MeshFilter>().sharedMesh = sphere;
            _cloudMaterial = WorldSpace.MakeFade(WorldSpace.Lit(new Color(1, 1, 1, 0), 0.1f, 0f));
            var cr = clouds.AddComponent<MeshRenderer>();
            cr.sharedMaterial = _cloudMaterial;
            cr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _clouds = clouds.transform;

            // Atmosphere: a glow around the limb (a camera-facing ring placed at the horizon plane).
            var halo = new GameObject("AtmosphereGlow");
            halo.transform.SetParent(transform, false);
            halo.AddComponent<MeshFilter>().sharedMesh = WorldSpace.Quad;
            var haloTex = WorldSpace.Radial("Halo", 256, r =>
            {
                const float limb = 1f / HaloScale;
                if (r < limb) return Mathf.Pow(Mathf.InverseLerp(limb - 0.06f, limb, r), 2) * 0.9f;
                return Mathf.Pow(1 - Mathf.InverseLerp(limb, 1f, r), 2.2f) * 0.9f;
            });
            halo.AddComponent<MeshRenderer>().sharedMaterial = WorldSpace.Unlit(new Color(0.42f, 0.68f, 1f, 0.85f), haloTex);
            _halo = halo.transform;

            _surfaceTask = EarthSurface.GenerateAsync(2048, 1024, (float)cfg.LaunchLatitude, 0f);

            var site = new GameObject("LaunchSite");
            site.transform.SetParent(transform, false);
            site.transform.localScale = Vector3.one * 0.035f;
            site.AddComponent<MeshFilter>().sharedMesh = WorldSpace.Sphere;
            site.AddComponent<MeshRenderer>().sharedMaterial = WorldSpace.Lit(new Color(1f, 0.6f, 0.2f), 0.5f, 0f, new Color(1f, 0.45f, 0.1f));
            _site = site.transform;

            var light = SetupLighting();
            BuildStars();
            BuildSun(light);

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
            _clouds.localRotation = Quaternion.AngleAxis(-angle - (float)t * 0.35f, Vector3.up);

            if (_surfaceTask != null && _surfaceTask.IsCompleted)
            {
                if (_surfaceTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) ApplySurface(_surfaceTask.Result);
                else Debug.LogWarning("[Orbital] Earth surface generation failed: " + _surfaceTask.Exception);
                _surfaceTask = null;
            }

            // Limb glow: the horizon seen from distance d is a circle of radius sqrt(1 - 1/d^2) at 1/d from the centre.
            Vector3 cam = _camera.transform.position;
            float d = Mathf.Max(1.001f, cam.magnitude / (float)_controller.Config.earthRadius);
            Vector3 toCam = cam.normalized;
            _halo.localPosition = toCam * ((float)_controller.Config.earthRadius / d);
            _halo.localRotation = Quaternion.LookRotation(-toCam, _camera.transform.up);
            _halo.localScale = Vector3.one * (2f * (float)_controller.Config.earthRadius * Mathf.Sqrt(1 - 1 / (d * d)) * HaloScale);
            Quaternion face = Quaternion.LookRotation(_sunCore.position - cam, _camera.transform.up);
            _sunCore.rotation = _sunGlow.rotation = face;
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
                // Danger cue: past half danger the ring throbs, brighter, wider and faster as runaway nears.
                float danger = ViewColors.DangerLevel(sim, s);
                float throb = Mathf.InverseLerp(0.4f, 1f, danger);
                float beat = throb > 0f ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.Lerp(3f, 9f, throb)) : 0f;
                if (sim.State.shells[s].runaway) c = Color.Lerp(c, Color.white, 0.3f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f)));
                else c = Color.Lerp(c, ViewColors.Danger, throb * 0.6f);
                c.a = (sel ? 0.55f : 0.22f) + throb * (sel ? 0.35f : 0.3f) * beat;
                _rings[s].startColor = _rings[s].endColor = c;
                _rings[s].widthMultiplier = width * (sel ? 1.6f : 1f) * (1f + 1.2f * throb * beat);
                c.a = (sel ? 0.18f : 0.06f) + throb * 0.15f * beat;
                _bandEdges[s].startColor = _bandEdges[s].endColor = c;
                _bandEdges[s].widthMultiplier = width * 0.6f;
            }
        }

        /// <summary>The sun, far away in the direction the light comes from: a bright disc and a wide glow.</summary>
        private void BuildSun(Light light)
        {
            Vector3 pos = -light.transform.forward * SunDistance;
            var glowTex = WorldSpace.Radial("SunGlow", 256, r => Mathf.Pow(Mathf.Clamp01(1 - r), 2.6f));
            var coreTex = WorldSpace.Radial("SunCore", 128, r => Mathf.Clamp01((1 - r) * 6f));
            _sunGlow = Billboard("SunGlow", pos, 46f, WorldSpace.Unlit(new Color(1f, 0.86f, 0.55f, 0.55f), glowTex));
            _sunCore = Billboard("SunCore", pos, 7f, WorldSpace.Unlit(new Color(1f, 0.98f, 0.9f, 1f), coreTex));
        }

        private Transform Billboard(string name, Vector3 pos, float size, Material m)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.transform.localPosition = pos;
            go.transform.localScale = Vector3.one * size;
            go.AddComponent<MeshFilter>().sharedMesh = WorldSpace.Quad;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = m;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return go.transform;
        }

        private void ApplySurface(EarthSurface s)
        {
            var albedo = new Texture2D(s.width, s.height, TextureFormat.RGBA32, true) { name = "EarthAlbedo", wrapMode = TextureWrapMode.Clamp, anisoLevel = 4 };
            albedo.SetPixelData(s.albedo, 0);
            albedo.Apply(true, true);
            var normal = new Texture2D(s.width, s.height, TextureFormat.RGBA32, true, true) { name = "EarthNormal", wrapMode = TextureWrapMode.Clamp };
            normal.SetPixelData(s.normal, 0);
            normal.Apply(true, true);
            var gloss = new Texture2D(s.width, s.height, TextureFormat.RGBA32, true, true) { name = "EarthGloss", wrapMode = TextureWrapMode.Clamp };
            gloss.SetPixelData(s.gloss, 0);
            gloss.Apply(true, true);
            var clouds = new Texture2D(s.cloudWidth, s.cloudHeight, TextureFormat.RGBA32, true) { name = "EarthClouds", wrapMode = TextureWrapMode.Clamp };
            clouds.SetPixelData(s.clouds, 0);
            clouds.Apply(true, true);

            var m = _earthMaterial;
            m.color = Color.white;
            m.mainTexture = albedo;
            if (m.HasProperty("_BumpMap"))
            {
                m.SetTexture("_BumpMap", normal);
                m.SetFloat("_BumpScale", 1f);
                m.EnableKeyword("_NORMALMAP");
            }
            if (m.HasProperty("_MetallicGlossMap"))
            {
                m.SetTexture("_MetallicGlossMap", gloss);
                m.SetFloat("_GlossMapScale", 1f);
                m.EnableKeyword("_METALLICGLOSSMAP");
            }
            _cloudMaterial.mainTexture = clouds;
            _cloudMaterial.color = Color.white;
            _textures = new Texture[] { albedo, normal, gloss, clouds };
        }

        /// <summary>New Game rebuilds the views: free the big generated maps.</summary>
        private void OnDestroy()
        {
            if (_textures == null) return;
            foreach (var t in _textures) if (t != null) Destroy(t);
        }

        private static Light SetupLighting()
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
            RenderSettings.ambientLight = new Color(0.11f, 0.12f, 0.16f); // a dark night side, objects still visible
            return sun;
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
    }
}
