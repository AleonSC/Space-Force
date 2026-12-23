using System;
using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>A cargo flight to the Moon as planned: the exact flight and what it costs.</summary>
    public sealed class MoonPlan
    {
        public LaunchRecord flight;
        /// <summary>Index in <see cref="GameConfig.moonBuildings"/>.</summary>
        public int building;
        public MissionPriority priority;
        /// <summary>Delta-v (velocity units) of the launch towards the Moon, of braking into its orbit, and of the landing.</summary>
        public double launchDv, captureDv, landingDv;
        public double TotalDv => launchDv + captureDv + landingDv;
    }

    /// <summary>
    /// The Moon base. Once the Moon is open, cargo ships carry buildings there; each one that lands adds a level to its
    /// building, whose bonus joins the upgrades' in <see cref="Modifiers"/>. The planner works out the whole flight as it does
    /// for asteroids: lift-off, coast, the climb to where the Moon will be, and from the edge of the Moon's gravity on the
    /// path down to the building's site (<see cref="LunarPath"/>). It aims a little to one side of the Moon, so that the
    /// ship swings past at the height of its lunar orbit, in the plane that crosses the site.
    /// </summary>
    public sealed partial class SimulationService
    {
        /// <summary>Shortest wait on the pad (seconds): a countdown, and it keeps a plan good for a while.</summary>
        private const double MoonLead = 8;
        /// <summary>Seconds of flight a unit of delta-v is worth to the fastest plan: soon, but not at any price.</summary>
        private const double MoonHurry = 600;
        /// <summary>How far (delta-v) a flight may turn out cheaper than its rough estimate.</summary>
        private const double MoonEstimateError = 0.002;

        public MoonOrbit Moon { get; private set; }

        // ------------------------------------------------------------------ queries

        public int GetMoonLevel(int building) => State.moonBase[building].level;

        public bool IsMoonBuildingMaxed(int building) => GetMoonLevel(building) >= Config.moonBuildings[building].maxLevel;

        /// <summary>The cargo ship on its way to a building's site, or null.</summary>
        public LaunchRecord GetMoonFlight(int building)
        {
            string id = Config.moonBuildings[building].id;
            foreach (var l in State.launches)
                if (l.moonCargo == id) return l;
            return null;
        }

        /// <summary>True while a ship can be sent: the Moon is open, there is a level left and no ship is on its way yet.</summary>
        public bool CanBuildOnMoon(int building) => State.moonOpen && !IsMoonBuildingMaxed(building) && GetMoonFlight(building) == null;

        /// <summary>Price of a building's next level with a flight needing <paramref name="deltaV"/> in total: the rocket equation.</summary>
        public double GetMoonCost(int building, double deltaV) =>
            Config.moonBuildings[building].CostForLevel(GetMoonLevel(building)) *
            Math.Exp((deltaV - Config.moonReferenceDeltaV) / Config.exhaustVelocity) * (1 + GetLaunchModCostFraction(State.launchMods & MissionMods));

        /// <summary>Direction from the Moon's centre to a building's site.</summary>
        public Vec3d MoonSite(int building, double t)
        {
            var d = Config.moonBuildings[building];
            return Moon.SiteDirection(d.latitude * Math.PI / 180, d.longitude * Math.PI / 180, t);
        }

        public int FindMoonBuilding(string id)
        {
            for (int i = 0; i < Config.moonBuildings.Length; i++)
                if (Config.moonBuildings[i].id == id) return i;
            return -1;
        }

        /// <summary>The last part of a cargo ship's flight, near the Moon (null if it never gets there).</summary>
        public LunarPath GetLunarPath(LaunchRecord l)
        {
            if (l.lunar != null) return l.lunar;
            int building = FindMoonBuilding(l.moonCargo);
            return building < 0 ? null : l.lunar = Approach(l, building, l.arrivalTime);
        }

        /// <summary>
        /// A cargo ship within the Moon's gravity (<see cref="LaunchRecord.phase"/> 3): position, velocity relative to the
        /// Moon, and where its nose points.
        /// </summary>
        public void MoonShipAt(LaunchRecord l, double t, out Vec3d position, out Vec3d velocity, out Vec3d nose)
        {
            GetLunarPath(l).At(t, out Vec3d p, out velocity, out nose);
            position = Moon.PositionAt(t) + p;
        }

        // ------------------------------------------------------------------ planning

        /// <summary>
        /// Plans a cargo flight to a building's site: half a transfer orbit that ends at the Moon (cheapest) or a quicker,
        /// longer orbit cut off there (fastest), lifting off within a turn of the Earth. Null if it cannot be sent.
        /// </summary>
        public MoonPlan PlanMoonFlight(int building, MissionPriority priority)
        {
            if (!CanBuildOnMoon(building)) return null;
            double earliest = State.simTime + MoonLead, latest = earliest + Config.earthRotationPeriod; // one day: every direction comes round once
            double flightTime = priority == MissionPriority.Fastest ? Config.moonFastFlight : 0;
            double typical = flightTime > 0 ? flightTime : OrbitMath.Period(0.5 * (Config.parkingRadius + Moon.Apogee), _k) * 0.5;
            double from = earliest + Config.ascentTime + typical * 0.8, to = latest + Config.ascentTime + ParkingPeriod + typical;
            const int Steps = 240;
            var found = new List<(double score, double meet, int way)>();
            for (int i = 0; i <= Steps; i++)
                for (int way = -1; way <= 1; way += 2)
                {
                    double meet = from + (to - from) * i / Steps;
                    var l = FlightToMoon(building, meet, way, flightTime, false);
                    if (l == null || l.t0 < earliest || l.t0 > latest) continue;
                    found.Add((Score(l), meet, way));
                }
            found.Sort((x, y) => x.score.CompareTo(y.score));
            // Aiming exactly can turn the flight's plane right round when it burns nearly above (or opposite) the pad, so go
            // on until no estimate that is left could beat the best exact flight.
            LaunchRecord best = null;
            double bestScore = double.MaxValue, slack = MoonEstimateError * (flightTime > 0 ? MoonHurry : 1);
            foreach (var f in found)
            {
                if (f.score > bestScore - slack) break;
                var l = FlightToMoon(building, f.meet, f.way, flightTime, true);
                if (l == null || l.t0 < earliest - 1) continue;
                double score = Score(l);
                if (score < bestScore) { best = l; bestScore = score; }
            }
            if (best == null) return null;
            return new MoonPlan
            {
                flight = best, building = building, priority = priority, launchDv = MoonLaunchDeltaV(best),
                captureDv = best.lunar.CaptureDeltaV, landingDv = LunarPath.LandingDeltaVKm / _k.kmPerSecondPerUnit
            };

            // Every flight takes as long and brakes as hard: what differs is the launch, and how soon it is.
            double Score(LaunchRecord l) => flightTime > 0 ? l.arrivalTime + MoonHurry * MoonLaunchDeltaV(l) : MoonLaunchDeltaV(l);
        }

        private double MoonLaunchDeltaV(LaunchRecord l) =>
            OrbitMath.AscentDeltaV(OrbitMath.VisViva(Config.parkingRadius, TransferOrbit(l).a, _k), l.inclination, Config.LaunchLatitude, Config.ascentLosses, _k);

        /// <summary>
        /// The flight that is at the Moon at time <paramref name="meet"/> (or would be, without the Moon's own pull).
        /// <paramref name="flightTime"/> 0 climbs there on half an ellipse. With <paramref name="exact"/> the aim is corrected
        /// until the ship passes the Moon at the right height on the right side.
        /// </summary>
        private LaunchRecord FlightToMoon(int building, double meet, int way, double flightTime, bool exact)
        {
            Vec3d aim = Moon.PositionAt(meet);
            LaunchRecord l = null;
            double wanted = Moon.Radius + LunarPath.OrbitKm / PhysicsConstants.EarthRadiusKm;
            for (int pass = 0; ; pass++)
            {
                double r = aim.Length;
                double apogee = flightTime > 0 ? OrbitMath.ApogeeFor(Config.parkingRadius, r, flightTime, _k) : r;
                l = FlightThrough(aim / -r, apogee, meet, way, l, flightTime > 0 ? r : 0);
                if (l == null || !exact) return l;
                l.moonCargo = Config.moonBuildings[building].id;
                double entry = MoonEntry(l, meet);
                if (double.IsNaN(entry)) return null;
                l.lunar = Approach(l, building, entry);
                if (Math.Abs(l.lunar.OrbitRadius - wanted) < 1e-7 || pass == 30)
                {
                    if (Math.Abs(l.lunar.OrbitRadius - wanted) > 1e-4) return null;
                    l.arrivalTime = entry;
                    l.leaveTime = l.lunar.CaptureTime;
                    l.landTime = l.lunar.LandTime;
                    return l;
                }
                // Where it would pass if the Moon did not pull, as seen from the Moon, against where it should: on the site's
                // side (so the plane of its orbit crosses the site), and as far out as makes its lowest point the right height.
                RelativeToMoon(l, entry, out Vec3d p, out Vec3d v);
                double speed = v.Length;
                Vec3d ahead = v / speed, site = MoonSite(building, l.lunar.LandTime);
                Vec3d side = site - ahead * Vec3d.Dot(site, ahead);
                side = side.Length > 1e-3 ? side.Normalized : Vec3d.AnyPerpendicular(ahead);
                double far2 = speed * speed - 2 * Moon.Mu / p.Length; // speed squared far away from the Moon
                double miss = wanted * Math.Sqrt(far2 + 2 * Moon.Mu / wanted) / speed;
                aim += side * miss - (p - ahead * Vec3d.Dot(p, ahead));
            }
        }

        private void RelativeToMoon(LaunchRecord l, double t, out Vec3d position, out Vec3d velocity)
        {
            TransferOrbit(l).StateAt(t, _k, out Vec3d p, out Vec3d v);
            Moon.StateAt(t, out Vec3d mp, out Vec3d mv);
            position = p - mp;
            velocity = v - mv;
        }

        /// <summary>When a ship that would meet the Moon at time <paramref name="meet"/> comes within its sphere of influence.</summary>
        private double MoonEntry(LaunchRecord l, double meet)
        {
            var orbit = TransferOrbit(l);
            double Out(double t) => (orbit.PositionAt(t, _k) - Moon.PositionAt(t)).Length - Moon.SphereOfInfluence;
            double inside = meet, step = (meet - l.ascentEnd) / 64, outside = meet - step;
            if (Out(inside) >= 0) return double.NaN;
            while (Out(outside) < 0)
            {
                inside = outside;
                outside -= step;
                if (outside < l.ascentEnd) return double.NaN;
            }
            for (int i = 0; i < 60; i++)
            {
                double mid = 0.5 * (inside + outside);
                if (Out(mid) < 0) inside = mid; else outside = mid;
            }
            return outside;
        }

        private LunarPath Approach(LaunchRecord l, int building, double entry)
        {
            RelativeToMoon(l, entry, out Vec3d p, out Vec3d v);
            return new LunarPath(Moon, p, v, entry, t => MoonSite(building, t), Config.moonLandingTime);
        }

        // ------------------------------------------------------------------ commands

        public bool CanSendMoonCargo(MoonPlan plan) =>
            plan != null && State.launchCooldown <= 0 && plan.flight.t0 >= State.simTime && CanBuildOnMoon(plan.building) &&
            State.money >= GetMoonCost(plan.building, plan.TotalDv);

        /// <summary>Sends a cargo ship on a planned flight. It waits on the pad until its launch window.</summary>
        public bool SendMoonCargo(MoonPlan plan)
        {
            if (!CanSendMoonCargo(plan)) return false;
            double cost = GetMoonCost(plan.building, plan.TotalDv);
            var l = plan.flight;
            l.id = State.nextId++;
            State.money -= cost;
            State.launches.Add(l);
            State.launchCooldown = GetLaunchCooldownDuration();
            Push(SimEventType.MoonCargoSent, l.shell, cost, plan.building, l.mods, l.id, 0, SitePosition(l.t0));
            return true;
        }

        // ------------------------------------------------------------------ tick

        /// <summary>The Moon opens once and stays open.</summary>
        private void CheckMoonOpen()
        {
            if (State.moonOpen || State.totalEarned < Config.moonUnlockEarned || _satellites[_satellites.Length - 1] == 0) return;
            State.moonOpen = true;
            Push(SimEventType.MoonOpened, -1, 0, 0, 0, 0, 0, Moon.PositionAt(State.simTime));
        }

        /// <summary>
        /// A cargo ship past its transfer burn. Near the Moon it stops being an object in Earth orbit (nothing can hit it
        /// there) and follows its path down. Returns true once it has landed.
        /// </summary>
        private bool StepMoonFlight(LaunchRecord l, int ri, double now)
        {
            if (l.phase < 3 && now >= l.arrivalTime)
            {
                l.phase = 3;
                l.rocketId = 0;
                MarkDead(ri);
                Push(SimEventType.MoonReached, l.shell, FindMoonBuilding(l.moonCargo), 0, l.mods, l.id);
            }
            if (l.phase < 3 || now < l.landTime) return false;
            int building = FindMoonBuilding(l.moonCargo);
            if (building < 0) return true; // the building has gone from the config
            var entry = State.moonBase[building];
            entry.level = Math.Min(entry.level + 1, Config.moonBuildings[building].maxLevel);
            Mods.Recompute(Config, State);
            Push(SimEventType.MoonLanding, l.shell, building, entry.level, l.mods, l.id, 0,
                Moon.PositionAt(l.landTime) + MoonSite(building, l.landTime) * Moon.Radius);
            return true;
        }
    }
}
