using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Orbital.View
{
    /// <summary>
    /// Maps of the Moon, generated off the main thread in pure C#: the dark seas and the best known craters where they
    /// really are, with thousands of random craters in between. Laid out like <see cref="EarthSurface"/>'s maps:
    /// RGBA32, rows bottom to top, u = longitude 0..2π (0 faces the Earth, east positive), v = latitude south to north.
    /// </summary>
    public sealed class MoonSurface
    {
        public int width, height;
        public byte[] albedo, normal;

        private const float Pi = (float)Math.PI, Degree = Pi / 180;

        /// <summary>Seas: latitude, longitude, radius (degrees) and how dark they are. Neighbours run into each other.</summary>
        private static readonly float[,] Seas =
        {
            { 33, -16, 19, 1f }, { 28, 17.5f, 11.5f, 1f }, { 8.5f, 31, 13, 1.1f }, { 1, 24, 7, 1.1f }, { 17, 59, 8, 1.05f }, { -4, 52, 9, 0.9f }, { -12, 51, 6, 0.9f },
            { -15, 35, 6, 0.9f }, { -21, -16, 11, 0.95f }, { -24, -38.6f, 7.5f, 1f }, { -9, -23, 9, 0.95f }, { 20, -56, 17, 1f }, { 38, -60, 11, 0.95f },
            { 2, -46, 15, 0.95f }, { -8, -52, 8, 0.85f }, { 57, -30, 7, 0.75f }, { 58, -10, 7, 0.75f }, { 57, 8, 7, 0.75f }, { 55, 24, 6, 0.7f },
            { 13, 3.6f, 5, 0.9f }, { 4, -2, 5, 0.8f }, { 13, 87, 7, 0.6f }, { -2, 87, 5, 0.6f }, { -19.5f, -93, 5, 0.8f }, { 27, 148, 3.6f, 0.8f },
            { -34, 163, 5, 0.7f }, { -20.5f, 129, 2.2f, 1.1f }, { 51.6f, -9.4f, 1.6f, 0.9f }, { -5.5f, -68, 2.4f, 1.05f }, { 38, 29, 4, 0.8f }
        };

        /// <summary>Known craters: latitude, longitude, radius (degrees), fresh dust on them, length of their rays.</summary>
        private static readonly float[,] Known =
        {
            { -43.3f, -11.4f, 1.42f, 0.55f, 46 }, { 9.6f, -20.1f, 1.55f, 0.4f, 14 }, { 8.1f, -38, 0.55f, 0.5f, 9 }, { 23.7f, -47.5f, 0.75f, 0.7f, 7 },
            { 16.1f, 46.8f, 0.5f, 0.55f, 7 }, { 51.6f, -9.4f, 1.7f, 0, 0 }, { -58.4f, -14.4f, 3.8f, 0, 0 }, { -11.4f, 26.4f, 1.7f, 0.05f, 0 },
            { -8.9f, 61.1f, 2.1f, 0.15f, 6 }, { -9.3f, -1.9f, 2.6f, 0, 0 }, { -13.4f, -2.8f, 1.8f, 0, 0 }, { -18.2f, -1.9f, 1.6f, 0, 0 },
            { 46.7f, 44.4f, 1.45f, 0, 0 }, { 50.2f, 17.4f, 1.45f, 0, 0 }, { 29.7f, -4, 1.35f, 0, 0 }, { -17.5f, -40, 1.8f, 0, 0 }, { -25.1f, 60.4f, 2.9f, 0, 0 },
            { -33, -32, 1.2f, 0, 0 }, { -49.6f, -17, 2.3f, 0, 0 }, { -5.9f, 179.4f, 1.55f, 0.1f, 0 }, { -20.4f, 129.1f, 3f, 0.05f, 0 }, { 5, 141, 4.2f, 0, 0 },
            { -89.5f, 0, 0.5f, 0, 0 }, { -88.5f, 60, 0.9f, 0, 0 }, { -87.3f, -77, 1.7f, 0, 0 }, { -87, 45, 1.7f, 0, 0 }, { -84.6f, 85, 1.8f, 0, 0 }, { 22, 103, 0.36f, 0.7f, 16 },
            { -36, -151, 7, 0, 0 }, { 61, -147, 4.5f, 0, 0 }, { -57, -163, 2.7f, 0, 0 }, { 4, -157, 8.5f, 0, 0 }
        };

        private struct Crater { public float x, y, z, lat, radius, depth, bright, rays, seed; }

        public static Task<MoonSurface> GenerateAsync(int width, int height) => Task.Run(() => Generate(width, height));

        public static MoonSurface Generate(int width, int height)
        {
            var s = new MoonSurface { width = width, height = height, albedo = new byte[width * height * 4], normal = new byte[width * height * 4] };
            var ground = new float[width * height];
            var sea = new float[width * height];
            var shine = new float[width * height];
            int seas = Seas.GetLength(0);
            var seaAt = new float[seas, 3];
            for (int k = 0; k < seas; k++) Direction(Seas[k, 0] * Degree, Seas[k, 1] * Degree, out seaAt[k, 0], out seaAt[k, 1], out seaAt[k, 2]);
            Direction(-53 * Degree, -169 * Degree, out float bx, out float by, out float bz); // the great basin on the far side

            Parallel.For(0, height, row =>
            {
                float lat = ((row + 0.5f) / height - 0.5f) * Pi;
                for (int col = 0; col < width; col++)
                {
                    Direction(lat, (col + 0.5f) / width * Pi * 2, out float x, out float y, out float z);
                    // Seas fill lowlands: round basins, run together where they are close, with ragged shores and islands.
                    float ragged = Noise3D.Fbm(x * 5 + 3, y * 5, z * 5, 6);
                    float filled = 0, weight = 0, darkness = 0;
                    for (int k = 0; k < seas; k++)
                    {
                        float dx = x - seaAt[k, 0], dy = y - seaAt[k, 1], dz = z - seaAt[k, 2], reach = Seas[k, 2] * Degree;
                        float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz) / reach;
                        if (d > 2.2f) continue;
                        float share = (float)Math.Exp(-1.5f * d * d);
                        filled += share;
                        weight += share * share;
                        darkness += share * share * Seas[k, 3];
                    }
                    float dark = weight > 1e-6f ? Smooth((filled - 0.205f + ragged * 0.42f) / 0.17f) * darkness / weight : 0;
                    dark *= 0.86f + 0.5f * Noise3D.Fbm(x * 6, y * 6, z * 6 + 21, 4);
                    float basin = Smooth((0.62f - (float)Math.Sqrt((x - bx) * (x - bx) + (y - by) * (y - by) + (z - bz) * (z - bz))) / 0.25f + ragged * 0.4f);
                    int i = row * width + col;
                    sea[i] = Math.Max(dark, basin * 0.28f);
                    // Rough highlands, seas flooded flat with a few wrinkles.
                    float rough = Noise3D.Fbm(x * 9, y * 9 + 5, z * 9, 6) * 0.0105f + Noise3D.Fbm(x * 60, y * 60, z * 60, 3) * 0.0016f;
                    ground[i] = rough * (1 - 0.86f * Math.Min(1, dark)) - 0.004f * Math.Min(1, dark);
                }
            });

            foreach (var c in Craters(sea, width, height)) Stamp(c, ground, shine, width, height);

            Parallel.For(0, height, row =>
            {
                float lat = ((row + 0.5f) / height - 0.5f) * Pi;
                // Towards the poles a row's points crowd together: keep only as much detail along it as there is across it.
                int blur = Math.Min(width / 4, (int)(0.5f / Math.Max(1e-3f, (float)Math.Cos(lat))));
                if (blur > 0) { Blur(ground, row * width, width, blur); Blur(shine, row * width, width, blur); }
            });

            Parallel.For(0, height, row =>
            {
                float lat = ((row + 0.5f) / height - 0.5f) * Pi;
                float across = Math.Max(0.02f, (float)Math.Cos(lat)) * Pi * 4 / width, up = Pi * 2 / height;
                int north = Math.Min(height - 1, row + 1) * width, south = Math.Max(0, row - 1) * width;
                for (int col = 0; col < width; col++)
                {
                    int i = row * width + col;
                    float dx = (ground[row * width + (col + 1) % width] - ground[row * width + (col + width - 1) % width]) / across;
                    float dy = (ground[north + col] - ground[south + col]) / up;
                    float length = (float)Math.Sqrt(dx * dx + dy * dy + 1);
                    s.normal[i * 4] = ToByte(-dx / length * 0.5f + 0.5f);
                    s.normal[i * 4 + 1] = ToByte(-dy / length * 0.5f + 0.5f);
                    s.normal[i * 4 + 2] = ToByte(0.5f / length + 0.5f);
                    s.normal[i * 4 + 3] = 255;

                    Direction(lat, (col + 0.5f) / width * Pi * 2, out float x, out float y, out float z);
                    float speckle = 1 + 0.22f * Noise3D.Fbm(x * 4 + 40, y * 4, z * 4, 6) + 0.10f * Noise3D.Fbm(x * 48, y * 48 + 9, z * 48, 3);
                    float d = Math.Min(1.1f, sea[i]), tint = Noise3D.Fbm(x * 2.2f, y * 2.2f, z * 2.2f + 60, 3); // titanium-rich lava is bluer
                    float r = Mix(0.70f, 0.375f - 0.03f * tint, d), g = Mix(0.685f, 0.365f, d), b = Mix(0.655f, 0.365f + 0.03f * tint, d);
                    float fresh = Math.Min(1, shine[i]);
                    s.albedo[i * 4] = ToByte(Mix(r * speckle, 0.93f, fresh));
                    s.albedo[i * 4 + 1] = ToByte(Mix(g * speckle, 0.92f, fresh));
                    s.albedo[i * 4 + 2] = ToByte(Mix(b * speckle, 0.90f, fresh));
                    s.albedo[i * 4 + 3] = 255;
                }
            });
            return s;
        }

        /// <summary>Averages every point of a row with its neighbours up to <paramref name="reach"/> away, round the globe.</summary>
        private static void Blur(float[] map, int start, int width, int reach)
        {
            var row = new float[width];
            Array.Copy(map, start, row, 0, width);
            double sum = 0;
            for (int k = -reach; k <= reach; k++) sum += row[(k + width) % width];
            for (int col = 0; col < width; col++)
            {
                map[start + col] = (float)(sum / (2 * reach + 1));
                sum += row[(col + reach + 1) % width] - row[(col - reach + width) % width];
            }
        }

        /// <summary>All craters, biggest first. The seas are younger than the highlands: few have hit them since.</summary>
        private static List<Crater> Craters(float[] sea, int width, int height)
        {
            var list = new List<Crater>();
            var rng = new Random(1969);
            for (int k = 0; k < 9000; k++)
            {
                double u = rng.NextDouble() * 2 - 1, lon = rng.NextDouble() * Pi * 2;
                float radius = Math.Min(5.5f, 0.24f * (float)Math.Pow(1 - rng.NextDouble(), -0.54)), chance = (float)rng.NextDouble();
                float lat = (float)Math.Asin(u);
                int at = Math.Min(height - 1, (int)((lat / Pi + 0.5f) * height)) * width + Math.Min(width - 1, (int)(lon / (Pi * 2) * width));
                if (sea[at] > 0.45f && chance > (radius < 0.6f ? 0.22f : 0.05f)) continue;
                bool young = rng.NextDouble() < 0.05 && radius < 1.2f;
                list.Add(Make(lat, (float)lon, radius, young ? 0.35f : 0, young ? radius * 7 : 0, k));
            }
            list.Sort((a, b) => b.radius.CompareTo(a.radius));
            for (int k = 0; k < Known.GetLength(0); k++)
                list.Add(Make(Known[k, 0] * Degree, Known[k, 1] * Degree, Known[k, 2], Known[k, 3], Known[k, 4], 50 + k));
            return list;
        }

        private static Crater Make(float lat, float lon, float radius, float bright, float rays, int seed)
        {
            var c = new Crater { lat = lat, radius = radius * Degree, bright = bright, rays = rays * Degree, seed = seed * 7.3f % 251 };
            Direction(lat, lon, out c.x, out c.y, out c.z);
            c.depth = c.radius * 0.36f / (1 + radius * 0.55f); // small ones are bowls, big ones flat plains with a rim
            return c;
        }

        private static void Stamp(in Crater c, float[] ground, float[] shine, int width, int height)
        {
            float reach = Math.Max(c.radius * 2.2f, c.rays);
            int from = Math.Max(0, (int)(((c.lat - reach) / Pi + 0.5f) * height)), to = Math.Min(height - 1, (int)(((c.lat + reach) / Pi + 0.5f) * height));
            // Directions along the ground at the crater, for the angle round it.
            float ex = -c.z, ez = c.x, e = (float)Math.Sqrt(ex * ex + ez * ez);
            if (e < 1e-4f) { ex = 1; ez = 0; } else { ex /= e; ez /= e; }
            float nx = -c.y * ez, ny = c.x * ez - c.z * ex, nz = c.y * ex; // up x east
            float middle = (float)Math.Atan2(c.z, c.x);
            for (int row = from; row <= to; row++)
            {
                float lat = ((row + 0.5f) / height - 0.5f) * Pi, cos = (float)Math.Cos(lat), sin = (float)Math.Sin(lat);
                float half = cos > reach * 1.2f ? Math.Min(Pi, reach * 1.6f / cos) : Pi;
                int first = (int)Math.Floor((middle - half) / (Pi * 2) * width), last = half >= Pi ? first + width - 1 : (int)Math.Ceiling((middle + half) / (Pi * 2) * width);
                for (int k = first; k <= last; k++)
                {
                    int col = (k % width + width) % width;
                    float lon = (col + 0.5f) / width * Pi * 2;
                    float dx = cos * (float)Math.Cos(lon) - c.x, dy = sin - c.y, dz = cos * (float)Math.Sin(lon) - c.z;
                    float d = (float)Math.Sqrt(dx * dx + dy * dy + dz * dz);
                    if (d > reach) continue;
                    int i = row * width + col;
                    float x = d / c.radius;
                    if (x < 2.2f)
                    {
                        // A floor, a wall up to the rim, and the slope of thrown-out rock outside.
                        float h = x < 1 ? -1 + 1.28f * Smooth((x - 0.35f) / 0.65f) : 0.28f * (float)Math.Exp(-(x - 1) * 3.6f);
                        if (x < 0.16f && c.radius > 1.1f * Degree) h += 0.45f * (1 - x / 0.16f); // the peak in the middle of big ones
                        ground[i] += c.depth * h;
                    }
                    if (c.bright <= 0) continue;
                    float glow = c.bright * (x < 1.1f ? 1 : (float)Math.Exp(-(x - 1.1f) * 0.9f));
                    if (c.rays > 0 && x > 1)
                    {
                        float angle = (float)Math.Atan2(dx * nx + dy * ny + dz * nz, dx * ex + dz * ez), far = d / c.rays;
                        float streak = Noise3D.Sample((float)Math.Cos(angle) * 6 + c.seed, (float)Math.Sin(angle) * 6, c.seed) * 0.6f
                                       + Noise3D.Sample((float)Math.Cos(angle) * 17, (float)Math.Sin(angle) * 17 + c.seed, 3) * 0.55f;
                        float patchy = 0.75f + 0.5f * Noise3D.Sample(dx * 40 + c.seed, dy * 40, dz * 40);
                        glow = Math.Max(glow, c.bright * 0.95f * Smooth((streak - 0.10f) / 0.35f) * (1 - far) * (float)Math.Sqrt(1 - far) * patchy);
                    }
                    shine[i] = Math.Max(shine[i], glow);
                }
            }
        }

        /// <summary>The globe's local space, as <see cref="EarthSurface"/>: x = middle of the side we see, y = north.</summary>
        private static void Direction(float lat, float lon, out float x, out float y, out float z)
        {
            float c = (float)Math.Cos(lat);
            x = c * (float)Math.Cos(lon);
            y = (float)Math.Sin(lat);
            z = c * (float)Math.Sin(lon);
        }

        private static float Mix(float a, float b, float t) => a + (b - a) * t;

        private static float Smooth(float t)
        {
            t = t < 0 ? 0 : t > 1 ? 1 : t;
            return t * t * (3 - 2 * t);
        }

        private static byte ToByte(float v) => (byte)Math.Max(0, Math.Min(255, (int)(v * 255 + 0.5f)));
    }
}
