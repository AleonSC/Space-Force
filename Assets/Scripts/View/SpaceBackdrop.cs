using System.Threading.Tasks;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Everything infinitely far away: the sun (whose direction and colour light every shader), a star field and a
    /// Milky Way panorama, generated off the main thread and faded in. It follows the camera, so nothing here shifts.
    /// </summary>
    [DefaultExecutionOrder(100)] // after the camera has moved
    public sealed class SpaceBackdrop : MonoBehaviour
    {
        /// <summary>World direction towards the sun: from the default view, high on the left with the terminator in sight.</summary>
        public static readonly Vector3 SunDirection = new Vector3(0.14f, 0.36f, -0.92f).normalized;
        private static readonly Color SunColor = new Color(1f, 0.955f, 0.88f);
        /// <summary>North pole of the galactic plane: the band crosses the default view diagonally.</summary>
        private static readonly Vector3 GalacticPole = new Vector3(0.245f, -0.728f, 0.60f).normalized;

        private const float Far = 300f;
        private const int SkyWidth = 1536, SkyHeight = 768, StarCount = 3600;

        private OrbitCamera _camera;
        private Transform _sun;
        private Material _skyMaterial;
        private Texture2D _sky;
        private Mesh _starMesh;
        private Task<byte[]> _skyTask;
        private float _skyFade;

        public static SpaceBackdrop Create(Transform parent, OrbitCamera camera)
        {
            var go = new GameObject("Space");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<SpaceBackdrop>();
            v._camera = camera;
            Shader.SetGlobalVector("_OrbitalSunDir", SunDirection);
            Shader.SetGlobalVector("_OrbitalSunColor", SunColor);

            v._skyMaterial = new Material(WorldSpace.GetShader("Nebula"));
            WorldSpace.MeshObject("Sky", go.transform, SphereMesh.Build(64, 32), v._skyMaterial).localScale = Vector3.one * (Far * 2.2f);
            v._starMesh = BuildStars();
            WorldSpace.MeshObject("Stars", go.transform, v._starMesh, new Material(WorldSpace.GetShader("Stars")));
            v._sun = WorldSpace.MeshObject("Sun", go.transform, WorldSpace.Quad, new Material(WorldSpace.GetShader("Sun")));
            v._sun.localPosition = SunDirection * Far;
            v._sun.localScale = Vector3.one * (Far * 0.36f);
            WorldSpace.SetLayer(go.transform, WorldSpace.BackdropLayer);
            v._skyTask = Task.Run(() => Panorama(SkyWidth, SkyHeight));
            return v;
        }

        /// <summary>Centres the sky on the camera that is about to draw it.</summary>
        public void ViewFrom(Vector3 eye) => transform.position = eye;

        private void LateUpdate()
        {
            ViewFrom(_camera.transform.position);
            _sun.rotation = Quaternion.LookRotation(SunDirection, Vector3.up);
            if (_skyTask != null && _skyTask.IsCompleted)
            {
                if (_skyTask.Status == TaskStatus.RanToCompletion)
                {
                    _sky = new Texture2D(SkyWidth, SkyHeight, TextureFormat.RGBA32, true) { name = "Sky", wrapMode = TextureWrapMode.Repeat };
                    _sky.SetPixelData(_skyTask.Result, 0);
                    _sky.Apply(true, true);
                    _skyMaterial.SetTexture("_MainTex", _sky);
                }
                else Debug.LogWarning("[Orbital] Sky generation failed: " + _skyTask.Exception);
                _skyTask = null;
            }
            if (_sky == null || _skyFade >= 1f) return;
            _skyFade = Mathf.MoveTowards(_skyFade, 1f, Time.unscaledDeltaTime / 2f);
            _skyMaterial.SetFloat("_Intensity", _skyFade * 0.80f);
        }

        private void OnDestroy()
        {
            if (_sky != null) Destroy(_sky);
            if (_starMesh != null) Destroy(_starMesh);
        }

        // ------------------------------------------------------------------ stars

        private static Mesh BuildStars()
        {
            var rng = new System.Random(7);
            var verts = new Vector3[StarCount * 4];
            var colors = new Color[StarCount * 4];
            var corners = new Vector2[StarCount * 4];
            var info = new Vector2[StarCount * 4];
            var tris = new int[StarCount * 6];
            Vector3 along = Vector3.Cross(GalacticPole, Vector3.up).normalized, across = Vector3.Cross(GalacticPole, along);
            for (int i = 0; i < StarCount; i++)
            {
                Vector3 dir;
                double phi = rng.NextDouble() * System.Math.PI * 2;
                if (i % 5 < 2)
                {
                    // Two in five crowd the Milky Way.
                    float lat = (float)(rng.NextDouble() + rng.NextDouble() + rng.NextDouble() - 1.5) * 0.45f;
                    dir = ((along * (float)System.Math.Cos(phi) + across * (float)System.Math.Sin(phi)) * Mathf.Cos(lat) + GalacticPole * Mathf.Sin(lat)).normalized;
                }
                else
                {
                    double u = rng.NextDouble() * 2 - 1, s = System.Math.Sqrt(1 - u * u);
                    dir = new Vector3((float)(s * System.Math.Cos(phi)), (float)u, (float)(s * System.Math.Sin(phi)));
                }
                float mag = (float)System.Math.Pow(rng.NextDouble(), 5);           // many faint, few bright
                float size = 2.2f + 2.2f * mag + (mag > 0.72f ? 9f * (mag - 0.5f) : 0f); // px at 1080p
                float heat = (float)rng.NextDouble();
                Color tint = heat < 0.2f ? new Color(1f, 0.72f, 0.48f) : heat < 0.45f ? new Color(1f, 0.93f, 0.82f) : heat < 0.8f ? new Color(0.86f, 0.92f, 1f) : new Color(0.62f, 0.76f, 1f);
                tint *= 0.24f + 0.9f * mag;
                float phase = (float)rng.NextDouble();
                for (int k = 0; k < 4; k++)
                {
                    int v = i * 4 + k;
                    verts[v] = dir * Far;
                    colors[v] = tint;
                    corners[v] = new Vector2(k == 1 || k == 2 ? 1 : -1, k >= 2 ? 1 : -1);
                    info[v] = new Vector2(size, phase);
                }
                int t = i * 6, b = i * 4;
                tris[t] = b; tris[t + 1] = b + 2; tris[t + 2] = b + 1;
                tris[t + 3] = b; tris[t + 4] = b + 3; tris[t + 5] = b + 2;
            }
            var mesh = new Mesh { name = "Stars", vertices = verts, colors = colors, uv = corners, uv2 = info, triangles = tris };
            mesh.bounds = new Bounds(Vector3.zero, Vector3.one * (Far * 3f));
            return mesh;
        }

        // ------------------------------------------------------------------ Milky Way (worker thread: no Unity objects)

        private static byte[] Panorama(int width, int height)
        {
            var px = new byte[width * height * 4];
            Vector3 pole = GalacticPole;
            Vector3 core = Vector3.ProjectOnPlane(new Vector3(-0.95f, -0.25f, 0.45f), pole).normalized; // brightest part of the band: behind the opening view
            Parallel.For(0, height, y =>
            {
                float lat = ((y + 0.5f) / height - 0.5f) * Mathf.PI, cl = Mathf.Cos(lat), sl = Mathf.Sin(lat);
                for (int x = 0; x < width; x++)
                {
                    float lon = (x + 0.5f) / width * Mathf.PI * 2f;
                    var d = new Vector3(cl * Mathf.Cos(lon), sl, cl * Mathf.Sin(lon));
                    float w1 = Noise3D.Fbm(d.x * 2.1f + 7f, d.y * 2.1f, d.z * 2.1f, 4), w2 = Noise3D.Fbm(d.x * 2.1f, d.y * 2.1f + 19f, d.z * 2.1f, 4);
                    float off = Vector3.Dot(d, pole) + w1 * 0.10f;              // distance from the galactic plane
                    float toCore = 0.5f + 0.5f * Vector3.Dot(d, core);
                    float width1 = 0.13f + 0.11f * toCore * toCore;
                    float band = Mathf.Exp(-off * off / (2f * width1 * width1));
                    float cloud = 0.5f + 0.5f * Noise3D.Fbm(d.x * 4.5f + w2 * 1.5f, d.y * 4.5f + w1 * 1.5f, d.z * 4.5f, 6);
                    float lanes = Noise3D.Ridged(d.x * 3.2f + w1, d.y * 3.2f + 5f, d.z * 3.2f + w2, 5);
                    float dust = Mathf.Clamp01((lanes - 0.42f) * 2.4f) * Mathf.Exp(-off * off / (2f * 0.05f * 0.05f));
                    float glow = band * (0.25f + 0.75f * toCore * toCore) * Mathf.Pow(Mathf.Clamp01(cloud * 1.35f), 1.6f) * (1f - 0.85f * dust);
                    // Loose nebulae off the plane: two colours in separate patches.
                    float n1 = Mathf.Clamp01(Noise3D.Fbm(d.x * 1.4f + 31f, d.y * 1.4f, d.z * 1.4f, 5) * 1.8f - 0.18f) * cloud;
                    float n2 = Mathf.Clamp01(Noise3D.Fbm(d.x * 1.6f, d.y * 1.6f + 47f, d.z * 1.6f, 5) * 1.8f - 0.24f) * cloud;
                    float r = glow * Mathf.Lerp(0.40f, 0.62f, toCore) + n1 * 0.20f + n2 * 0.03f;
                    float g = glow * Mathf.Lerp(0.52f, 0.60f, toCore) + n1 * 0.05f + n2 * 0.17f;
                    float b = glow * Mathf.Lerp(0.90f, 0.84f, toCore) + n1 * 0.28f + n2 * 0.32f;
                    int i = (y * width + x) * 4;
                    px[i] = (byte)(Mathf.Clamp01(r) * 200f);
                    px[i + 1] = (byte)(Mathf.Clamp01(g) * 200f);
                    px[i + 2] = (byte)(Mathf.Clamp01(b) * 200f);
                    px[i + 3] = 255;
                }
            });
            return px;
        }
    }
}
