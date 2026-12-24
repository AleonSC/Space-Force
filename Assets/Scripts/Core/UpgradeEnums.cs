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
        /// <summary>Crowding fee of every launch x (1 - v * level).</summary>
        CrowdingFee,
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
        /// <summary>Hunter Ships, Sweeper Ships and the Ground Laser work x (1 + v * level) as fast.</summary>
        CleanupEfficiency,
        /// <summary>The laser station on the ground removes up to v * level small debris/sec from the lowest band.</summary>
        GroundLaser,
        /// <summary>Level 1 unlocks Hunter Ships; each extra level adds v to their rate of fire and
        /// GameConfig.hunterRangePerLevel to their range.</summary>
        HunterShips,
        /// <summary>Cleanup spending refunded at v * level; each tracked object cleanup pulls down pays a bounty per level.</summary>
        Salvage,
        /// <summary>Ore a mining ship brings home from an asteroid x (1 + v * level).</summary>
        AsteroidIncome,
        /// <summary>Debris hits on satellites that are not dodged x (1 - v)^level.</summary>
        HitReduction,
        /// <summary>Level 1 unlocks Sweeper Ships; each extra level makes them faster by v.</summary>
        SweeperShips,
        /// <summary>Chance that a gun hits + v * level (at most GameConfig.maxGunAccuracy).</summary>
        GunAccuracy,
        /// <summary>The player's own guns and those of Hunter Ships become lasers: they fire x (1 + v * level) as fast, hit
        /// with GameConfig.laserAccuracy, and sweeping costs nothing.</summary>
        LaserWeapons
    }
}
