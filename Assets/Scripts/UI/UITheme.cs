using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// Shapes of the interface, drawn once at runtime from distance fields (no image files): plates with two cut
    /// corners in two sizes, their outlines and outer glows, pills, gauge rings, soft fades, and the frosted-glass
    /// material. Sprites are made at 2x (200 pixels per unit against the canvas's 100), so they stay sharp at 4K.
    /// </summary>
    public static class UITheme
    {
        public enum Cut { Small, Large }

        private const float PixelsPerUnit = 200f, Scale = 2f; // 2 texture pixels per canvas unit
        /// <summary>How far a glow reaches outside its plate, in canvas units.</summary>
        public const float GlowReach = 16f;

        private static readonly Sprite[] Plates = new Sprite[2], Frames = new Sprite[2], Glows = new Sprite[2];
        private static Sprite _white, _pill, _ring, _dot, _fadeRight, _bracket;
        private static Material _glass;

        /// <summary>Plain white, for lines and filled bars.</summary>
        public static Sprite White => _white != null ? _white : _white = Draw("White", 4, 4, new Vector4(1, 1, 1, 1), (x, y) => 1f);

        /// <summary>Solid plate, top-left and bottom-right corners cut.</summary>
        public static Sprite Plate(Cut cut) => Plates[(int)cut] != null ? Plates[(int)cut] :
            Plates[(int)cut] = Sliced("Plate" + cut, cut, 0f, d => Edge(d));

        /// <summary>Its 1.25-unit outline.</summary>
        public static Sprite Frame(Cut cut) => Frames[(int)cut] != null ? Frames[(int)cut] :
            Frames[(int)cut] = Sliced("Frame" + cut, cut, 0f, d => Edge(d) * (1f - Edge(d + 1.25f)));

        /// <summary>Light spilling out of its edge (and a little inwards). Drawn <see cref="GlowReach"/> larger than the plate.</summary>
        public static Sprite Glow(Cut cut) => Glows[(int)cut] != null ? Glows[(int)cut] :
            Glows[(int)cut] = Sliced("Glow" + cut, cut, GlowReach, d => d > 0f
                ? Mathf.Pow(Mathf.Clamp01(1f - d / GlowReach), 2.4f) * 0.75f
                : Mathf.Pow(Mathf.Clamp01(1f + d / 9f), 2f) * 0.30f);

        /// <summary>Fully rounded bar, chip or knob.</summary>
        public static Sprite Pill => _pill != null ? _pill : _pill = Draw("Pill", 36, 36, new Vector4(17, 17, 17, 17),
            (x, y) => Edge(Mathf.Sqrt((x - 9f) * (x - 9f) + (y - 9f) * (y - 9f)) - 9f));

        /// <summary>Gauge ring (use as a radial fill).</summary>
        public static Sprite Ring => _ring != null ? _ring : _ring = Draw("Ring", 160, 160, Vector4.zero, (x, y) =>
        {
            float r = Mathf.Sqrt((x - 40f) * (x - 40f) + (y - 40f) * (y - 40f));
            return Edge(r - 39f) * Edge(32.5f - r);
        });

        /// <summary>Soft round light.</summary>
        public static Sprite Dot => _dot != null ? _dot : _dot = Draw("Dot", 64, 64, Vector4.zero, (x, y) =>
        {
            float r = Mathf.Sqrt((x - 16f) * (x - 16f) + (y - 16f) * (y - 16f)) / 16f;
            return Mathf.Pow(Mathf.Clamp01(1f - r), 2.2f) + Edge((r - 0.26f) * 16f) * 0.9f;
        });

        /// <summary>Opaque on the left, gone on the right.</summary>
        public static Sprite FadeRight => _fadeRight != null ? _fadeRight : _fadeRight = Draw("FadeRight", 64, 4, Vector4.zero, (x, y) => Mathf.Pow(1f - x / 32f, 1.6f));

        /// <summary>Four corner brackets of a target marker (sliced, so any size keeps its corners).</summary>
        public static Sprite Bracket => _bracket != null ? _bracket : _bracket = Draw("Bracket", 40, 40, new Vector4(16, 16, 16, 16), (x, y) =>
        {
            float ax = Mathf.Min(x, 20f - x), ay = Mathf.Min(y, 20f - y); // distance in from the nearest edges
            return Mathf.Min(ax, ay) < 1.5f && Mathf.Max(ax, ay) < 7f ? 1f : 0f;
        });

        /// <summary>Frosted glass: the blurred scene behind the interface under the plate's own colour.</summary>
        public static Material Glass
        {
            get
            {
                if (_glass != null) return _glass;
                _glass = new Material(View.WorldSpace.GetShader("UIGlass")) { name = "Glass" };
                _glass.SetFloat("_Tint", 0.74f);
                _glass.SetFloat("_Gain", 1.3f);
                return _glass;
            }
        }

        // ------------------------------------------------------------------ drawing

        /// <summary>Anti-aliased coverage of a distance in canvas units (negative = inside).</summary>
        public static float Edge(float d) => Mathf.Clamp01(0.5f - d * Scale);

        private static float CutSize(Cut cut) => cut == Cut.Small ? 7f : 14f;

        /// <summary>A 9-slice sprite of the plate shape; <paramref name="shade"/> maps the distance to its edge to alpha.</summary>
        private static Sprite Sliced(string name, Cut cut, float margin, System.Func<float, float> shade)
        {
            float c = CutSize(cut), corner = margin + Mathf.Max(c, margin > 0 ? 10f : 0f) + 2f, size = corner * 2f + 2f;
            float lo = margin, hi = size - margin;
            var outline = new[]
            {
                new Vector2(lo, lo), new Vector2(lo, hi - c), new Vector2(lo + c, hi), new Vector2(hi, hi), new Vector2(hi, lo + c), new Vector2(hi - c, lo)
            };
            int px = Mathf.RoundToInt(size * Scale), border = Mathf.RoundToInt(corner * Scale);
            return Draw(name, px, px, new Vector4(border, border, border, border), (x, y) => shade(Polygon(outline, new Vector2(x, y))));
        }

        /// <summary>Signed distance to a polygon (negative inside).</summary>
        public static float Polygon(Vector2[] v, Vector2 p)
        {
            float d = (p - v[0]).sqrMagnitude;
            bool inside = false;
            for (int i = 0, j = v.Length - 1; i < v.Length; j = i++)
            {
                Vector2 e = v[j] - v[i], w = p - v[i];
                Vector2 b = w - e * Mathf.Clamp01(Vector2.Dot(w, e) / e.sqrMagnitude);
                d = Mathf.Min(d, b.sqrMagnitude);
                if (v[i].y > p.y != v[j].y > p.y && p.x < (v[j].x - v[i].x) * (p.y - v[i].y) / (v[j].y - v[i].y) + v[i].x) inside = !inside;
            }
            return inside ? -Mathf.Sqrt(d) : Mathf.Sqrt(d);
        }

        /// <summary>White sprite whose alpha is <paramref name="alpha"/>(x, y) at each pixel centre, in canvas units from the bottom left.</summary>
        public static Sprite Draw(string name, int width, int height, Vector4 border, System.Func<float, float, float> alpha)
        {
            var tex = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = name, wrapMode = TextureWrapMode.Clamp };
            var px = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
                px[y * width + x] = new Color32(255, 255, 255, (byte)(Mathf.Clamp01(alpha((x + 0.5f) / Scale, (y + 0.5f) / Scale)) * 255f + 0.5f));
            tex.SetPixels32(px);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, width, height), new Vector2(0.5f, 0.5f), PixelsPerUnit, 0, SpriteMeshType.FullRect, border);
            sprite.name = name;
            return sprite;
        }
    }
}
