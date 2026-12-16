using System;

namespace Orbital.Physics
{
    /// <summary>Orbital mechanics helpers: drag, transfers, launch geometry, conjunction geometry.</summary>
    public static class OrbitMath
    {
        public static double CircularSpeed(double r, in PhysicsConstants k) => Math.Sqrt(k.mu / r);

        /// <summary>Vis-viva: speed at radius r on an orbit of semi-major axis a.</summary>
        public static double VisViva(double r, double a, in PhysicsConstants k) => Math.Sqrt(k.mu * (2 / r - 1 / a));

        public static double Period(double a, in PhysicsConstants k) => 2 * Math.PI * Math.Sqrt(a * a * a / k.mu);

        /// <summary>Top of the modelled atmosphere (7 scale heights): no drag above it.</summary>
        public static double AtmosphereTop(in PhysicsConstants k) => k.earthRadius + 7 * k.scaleHeight;

        /// <summary>
        /// Retrograde burn at the object's current position: afterwards that point is the apoapsis and the
        /// periapsis is <paramref name="targetPeriapsis"/>. The object does not move, only its velocity changes.
        /// </summary>
        public static OrbitalElements RetroBurn(in OrbitalElements el, double t, double targetPeriapsis, in PhysicsConstants k)
        {
            el.StateAt(t, k, out Vec3d p, out Vec3d v);
            double r = p.Length;
            Vec3d radial = p / r;
            Vec3d horizontal = (v - radial * Vec3d.Dot(v, radial)).Normalized;
            if (horizontal.SqrLength < 0.5) horizontal = Vec3d.Cross(el.Normal(t), radial).Normalized;
            double rp = Math.Min(targetPeriapsis, r * 0.999);
            double speed = Math.Sqrt(k.mu * 2 * rp / (r * (r + rp)));
            return OrbitalElements.FromState(p, horizontal * speed, t, k);
        }

        /// <summary>Relative atmospheric density; zero above 7 scale heights (exosphere: MEO and GEO never decay).</summary>
        public static double Density(double r, in PhysicsConstants k)
        {
            double h = (r - k.earthRadius) / k.scaleHeight;
            return h > 7 ? 0 : Math.Exp(-h);
        }

        /// <summary>
        /// Orbit-averaged drag decay of a semi-major axis, |da/dt|. Drag acts mostly near periapsis, so for
        /// eccentric orbits the density there is weighted by the fraction of the orbit spent within a scale
        /// height of it. <paramref name="ballistic"/> scales by area-to-mass (fragments high, stages low).
        /// </summary>
        public static double DecayRate(double a, double e, double ballistic, in PhysicsConstants k)
        {
            double rp = a * (1 - e);
            double rho = Density(rp, k);
            double frac = e < 1e-4 ? 1 : Math.Min(1, Math.Sqrt(k.scaleHeight / (2 * Math.PI * a * e)));
            return k.dragStrength * ballistic * rho * frac * Math.Sqrt(k.mu * a);
        }

        /// <summary>
        /// Applies drag for dt: apoapsis comes down first (circularisation), then the whole orbit sinks.
        /// Returns false if the periapsis is now inside the reentry radius.
        /// </summary>
        public static bool ApplyDrag(ref OrbitalElements el, double t, double dt, double ballistic, in PhysicsConstants k)
        {
            double rate = DecayRate(el.a, el.e, ballistic, k) * dt;
            if (rate < 1e-12) return el.Periapsis > k.reentryRadius;
            double ra = el.Apoapsis, rp = el.Periapsis;
            if (ra - rp > 1e-4)
            {
                ra -= 1.8 * rate;
                rp -= 0.2 * rate;
                if (ra < rp) ra = rp;
            }
            else
            {
                ra -= rate;
                rp -= rate;
            }
            double a = 0.5 * (ra + rp);
            double e = (ra - rp) / (ra + rp);
            el.Reset(t, a, e, k);
            return rp > k.reentryRadius;
        }

        /// <summary>Residence-time removal rate for small debris in a band centred at r of thickness dr.</summary>
        public static double BandDragRemovalRate(double r, double thickness, double ballistic, in PhysicsConstants k) =>
            DecayRate(r, 0, ballistic, k) / thickness;

        // ------------------------------------------------------------------ transfers and launches

        /// <summary>Hohmann transfer from a circular orbit r1 to r2: both burns and the coast time.</summary>
        public static void Hohmann(double r1, double r2, in PhysicsConstants k, out double dv1, out double dv2, out double time)
        {
            double a = 0.5 * (r1 + r2);
            dv1 = VisViva(r1, a, k) - CircularSpeed(r1, k);
            dv2 = CircularSpeed(r2, k) - VisViva(r2, a, k);
            time = Math.PI * Math.Sqrt(a * a * a / k.mu);
        }

        /// <summary>
        /// Total delta-v to put a payload on a circular orbit of radius <paramref name="target"/> and inclination
        /// <paramref name="inc"/> from a site at <paramref name="latitude"/>: ascent to the parking radius at the
        /// transfer's perigee speed (gravity/drag losses added), minus the Earth's rotation along the launch
        /// azimuth (cos i of the equatorial speed), plus the circularisation burn.
        /// </summary>
        public static double LaunchDeltaV(double parking, double target, double inc, double latitude, double losses,
            in PhysicsConstants k)
        {
            double a = 0.5 * (parking + target);
            double perigeeSpeed = VisViva(parking, a, k);
            double rotation = k.EarthRotationRate * k.earthRadius * Math.Cos(inc);
            double circularise = CircularSpeed(target, k) - VisViva(target, a, k);
            _ = latitude; // inclination must be >= latitude; the rotation gain along the azimuth is cos(i) * v_eq
            return perigeeSpeed - rotation + losses + Math.Max(0, circularise);
        }

        /// <summary>Lowest inclination reachable from a site (a launch due east).</summary>
        public static double MinInclination(double latitude) => Math.Abs(latitude);

        /// <summary>
        /// Plane of a launch from a site at <paramref name="latitude"/> / <paramref name="siteLongitude"/>
        /// (inertial) into inclination <paramref name="inc"/> on the ascending pass: the node and the site's
        /// argument of latitude.
        /// </summary>
        public static void LaunchPlane(double latitude, double siteLongitude, double inc, out double raan, out double u0)
        {
            double s = Math.Sin(latitude) / Math.Max(1e-6, Math.Sin(inc));
            u0 = Math.Asin(Math.Max(-1, Math.Min(1, s)));
            raan = siteLongitude - Math.Atan2(Math.Cos(inc) * Math.Sin(u0), Math.Cos(u0));
        }

        /// <summary>Point on a circular orbit plane at argument of latitude u, radius r.</summary>
        public static Vec3d PlanePoint(double raan, double inc, double u, double r)
        {
            OrbitalElements.Rotation(raan, inc, u, out Vec3d P, out _);
            return P * r;
        }

        /// <summary>Prograde unit direction on a circular orbit plane at argument of latitude u.</summary>
        public static Vec3d PlaneDirection(double raan, double inc, double u)
        {
            OrbitalElements.Rotation(raan, inc, u, out _, out Vec3d Q);
            return Q;
        }

        /// <summary>Launch site position (inertial) at time t: the Earth turns under it.</summary>
        public static Vec3d SitePosition(double latitude, double longitude0, double t, in PhysicsConstants k)
        {
            double lon = longitude0 + k.EarthRotationRate * t;
            return new Vec3d(Math.Cos(latitude) * Math.Cos(lon), Math.Cos(latitude) * Math.Sin(lon), Math.Sin(latitude)) * k.earthRadius;
        }

        public static double SiteLongitude(double longitude0, double t, in PhysicsConstants k) =>
            longitude0 + k.EarthRotationRate * t;

        // ------------------------------------------------------------------ conjunctions

        /// <summary>
        /// Closest approach of two objects moving in straight lines over [0, dt] (positions p at 0, velocities as
        /// displacement / dt). Returns the minimum distance and the time it occurs.
        /// </summary>
        public static double ClosestApproach(Vec3d p1a, Vec3d p1b, Vec3d p2a, Vec3d p2b, double dt, out double tMin)
        {
            Vec3d d0 = p2a - p1a;
            Vec3d dv = (p2b - p2a) - (p1b - p1a); // relative displacement over the step
            double vv = dv.SqrLength;
            double s = vv > 1e-18 ? -Vec3d.Dot(d0, dv) / vv : 0;
            if (s < 0) s = 0; else if (s > 1) s = 1;
            tMin = s * dt;
            return (d0 + dv * s).Length;
        }

        /// <summary>
        /// Mean relative speed between two circular orbits of radius r with inclinations i1, i2 and random nodes,
        /// averaged over the node difference (crossing angle theta: v_rel = 2 v sin(theta / 2)), with a floor for
        /// the eccentricity spread of real debris.
        /// </summary>
        public static double MeanRelativeSpeedFactor(double i1, double i2, double floor)
        {
            const int Samples = 64;
            double sum = 0;
            for (int s = 0; s < Samples; s++)
            {
                double dO = (s + 0.5) * 2 * Math.PI / Samples;
                double cosTheta = Math.Cos(i1) * Math.Cos(i2) + Math.Sin(i1) * Math.Sin(i2) * Math.Cos(dO);
                double theta = Math.Acos(Math.Max(-1, Math.Min(1, cosTheta)));
                sum += Math.Max(floor, 2 * Math.Sin(theta / 2));
            }
            return sum / Samples;
        }
    }
}
