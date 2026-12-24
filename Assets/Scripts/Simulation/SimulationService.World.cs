using System;
using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>The physical world: tracked objects, launches, the untracked debris field and collisions.</summary>
    public sealed partial class SimulationService
    {
        /// <summary>Speed a spent stage backs away with (velocity units, 100 m/s).</summary>
        public const double StagePush = 0.01;

        /// <summary>Target periapsis of deorbit burns: inside the reentry radius, above the ground.</summary>
        private double DeorbitPeriapsis => 0.5 * (Config.earthRadius + Config.reentryRadius);
        private const double GridCell = 0.15;
        private const int GridOffset = 64;

        private PhysicsConstants _k;
        private BreakupParams _bp;
        private readonly Func<double> _rand;
        private int _familyCount;
        private double[][,] _relSpeed;   // [shell][f, g]: mean relative-speed factor between inclination families
        private double[] _meanRelSpeed;  // [shell]: average over all family pairs

        private double[] _incomeWeight = Array.Empty<double>(); // satellites weighted by what their plane and modules earn
        private int[] _satellites = Array.Empty<int>(), _inFlight = Array.Empty<int>(), _trackedDebris = Array.Empty<int>();
        /// <summary>Tracked debris per shell that is not already on its way into the atmosphere.</summary>
        private int[] _capturable = Array.Empty<int>();
        private double[] _shellSpeed = Array.Empty<double>();
        /// <summary>Expected near misses per second across each shell's satellites, from the last tick.</summary>
        private double[] _closeCallRate = Array.Empty<double>(), _smallLossRate = Array.Empty<double>();
        private double[,] _fluxPerArea;  // [shell, family]: hits per second per unit cross-section, from the untracked field

        // Per-object scratch, aligned with State.objects indices.
        private Vec3d[] _pos = new Vec3d[256], _prev = new Vec3d[256];
        private bool[] _dead = new bool[256];
        private int _deadCount;
        private readonly Dictionary<int, int> _cellHead = new Dictionary<int, int>(1024);
        private int[] _cellNext = new int[256];

        public PhysicsConstants Physics => _k;

        // ------------------------------------------------------------------ setup

        private void InitWorld()
        {
            _k = Config.Physics;
            Moon = new MoonOrbit(_k);
            _bp = Config.Breakup;
            _familyCount = Config.FamilyCount;
            int n = State.shells.Length;
            _relSpeed = new double[n][,];
            _meanRelSpeed = new double[n];
            for (int s = 0; s < n; s++)
            {
                var rel = _relSpeed[s] = new double[_familyCount, _familyCount];
                double sum = 0;
                for (int f = 0; f < _familyCount; f++)
                for (int g = 0; g < _familyCount; g++)
                {
                    rel[f, g] = OrbitMath.MeanRelativeSpeedFactor(Config.FamilyInclination(s, f), Config.FamilyInclination(s, g), Config.relativeSpeedFloor);
                    sum += rel[f, g];
                }
                _meanRelSpeed[s] = sum / (_familyCount * _familyCount);
            }

            _incomeWeight = new double[n];
            _satellites = new int[n];
            _closeCallRate = new double[n];
            _smallLossRate = new double[n];
            _inFlight = new int[n];
            _shipsInFlight = new int[n];
            _hunters = new int[n];
            _sweepers = new int[n];
            _trackedDebris = new int[n];
            _capturable = new int[n];
            _shellSpeed = new double[n];
            _fluxPerArea = new double[n, _familyCount];
            for (int s = 0; s < n; s++) _shellSpeed[s] = OrbitMath.CircularSpeed(Config.shells[s].ringRadius, _k);

            InitLaser();

            if (State.version < 2) MigrateFromVersion1();
            else if (State.version < 3) MigrateFromVersion2();
            else if (State.version < 4) MigrateFromVersion3();
            State.version = GameState.CurrentVersion; // 5: cleanup ships (GrantShips)

            int maxId = 0;
            foreach (var o in State.objects) maxId = Math.Max(maxId, o.id);
            foreach (var l in State.launches) maxId = Math.Max(maxId, Math.Max(l.id, l.rocketId));
            foreach (var a in State.asteroids) maxId = Math.Max(maxId, a.id);
            State.nextId = Math.Max(State.nextId, maxId + 1);

            EnsureCapacity(State.objects.Count);
            for (int i = 0; i < State.objects.Count; i++)
            {
                State.objects[i].orbit.UpdateRates(_k);
                _pos[i] = _prev[i] = State.objects[i].orbit.PositionAt(State.simTime, _k);
            }
            UpdateFlux();
        }

        /// <summary>Version-3 saves: asteroids were small and close by, with ships steered by hand. They are dropped (the
        /// ship's price is lost), and the next asteroid is a new one.</summary>
        private void MigrateFromVersion3()
        {
            foreach (var l in State.launches)
                if (l.IsRecovery) State.objects.RemoveAll(o => o.id == l.rocketId);
            State.launches.RemoveAll(l => l.IsRecovery);
            foreach (var o in State.objects)
                if (o.kind == ObjectKind.DeadSatellite && o.ballistic <= 0) o.ballistic = 1; // dead satellites used to ignore drag
            DropAsteroids();
        }

        private void DropAsteroids()
        {
            State.asteroids.Clear();
            State.asteroidTimer = Config.asteroidFirstArrival;
        }

        // Version-2 saves used compressed distances: Earth 1, reentry 1.12, rings 1.9 / 2.5 / 3.5, band edges 2.2 / 3.0 / 6.0.
        private static readonly double[] V2Radii = { 1.0, 1.12, 1.9, 2.2, 2.5, 3.0, 3.5, 6.0 };

        /// <summary>
        /// Version-2 saves (compressed space): every orbit is moved to the same relative place in the real-scale
        /// bands (piecewise-linear in radius), keeping its shape, plane and phase. Flights in progress are dropped.
        /// </summary>
        private void MigrateFromVersion2()
        {
            var c = Config.shells;
            double[] now = { Config.earthRadius, Config.reentryRadius, c[0].ringRadius, c[0].outerRadius,
                             c[1].ringRadius, c[1].outerRadius, c[2].ringRadius, c[2].outerRadius };
            for (int i = State.objects.Count - 1; i >= 0; i--)
            {
                var o = State.objects[i];
                if (o.kind == ObjectKind.Rocket) { State.objects.RemoveAt(i); continue; }
                o.orbit.a = MapRadius(o.orbit.a, V2Radii, now);
                o.radius *= Config.satelliteRadius / 0.008; // collision radii shrank with the bigger space
                o.shell = BandOf(o.orbit.a);
            }
            State.launches.Clear();
            State.homebound.Clear();
            DropAsteroids();
        }

        private static double MapRadius(double r, double[] from, double[] to)
        {
            int last = from.Length - 1;
            if (r >= from[last]) return to[last] + (r - from[last]) * (to[last] - to[last - 1]) / (from[last] - from[last - 1]);
            for (int j = 1; j <= last; j++)
                if (r < from[j])
                    return to[j - 1] + (r - from[j - 1]) / (from[j] - from[j - 1]) * (to[j] - to[j - 1]);
            return r;
        }

        /// <summary>Version-1 saves (2D model): satellites become objects on spread orbits, debris becomes untracked.</summary>
        private void MigrateFromVersion1()
        {
            for (int s = 0; s < State.shells.Length; s++)
            {
                var sh = State.shells[s];
                for (int k = 0; k < sh.satelliteExpiry.Count; k++)
                {
                    int family = k % _familyCount;
                    var el = CircularOrbit(Config.shells[s].ringRadius, Config.FamilyInclination(s, family),
                        _rand() * Math.PI * 2, _rand() * Math.PI * 2, State.simTime);
                    var o = NewObject(ObjectKind.Satellite, el, s, family);
                    o.mods = k < sh.satelliteMods.Count ? sh.satelliteMods[k] : 0;
                    o.expiry = sh.satelliteExpiry[k];
                    State.objects.Add(o);
                }
                for (int f = 0; f < _familyCount; f++) sh.untracked[f] += sh.debris / _familyCount;
                sh.debris = 0;
                sh.satelliteExpiry.Clear();
                sh.satelliteMods.Clear();
            }
            DropAsteroids();
        }

        // ------------------------------------------------------------------ queries used by views

        /// <summary>Shell (altitude band) containing radius r.</summary>
        public int BandOf(double r)
        {
            var shells = Config.shells;
            for (int s = 0; s < shells.Length; s++)
                if (r < shells[s].outerRadius) return s;
            return shells.Length - 1;
        }

        /// <summary>Plane family nearest to an inclination, for debris in <paramref name="shell"/>.</summary>
        public int FamilyOf(int shell, double inclination)
        {
            int best = 0;
            double bestD = double.MaxValue;
            for (int f = 0; f < _familyCount; f++)
            {
                double d = Math.Abs(Config.FamilyInclination(shell, f) - inclination);
                if (d < bestD) { bestD = d; best = f; }
            }
            return best;
        }

        public bool TryGetObject(int id, out SpaceObject obj)
        {
            var list = State.objects;
            for (int i = 0; i < list.Count; i++)
                if (list[i].id == id) { obj = list[i]; return true; }
            obj = null;
            return false;
        }

        /// <summary>
        /// The flight a launch into <paramref name="shell"/> / <paramref name="family"/> starting at
        /// <paramref name="t0"/> will take (the preview and the launch itself use this, so they match exactly).
        /// </summary>
        public LaunchRecord PlanLaunch(int shell, int family, double t0, Payload payload = Payload.Satellite)
        {
            var sc = Config.shells[shell];
            double inc = Config.LaunchInclination(family);
            OrbitMath.LaunchPlane(Config.LaunchLatitude, OrbitMath.SiteLongitude(0, t0 + AscentLag, _k), inc, out double raan, out double u0);
            var l = new LaunchRecord
            {
                shell = shell, family = family, mods = Payloads.Mods(payload, State.launchMods), payload = payload, t0 = t0, raan = raan, inclination = inc,
                perigeeU = u0 + AscentDownrange(inc), equatorial = Config.IsEquatorial(shell, family),
                // Each satellite gets its own altitude slot; the next launch's is known in advance.
                apogeeRadius = Payloads.IsShip(payload) ? ShipRadius(shell) : sc.ringRadius + (Slot(State.nextId, 1) - 0.5) * sc.slotSpread
            };
            if (l.equatorial)
            {
                // Geostationary: burn where the parking orbit crosses the equator, so the apogee is over the equator
                // too and one burn there can both round the orbit and turn its plane. Either crossing will do; the
                // satellite then drifts up to 55 degrees along the ring to its own slot.
                var transfer = TransferOrbit(l);
                double lead = transfer.argpDot * Math.PI / transfer.meanMotion; // the apsides turn a little on the way up
                double node = Math.PI * Math.Ceiling((l.perigeeU + lead) / Math.PI);
                if (Slot(State.nextId, 2) < 0.5) node += Math.PI;
                CoastTo(l, node - lead);
                if (!Payloads.IsShip(payload)) l.drift = (Slot(State.nextId, 3) * 2 - 1) * MaxGeoDrift; // ships keep drifting
            }
            Schedule(l);
            return l;
        }

        /// <summary>Furthest a new geostationary satellite drifts from where it arrived (radians).</summary>
        private const double MaxGeoDrift = 55 * Math.PI / 180;

        /// <summary>A repeatable number in 0..1 for launch <paramref name="id"/>, so the preview and the launch agree.</summary>
        private static double Slot(int id, int salt)
        {
            uint x = (uint)id * 2654435761u ^ (uint)salt * 40503u;
            x ^= x >> 15; x *= 2246822519u; x ^= x >> 13; x *= 3266489917u; x ^= x >> 16;
            return x / 4294967296.0;
        }

        /// <summary>The parking orbit's elements for a launch: circular, passing its transfer burn at cut-off.</summary>
        public OrbitalElements ParkingOrbit(LaunchRecord l)
        {
            var el = new OrbitalElements { a = Config.parkingRadius, i = l.inclination, raan = l.raan, m0 = l.perigeeU, epoch = l.ascentEnd };
            el.UpdateRates(_k);
            return el;
        }

        /// <summary>Lets a planned launch coast round its parking orbit until its burn is at argument of latitude
        /// <paramref name="u"/> (its node drifts meanwhile, as the Earth's bulge makes it).</summary>
        private void CoastTo(LaunchRecord l, double u)
        {
            var parking = ParkingOrbit(l);
            l.coast = (u - l.perigeeU) / (parking.meanMotion + parking.argpDot);
            l.perigeeU = u;
            l.raan += parking.raanDot * l.coast;
        }

        /// <summary>Fills in a planned launch's times from its lift-off, coast and transfer orbit.</summary>
        private void Schedule(LaunchRecord l)
        {
            l.ascentEnd = l.t0 + Config.ascentTime + l.coast;
            var orbit = TransferOrbit(l);
            double transfer = Math.PI / orbit.meanMotion;
            if (l.meetRadius > 0) transfer -= OrbitMath.TimeFromApoapsis(orbit, l.meetRadius);
            l.fairingTime = l.ascentEnd + transfer * Config.fairingJettisonAt;
            l.arrivalTime = l.ascentEnd + transfer;
        }

        /// <summary>The transfer orbit of a planned or active launch (perigee at the transfer burn).</summary>
        public OrbitalElements TransferOrbit(LaunchRecord l)
        {
            double rp = Config.parkingRadius, ra = l.apogeeRadius > 0 ? l.apogeeRadius : Config.shells[l.shell].ringRadius;
            var el = new OrbitalElements
            {
                a = 0.5 * (rp + ra), e = (ra - rp) / (ra + rp), i = l.inclination, raan = l.raan,
                argp = l.perigeeU, m0 = 0, epoch = l.ascentEnd
            };
            el.UpdateRates(_k);
            return el;
        }

        /// <summary>
        /// The satellite's orbit right after the burn at apogee, and the time of the last trim onto its ring (0 if it
        /// is there already). Geostationary satellites first fly one turn on a slightly longer or shorter orbit, which
        /// moves them along the ring to their slot.
        /// </summary>
        public OrbitalElements InsertionOrbit(LaunchRecord l, out double trimAt)
        {
            var transfer = TransferOrbit(l);
            transfer.StateAt(l.arrivalTime, _k, out Vec3d p, out _);
            double r = p.Length;
            Vec3d normal = l.equatorial ? new Vec3d(0, 0, 1) : transfer.Normal(l.arrivalTime);
            Vec3d along = Vec3d.Cross(normal, p).Normalized;
            trimAt = 0;
            double a = r;
            if (l.drift != 0)
            {
                // One turn of the drift orbit takes less than a day to move east, more to move west.
                a = r * Math.Pow(1 - l.drift / (2 * Math.PI), 2.0 / 3.0);
            }
            var el = OrbitalElements.FromState(p, along * OrbitMath.VisViva(r, a, _k), l.arrivalTime, _k);
            if (l.drift != 0) trimAt = l.arrivalTime + el.Period;
            return el;
        }

        /// <summary>The circular orbit an object would be on after a burn that makes its orbit round, right where it is.</summary>
        private OrbitalElements Circularised(in OrbitalElements el, double t)
        {
            el.StateAt(t, _k, out Vec3d p, out Vec3d v);
            Vec3d along = Vec3d.Cross(Vec3d.Cross(p, v), p).Normalized;
            return OrbitalElements.FromState(p, along * OrbitMath.CircularSpeed(p.Length, _k), t, _k);
        }

        /// <summary>Launch site position at time t (it rotates with the Earth).</summary>
        public Vec3d SitePosition(double t) => OrbitMath.SitePosition(Config.LaunchLatitude, 0, t, _k);

        /// <summary>The orbit the first stage of a launch is left on: the transfer orbit, or the parking orbit if the upper stage
        /// does the burn (to the Moon).</summary>
        public OrbitalElements BoosterOrbit(LaunchRecord l)
        {
            (l.IsLunar ? ParkingOrbit(l) : TransferOrbit(l)).StateAt(l.ascentEnd, _k, out Vec3d p, out Vec3d v);
            return OrbitalElements.FromState(p, v - v.Normalized * StagePush, l.ascentEnd, _k);
        }

        // ------------------------------------------------------------------ tick

        private void StepWorld(double dt, bool conjunctions)
        {
            double now = State.simTime;
            var list = State.objects;
            EnsureCapacity(list.Count);
            for (int i = 0; i < list.Count; i++)
            {
                _prev[i] = _pos[i];
                _pos[i] = list[i].orbit.PositionAt(now, _k);
                _dead[i] = false;
            }
            _deadCount = 0;

            StepAsteroids(now);
            AdvanceLaunches(now, dt);
            LandBoosters(now);
            DragAndLifetimes(now, dt);
            UpdateFlux();
            if (conjunctions) Conjunctions(now, dt);
            FluxHits(now, dt);
            RunShips(now, dt);
            FireGroundLaser(dt);
            for (int s = 0; s < State.shells.Length; s++) UntrackedDynamics(s, now, dt);
            Compact();
            RefreshCounts();
            for (int s = 0; s < State.shells.Length; s++) CheckRunaway(s);
            if (conjunctions) UpdateWarnings(now);
            else if (_pathsValid) ClearWarnings();
        }

        // ------------------------------------------------------------------ launches

        private void DoLaunch(int shell, SimEventType type, int family, Payload payload)
        {
            var s = State.shells[shell];
            double cost = GetLaunchCost(shell, family, State.launchMods, payload);
            State.money -= cost;
            var l = PlanLaunch(shell, family, State.simTime, payload);
            l.id = State.nextId++;
            State.launches.Add(l);
            if (Payloads.IsShip(payload)) _shipsInFlight[shell]++;
            else _inFlight[shell] += SatellitesPerLaunch(l.mods);
            s.totalLaunches++;
            // Separation hardware: small untracked pieces in the low shell the ascent passes through.
            AddUntracked(BandOf(Config.parkingRadius), l.family, Config.shells[shell].launchDebris * Mods.launchDebrisMultiplier);
            Push(type, shell, l.family, cost, l.mods, l.id, 0, SitePosition(l.t0), payload);
        }

        private void AdvanceLaunches(double now, double dt)
        {
            var launches = State.launches;
            for (int k = 0; k < launches.Count; k++)
            {
                var l = launches[k];
                if (l.phase == 0 && now >= l.ascentEnd)
                {
                    // Main-engine cut-off at the parking radius: the rocket is on its transfer orbit.
                    var rocket = NewObject(ObjectKind.Rocket, TransferOrbit(l), l.shell, l.family);
                    rocket.mods = l.mods;
                    rocket.launchId = l.id;
                    rocket.mass = Config.upperStageMass + Config.satelliteMass + 2 * Config.fairingMass;
                    rocket.radius = Config.stageRadius;
                    rocket.ballistic = 0;
                    AddObject(rocket, now);
                    l.rocketId = rocket.id;
                    int boosterId = 0;
                    if (!LaunchMods.Has(l.mods, LaunchMod.ReusableBooster))
                    {
                        var booster = NewObject(ObjectKind.Booster, BoosterOrbit(l), BandOf(Config.parkingRadius), l.family);
                        AddObject(booster, now);
                        boosterId = booster.id;
                    }
                    else State.homebound.Add(new HomeboundBooster { flight = l, landTime = GetLandingTime(l) });
                    l.phase = 1;
                    Push(SimEventType.StageSeparation, l.shell, 0, 0, l.mods, l.id, boosterId, _pos[IndexOf(rocket.id)]);
                }
                int ri = l.phase > 0 ? IndexOf(l.rocketId) : -1;
                if (l.phase > 0 && !(l.IsLunar && l.phase == 3) && (ri < 0 || _dead[ri]))
                {
                    launches.RemoveAt(k--); // destroyed in flight (LaunchLost already reported)
                    continue;
                }
                if (l.IsLunar)
                {
                    // Its fairing fell back to the Earth during the climb: nothing more to drop on the way.
                    if (l.phase >= 1 && StepMoonFlight(l, ri, now)) launches.RemoveAt(k--);
                    continue;
                }
                if (l.phase == 1 && now >= l.fairingTime)
                {
                    var r = State.objects[ri];
                    r.orbit.StateAt(now, _k, out Vec3d p, out Vec3d v);
                    Vec3d side = Vec3d.Cross(r.orbit.Normal(now), v.Normalized);
                    double keep = FairingKeepChance;
                    for (int s = -1; s <= 1; s += 2)
                    {
                        if (keep < 1 && _rand() >= keep) continue; // caught for reuse (Clean Separation)
                        Vec3d fv = v + side * (0.03 * s) - v.Normalized * 0.01;
                        var fairing = NewObject(ObjectKind.Fairing, OrbitalElements.FromState(p + side * (0.004 * s), fv, now, _k),
                            BandOf(p.Length), l.family);
                        AddObject(fairing, now);
                    }
                    r.mass -= 2 * Config.fairingMass;
                    l.phase = 2;
                    Push(SimEventType.FairingJettison, l.shell, 0, 0, l.mods, l.id, 0, p);
                }
                if (l.IsRecovery)
                {
                    if (l.phase >= 1 && StepRecovery(l, ri, now)) launches.RemoveAt(k--);
                    continue;
                }
                if (l.phase >= 1 && now >= l.arrivalTime)
                {
                    Arrive(l, ri, now);
                    launches.RemoveAt(k--);
                }
            }
        }

        private void LandBoosters(double now)
        {
            var list = State.homebound;
            for (int k = 0; k < list.Count; k++)
            {
                if (now < list[k].landTime) continue;
                BoosterAt(list[k].flight, list[k].landTime, out Vec3d p, out _, out _, out _);
                Push(SimEventType.BoosterLanded, list[k].flight.shell, 0, 0, list[k].flight.mods, list[k].flight.id, 0, p);
                list.RemoveAt(k--);
            }
        }

        /// <summary>The burn at apogee: the payload becomes a satellite, the upper stage is left behind.</summary>
        private void Arrive(LaunchRecord l, int ri, double now)
        {
            var r = State.objects[ri];
            r.kind = ObjectKind.Satellite;
            r.payload = l.payload;
            r.orbit = InsertionOrbit(l, out r.stationAt);
            r.mass = Config.satelliteMass;
            r.radius = Config.satelliteRadius;
            r.ballistic = 1;
            r.shell = l.shell;
            r.lifespan = GetLifespan(l.shell, l.mods, l.payload);
            r.expiry = now + r.lifespan;
            r.born = now;
            r.clearUntil = now + Config.warningTime;
            r.orbit.StateAt(now, _k, out Vec3d pos, out Vec3d vel);
            _pos[ri] = _prev[ri] = pos;

            // Rideshare: the dispenser releases the other smallsats a little ahead and behind on the same ring.
            int extra = SatellitesPerLaunch(l.mods) - 1;
            for (int k = 1; k <= extra; k++)
            {
                double angle = 0.012 * ((k + 1) / 2) * (k % 2 == 1 ? 1 : -1);
                var orbit = r.orbit;
                orbit.m0 += angle;
                var sat = NewObject(ObjectKind.Satellite, orbit, l.shell, l.family);
                if (r.stationAt > 0) sat.stationAt = r.stationAt - angle / orbit.meanMotion;
                sat.mods = l.mods;
                sat.mass = Config.satelliteMass;
                sat.radius = Config.satelliteRadius;
                sat.ballistic = 1;
                sat.lifespan = r.lifespan;
                sat.expiry = r.expiry;
                AddObject(sat, now);
            }
            if (extra > 0) AddUntracked(l.shell, l.family, Config.rideshareDebris);

            int upperId = 0;
            if (!LaunchMods.Has(l.mods, LaunchMod.StageDisposal))
            {
                // It backs away with a small braking burn before it is shut down.
                var upper = NewObject(ObjectKind.UpperStage,
                    OrbitalElements.FromState(pos, vel - vel.Normalized * StagePush, now, _k), l.shell, l.family);
                AddObject(upper, now);
                upperId = upper.id;
            }
            Push(SimEventType.OrbitInsertion, l.shell, 0, 0, l.mods, r.id, upperId, pos, l.payload);
        }

        // ------------------------------------------------------------------ drag, reentry, lifetimes

        private void DragAndLifetimes(double now, double dt)
        {
            var list = State.objects;
            int n = list.Count;
            for (int i = 0; i < n; i++)
            {
                if (_dead[i]) continue;
                var o = list[i];
                if (o.kind == ObjectKind.Satellite)
                {
                    double drain = GetDrain(o);
                    if (drain != 1) o.expiry += (1 - drain) * dt; // a shield burns life faster, solar and ion slower
                    if (o.stationAt > 0 && now >= o.stationAt)
                    {
                        o.orbit = Circularised(o.orbit, o.stationAt); // on station: the last trim
                        o.stationAt = 0;
                    }
                    if (now >= o.expiry) Expire(i, o);
                    continue; // operational satellites station-keep against drag
                }
                if (o.kind == ObjectKind.Rocket) continue;
                if (!Sink(ref o.orbit, now, dt, o.ballistic))
                {
                    Kill(i, SimEventType.Reentry);
                    continue;
                }
                o.shell = BandOf(o.orbit.a);
            }
        }

        /// <summary>
        /// Drag on debris for one tick. Once the periapsis is inside the reentry radius the object flies down to it and burns
        /// up there (false), not instantly, so the descent stays visible.
        /// </summary>
        private bool Sink(ref OrbitalElements orbit, double now, double dt, double ballistic)
        {
            if (orbit.Periapsis >= OrbitMath.AtmosphereTop || OrbitMath.ApplyDrag(ref orbit, now, dt, ballistic, _k)) return true;
            return orbit.Apoapsis >= Config.reentryRadius && orbit.PositionAt(now + dt, _k).Length >= Config.reentryRadius;
        }

        private void Expire(int i, SpaceObject o)
        {
            o.clearUntil = State.simTime + Config.warningTime;
            if (o.IsShip || LaunchMods.Has(o.mods, LaunchMod.DeorbitKit) || Mods.deorbitChance > 0 && _rand() < Mods.deorbitChance)
            {
                Push(SimEventType.SatelliteDeorbited, o.shell, 0, 0, 0, o.id, 0, _pos[i], o.payload);
                // Retro-burn: the periapsis drops into the atmosphere and it reenters (visibly) instead of lingering.
                o.kind = ObjectKind.DeadSatellite;
                o.orbit = OrbitMath.RetroBurn(o.orbit, State.simTime, DeorbitPeriapsis, _k);
                o.ballistic = 3;
                return;
            }
            o.kind = ObjectKind.DeadSatellite;
            o.stationAt = 0;
            // Nothing holds it up any more: drag takes it down, much faster with a drag sail.
            o.ballistic = Mods.dragSails ? Config.dragSailBallistic : 1;
            AddUntracked(o.shell, o.family, Config.expiredSatelliteDebris);
            Push(SimEventType.SatelliteExpired, o.shell, 0, 0, 0, o.id, 0, _pos[i]);
        }

        // ------------------------------------------------------------------ tracked-tracked conjunctions

        private void Conjunctions(double now, double dt)
        {
            var list = State.objects;
            int n = list.Count;
            _cellHead.Clear();
            for (int i = 0; i < n; i++)
            {
                _cellNext[i] = -1;
                if (_dead[i] || !CanCollide(list[i], now)) continue;
                int key = CellKey(Mid(i));
                if (key < 0) continue;
                if (_cellHead.TryGetValue(key, out int head)) _cellNext[i] = head;
                _cellHead[key] = i;
            }

            int hits = 0;
            for (int i = 0; i < n && hits < Config.maxCollisionsPerTick; i++)
            {
                if (_dead[i] || !CanCollide(list[i], now)) continue;
                Vec3d m = Mid(i);
                int cx = Cell(m.x), cy = Cell(m.y), cz = Cell(m.z);
                for (int dz = -1; dz <= 1 && !_dead[i]; dz++)
                for (int dy = -1; dy <= 1 && !_dead[i]; dy++)
                for (int dx = -1; dx <= 1 && !_dead[i]; dx++)
                {
                    int key = Key(cx + dx, cy + dy, cz + dz);
                    if (key < 0 || !_cellHead.TryGetValue(key, out int j)) continue;
                    for (; j >= 0 && !_dead[i]; j = _cellNext[j])
                    {
                        if (j <= i || _dead[j]) continue;
                        var a = list[i]; var b = list[j];
                        // Operational satellites are coordinated (and station-keep): they never meet each other.
                        if (a.kind == ObjectKind.Satellite && b.kind == ObjectKind.Satellite) continue;
                        double reach = Reach(a, b);
                        double d = OrbitMath.ClosestApproach(_prev[i], _pos[i], _prev[j], _pos[j], dt, out double tMin);
                        if (d > reach) continue;
                        double s = dt > 0 ? tMin / dt : 1;
                        Vec3d where = _prev[i] + (_pos[i] - _prev[i]) * s;
                        Collide(i, j, now, where);
                        hits++;
                    }
                }
            }
        }

        /// <summary>Rockets lift off when their way past everything large is clear: only small debris can hit them.</summary>
        private static bool CanCollide(SpaceObject o, double now) => o.kind != ObjectKind.Rocket && now >= o.clearUntil;

        /// <summary>How close two objects have to come to collide.</summary>
        private double Reach(SpaceObject a, SpaceObject b) =>
            (a.radius + b.radius) * (a.kind == ObjectKind.Satellite || b.kind == ObjectKind.Satellite ? Config.satelliteReach : 1);

        private Vec3d Mid(int i) => (_prev[i] + _pos[i]) * 0.5;
        private static int Cell(double v) => (int)Math.Floor(v / GridCell);
        private static int Key(int x, int y, int z)
        {
            x += GridOffset; y += GridOffset; z += GridOffset;
            if (x < 0 || y < 0 || z < 0 || x >= 2 * GridOffset || y >= 2 * GridOffset || z >= 2 * GridOffset) return -1;
            return x | (y << 8) | (z << 16);
        }
        private static int CellKey(Vec3d p) => Key(Cell(p.x), Cell(p.y), Cell(p.z));

        /// <summary>Two tracked objects met: nobody acted on the warning. A shield may still save a satellite.</summary>
        private void Collide(int i, int j, double now, Vec3d where)
        {
            var list = State.objects;
            var a = list[i]; var b = list[j];
            a.orbit.StateAt(now, _k, out _, out Vec3d va);
            b.orbit.StateAt(now, _k, out _, out Vec3d vb);
            double vrel = (va - vb).Length;

            int sat = a.kind == ObjectKind.Satellite ? i : b.kind == ObjectKind.Satellite ? j : -1;
            if (sat >= 0 && list[sat].ShieldOn && _rand() < Config.shieldSatelliteSaveChance)
            {
                int other = sat == i ? j : i;
                Push(SimEventType.ShieldHit, list[sat].shell, 0, 0, 0, list[sat].id, list[other].id, where);
                BreakUp(other, Config.smallDebrisMass * 10, vrel, where, now, list[sat].id);
                return;
            }

            // Both break up: one breakup event with both masses, debris carries their combined momentum.
            double m = a.mass + b.mass;
            Vec3d v = (va * a.mass + vb * b.mass) / m;
            State.shells[BandOf(where.Length)].totalCollisions++;
            SpawnFragments(a.mass, b.mass, vrel, where, v, now, a.family, out int made);
            Lose(i, b.id, where, made, false);
            Lose(j, a.id, where, made, false);
        }

        // ------------------------------------------------------------------ flux from untracked debris

        private double CrossSection(double radius)
        {
            double r = radius + Config.smallDebrisRadius;
            return Math.PI * r * r;
        }

        private double ShellSpeed(int shell) => _shellSpeed[shell];

        /// <summary>Hits per second per unit cross-section for an object of family f in a shell.</summary>
        private double FluxPerArea(int shell, int f) => _fluxPerArea[shell, f];

        private void UpdateFlux()
        {
            for (int s = 0; s < State.shells.Length; s++)
            {
                var u = State.shells[s].untracked;
                double k = _shellSpeed[s] / Config.shells[s].DebrisVolume;
                var rel = _relSpeed[s];
                for (int f = 0; f < _familyCount; f++)
                {
                    double sum = 0;
                    for (int g = 0; g < _familyCount; g++) sum += u[g] * rel[f, g];
                    _fluxPerArea[s, f] = sum * k;
                }
            }
        }

        private void FluxHits(double now, double dt)
        {
            var list = State.objects;
            int n = list.Count;
            Array.Clear(_closeCallRate, 0, _closeCallRate.Length);
            Array.Clear(_smallLossRate, 0, _smallLossRate.Length);
            int closeCallEvents = 0; // capped so a dense band cannot flood the event buffer
            for (int i = 0; i < n; i++)
            {
                if (_dead[i]) continue;
                var o = list[i];
                if (o.born >= now) continue;
                double r = _pos[i].Length;
                int s = BandOf(r);
                if (r < Config.shells[s].DebrisInner || r > Config.shells[s].DebrisOuter) continue; // clear of the band's debris
                double sigma = CrossSection(o.radius);
                if (o.kind == ObjectKind.Satellite) sigma *= Mods.sizeMultiplier;
                double lambda = _fluxPerArea[s, o.family] * sigma;
                if (o.kind == ObjectKind.Satellite && lambda > 0)
                {
                    // Near misses: frequent, harmless, and on their own RNG stream so they never move the real rolls.
                    double near = lambda * Config.closeCallFactor;
                    _closeCallRate[s] += near;
                    _smallLossRate[s] += lambda * (1 - Mods.AvoidChance) * (o.ShieldOn ? 1 - Config.shieldSatelliteSaveChance : 1);
                    if (Events.Enabled && closeCallEvents < MaxCloseCallEventsPerTick && NextAlert() < near * dt)
                    {
                        closeCallEvents++;
                        Push(SimEventType.CloseCall, s, 0, 0, 0, o.id, 0, _pos[i]);
                    }
                }
                if (lambda <= 0 || _rand() >= lambda * dt) continue;

                // Hit: the impactor (one small piece) is consumed in the collision.
                int g = PickImpactorFamily(s, o.family);
                var u = State.shells[s].untracked;
                u[g] = Math.Max(0, u[g] - 1);
                double vrel = _shellSpeed[s] * _relSpeed[s][o.family, g];

                if (o.kind == ObjectKind.Satellite || o.kind == ObjectKind.Rocket)
                {
                    if (o.kind == ObjectKind.Satellite && Mods.AvoidChance > 0 && _rand() < Mods.AvoidChance)
                    {
                        Push(SimEventType.Dodge, o.shell, 0, 0, 0, o.id, 0, _pos[i]);
                        continue;
                    }
                    if (o.ShieldOn && _rand() < Config.shieldSatelliteSaveChance)
                    {
                        Push(SimEventType.ShieldHit, o.shell, 0, 0, 0, o.id, 0, _pos[i]);
                        continue;
                    }
                }
                State.shells[s].totalCollisions++;
                BreakUp(i, Config.smallDebrisMass, vrel, _pos[i], now, 0);
            }
        }

        private const int MaxCloseCallEventsPerTick = 3;

        private double NextAlert()
        {
            uint x = State.alertRngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            State.alertRngState = x;
            return x / 4294967296.0;
        }

        private int PickImpactorFamily(int shell, int f)
        {
            var u = State.shells[shell].untracked;
            var rel = _relSpeed[shell];
            double total = 0;
            for (int g = 0; g < _familyCount; g++) total += u[g] * rel[f, g];
            double pick = _rand() * total;
            for (int g = 0; g < _familyCount; g++)
            {
                pick -= u[g] * rel[f, g];
                if (pick <= 0) return g;
            }
            return _familyCount - 1;
        }

        // ------------------------------------------------------------------ breakups

        /// <summary>Object i is hit by an impactor of the given mass: it fragments (NASA SBM).</summary>
        private void BreakUp(int i, double impactorMass, double vrel, Vec3d where, double now, int otherId)
        {
            var o = State.objects[i];
            o.orbit.StateAt(now, _k, out _, out Vec3d v);
            bool catastrophic = BreakupModel.IsCatastrophic(o.mass, impactorMass, vrel * _k.kmPerSecondPerUnit);
            SpawnFragments(o.mass, impactorMass, vrel, where, v, now, o.family, out int made);
            if (!catastrophic) o.mass = Math.Max(1, o.mass - impactorMass); // cratering: the object stays, shedding fragments
            if (catastrophic || o.kind == ObjectKind.Satellite || o.kind == ObjectKind.Rocket) Lose(i, otherId, where, made, !catastrophic);
        }

        /// <summary>Reports that object i was lost in a collision, and removes it. A satellite that is still in one piece
        /// (<paramref name="intact"/>) stays up as a dead one.</summary>
        private void Lose(int i, int otherId, Vec3d where, int fragments, bool intact)
        {
            var o = State.objects[i];
            switch (o.kind)
            {
                case ObjectKind.Satellite:
                    State.shells[o.shell].satellitesLost++;
                    Push(SimEventType.SatelliteDestroyed, o.shell, fragments, o.family, o.mods, o.id, otherId, where, o.payload);
                    if (intact)
                    {
                        o.kind = ObjectKind.DeadSatellite;
                        o.stationAt = 0;
                        o.clearUntil = State.simTime + Config.warningTime;
                        o.ballistic = 1; // knocked out before it could unfold a drag sail
                        return;
                    }
                    break;
                case ObjectKind.Rocket:
                    var flight = State.launches.Find(l => l.rocketId == o.id);
                    if (flight != null && flight.IsRecovery)
                    {
                        // Its ore goes down with it, so the asteroid can be tried again.
                        if (TryGetAsteroid(flight.targetAsteroid, out var rock)) rock.mined = false;
                        Push(SimEventType.RecoveryMissed, BandOf(where.Length), fragments, 0, o.mods, flight.targetAsteroid, o.launchId, where);
                        break;
                    }
                    if (flight != null && flight.IsLunar)
                    {
                        Push(SimEventType.MoonCargoLost, BandOf(where.Length), fragments, FindMoonBuilding(flight.moonCargo), o.mods, o.launchId, 0, where);
                        break;
                    }
                    State.shells[o.shell].launchFailures++;
                    Push(SimEventType.LaunchLost, o.shell, fragments, 0, o.mods, o.launchId, o.id, where, flight != null ? flight.payload : Payload.Satellite);
                    break;
                default:
                    Push(SimEventType.Breakup, o.shell, fragments, 0, (int)o.kind, o.id, otherId, where);
                    break;
            }
            MarkDead(i);
        }

        /// <summary>
        /// Fragments of a collision (masses m1, m2 at relative speed vrel): tracked pieces become objects on their
        /// own orbits (parent velocity + SBM ejection speed), the rest join the shell's untracked debris.
        /// </summary>
        private void SpawnFragments(double m1, double m2, double vrel, Vec3d where, Vec3d parentVel, double now, int family, out int tracked)
        {
            var r = BreakupModel.Collision(m1, m2, vrel, _k, _bp, _rand);
            int shell = BandOf(where.Length);
            double budget = 0.8 * Math.Min(r.massInvolved, m1 + m2);
            tracked = 0;
            int overflow = 0;
            double maxSize = Math.Pow(Math.Max(m1, m2) / 48.66, 1 / 2.26);
            for (int k = 0; k < r.tracked; k++)
            {
                double L = BreakupModel.SampleSize(_bp, maxSize, _rand);
                double mass = BreakupModel.MassFromSize(L);
                if (mass > budget || State.objects.Count >= Config.maxTrackedObjects) { overflow++; continue; }
                budget -= mass;
                Vec3d vel = parentVel + BreakupModel.RandomDirection(_rand) * BreakupModel.SampleDeltaV(L, _k, _bp, _rand);
                var el = OrbitalElements.FromState(where, vel, now, _k);
                if (el.a <= 0 || el.e > OrbitalElements.MaxEccentricity) continue; // thrown clear of the Earth
                var frag = NewObject(ObjectKind.Fragment, el, BandOf(el.a), FamilyOf(BandOf(el.a), el.i));
                frag.mass = mass;
                frag.size = L;
                frag.radius = Config.fragmentRadius * Math.Min(2, Math.Max(0.7, L / Config.trackedFragmentSize));
                frag.ballistic = 1.5 + 0.5 / L;
                AddObject(frag, now);
                tracked++;
            }
            AddUntracked(shell, family, r.untracked + overflow);
        }

        // ------------------------------------------------------------------ untracked debris field

        private void AddUntracked(int shell, int family, double amount)
        {
            if (amount > 0) State.shells[shell].untracked[family] += amount;
        }

        /// <summary>Removes up to <paramref name="amount"/> untracked debris, proportionally across families.</summary>
        private double RemoveUntracked(int shell, double amount)
        {
            var u = State.shells[shell].untracked;
            double total = State.shells[shell].UntrackedTotal;
            if (total <= 0 || amount <= 0) return 0;
            double take = Math.Min(total, amount);
            double frac = take / total;
            for (int f = 0; f < u.Length; f++) u[f] -= u[f] * frac;
            return take;
        }

        /// <summary>Collisions per second between untracked pieces: 1/2 sum n_f n_g sigma v w_fg / V.</summary>
        private double DebrisCollisionRate(int s)
        {
            var u = State.shells[s].untracked;
            double sigma = Math.PI * 4 * Config.smallDebrisRadius * Config.smallDebrisRadius;
            double k = sigma * _shellSpeed[s] / Config.shells[s].DebrisVolume;
            var rel = _relSpeed[s];
            double sum = 0;
            for (int f = 0; f < _familyCount; f++)
            for (int g = 0; g < _familyCount; g++) sum += u[f] * u[g] * rel[f, g];
            return 0.5 * sum * k;
        }

        private double DragRemovalRate(int s) => Config.shells[s].debrisDecayTime > 0 ? 1 / Config.shells[s].debrisDecayTime : 0;

        private void UntrackedDynamics(int s, double now, double dt)
        {
            var sh = State.shells[s];
            var u = sh.untracked;

            // Drag: residence time in the band.
            double drag = DragRemovalRate(s) * dt;
            if (drag > 0) for (int f = 0; f < u.Length; f++) u[f] -= u[f] * Math.Min(1, drag);

            // Collisions among untracked pieces: integer part + Bernoulli remainder of the expected count.
            double expected = DebrisCollisionRate(s) * dt;
            if (expected <= 0) return;
            int count = (int)expected;
            if (_rand() < expected - count) count++;
            if (count > Config.maxCollisionsPerTick) count = Config.maxCollisionsPerTick;
            for (int c = 0; c < count; c++)
            {
                PickPair(s, u, out int f, out int g);
                if (u[f] < 1 || u[g] < 1) break;
                u[f] -= 1;
                u[g] -= 1;
                double made = Config.fragmentsPerDebrisHit;
                u[f] += made * 0.5;
                u[g] += made * 0.5;
                sh.totalCollisions++;
                // Representative position: a random point on the shell's orbit sphere in family f's plane.
                double raan = _rand() * Math.PI * 2, arg = _rand() * Math.PI * 2;
                Push(SimEventType.DebrisCollision, s, made, 0, f, 0, 0,
                    OrbitMath.PlanePoint(raan, Config.FamilyInclination(s, f), arg, Config.shells[s].ringRadius));
            }
        }

        private void PickPair(int shell, double[] u, out int f, out int g)
        {
            var rel = _relSpeed[shell];
            double total = 0;
            for (int a = 0; a < _familyCount; a++)
            for (int b = 0; b < _familyCount; b++) total += u[a] * u[b] * rel[a, b];
            double pick = _rand() * total;
            for (int a = 0; a < _familyCount; a++)
            for (int b = 0; b < _familyCount; b++)
            {
                pick -= u[a] * u[b] * rel[a, b];
                if (pick <= 0) { f = a; g = b; return; }
            }
            f = g = _familyCount - 1;
        }

        /// <summary>
        /// Kessler criterion: RUNAWAY when net debris growth from collisions outpaces drag + cleanup fast enough
        /// to double the shell's debris within <see cref="GameConfig.runawayDoublingTime"/>.
        /// </summary>
        public double GetDebrisGrowthRate(int s)
        {
            double n = GetUntrackedDebris(s);
            double growth = DebrisCollisionRate(s) * (Config.fragmentsPerDebrisHit - 2);
            double removal = DragRemovalRate(s) * n + GetEffectiveCleanupRate(s);
            return growth - removal;
        }

        /// <summary>
        /// How close a shell is to the Kessler criterion, for warnings: 0 = debris shrinking or too sparse to
        /// matter, 1 = at the runaway threshold. Ramps in with the debris count so a few pieces never alarm.
        /// </summary>
        public double GetRunawayPressure(int s)
        {
            double n = GetDebris(s);
            if (n < 1) return 0;
            const double Ln2 = 0.6931471805599453;
            double threshold = n * Ln2 / Config.runawayDoublingTime;
            double ratio = Math.Max(0, GetDebrisGrowthRate(s) / threshold);
            return ratio * Math.Min(1, n / Config.runawayMinimumDebris);
        }

        private void CheckRunaway(int s)
        {
            var sh = State.shells[s];
            double n = GetDebris(s);
            double net = GetDebrisGrowthRate(s);
            if (!sh.runaway && n >= Config.runawayMinimumDebris && net > n * Ln2 / Config.runawayDoublingTime)
            {
                sh.runaway = true;
                if (sh.firstRunawayTime < 0) sh.firstRunawayTime = State.simTime;
                Push(SimEventType.RunawayStarted, s, GetRisk(s));
            }
            else if (sh.runaway && (n < Config.runawayMinimumDebris * 0.5 || net < n * Ln2 / Config.runawayExitDoublingTime))
            {
                sh.runaway = false;
                Push(SimEventType.RunawayEnded, s, GetRisk(s));
            }

            // Critical-pressure warning, with hysteresis so it fires once per approach to the edge.
            double p = GetPressure(s);
            if (!sh.pressureWarned && !sh.runaway && p >= Config.pressureWarning)
            {
                sh.pressureWarned = true;
                Push(SimEventType.PressureCritical, s, p);
            }
            else if (sh.pressureWarned && p < Config.pressureWarningReset) sh.pressureWarned = false;
        }

        /// <summary>False for debris already on its way into the atmosphere: cleanup leaves it alone.</summary>
        private bool Capturable(SpaceObject o) => o.orbit.Periapsis > Config.reentryRadius;

        /// <summary>Pushes one tracked debris object of the shell into a reentry orbit (cleanup): one that is about to hit a
        /// satellite, or else any. False if none.</summary>
        private bool DeorbitTrackedDebris(int shell)
        {
            var list = State.objects;
            int n = list.Count;
            if (n == 0) return false;
            foreach (var hit in _hits)
            {
                int i = hit.threat.shell == shell && CanPullDown(hit.threat) ? IndexOf(hit.threat.id) : -1;
                if (i < 0 || i < _dead.Length && _dead[i]) continue;
                Deorbit(i);
                return true;
            }
            int start = (int)(_rand() * n);
            for (int k = 0; k < n; k++)
            {
                int i = (start + k) % n;
                var o = list[i];
                if (i < _dead.Length && _dead[i]) continue;
                if (!o.IsDebris || o.shell != shell || !Capturable(o)) continue;
                Deorbit(i);
                return true;
            }
            return false;
        }

        /// <summary>Sends object i down into the atmosphere, and collects its bounty. <paramref name="shipId"/> is the Hunter
        /// Ship that shot it, if one did.</summary>
        private void Deorbit(int i, int shipId = 0)
        {
            var o = State.objects[i];
            int shell = o.shell;
            Vec3d where = i < _pos.Length ? _pos[i] : o.orbit.PositionAt(State.simTime, _k);
            o.orbit = OrbitMath.RetroBurn(o.orbit, State.simTime, DeorbitPeriapsis, _k);
            o.ballistic = Math.Max(o.ballistic, 2);
            o.clearUntil = State.simTime + Config.warningTime;
            Push(SimEventType.CleanupDeorbit, shell, 0, 0, 0, o.id, shipId, where);
            if (Mods.salvageLevel <= 0) return;
            double bounty = GetSalvageBounty(shell);
            State.money += bounty;
            State.totalEarned += bounty;
            State.shells[shell].salvageEarned += bounty;
            Push(SimEventType.Salvage, shell, bounty, 0, 0, o.id, 0, where);
        }

        // ------------------------------------------------------------------ object bookkeeping

        private static OrbitalElements CircularOrbit(double radius, double inc, double raan, double u, double t)
        {
            return new OrbitalElements { a = radius, e = 0, i = inc, raan = raan, argp = 0, m0 = u, epoch = t };
        }

        private SpaceObject NewObject(ObjectKind kind, OrbitalElements orbit, int shell, int family)
        {
            orbit.UpdateRates(_k);
            var o = new SpaceObject
            {
                id = State.nextId++, kind = kind, shell = shell, family = family, orbit = orbit, born = State.simTime,
                clearUntil = State.simTime + (kind == ObjectKind.Fragment ? Config.collisionGrace : Config.warningTime)
            };
            switch (kind)
            {
                case ObjectKind.Satellite:
                case ObjectKind.DeadSatellite: o.mass = Config.satelliteMass; o.radius = Config.satelliteRadius; o.ballistic = 1; break;
                case ObjectKind.Booster: o.mass = Config.boosterMass; o.radius = Config.stageRadius; o.ballistic = 0.6; break;
                case ObjectKind.UpperStage: o.mass = Config.upperStageMass; o.radius = Config.stageRadius; o.ballistic = 0.6; break;
                case ObjectKind.Fairing: o.mass = Config.fairingMass; o.radius = Config.fairingRadius; o.ballistic = 1.5; break;
                default: o.mass = 50; o.radius = Config.fragmentRadius; o.ballistic = 2; break;
            }
            return o;
        }

        private void AddObject(SpaceObject o, double now)
        {
            var list = State.objects;
            list.Add(o);
            EnsureCapacity(list.Count);
            int i = list.Count - 1;
            _pos[i] = _prev[i] = o.orbit.PositionAt(now, _k);
            _dead[i] = false;
            _cellNext[i] = -1;
        }

        private void MarkDead(int i)
        {
            if (_dead[i]) return;
            _dead[i] = true;
            _deadCount++;
        }

        private void Kill(int i, SimEventType type)
        {
            var o = State.objects[i];
            if (o.kind == ObjectKind.Rocket) Lose(i, 0, _pos[i], 0, false);
            else
            {
                Push(type, o.shell, 0, 0, (int)o.kind, o.id, 0, _pos[i]);
                MarkDead(i);
            }
        }

        private int IndexOf(int id)
        {
            var list = State.objects;
            for (int i = list.Count - 1; i >= 0; i--)
                if (list[i].id == id) return i;
            return -1;
        }

        /// <summary>Removes dead objects, keeping order (determinism) and the per-object scratch aligned.</summary>
        private void Compact()
        {
            if (_deadCount == 0) return;
            var list = State.objects;
            int w = 0;
            for (int r = 0; r < list.Count; r++)
            {
                if (_dead[r]) { DropPath(list[r]); continue; }
                list[w] = list[r];
                _pos[w] = _pos[r];
                _prev[w] = _prev[r];
                _dead[w] = false;
                w++;
            }
            list.RemoveRange(w, list.Count - w);
            _deadCount = 0;
        }

        private void EnsureCapacity(int n)
        {
            if (n <= _pos.Length) return;
            int size = Math.Max(n, _pos.Length * 2);
            Array.Resize(ref _pos, size);
            Array.Resize(ref _prev, size);
            Array.Resize(ref _dead, size);
            Array.Resize(ref _cellNext, size);
        }

        private void RefreshCounts()
        {
            Array.Clear(_satellites, 0, _satellites.Length);
            Array.Clear(_inFlight, 0, _inFlight.Length);
            Array.Clear(_shipsInFlight, 0, _shipsInFlight.Length);
            Array.Clear(_hunters, 0, _hunters.Length);
            Array.Clear(_sweepers, 0, _sweepers.Length);
            Array.Clear(_trackedDebris, 0, _trackedDebris.Length);
            Array.Clear(_capturable, 0, _capturable.Length);
            Array.Clear(_incomeWeight, 0, _incomeWeight.Length);
            foreach (var o in State.objects)
            {
                if (o.IsShip) (o.IsHunter ? _hunters : _sweepers)[o.shell]++;
                else if (o.kind == ObjectKind.Satellite)
                {
                    _satellites[o.shell]++;
                    _incomeWeight[o.shell] += GetIncomeFactor(o.shell, o.family, o.mods);
                }
                else if (o.kind != ObjectKind.Rocket)
                {
                    _trackedDebris[o.shell]++;
                    if (Capturable(o)) _capturable[o.shell]++;
                }
            }
            foreach (var l in State.launches)
                if (Payloads.IsShip(l.payload)) _shipsInFlight[l.shell]++;
                else if (!l.IsRecovery && !l.IsLunar) _inFlight[l.shell] += SatellitesPerLaunch(l.mods);
        }
    }
}
