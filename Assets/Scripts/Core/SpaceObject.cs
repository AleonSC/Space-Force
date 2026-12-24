using System;
using Orbital.Physics;

namespace Orbital.Core
{
    public enum ObjectKind
    {
        /// <summary>Working satellite or cleanup ship (<see cref="SpaceObject.payload"/>): station-keeps (no drag).</summary>
        Satellite,
        /// <summary>Satellite at end of life: uncontrolled debris that sinks to drag (faster with a drag sail).</summary>
        DeadSatellite,
        /// <summary>Spent core stage: it burns all the way to orbit, like the one that launched Sputnik.</summary>
        Booster,
        /// <summary>Spent upper stage.</summary>
        UpperStage,
        Fairing,
        Fragment,
        /// <summary>Upper stage + payload coasting on its transfer orbit.</summary>
        Rocket
    }

    /// <summary>
    /// A tracked object in orbit: anything big enough to follow individually (satellites, stages, fairings,
    /// large fragments). Its motion is fully described by its elements; collisions with other tracked objects are
    /// found by conjunction screening, hits by small untracked debris come from the flux of the debris field.
    /// </summary>
    [Serializable]
    public class SpaceObject
    {
        public int id;
        public ObjectKind kind;
        /// <summary>Shell the object belongs to (by orbit size), refreshed every tick.</summary>
        public int shell;
        /// <summary>Nearest inclination family (for flux and debris bookkeeping).</summary>
        public int family;
        /// <summary>LaunchMod bitmask (satellites and rockets).</summary>
        public int mods;
        /// <summary>What it is, or was: a satellite, or a cleanup ship. Ships fly, wear out and get hit like satellites.</summary>
        public Payload payload;
        /// <summary>Hunter Ships: when the laser can fire again.</summary>
        public double readyAt;
        /// <summary>Ships: the auto-launcher has sent a new one to take its place.</summary>
        public bool replaced;
        public double mass;
        public double radius;
        /// <summary>Drag scale (area-to-mass relative to a satellite).</summary>
        public double ballistic = 1;
        /// <summary>Fragment characteristic length (m); 0 for intact hardware.</summary>
        public double size;
        public OrbitalElements orbit;
        /// <summary>Satellites: end-of-life time at the normal drain rate. Modules that change the drain move it every
        /// tick, so the real time left is <c>SimulationService.GetLifeLeft</c>.</summary>
        public double expiry;
        /// <summary>Satellites: full lifespan at launch, normal drain (0 in older saves).</summary>
        public double lifespan;
        /// <summary>GEO satellites drifting to their slot: when they come round to it and make the orbit round (0 = on station).</summary>
        public double stationAt;
        /// <summary>The player switched this satellite's shield off (it stays fitted).</summary>
        public bool shieldOff;
        public double born;
        /// <summary>No large object hits it before this time. Launches, releases, retirements and reentries are timed to
        /// miss everything at first, so that a collision can always be seen coming (see CollisionWarning); only the
        /// pieces of a crash fly off unplanned.</summary>
        public double clearUntil;
        /// <summary>Launch this object came from (rockets), or 0.</summary>
        public int launchId;
        /// <summary>Where it will be over the next seconds. Not saved.</summary>
        [NonSerialized] public FlightPath path;

        public bool IsDebris => kind != ObjectKind.Satellite && kind != ObjectKind.Rocket;

        /// <summary>A cleanup ship at work.</summary>
        public bool IsShip => kind == ObjectKind.Satellite && Payloads.IsShip(payload);
        public bool IsHunter => kind == ObjectKind.Satellite && payload == Payload.HunterShip;

        /// <summary>Carries an energy shield that is switched on.</summary>
        public bool ShieldOn => !shieldOff && LaunchMods.Has(mods, LaunchMod.Shield);
    }

    /// <summary>
    /// A launch in progress: ascent, perhaps a coast round the parking orbit, then half a transfer orbit up to its
    /// apogee, and a burn there. A satellite launch makes its orbit round and is done; a mining mission
    /// (<see cref="targetAsteroid"/>) meets its asteroid there, loads ore, and falls back to Earth with it. A cargo ship
    /// (<see cref="moonCargo"/>) is caught by the Moon on the way and lands there.
    /// <see cref="t0"/> can lie in the future (the ship waits on the pad for its launch window).
    /// </summary>
    [Serializable]
    public class LaunchRecord
    {
        public int id;
        public int shell;
        public int family;
        public int mods;
        public Payload payload;
        public double t0;
        /// <summary>Transfer burn: the rocket enters its transfer orbit, the core stage separates.</summary>
        public double ascentEnd;
        /// <summary>Seconds spent coasting in the parking orbit between the powered ascent and the transfer burn
        /// (moves the burn, and so the apogee, further round the orbit).</summary>
        public double coast;
        public double fairingTime;
        /// <summary>Apogee of the transfer: the satellite's insertion, or the meeting with the asteroid. Cargo for the Moon:
        /// when the ship comes within the Moon's gravity.</summary>
        public double arrivalTime;
        /// <summary>Orbit plane and the argument of latitude of the transfer perigee, at the transfer burn.</summary>
        public double raan, inclination, perigeeU;
        /// <summary>0 = ascent, 1 = coasting with fairing, 2 = coasting, fairing gone, 3 = loading ore at the asteroid,
        /// 4 = falling back to Earth with it. Cargo for the Moon: 1 = on the way, 3 = in the Moon's gravity.</summary>
        public int phase;
        public int rocketId;
        /// <summary>Apogee of the transfer orbit (0 in older saves: the shell's ring radius).</summary>
        public double apogeeRadius;
        /// <summary>GEO: the burn at apogee also turns the orbit onto the equator, and the satellite then drifts this
        /// far round the ring (radians, east positive) to its own slot.</summary>
        public bool equatorial;
        public double drift;
        /// <summary>Mining missions: the asteroid this ship is sent to (0 for satellite launches).</summary>
        public int targetAsteroid;
        /// <summary>Mining missions: when the ship leaves the asteroid and when it lands, and what its ore pays then.</summary>
        public double leaveTime, landTime, payout;
        /// <summary>Cargo flights: id of the Moon building on board (empty for other launches). It brakes into orbit round the
        /// Moon at <see cref="leaveTime"/> and touches down at <see cref="landTime"/>.</summary>
        public string moonCargo = "";
        /// <summary>Quick flights reach their goal on the way up, at this radius (0 = at the apogee).</summary>
        public double meetRadius;
        /// <summary>The part of a cargo flight near the Moon, worked out from the rest when needed.</summary>
        [NonSerialized] public LunarPath lunar;

        public bool IsRecovery => targetAsteroid > 0;
        public bool IsLunar => !string.IsNullOrEmpty(moonCargo);
    }

    /// <summary>A reusable core stage on its way back to the launch site.</summary>
    [Serializable]
    public class HomeboundBooster
    {
        /// <summary>The launch it came from, which fixes its flight home.</summary>
        public LaunchRecord flight;
        public double landTime;
    }
}
