using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The Earth: procedural maps (biomes, relief, glinting oceans, city lights on the night side) turning at the
    /// simulation's rotation rate, a drifting cloud layer, a scattering atmosphere, a beacon on the launch site and
    /// one holographic guide band per orbital shell, coloured by collision risk.
    /// </summary>
    public sealed class EarthView : MonoBehaviour
    {
        private const int BeaconSegments = 36;
        private const float CloudHeight = 1.006f, AtmosphereTop = 1.055f;
        private const float MapFadeTime = 1.2f;
        private static readonly Color BeaconColor = new Color(1f, 0.66f, 0.26f);

        private static readonly int WorldToCloud = Shader.PropertyToID("_WorldToCloud"), MapBlend = Shader.PropertyToID("_MapBlend");
        private static readonly int BandColor = Shader.PropertyToID("_Color"), Selected = Shader.PropertyToID("_Selected"), Pulse = Shader.PropertyToID("_Pulse");
        private static readonly int Cull = Shader.PropertyToID("_Cull"), ZTest = Shader.PropertyToID("_ZTest");

        private GameController _controller;
        private OrbitCamera _camera;
        private Transform _earth, _clouds, _site;
        private Material _earthMaterial, _cloudMaterial, _airMaterial;
        private LineRenderer _beacon;
        private Material[] _bands;
        private float[] _selectedBlend;
        private float _framedRadius = -1f;
        private Texture[] _textures;
        private float _mapFade;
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
            _earthMaterial = new Material(WorldSpace.GetShader("Earth"));
            _earth = WorldSpace.MeshObject("Globe", transform, sphere, _earthMaterial);
            _earth.localScale = Vector3.one * (2 * R);
            _cloudMaterial = new Material(WorldSpace.GetShader("Clouds"));
            _clouds = WorldSpace.MeshObject("Clouds", transform, sphere, _cloudMaterial);
            _clouds.localScale = Vector3.one * (2 * R * CloudHeight);
            _airMaterial = new Material(WorldSpace.GetShader("Atmosphere"));
            _airMaterial.SetFloat("_Top", R * AtmosphereTop);
            WorldSpace.MeshObject("Atmosphere", transform, sphere, _airMaterial).localScale = Vector3.one * (2 * R * AtmosphereTop);
            WorldSpace.SetLayer(transform, WorldSpace.BackdropLayer); // the markers and guide bands that follow are not part of it

            _surfaceTask = EarthSurface.GenerateAsync(2048, 1024, (float)cfg.LaunchLatitude, 0f);

            _site = WorldSpace.MeshObject("LaunchSite", transform, WorldSpace.Quad, WorldSpace.Sprite(BeaconColor, 5f, 5f));
            _beacon = WorldSpace.Line("LaunchSitePulse", transform, BeaconColor, true);
            _beacon.positionCount = BeaconSegments;

            int n = cfg.shells.Length;
            _bands = new Material[n];
            _selectedBlend = new float[n];
            for (int s = 0; s < n; s++)
            {
                var sc = cfg.shells[s];
                _bands[s] = new Material(WorldSpace.GetShader("Band"));
                _bands[s].SetVector("_Radii", new Vector4((float)sc.innerRadius, (float)sc.ringRadius, (float)sc.outerRadius, 0));
                WorldSpace.MeshObject("Band " + sc.name, transform, Annulus((float)sc.innerRadius * 0.99f, (float)sc.outerRadius * 1.02f), _bands[s]);
            }
        }

        /// <summary>A flat ring in the equatorial plane; the band shader draws everything on it.</summary>
        private static Mesh Annulus(float inner, float outer)
        {
            const int segments = 180;
            var verts = new Vector3[(segments + 1) * 2];
            var tris = new int[segments * 6];
            for (int i = 0; i <= segments; i++)
            {
                float a = i * Mathf.PI * 2 / segments;
                var d = new Vector3(Mathf.Cos(a), 0, Mathf.Sin(a));
                verts[i * 2] = d * inner;
                verts[i * 2 + 1] = d * outer;
                if (i == segments) break;
                int t = i * 6, v = i * 2;
                tris[t] = v; tris[t + 1] = v + 1; tris[t + 2] = v + 2;
                tris[t + 3] = v + 2; tris[t + 4] = v + 1; tris[t + 5] = v + 3;
            }
            var mesh = new Mesh { name = "Band", vertices = verts, triangles = tris };
            mesh.RecalculateBounds();
            return mesh;
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            double t = _controller.RenderTime;
            float angle = (float)(sim.Physics.EarthRotationRate * t * Mathf.Rad2Deg);
            _earth.localRotation = Quaternion.AngleAxis(-angle, Vector3.up); // ccw about north, seen from above
            _clouds.localRotation = Quaternion.AngleAxis(-angle - (float)t * 0.35f, Vector3.up);
            _earthMaterial.SetMatrix(WorldToCloud, _clouds.worldToLocalMatrix);

            if (_surfaceTask != null && _surfaceTask.IsCompleted)
            {
                if (_surfaceTask.Status == System.Threading.Tasks.TaskStatus.RanToCompletion) ApplySurface(_surfaceTask.Result);
                else Debug.LogWarning("[Orbital] Earth surface generation failed: " + _surfaceTask.Exception);
                _surfaceTask = null;
            }
            if (_textures != null && _mapFade < 1f)
            {
                _mapFade = Mathf.MoveTowards(_mapFade, 1f, Time.unscaledDeltaTime / MapFadeTime);
                _earthMaterial.SetFloat(MapBlend, _mapFade);
                _cloudMaterial.SetFloat("_Opacity", _mapFade * 0.92f);
            }

            ViewFrom(_camera.transform.position);
            UpdateBeacon(WorldSpace.ToUnity(sim.SitePosition(t)));
            UpdateBands();
        }

        /// <summary>Prepares the air for the camera that is about to draw it.</summary>
        public void ViewFrom(Vector3 eye)
        {
            // Seen from inside the air (close-ups near the ground), draw the far side of the shell instead of the near one.
            bool inside = eye.magnitude < (float)_controller.Config.earthRadius * AtmosphereTop * 1.01f;
            _airMaterial.SetFloat(Cull, (float)(inside ? UnityEngine.Rendering.CullMode.Front : UnityEngine.Rendering.CullMode.Back));
            _airMaterial.SetFloat(ZTest, (float)(inside ? UnityEngine.Rendering.CompareFunction.Always : UnityEngine.Rendering.CompareFunction.LessEqual));
        }

        /// <summary>Launch site: a steady light and a ring that spreads over the ground every couple of seconds.</summary>
        private void UpdateBeacon(Vector3 site)
        {
            Vector3 up = site.normalized;
            _site.localPosition = site * 1.004f;
            _site.rotation = Quaternion.LookRotation(-up, Mathf.Abs(up.y) < 0.99f ? Vector3.up : Vector3.right);
            float distance = (_camera.transform.position - site).magnitude, far = OrbitCamera.SizeDistance(site, distance) / distance;
            _site.localScale = Vector3.one * _camera.PixelsAt(site, 24f * far);

            float phase = Mathf.Repeat(Time.unscaledTime / 2.2f, 1f);
            float radius = _camera.PixelsAt(site, far * Mathf.Lerp(4f, 26f, 1f - (1f - phase) * (1f - phase)));
            Vector3 east = Vector3.Cross(Vector3.up, up).normalized, north = Vector3.Cross(up, east);
            for (int i = 0; i < BeaconSegments; i++)
            {
                float a = i * Mathf.PI * 2f / BeaconSegments;
                _beacon.SetPosition(i, site * 1.004f + (east * Mathf.Cos(a) + north * Mathf.Sin(a)) * radius);
            }
            _beacon.widthMultiplier = _camera.PixelsAt(site, far * 1.6f * WorldSpace.GlowWidth);
            var c = BeaconColor;
            c.a = 0.55f * (1f - phase) * (1f - phase);
            _beacon.startColor = _beacon.endColor = c;
        }

        private void UpdateBands()
        {
            var sim = _controller.Sim;
            int selected = sim.State.selectedShell;
            // Real proportions span 1 to 8 Earth radii: frame the band being played, or the whole orbit of the asteroid
            // being planned for.
            float frame = (float)_controller.Config.shells[selected].outerRadius;
            if (_controller.RecoveryMode && _controller.TryGetRecoveryTarget(out var rock)) frame = Mathf.Max(frame, (float)rock.orbit.Apoapsis);
            if (frame != _framedRadius)
            {
                _framedRadius = frame;
                _camera.FrameRadius(frame);
            }
            for (int s = 0; s < _bands.Length; s++)
            {
                _selectedBlend[s] = Mathf.MoveTowards(_selectedBlend[s], s == selected ? 1f : 0f, Time.unscaledDeltaTime * 3f);
                Color c = ViewColors.Risk(sim.GetRisk(s));
                // Danger cue: past half danger the ring throbs, brighter, wider and faster as runaway nears.
                float throb = Mathf.InverseLerp(0.4f, 1f, ViewColors.DangerLevel(sim, s));
                float beat = throb > 0f ? 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * Mathf.Lerp(3f, 9f, throb)) : 0f;
                if (sim.State.shells[s].runaway) c = Color.Lerp(c, Color.white, 0.3f * (0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 6f)));
                else c = Color.Lerp(c, ViewColors.Danger, throb * 0.6f);
                _bands[s].SetColor(BandColor, c);
                _bands[s].SetFloat(Selected, Mathf.SmoothStep(0f, 1f, _selectedBlend[s]));
                _bands[s].SetFloat(Pulse, throb * beat);
            }
        }

        private void ApplySurface(EarthSurface s)
        {
            var albedo = Map("EarthAlbedo", s.width, s.height, TextureFormat.RGBA32, false, s.albedo);
            var normal = Map("EarthNormal", s.width, s.height, TextureFormat.RGBA32, true, s.normal);
            var water = Map("EarthWater", s.width, s.height, TextureFormat.R8, true, s.water);
            var clouds = Map("EarthClouds", s.cloudWidth, s.cloudHeight, TextureFormat.RGBA32, false, s.clouds);
            _earthMaterial.SetTexture("_MainTex", albedo);
            _earthMaterial.SetTexture("_BumpMap", normal);
            _earthMaterial.SetTexture("_WaterTex", water);
            _earthMaterial.SetTexture("_CloudTex", clouds);
            _cloudMaterial.SetTexture("_MainTex", clouds);
            _textures = new Texture[] { albedo, normal, water, clouds };
        }

        /// <summary>Uploads a generated map.</summary>
        internal static Texture2D Map(string name, int width, int height, TextureFormat format, bool linear, byte[] pixels)
        {
            var tex = new Texture2D(width, height, format, true, linear)
            {
                name = name, wrapModeU = TextureWrapMode.Repeat, wrapModeV = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear, anisoLevel = Application.isMobilePlatform ? 3 : 8
            };
            tex.SetPixelData(pixels, 0);
            tex.Apply(true, true);
            return tex;
        }

        /// <summary>New Game rebuilds the views: free the big generated maps.</summary>
        private void OnDestroy()
        {
            if (_textures == null) return;
            foreach (var t in _textures) if (t != null) Destroy(t);
        }
    }
}
