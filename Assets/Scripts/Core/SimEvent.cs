namespace Orbital.Core
{
    public enum SimEventType
    {
        /// <summary>Lift-off. id = launch id, flags = mods, value = family, value2 = cost paid.</summary>
        Launch,
        AutoLaunch,
        /// <summary>Main-engine cut-off: the first stage separates (id = launch, id2 = booster object or 0 if it flies home).</summary>
        StageSeparation,
        /// <summary>Fairing halves jettisoned (id = launch).</summary>
        FairingJettison,
        /// <summary>Circularisation: the payload became satellite id; id2 = spent upper stage (0 if disposed of).</summary>
        OrbitInsertion,
        /// <summary>A rocket in flight was destroyed by debris (id = launch).</summary>
        LaunchLost,
        /// <summary>Debris destroyed a satellite (id = satellite, id2 = the other tracked object or 0 for small debris).</summary>
        SatelliteDestroyed,
        /// <summary>A tracked debris object broke up (id = object, id2 = other or 0). value = tracked fragments made.</summary>
        Breakup,
        /// <summary>Two untracked pieces collided somewhere in the shell (position is representative).</summary>
        DebrisCollision,
        /// <summary>A satellite manoeuvred around a predicted conjunction (id = satellite).</summary>
        Dodge,
        /// <summary>A shielded satellite or rocket survived a hit (id).</summary>
        ShieldHit,
        SatelliteExpired,
        SatelliteDeorbited,
        /// <summary>A tracked object reentered and burned up (id, position = last position).</summary>
        Reentry,
        /// <summary>Cleanup tech pushed a tracked object into a decaying orbit (id).</summary>
        CleanupDeorbit,
        RunawayStarted,
        RunawayEnded,
        UpgradeBought,
        /// <summary>Satellite modules were fitted in the tracker (value = total cost, value2 = satellites, flags = the
        /// LaunchMod, id = the satellite when it is a single one, otherwise 0).</summary>
        ModuleFitted,
        /// <summary>Clean swept a shell (value = debris removed since the last one; pushed about twice a second while held).</summary>
        ManualClean,
        OfflineProgress,
        /// <summary>An asteroid was captured into orbit (id = asteroid, value = payout at that moment).</summary>
        AsteroidCaptured,
        /// <summary>An asteroid left Earth orbit unrecovered (id = asteroid).</summary>
        AsteroidDeparted,
        /// <summary>A recovery mission is on its way (id = launch, id2 = asteroid, value = cost, value2 = family).</summary>
        RecoveryLaunch,
        /// <summary>A recovery ship met its asteroid (id = asteroid, id2 = launch, value = payout, value2 = miss distance,
        /// flags = small debris swept from the asteroid's band, rounded).</summary>
        AsteroidRecovered,
        /// <summary>A recovery ship missed its asteroid and deorbited (id = asteroid, id2 = launch).</summary>
        RecoveryMissed,
        /// <summary>Debris became a problem for the first time: the Cleanup upgrades unlock (shell = where, value = its risk).</summary>
        CleanupRevealed,
        /// <summary>Small debris passed close to a satellite without hitting it (id = satellite). Display only.</summary>
        CloseCall,
        /// <summary>A band's Kessler pressure crossed the warning level (value = pressure).</summary>
        PressureCritical,
        /// <summary>Cleanup pulled down a tracked object and Salvage Contracts paid for it (value = bounty, id = object).</summary>
        Salvage
    }

    /// <summary>
    /// Something that happened in the simulation, for views and the event log. Value type so the
    /// ring buffer never allocates. Positions are in the orbital frame (Earth radii, z = north).
    /// </summary>
    public struct SimEvent
    {
        public SimEventType type;
        public int shell;
        public double time;
        public double value;
        public double value2;
        public int flags;
        public int id, id2;
        public double x, y, z;
    }

    /// <summary>Outcome of a hit on a satellite or rocket.</summary>
    public enum StrikeResult { None, Shielded, Dodged, Destroyed }
}
