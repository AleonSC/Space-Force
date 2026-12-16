using UnityEngine;

namespace Orbital.Core
{
    /// <summary>
    /// Every balance number in one place. Create an asset via Tools > Orbital > Create GameConfig Asset
    /// (saved to Assets/Resources/GameConfig.asset) to tweak values in the Inspector; otherwise the
    /// defaults in this file are used via <see cref="LoadOrCreateDefault"/>.
    /// Only plain fields are read by the simulation, so it runs headlessly (EditMode tests, balance sim).
    /// </summary>
    [CreateAssetMenu(menuName = "Orbital/Game Config", fileName = "GameConfig")]
    public class GameConfig : ScriptableObject
    {
        public const string ResourcesPath = "GameConfig";

        [Header("Simulation")]
        [Tooltip("Fixed simulation rate, independent of frame rate.")]
        public int ticksPerSecond = 10;
        [Tooltip("Offline progress is capped to this many seconds.")]
        public double offlineCapSeconds = 3600;
        public float autosaveIntervalSeconds = 30f;
        public double startingMoney = 25;

        [Header("Shells (index 0 = LEO, 1 = MEO, 2 = GEO)")]
        public ShellConfig[] shells = CreateDefaultShells();

        [Header("Collisions")]
        [Tooltip("Shell enters RUNAWAY when risk (density^2) reaches this.")]
        public double runawayRiskThreshold = 0.5;
        [Tooltip("Shell leaves RUNAWAY when risk falls below this (hysteresis).")]
        public double runawayExitThreshold = 0.35;
        [Tooltip("Collision rate multiplier while a shell is in RUNAWAY.")]
        public double runawayCollisionMultiplier = 2;
        public int fragmentsPerSatelliteHit = 12;
        [Tooltip("Fragments created when two debris collide (the two pieces are consumed).")]
        public int fragmentsPerDebrisHit = 5;
        [Tooltip("Density used for the collision rate is clamped to this, bounding cascade growth.")]
        public double collisionDensityCap = 2;
        [Tooltip("Safety cap so a runaway shell cannot stall a tick.")]
        public int maxCollisionsPerTick = 20;

        [Header("Launch")]
        public double baseLaunchCooldown = 1.5;
        [Tooltip("Auto-launcher interval at upgrade level 1, in seconds.")]
        public double autoLaunchBaseInterval = 6;
        [Tooltip("Launch failure chance = this x the target shell's collision risk (density^2), before tracking/dodge.")]
        public double launchFailureRiskScale = 0.6;
        [Tooltip("Upper bound on the launch failure chance.")]
        public double launchFailureMax = 0.5;
        [Tooltip("Extra debris when a launch is destroyed by debris (the rocket and payload break up).")]
        public double launchFailureDebris = 6;

        [Header("Launch mods (cost = fraction of the base launch cost)")]
        public double shieldCost = 0.5;
        [Tooltip("Launch failure chance multiplier with a debris shield.")]
        public double shieldFailureMultiplier = 0.3;
        [Tooltip("Chance a shielded satellite survives a debris hit.")]
        public double shieldSatelliteSaveChance = 0.6;
        public double reusableBoosterCost = 0.25;
        public double reusableBoosterDebrisMultiplier = 0.65;
        public double stageDisposalCost = 0.15;
        public double stageDisposalDebrisMultiplier = 0.75;
        public double deorbitKitCost = 0.2;

        [Header("Satellites")]
        [Tooltip("Debris created when a satellite reaches end of life without deorbit tech.")]
        public double expiredSatelliteDebris = 2;

        [Header("Tracking")]
        [Tooltip("Share of debris that is tracked before any Tracking upgrades.")]
        public double baseTrackedFraction = 0.4;
        public double maxDodgeChance = 0.9;

        [Header("Manual clean")]
        public double manualCleanAmount = 4;
        public double manualCleanCooldown = 2;

        [Header("Sustainability")]
        [Tooltip("Income multiplier = max(min, averageShellHealth^exponent).")]
        public double sustainabilityExponent = 2;
        public double sustainabilityMinimum = 0.1;

        [Header("Upgrades")]
        public UpgradeDefinition[] upgrades = CreateDefaultUpgrades();

        public double TickInterval => 1.0 / ticksPerSecond;

        public double LaunchModCost(LaunchMod mod)
        {
            switch (mod)
            {
                case LaunchMod.Shield: return shieldCost;
                case LaunchMod.ReusableBooster: return reusableBoosterCost;
                case LaunchMod.StageDisposal: return stageDisposalCost;
                case LaunchMod.DeorbitKit: return deorbitKitCost;
                default: return 0;
            }
        }
        public int ShellCount => shells.Length;

        /// <summary>Loads Resources/GameConfig if present, otherwise builds an in-memory default instance.</summary>
        public static GameConfig LoadOrCreateDefault()
        {
            var config = Resources.Load<GameConfig>(ResourcesPath);
            if (config == null)
            {
                config = CreateInstance<GameConfig>();
                config.name = "GameConfig (defaults)";
            }
            return config;
        }

        public int FindUpgradeIndex(string id)
        {
            for (int i = 0; i < upgrades.Length; i++)
                if (upgrades[i].id == id) return i;
            return -1;
        }

        public static ShellConfig[] CreateDefaultShells()
        {
            return new[]
            {
                // Kessler tuning: with drag R = capacity * dragDecay and net fragments k = fragmentsPerDebrisHit - 2,
                // the cascade becomes self-sustaining above density d* = R / (collisionRate * k).
                // LEO/MEO are tuned so d* ~ 0.7 (risk ~50% = the RUNAWAY threshold). GEO has no drag: any debris stays.
                new ShellConfig
                {
                    name = "LEO", launchCost = 10, launchCostGrowth = 1.085, incomePerSatellite = 1,
                    satelliteLifespan = 240, launchDebris = 4, capacity = 700, collisionRate = 1.9,
                    dragDecayPerSecond = 0.0058, ringRadius = 2.3f
                },
                new ShellConfig
                {
                    name = "MEO", launchCost = 500, launchCostGrowth = 1.09, incomePerSatellite = 12,
                    satelliteLifespan = 480, launchDebris = 4, capacity = 2000, collisionRate = 0.75,
                    dragDecayPerSecond = 0.0008, ringRadius = 3.0f
                },
                new ShellConfig
                {
                    name = "GEO", launchCost = 25000, launchCostGrowth = 1.12, incomePerSatellite = 150,
                    satelliteLifespan = 900, launchDebris = 5, capacity = 2500, collisionRate = 0.5,
                    dragDecayPerSecond = 0, ringRadius = 4.2f
                },
            };
        }

        public static UpgradeDefinition[] CreateDefaultUpgrades()
        {
            const int LEO = 1, MEO = 2, GEO = 4;
            return new[]
            {
                // Launch
                new UpgradeDefinition("launch_cost", "Bulk Contracts", "Launches cost 10% less per level.",
                    UpgradeCategory.Launch, UpgradeEffect.LaunchCostMultiplier, 60, 3, 5, 0.10),
                new UpgradeDefinition("launch_cooldown", "Pad Turnaround", "Launch cooldown -15% per level.",
                    UpgradeCategory.Launch, UpgradeEffect.LaunchCooldownMultiplier, 40, 2.5, 4, 0.15),
                new UpgradeDefinition("reusable_boosters", "Reusable Boosters", "Launch debris -20% per level.",
                    UpgradeCategory.Launch, UpgradeEffect.LaunchDebrisReduction, 150, 2.5, 4, 0.20),
                new UpgradeDefinition("auto_launcher", "Auto-Launcher", "Launches to the selected shell automatically. Extra levels: -20% interval.",
                    UpgradeCategory.Launch, UpgradeEffect.AutoLauncher, 250, 3, 5, 0.20),

                // Satellites
                new UpgradeDefinition("sat_lifespan", "Hardened Buses", "Satellite lifespan +25% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.SatelliteLifespan, 100, 2.5, 4, 0.25),
                new UpgradeDefinition("sat_income", "Better Transponders", "Satellite income +25% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.SatelliteIncome, 80, 2.5, 5, 0.25),
                new UpgradeDefinition("sat_deorbit", "Onboard Deorbit", "25% per level: expired satellites deorbit instead of becoming debris.",
                    UpgradeCategory.Satellites, UpgradeEffect.DeorbitChance, 200, 2.5, 4, 0.25),
                new UpgradeDefinition("formation_flying", "Formation Flying", "Shell capacity +15% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.ShellCapacity, 400, 3, 4, 0.15),

                // Tracking
                new UpgradeDefinition("radar", "Radar Network", "Tracks +15% of debris per level.",
                    UpgradeCategory.Tracking, UpgradeEffect.TrackedFraction, 120, 2.5, 4, 0.15),
                new UpgradeDefinition("avoidance", "Collision Avoidance", "Satellites dodge +20% of tracked collisions per level.",
                    UpgradeCategory.Tracking, UpgradeEffect.DodgeChance, 200, 2.5, 4, 0.20),
                new UpgradeDefinition("catalog", "Debris Catalog", "Manual Clean removes +100% per level.",
                    UpgradeCategory.Tracking, UpgradeEffect.ManualCleanPower, 80, 2.5, 4, 1.0),
                new UpgradeDefinition("targeting", "Targeting Data", "All cleanup tech +25% per level.",
                    UpgradeCategory.Tracking, UpgradeEffect.CleanupEfficiency, 600, 3, 4, 0.25),

                // Cleanup
                new UpgradeDefinition("nets", "Capture Nets", "Removes 0.5 debris/s per level in LEO.",
                    UpgradeCategory.Cleanup, UpgradeEffect.CleanupRate, 300, 1.8, 6, 0.5, LEO),
                new UpgradeDefinition("tugs", "Debris Tugs", "Removes 0.4 debris/s per level in MEO and GEO.",
                    UpgradeCategory.Cleanup, UpgradeEffect.CleanupRate, 1500, 2, 6, 0.4, MEO | GEO),
                new UpgradeDefinition("laser", "Ground Laser", "Removes 3 debris/s per level in LEO.",
                    UpgradeCategory.Cleanup, UpgradeEffect.CleanupRate, 2500, 2.5, 4, 3.0, LEO),
                new UpgradeDefinition("sweepers", "Sweeper Drones", "Removes 1 debris/s per level in every shell.",
                    UpgradeCategory.Cleanup, UpgradeEffect.CleanupRate, 10000, 2.5, 4, 1.0, LEO | MEO | GEO),
            };
        }
    }
}
