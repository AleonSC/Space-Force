using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Visual-only gravity model. Earth sits at the world origin with gravitational parameter <see cref="Mu"/>,
    /// so ring speeds obey Kepler's third law (T = 2*pi*sqrt(r^3/mu)): LEO ~9 s per orbit, MEO ~17 s, GEO ~28 s.
    /// Debris, fragments, spent stages and dead satellites are all integrated with this same field, so
    /// anything given a kick ends up on a real ellipse, or falls back and burns up in the atmosphere.
    /// </summary>
    public static class OrbitalMechanics
    {
        public const float Mu = 3.6f;
        public const float EarthRadius = 1.2f;
        /// <summary>Bodies below this radius feel drag and heat up (reentry).</summary>
        public const float AtmosphereRadius = 1.45f;

        public static float AngularSpeed(float radius) => Mathf.Sqrt(Mu / (radius * radius * radius));

        public static float CircularSpeed(float radius) => Mathf.Sqrt(Mu / radius);

        public static Vector2 Gravity(Vector2 p)
        {
            float r2 = Mathf.Max(p.sqrMagnitude, 0.01f);
            float r = Mathf.Sqrt(r2);
            return p * (-Mu / (r2 * r));
        }

        public static Vector2 Polar(float angle, float radius) =>
            new Vector2(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);

        /// <summary>Unit vector in the direction of (counter-clockwise) orbital motion at polar angle a.</summary>
        public static Vector2 Prograde(float angle) => new Vector2(-Mathf.Sin(angle), Mathf.Cos(angle));

        /// <summary>Circular-orbit velocity at a position (counter-clockwise).</summary>
        public static Vector2 CircularVelocity(Vector2 p)
        {
            float r = p.magnitude;
            if (r < 1e-4f) return Vector2.zero;
            return new Vector2(-p.y, p.x) / r * CircularSpeed(r);
        }

        public static Vector2 Rotate(Vector2 v, float radians)
        {
            float c = Mathf.Cos(radians), s = Mathf.Sin(radians);
            return new Vector2(v.x * c - v.y * s, v.x * s + v.y * c);
        }

        public static float AngleDeg(Vector2 v) => Mathf.Atan2(v.y, v.x) * Mathf.Rad2Deg;
    }
}
