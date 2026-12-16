using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Generates every texture/sprite/material the game uses, once, and caches them.
    /// Unity's overloaded null check handles textures destroyed between play sessions
    /// (e.g. with domain reload disabled), so caches are rebuilt when needed.
    /// </summary>
    public static class ProceduralSprites
    {
        private static Sprite _circle, _glow, _earth, _rocket, _white;
        private static Material _spriteMaterial;

        /// <summary>Hard-edged anti-aliased disc, 1 world unit in diameter.</summary>
        public static Sprite Circle => _circle != null ? _circle : (_circle = MakeRadial(64, 0.92f, 1f, false));

        /// <summary>Soft radial glow, 1 world unit in diameter.</summary>
        public static Sprite Glow => _glow != null ? _glow : (_glow = MakeRadial(64, 0f, 1f, true));

        /// <summary>Earth: shaded blue disc with procedural green/white blotches.</summary>
        public static Sprite Earth => _earth != null ? _earth : (_earth = MakeEarth(256));

        /// <summary>Small rocket pointing up (+Y), 1 world unit tall.</summary>
        public static Sprite Rocket => _rocket != null ? _rocket : (_rocket = MakeRocket(32, 64));

        /// <summary>4x4 white sprite for UI images and fills.</summary>
        public static Sprite White
        {
            get
            {
                if (_white != null) return _white;
                var tex = NewTexture(4, 4);
                var px = new Color32[16];
                for (int i = 0; i < px.Length; i++) px[i] = new Color32(255, 255, 255, 255);
                tex.SetPixels32(px);
                tex.Apply();
                _white = Sprite.Create(tex, new Rect(0, 0, 4, 4), new Vector2(0.5f, 0.5f), 4);
                _white.name = "White";
                return _white;
            }
        }

        /// <summary>Shared vertex-coloured, alpha-blended material for lines and particles (built-in pipeline).</summary>
        public static Material SpriteMaterial
        {
            get
            {
                if (_spriteMaterial != null) return _spriteMaterial;
                var shader = Shader.Find("Sprites/Default");
                if (shader == null) shader = Shader.Find("Legacy Shaders/Particles/Alpha Blended");
                _spriteMaterial = new Material(shader) { name = "Orbital Sprite Material" };
                return _spriteMaterial;
            }
        }

        /// <summary>A copy of the sprite material using a given texture (for particles).</summary>
        public static Material MaterialWithTexture(Texture texture, string name)
        {
            var mat = new Material(SpriteMaterial) { name = name, mainTexture = texture };
            return mat;
        }

        private static Texture2D NewTexture(int w, int h)
        {
            return new Texture2D(w, h, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };
        }

        /// <summary>Radial sprite. soft = quadratic falloff from the centre; otherwise solid with an AA edge.</summary>
        private static Sprite MakeRadial(int size, float edgeStart, float edgeEnd, bool soft)
        {
            var tex = NewTexture(size, size);
            var px = new Color32[size * size];
            float half = size * 0.5f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - half) / half, dy = (y + 0.5f - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                float a;
                if (soft) { a = Mathf.Clamp01(1 - r); a *= a; }
                else a = 1 - Mathf.InverseLerp(edgeStart, edgeEnd, r);
                px[y * size + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(a) * 255));
            }
            tex.SetPixels32(px);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            sprite.name = soft ? "Glow" : "Circle";
            return sprite;
        }

        private static Sprite MakeEarth(int size)
        {
            var tex = NewTexture(size, size);
            var px = new Color32[size * size];
            float half = size * 0.5f;
            var ocean = new Color(0.10f, 0.32f, 0.72f);
            var oceanDeep = new Color(0.04f, 0.14f, 0.40f);
            var land = new Color(0.22f, 0.58f, 0.28f);
            var cloud = new Color(0.95f, 0.97f, 1f);
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = (x + 0.5f - half) / half, dy = (y + 0.5f - half) / half;
                float r = Mathf.Sqrt(dx * dx + dy * dy);
                if (r > 1f) { px[y * size + x] = new Color32(0, 0, 0, 0); continue; }

                // Pseudo-3D: sample noise on a sphere-ish projection so blotches squash towards the limb.
                float z = Mathf.Sqrt(Mathf.Max(0, 1 - r * r));
                float u = dx / (1.2f + z * 0.5f), v = dy / (1.2f + z * 0.5f);
                float n = Mathf.PerlinNoise(u * 3.1f + 11.3f, v * 3.1f + 5.7f) * 0.65f
                        + Mathf.PerlinNoise(u * 7.3f + 2.1f, v * 7.3f + 9.4f) * 0.35f;
                float c = Mathf.PerlinNoise(u * 5f + 40f, v * 9f + 13f);

                Color col = Color.Lerp(oceanDeep, ocean, z);
                if (n > 0.56f) col = Color.Lerp(land, land * 0.7f, (n - 0.56f) * 3f);
                if (c > 0.68f) col = Color.Lerp(col, cloud, Mathf.Clamp01((c - 0.68f) * 5f));

                // Simple lighting from the upper left, plus an anti-aliased rim.
                float light = Mathf.Clamp01(0.35f + 0.75f * Vector3.Dot(new Vector3(dx, dy, z), new Vector3(-0.5f, 0.5f, 0.7f).normalized));
                col *= light;
                float alpha = 1 - Mathf.InverseLerp(0.985f, 1f, r);
                px[y * size + x] = new Color(col.r, col.g, col.b, alpha);
            }
            tex.SetPixels32(px);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f), size);
            sprite.name = "Earth";
            return sprite;
        }

        private static Sprite MakeRocket(int w, int h)
        {
            var tex = NewTexture(w, h);
            var px = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                float fx = (x + 0.5f) / w - 0.5f; // -0.5..0.5
                float fy = (y + 0.5f) / h;        // 0 bottom .. 1 top
                // Body: narrowing towards the nose; fins at the bottom.
                float bodyHalf = fy > 0.7f ? 0.18f * (1 - fy) / 0.3f : 0.18f;
                bool body = Mathf.Abs(fx) <= bodyHalf && fy > 0.12f;
                bool fins = fy < 0.35f && Mathf.Abs(fx) <= 0.18f + (0.35f - fy) * 0.9f && fy > 0.05f;
                Color32 col = new Color32(0, 0, 0, 0);
                if (body || fins) col = fy > 0.72f ? new Color32(230, 80, 60, 255) : new Color32(240, 240, 245, 255);
                px[y * w + x] = col;
            }
            tex.SetPixels32(px);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, w, h), new Vector2(0.5f, 0.5f), h);
            sprite.name = "Rocket";
            return sprite;
        }
    }
}
