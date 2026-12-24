using System;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>
    /// The cleanup tools. Hunter Ships and Sweeper Ships are launched into a band and plane like satellites: they earn
    /// nothing, crowd the band, wear out and can be hit, but cost nothing to run. A hunter's gun destroys large debris that
    /// comes within its range, when it hits (SimulationService.Guns.cs); a sweeper collects the small debris of its band. The Ground Laser is a
    /// station on the turning Earth that shoots down small debris of the lowest band while it passes overhead.
    /// </summary>
    public sealed partial class SimulationService
    {
        /// <summary>The band the Ground Laser reaches.</summary>
        public const int LaserBand = 0;

        private int[] _hunters = Array.Empty<int>(), _sweepers = Array.Empty<int>(), _shipsInFlight = Array.Empty<int>();
        private double[] _overhead = Array.Empty<double>(); // [family]: share of its time debris spends over the Ground Laser

        // ------------------------------------------------------------------ queries

        /// <summary>Working ships of a kind in a shell.</summary>
        public int GetShipCount(int shell, Payload kind) =>
            kind == Payload.HunterShip ? _hunters[shell] : kind == Payload.SweeperShip ? _sweepers[shell] : 0;

        /// <summary>Hunter Ships and Sweeper Ships at work in a shell.</summary>
        public int GetShipCount(int shell) => _hunters[shell] + _sweepers[shell];

        /// <summary>Ships on their way to the shell.</summary>
        public int GetShipsInFlight(int shell) => _shipsInFlight[shell];

        public bool IsUnlocked(Payload payload) =>
            payload == Payload.HunterShip ? Mods.huntersUnlocked : payload != Payload.SweeperShip || Mods.sweepersUnlocked;

        /// <summary>Seconds between two shots of a Hunter Ship.</summary>
        public double GetHunterReload() => Config.hunterReload / Mods.hunterSpeed;

        /// <summary>How far the gun of a Hunter Ship in <paramref name="shell"/> reaches (Earth radii).</summary>
        public double GetHunterRange(int shell) => Config.shells[shell].hunterRange * Mods.hunterRange;

        /// <summary>Small debris one Sweeper Ship collects per second.</summary>
        public double GetSweeperRate() => Config.sweeperRate * Mods.sweeperSpeed;

        /// <summary>Lifespan of a payload launched with <paramref name="mods"/> at the normal drain rate.</summary>
        public double GetLifespan(int shell, int mods, Payload payload) =>
            GetSatelliteLifespan(shell, Payloads.Mods(payload, mods)) * (Payloads.IsShip(payload) ? Config.shipLifespan : 1);

        /// <summary>Price of launching a payload: a ship needs a bigger rocket, but pays the same crowding fee as a satellite.</summary>
        public double GetLaunchCost(int shell, int family, int mods, Payload payload) =>
            GetRocketPrice(shell, family, Payloads.Mods(payload, mods)) * (Config.PayloadCost(payload) + GetCrowdingFee(shell));

        /// <summary>Price of the player's next launch into <paramref name="shell"/>, if it carries <paramref name="payload"/>.</summary>
        public double GetLaunchCost(int shell, Payload payload) => GetLaunchCost(shell, State.selectedFamily, State.launchMods, payload);

        public bool CanLaunch(int shell, Payload payload) =>
            IsUnlocked(payload) && State.launchCooldown <= 0 && State.money >= GetLaunchCost(shell, payload);

        // ------------------------------------------------------------------ Ground Laser

        /// <summary>Money the Ground Laser spends per piece (after the Salvage Contracts refund).</summary>
        public double GetLaserCostPerPiece() => Config.laserCostPerPiece * (1 - Mods.salvageRefund);

        /// <summary>Small debris the Ground Laser brings down per second right now: it can only hit what is overhead, and
        /// stops when there is no money to pay for a piece.</summary>
        public double GetLaserRate() => State.money >= GetLaserCostPerPiece() ? PotentialLaserRate() : 0;

        private double PotentialLaserRate()
        {
            if (Mods.laserRate <= 0) return 0;
            return Math.Min(Mods.laserRate, DebrisOverhead() / Config.laserDwell);
        }

        /// <summary>Pieces of small debris over the Ground Laser at any one time.</summary>
        private double DebrisOverhead()
        {
            var u = State.shells[LaserBand].untracked;
            double n = 0;
            for (int f = 0; f < u.Length; f++) n += u[f] * _overhead[f];
            return n;
        }

        /// <summary>Where the Ground Laser stands at time t (it turns with the Earth).</summary>
        public Vec3d LaserPosition(double t) =>
            OrbitMath.SitePosition(Config.laserLatitude * Math.PI / 180, Config.laserLongitude * Math.PI / 180, t, _k);

        /// <summary>Is a point high enough above the Ground Laser's horizon to be hit?</summary>
        public bool IsOverLaser(Vec3d p, double t)
        {
            Vec3d site = LaserPosition(t), d = p - site;
            return Vec3d.Dot(d, site) >= d.Length * site.Length * Math.Sin(Config.laserMinElevation * Math.PI / 180);
        }

        /// <summary>Share of its time that debris on the ring spends over the Ground Laser, for each plane: averaged round
        /// the orbit, over every way the plane can be turned.</summary>
        private void InitLaser()
        {
            const int Samples = 720;
            double min = Config.laserMinElevation * Math.PI / 180, lat = Config.laserLatitude * Math.PI / 180;
            double reach = Math.Acos(Math.Cos(min) * Config.earthRadius / Config.shells[LaserBand].ringRadius) - min; // seen from the Earth's centre
            _overhead = new double[_familyCount];
            for (int f = 0; f < _familyCount; f++)
            {
                double sum = 0, tilt = Math.Sin(Config.FamilyInclination(LaserBand, f));
                for (int k = 0; k < Samples; k++)
                {
                    double below = Math.Asin(tilt * Math.Sin((k + 0.5) * 2 * Math.PI / Samples)); // latitude it is over
                    double c = (Math.Cos(reach) - Math.Sin(lat) * Math.Sin(below)) / (Math.Cos(lat) * Math.Cos(below));
                    if (c < 1) sum += Math.Acos(Math.Max(-1, c)) / Math.PI;
                }
                _overhead[f] = sum / Samples;
            }
        }

        /// <summary>Shoots down small debris, from each plane as much as passes overhead, paid per piece.</summary>
        private void FireGroundLaser(double dt)
        {
            double want = PotentialLaserRate() * dt, price = GetLaserCostPerPiece();
            if (want <= 0) return;
            if (price > 0) want = Math.Min(want, Math.Max(0, State.money) / price);
            var u = State.shells[LaserBand].untracked;
            double overhead = DebrisOverhead(), removed = 0;
            for (int f = 0; f < u.Length; f++)
            {
                double take = Math.Min(u[f], want * u[f] * _overhead[f] / overhead);
                u[f] -= take;
                removed += take;
            }
            State.money -= removed * price;
        }

        // ------------------------------------------------------------------ ships

        /// <summary>One tick of work for every ship.</summary>
        private void RunShips(double now, double dt)
        {
            var list = State.objects;
            for (int i = 0; i < list.Count; i++)
            {
                var ship = list[i];
                if (_dead[i] || !ship.IsShip) continue;
                if (ship.payload == Payload.SweeperShip) RemoveUntracked(ship.shell, GetSweeperRate() * dt);
                else if (now >= ship.readyAt)
                {
                    int target = FindTarget(i);
                    if (target < 0) continue;
                    FireGun(target, ship.id);
                    ship.readyAt = now + GetHunterReload();
                }
            }
        }

        /// <summary>What a Hunter Ship shoots at: large debris in range that is about to hit something, else the nearest. -1
        /// if there is none.</summary>
        private int FindTarget(int ship)
        {
            var list = State.objects;
            double range = GetHunterRange(list[ship].shell), best = range * range;
            foreach (var hit in _hits)
            {
                int i = CanPullDown(hit.threat) ? IndexOf(hit.threat.id) : -1;
                if (i >= 0 && !_dead[i] && (_pos[i] - _pos[ship]).SqrLength <= best) return i;
            }
            int target = -1;
            for (int i = 0; i < list.Count; i++)
            {
                if (_dead[i] || !CanPullDown(list[i])) continue;
                double d = (_pos[i] - _pos[ship]).SqrLength;
                if (d > best) continue;
                best = d;
                target = i;
            }
            return target;
        }

        /// <summary>Orbit radius of the next ship sent to <paramref name="shell"/>. High bands: above the ring or below it,
        /// whichever has fewer, so that two of them go round it opposite ways and meet everything twice as soon.</summary>
        private double ShipRadius(int shell)
        {
            var sc = Config.shells[shell];
            if (sc.shipOffset <= 0) return sc.ringRadius + (Slot(State.nextId, 1) - 0.5) * sc.slotSpread;
            int above = 0;
            foreach (var o in State.objects)
                if (o.IsShip && o.shell == shell) above += o.orbit.a > sc.ringRadius ? 1 : -1;
            foreach (var l in State.launches)
                if (Payloads.IsShip(l.payload) && l.shell == shell) above += l.apogeeRadius > sc.ringRadius ? 1 : -1;
            return sc.ringRadius + (above > 0 ? -sc.shipOffset : sc.shipOffset);
        }

        /// <summary>The auto-launcher sends a new ship in time to take over from one that is wearing out. False if none needs
        /// it, or there is no money for it.</summary>
        private bool ReplaceShip()
        {
            foreach (var o in State.objects)
            {
                if (!o.IsShip || o.replaced || !IsUnlocked(o.payload)) continue;
                double left = GetLifeLeft(o);
                if (left > MaxTravelTime || left > PlanLaunch(o.shell, o.family, State.simTime, o.payload).arrivalTime - State.simTime) continue;
                if (State.money < GetLaunchCost(o.shell, o.family, State.launchMods, o.payload)) continue;
                o.replaced = true;
                DoLaunch(o.shell, SimEventType.AutoLaunch, o.family, o.payload);
                return true;
            }
            return false;
        }

        /// <summary>No launch into a band takes longer than this (seconds).</summary>
        private const double MaxTravelTime = 120;

        /// <summary>Version-4 saves had tools that worked in every band by themselves: their owners get ships that do the
        /// same work, one per three levels, in each band they use.</summary>
        private void GrantShips()
        {
            for (int s = 0; s < State.shells.Length; s++)
            {
                if (_satellites[s] == 0) continue;
                GrantShips(s, Payload.HunterShip, State.upgrades[Config.FindUpgradeIndex("nets")].level);
                GrantShips(s, Payload.SweeperShip, State.upgrades[Config.FindUpgradeIndex("sweepers")].level);
            }
        }

        private void GrantShips(int shell, Payload payload, int level)
        {
            for (int k = 0; k < (level + 2) / 3; k++)
            {
                int family = k % _familyCount;
                var orbit = CircularOrbit(ShipRadius(shell), Config.FamilyInclination(shell, family), _rand() * Math.PI * 2, _rand() * Math.PI * 2, State.simTime);
                var ship = NewObject(ObjectKind.Satellite, orbit, shell, family);
                ship.payload = payload;
                ship.lifespan = GetLifespan(shell, 0, payload);
                ship.expiry = State.simTime + ship.lifespan;
                AddObject(ship, State.simTime);
            }
        }
    }
}
