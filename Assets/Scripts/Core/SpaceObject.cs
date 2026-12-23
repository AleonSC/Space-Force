using System;
using Orbital.Physics;

namespace Orbital.Core
{
    public enum ObjectKind
    {
        /// <summary>Operational satellite: station-keeps (no drag), earns income.</summary>
        Satellite,
        /// <summary>Satellite at end of life: uncontrolled debris. No drag unless it died with deorbit thrusters.</summary>
        DeadSatellite,
        /// <summary>Spent first stage.</summary>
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
        /// <summary>The player switched this satellite's shield off (it stays fitted).</summary>
        public bool shieldOff;
        public double born;
        /// <summary>Launch this object came from (rockets), or 0.</summary>
        public int launchId;

        public bool IsDebris => kind != ObjectKind.Satellite && kind != ObjectKind.Rocket;

        /// <summary>Carries an energy shield that is switched on.</summary>
        public bool ShieldOn => !shieldOff && LaunchMods.Has(mods, LaunchMod.Shield);
    }

    /// <summary>
    /// A launch in progress: ascent, then a Hohmann transfer coast, then circularisation. A recovery mission
    /// (<see cref="targetAsteroid"/>) coasts on its transfer orbit instead, looking for its asteroid for one full
    /// orbit, then deorbits if it missed. <see cref="t0"/> can lie in the future (a scheduled launch waits on the pad).
    /// </summary>
    [Serializable]
    public class LaunchRecord
    {
        public int id;
        public int shell;
        public int family;
        public int mods;
        public double t0;
        /// <summary>Transfer burn: the rocket enters its transfer orbit, the first stage separates.</summary>
        public double ascentEnd;
        /// <summary>Seconds spent coasting in the parking orbit between the powered ascent and the transfer burn
        /// (moves the burn, and so the apoapsis, further round the orbit). 0 for satellite launches.</summary>
        public double coast;
        public double fairingTime;
        public double arrivalTime;
        /// <summary>Orbit plane and the argument of latitude of the transfer perigee.</summary>
        public double raan, inclination, perigeeU;
        /// <summary>0 = ascent, 1 = coasting with fairing, 2 = coasting, fairing gone.</summary>
        public int phase;
        public int rocketId;
        /// <summary>Recovery missions: the asteroid this ship is sent to meet (0 for satellite launches).</summary>
        public int targetAsteroid;
        /// <summary>Recovery missions: apoapsis of the transfer orbit (the shell's ring radius for satellite launches).</summary>
        public double apogeeRadius;

        public bool IsRecovery => targetAsteroid > 0;
    }
}
