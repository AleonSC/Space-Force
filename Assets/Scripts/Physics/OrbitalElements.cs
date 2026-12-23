using System;

namespace Orbital.Physics
{
    /// <summary>
    /// Classical Keplerian elements with secular J2 rates. Angles in radians, distances in Earth radii, time in
    /// game seconds. The orbit is exact two-body motion; J2 rotates the node and periapsis and shifts the mean
    /// motion linearly in time from <see cref="epoch"/>. Drag is applied by re-epoching (see <see cref="Reset"/>).
    /// </summary>
    [Serializable]
    public struct OrbitalElements
    {
        /// <summary>Semi-major axis.</summary>
        public double a;
        public double e;
        /// <summary>Inclination (0 = prograde equatorial, &gt; 90 deg retrograde).</summary>
        public double i;
        /// <summary>Right ascension of the ascending node at epoch.</summary>
        public double raan;
        /// <summary>Argument of periapsis at epoch.</summary>
        public double argp;
        /// <summary>Mean anomaly at epoch.</summary>
        public double m0;
        public double epoch;
        // Secular rates (rad/s), cached from J2 whenever the shape changes.
        public double raanDot, argpDot, meanMotion;

        /// <summary>Anything more stretched than this has all but escaped the Earth.</summary>
        public const double MaxEccentricity = 0.98;

        public double Periapsis => a * (1 - e);
        public double Apoapsis => a * (1 + e);

        public double Period => 2 * Math.PI / meanMotion;

        /// <summary>Recomputes mean motion and the J2 secular rates for the current shape.</summary>
        public void UpdateRates(in PhysicsConstants k)
        {
            double n = Math.Sqrt(k.mu / (a * a * a));
            double p = a * (1 - e * e);
            double f = k.j2 * (k.earthRadius / p) * (k.earthRadius / p);
            double ci = Math.Cos(i);
            raanDot = -1.5 * n * f * ci;
            argpDot = 0.75 * n * f * (5 * ci * ci - 1);
            meanMotion = n * (1 + 0.75 * f * Math.Sqrt(1 - e * e) * (3 * ci * ci - 1));
        }

        public double MeanAnomalyAt(double t) => m0 + meanMotion * (t - epoch);
        public double RaanAt(double t) => raan + raanDot * (t - epoch);
        public double ArgpAt(double t) => argp + argpDot * (t - epoch);

        /// <summary>Position and velocity at time <paramref name="t"/>.</summary>
        public void StateAt(double t, in PhysicsConstants k, out Vec3d pos, out Vec3d vel)
        {
            double M = MeanAnomalyAt(t);
            double E = Kepler.SolveEccentric(M, e);
            double cosE = Math.Cos(E), sinE = Math.Sin(E);
            double sq = Math.Sqrt(1 - e * e);
            // Perifocal frame.
            double xp = a * (cosE - e), yp = a * sq * sinE;
            double r = a * (1 - e * cosE);
            double vfac = Math.Sqrt(k.mu * a) / r;
            double vxp = -vfac * sinE, vyp = vfac * sq * cosE;
            Rotation(RaanAt(t), i, ArgpAt(t), out Vec3d P, out Vec3d Q);
            pos = P * xp + Q * yp;
            vel = P * vxp + Q * vyp;
        }

        public Vec3d PositionAt(double t, in PhysicsConstants k)
        {
            StateAt(t, k, out Vec3d p, out _);
            return p;
        }

        /// <summary>Perifocal basis vectors P (to periapsis) and Q (90 deg ahead in the orbit plane).</summary>
        public static void Rotation(double raan, double inc, double argp, out Vec3d P, out Vec3d Q)
        {
            double cO = Math.Cos(raan), sO = Math.Sin(raan), ci = Math.Cos(inc), si = Math.Sin(inc);
            double cw = Math.Cos(argp), sw = Math.Sin(argp);
            P = new Vec3d(cO * cw - sO * sw * ci, sO * cw + cO * sw * ci, sw * si);
            Q = new Vec3d(-cO * sw - sO * cw * ci, -sO * sw + cO * cw * ci, cw * si);
        }

        /// <summary>Orbit normal (angular momentum direction).</summary>
        public Vec3d Normal(double t)
        {
            double O = RaanAt(t);
            return new Vec3d(Math.Sin(i) * Math.Sin(O), -Math.Sin(i) * Math.Cos(O), Math.Cos(i));
        }

        /// <summary>Elements from a state vector at time <paramref name="t"/> (which becomes the epoch).</summary>
        public static OrbitalElements FromState(Vec3d r, Vec3d v, double t, in PhysicsConstants k)
        {
            double mu = k.mu;
            Vec3d h = Vec3d.Cross(r, v);
            double rl = r.Length, hl = h.Length;
            Vec3d nVec = new Vec3d(-h.y, h.x, 0); // node vector = z x h
            Vec3d eVec = Vec3d.Cross(v, h) / mu - r / rl;
            double e = eVec.Length;
            double energy = v.SqrLength / 2 - mu / rl;
            double a = -mu / (2 * energy);
            double inc = Math.Acos(Clamp(h.z / hl));
            double nl = nVec.Length;

            double raan = nl > 1e-12 ? Math.Atan2(nVec.y, nVec.x) : 0;
            double argp, nu;
            if (e > 1e-9)
            {
                // Periapsis argument measured in the orbit plane from the node (or from x for equatorial orbits).
                Vec3d nodeDir = nl > 1e-12 ? nVec / nl : Vec3d.UnitX;
                Vec3d inPlane = Vec3d.Cross(h / hl, nodeDir);
                argp = Math.Atan2(Vec3d.Dot(eVec, inPlane), Vec3d.Dot(eVec, nodeDir));
                Vec3d eDir = eVec / e;
                Vec3d eQ = Vec3d.Cross(h / hl, eDir);
                nu = Math.Atan2(Vec3d.Dot(r, eQ), Vec3d.Dot(r, eDir));
            }
            else
            {
                // Circular: periapsis at the node, true anomaly = argument of latitude.
                Vec3d nodeDir = nl > 1e-12 ? nVec / nl : Vec3d.UnitX;
                Vec3d inPlane = Vec3d.Cross(h / hl, nodeDir);
                argp = 0;
                nu = Math.Atan2(Vec3d.Dot(r, inPlane), Vec3d.Dot(r, nodeDir));
                e = 0;
            }
            double E = 2 * Math.Atan2(Math.Sqrt(1 - e) * Math.Sin(nu / 2), Math.Sqrt(1 + e) * Math.Cos(nu / 2));
            double M = E - e * Math.Sin(E);

            var el = new OrbitalElements { a = a, e = e, i = inc, raan = raan, argp = argp, m0 = M, epoch = t };
            el.UpdateRates(k);
            return el;
        }

        /// <summary>
        /// Moves the epoch to <paramref name="t"/> (folding the secular drift in) and applies a new size/shape.
        /// Used by drag so motion stays continuous.
        /// </summary>
        public void Reset(double t, double newA, double newE, in PhysicsConstants k)
        {
            double M = Kepler.Wrap(MeanAnomalyAt(t));
            raan = Kepler.Wrap(RaanAt(t));
            argp = Kepler.Wrap(ArgpAt(t));
            m0 = M;
            epoch = t;
            a = newA;
            e = Math.Max(0, Math.Min(MaxEccentricity, newE));
            UpdateRates(k);
        }

        private static double Clamp(double v) => v < -1 ? -1 : v > 1 ? 1 : v;
    }

    public static class Kepler
    {
        /// <summary>Solves M = E - e sin E for E (Newton iteration: a few steps, more only for very stretched orbits).</summary>
        public static double SolveEccentric(double M, double e)
        {
            M = Wrap(M);
            double E = e < 0.8 ? M : Math.PI * Math.Sign(M == 0 ? 1 : M);
            for (int it = 0; it < 60; it++)
            {
                double f = E - e * Math.Sin(E) - M;
                double d = f / (1 - e * Math.Cos(E));
                E -= d;
                if (Math.Abs(d) < 1e-12) break;
            }
            return E;
        }

        /// <summary>Wraps an angle to [-pi, pi).</summary>
        public static double Wrap(double a)
        {
            const double TwoPi = 2 * Math.PI;
            a %= TwoPi;
            if (a >= Math.PI) a -= TwoPi;
            else if (a < -Math.PI) a += TwoPi;
            return a;
        }
    }
}
