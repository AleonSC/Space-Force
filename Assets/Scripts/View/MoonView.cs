using System.Threading.Tasks;
using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The Moon at its real size and distance, always turning the same side to the Earth, with the base's buildings on it.
    /// Like satellites, buildings are drawn far bigger than life so they can be seen; their lights shine through the night.
    /// While the base's panel is open, markers show the building sites.
    /// </summary>
    [DefaultExecutionOrder(-20)] // before the camera, which moves with the Moon
    public sealed class MoonView : MonoBehaviour
    {
        private const float MapFadeTime = 1.2f, PopTime = 1.4f;
        /// <summary>A building's size: this many pixels, but never more than this in the world.</summary>
        private const float BuildingPixels = 92f, BuildingMax = 0.076f;
        private const int MarkerSegments = 40;
        /// <summary>Levels of a building that have a model of their own; higher ones look like the last.</summary>
        private const int ModelLevels = 5;

        private static readonly int MapBlend = Shader.PropertyToID("_MapBlend"), Sun = Shader.PropertyToID("_Sun");

        private sealed class Site
        {
            public Transform root;
            public MeshFilter mesh;
            public Material material;
            public LineRenderer marker;
            public int level;
            public float pop;
        }

        private GameController _controller;
        private OrbitCamera _camera;
        private Transform _globe;
        private Material _material;
        private Site[] _sites;
        private Texture2D _albedo, _normal;
        private Task<MoonSurface> _surfaceTask;
        private float _mapFade;

        /// <summary>The Moon being drawn (for hover info), or null.</summary>
        public static MoonView Current { get; private set; }

        public static MoonView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("Moon");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<MoonView>();
            v._controller = controller;
            v._camera = camera;
            v.Build();
            Current = v;
            return v;
        }

        private void Build()
        {
            _material = new Material(WorldSpace.GetShader("Moon"));
            _globe = WorldSpace.MeshObject("Globe", transform, SphereMesh.Build(192, 96), _material);
            _globe.localScale = Vector3.one * (2f * (float)_controller.Sim.Moon.Radius);
            _surfaceTask = MoonSurface.GenerateAsync(2048, 1024);

            var defs = _controller.Config.moonBuildings;
            _sites = new Site[defs.Length];
            for (int i = 0; i < defs.Length; i++)
            {
                var material = WorldSpace.Lit(Color.white, 0.45f, new Color(2.4f, 1.9f, 1.3f), 0.10f);
                var root = WorldSpace.MeshObject(defs[i].displayName, transform, null, material);
                root.gameObject.SetActive(false);
                var marker = WorldSpace.Line("Site " + defs[i].id, transform, Color.white, true);
                marker.positionCount = MarkerSegments;
                _sites[i] = new Site { root = root, mesh = root.GetComponent<MeshFilter>(), material = material, marker = marker };
                SetLevel(i, _controller.Sim.GetMoonLevel(i));
                _sites[i].pop = 1f; // what was there when the game loaded just stands there
            }
            Follow();
        }

        /// <summary>Puts the Moon where it is now and tells the camera.</summary>
        private void Follow()
        {
            var moon = _controller.Sim.Moon;
            double t = _controller.RenderTime;
            moon.Axes(t, out _, out Vec3d y, out Vec3d z);
            transform.position = WorldSpace.ToUnity(moon.PositionAt(t));
            transform.rotation = Quaternion.LookRotation(WorldSpace.ToUnity(y), WorldSpace.ToUnity(z)); // x = towards the Earth
            _camera.SetMoon(transform.position, transform.rotation, (float)moon.Radius);
        }

        /// <summary>Direction to a building's site in the Moon's own frame.</summary>
        private Vector3 LocalSite(int building)
        {
            var d = _controller.Config.moonBuildings[building];
            float lat = (float)d.latitude * Mathf.Deg2Rad, lon = (float)d.longitude * Mathf.Deg2Rad;
            return new Vector3(Mathf.Cos(lat) * Mathf.Cos(lon), Mathf.Sin(lat), Mathf.Cos(lat) * Mathf.Sin(lon));
        }

        /// <summary>Where a building stands, as drawn this frame.</summary>
        public Vector3 SitePosition(int building) => transform.position + transform.rotation * LocalSite(building) * (float)_controller.Sim.Moon.Radius;

        private void LateUpdate()
        {
            Follow();
            if (_surfaceTask != null && _surfaceTask.IsCompleted)
            {
                if (_surfaceTask.Status == TaskStatus.RanToCompletion)
                {
                    var s = _surfaceTask.Result;
                    _material.SetTexture("_MainTex", _albedo = EarthView.Map("MoonAlbedo", s.width, s.height, TextureFormat.RGBA32, false, s.albedo));
                    _material.SetTexture("_BumpMap", _normal = EarthView.Map("MoonNormal", s.width, s.height, TextureFormat.RGBA32, true, s.normal));
                }
                else Debug.LogWarning("[Orbital] Moon surface generation failed: " + _surfaceTask.Exception);
                _surfaceTask = null;
            }
            if (_albedo != null && _mapFade < 1f)
            {
                _mapFade = Mathf.MoveTowards(_mapFade, 1f, Time.unscaledDeltaTime / MapFadeTime);
                _material.SetFloat(MapBlend, _mapFade);
            }

            _camera.MoonSelected = _controller.MoonMode;
            if (_controller.MoonMode) _camera.FaceMoon(LocalSite(_controller.MoonBuilding), _controller.MoonBuilding);
            for (int i = 0; i < _sites.Length; i++) UpdateSite(i);
        }

        private void SetLevel(int i, int level)
        {
            var site = _sites[i];
            if (level > 0) site.mesh.sharedMesh = ShipModels.Load(_controller.Config.moonBuildings[i].id + Mathf.Min(level, ModelLevels));
            site.level = level;
            site.pop = 0f;
            site.root.gameObject.SetActive(level > 0);
        }

        private void UpdateSite(int i)
        {
            var site = _sites[i];
            Vector3 local = LocalSite(i), at = SitePosition(i), up = transform.rotation * local;
            int level = _controller.Sim.GetMoonLevel(i);
            if (level != site.level) SetLevel(i, level);
            float size = Mathf.Min(_camera.PixelsAt(at, BuildingPixels), BuildingMax);
            if (level > 0)
            {
                site.pop = Mathf.MoveTowards(site.pop, 1f, Time.unscaledDeltaTime / PopTime);
                float grown = 1f - Mathf.Pow(1f - site.pop, 3f) * Mathf.Cos(site.pop * 9f); // springs up out of the landing's dust
                site.root.localPosition = local * ((float)_controller.Sim.Moon.Radius);
                site.root.localRotation = Quaternion.LookRotation(Vector3.ProjectOnPlane(Mathf.Abs(local.y) < 0.9f ? Vector3.up : Vector3.right, local), local);
                site.root.localScale = Vector3.one * (size * Mathf.Max(0.01f, grown));
                // The ground hides the sun at night, which the building's own shader cannot know.
                site.material.SetFloat(Sun, Mathf.InverseLerp(-0.12f, 0.06f, Vector3.Dot(up, SpaceBackdrop.SunDirection)));
            }

            bool selected = _controller.MoonMode && i == _controller.MoonBuilding;
            bool show = _controller.MoonMode && (selected || level == 0);
            if (site.marker.enabled != show) site.marker.enabled = show;
            if (!show) return;
            float beat = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 3f);
            float radius = size * (selected ? 0.80f + 0.05f * beat : 0.34f);
            Vector3 east = Vector3.Cross(up, transform.up);
            east = (east.sqrMagnitude > 1e-4f ? east : transform.right).normalized;
            Vector3 north = Vector3.Cross(east, up);
            for (int k = 0; k < MarkerSegments; k++)
            {
                float a = k * Mathf.PI * 2f / MarkerSegments;
                site.marker.SetPosition(k, at + up * (size * 0.05f) + (east * Mathf.Cos(a) + north * Mathf.Sin(a)) * radius);
            }
            site.marker.widthMultiplier = _camera.PixelsAt(at, (selected ? 1.8f : 1.2f) * WorldSpace.GlowWidth);
            Color c = selected ? new Color(0.45f, 0.9f, 1f, 0.9f) : new Color(1f, 0.82f, 0.48f, 0.55f);
            site.marker.startColor = site.marker.endColor = c;
        }

        private void OnDestroy()
        {
            if (Current == this) Current = null;
            if (_albedo != null) Destroy(_albedo);
            if (_normal != null) Destroy(_normal);
        }
    }
}
