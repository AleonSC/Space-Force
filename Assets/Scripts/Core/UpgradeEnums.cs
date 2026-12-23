namespace Orbital.Core
{
    /// <summary>Groups upgrades in the UI. Adding a category only requires a new enum value.</summary>
    public enum UpgradeCategory
    {
        Launch,
        Satellites,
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
        /// <summary>How much each satellite in a band adds to its launch price x (1 - v * level).</summary>
        LaunchCostGrowth,
        /// <summary>Manual launch cooldown and auto-launch interval x (1 - v)^level.</summary>
        LaunchCooldownMultiplier,
        /// <summary>Small separation debris and fairings left by a launch x max(0, 1 - v * level).</summary>
        LaunchDebrisReduction,
        /// <summary>Level 1 unlocks the auto-launcher; each extra level multiplies its interval by (1 - v).</summary>
        AutoLauncher,
        /// <summary>Satellite lifespan x (1 + v * level).</summary>
        SatelliteLifespan,
        /// <summary>Satellite income x (1 + v * level).</summary>
        SatelliteIncome,
        /// <summary>Satellite income x (1 + v * level * bands with satellites in them).</summary>
        NetworkIncome,
        /// <summary>Chance (v * level) that an expiring satellite deorbits instead of becoming debris. From level 1 the
        /// ones that do not unfold a drag sail, so drag brings them down much faster.</summary>
        DeorbitChance,
        /// <summary>Cross-section satellites show to debris x (1 - v * level) (a smaller bus is a smaller target).</summary>
        SatelliteSize,
        /// <summary>Chance (v * level) that a satellite dodges a debris hit.</summary>
        DodgeChance,
        /// <summary>Manual Clean amount x (1 + v * level).</summary>
        ManualCleanPower,
        /// <summary>All automatic cleanup rates (small and large debris) x (1 + v * level).</summary>
        CleanupEfficiency,
        /// <summary>Removes v * level small debris/sec from every shell in the upgrade's shell mask.</summary>
        CleanupRate,
        /// <summary>Pulls down v * level large (tracked) objects/sec in every shell in the upgrade's shell mask.</summary>
        CaptureRate,
        /// <summary>Cleanup spending refunded at v * level; each tracked object cleanup pulls down pays a bounty per level.</summary>
        Salvage,
        /// <summary>Ore a mining ship brings home from an asteroid x (1 + v * level).</summary>
        AsteroidIncome,
        /// <summary>Debris hits on satellites that are not dodged x (1 - v)^level.</summary>
        HitReduction
    }
}
