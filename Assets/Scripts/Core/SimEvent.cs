namespace Orbital.Core
{
    public enum SimEventType
    {
        /// <summary>Lift-off. id = launch id, flags = mods, value = family, value2 = cost paid.</summary>
        Launch,
        AutoLaunch,
        /// <summary>The core stage separates (id = launch, id2 = booster object or 0 if it flies home).</summary>
        StageSeparation,
        /// <summary>Fairing halves jettisoned (id = launch).</summary>
        FairingJettison,
        /// <summary>Circularisation: the payload became satellite id; id2 = spent upper stage (0 if disposed of).</summary>
        OrbitInsertion,
        /// <summary>A rocket in flight was destroyed by debris (id = launch).</summary>
        LaunchLost,
        /// <summary>Debris destroyed a satellite (id = satellite, id2 = the other tracked object or 0 for small debris, value2 = its plane).</summary>
        SatelliteDestroyed,
        /// <summary>A tracked debris object broke up (id = object, id2 = other or 0). value = tracked fragments made.</summary>
        Breakup,
        /// <summary>Two untracked pieces collided somewhere in the shell (position is representative).</summary>
        DebrisCollision,
        /// <summary>A satellite dodged (id = satellite, value = 1 if it moved out of the way of a large object, 0 for
        /// small debris).</summary>
        Dodge,
        /// <summary>A shielded satellite or rocket survived a hit (id).</summary>
        ShieldHit,
        SatelliteExpired,
        SatelliteDeorbited,
        /// <summary>A tracked object reentered and burned up (id, position = last position). Deliberately silent and
        /// unseen: from orbit it would not be noticed, and a flash reads as a collision.</summary>
        Reentry,
        /// <summary>The player paid to pull a tracked object down: it is in a decaying orbit (id).</summary>
        CleanupDeorbit,
        RunawayStarted,
        RunawayEnded,
        UpgradeBought,
        /// <summary>Satellite modules were fitted in the tracker (value = total cost, value2 = satellites, flags = the
        /// LaunchMod, id = the satellite when it is a single one, otherwise 0).</summary>
        ModuleFitted,
        /// <summary>Clean swept a shell (value = debris destroyed since the last one, value2 = rounds that missed; pushed about
        /// twice a second while held).</summary>
        ManualClean,
        /// <summary>Offline catch-up (value = seconds, value2 = money earned, id unused; the bank may have moved less).</summary>
        OfflineProgress,
        /// <summary>An asteroid braked into orbit (id = asteroid, value = what its ore would pay now).</summary>
        AsteroidCaptured,
        /// <summary>An asteroid left Earth orbit (id = asteroid, flags = 1 if it was mined).</summary>
        AsteroidDeparted,
        /// <summary>A mining mission was launched (id = launch, id2 = asteroid, value = cost, value2 = family).</summary>
        RecoveryLaunch,
        /// <summary>A mining ship landed with its ore (id = asteroid, id2 = launch, value = payout).</summary>
        AsteroidRecovered,
        /// <summary>A mining ship was lost on the way (id = asteroid, id2 = launch). The asteroid can be tried again.</summary>
        RecoveryMissed,
        /// <summary>Debris became a problem for the first time: the Cleanup upgrades unlock (shell = where, value = its risk).</summary>
        CleanupRevealed,
        /// <summary>Small debris passed close to a satellite without hitting it (id = satellite). Display only.</summary>
        CloseCall,
        /// <summary>A band's Kessler pressure crossed the warning level (value = pressure).</summary>
        PressureCritical,
        /// <summary>Cleanup pulled down a tracked object and Salvage Contracts paid for it (value = bounty, id = object).</summary>
        Salvage,
        /// <summary>A new asteroid was spotted on its way in (id = asteroid, value = diameter in metres, value2 = what its
        /// ore would pay now, flags = 1 if it will pass close to the Earth).</summary>
        AsteroidSpotted,
        /// <summary>A mining ship reached its asteroid and started loading (id = asteroid, id2 = launch).</summary>
        MiningStarted,
        /// <summary>A reusable core stage touched down (id = launch).</summary>
        BoosterLanded,
        /// <summary>The company is big enough to fly to the Moon (position = the Moon).</summary>
        MoonOpened,
        /// <summary>A cargo flight to the Moon was launched (id = launch, value = cost, value2 = building).</summary>
        MoonCargoSent,
        /// <summary>A cargo ship came within the Moon's gravity (id = launch, value = building).</summary>
        MoonReached,
        /// <summary>A cargo ship landed on the Moon (id = launch, value = building, value2 = its new level).</summary>
        MoonLanding,
        /// <summary>Debris destroyed a cargo ship on its way to the Moon (id = launch, value2 = building).</summary>
        MoonCargoLost,
        /// <summary>A large object will hit a satellite (id = satellite, id2 = the object, flags = its ObjectKind,
        /// value = seconds left).</summary>
        CollisionWarning,
        /// <summary>A gun destroyed a tracked object (id = object, id2 = the Hunter Ship that fired, or 0 for the player's own
        /// guns, flags = its ObjectKind). It is out of the state: see SimulationService.TryGetWreck.</summary>
        GunHit,
        /// <summary>A gun fired at a tracked object and missed (id, id2 and flags as for GunHit).</summary>
        GunMiss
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
        /// <summary>Launches, arrivals, losses and ends of life: what it carried or was.</summary>
        public Payload payload;
        public double x, y, z;
    }

    /// <summary>Outcome of a hit on a satellite or rocket.</summary>
    public enum StrikeResult { None, Shielded, Dodged, Destroyed }
}
