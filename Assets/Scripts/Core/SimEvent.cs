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
        OfflineProgress
    }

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
    }
}
