using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Shared helpers for the 3D view: the mapping from the simulation's inertial frame (z = north, units of
    /// Earth radii) to Unity world space (y = up), materials for the game's own shaders, and primitive meshes.
    /// The shaders are in Resources/Orbital/Shaders, so player builds include them without any project settings.
    /// </summary>
    public static class WorldSpace
    {
        /// <summary>Simulation frame (x, y, z-north) to Unity (x, y-up, z). Earth radius = 1 world unit.</summary>
        public static Vector3 ToUnity(in Vec3d p) => new Vector3((float)p.x, (float)p.z, (float)p.y);

        /// <summary>Layers (by number: the project names none) of what the sweep window's camera shows besides its own stage
        /// (the globe and the sky), and of that stage, which the main camera must not show.</summary>
        public const int BackdropLayer = 29, StageLayer = 30;

        private static readonly System.Collections.Generic.Dictionary<string, Shader> Shaders = new System.Collections.Generic.Dictionary<string, Shader>();
        private static Mesh _cube, _sphere, _cylinder, _quad;
        private static Material _line;

        /// <summary>A shader from Resources/Orbital/Shaders by file name (falls back to a plain one if it is missing).</summary>
        public static Shader GetShader(string name)
        {
            if (Shaders.TryGetValue(name, out var s) && s != null) return s;
            s = Resources.Load<Shader>("Orbital/Shaders/" + name);
            if (s == null)
            {
                Debug.LogError("[Orbital] Shader missing: Resources/Orbital/Shaders/" + name);
                s = Shader.Find("Sprites/Default");
            }
            return Shaders[name] = s;
        }

        /// <summary>Opaque, sunlit, instanced. Meshes carry their own colours; <paramref name="tint"/> multiplies them.</summary>
        public static Material Lit(Color tint, float gloss = 0.35f, Color? emission = null, float ambient = 0.16f)
        {
            var m = new Material(GetShader("Object")) { enableInstancing = true };
            m.SetColor("_Color", tint);
            m.SetFloat("_Gloss", gloss);
            m.SetFloat("_Ambient", ambient);
            m.SetColor("_Emission", emission ?? Color.black);
            return m;
        }

        /// <summary>Lines and ribbons of light. Dashes (count along the line) flow at <paramref name="flow"/> dashes per second.</summary>
        public static Material Glow(float intensity = 1.6f, float dashes = 0f, float flow = 0f)
        {
            var m = new Material(GetShader("GlowLine"));
            m.SetFloat("_Intensity", intensity);
            m.SetFloat("_Dashes", dashes);
            m.SetFloat("_Flow", flow);
            return m;
        }

        /// <summary>Soft round sprites: light (additive) or, for smoke, alpha-blended.</summary>
        public static Material Sprite(Color tint, float intensity, float sharpness, bool smoke = false)
        {
            var m = new Material(GetShader("Particle")) { enableInstancing = true };
            m.SetColor("_Color", tint);
            m.SetFloat("_Intensity", intensity);
            m.SetFloat("_Sharpness", sharpness);
            if (smoke) m.SetFloat("_DstBlend", (float)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            return m;
        }

        /// <summary>Energy bubble for spheres: bright rim, <paramref name="fill"/> inside.</summary>
        public static Material Bubble(Color color, float fill = 0.08f, float power = 2.4f)
        {
            var m = new Material(GetShader("Bubble")) { enableInstancing = true };
            m.SetColor("_Color", color);
            m.SetFloat("_Fill", fill);
            m.SetFloat("_Power", power);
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

        /// <summary>One coloured piece of a combined mesh; <c>glow</c> is how strongly it takes the material's self light.</summary>
        public readonly struct Part
        {
            public readonly Mesh mesh;
            public readonly Matrix4x4 matrix;
            public readonly Color color;

            public Part(Mesh mesh, Matrix4x4 matrix, Color color, float glow = 0f)
            {
                this.mesh = mesh;
                this.matrix = matrix;
                // Vertex colours reach the shader as they are: convert here, so palettes are written as seen on screen.
                Color c = QualitySettings.activeColorSpace == ColorSpace.Linear ? color.linear : color;
                this.color = new Color(c.r, c.g, c.b, glow);
            }
        }

        /// <summary>Combines coloured parts into one mesh.</summary>
        public static Mesh Combine(string name, params Part[] parts)
        {
            var ci = new CombineInstance[parts.Length];
            int total = 0;
            for (int i = 0; i < parts.Length; i++)
            {
                ci[i] = new CombineInstance { mesh = parts[i].mesh, transform = parts[i].matrix };
                total += parts[i].mesh.vertexCount;
            }
            var mesh = new Mesh { name = name };
            mesh.CombineMeshes(ci, true, true);
            var colors = new Color[total];
            for (int i = 0, v = 0; i < parts.Length; i++)
                for (int n = parts[i].mesh.vertexCount; n > 0; n--) colors[v++] = parts[i].color;
            mesh.colors = colors;
            mesh.RecalculateBounds();
            return mesh;
        }

        public static Matrix4x4 TRS(Vector3 pos, Vector3 euler, Vector3 scale) => Matrix4x4.TRS(pos, Quaternion.Euler(euler), scale);

        /// <summary>The glow around a line's core takes most of its width: multiply a wanted core width by this.</summary>
        public const float GlowWidth = 3.2f;

        /// <summary>A LineRenderer that draws a line of light, world space.</summary>
        public static LineRenderer Line(string name, Transform parent, Color color, bool loop, Material material = null)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var lr = go.AddComponent<LineRenderer>();
            lr.useWorldSpace = true;
            lr.loop = loop;
            lr.textureMode = LineTextureMode.Stretch;
            lr.sharedMaterial = material != null ? material : _line != null ? _line : _line = Glow();
            lr.startColor = lr.endColor = color;
            lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            lr.receiveShadows = false;
            return lr;
        }

        /// <summary>A plain mesh object with no shadows.</summary>
        public static Transform MeshObject(string name, Transform parent, Mesh mesh, Material material)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            return go.transform;
        }

        /// <summary>Puts an object and all its children on a layer.</summary>
        public static void SetLayer(Transform root, int layer)
        {
            root.gameObject.layer = layer;
            foreach (Transform child in root) SetLayer(child, layer);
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
