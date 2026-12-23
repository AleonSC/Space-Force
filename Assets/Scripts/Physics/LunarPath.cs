using System;

namespace Orbital.Physics
{
    /// <summary>
    /// A cargo ship's flight from the edge of the Moon's sphere of influence down to its surface, relative to the Moon's
    /// centre. It falls past the Moon on a hyperbola, brakes at its lowest point into a circular orbit, goes round until
    /// the landing site comes up, drops to 15 km on a half-ellipse, and brakes to a standstill on the site.
    /// Everything up to there is two-body motion in the Moon's gravity. The landing burn follows a set path, shaped like
    /// Apollo's: the last 480 km, twelve and a half minutes. It is shown in slow motion, as the climb from the Earth is.
    /// </summary>
    public sealed class LunarPath
    {
        /// <summary>Orbit before the landing and the point where the landing burn starts (km above the ground).</summary>
        public const double OrbitKm = 110, BrakingKm = 15;
        /// <summary>Length of the landing burn over the ground.</summary>
        public const double BrakingRangeKm = 480;
        /// <summary>What the drop from orbit and the landing burn cost (km/s), gravity losses included, as flown by Apollo.</summary>
        public const double LandingDeltaVKm = 2.1;

        // Distance left falls as (1-x)^RangePower and height as (1-x)^HeightPower: fast and flat first, steep at the end.
        private const double RangePower = 2.6, HeightPower = 1.5;
        /// <summary>Share of the landing flown at the steady slow pace of the end.</summary>
        private const double SlowShare = 0.5;

        private readonly double _mu, _moonRadius;
        private readonly Vec3d _p, _q;                 // to the lowest point of the approach, and the way it flies there
        private readonly double _a, _e, _n;            // hyperbola: |semi-major axis|, eccentricity, mean motion
        private readonly double _orbitRadius, _orbitRate;
        private readonly double _dropA, _dropE, _dropN; // half-ellipse down to the landing burn
        private readonly double _siteAngle, _range, _brakingHeight, _brakingShown, _pace;
        private readonly Vec3d _site;

        /// <summary>Times of the flight's steps: entering the Moon's gravity, braking into orbit, leaving it, starting the
        /// landing burn and touching down.</summary>
        public double EntryTime { get; }
        public double CaptureTime { get; }
        public double DropTime { get; }
        public double BrakingTime { get; }
        public double LandTime { get; }

        /// <summary>Lowest point of the approach (from the Moon's centre): the radius of the orbit it brakes into.</summary>
        public double OrbitRadius => _orbitRadius;
        /// <summary>Delta-v of braking into orbit (velocity units).</summary>
        public double CaptureDeltaV { get; }

        /// <param name="r">Position and velocity relative to the Moon at <paramref name="entry"/>.</param>
        /// <param name="site">Direction to the landing site at a given time.</param>
        /// <param name="shown">Seconds the landing burn is shown for.</param>
        public LunarPath(MoonOrbit moon, Vec3d r, Vec3d v, double entry, Func<double, Vec3d> site, double shown)
        {
            _mu = moon.Mu;
            _moonRadius = moon.Radius;
            EntryTime = entry;

            Vec3d h = Vec3d.Cross(r, v), normal = h.Normalized;
            Vec3d toPeriapsis = Vec3d.Cross(v, h) / _mu - r.Normalized;
            _e = toPeriapsis.Length;
            _p = toPeriapsis / _e;
            _q = Vec3d.Cross(normal, _p);
            _a = _mu / (v.SqrLength - 2 * _mu / r.Length);
            _n = Math.Sqrt(_mu / (_a * _a * _a));
            double cosh = Math.Max(1, (r.Length / _a + 1) / _e), F = Math.Log(cosh + Math.Sqrt(cosh * cosh - 1));
            CaptureTime = entry + (_e * Math.Sinh(F) - F) / _n;
            _orbitRadius = _a * (_e - 1);
            _orbitRate = Math.Sqrt(_mu / (_orbitRadius * _orbitRadius * _orbitRadius));
            CaptureDeltaV = Math.Sqrt(_mu * (2 / _orbitRadius + 1 / _a)) - _orbitRate * _orbitRadius;

            _brakingHeight = BrakingKm / PhysicsConstants.EarthRadiusKm;
            _range = BrakingRangeKm / MoonOrbit.RadiusKm;
            double low = _moonRadius + _brakingHeight;
            _dropA = 0.5 * (_orbitRadius + low);
            _dropE = (_orbitRadius - low) / (_orbitRadius + low);
            _dropN = Math.Sqrt(_mu / (_dropA * _dropA * _dropA));
            double speed = Math.Sqrt(_mu * (2 / low - 1 / _dropA));
            double real = RangePower * _range * low / speed; // so that the burn starts at the speed the drop ends with
            _brakingShown = Math.Max(shown, real);
            _pace = _brakingShown / real;

            // The Moon turns a little meanwhile: aim at where the site will be at touchdown.
            double land = CaptureTime;
            for (int i = 0; i < 12; i++)
            {
                _site = site(land);
                double angle = Math.Atan2(Vec3d.Dot(_site, _q), Vec3d.Dot(_site, _p));
                double wait = angle - _range - Math.PI;
                while (wait < 0) wait += 2 * Math.PI;
                _siteAngle = wait + _range + Math.PI;
                DropTime = CaptureTime + wait / _orbitRate;
                BrakingTime = DropTime + Math.PI / _dropN;
                double next = BrakingTime + _brakingShown;
                if (Math.Abs(next - land) < 1e-10) break;
                land = next;
            }
            LandTime = BrakingTime + _brakingShown;
        }

        /// <summary>How far the landing burn is through its own clock (0 to 1): at the ship's real pace first, then slower and
        /// slower down to a steady pace.</summary>
        private double BrakingShare(double t)
        {
            double left = 1 - Math.Max(0, Math.Min(1, (t - BrakingTime) / _brakingShown));
            if (_pace <= 1) return 1 - left;
            double power = (_pace - SlowShare) / (1 - SlowShare);
            return 1 - (SlowShare * left + (1 - SlowShare) * Math.Pow(left, power));
        }

        /// <summary>Whether the engine is firing: braking into orbit, dropping out of it, landing.</summary>
        public bool IsBurning(double t) =>
            t > CaptureTime - 0.9 && t < CaptureTime + 0.1 || Math.Abs(t - DropTime) < 0.25 || t > BrakingTime && t < LandTime;

        /// <summary>Height above the ground (Earth radii).</summary>
        public double HeightAt(double t)
        {
            At(t, out Vec3d p, out _, out _);
            return p.Length - _moonRadius;
        }

        /// <summary>
        /// Position and velocity relative to the Moon's centre, and where the nose points: ahead on the way in, then
        /// backwards to brake, and up for the touchdown. During the landing the velocity is the real one, not the slowed one.
        /// </summary>
        public void At(double t, out Vec3d position, out Vec3d velocity, out Vec3d nose)
        {
            if (t < CaptureTime)
            {
                double m = _n * (t - CaptureTime), F = SolveHyperbolic(m, _e);
                double cosh = Math.Cosh(F), sinh = Math.Sinh(F), root = Math.Sqrt(_e * _e - 1);
                position = _p * (_a * (_e - cosh)) + _q * (_a * root * sinh);
                double k = Math.Sqrt(_mu * _a) / (_a * (_e * cosh - 1));
                velocity = _p * (-k * sinh) + _q * (k * root * cosh);
                // Turns round for the braking burn.
                double turn = Math.PI * Smooth((t - CaptureTime + 4) / 2.5);
                Vec3d ahead = velocity.Normalized, side = Vec3d.Cross(Vec3d.Cross(_p, _q), ahead);
                nose = ahead * Math.Cos(turn) + side * Math.Sin(turn);
                return;
            }
            if (t < DropTime)
            {
                Polar(_orbitRate * (t - CaptureTime), out Vec3d up, out Vec3d along);
                position = up * _orbitRadius;
                velocity = along * (_orbitRate * _orbitRadius);
                nose = -along;
                return;
            }
            double angle, radius;
            if (t < BrakingTime)
            {
                // Down from the highest point of the ellipse.
                double E = Kepler.SolveEccentric(Math.PI + _dropN * (t - DropTime), _dropE);
                if (E < 0) E += 2 * Math.PI;
                double nu = 2 * Math.Atan2(Math.Sqrt(1 + _dropE) * Math.Sin(E / 2), Math.Sqrt(1 - _dropE) * Math.Cos(E / 2));
                if (nu < 0) nu += 2 * Math.PI;
                radius = _dropA * (1 - _dropE * Math.Cos(E));
                angle = _orbitRate * (DropTime - CaptureTime) + nu - Math.PI;
                Polar(angle, out Vec3d up, out Vec3d along);
                position = up * radius;
                double h = Math.Sqrt(_mu * _dropA * (1 - _dropE * _dropE));
                velocity = along * (h / radius) + up * (_mu / h * _dropE * Math.Sin(nu));
                nose = -velocity.Normalized;
                return;
            }
            double x = BrakingShare(t), left = 1 - x;
            angle = _siteAngle - _range * Math.Pow(left, RangePower);
            radius = _moonRadius + _brakingHeight * Math.Pow(left, HeightPower) * (1 + HeightPower * x);
            Polar(angle, out Vec3d upward, out Vec3d forward);
            position = upward * radius;
            // Rounding leaves the plane of the orbit a hair off the site.
            Polar(_siteAngle, out Vec3d end, out _);
            position += (_site - end) * (_moonRadius * x * x);
            double real = _brakingShown / _pace;
            velocity = forward * (radius * _range * RangePower * Math.Pow(left, RangePower - 1) / real)
                       - upward * (_brakingHeight * HeightPower * (1 + HeightPower) * x * Math.Sqrt(left) / real);
            double upright = Smooth(x);
            nose = (upward * (0.15 + upright) - forward * (1 - upright)).Normalized;
        }

        private void Polar(double angle, out Vec3d up, out Vec3d along)
        {
            double c = Math.Cos(angle), s = Math.Sin(angle);
            up = _p * c + _q * s;
            along = _q * c - _p * s;
        }

        private static double Smooth(double x)
        {
            x = Math.Max(0, Math.Min(1, x));
            return x * x * (3 - 2 * x);
        }

        /// <summary>Solves M = e sinh F - F for F.</summary>
        private static double SolveHyperbolic(double M, double e)
        {
            double F = Asinh(M / e);
            for (int i = 0; i < 50; i++)
            {
                double d = (e * Math.Sinh(F) - F - M) / (e * Math.Cosh(F) - 1);
                F -= d;
                if (Math.Abs(d) < 1e-13) break;
            }
            return F;
        }

        private static double Asinh(double x) => Math.Sign(x) * Math.Log(Math.Abs(x) + Math.Sqrt(x * x + 1));
    }
}
