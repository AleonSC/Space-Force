using System;
using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>Which of the possible flights to an asteroid the planner picks.</summary>
    public enum MissionPriority { Cheapest, Fastest }

    /// <summary>A mining mission as planned: the exact flight, what it costs and what it brings home.</summary>
    public sealed class MiningPlan
    {
        public LaunchRecord flight;
        public MissionPriority priority;
        public double cost;
        /// <summary>Delta-v (velocity units) of the launch, of matching speed with the asteroid, and of the burn home.</summary>
        public double launchDv, meetDv, returnDv;
        public double TotalDv => launchDv + meetDv + returnDv;
    }

    /// <summary>
    /// Asteroids and the missions that mine them. An asteroid falls in, brakes into orbit, usually far beyond GEO,
    /// and leaves again after a while. The planner works out the whole flight of a mining ship: when to lift off, how
    /// long to coast in the parking orbit, the half-orbit up that ends exactly where the asteroid will be, the burn
    /// that matches its speed, and the way back down. The ship then flies that plan by the same orbital mechanics as
    /// everything else, so it always arrives; only debris can stop it.
    /// </summary>
    public sealed partial class SimulationService
    {
        /// <summary>Launch hardware a mining ship uses from the loadout (the rest is for satellites).</summary>
        private const int MissionMods = (int)(LaunchMod.ReusableBooster | LaunchMod.Shield);
        /// <summary>Seconds between planning a launch and the earliest lift-off.</summary>
        private const double PlanLead = 1;

        // ------------------------------------------------------------------ queries

        public bool TryGetAsteroid(int id, out Asteroid asteroid)
        {
            foreach (var a in State.asteroids)
                if (a.id == id) { asteroid = a; return true; }
            asteroid = null;
            return false;
        }

        /// <summary>The ship on its way to (or back from) an asteroid, or null.</summary>
        public LaunchRecord GetMission(int asteroidId)
        {
            foreach (var l in State.launches)
                if (l.targetAsteroid == asteroidId) return l;
            return null;
        }

        /// <summary>True while a ship can still be sent: it has ore, nobody is on the way, and it is not leaving.</summary>
        public bool IsMineable(Asteroid a) => !a.mined && State.simTime < a.departure && GetMission(a.id) == null;

        /// <summary>What a second of mission budget is worth: the company's income, with a floor for small ones.</summary>
        private double MissionScale => Math.Max(Config.asteroidMinimumIncome, IncomePerSecond);

        /// <summary>
        /// What a ship sent to <paramref name="a"/> now will be paid when it lands: bigger asteroids have more ore, and a
        /// bigger company sends a bigger ship. Fixed at launch.
        /// </summary>
        public double GetOreValue(Asteroid a) =>
            MissionScale * Config.asteroidOreSeconds * Mods.asteroidMultiplier *
            Math.Pow(Math.Max(1, a.diameter / Config.asteroidDiameterMin), Config.asteroidOreSizePower);

        /// <summary>Price of a mission needing <paramref name="deltaV"/> in total: the rocket equation.</summary>
        public double GetMissionCost(double deltaV) =>
            MissionScale * Config.recoveryCostSeconds * Math.Exp((deltaV - Config.recoveryReferenceDeltaV) / Config.exhaustVelocity) *
            Mods.launchCostMultiplier * (1 + GetLaunchModCostFraction(State.launchMods & MissionMods));

        // ------------------------------------------------------------------ planning

        /// <summary>
        /// Plans a mission to an asteroid: looks at every moment it could be met, works out the flight that gets there,
        /// and returns the cheapest or the quickest one. Null if none fits before the asteroid leaves.
        /// </summary>
        public MiningPlan PlanMission(Asteroid a, MissionPriority priority)
        {
            if (!IsMineable(a)) return null;
            double now = State.simTime, earliest = now + PlanLead;
            double from = Math.Max(a.arrival, earliest), to = a.departure - Config.recoveryMiningTime - 1;
            var found = new List<(double score, double meet, int way)>();
            const int Steps = 600;
            // No later than a full wait on the pad, one turn of the parking orbit and the longest climb.
            to = Math.Min(to, earliest + Config.recoveryMaxWait + Config.ascentTime + ParkingPeriod + OrbitMath.Period(0.5 * (Config.parkingRadius + a.orbit.Apoapsis), _k) * 0.5);
            double step = Math.Max(0.5, (to - from) / Steps);
            for (double meet = from; meet <= to; meet += step)
                for (int way = -1; way <= 1; way += 2)
                {
                    var l = FlightTo(a, meet, way, false);
                    if (l == null || l.t0 < earliest || l.t0 > earliest + Config.recoveryMaxWait) continue;
                    double score = priority == MissionPriority.Fastest ? l.landTime : MissionDeltaV(l, a, out _, out _, out _);
                    found.Add((score, meet, way));
                }
            found.Sort((x, y) => x.score.CompareTo(y.score));
            foreach (var f in found)
            {
                // The best one, worked out exactly (in rare cases that turns out not to be flyable: take the next).
                var plan = new MiningPlan { priority = priority, flight = FlightTo(a, f.meet, f.way, true) };
                if (plan.flight == null || plan.flight.t0 < now) continue;
                double dv = MissionDeltaV(plan.flight, a, out plan.launchDv, out plan.meetDv, out plan.returnDv);
                plan.cost = GetMissionCost(dv);
                return plan;
            }
            return null;
        }

        /// <summary>One revolution of the parking orbit.</summary>
        public double ParkingPeriod => OrbitMath.Period(Config.parkingRadius, _k);

        /// <summary>
        /// The flight whose apogee is at the asteroid at time <paramref name="meet"/>. The burn has to happen on the
        /// far side of the Earth from the meeting point, half a transfer orbit earlier; the plane has to hold that
        /// point and the launch pad (which turns with the Earth) at lift-off; and the coast in the parking orbit makes
        /// up the angle between them. <paramref name="way"/> = 1 or -1 picks which way round the ship goes. With
        /// <paramref name="exact"/> the plan also cancels the drift the Earth's bulge causes on the way.
        /// </summary>
        private LaunchRecord FlightTo(Asteroid a, double meet, int way, bool exact)
        {
            Vec3d target = a.orbit.PositionAt(meet, _k);
            double r = target.Length;
            Vec3d there = target / r, aim = there * -1;
            LaunchRecord l = null;
            for (int pass = 0; pass < (exact ? 8 : 1); pass++)
            {
                l = FlightThrough(aim, r, meet, way, l);
                if (l == null) return null;
                // Where the transfer really ends (its plane and apsides turn a little on the way): aim off by the miss.
                if (exact) aim = (aim + TransferOrbit(l).PositionAt(meet, _k).Normalized - there).Normalized;
            }
            l.targetAsteroid = a.id;
            l.leaveTime = meet + Config.recoveryMiningTime;
            var home = ReturnOrbit(l, a);
            l.landTime = l.leaveTime + OrbitMath.TimeFromApoapsis(home, Config.reentryRadius);
            return l;
        }

        /// <summary>
        /// A flight with its transfer burn in direction <paramref name="burn"/>, at its apogee at time <paramref name="meet"/>. With a
        /// <paramref name="meetRadius"/> it is there on the way up instead, opposite <paramref name="burn"/>, and burns earlier.
        /// </summary>
        private LaunchRecord FlightThrough(Vec3d burn, double apogee, double meet, int way, LaunchRecord previous, double meetRadius = 0)
        {
            double parkingRate = 2 * Math.PI / ParkingPeriod;
            double a = 0.5 * (Config.parkingRadius + apogee), climb = OrbitMath.Period(a, _k) * 0.5, early = 0;
            if (meetRadius > 0)
            {
                var path = new OrbitalElements { a = a, e = apogee / a - 1, meanMotion = Math.PI / climb };
                climb -= OrbitMath.TimeFromApoapsis(path, meetRadius);
                early = Math.PI - OrbitMath.TrueAnomaly(path.a, path.e, meetRadius);
            }
            if (previous != null)
            {
                climb = previous.arrivalTime - previous.ascentEnd;
                var parking = ParkingOrbit(previous);
                parkingRate = parking.meanMotion + parking.argpDot;
            }
            double burnTime = meet - climb, t0 = burnTime - Config.ascentTime, angle = 0, downrange = 0;
            Vec3d site = default, normal = default;
            // The pad moves only a little during the coast, so this settles in a few rounds.
            bool settled = false;
            for (int it = 0; it < 30 && !settled; it++)
            {
                site = SitePosition(t0 + AscentLag).Normalized;
                Vec3d cross = Vec3d.Cross(site, burn);
                double sin = cross.Length;
                if (sin < 0.02) return null; // straight above or below the pad: any plane would do
                normal = cross * (way / sin);
                downrange = AscentDownrange(Math.Acos(Math.Max(-1, Math.Min(1, normal.z))));
                double turn = Math.Atan2(sin * way, Vec3d.Dot(site, burn)) + early - downrange;
                if (it == 0) angle = turn < 0 ? turn + 2 * Math.PI : turn;
                else angle += Kepler.Wrap(turn - angle); // the same revolution as before
                double next = burnTime - Config.ascentTime - angle / parkingRate;
                settled = Math.Abs(next - t0) < 1e-10;
                t0 = next;
            }
            if (!settled || angle < 0) return null;
            double inc = Math.Acos(Math.Max(-1, Math.Min(1, normal.z)));
            double raan = Math.Atan2(normal.x, -normal.y);
            Vec3d node = new Vec3d(Math.Cos(raan), Math.Sin(raan), 0);
            double u0 = Math.Atan2(Vec3d.Dot(site, Vec3d.Cross(normal, node)), Vec3d.Dot(site, node));
            var l = new LaunchRecord
            {
                t0 = t0, raan = raan, inclination = inc, perigeeU = u0 + downrange, apogeeRadius = apogee, meetRadius = meetRadius,
                shell = BandOf(apogee), family = FamilyOf(0, inc), mods = State.launchMods & MissionMods
            };
            CoastTo(l, l.perigeeU + angle);
            Schedule(l);
            return l;
        }

        /// <summary>Total delta-v of a mission: lift-off, matching the asteroid's speed at the apogee, and the braking burn
        /// that drops the ship back into the atmosphere.</summary>
        private double MissionDeltaV(LaunchRecord l, Asteroid a, out double launch, out double meet, out double home)
        {
            var transfer = TransferOrbit(l);
            launch = OrbitMath.AscentDeltaV(OrbitMath.VisViva(Config.parkingRadius, transfer.a, _k), l.inclination, Config.LaunchLatitude, Config.ascentLosses, _k);
            transfer.StateAt(l.arrivalTime, _k, out _, out Vec3d ship);
            a.orbit.StateAt(l.arrivalTime, _k, out _, out Vec3d rock);
            meet = (rock - ship).Length;
            a.orbit.StateAt(l.leaveTime, _k, out _, out rock);
            ReturnOrbit(l, a).StateAt(l.leaveTime, _k, out _, out ship);
            home = (rock - ship).Length;
            return launch + meet + home;
        }

        /// <summary>The way home: from the asteroid's orbit, a braking burn drops the ship back to the Earth.</summary>
        public OrbitalElements ReturnOrbit(LaunchRecord l, Asteroid a) => OrbitMath.RetroBurn(a.orbit, l.leaveTime, DeorbitPeriapsis, _k);

        // ------------------------------------------------------------------ commands

        public bool CanLaunchMission(MiningPlan plan) =>
            plan != null && State.launchCooldown <= 0 && State.money >= plan.cost && plan.flight.t0 >= State.simTime &&
            TryGetAsteroid(plan.flight.targetAsteroid, out var a) && IsMineable(a);

        /// <summary>Sends a mining ship on a planned flight. It waits on the pad until its launch window.</summary>
        public bool LaunchMission(MiningPlan plan)
        {
            if (!CanLaunchMission(plan)) return false;
            TryGetAsteroid(plan.flight.targetAsteroid, out var a);
            var l = plan.flight;
            l.id = State.nextId++;
            l.payout = GetOreValue(a);
            State.money -= plan.cost;
            State.launches.Add(l);
            State.launchCooldown = GetLaunchCooldownDuration();
            Push(SimEventType.RecoveryLaunch, l.shell, plan.cost, l.family, l.mods, l.id, a.id, SitePosition(l.t0));
            return true;
        }

        // ------------------------------------------------------------------ tick

        private double _asteroidsSeen = double.NaN;

        private void StepAsteroids(double now)
        {
            var list = State.asteroids;
            double before = double.IsNaN(_asteroidsSeen) ? now : _asteroidsSeen;
            _asteroidsSeen = now;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var a = list[i];
                if (before < a.arrival && now >= a.arrival)
                    Push(SimEventType.AsteroidCaptured, BandOf(a.orbit.a), GetOreValue(a), 0, 0, a.id, 0, a.orbit.PositionAt(now, _k));
                if (before < a.departure && now >= a.departure)
                    Push(SimEventType.AsteroidDeparted, BandOf(a.orbit.a), 0, 0, a.mined ? 1 : 0, a.id, 0, a.orbit.PositionAt(now, _k));
                if (now >= a.departure + Config.asteroidFallTime) list.RemoveAt(i); // out of sight
            }

            State.asteroidTimer -= now - before;
            if (State.asteroidTimer > 0) return;
            State.asteroidTimer = Lerp(Config.asteroidIntervalMin, Config.asteroidIntervalMax, AsteroidRand());
            if (list.Count < Config.maxAsteroids) SpawnAsteroid(now);
        }

        private void SpawnAsteroid(double now)
        {
            // Small asteroids far outnumber big ones: the number above a size falls as one over that size.
            double diameter = 1 / Lerp(1 / Config.asteroidDiameterMin, 1 / Config.asteroidDiameterMax, AsteroidRand());
            // Nearly all stay far out; now and then one dips right down among the satellites once per orbit.
            bool close = AsteroidRand() < Config.asteroidCloseChance;
            double rp = Lerp(Config.asteroidOrbitMin, Config.asteroidOrbitMax, AsteroidRand());
            double e = Config.asteroidMaxEccentricity * AsteroidRand();
            if (close)
            {
                double low = Lerp(Config.asteroidCloseMin, Config.asteroidCloseMax, AsteroidRand());
                e = (rp - low) / (rp + low);
                rp = low;
            }
            double inc = AsteroidRand() * Config.asteroidMaxInclination * Math.PI / 180;
            if (AsteroidRand() < Config.asteroidRetrogradeChance) inc = Math.PI - inc;
            double arrival = now + Config.asteroidFallTime;

            var orbit = new OrbitalElements
            {
                a = rp / (1 - e), e = e, i = inc, raan = AsteroidRand() * 2 * Math.PI, argp = AsteroidRand() * 2 * Math.PI,
                m0 = 0, epoch = arrival // brakes at the lowest point of its path
            };
            orbit.UpdateRates(_k);
            var a = new Asteroid
            {
                id = State.nextId++, orbit = orbit, diameter = diameter, arrival = arrival,
                departure = arrival + Lerp(Config.asteroidStayMin, Config.asteroidStayMax, AsteroidRand()),
                // A little faster than escape speed there: it comes from deep space.
                entryFactor = Math.Sqrt(2 / (1 + e)) * Lerp(1.04, 1.12, AsteroidRand())
            };
            State.asteroids.Add(a);
            Push(SimEventType.AsteroidSpotted, BandOf(orbit.a), diameter, GetOreValue(a), close ? 1 : 0, a.id, 0, orbit.PositionAt(arrival, _k));
        }

        /// <summary>
        /// A mining ship in flight (rocket at index <paramref name="ri"/>): matches the asteroid's orbit when it gets
        /// there, loads ore, then burns for home and is paid when it comes down. Returns true when the mission is over.
        /// </summary>
        private bool StepRecovery(LaunchRecord l, int ri, double now)
        {
            var ship = State.objects[ri];
            if (l.phase < 3 && now >= l.arrivalTime)
            {
                l.phase = 3;
                if (!TryGetAsteroid(l.targetAsteroid, out var a)) return Abandon(ship, now);
                ship.orbit = a.orbit; // the ship is at the asteroid; the burn gives it the same speed
                Push(SimEventType.MiningStarted, l.shell, 0, 0, l.mods, a.id, l.id, ship.orbit.PositionAt(now, _k));
            }
            if (l.phase == 3 && now >= l.leaveTime)
            {
                l.phase = 4;
                if (TryGetAsteroid(l.targetAsteroid, out var a)) a.mined = true;
                ship.orbit = OrbitMath.RetroBurn(ship.orbit, l.leaveTime, DeorbitPeriapsis, _k);
            }
            if (l.phase < 4 || now < l.landTime) return false;

            State.money += l.payout;
            State.totalEarned += l.payout;
            State.asteroidsRecovered++;
            Push(SimEventType.AsteroidRecovered, 0, l.payout, 0, 0, l.targetAsteroid, l.id, ship.orbit.PositionAt(l.landTime, _k));
            MarkDead(ri);
            return true;
        }

        /// <summary>The asteroid is gone (it never leaves with a ship planned for it, but a changed config could do it).</summary>
        private bool Abandon(SpaceObject ship, double now)
        {
            ship.kind = ObjectKind.UpperStage;
            ship.orbit = OrbitMath.RetroBurn(ship.orbit, now, DeorbitPeriapsis, _k);
            return true;
        }

        private static double Lerp(double a, double b, double t) => a + (b - a) * t;

        /// <summary>Xorshift32 on its own serialized stream (see <see cref="GameState.asteroidRngState"/>).</summary>
        private double AsteroidRand()
        {
            uint x = State.asteroidRngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            State.asteroidRngState = x;
            return x / 4294967296.0;
        }
    }
}
