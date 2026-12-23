namespace Orbital.Core
{
    /// <summary>Groups upgrades in the UI. Adding a category only requires a new enum value.</summary>
    public enum UpgradeCategory
    {
        Launch,
        Satellites,
        Tracking,
        Cleanup
    }

    /// <summary>
    /// What an upgrade level changes. <see cref="Orbital.Simulation.Modifiers"/> turns
    /// (effect, valuePerLevel, level) into derived stats. Every effect is linear or
    /// multiplicative in level so the formula is obvious from the config.
    /// </summary>
    public enum UpgradeEffect
    {
        /// <summary>Launch cost x (1 - v)^level.</summary>
        LaunchCostMultiplier,
        /// <summary>Manual launch cooldown x (1 - v)^level.</summary>
        LaunchCooldownMultiplier,
        /// <summary>Debris shed per launch x max(0, 1 - v * level).</summary>
        LaunchDebrisReduction,
        /// <summary>Level 1 unlocks the auto-launcher; each extra level multiplies its interval by (1 - v).</summary>
        AutoLauncher,
        /// <summary>Satellite lifespan x (1 + v * level).</summary>
        SatelliteLifespan,
        /// <summary>Satellite income x (1 + v * level).</summary>
        SatelliteIncome,
        /// <summary>Chance (v * level) that an expiring satellite deorbits instead of becoming debris.</summary>
        DeorbitChance,
        /// <summary>Level 1: satellites that die afterwards unfold a sail, so drag brings them down much faster.</summary>
        DragSails,
        /// <summary>Shell capacity x (1 + v * level) (formation flying / better traffic management).</summary>
        ShellCapacity,
        /// <summary>Tracked debris share = base + v * level (max 1).</summary>
        TrackedFraction,
        /// <summary>Chance (v * level) that a satellite dodges a tracked collision.</summary>
        DodgeChance,
        /// <summary>Manual Clean amount x (1 + v * level).</summary>
        ManualCleanPower,
        /// <summary>All cleanup tech rates x (1 + v * level).</summary>
        CleanupEfficiency,
        /// <summary>Removes v * level debris/sec from every shell in the upgrade's shell mask.</summary>
        CleanupRate,
        /// <summary>Cleanup spending refunded at v * level; each tracked object cleanup pulls down pays a bounty per level.</summary>
        Salvage,
        /// <summary>Ore a mining ship brings home from an asteroid x (1 + v * level).</summary>
        AsteroidIncome,
        /// <summary>Debris hits on satellites that are not dodged x (1 - v)^level.</summary>
        HitReduction
    }
}
