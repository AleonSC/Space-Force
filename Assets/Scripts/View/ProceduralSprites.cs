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
        private static Sprite _circle, _glow, _earth, _white;
        private static Material _spriteMaterial, _additiveMaterial;

        /// <summary>Hard-edged anti-aliased disc, 1 world unit in diameter.</summary>
        public static Sprite Circle => _circle != null ? _circle : (_circle = MakeRadial(64, 0.92f, 1f, false));

        /// <summary>Soft radial glow, 1 world unit in diameter.</summary>
        public static Sprite Glow => _glow != null ? _glow : (_glow = MakeRadial(64, 0f, 1f, true));

        /// <summary>Earth: shaded blue disc with procedural green/white blotches.</summary>
        public static Sprite Earth => _earth != null ? _earth : (_earth = MakeEarth(256));

        // ---- Rocket parts and orbital objects (sizes are in world units via pixelsPerUnit) ----
        private static Sprite _stage1, _stage2, _fairing, _satellite, _streak, _flame;
        private static Sprite[] _fragments;
        private const float RocketPpu = 320f;

        /// <summary>First stage, 0.0625 x 0.2 units, pivot at its centre: fins, engine bell, interstage band.</summary>
        public static Sprite Stage1 => _stage1 != null ? _stage1 : (_stage1 = MakeStage1());
        /// <summary>Upper stage, 0.0625 x 0.125 units.</summary>
        public static Sprite Stage2 => _stage2 != null ? _stage2 : (_stage2 = MakeStage2());
        /// <summary>Left payload-fairing half (use flipX for the right half), 0.031 x 0.1125 units.</summary>
        public static Sprite FairingHalf => _fairing != null ? _fairing : (_fairing = MakeFairing());
        /// <summary>Satellite with solar panels along the x axis, ~0.13 units wide.</summary>
        public static Sprite Satellite => _satellite != null ? _satellite : (_satellite = MakeSatellite());
        /// <summary>Glowing streak for incoming debris; head at the pivot, tail along -x.</summary>
        public static Sprite Streak => _streak != null ? _streak : (_streak = MakeStreak());
        /// <summary>Engine plume hanging down from its pivot (top centre).</summary>
        public static Sprite Flame => _flame != null ? _flame : (_flame = MakeFlame());

        /// <summary>Irregular metal shards (white, tint at runtime).</summary>
        public static Sprite[] Fragments
        {
            get
            {
                if (_fragments != null && _fragments.Length > 0 && _fragments[0] != null) return _fragments;
                _fragments = new Sprite[4];
                var rng = new System.Random(99);
                for (int i = 0; i < _fragments.Length; i++)
                {
                    var c = new PixelCanvas(14, 14);
                    int n = 4 + i % 3;
                    var pts = new Vector2[n];
                    for (int k = 0; k < n; k++)
                    {
                        float a = k * Mathf.PI * 2f / n + (float)rng.NextDouble() * 0.6f;
                        float r = 3f + (float)rng.NextDouble() * 4f;
                        pts[k] = new Vector2(7 + Mathf.Cos(a) * r, 7 + Mathf.Sin(a) * r * (0.5f + 0.5f * (i % 2)));
                    }
                    c.FillPolygon(pts, Color.white, 6f, 5f);
                    _fragments[i] = c.ToSprite("Fragment" + i, 300f, new Vector2(0.5f, 0.5f));
                }
                return _fragments;
            }
        }

        private static Sprite[] _asteroids;

        /// <summary>Lumpy cratered rocks, 1 world unit across (scale at runtime).</summary>
        public static Sprite[] Asteroids
        {
            get
            {
                if (_asteroids != null && _asteroids.Length > 0 && _asteroids[0] != null) return _asteroids;
                _asteroids = new Sprite[4];
                var rng = new System.Random(4242);
                var rock = new Color(0.55f, 0.5f, 0.46f);
                var crater = new Color(0.32f, 0.29f, 0.27f, 0.85f);
                for (int i = 0; i < _asteroids.Length; i++)
                {
                    const int size = 40;
                    var c = new PixelCanvas(size, size);
                    int n = 9 + i;
                    var pts = new Vector2[n];
                    for (int k = 0; k < n; k++)
                    {
                        float a = k * Mathf.PI * 2f / n;
                        float r = 13f + (float)rng.NextDouble() * 6f;
                        pts[k] = new Vector2(20 + Mathf.Cos(a) * r, 20 + Mathf.Sin(a) * r * (0.75f + 0.08f * i));
                    }
                    c.FillPolygon(pts, rock, 17f, 16f);
                    int craters = 3 + rng.Next(3);
                    for (int k = 0; k < craters; k++)
                    {
                        float a = (float)rng.NextDouble() * Mathf.PI * 2f;
                        float d = (float)rng.NextDouble() * 8f;
                        c.FillCircle(20 + Mathf.Cos(a) * d, 20 + Mathf.Sin(a) * d, 1.5f + (float)rng.NextDouble() * 2.5f, crater);
                    }
                    _asteroids[i] = c.ToSprite("Asteroid" + i, size, new Vector2(0.5f, 0.5f));
                }
                return _asteroids;
            }
        }

        private static readonly Color HullWhite = new Color(0.93f, 0.94f, 0.96f);
        private static readonly Color DarkMetal = new Color(0.25f, 0.27f, 0.3f);
        private static readonly Color Accent = new Color(0.85f, 0.3f, 0.22f);

        private static Sprite MakeStage1()
        {
            var c = new PixelCanvas(20, 64);
            // Engine bell
            c.FillPolygon(new[] { new Vector2(5, 0), new Vector2(15, 0), new Vector2(13, 7), new Vector2(7, 7) }, DarkMetal, 10, 5);
            // Fins
            c.FillPolygon(new[] { new Vector2(0, 3), new Vector2(4, 8), new Vector2(4, 22), new Vector2(0, 9) }, Accent);
            c.FillPolygon(new[] { new Vector2(20, 3), new Vector2(16, 8), new Vector2(16, 22), new Vector2(20, 9) }, Accent);
            // Body, interstage band
            c.FillRect(3.5f, 6, 16.5f, 64, HullWhite, true);
            c.FillRect(3.5f, 40, 16.5f, 44, DarkMetal, true);
            c.FillRect(3.5f, 59, 16.5f, 64, DarkMetal, true);
            return c.ToSprite("Stage1", RocketPpu, new Vector2(0.5f, 0.5f));
        }

        private static Sprite MakeStage2()
        {
            var c = new PixelCanvas(20, 40);
            c.FillPolygon(new[] { new Vector2(7, 0), new Vector2(13, 0), new Vector2(12, 6), new Vector2(8, 6) }, DarkMetal, 10, 3);
            c.FillRect(4, 5, 16, 40, HullWhite, true);
            c.FillRect(4, 18, 16, 21, Accent, true);
            return c.ToSprite("Stage2", RocketPpu, new Vector2(0.5f, 0.5f));
        }

        private static Sprite MakeFairing()
        {
            var c = new PixelCanvas(10, 36);
            // Left half of an ogive nose cone; x = 10 is the rocket centreline.
            c.FillPolygon(new[]
            {
                new Vector2(1.5f, 0), new Vector2(10, 0), new Vector2(10, 36), new Vector2(8.5f, 33),
                new Vector2(5.5f, 26), new Vector2(3, 17), new Vector2(1.8f, 8)
            }, HullWhite, 10f, 9f);
            c.FillRect(1.5f, 0, 10, 2.5f, DarkMetal);
            return c.ToSprite("Fairing", RocketPpu, new Vector2(0.5f, 0.5f));
        }

        private static Sprite MakeSatellite()
        {
            var c = new PixelCanvas(48, 22);
            var panel = new Color(0.22f, 0.38f, 0.78f);
            var gold = new Color(0.95f, 0.75f, 0.3f);
            // Solar panels with cell grid, booms, gold-foil bus, antenna dish.
            c.FillRect(1, 7, 17, 15, panel);
            c.FillRect(31, 7, 47, 15, panel);
            for (int x = 5; x < 17; x += 4) { c.FillRect(x, 7, x + 0.7f, 15, new Color(0.6f, 0.7f, 0.95f)); c.FillRect(x + 30, 7, x + 30.7f, 15, new Color(0.6f, 0.7f, 0.95f)); }
            c.FillRect(17, 10.5f, 19, 11.5f, DarkMetal);
            c.FillRect(29, 10.5f, 31, 11.5f, DarkMetal);
            c.FillRect(19, 5, 29, 17, gold, true);
            c.FillCircle(24, 18.5f, 3f, HullWhite);
            return c.ToSprite("Satellite", 360f, new Vector2(0.5f, 0.5f));
        }

        private static Sprite MakeStreak()
        {
            var c = new PixelCanvas(64, 8);
            c.Paint((u, v) =>
            {
                float across = 1f - Mathf.Abs(v - 0.5f) * 2f;
                float along = Mathf.Pow(u, 2.2f);
                float a = Mathf.Clamp01(along * across * across * 1.4f);
                return new Color(1f, 0.85f + 0.15f * u, 0.7f + 0.3f * u, a);
            });
            return c.ToSprite("Streak", 400f, new Vector2(0.92f, 0.5f));
        }

        private static Sprite MakeFlame()
        {
            var c = new PixelCanvas(16, 32);
            c.Paint((u, v) =>
            {
                // v = 1 at the nozzle (top), tapering to a point at the bottom.
                float width = 0.5f * Mathf.Pow(v, 0.6f);
                float d = Mathf.Abs(u - 0.5f) / Mathf.Max(0.01f, width);
                float a = Mathf.Clamp01(1f - d) * Mathf.Clamp01(v * 1.4f);
                Color col = Color.Lerp(new Color(1f, 0.45f, 0.1f), new Color(1f, 0.95f, 0.75f), Mathf.Clamp01(1f - d) * v);
                col.a = a;
                return col;
            });
            return c.ToSprite("Flame", 200f, new Vector2(0.5f, 1f));
        }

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

        /// <summary>Additive material for sparks and glows (falls back to alpha blending if unavailable).</summary>
        public static Material AdditiveMaterial
        {
            get
            {
                if (_additiveMaterial != null) return _additiveMaterial;
                var shader = Shader.Find("Legacy Shaders/Particles/Additive");
                _additiveMaterial = shader != null ? new Material(shader) : new Material(SpriteMaterial);
                _additiveMaterial.name = "Orbital Additive";
                _additiveMaterial.mainTexture = Glow.texture;
                return _additiveMaterial;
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
    }
}
