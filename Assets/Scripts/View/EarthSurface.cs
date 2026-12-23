using System;
using System.Threading.Tasks;

namespace Orbital.View
{
    /// <summary>
    /// Procedural Earth maps, generated off the main thread in pure C# (no Unity types, so it is thread-safe):
    /// albedo with biomes (ice caps, tundra, forests, grassland, savanna, deserts, mountains, snow, ocean depth
    /// and shallow shelves) and city lights in its alpha, a relief normal map, a water mask and a cloud layer.
    /// Maps are RGBA32 byte arrays (the water mask is one byte per pixel), rows bottom to top, equirectangular: u = longitude 0..2π from +x toward +z
    /// (matching the simulation), v = latitude south to north. The launch site's coast is guaranteed to be land.
    /// </summary>
    public sealed class EarthSurface
    {
        public int width, height, cloudWidth, cloudHeight;
        public byte[] albedo, normal, water, clouds;

        private const float SeaLevel = 0.04f;
        private const float Pi = (float)Math.PI;

        private struct V3
        {
            public float x, y, z;
            public V3(float x, float y, float z) { this.x = x; this.y = y; this.z = z; }
            public static V3 operator +(V3 a, V3 b) => new V3(a.x + b.x, a.y + b.y, a.z + b.z);
            public static V3 operator -(V3 a, V3 b) => new V3(a.x - b.x, a.y - b.y, a.z - b.z);
            public static V3 operator *(V3 a, float s) => new V3(a.x * s, a.y * s, a.z * s);
            public float SqrLength => x * x + y * y + z * z;
        }

        private struct Rgb
        {
            public float r, g, b;
            public Rgb(float r, float g, float b) { this.r = r; this.g = g; this.b = b; }
            public static Rgb Lerp(Rgb a, Rgb b, float t)
            {
                t = Clamp01(t);
                return new Rgb(a.r + (b.r - a.r) * t, a.g + (b.g - a.g) * t, a.b + (b.b - a.b) * t);
            }
            public static Rgb operator *(Rgb a, float s) => new Rgb(a.r * s, a.g * s, a.b * s);
        }

        /// <summary>Starts generating on a worker thread.</summary>
        public static Task<EarthSurface> GenerateAsync(int width, int height, float siteLatitude, float siteLongitude) =>
            Task.Run(() => Generate(width, height, siteLatitude, siteLongitude));

        public static EarthSurface Generate(int width, int height, float siteLat, float siteLon)
        {
            var s = new EarthSurface { width = width, height = height, cloudWidth = width / 2, cloudHeight = height / 2 };
            int n = width * height;
            s.albedo = new byte[n * 4];
            s.normal = new byte[n * 4];
            s.water = new byte[n];
            var elevation = new float[n];
            var site = Dir(siteLat, siteLon);

            Parallel.For(0, height, y =>
            {
                float lat = ((y + 0.5f) / height - 0.5f) * Pi;
                float latDeg = Math.Abs(lat) * 180 / Pi;
                for (int x = 0; x < width; x++)
                {
                    float lon = (x + 0.5f) / width * Pi * 2;
                    V3 p = Dir(lat, lon);
                    int i = y * width + x;
                    float h = Elevation(p, site, out float mountain);
                    elevation[i] = h;
                    Put(s.albedo, i, Colour(p, h, mountain, latDeg, out byte water, out float habitable), (byte)(CityLights(p, h, habitable) * 255));
                    s.water[i] = water;
                }
            });

            // Relief: slopes of the land height field (oceans flat), tangent space (east, north, up).
            Parallel.For(0, height, y =>
            {
                float lat = ((y + 0.5f) / height - 0.5f) * Pi;
                float dxWorld = Math.Max(0.05f, (float)Math.Cos(lat)) * Pi * 2 / width;
                float dyWorld = Pi / height;
                int yn = Math.Min(height - 1, y + 1), ys = Math.Max(0, y - 1);
                for (int x = 0; x < width; x++)
                {
                    int xe = (x + 1) % width, xw = (x - 1 + width) % width;
                    float he = Land(elevation[y * width + xe]), hw = Land(elevation[y * width + xw]);
                    float hn = Land(elevation[yn * width + x]), hs = Land(elevation[ys * width + x]);
                    const float strength = 0.012f;
                    float dx = (he - hw) / (2 * dxWorld) * strength, dy = (hn - hs) / (2 * dyWorld) * strength;
                    float len = (float)Math.Sqrt(dx * dx + dy * dy + 1);
                    int i = (y * width + x) * 4;
                    s.normal[i] = ToByte(-dx / len);
                    s.normal[i + 1] = ToByte(-dy / len);
                    s.normal[i + 2] = ToByte(1 / len);
                    s.normal[i + 3] = 255;
                }
            });

            s.clouds = new byte[s.cloudWidth * s.cloudHeight * 4];
            Parallel.For(0, s.cloudHeight, y =>
            {
                float lat = ((y + 0.5f) / s.cloudHeight - 0.5f) * Pi;
                float latDeg = Math.Abs(lat) * 180 / Pi;
                // More cloud along the equator (ITCZ) and the stormy mid-latitudes, clear subtropics.
                float belt = 0.55f * Gauss(latDeg, 5, 8) + 0.5f * Gauss(latDeg, 55, 14) - 0.25f * Gauss(latDeg, 25, 8);
                for (int x = 0; x < s.cloudWidth; x++)
                {
                    float lon = (x + 0.5f) / s.cloudWidth * Pi * 2;
                    V3 p = Dir(lat, lon);
                    var w = new V3(Noise3D.Fbm(p.x * 2 + 5, p.y * 2, p.z * 2, 3), Noise3D.Fbm(p.x * 2, p.y * 2 + 9, p.z * 2, 3),
                        Noise3D.Fbm(p.x * 2, p.y * 2, p.z * 2 + 13, 3));
                    V3 q = p * 3f + w * 1.4f;
                    float c = Noise3D.Fbm(q.x, q.y, q.z, 6) * 0.5f + 0.5f + belt * 0.35f;
                    float a = SmoothStep(InverseLerp(0.6f, 0.85f, c));
                    Put(s.clouds, y * s.cloudWidth + x, new Rgb(1, 1, 1), (byte)(a * 220));
                }
            });
            return s;
        }

        private static float Elevation(V3 p, V3 site, out float mountain)
        {
            // Domain-warped continents, plus ridged mountain ranges inland.
            var w = new V3(Noise3D.Fbm(p.x * 1.1f + 11, p.y * 1.1f, p.z * 1.1f, 3),
                           Noise3D.Fbm(p.x * 1.1f, p.y * 1.1f + 23, p.z * 1.1f, 3),
                           Noise3D.Fbm(p.x * 1.1f, p.y * 1.1f, p.z * 1.1f + 37, 3));
            V3 q = p * 1.35f + w * 0.85f;
            float cont = Noise3D.Fbm(q.x, q.y, q.z, 7) + 0.06f;
            cont += 0.3f * (float)Math.Exp(-(p - site).SqrLength / 0.012f); // the launch site sits on a coast
            float land = SmoothStep(InverseLerp(SeaLevel, SeaLevel + 0.3f, cont));
            // Mountain belts only where a second, sparse noise says so (ranges, not whole continents).
            float belts = SmoothStep(InverseLerp(-0.02f, 0.22f, Noise3D.Fbm(p.x * 1.7f + 71, p.y * 1.7f, p.z * 1.7f, 3)));
            float ridges = Noise3D.Ridged(q.x * 2.6f + 3, q.y * 2.6f, q.z * 2.6f, 5);
            mountain = land * belts * ridges;
            return cont * 0.5f + mountain * 0.7f;
        }

        private static float Land(float h) => Math.Max(h, SeaLevel);

        private static Rgb Colour(V3 p, float h, float mountain, float latDeg, out byte water, out float habitable)
        {
            float detail = Noise3D.Fbm(p.x * 40, p.y * 40, p.z * 40, 2) * 0.06f;
            float wobble = Noise3D.Fbm(p.x * 4 + 90, p.y * 4, p.z * 4, 3) * 8f; // ragged ice edges, degrees
            habitable = 0;
            if (h < SeaLevel)
            {
                float depth = Clamp01((SeaLevel - h) / 0.2f);
                if (latDeg > 74 + wobble) { water = 40; return new Rgb(0.86f, 0.91f, 0.95f); } // sea ice
                Rgb c = Rgb.Lerp(new Rgb(0.09f, 0.36f, 0.50f), new Rgb(0.04f, 0.15f, 0.34f), (float)Math.Sqrt(depth));
                water = 255;
                return Rgb.Lerp(c, new Rgb(0.015f, 0.05f, 0.16f), depth * depth);
            }

            float alt = h - SeaLevel;
            float moisture = Noise3D.Fbm(p.x * 2.3f + 40, p.y * 2.3f, p.z * 2.3f, 5) * 0.85f + 0.5f;
            moisture -= InverseLerp(0.06f, 0.22f, alt) * 0.25f; // continental interiors are drier
            // Climate bands: wet tropics, dry subtropics (deserts near 25°), temperate, cold.
            moisture += 0.3f * Gauss(latDeg, 0, 12) - 0.35f * Gauss(latDeg, 24, 9) + 0.12f * Gauss(latDeg, 50, 12);
            float temperature = 1 - (latDeg + wobble * 0.5f) / 80f - mountain * 0.8f + detail;

            Rgb col;
            if (temperature < 0.04f) col = new Rgb(0.94f, 0.95f, 0.97f);                                                // ice cap
            else if (temperature < 0.2f) col = Rgb.Lerp(new Rgb(0.42f, 0.42f, 0.36f), new Rgb(0.3f, 0.35f, 0.25f), moisture); // tundra
            else if (moisture < 0.24f) col = Rgb.Lerp(new Rgb(0.70f, 0.52f, 0.36f), new Rgb(0.80f, 0.70f, 0.50f), detail * 6 + 0.5f); // desert
            else if (moisture < 0.36f) col = new Rgb(0.57f, 0.53f, 0.30f);                                              // savanna
            else if (moisture < 0.5f) col = new Rgb(0.35f, 0.44f, 0.19f);                                              // grassland
            else if (temperature > 0.62f) col = new Rgb(0.06f, 0.26f, 0.08f);                                           // rainforest
            else col = new Rgb(0.13f, 0.30f, 0.12f);                                                                    // temperate forest

            if (alt < 0.008f && moisture < 0.6f) col = Rgb.Lerp(col, new Rgb(0.76f, 0.7f, 0.52f), 0.6f);            // beaches
            col = Rgb.Lerp(col, new Rgb(0.42f, 0.38f, 0.34f), InverseLerp(0.22f, 0.42f, mountain));                  // mountain ranges
            if (mountain > 0.5f + detail && temperature < 0.7f) col = new Rgb(0.93f, 0.94f, 0.96f);                         // snowy peaks
            water = 0;
            // People settle where it is mild and not too dry, off the high mountains.
            habitable = SmoothStep(InverseLerp(0.12f, 0.35f, temperature)) * SmoothStep(InverseLerp(0.14f, 0.36f, moisture))
                        * (1 - 0.6f * InverseLerp(0.62f, 0.85f, moisture)) * (1 - InverseLerp(0.2f, 0.4f, mountain));
            return col * (1 + detail * 2);
        }

        /// <summary>Night lights 0..1: bright grains bunched into cities, strung along faint roads, thickest near coasts.</summary>
        private static float CityLights(V3 p, float h, float habitable)
        {
            if (habitable <= 0.01f) return 0;
            float coast = 1 - InverseLerp(0.0f, 0.07f, h - SeaLevel);
            float region = Clamp01(Noise3D.Fbm(p.x * 5 + 17, p.y * 5, p.z * 5, 3) * 1.6f + 0.18f + coast * 0.32f);
            float cluster = SmoothStep(InverseLerp(0.12f, 0.5f, Noise3D.Fbm(p.x * 26, p.y * 26 + 8, p.z * 26, 3) + region * 0.28f));
            float grain = SmoothStep(InverseLerp(-0.1f, 0.6f, Noise3D.Sample(p.x * 150, p.y * 150, p.z * 150)));
            float roads = SmoothStep(InverseLerp(0.80f, 0.97f, 1 - Math.Abs(Noise3D.Sample(p.x * 34 + 5, p.y * 34, p.z * 34)) * 2.2f));
            return Clamp01(habitable * region * (cluster * (0.25f + 0.95f * grain) + roads * 0.22f * (0.4f + 0.6f * grain)));
        }

        private static void Put(byte[] px, int i, Rgb c, byte alpha)
        {
            px[i * 4] = (byte)(Clamp01(c.r) * 255);
            px[i * 4 + 1] = (byte)(Clamp01(c.g) * 255);
            px[i * 4 + 2] = (byte)(Clamp01(c.b) * 255);
            px[i * 4 + 3] = alpha;
        }

        /// <summary>Unity local space of the globe: x = (lon 0, lat 0), y = north, z = lon 90° (matches WorldSpace.ToUnity).</summary>
        private static V3 Dir(float lat, float lon) =>
            new V3((float)(Math.Cos(lat) * Math.Cos(lon)), (float)Math.Sin(lat), (float)(Math.Cos(lat) * Math.Sin(lon)));

        private static float Gauss(float x, float mu, float sigma) => (float)Math.Exp(-(x - mu) * (x - mu) / (2 * sigma * sigma));
        private static float Clamp01(float v) => v < 0 ? 0 : v > 1 ? 1 : v;
        private static float InverseLerp(float a, float b, float v) => Clamp01((v - a) / (b - a));
        private static float SmoothStep(float t) => t * t * (3 - 2 * t);
        private static byte ToByte(float v) => (byte)Math.Max(0, Math.Min(255, (int)Math.Round((v * 0.5f + 0.5f) * 255)));
    }
}
