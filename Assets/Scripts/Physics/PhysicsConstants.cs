using System;

namespace Orbital.Physics
{
    /// <summary>
    /// The real Earth in game units: distances in Earth radii, time in game seconds. Only time is compressed: one
    /// sidereal day is <see cref="earthRotationPeriod"/> game seconds, and gravity follows from that, so every period,
    /// speed ratio and altitude is the real one (a LEO orbit takes ~10 s, a GEO orbit exactly one Earth turn).
    /// </summary>
    [Serializable]
    public struct PhysicsConstants
    {
        // The real Earth (WGS-84 / EGM-96).
        public const double EarthRadiusKm = 6378.137;
        public const double EarthMuKm = 398600.4418;
        public const double SiderealDaySeconds = 86164.0905;
        public const double EarthJ2 = 1.08262668e-3;

        /// <summary>Gravitational parameter (Earth radii^3 / s^2).</summary>
        public double mu;
        public double earthRadius;
        /// <summary>Objects that come down to this radius burn up.</summary>
        public double reentryRadius;
        /// <summary>Oblateness coefficient.</summary>
        public double j2;
        /// <summary>Drag: a circular orbit sinks at dragStrength x air density (kg/m^3) x sqrt(mu a).</summary>
        public double dragStrength;
        /// <summary>Sidereal rotation period of the Earth (game seconds).</summary>
        public double earthRotationPeriod;
        /// <summary>Game velocity unit in km/s.</summary>
        public double kmPerSecondPerUnit;

        public double EarthRotationRate => 2 * Math.PI / earthRotationPeriod;

        /// <summary>The real Earth with a sidereal day of <paramref name="day"/> game seconds.</summary>
        public static PhysicsConstants RealEarth(double day)
        {
            double timeScale = SiderealDaySeconds / day; // real seconds per game second
            return new PhysicsConstants
            {
                mu = EarthMuKm * timeScale * timeScale / (EarthRadiusKm * EarthRadiusKm * EarthRadiusKm),
                earthRadius = 1, j2 = EarthJ2, earthRotationPeriod = day, kmPerSecondPerUnit = EarthRadiusKm / timeScale
            };
        }

        /// <summary>Altitude (km) of radius <paramref name="r"/>.</summary>
        public static double AltitudeKm(double r) => (r - 1) * EarthRadiusKm;
    }
}
