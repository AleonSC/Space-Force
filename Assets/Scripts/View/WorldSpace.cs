using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Shared helpers for the 3D view: the mapping from the simulation's inertial frame (z = north, units of
    /// Earth radii) to Unity world space (y = up), runtime materials, primitive meshes and a soft dot texture.
    /// Everything is created at runtime, so no assets are needed. For player builds, add "Standard" and
    /// "Sprites/Default" to Project Settings > Graphics > Always Included Shaders (the editor finds them anyway).
    /// </summary>
    public static class WorldSpace
    {
        /// <summary>Simulation frame (x, y, z-north) to Unity (x, y-up, z). Earth radius = 1 world unit.</summary>
        public static Vector3 ToUnity(in Vec3d p) => new Vector3((float)p.x, (float)p.z, (float)p.y);

        private static Shader _lit, _unlit;
        private static Mesh _cube, _sphere, _cylinder, _quad;
        private static Texture2D _dot;

        public static Shader LitShader => _lit != null ? _lit : _lit = FindShader("Standard", "Legacy Shaders/Diffuse", "Sprites/Default");
        public static Shader UnlitShader => _unlit != null ? _unlit : _unlit = FindShader("Sprites/Default", "Unlit/Color", "Standard");

        private static Shader FindShader(params string[] names)
        {
            foreach (var n in names)
            {
                var s = Shader.Find(n);
                if (s != null) return s;
            }
            return Shader.Find("Hidden/InternalErrorShader");
        }

        /// <summary>Opaque lit material, GPU-instancing enabled.</summary>
        public static Material Lit(Color color, float smoothness = 0.35f, float metallic = 0.2f, Color? emission = null)
        {
            var m = new Material(LitShader) { color = color, enableInstancing = true };
            if (m.HasProperty("_Glossiness")) m.SetFloat("_Glossiness", smoothness);
            if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
            if (emission.HasValue && m.HasProperty("_EmissionColor"))
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
            }
            return m;
        }

        /// <summary>Switches a Standard material to its "Fade" mode (lit and alpha-blended, e.g. clouds).</summary>
        public static Material MakeFade(Material m)
        {
            if (!m.HasProperty("_Mode")) return m;
            m.SetFloat("_Mode", 2);
            m.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
            return m;
        }

        /// <summary>Radial texture: alpha follows <paramref name="profile"/>(r) for r = 0 (centre) .. 1 (edge).</summary>
        public static Texture2D Radial(string name, int size, System.Func<float, float> profile)
        {
            var tex = new Texture2D(size, size, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = name };
            var px = new Color32[size * size];
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f) / size * 2 - 1, dy = (y + 0.5f) / size * 2 - 1;
                float a = Mathf.Clamp01(profile(Mathf.Sqrt(dx * dx + dy * dy)));
                px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
            }
            tex.SetPixels32(px);
            tex.Apply(true);
            return tex;
        }

        /// <summary>Unlit alpha-blended material (lines, glows, particles).</summary>
        public static Material Unlit(Color color, Texture texture = null)
        {
            var m = new Material(UnlitShader) { color = color, enableInstancing = true };
            if (texture != null) m.mainTexture = texture;
            return m;
        }

        public static Mesh Cube => _cube != null ? _cube : _cube = Primitive(PrimitiveType.Cube);
        public static Mesh Sphere => _sphere != null ? _sphere : _sphere = Primitive(PrimitiveType.Sphere);
        public static Mesh Cylinder => _cylinder != null ? _cylinder : _cylinder = Primitive(PrimitiveType.Cylinder);
        public static Mesh Quad => _quad != null ? _quad : _quad = Primitive(PrimitiveType.Quad);

        private static Mesh Primitive(PrimitiveType type)
        {
            var go = GameObject.CreatePrimitive(type);
            var mesh = go.GetComponent<MeshFilter>().sharedMesh;
            Object.Destroy(go);
            return mesh;
        }

        /// <summary>Combines (mesh, local transform) parts into one mesh.</summary>
        public static Mesh Combine(string name, params (Mesh mesh, Matrix4x4 m)[] parts)
        {
            var ci = new CombineInstance[parts.Length];
            for (int i = 0; i < parts.Length; i++) ci[i] = new CombineInstance { mesh = parts[i].mesh, transform = parts[i].m };
            var mesh = new Mesh { name = name };
            mesh.CombineMeshes(ci, true, true);
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Matrix4x4 TRS(Vector3 pos, Vector3 euler, Vector3 scale) => Matrix4x4.TRS(pos, Quaternion.Euler(euler), scale);

        /// <summary>Radial soft dot, white with alpha falloff (particles, glows, stars).</summary>
        public static Texture2D Dot
        {
            get
            {
                if (_dot != null) return _dot;
                const int size = 64;
                _dot = new Texture2D(size, size, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, name = "Dot" };
                var px = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float dx = (x + 0.5f) / size * 2 - 1, dy = (y + 0.5f) / size * 2 - 1;
                    float d = Mathf.Sqrt(dx * dx + dy * dy);
                    float a = Mathf.Clamp01(1 - d);
                    a = a * a * (3 - 2 * a);
                    px[y * size + x] = new Color32(255, 255, 255, (byte)(a * 255));
                }
                _dot.SetPixels32(px);
                _dot.Apply();
                return _dot;
            }
        }

        /// <summary>A LineRenderer with an unlit material, world space.</summary>
        public static LineRenderer Line(string name, Transform parent, Color color, float width, bool loop)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = loop;
            lr.widthMultiplier = width;
            lr.sharedMaterial = Unlit(Color.white);
            lr.startColor = lr.endColor = color;
            lr.numCapVertices = 2;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        /// <summary>Stable pseudo-random [0,1) from an integer (for per-object spin, colour jitter).</summary>
        public static float Hash01(int n)
        {
            unchecked
            {
                uint h = (uint)n * 0x9E3779B9u;
                h ^= h >> 16; h *= 0x85EBCA6Bu; h ^= h >> 13; h *= 0xC2B2AE35u; h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777216f;
            }
        }
    }
}
