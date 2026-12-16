using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Tiny software rasteriser for procedural sprites: anti-aliased polygons/rects/circles (4x supersampling)
    /// with optional cylindrical shading, so rocket parts look round. Used once at startup only.
    /// </summary>
    internal sealed class PixelCanvas
    {
        public readonly int Width, Height;
        private readonly Color[] _px;

        public PixelCanvas(int width, int height)
        {
            Width = width;
            Height = height;
            _px = new Color[width * height];
        }

        /// <summary>Fills a polygon given in pixel coordinates. shadeAxisX/halfWidth apply cylinder shading around x = shadeAxisX.</summary>
        public void FillPolygon(Vector2[] pts, Color color, float shadeAxisX = float.NaN, float halfWidth = 1f)
        {
            float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
            foreach (var p in pts)
            {
                minX = Mathf.Min(minX, p.x); maxX = Mathf.Max(maxX, p.x);
                minY = Mathf.Min(minY, p.y); maxY = Mathf.Max(maxY, p.y);
            }
            int x0 = Mathf.Max(0, Mathf.FloorToInt(minX)), x1 = Mathf.Min(Width - 1, Mathf.CeilToInt(maxX));
            int y0 = Mathf.Max(0, Mathf.FloorToInt(minY)), y1 = Mathf.Min(Height - 1, Mathf.CeilToInt(maxY));
            for (int y = y0; y <= y1; y++)
            for (int x = x0; x <= x1; x++)
            {
                int hits = 0;
                for (int sy = 0; sy < 2; sy++)
                for (int sx = 0; sx < 2; sx++)
                    if (Inside(pts, x + 0.25f + sx * 0.5f, y + 0.25f + sy * 0.5f)) hits++;
                if (hits == 0) continue;
                Color c = color;
                if (!float.IsNaN(shadeAxisX))
                {
                    // Lit from the left: bright highlight left of centre, dark on the right edge.
                    float t = Mathf.Clamp((x + 0.5f - shadeAxisX) / halfWidth, -1f, 1f);
                    float shade = 0.62f + 0.38f * Mathf.Cos((t + 0.35f) * Mathf.PI * 0.5f);
                    c = new Color(c.r * shade, c.g * shade, c.b * shade, c.a);
                }
                Blend(x, y, c, hits / 4f);
            }
        }

        public void FillRect(float x0, float y0, float x1, float y1, Color color, bool cylinder = false)
        {
            var pts = new[] { new Vector2(x0, y0), new Vector2(x1, y0), new Vector2(x1, y1), new Vector2(x0, y1) };
            if (cylinder) FillPolygon(pts, color, (x0 + x1) * 0.5f, (x1 - x0) * 0.5f);
            else FillPolygon(pts, color);
        }

        public void FillCircle(float cx, float cy, float r, Color color)
        {
            const int n = 20;
            var pts = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                float a = i * Mathf.PI * 2f / n;
                pts[i] = new Vector2(cx + Mathf.Cos(a) * r, cy + Mathf.Sin(a) * r);
            }
            FillPolygon(pts, color);
        }

        /// <summary>Soft radial alpha falloff, e.g. for flames/streaks. f(x,y) returns colour incl. alpha.</summary>
        public void Paint(System.Func<float, float, Color> f)
        {
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                _px[y * Width + x] = f((x + 0.5f) / Width, (y + 0.5f) / Height);
        }

        private void Blend(int x, int y, Color c, float coverage)
        {
            int i = y * Width + x;
            Color dst = _px[i];
            float a = c.a * coverage;
            float outA = a + dst.a * (1 - a);
            if (outA <= 0) return;
            _px[i] = new Color(
                (c.r * a + dst.r * dst.a * (1 - a)) / outA,
                (c.g * a + dst.g * dst.a * (1 - a)) / outA,
                (c.b * a + dst.b * dst.a * (1 - a)) / outA,
                outA);
        }

        private static bool Inside(Vector2[] poly, float x, float y)
        {
            bool inside = false;
            for (int i = 0, j = poly.Length - 1; i < poly.Length; j = i++)
            {
                if ((poly[i].y > y) != (poly[j].y > y) &&
                    x < (poly[j].x - poly[i].x) * (y - poly[i].y) / (poly[j].y - poly[i].y) + poly[i].x)
                    inside = !inside;
            }
            return inside;
        }

        public Sprite ToSprite(string name, float pixelsPerUnit, Vector2 pivot)
        {
            var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave,
                name = name
            };
            tex.SetPixels(_px);
            tex.Apply();
            var sprite = Sprite.Create(tex, new Rect(0, 0, Width, Height), pivot, pixelsPerUnit);
            sprite.name = name;
            return sprite;
        }
    }
}
