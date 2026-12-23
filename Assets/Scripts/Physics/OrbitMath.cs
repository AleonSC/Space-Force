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

        /// <summary>Radius above which there is no drag worth modelling.</summary>
        public const double AtmosphereTop = 1 + Atmosphere.TopKm / PhysicsConstants.EarthRadiusKm;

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

        /// <summary>Below this altitude (km) nothing orbits: orbital drag takes the air as no denser than here.</summary>
        private const double LowestOrbitKm = 100;

        /// <summary>Air density (kg/m^3) at radius r, for things in orbit.</summary>
        public static double Density(double r) => Atmosphere.Density(Math.Max(LowestOrbitKm, PhysicsConstants.AltitudeKm(r)));

        // 12-point Gauss-Legendre rule on [0, 1].
        private static readonly double[] GaussX = { 0.009219682876640375, 0.047941371814762573, 0.115048662902847656, 0.206341022856691276, 0.316084250500909904, 0.437383295744265543,
            0.562616704255734457, 0.683915749499090096, 0.793658977143308724, 0.884951337097152344, 0.952058628185237427, 0.990780317123359625 };
        private static readonly double[] GaussW = { 0.023587668193255914, 0.053469662997659215, 0.080039164271673113, 0.101583713361532961, 0.116746268269177404, 0.124573522906701393,
            0.124573522906701393, 0.116746268269177404, 0.101583713361532961, 0.080039164271673113, 0.053469662997659215, 0.023587668193255914 };

        /// <summary>
        /// Drag averaged over one orbit (Gauss's equations with the drag force along the velocity, integrated over the
        /// eccentric anomaly): da/dt and de/dt. Nearly all of it acts around periapsis, so an eccentric orbit loses its
        /// apoapsis first and sinks as a whole only once it is round. <paramref name="ballistic"/> scales by
        /// area-to-mass (fragments high, stages low).
        /// </summary>
        public static void DragRates(double a, double e, double ballistic, in PhysicsConstants k, out double da, out double de)
        {
            double b = k.dragStrength * ballistic;
            if (e < 1e-6)
            {
                da = -b * Density(a) * Math.Sqrt(k.mu * a);
                de = 0;
                return;
            }
            // r - rp = a e (1 - cos E): stop where the air is e^-25 of that at periapsis.
            double scale = Atmosphere.ScaleHeight(Math.Max(LowestOrbitKm, PhysicsConstants.AltitudeKm(a * (1 - e)))) / PhysicsConstants.EarthRadiusKm;
            double c0 = 1 - 25 * scale / (a * e);
            double span = c0 <= -1 ? Math.PI : Math.Acos(c0);
            double ia = 0, ie = 0;
            for (int i = 0; i < GaussX.Length; i++)
            {
                double c = Math.Cos(span * GaussX[i]);
                double q = Math.Sqrt((1 + e * c) / (1 - e * c));
                double w = GaussW[i] * Density(a * (1 - e * c)) * q;
                ia += w * (1 + e * c);
                ie += w * c;
            }
            da = -b * Math.Sqrt(k.mu * a) * ia * span / Math.PI;
            de = -b * Math.Sqrt(k.mu / a) * (1 - e * e) * ie * span / Math.PI;
        }

        /// <summary>
        /// Applies drag for dt. Returns false once the periapsis is inside the reentry radius: from there the object
        /// simply flies down its orbit and burns up on that pass.
        /// </summary>
        public static bool ApplyDrag(ref OrbitalElements el, double t, double dt, double ballistic, in PhysicsConstants k)
        {
            if (el.Periapsis <= k.reentryRadius) return false;
            if (ballistic <= 0) return true;
            DragRates(el.a, el.e, ballistic, k, out double da, out double de);
            if (-da * dt < 1e-12) return true;
            // An orbital average means nothing for losses faster than an orbit: let it take about one turn to come down.
            double limit = (el.a - k.earthRadius) / el.Period;
            double f = -da > limit ? limit / -da : 1;
            el.Reset(t, el.a + da * f * dt, el.e + de * f * dt, k);
            return el.Periapsis > k.reentryRadius;
        }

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
        /// Delta-v from the launch pad onto an orbit through the parking radius at <paramref name="speed"/> and
        /// inclination <paramref name="inc"/>: the Earth's rotation carries the pad along (fully used only by a launch
        /// due east), and climbing costs gravity and drag losses.
        /// </summary>
        public static double AscentDeltaV(double speed, double inc, double latitude, double losses, in PhysicsConstants k)
        {
            double pad = k.EarthRotationRate * k.earthRadius * Math.Cos(latitude);
            double along = Math.Max(-1, Math.Min(1, Math.Cos(inc) / Math.Max(1e-9, Math.Cos(latitude)))); // sine of the launch azimuth
            return Math.Sqrt(Math.Max(0, speed * speed + pad * pad - 2 * speed * pad * along)) + losses;
        }

        /// <summary>
        /// Total delta-v to put a payload on a circular orbit of radius <paramref name="target"/> from a site at
        /// <paramref name="latitude"/>: ascent onto a transfer orbit in inclination <paramref name="inc"/>, then one
        /// burn at its apogee that makes the orbit round and turns its plane by <paramref name="planeChange"/> radians.
        /// </summary>
        public static double LaunchDeltaV(double parking, double target, double inc, double latitude, double losses,
            in PhysicsConstants k, double planeChange = 0)
        {
            double a = 0.5 * (parking + target);
            return AscentDeltaV(VisViva(parking, a, k), inc, latitude, losses, k) +
                   PlaneChange(VisViva(target, a, k), CircularSpeed(target, k), planeChange);
        }

        /// <summary>Delta-v of one burn from speed v1 to v2 with <paramref name="angle"/> between the two directions.</summary>
        public static double PlaneChange(double v1, double v2, double angle) =>
            Math.Sqrt(Math.Max(0, v1 * v1 + v2 * v2 - 2 * v1 * v2 * Math.Cos(angle)));

        /// <summary>Lowest inclination reachable from a site (a launch due east).</summary>
        public static double MinInclination(double latitude) => Math.Abs(latitude);

        /// <summary>
        /// Plane of a launch from a site at <paramref name="latitude"/> / <paramref name="siteLongitude"/>
        /// (inertial) into inclination <paramref name="inc"/>, on the northbound (<paramref name="ascending"/>) or the
        /// southbound pass: the node and the site's argument of latitude.
        /// </summary>
        public static void LaunchPlane(double latitude, double siteLongitude, double inc, out double raan, out double u0, bool ascending = true)
        {
            double s = Math.Sin(latitude) / Math.Max(1e-6, Math.Sin(inc));
            u0 = Math.Asin(Math.Max(-1, Math.Min(1, s)));
            if (!ascending) u0 = Math.PI - u0;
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

        /// <summary>Seconds from apoapsis down to radius <paramref name="r"/> (half an orbit if it never gets that low).</summary>
        public static double TimeFromApoapsis(in OrbitalElements el, double r)
        {
            double half = Math.PI / el.meanMotion;
            if (r >= el.Apoapsis || el.e < 1e-9) return 0;
            if (r <= el.Periapsis) return half;
            double E = Math.Acos(Math.Max(-1, Math.Min(1, (1 - r / el.a) / el.e)));
            return half - (E - el.e * Math.Sin(E)) / el.meanMotion;
        }

        /// <summary>Angle from the periapsis at which an orbit, on its way out, crosses radius <paramref name="r"/>.</summary>
        public static double TrueAnomaly(double a, double e, double r) =>
            Math.Acos(Math.Max(-1, Math.Min(1, (a * (1 - e * e) / r - 1) / e)));

        /// <summary>
        /// Apogee of the orbit that climbs from its perigee <paramref name="perigee"/> to radius <paramref name="r"/> in
        /// <paramref name="time"/> seconds: r itself for the slowest way there, ever further out for quicker ones.
        /// </summary>
        public static double ApogeeFor(double perigee, double r, double time, in PhysicsConstants k)
        {
            double low = r, high = r * 200; // beyond that it hardly gets any quicker
            for (int i = 0; i < 80; i++)
            {
                double mid = 0.5 * (low + high);
                var el = new OrbitalElements { a = 0.5 * (perigee + mid), e = (mid - perigee) / (mid + perigee) };
                el.meanMotion = Math.Sqrt(k.mu / (el.a * el.a * el.a));
                if (Math.PI / el.meanMotion - TimeFromApoapsis(el, r) > time) low = mid; else high = mid;
            }
            return 0.5 * (low + high);
        }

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
