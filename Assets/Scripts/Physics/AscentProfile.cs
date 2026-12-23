using System;

namespace Orbital.Physics
{
    /// <summary>
    /// A rocket's climb from the launch pad to the parking orbit, simulated in real units: engine thrust and the fuel
    /// it burns, gravity, and drag in air that turns with the Earth. The rocket is built like the one that launched
    /// Sputnik: side boosters drop off after two and a half minutes and the core stage burns all the way to orbit.
    ///
    /// It rises straight up, tips over a little, lets its own weight turn it further (a gravity turn) until the boosters
    /// are gone, and then steers by the linear-tangent law that real guidance systems use. How far to tip over, how to
    /// steer and how hard the core pushes are solved for by flying the climb over and over (shooting with
    /// Levenberg-Marquardt steps) until the engine stops exactly on the orbit, <see cref="BurnTime"/> after lift-off.
    ///
    /// Positions are inertial, in Earth radii, in a frame where the pad is at longitude 0 at lift-off; times are real
    /// seconds since lift-off.
    /// </summary>
    public sealed class AscentProfile
    {
        /// <summary>Real seconds from lift-off to engine cut-off, and to the side boosters dropping off.</summary>
        public const double BurnTime = 540, BoosterTime = 150;

        /// <summary>Real seconds after which any dropped side booster has long hit the sea.</summary>
        public const double LongestFall = 1500;

        private const double G0 = 9.80665e-3;                              // km/s^2
        private const double LiftOffG = 1.4;                               // thrust / weight on the pad
        private const double BoosterExhaust = 2.9, CoreExhaust = 4.2;      // exhaust speeds, km/s (kerosene, then hydrogen)
        private const double TowerTime = 10, KickTime = 10;                // straight up, then tipped over by the kick angle
        // Drag coefficient x area / mass, km^2/kg: the whole rocket at lift-off, the core alone, an empty side booster.
        private const double StackDrag = 2e-11, CoreDrag = 4e-11, EmptyDrag = 6e-9;
        private const double Step = 5, FallStep = 0.5;
        private const int BoosterSteps = (int)(BoosterTime / Step), Steps = (int)(BurnTime / Step);
        private const double SpeedWeight = 200;                            // km/s of error count like this many km
        private const double Spin = 2 * Math.PI / PhysicsConstants.SiderealDaySeconds;

        /// <summary>Delta-v the engines gave, gravity and drag losses included (km/s).</summary>
        public double DeltaV { get; private set; }
        /// <summary>How far the solved climb ends from the orbit (km, before the last correction).</summary>
        public double Miss { get; private set; }
        /// <summary>When the empty side boosters hit the sea.</summary>
        public double ImpactTime { get; private set; }

        // Every Step seconds: position (Earth radii), velocity (km/s) and where the nose points.
        private readonly Vec3d[] _r = new Vec3d[Steps + 1], _v = new Vec3d[Steps + 1], _nose = new Vec3d[Steps + 1];
        private Vec3d[] _fallR, _fallV;

        private readonly Vec3d _up, _along, _normal, _targetR, _targetV;
        // Unknowns: kick angle, core thrust / separation weight, tangent of the pitch at its start and end, same for yaw.
        private double[] _x = { 0.03, 0.8, 0.9, -0.3, 0.0, 0.0 };

        private struct State
        {
            public Vec3d r, v; // km, km/s
            public double dv;
        }

        /// <summary>
        /// Angle flown round the Earth (inertial) between lift-off and cut-off for a launch into inclination
        /// <paramref name="inc"/>: what suits the rocket best. Launching east it is longer, as the turning Earth helps.
        /// </summary>
        public static double Downrange(double latitude, double inc) => 0.240 + 0.0245 * EastShare(latitude, inc);

        /// <summary>How far east a launch heads: 1 = due east, 0 = due north or south, -1 = due west.</summary>
        private static double EastShare(double latitude, double inc) =>
            Math.Max(-1, Math.Min(1, Math.Cos(inc) / Math.Max(1e-9, Math.Cos(latitude))));

        /// <param name="ascending">True if the rocket heads north-ish (or due east), false for the southbound pass.</param>
        public AscentProfile(double latitude, double inclination, bool ascending, double parkingRadius)
        {
            const double R = PhysicsConstants.EarthRadiusKm;
            _up = new Vec3d(Math.Cos(latitude), 0, Math.Sin(latitude));
            OrbitMath.LaunchPlane(latitude, 0, inclination, out double raan, out double u0, ascending);
            double rp = parkingRadius * R, speed = Math.Sqrt(PhysicsConstants.EarthMuKm / rp), u = u0 + Downrange(latitude, inclination);
            _targetR = OrbitMath.PlanePoint(raan, inclination, u, rp);
            _targetV = OrbitMath.PlaneDirection(raan, inclination, u) * speed;
            _normal = Vec3d.Cross(_targetR, _targetV).Normalized;
            // Which way to tip over: along the orbit, less the speed the turning Earth already gives.
            Vec3d along = OrbitMath.PlaneDirection(raan, inclination, u0) * speed - Air(_up * R);
            _along = (along - _up * Vec3d.Dot(along, _up)).Normalized;

            Solve();
            Record();
            DropBoosters();
        }

        // ------------------------------------------------------------------ queries

        /// <summary>
        /// The rocket at <paramref name="time"/> seconds after lift-off (clamped to the burn): position in Earth radii,
        /// inertial velocity in km/s and where its nose points.
        /// </summary>
        public void At(double time, out Vec3d position, out Vec3d velocity, out Vec3d nose)
        {
            double s = Math.Max(0, Math.Min(Steps, time / Step));
            int i = Math.Min((int)s, Steps - 1);
            Hermite(_r, _v, i, s - i, out position, out velocity);
            nose = (_nose[i] * (1 - (s - i)) + _nose[i + 1] * (s - i)).Normalized;
        }

        /// <summary>An empty side booster on its way down to the sea (after <see cref="BoosterTime"/>).</summary>
        public Vec3d SideBoosterAt(double time)
        {
            double s = Math.Max(0, Math.Min(_fallR.Length - 1, (time - BoosterTime) / Step));
            int i = Math.Min((int)s, _fallR.Length - 2);
            Hermite(_fallR, _fallV, i, s - i, out Vec3d p, out _);
            return p;
        }

        /// <summary>Acceleration from the engines, in g: what a passenger would feel.</summary>
        public double AccelerationG(double time) => Push(time, time >= BoosterTime) / G0;

        /// <summary>Speed (km/s) relative to the ground (and the air) of something moving at an inertial velocity.</summary>
        public static double GroundSpeed(Vec3d position, Vec3d velocity) => (velocity - Air(position * PhysicsConstants.EarthRadiusKm)).Length;

        private static void Hermite(Vec3d[] r, Vec3d[] v, int i, double s, out Vec3d position, out Vec3d velocity)
        {
            const double h = Step / PhysicsConstants.EarthRadiusKm;
            double s2 = s * s, s3 = s2 * s;
            position = r[i] * (2 * s3 - 3 * s2 + 1) + v[i] * (h * (s3 - 2 * s2 + s)) + r[i + 1] * (3 * s2 - 2 * s3) + v[i + 1] * (h * (s3 - s2));
            velocity = v[i] * (1 - s) + v[i + 1] * s;
        }

        // ------------------------------------------------------------------ forces

        /// <summary>Velocity of the ground, and the air above it, at a point (km/s): it turns with the Earth.</summary>
        private static Vec3d Air(Vec3d r) => new Vec3d(-r.y * Spin, r.x * Spin, 0);

        /// <summary>Mass left, as a share of the mass at lift-off (side boosters on) or at separation (core alone).</summary>
        private double Mass(double t, bool core) =>
            Math.Max(0.05, core ? 1 - _x[1] * G0 / CoreExhaust * (t - BoosterTime) : 1 - LiftOffG * G0 / BoosterExhaust * t);

        /// <summary>Acceleration the engines give (km/s^2): constant thrust on a rocket that gets lighter.</summary>
        private double Push(double t, bool core) => (core ? _x[1] : LiftOffG) * G0 / Mass(t, core);

        /// <summary>The way the engines push.</summary>
        private Vec3d Aim(double t, in State s, bool core)
        {
            if (!core)
            {
                if (t < TowerTime) return _up;
                if (t < TowerTime + KickTime) return _up * Math.Cos(_x[0]) + _along * Math.Sin(_x[0]);
                return (s.v - Air(s.r)).Normalized; // straight into the wind: gravity does the turning
            }
            double k = (t - BoosterTime) / (BurnTime - BoosterTime);
            Vec3d up = s.r.Normalized, forward = Vec3d.Cross(_normal, up).Normalized;
            return (forward + up * (_x[2] + (_x[3] - _x[2]) * k) + _normal * (_x[4] + (_x[5] - _x[4]) * k)).Normalized;
        }

        private void Forces(double t, in State s, bool core, out Vec3d a, out double push)
        {
            push = Push(t, core);
            a = Aim(t, s, core) * push + Fall(s, (core ? CoreDrag : StackDrag) / Mass(t, core));
        }

        /// <summary>Gravity and drag.</summary>
        private static Vec3d Fall(in State s, double dragPerMass)
        {
            double r = s.r.Length;
            Vec3d wind = s.v - Air(s.r);
            double density = Atmosphere.Density(r - PhysicsConstants.EarthRadiusKm) * 1e9; // kg/km^3
            return s.r * (-PhysicsConstants.EarthMuKm / (r * r * r)) - wind * (0.5 * density * dragPerMass * wind.Length);
        }

        /// <summary>One Runge-Kutta step under power.</summary>
        private State Fly(double t, in State s, bool core)
        {
            const double h = Step;
            Forces(t, s, core, out Vec3d a1, out double p1);
            var s2 = new State { r = s.r + s.v * (h / 2), v = s.v + a1 * (h / 2) };
            Forces(t + h / 2, s2, core, out Vec3d a2, out double p2);
            var s3 = new State { r = s.r + s2.v * (h / 2), v = s.v + a2 * (h / 2) };
            Forces(t + h / 2, s3, core, out Vec3d a3, out _);
            var s4 = new State { r = s.r + s3.v * h, v = s.v + a3 * h };
            Forces(t + h, s4, core, out Vec3d a4, out double p4);
            return new State
            {
                r = s.r + (s.v + s2.v * 2 + s3.v * 2 + s4.v) * (h / 6),
                v = s.v + (a1 + a2 * 2 + a3 * 2 + a4) * (h / 6),
                dv = s.dv + (p1 + 4 * p2 + p4) * (h / 6)
            };
        }

        private State Pad
        {
            get
            {
                Vec3d r = _up * PhysicsConstants.EarthRadiusKm;
                return new State { r = r, v = Air(r) };
            }
        }

        // ------------------------------------------------------------------ solving for the steering

        /// <summary>Flies the whole climb and returns how far from the orbit it ends.</summary>
        private double[] Try(double[] x)
        {
            _x = x;
            var s = Pad;
            for (int i = 0; i < Steps; i++) s = Fly(i * Step, s, i >= BoosterSteps);
            DeltaV = s.dv;
            Vec3d dr = s.r - _targetR, dv = (s.v - _targetV) * SpeedWeight;
            return new[] { dr.x, dr.y, dr.z, dv.x, dv.y, dv.z };
        }

        private void Solve()
        {
            const int N = 6;
            const double Nudge = 1e-6;
            double mostThrust = 0.92 * CoreExhaust / (G0 * (BurnTime - BoosterTime)); // or the core runs dry
            var x = _x;
            var e = Try(x);
            double miss = Norm(e), damping = 1e-3;
            for (int round = 0; round < 60 && miss > 1e-6; round++)
            {
                var slope = new double[N, N];
                for (int j = 0; j < N; j++)
                {
                    var y = (double[])x.Clone();
                    y[j] += Nudge;
                    var ey = Try(y);
                    for (int i = 0; i < N; i++) slope[i, j] = (ey[i] - e[i]) / Nudge;
                }
                bool better = false;
                for (int attempt = 0; attempt < 14 && !better; attempt++)
                {
                    var m = new double[N, N + 1];
                    for (int i = 0; i < N; i++)
                    {
                        for (int q = 0; q < N; q++)
                        {
                            for (int j = 0; j < N; j++) m[i, j] += slope[q, i] * slope[q, j];
                            m[i, N] -= slope[q, i] * e[q];
                        }
                        m[i, i] *= 1 + damping;
                    }
                    if (!SolveLinear(m, N)) break;
                    var y = (double[])x.Clone();
                    for (int j = 0; j < N; j++) y[j] += m[j, N];
                    if (y[0] > 0.005 && y[0] < 0.6 && y[1] > 0.2 && y[1] < mostThrust)
                    {
                        var ey = Try(y);
                        double missY = Norm(ey);
                        if (missY < miss)
                        {
                            x = y;
                            e = ey;
                            miss = missY;
                            damping = Math.Max(1e-12, damping * 0.1);
                            better = true;
                        }
                    }
                    if (!better) damping *= 8;
                }
                if (!better) break;
            }
            _x = x;
            Miss = miss;
        }

        private static double Norm(double[] e)
        {
            double sum = 0;
            foreach (double v in e) sum += v * v;
            return Math.Sqrt(sum);
        }

        /// <summary>Gauss-Jordan elimination with pivoting on an n x (n+1) system; the solution ends up in the last column.</summary>
        private static bool SolveLinear(double[,] m, int n)
        {
            for (int c = 0; c < n; c++)
            {
                int pivot = c;
                for (int r = c + 1; r < n; r++)
                    if (Math.Abs(m[r, c]) > Math.Abs(m[pivot, c])) pivot = r;
                if (Math.Abs(m[pivot, c]) < 1e-14) return false;
                for (int j = c; j <= n; j++) (m[c, j], m[pivot, j]) = (m[pivot, j], m[c, j]);
                for (int r = 0; r < n; r++)
                {
                    if (r == c) continue;
                    double f = m[r, c] / m[c, c];
                    for (int j = c; j <= n; j++) m[r, j] -= f * m[c, j];
                }
            }
            for (int i = 0; i < n; i++) m[i, n] /= m[i, i];
            return true;
        }

        // ------------------------------------------------------------------ recording

        private void Record()
        {
            const double R = PhysicsConstants.EarthRadiusKm;
            var s = Pad;
            var aim = new Vec3d[Steps + 1];
            for (int i = 0; i <= Steps; i++)
            {
                _r[i] = s.r / R;
                _v[i] = s.v;
                aim[i] = Aim(i * Step, s, i >= BoosterSteps);
                if (i < Steps) s = Fly(i * Step, s, i >= BoosterSteps);
            }
            DeltaV = s.dv;
            // Spread what little error is left (micrometres, once solved) over the climb, so it ends exactly on the orbit.
            Vec3d dr = _targetR / R - _r[Steps], dv = _targetV - _v[Steps];
            for (int i = 0; i <= Steps; i++)
            {
                double k = (double)i / Steps;
                _r[i] += dr * (k * k);
                _v[i] += dv * (k * k);
            }
            // The steering law switches in an instant when the boosters drop; a real rocket takes a few seconds to swing
            // round. It also settles along its orbit as the engine stops.
            const int Swing = 3, Settle = 12;
            for (int i = 0; i <= Steps; i++)
            {
                int reach = Math.Min(Swing, Math.Min(i, Steps - i));
                var sum = new Vec3d();
                for (int j = i - reach; j <= i + reach; j++) sum += aim[j];
                double settled = Math.Max(0, 1 - (double)(Steps - i) / Settle);
                _nose[i] = (sum.Normalized * (1 - settled) + _v[i].Normalized * settled).Normalized;
            }
        }

        /// <summary>The empty side boosters fall back, slowed by the air, until they hit the sea.</summary>
        private void DropBoosters()
        {
            const double R = PhysicsConstants.EarthRadiusKm;
            const int PerSample = (int)(Step / FallStep);
            var r = new System.Collections.Generic.List<Vec3d>();
            var v = new System.Collections.Generic.List<Vec3d>();
            var s = new State { r = _r[BoosterSteps] * R, v = _v[BoosterSteps] };
            for (int i = 0; i * Step < LongestFall; i++)
            {
                r.Add(s.r / R);
                v.Add(s.v);
                if (i > 1 && s.r.Length < R) break;
                for (int j = 0; j < PerSample; j++)
                {
                    Vec3d a1 = Fall(s, EmptyDrag);
                    var half = new State { r = s.r + s.v * (FallStep / 2), v = s.v + a1 * (FallStep / 2) };
                    Vec3d a2 = Fall(half, EmptyDrag);
                    s = new State { r = s.r + half.v * FallStep, v = s.v + a2 * FallStep };
                }
            }
            _fallR = r.ToArray();
            _fallV = v.ToArray();
            ImpactTime = BoosterTime + (_fallR.Length - 1) * Step;
        }
    }
}
