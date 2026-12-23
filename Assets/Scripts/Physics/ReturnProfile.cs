using System;
using System.Collections.Generic;

namespace Orbital.Physics
{
    /// <summary>
    /// A reusable core stage's flight home from the parking orbit, simulated in real units: it goes on round the Earth,
    /// brakes with its engine until its path dips into the air, and glides back to the launch pad on fold-out wings, like
    /// the Space Shuttle did. Gravity, thrust, lift and drag in air that turns with the Earth are all worked out.
    ///
    /// The Earth turns some 30 degrees meanwhile, so the pad is no longer under the orbit: the stage banks to one side to
    /// reach it, and rolls over to the other side on the way to stop turning where it should (the Shuttle's S-turns).
    /// When to brake and when to roll over are solved for by flying the glide over and over (shooting with damped Newton
    /// steps) until it touches down on the pad. If the pad is too far to the side after one lap, as it is for polar
    /// orbits, the stage waits up there until the Earth has turned the pad back under its orbit, which happens twice a day.
    ///
    /// Frame and clock are those of <see cref="AscentProfile"/>: Earth radii, inertial, pad at longitude 0 at lift-off;
    /// real seconds since lift-off.
    /// </summary>
    public sealed class ReturnProfile
    {
        private const double R = PhysicsConstants.EarthRadiusKm, G0 = 9.80665e-3; // km, km/s^2
        private const double Spin = 2 * Math.PI / PhysicsConstants.SiderealDaySeconds;
        private const double BurnPush = 6e-4, BurnDeltaV = 0.12;           // the braking burn: km/s^2, km/s
        /// <summary>Real seconds the braking burn takes.</summary>
        public const double BurnLength = BurnDeltaV / BurnPush;
        private const double WingLoading = 250;                            // mass / wing area, kg/m^2 (nearly empty tanks)
        private const double Lift = 0.5;                                   // lift coefficient at the best glide
        /// <summary>Best lift/drag, hypersonic and below the speed of sound: about what the Space Shuttle could do at its best.</summary>
        public const double FastGlide = 2.0, SlowGlide = 4.5;
        private const double Bank = 45 * Math.PI / 180;
        private const double AirTopKm = 140;                               // the air above does not matter for so short a flight
        private const double Reach = 23 * Math.PI / 180;                 // furthest it can get to the side of its orbit
        private const double SettleTime = 60;                              // least time between separation and the burn, s
        private const double CoastStep = 20, GlideStep = 4, FlareStep = 1, FlareKm = 3;
        private const int MostTurns = 32;                                  // two days: the pad comes by twice a day

        /// <summary>When the stage lets go of the rocket, starts to brake, and touches down (real seconds since lift-off).</summary>
        public double ReleaseTime { get; }
        public double BurnTime { get; private set; }
        public double LandTime { get; private set; }
        /// <summary>Speed over the ground at touchdown (km/s), and how fast it sinks then.</summary>
        public double TouchdownSpeed { get; private set; }
        public double SinkRate { get; private set; }
        /// <summary>How far from the pad the solved flight lands (km, before the last correction).</summary>
        public double Miss { get; private set; }
        /// <summary>False if no pass within two days brings the pad within reach (it then comes down in the sea).</summary>
        public bool ReachesPad => Miss < 1;

        private struct State { public Vec3d r, v; } // km, km/s

        private readonly OrbitalElements _orbit;
        private readonly PhysicsConstants _k;
        private readonly Vec3d _pad;
        private double _rollSpeed, _side;
        // The flight from the braking burn on: time, position (Earth radii), velocity (km/s), direction of the lift.
        private readonly List<double> _t = new List<double>();
        private readonly List<Vec3d> _r = new List<Vec3d>(), _v = new List<Vec3d>(), _lift = new List<Vec3d>();

        /// <param name="coast">Real seconds the stage has been in the parking orbit when it lets go of the rocket.</param>
        public ReturnProfile(double latitude, double inclination, bool ascending, double coast, double parkingRadius, double j2)
        {
            _k = PhysicsConstants.RealEarth(PhysicsConstants.SiderealDaySeconds);
            _k.j2 = j2;
            _pad = new Vec3d(Math.Cos(latitude), 0, Math.Sin(latitude));
            OrbitMath.LaunchPlane(latitude, 0, inclination, out double raan, out double u0, ascending);
            _orbit = new OrbitalElements { a = parkingRadius, i = inclination, raan = raan, m0 = u0 + AscentProfile.Downrange(latitude, inclination), epoch = AscentProfile.BurnTime };
            _orbit.UpdateRates(_k);
            ReleaseTime = AscentProfile.BurnTime + coast;
            Solve();
            Fly(BurnTime, true, out State end, out double land);
            LandTime = land;
            Vec3d wind = end.v - Air(end.r);
            TouchdownSpeed = wind.Length;
            SinkRate = -Vec3d.Dot(end.v, end.r.Normalized);
            // Spread the few metres that are left over the glide, so that it ends exactly on the pad.
            Vec3d miss = ReachesPad ? PadAt(land) - _r[_r.Count - 1] : default;
            for (int i = 0; i < _r.Count; i++)
            {
                double s = (_t[i] - BurnTime) / (land - BurnTime);
                _r[i] += miss * (s * s);
            }
        }

        // ------------------------------------------------------------------ queries

        /// <summary>
        /// The stage at <paramref name="time"/> (clamped to landing): position in Earth radii, inertial velocity in km/s,
        /// where its nose points and which way its back faces.
        /// </summary>
        public void At(double time, out Vec3d position, out Vec3d velocity, out Vec3d nose, out Vec3d back)
        {
            if (time <= BurnTime)
            {
                _orbit.StateAt(time, _k, out position, out velocity);
                velocity = velocity * R;
                back = position.Normalized;
            }
            else
            {
                int i = _t.BinarySearch(Math.Min(time, LandTime));
                if (i < 0) i = ~i - 1;
                i = Math.Max(0, Math.Min(i, _t.Count - 2));
                double h = _t[i + 1] - _t[i], s = Math.Min(1, (time - _t[i]) / h), s2 = s * s, s3 = s2 * s;
                position = _r[i] * (2 * s3 - 3 * s2 + 1) + _v[i] * (h / R * (s3 - 2 * s2 + s)) + _r[i + 1] * (3 * s2 - 2 * s3) + _v[i + 1] * (h / R * (s3 - s2));
                velocity = (_r[i] - _r[i + 1]) * (6 * (s2 - s) * R / h) + _v[i] * (3 * s2 - 4 * s + 1) + _v[i + 1] * (3 * s2 - 2 * s);
                back = (_lift[i] * (1 - s) + _lift[i + 1] * s).Normalized;
            }
            Vec3d ahead = (velocity - Air(position * R)).Normalized;
            back = (back - ahead * Vec3d.Dot(back, ahead)).Normalized;
            // Nose up into the air; tail first for the braking burn.
            double pitch = 0.45 * Step(PhysicsConstants.AltitudeKm(position.Length), 160, 100);
            pitch -= (pitch - 0.15) * Step(velocity.Length, 2.5, 1);
            const double Swing = 200;
            double turned = Step(time, BurnTime - Swing, BurnTime) * Step(time, BurnTime + BurnLength + Swing, BurnTime + BurnLength);
            pitch += Math.PI * turned;
            double cos = Math.Cos(pitch), sin = Math.Sin(pitch);
            nose = ahead * cos + back * sin;
            back = back * cos - ahead * sin;
        }

        public bool IsBraking(double time) => time >= BurnTime && time < BurnTime + BurnLength;

        /// <summary>How brightly the air around it glows, 0..1: heating goes with the square root of the density and the cube of the speed.</summary>
        public double Glow(double time)
        {
            if (time < BurnTime || time >= LandTime) return 0;
            At(time, out Vec3d p, out Vec3d v, out _, out _);
            double speed = AscentProfile.GroundSpeed(p, v);
            return Math.Min(1, Math.Sqrt(Atmosphere.Density(PhysicsConstants.AltitudeKm(p.Length))) * speed * speed * speed / 2.5);
        }

        /// <summary>0 at <paramref name="from"/>, 1 at <paramref name="to"/>, smooth in between.</summary>
        private static double Step(double x, double from, double to)
        {
            double s = Math.Max(0, Math.Min(1, (x - from) / (to - from)));
            return s * s * (3 - 2 * s);
        }

        // ------------------------------------------------------------------ forces

        private static Vec3d Air(Vec3d r) => new Vec3d(-r.y * Spin, r.x * Spin, 0);

        private Vec3d Acceleration(double sinceBurn, in State s, out Vec3d lift)
        {
            double r = s.r.Length, altitude = r - R;
            Vec3d up = s.r / r, a = up * (-PhysicsConstants.EarthMuKm / (r * r));
            lift = up;
            if (sinceBurn < BurnLength) a -= s.v.Normalized * BurnPush;
            if (altitude > AirTopKm) return a;

            Vec3d wind = s.v - Air(s.r);
            double speed = wind.Length;
            Vec3d ahead = wind / speed;
            // Bank to one side, roll over to the other at the chosen speed, wings level for the last bit.
            double bank = _side * Bank * Math.Tanh((speed - _rollSpeed) / 0.25) / (1 + Math.Exp((0.6 - speed) / 0.1));
            Vec3d top = (up - ahead * Vec3d.Dot(up, ahead)).Normalized;
            lift = top * Math.Cos(bank) + Vec3d.Cross(top, ahead) * Math.Sin(bank);
            // The autopilot pulls up when it sinks faster than it should and eases off when it climbs: a steady glide
            // instead of skipping off the air, and a flare just above the ground.
            bool flare = altitude < FlareKm;
            double sink = Math.Min(0.03, 0.001 + Math.Max(0, altitude) / 8);
            double cl = Lift * (1 - 0.9 * Math.Tanh((Vec3d.Dot(s.v, up) + sink) / (flare ? 0.004 : 0.03)));
            double glide = SlowGlide + (FastGlide - SlowGlide) / (1 + Math.Exp((0.7 - speed) / 0.15));
            double cd = (Lift + cl * cl / Lift) / (2 * glide); // drag polar with its best lift/drag at Lift
            double pressure = 0.5 * Atmosphere.Density(altitude) * speed * speed * 1e3 / WingLoading; // km/s^2 per unit of coefficient
            return a + lift * (cl * pressure) - ahead * (cd * pressure);
        }

        /// <summary>Flies from the braking burn at <paramref name="burn"/> to the ground.</summary>
        private void Fly(double burn, bool record, out State s, out double t)
        {
            _orbit.StateAt(burn, _k, out Vec3d r0, out Vec3d v0);
            s = new State { r = r0 * R, v = v0 * R };
            t = burn;
            if (record) { _t.Clear(); _r.Clear(); _v.Clear(); _lift.Clear(); }
            while (true)
            {
                double altitude = s.r.Length - R;
                double h = altitude < FlareKm + 1 ? FlareStep : altitude < AirTopKm + 10 ? GlideStep : CoastStep;
                if (t < burn + BurnLength) h = Math.Min(h, burn + BurnLength - t);
                Vec3d a1 = Acceleration(t - burn, s, out Vec3d lift);
                if (record) { _t.Add(t); _r.Add(s.r / R); _v.Add(s.v); _lift.Add(lift); }
                var s2 = new State { r = s.r + s.v * (h / 2), v = s.v + a1 * (h / 2) };
                Vec3d a2 = Acceleration(t - burn + h / 2, s2, out _);
                var s3 = new State { r = s.r + s2.v * (h / 2), v = s.v + a2 * (h / 2) };
                Vec3d a3 = Acceleration(t - burn + h / 2, s3, out _);
                var s4 = new State { r = s.r + s3.v * h, v = s.v + a3 * h };
                Vec3d a4 = Acceleration(t - burn + h * (1 - 1e-9), s4, out _);
                var next = new State { r = s.r + (s.v + s2.v * 2 + s3.v * 2 + s4.v) * (h / 6), v = s.v + (a1 + a2 * 2 + a3 * 2 + a4) * (h / 6) };
                double below = R - next.r.Length;
                if (below >= 0)
                {
                    double part = altitude / (altitude + below); // touchdown, part-way through this step
                    s = new State { r = s.r + (next.r - s.r) * part, v = s.v + (next.v - s.v) * part };
                    t += h * part;
                    if (record) { _t.Add(t); _r.Add(s.r / R); _v.Add(s.v); _lift.Add(lift); }
                    return;
                }
                s = next;
                t += h;
                if (t > burn + 20000) return; // cannot happen with these wings; never hang
            }
        }

        // ------------------------------------------------------------------ steering home

        private Vec3d PadAt(double t)
        {
            double angle = Spin * t;
            return new Vec3d(_pad.x * Math.Cos(angle), _pad.x * Math.Sin(angle), _pad.z);
        }

        /// <summary>Where a flight lands, seen from the pad along (x) and across (y) the orbit, in radians.</summary>
        private void Try(double burn, double rollSpeed, out double along, out double across, out double land)
        {
            _rollSpeed = rollSpeed;
            Fly(burn, false, out State s, out land);
            Vec3d normal = _orbit.Normal(land), at = s.r.Normalized, pad = PadAt(land);
            double flat(Vec3d p) => Math.Asin(Math.Max(-1, Math.Min(1, Vec3d.Dot(p, normal))));
            Vec3d x = (pad - normal * Vec3d.Dot(pad, normal)).Normalized, y = Vec3d.Cross(normal, x);
            along = Math.Atan2(Vec3d.Dot(at, y), Vec3d.Dot(at, x));
            across = flat(at) - flat(pad);
        }

        private void Solve()
        {
            double pace = _orbit.meanMotion + _orbit.argpDot, turn = 2 * Math.PI / pace;
            double earliest = ReleaseTime + SettleTime;
            _side = 1;
            Try(earliest, 3, out double along, out _, out double land);
            // It falls short of the pad by -along: brake that much later. The pad moves on meanwhile, hence the small correction.
            double first = earliest + (along > 0 ? 2 * Math.PI - along : -along) / pace, glide = land - earliest;
            double best = double.MaxValue, bestBurn = first, bestRoll = 0, bestSide = 1;
            for (int n = 0; n < MostTurns; n++)
            {
                double burn = first + n * turn;
                double away = Math.Asin(Vec3d.Dot(PadAt(burn + glide), _orbit.Normal(burn + glide)));
                if (Math.Abs(away) > Reach) continue;
                _side = away > 0 ? 1 : -1;
                double roll = 3 - 2.5 * Math.Abs(away) / Reach;
                double miss = Refine(ref burn, ref roll);
                if (burn < earliest) continue;
                if (miss < best) { best = miss; bestBurn = burn; bestRoll = roll; bestSide = _side; }
                if (miss < 1) break;
            }
            BurnTime = bestBurn;
            _rollSpeed = bestRoll;
            _side = bestSide;
            Miss = best;
        }

        /// <summary>Damped Newton steps on the time of the burn and the speed at which it rolls over. Returns the miss (km).</summary>
        private double Refine(ref double burn, ref double roll)
        {
            Try(burn, roll, out double x, out double y, out _);
            double miss = Math.Sqrt(x * x + y * y) * R;
            for (int round = 0; round < 12 && miss > 0.02; round++)
            {
                const double Db = 2, Dr = 0.02;
                Try(burn + Db, roll, out double xb, out double yb, out _);
                Try(burn, roll + Dr, out double xr, out double yr, out _);
                double a = (xb - x) / Db, b = (xr - x) / Dr, c = (yb - y) / Db, d = (yr - y) / Dr, det = a * d - b * c;
                if (Math.Abs(det) < 1e-12) break;
                double sb = -(d * x - b * y) / det, sr = -(a * y - c * x) / det;
                double scale = Math.Min(1, 1 / Math.Max(1e-9, Math.Max(Math.Abs(sr) / 1.5, Math.Abs(sb) / 900)));
                bool better = false;
                for (int attempt = 0; attempt < 8 && !better; attempt++, scale *= 0.4)
                {
                    double nb = burn + sb * scale, nr = Math.Max(-1, Math.Min(8, roll + sr * scale));
                    Try(nb, nr, out double nx, out double ny, out _);
                    double m = Math.Sqrt(nx * nx + ny * ny) * R;
                    if (m >= miss) continue;
                    burn = nb; roll = nr; x = nx; y = ny; miss = m;
                    better = true;
                }
                if (!better) break;
            }
            return miss;
        }
    }
}
