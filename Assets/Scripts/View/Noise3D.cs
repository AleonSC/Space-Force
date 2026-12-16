using System;

namespace Orbital.View
{
    /// <summary>
    /// Improved Perlin gradient noise in 3D (pure C#, thread-safe, deterministic), with fBm and ridged
    /// variants. Sampling on the unit sphere gives seam-free planet textures.
    /// </summary>
    public static class Noise3D
    {
        private static readonly int[] P = BuildPermutation(1337);

        private static int[] BuildPermutation(int seed)
        {
            var p = new int[256];
            for (int i = 0; i < 256; i++) p[i] = i;
            var rng = new Random(seed);
            for (int i = 255; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (p[i], p[j]) = (p[j], p[i]);
            }
            var perm = new int[512];
            for (int i = 0; i < 512; i++) perm[i] = p[i & 255];
            return perm;
        }

        /// <summary>Noise in [-1, 1] (roughly).</summary>
        public static float Sample(float x, float y, float z)
        {
            int xi = FastFloor(x), yi = FastFloor(y), zi = FastFloor(z);
            float xf = x - xi, yf = y - yi, zf = z - zi;
            xi &= 255; yi &= 255; zi &= 255;
            float u = Fade(xf), v = Fade(yf), w = Fade(zf);
            int a = P[xi] + yi, aa = P[a] + zi, ab = P[a + 1] + zi;
            int b = P[xi + 1] + yi, ba = P[b] + zi, bb = P[b + 1] + zi;
            float x1 = Lerp(Grad(P[aa], xf, yf, zf), Grad(P[ba], xf - 1, yf, zf), u);
            float x2 = Lerp(Grad(P[ab], xf, yf - 1, zf), Grad(P[bb], xf - 1, yf - 1, zf), u);
            float y1 = Lerp(x1, x2, v);
            x1 = Lerp(Grad(P[aa + 1], xf, yf, zf - 1), Grad(P[ba + 1], xf - 1, yf, zf - 1), u);
            x2 = Lerp(Grad(P[ab + 1], xf, yf - 1, zf - 1), Grad(P[bb + 1], xf - 1, yf - 1, zf - 1), u);
            float y2 = Lerp(x1, x2, v);
            return Lerp(y1, y2, w);
        }

        /// <summary>Fractal Brownian motion, about [-1, 1].</summary>
        public static float Fbm(float x, float y, float z, int octaves, float lacunarity = 2.03f, float gain = 0.5f)
        {
            float sum = 0, amp = 1, norm = 0;
            for (int o = 0; o < octaves; o++)
            {
                sum += Sample(x, y, z) * amp;
                norm += amp;
                amp *= gain;
                x *= lacunarity; y *= lacunarity; z *= lacunarity;
            }
            return sum / norm;
        }

        /// <summary>Ridged multifractal in [0, 1]: sharp crests, for mountain ranges.</summary>
        public static float Ridged(float x, float y, float z, int octaves)
        {
            float sum = 0, amp = 0.5f, norm = 0, weight = 1;
            for (int o = 0; o < octaves; o++)
            {
                float n = 1 - Math.Abs(Sample(x, y, z));
                n *= n * weight;
                weight = Math.Min(1, n * 2);
                sum += n * amp;
                norm += amp;
                amp *= 0.5f;
                x *= 2.1f; y *= 2.1f; z *= 2.1f;
            }
            return sum / norm;
        }

        private static int FastFloor(float f) => f >= 0 ? (int)f : (int)f - 1;
        private static float Fade(float t) => t * t * t * (t * (t * 6 - 15) + 10);
        private static float Lerp(float a, float b, float t) => a + t * (b - a);

        private static float Grad(int hash, float x, float y, float z)
        {
            int h = hash & 15;
            float u = h < 8 ? x : y;
            float v = h < 4 ? y : (h == 12 || h == 14 ? x : z);
            return ((h & 1) == 0 ? u : -u) + ((h & 2) == 0 ? v : -v);
        }
    }
}
