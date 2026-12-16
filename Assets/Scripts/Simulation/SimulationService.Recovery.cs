using System;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>
    /// Asteroids and recovery missions. Asteroids fall in, are captured on their own orbits and leave again after
    /// a while. The player recovers one by flying a ship to it: they choose the launch time, the inclination, how
    /// long to coast in the parking orbit before the transfer burn and the apoapsis of the transfer orbit, and the ship grabs the asteroid if the two pass within capture
    /// range during the ship's first orbit. <see cref="PlanRecovery"/> and <see cref="PredictMiss"/> are what the
    /// preview shows and exactly what the flight does.
    /// </summary>
    public sealed partial class SimulationService
    {
        private const int MissSamples = 96, ScanSamples = 40, RefineSteps = 40;

        // ------------------------------------------------------------------ queries

        public bool TryGetAsteroid(int id, out Asteroid asteroid)
        {
            foreach (var a in State.asteroids)
                if (a.id == id) { asteroid = a; return true; }
            asteroid = null;
            return false;
        }

        /// <summary>Lowest inclination the ship can fly (the launch site's latitude) and the highest (retrograde mirror).</summary>
        public double MinRecoveryInclination => Math.Abs(Config.LaunchLatitude);
        public double MaxRecoveryInclination => Math.PI - Math.Abs(Config.LaunchLatitude);

        /// <summary>Lowest apoapsis a recovery ship can be sent to.</summary>
        public double MinRecoveryApogee => Config.parkingRadius + 0.05;
        public double MaxRecoveryApogee => Config.shells[Config.shells.Length - 1].outerRadius;

        /// <summary>How close the ship must pass to grab the asteroid.</summary>
        public double CaptureRange(Asteroid a) => Config.recoveryCaptureFraction * a.orbit.a;

        /// <summary>Mission cost: the base launch cost of the shell the ship's apoapsis lies in (no slot pricing), with the loadout.</summary>
        public double GetRecoveryCost(double apogee) =>
            Config.shells[BandOf(apogee)].launchCost * Config.recoveryCostFactor * Mods.launchCostMultiplier * (1 + GetLaunchModCostFraction());

        /// <summary>
        /// What recovering <paramref name="a"/> pays right now: its reward times the income multiplier, so a dirty
        /// sky cuts it like every other income.
        /// </summary>
        public double GetRecoveryPayout(Asteroid a) => a.reward * SustainabilityMultiplier;

        /// <summary>Small debris a recovery of <paramref name="a"/> would sweep from its band right now.</summary>
        public double GetRecoverySweep(Asteroid a) => GetUntrackedDebris(BandOf(a.orbit.a)) * Config.recoverySweepFraction;

        public bool CanLaunchRecovery(double apogee) => State.launchCooldown <= 0 && State.money >= GetRecoveryCost(apogee);

        /// <summary>One revolution of the parking orbit: the longest useful coast.</summary>
        public double ParkingPeriod => OrbitMath.Period(Config.parkingRadius, _k);

        /// <summary>
        /// The flight of a recovery ship to asteroid <paramref name="asteroidId"/>, launched at <paramref name="t0"/>
        /// into inclination <paramref name="inclination"/>, coasting <paramref name="coast"/> seconds in the parking
        /// orbit, then burning onto a transfer orbit with its apoapsis at <paramref name="apogee"/> (on the far side
        /// of the orbit from the burn).
        /// </summary>
        public LaunchRecord PlanRecovery(int asteroidId, double t0, double inclination, double apogee, double coast)
        {
            coast = Math.Max(0, Math.Min(ParkingPeriod, coast));
            double inc = Math.Max(MinRecoveryInclination, Math.Min(MaxRecoveryInclination, inclination));
            double ra = Math.Max(MinRecoveryApogee, Math.Min(MaxRecoveryApogee, apogee));
            OrbitMath.LaunchPlane(Config.LaunchLatitude, OrbitMath.SiteLongitude(0, t0, _k), inc, out double raan, out double u0);
            OrbitMath.Hohmann(Config.parkingRadius, ra, _k, out _, out _, out double transfer);
            double ascentEnd = t0 + Config.ascentTime + coast;
            double coastAngle = coast * 2 * Math.PI / ParkingPeriod;
            return new LaunchRecord
            {
                shell = BandOf(ra), family = FamilyOf(inc), mods = State.launchMods, t0 = t0, ascentEnd = ascentEnd,
                fairingTime = ascentEnd + transfer * Config.fairingJettisonAt, arrivalTime = ascentEnd + transfer,
                raan = raan, inclination = inc, perigeeU = u0 + AscentDownrange + coastAngle, coast = coast,
                targetAsteroid = asteroidId, apogeeRadius = ra
            };
        }

        /// <summary>End of a recovery ship's search: one full transfer orbit after cut-off (back at perigee).</summary>
        public double RecoveryEnd(LaunchRecord l) => l.ascentEnd + 2 * (l.arrivalTime - l.ascentEnd);

        /// <summary>
        /// Closest approach between a recovery flight and its asteroid while the ship is searching and the asteroid
        /// is in orbit. Returns the distance (infinity if the two never overlap in time) and when it happens.
        /// </summary>
        public double PredictMiss(LaunchRecord l, Asteroid a, out double tMin) => Closest(l, a, MissSamples, true, out tMin);

        /// <summary>
        /// Scans launch times from <paramref name="from"/> to <paramref name="to"/> for the one whose flight passes
        /// closest to the asteroid (other settings fixed). Returns that launch time; miss is its distance.
        /// </summary>
        public double FindBestLaunchTime(Asteroid a, double inclination, double apogee, double coast, double from, double to, double step, out double miss)
        {
            double bestT = from;
            miss = double.PositiveInfinity;
            for (double t = from; t <= to; t += step)
            {
                double d = Closest(PlanRecovery(a.id, t, inclination, apogee, coast), a, ScanSamples, false, out _);
                if (d < miss) { miss = d; bestT = t; }
            }
            // Refine the launch time around the best sample.
            double lo = Math.Max(from, bestT - step), hi = Math.Min(to, bestT + step);
            for (int it = 0; it < RefineSteps; it++)
            {
                double m1 = lo + (hi - lo) / 3, m2 = hi - (hi - lo) / 3;
                double d1 = Closest(PlanRecovery(a.id, m1, inclination, apogee, coast), a, MissSamples, true, out _);
                double d2 = Closest(PlanRecovery(a.id, m2, inclination, apogee, coast), a, MissSamples, true, out _);
                if (d1 < d2) hi = m2; else lo = m1;
            }
            bestT = 0.5 * (lo + hi);
            double refined = Closest(PlanRecovery(a.id, bestT, inclination, apogee, coast), a, MissSamples, true, out _);
            if (refined < miss) miss = refined;
            return bestT;
        }

        private double Closest(LaunchRecord l, Asteroid a, int samples, bool refine, out double tMin)
        {
            var ship = TransferOrbit(l);
            double t1 = Math.Max(l.ascentEnd, a.arrival), t2 = Math.Min(RecoveryEnd(l), a.departure);
            tMin = l.arrivalTime;
            if (t2 <= t1) return double.PositiveInfinity;
            double h = (t2 - t1) / samples, best = double.PositiveInfinity;
            for (int i = 0; i <= samples; i++)
            {
                double t = t1 + h * i;
                double d = Distance(ship, a.orbit, t);
                if (d < best) { best = d; tMin = t; }
            }
            return refine ? Refine(ship, a.orbit, Math.Max(t1, tMin - h), Math.Min(t2, tMin + h), ref tMin, best) : best;
        }

        private double Distance(in OrbitalElements ship, in OrbitalElements rock, double t) =>
            (ship.PositionAt(t, _k) - rock.PositionAt(t, _k)).Length;

        /// <summary>Ternary search for the closest approach inside [lo, hi].</summary>
        private double Refine(in OrbitalElements ship, in OrbitalElements rock, double lo, double hi, ref double tMin, double best)
        {
            for (int it = 0; it < RefineSteps; it++)
            {
                double m1 = lo + (hi - lo) / 3, m2 = hi - (hi - lo) / 3;
                if (Distance(ship, rock, m1) < Distance(ship, rock, m2)) hi = m2; else lo = m1;
            }
            double t = 0.5 * (lo + hi), d = Distance(ship, rock, t);
            if (d < best) { best = d; tMin = t; }
            return best;
        }

        // ------------------------------------------------------------------ commands

        /// <summary>
        /// Sends a recovery ship to asteroid <paramref name="asteroidId"/>, launching at <paramref name="t0"/> (now if
        /// that has passed; later launches wait on the pad). Uses the launch loadout and the manual launch cooldown.
        /// </summary>
        public bool LaunchRecovery(int asteroidId, double t0, double inclination, double apogee, double coast)
        {
            if (!TryGetAsteroid(asteroidId, out var a) || State.simTime >= a.departure) return false;
            foreach (var other in State.launches)
                if (other.targetAsteroid == asteroidId) return false; // one ship per asteroid
            if (!CanLaunchRecovery(apogee)) return false;
            double cost = GetRecoveryCost(apogee);
            State.money -= cost;
            var l = PlanRecovery(asteroidId, Math.Max(State.simTime, t0), inclination, apogee, coast);
            l.id = State.nextId++;
            State.launches.Add(l);
            State.launchCooldown = GetLaunchCooldownDuration();
            Push(SimEventType.RecoveryLaunch, l.shell, cost, l.family, l.mods, l.id, asteroidId, SitePosition(l.t0));
            return true;
        }

        // ------------------------------------------------------------------ tick

        private void StepAsteroids(double now, double dt)
        {
            var list = State.asteroids;
            for (int i = list.Count - 1; i >= 0; i--)
            {
                var a = list[i];
                if (now - dt < a.arrival && now >= a.arrival)
                    Push(SimEventType.AsteroidCaptured, BandOf(a.orbit.a), GetRecoveryPayout(a), 0, 0, a.id, 0, a.orbit.PositionAt(now, _k));
                if (now >= a.departure)
                {
                    Push(SimEventType.AsteroidDeparted, BandOf(a.orbit.a), 0, 0, 0, a.id, 0, a.orbit.PositionAt(now, _k));
                    list.RemoveAt(i);
                }
            }

            State.asteroidTimer -= dt;
            if (State.asteroidTimer > 0) return;
            State.asteroidTimer = Lerp(Config.asteroidIntervalMin, Config.asteroidIntervalMax, AsteroidRand());
            if (list.Count < Config.maxAsteroids) SpawnAsteroid(now);
        }

        private void SpawnAsteroid(double now)
        {
            // Pick a shell by weight, then a capture radius inside it (clear of the band edges and of reentry;
            // asteroids feel no drag, so LEO ones stay put among the satellites).
            var w = Config.asteroidShellWeights;
            double total = 0;
            for (int s = 0; s < Config.shells.Length; s++) total += s < w.Length ? w[s] : 0;
            double pick = AsteroidRand() * total;
            int shell = 0;
            for (; shell < Config.shells.Length - 1; shell++)
            {
                pick -= shell < w.Length ? w[shell] : 0;
                if (pick <= 0) break;
            }
            var sc = Config.shells[shell];
            double inner = Math.Max(sc.innerRadius, Config.reentryRadius + 0.05), outer = sc.outerRadius;
            double rp = Lerp(inner + 0.1 * (outer - inner), outer - 0.15 * (outer - inner), AsteroidRand());
            double e = 0.06 * AsteroidRand();
            double inc = AsteroidRand() * Config.asteroidMaxInclination * Math.PI / 180;
            if (AsteroidRand() < Config.asteroidRetrogradeChance) inc = Math.PI - inc;
            double arrival = now + Config.asteroidFallTime;

            var orbit = new OrbitalElements
            {
                a = rp / (1 - e), e = e, i = inc, raan = AsteroidRand() * 2 * Math.PI, argp = AsteroidRand() * 2 * Math.PI,
                m0 = 0, epoch = arrival // captured at periapsis
            };
            orbit.UpdateRates(_k);
            var a = new Asteroid
            {
                id = State.nextId++, orbit = orbit, arrival = arrival,
                departure = arrival + Lerp(Config.asteroidStayMin, Config.asteroidStayMax, AsteroidRand()),
                reward = sc.launchCost * Lerp(Config.asteroidRewardMin, Config.asteroidRewardMax, AsteroidRand()),
                entryFactor = Lerp(1.5, 1.9, AsteroidRand())
            };
            State.asteroids.Add(a);
        }

        /// <summary>
        /// A recovery ship in flight (rocket at index <paramref name="ri"/>): grabs its asteroid if they passed within
        /// capture range during the last tick, else deorbits once its search orbit is over or its target is gone.
        /// Returns true when the mission is finished.
        /// </summary>
        private bool StepRecovery(LaunchRecord l, int ri, double now, double dt)
        {
            var ship = State.objects[ri];
            bool found = TryGetAsteroid(l.targetAsteroid, out var a);
            double end = RecoveryEnd(l);
            if (found)
            {
                double t1 = Math.Max(Math.Max(now - dt, l.ascentEnd), a.arrival), t2 = Math.Min(now, a.departure);
                if (t2 > t1)
                {
                    double best = double.PositiveInfinity, tMin = t1;
                    const int N = 8;
                    double h = (t2 - t1) / N;
                    for (int i = 0; i <= N; i++)
                    {
                        double d = Distance(ship.orbit, a.orbit, t1 + h * i);
                        if (d < best) { best = d; tMin = t1 + h * i; }
                    }
                    best = Refine(ship.orbit, a.orbit, Math.Max(t1, tMin - h), Math.Min(t2, tMin + h), ref tMin, best);
                    if (best <= CaptureRange(a))
                    {
                        double payout = GetRecoveryPayout(a);
                        State.money += payout;
                        State.totalEarned += payout;
                        State.asteroidsRecovered++;
                        // The ship and its catch sweep the asteroid's band clean on the way home.
                        int band = BandOf(a.orbit.a);
                        double swept = RemoveUntracked(band, GetRecoverySweep(a));
                        State.asteroids.Remove(a);
                        Vec3d where = ship.orbit.PositionAt(tMin, _k);
                        Push(SimEventType.AsteroidRecovered, l.shell, payout, best, (int)Math.Round(swept), a.id, l.id, where);
                        if (swept > 0) Push(SimEventType.ManualClean, band, swept, 0, 0, 0, 0, where);
                        MarkDead(ri); // the ship and its catch head home
                        return true;
                    }
                }
            }
            if (found && now < end && now < a.departure) return false;

            // Missed (or the target left): the ship burns its perigee into the atmosphere and reenters.
            ship.kind = ObjectKind.UpperStage;
            ship.orbit = OrbitMath.RetroBurn(ship.orbit, now, DeorbitPeriapsis, _k);
            ship.ballistic = 3;
            ship.mass = Config.upperStageMass;
            Push(SimEventType.RecoveryMissed, l.shell, 0, 0, l.mods, l.targetAsteroid, l.id, _pos[ri]);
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
