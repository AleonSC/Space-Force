using System;

namespace Orbital.Physics
{
    /// <summary>
    /// Air density of the real upper atmosphere: the piecewise-exponential model used for orbit lifetimes (Vallado,
    /// table 8-4, from CIRA-72). Density falls a million-fold between 130 and 800 km, so an orbit sinks slowly up high
    /// and plunges at the end.
    /// </summary>
    public static class Atmosphere
    {
        /// <summary>Altitude (km) above which drag is ignored: from here an orbit outlives any game.</summary>
        public const double TopKm = 2200;

        // Base altitude (km), density there (kg/m^3), scale height above it (km).
        private static readonly double[] Base = { 100, 110, 120, 130, 140, 150, 180, 200, 250, 300, 350, 400, 450, 500, 600, 700, 800, 900, 1000 };
        private static readonly double[] Rho = { 5.297e-7, 9.661e-8, 2.438e-8, 8.484e-9, 3.845e-9, 2.070e-9, 5.464e-10, 2.789e-10, 7.248e-11,
            2.418e-11, 9.518e-12, 3.725e-12, 1.585e-12, 6.967e-13, 1.454e-13, 3.614e-14, 1.170e-14, 5.245e-15, 3.019e-15 };
        private static readonly double[] Scale = { 5.877, 7.263, 9.473, 12.636, 16.149, 22.523, 29.740, 37.105, 45.546,
            53.628, 53.298, 58.515, 60.828, 63.822, 71.835, 88.667, 124.64, 181.05, 268.00 };

        private static int Layer(double km)
        {
            int i = Base.Length - 1;
            while (i > 0 && km < Base[i]) i--;
            return i;
        }

        /// <summary>Density (kg/m^3) at <paramref name="km"/> altitude; zero above <see cref="TopKm"/>.</summary>
        public static double Density(double km)
        {
            if (km > TopKm) return 0;
            int i = Layer(km);
            return Rho[i] * Math.Exp(-(Math.Max(km, Base[0]) - Base[i]) / Scale[i]);
        }

        /// <summary>Height (km) over which the density falls by a factor e.</summary>
        public static double ScaleHeight(double km) => Scale[Layer(km)];
    }
}
