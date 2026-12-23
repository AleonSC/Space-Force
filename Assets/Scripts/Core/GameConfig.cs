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
        [Tooltip("In-game calendar pace: calendar days per game second. The date starts at Sputnik 1 (4 Oct 1957) and stops when a band goes into Kessler runaway.")]
        public double calendarDaysPerSecond = 20;

        [Header("Shells (index 0 = LEO, 1 = MEO, 2 = GEO)")]
        public ShellConfig[] shells = CreateDefaultShells();

        [Header("Physics (Earth radii, game seconds)")]
        [Tooltip("Gravitational parameter. With GEO at 6.61 Earth radii its period equals the Earth's rotation (geostationary).")]
        public double mu = 0.6;
        public double earthRadius = 1.0;
        [Tooltip("Objects whose periapsis falls below this burn up.")]
        public double reentryRadius = 1.02;
        [Tooltip("Oblateness (real Earth 1.08e-3; compressed so orbital planes visibly precess).")]
        public double j2 = 0.003;
        [Tooltip("Atmosphere scale height; no drag above 7 of them (top of LEO).")]
        public double atmosphereScaleHeight = 0.05;
        public double dragStrength = 0.012;
        public double earthRotationPeriod = 138;
        [Tooltip("Game velocity unit in km/s (LEO speed ~7.7 km/s), for breakup energies.")]
        public double kmPerSecondPerUnit = 10.2;

        [Header("Launch geometry")]
        [Tooltip("Launch site latitude (degrees). Inclinations below it cannot be reached.")]
        public double launchSiteLatitude = 28.5;
        [Tooltip("Orbital planes the player can launch into (inclination, degrees).")]
        public double[] inclinationFamilies = { 28.5, 53, 97.5 };
        public string[] inclinationNames = { "Low 28\u00b0", "Mid 53\u00b0", "Polar 98\u00b0" };
        [Tooltip("Parking orbit radius where the first stage separates.")]
        public double parkingRadius = 1.06;
        public double ascentTime = 1.3;
        [Tooltip("Ascent losses (gravity + drag), velocity units.")]
        public double ascentLosses = 0.15;
        [Tooltip("Effective exhaust velocity: cost scales with exp(delta-v / ve) (rocket equation).")]
        public double exhaustVelocity = 0.39;
        [Tooltip("Fairing jettison, as a fraction of the transfer coast.")]
        public double fairingJettisonAt = 0.25;

        [Header("Objects (masses kg, radii in Earth radii)")]
        public double satelliteMass = 500, boosterMass = 1500, upperStageMass = 800, fairingMass = 300;
        [Tooltip("Collision radius of satellites (game-scaled: real objects would essentially never meet).")]
        public double satelliteRadius = 0.0031;
        public double stageRadius = 0.0035;
        public double fairingRadius = 0.0023;
        public double fragmentRadius = 0.0016;
        [Tooltip("Radius of an untracked debris piece (for flux cross-sections).")]
        public double smallDebrisRadius = 0.0022;
        public double smallDebrisMass = 1;
        [Tooltip("Hard cap on tracked objects; beyond it new fragments are counted as untracked debris.")]
        public int maxTrackedObjects = 2500;
        [Tooltip("New objects ignore conjunctions this long (pieces of one breakup start out together).")]
        public double collisionGrace = 1.0;

        [Header("Breakup (NASA Standard Breakup Model)")]
        public double trackedFragmentSize = 1.5;
        public double untrackedFragmentSize = 0.9;
        public double breakupCountScale = 1;
        public double breakupSpreadBoost = 6;
        public int maxTrackedFragments = 8;
        [Tooltip("Net untracked pieces created when two untracked pieces collide (they are consumed).")]
        public int fragmentsPerDebrisHit = 5;
        [Tooltip("Minimum relative-speed factor between debris (eccentricity spread), as a fraction of orbital speed.")]
        public double relativeSpeedFloor = 0.15;
        [Tooltip("Safety cap so a cascade cannot stall a tick.")]
        public int maxCollisionsPerTick = 20;

        [Header("Runaway (Kessler) detection")]
        [Tooltip("RUNAWAY when collisional debris growth outpaces removal fast enough to double debris within this many seconds.")]
        public double runawayDoublingTime = 900;
        [Tooltip("RUNAWAY ends once the doubling time is longer than this.")]
        public double runawayExitDoublingTime = 1800;
        [Tooltip("Minimum debris before a shell can be considered runaway.")]
        public double runawayMinimumDebris = 60;

        [Header("Launch")]
        public double baseLaunchCooldown = 1.5;
        [Tooltip("Auto-launcher interval at upgrade level 1, in seconds.")]
        public double autoLaunchBaseInterval = 6;

        [Header("Launch mods (cost = fraction of the base launch cost)")]
        public double shieldCost = 0.25;
        [Tooltip("Chance a shielded satellite or rocket survives a debris hit.")]
        public double shieldSatelliteSaveChance = 0.6;
        public double reusableBoosterCost = 0.25;
        public double stageDisposalCost = 0.15;
        public double deorbitKitCost = 0.2;
        public double solarPanelsCost = 0.3;
        public double ionDriveCost = 0.2;
        [Tooltip("Rideshare: satellites carried by one launch.")]
        public int rideshareSatellites = 3;
        public double rideshareCost = 0.8;
        [Tooltip("Rideshare smallsats live this fraction of a normal satellite's lifespan.")]
        public double rideshareLifespan = 0.6;
        [Tooltip("Small untracked debris a rideshare dispenser sheds at deployment (springs, adapters, covers).")]
        public double rideshareDebris = 2;

        [Header("Satellite modules (how fast lifespan runs down; the factors multiply)")]
        [Tooltip("Lifespan drain while the energy shield is on.")]
        public double shieldDrain = 1.5;
        [Tooltip("Lifespan drain with extra solar panels.")]
        public double solarPanelsDrain = 0.7;
        [Tooltip("Lifespan drain with an ion drive.")]
        public double ionDriveDrain = 0.8;

        [Header("Satellites")]
        [Tooltip("Small untracked debris shed when a satellite dies without deorbit tech (the dead bus itself stays tracked).")]
        public double expiredSatelliteDebris = 1;

        [Header("Tracking")]
        [Tooltip("Share of untracked debris whose conjunctions radar can still predict (for dodges), before upgrades.")]
        public double baseTrackedFraction = 0.4;
        public double maxDodgeChance = 0.9;

        [Header("Manual clean")]
        public double manualCleanAmount = 4;
        [Tooltip("Clean is held to sweep: it removes manualCleanAmount pieces and costs one cleanCost per this many seconds (and deorbits one tracked object).")]
        public double manualCleanCooldown = 2;
        [Tooltip("The Cleanup upgrades appear once a shell with satellites reaches this risk (or a satellite is lost to debris).")]
        public double cleanupRevealRisk = 0.03;

        [Header("Sustainability")]
        [Tooltip("Income multiplier = max(min, averageShellHealth^exponent).")]
        public double sustainabilityExponent = 2;
        public double sustainabilityMinimum = 0.1;

        [Header("Hot-band premium (crowded bands pay more)")]
        [Tooltip("Satellite risk where the premium starts.")]
        public double hotRiskStart = 0.1;
        [Tooltip("Satellite risk where the premium is full (the red danger line on the risk bar).")]
        public double hotRiskFull = 0.6;
        [Tooltip("Extra income from a band's satellites at full premium. Zero once the band is in runaway.")]
        public double hotBandPremium = 0.75;

        [Header("Kessler pressure (how close a band is to runaway; 1 = runaway)")]
        [Tooltip("Pressure that raises the critical warning; it re-arms once pressure falls below pressureWarningReset.")]
        public double pressureWarning = 0.8;
        public double pressureWarningReset = 0.6;

        [Header("Close calls")]
        [Tooltip("Near misses reported per debris hit (an alert cross-section this many times the hit cross-section). Display only.")]
        public double closeCallFactor = 12;

        [Header("Salvage")]
        [Tooltip("Bounty per tracked object pulled down by cleanup, per Salvage Contracts level, as a multiple of the band's base launch cost. Scaled by (1 + band pressure).")]
        public double salvageBountyFactor = 0.1;

        [Header("Asteroids and recovery missions")]
        [Tooltip("Seconds between asteroid arrivals (random in this range).")]
        public double asteroidIntervalMin = 40, asteroidIntervalMax = 80;
        public int maxAsteroids = 4;
        [Tooltip("Seconds an asteroid falls in before it is captured (it cannot be met before).")]
        public double asteroidFallTime = 20;
        [Tooltip("Seconds a captured asteroid stays in orbit before it leaves again.")]
        public double asteroidStayMin = 180, asteroidStayMax = 360;
        [Tooltip("Chance an asteroid is captured in each shell (LEO, MEO, GEO).")]
        public double[] asteroidShellWeights = { 0.45, 0.4, 0.15 };
        [Tooltip("Highest inclination of a captured asteroid (degrees); some arrive retrograde.")]
        public double asteroidMaxInclination = 70;
        public double asteroidRetrogradeChance = 0.15;
        [Tooltip("Mission cost as a multiple of the base launch cost of the shell the ship flies to.")]
        public double recoveryCostFactor = 2;
        [Tooltip("Reward as a multiple of the base launch cost of the asteroid's shell (random in this range).")]
        public double asteroidRewardMin = 6, asteroidRewardMax = 12;
        [Tooltip("A recovery ship grabs its asteroid within this fraction of the asteroid's orbit radius.")]
        public double recoveryCaptureFraction = 0.035;
        [Tooltip("Share of the asteroid's band's small debris a successful recovery sweeps up on the way home.")]
        public double recoverySweepFraction = 0.25;

        [Header("Upgrades")]
        public UpgradeDefinition[] upgrades = CreateDefaultUpgrades();

        public double TickInterval => 1.0 / ticksPerSecond;
        public int FamilyCount => inclinationFamilies.Length;
        public double FamilyInclination(int family) => inclinationFamilies[family] * System.Math.PI / 180.0;
        public double LaunchLatitude => launchSiteLatitude * System.Math.PI / 180.0;
        public string FamilyName(int family) =>
            inclinationNames != null && family < inclinationNames.Length ? inclinationNames[family] : inclinationFamilies[family] + "\u00b0";

        public Orbital.Physics.PhysicsConstants Physics => new Orbital.Physics.PhysicsConstants
        {
            mu = mu, earthRadius = earthRadius, reentryRadius = reentryRadius, j2 = j2,
            scaleHeight = atmosphereScaleHeight, dragStrength = dragStrength,
            earthRotationPeriod = earthRotationPeriod, kmPerSecondPerUnit = kmPerSecondPerUnit
        };

        public Orbital.Physics.BreakupParams Breakup => new Orbital.Physics.BreakupParams
        {
            trackedSize = trackedFragmentSize, untrackedSize = untrackedFragmentSize, countScale = breakupCountScale,
            spreadBoost = breakupSpreadBoost, maxTrackedFragments = maxTrackedFragments
        };

        public double LaunchModCost(LaunchMod mod)
        {
            switch (mod)
            {
                case LaunchMod.Shield: return shieldCost;
                case LaunchMod.ReusableBooster: return reusableBoosterCost;
                case LaunchMod.StageDisposal: return stageDisposalCost;
                case LaunchMod.DeorbitKit: return deorbitKitCost;
                case LaunchMod.Rideshare: return rideshareCost;
                case LaunchMod.SolarPanels: return solarPanelsCost;
                case LaunchMod.IonDrive: return ionDriveCost;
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
            // Real proportions (Earth radii): LEO 130-2200 km with traffic near 760 km, MEO up to 25,000 km with
            // the GPS-like ring at 20,200 km, GEO at 35,786 km. Only LEO has drag; MEO and GEO debris stays forever.
            return new[]
            {
                new ShellConfig
                {
                    name = "LEO", launchCost = 10, launchCostGrowth = 1.085, incomePerSatellite = 1, cleanCost = 15, autoCleanCostPerPiece = 1,
                    satelliteLifespan = 240, launchDebris = 1, ringRadius = 1.12, innerRadius = 1.02, outerRadius = 1.35
                },
                new ShellConfig
                {
                    name = "MEO", launchCost = 500, launchCostGrowth = 1.09, incomePerSatellite = 12, cleanCost = 600, autoCleanCostPerPiece = 40,
                    satelliteLifespan = 480, launchDebris = 1, ringRadius = 4.17, innerRadius = 1.35, outerRadius = 5.0
                },
                new ShellConfig
                {
                    name = "GEO", launchCost = 25000, launchCostGrowth = 1.12, incomePerSatellite = 150, cleanCost = 30000, autoCleanCostPerPiece = 2000,
                    satelliteLifespan = 900, launchDebris = 1, ringRadius = 6.61, innerRadius = 5.0, outerRadius = 8.0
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
                new UpgradeDefinition("reusable_boosters", "Clean Separation", "Launch debris -20% per level: fewer separation pieces, and fairings caught for reuse.",
                    UpgradeCategory.Launch, UpgradeEffect.LaunchDebrisReduction, 150, 2.5, 4, 0.20),
                new UpgradeDefinition("auto_launcher", "Auto-Launcher", "Launches to the selected shell automatically. Extra levels: -20% interval.",
                    UpgradeCategory.Launch, UpgradeEffect.AutoLauncher, 250, 3, 5, 0.20),

                // Satellites
                // Absorbed the retired "solar_arrays" line (GameState.Normalize converts old saves).
                new UpgradeDefinition("sat_lifespan", "Hardened Buses", "Satellite lifespan +50% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.SatelliteLifespan, 100, 2.6, 6, 0.5),
                new UpgradeDefinition("sat_income", "Better Transponders", "Satellite income +25% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.SatelliteIncome, 80, 2.5, 5, 0.25),
                new UpgradeDefinition("sat_deorbit", "Onboard Deorbit", "25% per level: expired satellites deorbit instead of becoming debris.",
                    UpgradeCategory.Satellites, UpgradeEffect.DeorbitChance, 200, 2.5, 4, 0.25),
                new UpgradeDefinition("deorbit_thrusters", "Deorbit Thrusters", "Satellites that die afterwards lose altitude to drag instead of holding their orbit.",
                    UpgradeCategory.Satellites, UpgradeEffect.DeorbitThrusters, 150, 1, 1, 1),
                new UpgradeDefinition("formation_flying", "Compact Buses", "Satellite collision cross-section -13% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.ShellCapacity, 400, 3, 4, 0.15),

                // Tracking
                new UpgradeDefinition("radar", "Radar Network", "Predicts conjunctions with +15% of untracked debris per level (enables dodges).",
                    UpgradeCategory.Tracking, UpgradeEffect.TrackedFraction, 120, 2.5, 4, 0.15),
                new UpgradeDefinition("avoidance", "Collision Avoidance", "Satellites dodge +20% of predicted conjunctions per level.",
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
                new UpgradeDefinition("salvage", "Salvage Contracts", "Cleanup refunds 25% of its cost per level, and every object pulled down pays a bounty (more in hot bands).",
                    UpgradeCategory.Cleanup, UpgradeEffect.Salvage, 400, 3, 3, 0.25),
                new UpgradeDefinition("sweepers", "Sweeper Drones", "Removes 1 debris/s per level in every shell.",
                    UpgradeCategory.Cleanup, UpgradeEffect.CleanupRate, 10000, 2.5, 4, 1.0, LEO | MEO | GEO),
            };
        }
    }
}
