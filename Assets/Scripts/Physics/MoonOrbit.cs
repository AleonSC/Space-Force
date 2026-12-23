using System;

namespace Orbital.Physics
{
    /// <summary>
    /// The real Moon in game units: its size, gravity and distance, moving round the Earth on its mean Keplerian orbit
    /// and always turning the same side to us. (Left out: the Sun's pull, which slowly turns that orbit, and the
    /// 6.7 degrees between the Moon's axis and the normal of its orbit.)
    /// </summary>
    public sealed class MoonOrbit
    {
        public const double RadiusKm = 1737.4, MuKm = 4902.800, DistanceKm = 384399, Eccentricity = 0.0549;
        /// <summary>Tilt of the Moon's orbit to the Earth's equator: 18.3 to 28.6 degrees over 18.6 years. This is 1969's.</summary>
        public const double InclinationDegrees = 28.6;
        /// <summary>Inside this distance (km) the Moon's gravity decides where a ship goes, outside it the Earth's.</summary>
        public const double SphereOfInfluenceKm = 66100;

        // Where the orbit's node and the Moon are when a game starts: in sight above the Earth from the opening view.
        private const double Node = 209.5 * Math.PI / 180, StartAnomaly = -48 * Math.PI / 180;

        private readonly PhysicsConstants _k;
        private readonly OrbitalElements _orbit;

        /// <summary>Radius, sphere of influence (Earth radii) and gravitational parameter of the Moon.</summary>
        public double Radius { get; } = RadiusKm / PhysicsConstants.EarthRadiusKm;
        public double SphereOfInfluence { get; } = SphereOfInfluenceKm / PhysicsConstants.EarthRadiusKm;
        public double Mu { get; }

        /// <summary>One turn round the Earth, and round itself (game seconds).</summary>
        public double Period => _orbit.Period;
        /// <summary>Furthest the Moon gets from the Earth.</summary>
        public double Apogee => _orbit.Apoapsis;

        public MoonOrbit(in PhysicsConstants k)
        {
            Mu = k.mu * MuKm / PhysicsConstants.EarthMuKm;
            _k = k;
            _k.mu = k.mu + Mu; // it is heavy enough to pull the Earth along
            _k.j2 = 0;
            _orbit = new OrbitalElements
            {
                a = DistanceKm / PhysicsConstants.EarthRadiusKm, e = Eccentricity, i = InclinationDegrees * Math.PI / 180,
                raan = Node, m0 = StartAnomaly
            };
            _orbit.UpdateRates(_k);
        }

        public void StateAt(double t, out Vec3d position, out Vec3d velocity) => _orbit.StateAt(t, _k, out position, out velocity);

        public Vec3d PositionAt(double t) => _orbit.PositionAt(t, _k);

        /// <summary>
        /// The Moon's own axes at time t: <paramref name="x"/> points out of the middle of the side we see, <paramref name="z"/>
        /// is north. It turns steadily while it speeds up and slows down along its orbit, so from the Earth it rocks a little.
        /// </summary>
        public void Axes(double t, out Vec3d x, out Vec3d y, out Vec3d z)
        {
            OrbitalElements.Rotation(_orbit.raan, _orbit.i, _orbit.MeanAnomalyAt(t), out Vec3d p, out Vec3d q);
            x = -p;
            y = -q;
            z = Vec3d.Cross(x, y);
        }

        /// <summary>Direction from the Moon's centre to a place on its surface (radians, east positive) at time t.</summary>
        public Vec3d SiteDirection(double latitude, double longitude, double t)
        {
            Axes(t, out Vec3d x, out Vec3d y, out Vec3d z);
            double c = Math.Cos(latitude);
            return x * (c * Math.Cos(longitude)) + y * (c * Math.Sin(longitude)) + z * Math.Sin(latitude);
        }
    }
}
