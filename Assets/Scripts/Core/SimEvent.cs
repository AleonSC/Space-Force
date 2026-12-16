namespace Orbital.Core
{
    public enum SimEventType
    {
        Launch,
        AutoLaunch,
        /// <summary>Debris hit a satellite and destroyed it.</summary>
        SatelliteDestroyed,
        /// <summary>Two debris pieces collided.</summary>
        DebrisCollision,
        /// <summary>A satellite avoided a tracked collision.</summary>
        Dodge,
        SatelliteExpired,
        SatelliteDeorbited,
        RunawayStarted,
        RunawayEnded,
        UpgradeBought,
        ManualClean,
        OfflineProgress,
        /// <summary>A shielded satellite was hit and survived.</summary>
        ShieldHit,
        /// <summary>A rocket in flight was destroyed by a physical debris contact (reported by the view).</summary>
        LaunchLost
    }

    /// <summary>Outcome of a physical contact reported to the simulation.</summary>
    public enum StrikeResult { None, Shielded, Destroyed }

    /// <summary>
    /// Something that happened in the simulation, for views and the event log. Value type so the
    /// ring buffer never allocates. Meaning of <see cref="value"/>: upgrade index, debris removed, seconds, etc.
    /// </summary>
    public struct SimEvent
    {
        public SimEventType type;
        public int shell;
        public double time;
        public double value;
        public double value2;
        /// <summary>Launch events: the <see cref="LaunchMod"/> bitmask of the launch.</summary>
        public int flags;
    }
}
