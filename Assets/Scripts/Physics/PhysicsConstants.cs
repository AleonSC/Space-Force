using System;

namespace Orbital.Physics
{
    /// <summary>
    /// Physical constants of the game's compressed solar system: real laws, game-scaled numbers.
    /// Distances in Earth radii, time in game seconds (a LEO orbit takes ~10 s, GEO one Earth day of 138 s).
    /// </summary>
    [Serializable]
    public struct PhysicsConstants
    {
        /// <summary>Gravitational parameter (Earth radii^3 / s^2).</summary>
        public double mu;
        public double earthRadius;
        /// <summary>Objects whose periapsis drops below this burn up.</summary>
        public double reentryRadius;
        /// <summary>Oblateness coefficient (compressed for gameplay: real Earth is 1.08e-3).</summary>
        public double j2;
        /// <summary>Atmosphere: density(r) = exp(-(r - earthRadius) / scaleHeight), times dragStrength.</summary>
        public double scaleHeight;
        public double dragStrength;
        /// <summary>Sidereal rotation period of the Earth (game seconds).</summary>
        public double earthRotationPeriod;
        /// <summary>Game velocity unit to km/s, for the breakup model's energy thresholds.</summary>
        public double kmPerSecondPerUnit;

        public double EarthRotationRate => 2 * Math.PI / earthRotationPeriod;
    }
}
