using System;
using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>
    /// The powered climb from the pad to the parking orbit, and a reusable core stage's flight back down. The flight itself is <see cref="AscentProfile"/>, in real
    /// seconds: nine minutes, which would be over in less than one game second. It is therefore shown in slow motion:
    /// the climb's own clock starts slowly on the pad and speeds up until, at engine cut-off, it runs at game speed and
    /// the rocket glides onto its orbit without a jump.
    /// </summary>
    public sealed partial class SimulationService
    {
        /// <summary>Share of the climb flown at the steady slow pace; the rest is the speeding up at the end. The smaller it
        /// is, the earlier and gentler that begins, and the slower the start.</summary>
        private const double SlowShare = 0.35;

        private readonly Dictionary<(double inc, bool ascending), AscentProfile> _climbs = new Dictionary<(double, bool), AscentProfile>();

        private readonly Dictionary<(double inc, bool ascending, double coast), ReturnProfile> _returns = new Dictionary<(double, bool, double), ReturnProfile>();

        /// <summary>Real seconds that pass in one game second.</summary>
        public double RealSecondsPerSecond => PhysicsConstants.SiderealDaySeconds / _k.earthRotationPeriod;

        /// <summary>
        /// How much longer the climb is shown than it really takes (game seconds). A launch is planned as if the
        /// rocket really left the pad this much after lift-off, so that it ends up on the right orbit.
        /// </summary>
        public double AscentLag => Config.ascentTime - AscentProfile.BurnTime / RealSecondsPerSecond;

        /// <summary>Angle flown round the Earth during the climb (radians) for a launch into inclination <paramref name="inc"/>.</summary>
        private double AscentDownrange(double inc) => AscentProfile.Downrange(Config.LaunchLatitude, inc);

        /// <summary>The simulated climb of a launch (worked out once per direction, then remembered).</summary>
        public AscentProfile GetClimb(LaunchRecord l)
        {
            var key = (l.inclination, IsNorthbound(l));
            if (_climbs.TryGetValue(key, out var climb)) return climb;
            if (_climbs.Count > 64) _climbs.Clear();
            return _climbs[key] = new AscentProfile(Config.LaunchLatitude, l.inclination, key.Item2, Config.parkingRadius);
        }

        /// <summary>Whether the pad is on the northbound or the southbound half of a launch's orbit.</summary>
        private bool IsNorthbound(LaunchRecord l)
        {
            // See where the climb ends, less its length.
            var parking = ParkingOrbit(l);
            double u0 = l.perigeeU - l.coast * (parking.meanMotion + parking.argpDot) - AscentDownrange(l.inclination);
            return Math.Cos(u0) >= -1e-6;
        }

        /// <summary>The simulated flight home of a launch's reusable core stage (worked out once per kind of launch).</summary>
        public ReturnProfile GetReturn(LaunchRecord l)
        {
            var key = (l.inclination, IsNorthbound(l), Math.Round(l.coast, 6));
            if (_returns.TryGetValue(key, out var home)) return home;
            if (_returns.Count > 64) _returns.Clear();
            return _returns[key] = new ReturnProfile(Config.LaunchLatitude, l.inclination, key.Item2, l.coast * RealSecondsPerSecond, Config.parkingRadius, _k.j2);
        }

        /// <summary>Game time at which a launch's reusable core stage touches down.</summary>
        public double GetLandingTime(LaunchRecord l) => l.ascentEnd - l.coast + (GetReturn(l).LandTime - AscentProfile.BurnTime) / RealSecondsPerSecond;

        /// <summary>
        /// A launch's reusable core stage at game time <paramref name="t"/>, after it let go of the rocket: position, velocity
        /// (km/s), where its nose points and which way its back faces.
        /// </summary>
        public void BoosterAt(LaunchRecord l, double t, out Vec3d position, out Vec3d velocity, out Vec3d nose, out Vec3d back)
        {
            double time = GetClimbTime(l, Math.Max(t, l.ascentEnd));
            GetReturn(l).At(time, out Vec3d p, out Vec3d v, out Vec3d n, out Vec3d b);
            Turn(Math.Max(t, l.ascentEnd), time, out double cos, out double sin);
            position = TurnZ(p, cos, sin);
            velocity = TurnZ(v, cos, sin);
            nose = TurnZ(n, cos, sin);
            back = TurnZ(b, cos, sin);
        }

        /// <summary>The climb's own clock: real seconds since lift-off at game time <paramref name="t"/>.</summary>
        public double GetClimbTime(LaunchRecord l, double t)
        {
            double cutOff = l.ascentEnd - l.coast, span = Math.Max(1e-6, cutOff - l.t0);
            if (t >= cutOff) return AscentProfile.BurnTime + (t - cutOff) * RealSecondsPerSecond;
            double x = Math.Max(0, (t - l.t0) / span);
            // Pace at the end = real pace: d(share)/dx = span / real length.
            double pace = span * RealSecondsPerSecond / AscentProfile.BurnTime;
            if (pace <= 1) return AscentProfile.BurnTime * x;
            double power = (pace - SlowShare) / (1 - SlowShare);
            return AscentProfile.BurnTime * (SlowShare * x + (1 - SlowShare) * Math.Pow(x, power));
        }

        /// <summary>
        /// Where a rocket is on its way to the transfer burn at game time <paramref name="t"/>, and which way it points:
        /// under power, or gliding round the parking orbit if it has to wait for its burn there. The rocket only becomes a
        /// tracked object at the first tick after that burn: until then this follows its transfer orbit, so it never waits.
        /// </summary>
        public void AscentAt(LaunchRecord l, double t, out Vec3d position, out Vec3d direction)
        {
            if (t > l.ascentEnd - l.coast)
            {
                (t > l.ascentEnd ? TransferOrbit(l) : ParkingOrbit(l)).StateAt(t, _k, out position, out Vec3d v);
                direction = v.Normalized;
                return;
            }
            double time = GetClimbTime(l, t);
            GetClimb(l).At(time, out Vec3d p, out _, out Vec3d d);
            Turn(t, time, out double cos, out double sin);
            position = TurnZ(p, cos, sin);
            direction = TurnZ(d, cos, sin);
        }

        /// <summary>How far through its climb a launch is shown (0 on the pad, 1 at engine cut-off and after).</summary>
        public static double AscentShare(LaunchRecord l, double t) =>
            Math.Max(0, Math.Min(1, (t - l.t0) / Math.Max(1e-6, l.ascentEnd - l.coast - l.t0)));

        /// <summary>
        /// The empty side boosters of a launch, falling back to the sea: where they are, which way they pointed when they let
        /// go and how many real seconds ago that was. False before they drop or once they are down.
        /// </summary>
        public bool TryGetSideBoosters(LaunchRecord l, double t, out Vec3d position, out Vec3d direction, out double since)
        {
            position = direction = default;
            since = 0;
            double time = GetClimbTime(l, t);
            if (time < AscentProfile.BoosterTime || time > AscentProfile.BoosterTime + AscentProfile.LongestFall) return false;
            var climb = GetClimb(l);
            if (time >= climb.ImpactTime) return false;
            Turn(t, time, out double cos, out double sin);
            position = TurnZ(climb.SideBoosterAt(time), cos, sin);
            climb.At(AscentProfile.BoosterTime, out _, out _, out Vec3d nose);
            direction = TurnZ(nose, cos, sin);
            since = time - AscentProfile.BoosterTime;
            return true;
        }

        /// <summary>
        /// The climb is a path over the ground, and the ground turns at game speed while the climb is in slow motion: turn
        /// the climb's frame (pad at longitude 0 at lift-off) so that the rocket stays over the right spot.
        /// </summary>
        private void Turn(double t, double climbTime, out double cos, out double sin)
        {
            double angle = OrbitMath.SiteLongitude(0, t, _k) - climbTime / RealSecondsPerSecond * _k.EarthRotationRate;
            cos = Math.Cos(angle);
            sin = Math.Sin(angle);
        }

        private static Vec3d TurnZ(Vec3d p, double cos, double sin) => new Vec3d(p.x * cos - p.y * sin, p.x * sin + p.y * cos, p.z);
    }
}
