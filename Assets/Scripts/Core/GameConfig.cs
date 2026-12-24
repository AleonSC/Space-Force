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
        public double startingMoney = 30;
        [Tooltip("In-game calendar pace: calendar days per game second. The date starts at Sputnik 1 (4 Oct 1957) and stops when a band goes into Kessler runaway.")]
        public double calendarDaysPerSecond = 20;

        [Header("Shells (index 0 = LEO, 1 = MEO, 2 = GEO)")]
        public ShellConfig[] shells = CreateDefaultShells();

        [Header("Physics (the real Earth; Earth radii, game seconds)")]
        [Tooltip("One sidereal day in game seconds. Gravity follows from it, so orbits keep their real periods relative to the Earth's spin.")]
        public double earthRotationPeriod = 138;
        [Tooltip("Oblateness: turns orbital planes (a 98 degree LEO plane by about one degree a day, sun-synchronous).")]
        public double j2 = Orbital.Physics.PhysicsConstants.EarthJ2;
        [Tooltip("Objects that come down to this radius (128 km up) burn up.")]
        public double reentryRadius = 1.02;
        [Tooltip("Satellite drag coefficient x area / mass (m^2/kg).")]
        public double dragAreaToMass = 0.022;
        [Tooltip("How much faster than the orbits decay runs (1 = real). Real LEO debris takes decades to come down; here it takes about a minute.")]
        public double dragSpeedup = 150000;

        [Header("Launch geometry")]
        [Tooltip("Launch site latitude (degrees). Inclinations below it cannot be reached.")]
        public double launchSiteLatitude = 28.5;
        [Tooltip("Orbital planes the player can launch into (inclination, degrees).")]
        public double[] inclinationFamilies = { 28.5, 53, 98.5 };
        public string[] inclinationNames = { "Low 28\u00b0", "Mid 53\u00b0", "Polar 98\u00b0" };
        [Tooltip("Parking orbit radius (383 km up) where the first stage separates.")]
        public double parkingRadius = 1.06;
        [Tooltip("Seconds the climb to the parking orbit is shown for. It really takes 0.9 (nine minutes): it plays in slow motion, speeding up to game speed at the end.")]
        public double ascentTime = 7;
        [Tooltip("What gravity and drag cost during the climb, velocity units (2.28 km/s, as simulated by AscentProfile).")]
        public double ascentLosses = 0.223;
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
        [Tooltip("The pieces of a breakup hit nothing this long (they start out together).")]
        public double collisionGrace = 1.0;

        [Header("Breakup (NASA Standard Breakup Model)")]
        public double trackedFragmentSize = 1.5;
        public double untrackedFragmentSize = 0.9;
        public double breakupCountScale = 1;
        public double breakupSpreadBoost = 1;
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
        [Tooltip("The auto-launcher only launches satellites expected to earn this many times their price.")]
        public double autoLaunchMinReturn = 2;

        [Tooltip("How fast the crowding fee climbs with the number of objects in a band (the fee is their number to this power).")]
        public double crowdingPower = 2.5;
        [Tooltip("Pieces of small debris that add as much to the crowding fee as one large object. A shattered satellite leaves about 20.")]
        public double crowdingSmallDebris = 20;

        [Header("Launch mods (cost = fraction of the base launch cost)")]
        public double shieldCost = 0.15;
        [Tooltip("Chance a shielded satellite or rocket survives a debris hit.")]
        public double shieldSatelliteSaveChance = 0.8;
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
        public double shieldDrain = 1.25;
        [Tooltip("Lifespan drain with extra solar panels.")]
        public double solarPanelsDrain = 0.7;
        [Tooltip("Lifespan drain with an ion drive.")]
        public double ionDriveDrain = 0.8;
        [Tooltip("Extra income from a satellite with extra solar panels (more power for its payload).")]
        public double solarPanelsIncome = 0.25;
        [Tooltip("Extra income from a satellite with an ion drive (it holds a better position).")]
        public double ionDriveIncome = 0.15;

        [Header("Satellites")]
        [Tooltip("Small untracked debris shed when a satellite dies without deorbit tech (the dead bus itself stays tracked).")]
        public double expiredSatelliteDebris = 1;

        [Header("Collision warnings and avoidance")]
        [Tooltip("How long before a large object hits a satellite the warning comes, in seconds. Launches, stages and retired satellites are timed to miss everything for this long.")]
        public double warningTime = 20;
        [Tooltip("Large objects hit a satellite within this many times the sum of their collision radii (more = more warnings).")]
        public double satelliteReach = 2;
        [Tooltip("Share of its full lifespan a satellite uses up to dodge (fuel).")]
        public double dodgeLifeCost = 0.1;
        [Tooltip("Price of pulling down a large object at once, as a fraction of a launch into its band.")]
        public double pullDownCost = 0.25;
        [Tooltip("Dodges Collision Avoidance makes by itself, per minute and level.")]
        public double autoDodgesPerMinute = 2;
        public double maxDodgeChance = 0.9;

        [Header("Guns (the sweep by hand, and Hunter Ships)")]
        [Tooltip("Chance that a round hits, before any Fire Control. A hit destroys debris of any size.")]
        public double gunAccuracy = 0.5;
        [Tooltip("No upgrade makes guns hit more often than this.")]
        public double maxGunAccuracy = 0.85;
        [Tooltip("Chance that a laser hits, once Laser Weapons have replaced the guns.")]
        public double laserAccuracy = 0.98;

        [Header("Manual clean")]
        [Tooltip("Rounds fired at small debris per manualCleanCooldown (how many hit depends on gunAccuracy).")]
        public double manualCleanAmount = 4;
        [Tooltip("Clean is held to sweep: it fires manualCleanAmount rounds and costs one cleanCost per this many seconds (and takes one shot at a tracked object).")]
        public double manualCleanCooldown = 2;
        [Tooltip("The Cleanup upgrades appear once a shell with satellites reaches this risk (or a satellite is lost to debris).")]
        public double cleanupRevealRisk = 0.03;

        [Header("Cleanup ships (range and orbit are per shell)")]
        [Tooltip("Price of the rocket for a ship, relative to one for a satellite into the same band and plane (the crowding fee is the same). Running it is free.")]
        public double hunterCost = 4;
        public double sweeperCost = 4;
        [Tooltip("Lifespan relative to a satellite in the same band.")]
        public double shipLifespan = 2;
        [Tooltip("Seconds between two shots of a Hunter Ship, at upgrade level 1. It reloads as long after a miss.")]
        public double hunterReload = 12;
        [Tooltip("Extra range per upgrade level after the first.")]
        public double hunterRangePerLevel = 0.15;
        [Tooltip("Small debris a Sweeper Ship collects per second, at upgrade level 1.")]
        public double sweeperRate = 1.5;

        [Header("Ground Laser (a station on the Earth: it reaches the lowest band only)")]
        [Tooltip("Where it stands (degrees; the launch site is at longitude 0).")]
        public double laserLatitude = 31, laserLongitude = -5;
        [Tooltip("It can hit what is at least this far above its horizon (degrees).")]
        public double laserMinElevation = 20;
        [Tooltip("Seconds it needs to bring down a piece that is overhead: with little debris about it has to wait for some to pass.")]
        public double laserDwell = 0.2;
        [Tooltip("Money spent per piece (it stops when broke).")]
        public double laserCostPerPiece = 1;

        [Header("Sustainability")]
        [Tooltip("Income multiplier = max(min, averageShellHealth^exponent).")]
        public double sustainabilityExponent = 3;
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
        [Tooltip("Bounty per tracked object that cleanup destroys or pulls down, per Salvage Contracts level, as a multiple of the band's base launch cost. Scaled by (1 + band pressure).")]
        public double salvageBountyFactor = 0.1;

        [Tooltip("Drag of a dead satellite with a drag sail, relative to one without.")]
        public double dragSailBallistic = 5;

        [Header("Asteroids")]
        [Tooltip("Seconds before the first asteroid of a new game shows up.")]
        public double asteroidFirstArrival = 240;
        [Tooltip("Seconds between asteroid arrivals (random in this range).")]
        public double asteroidIntervalMin = 420, asteroidIntervalMax = 840;
        public int maxAsteroids = 2;
        [Tooltip("Seconds an asteroid is seen falling in before it brakes into orbit, and flying off when it leaves.")]
        public double asteroidFallTime = 60;
        [Tooltip("Seconds a captured asteroid stays in orbit before it leaves again.")]
        public double asteroidStayMin = 600, asteroidStayMax = 900;
        [Tooltip("Lowest point of a captured asteroid's orbit (Earth radii): far beyond GEO at 6.6.")]
        public double asteroidOrbitMin = 10, asteroidOrbitMax = 14;
        public double asteroidMaxEccentricity = 0.25;
        [Tooltip("Chance an asteroid swings past close to the Earth, and how low its orbit then dips (Earth radii).")]
        public double asteroidCloseChance = 0.05;
        public double asteroidCloseMin = 1.5, asteroidCloseMax = 5;
        [Tooltip("Highest inclination of a captured asteroid (degrees); a few arrive retrograde.")]
        public double asteroidMaxInclination = 45;
        public double asteroidRetrogradeChance = 0.08;
        [Tooltip("Diameter (metres). Small ones are the most common, as in space.")]
        public double asteroidDiameterMin = 300, asteroidDiameterMax = 10000;

        [Header("Asteroid mining missions (prices grow with the company: they are seconds of its income)")]
        [Tooltip("Ore a ship brings home from the smallest asteroid, in seconds of income; it grows with diameter to the power below.")]
        public double asteroidOreSeconds = 70;
        public double asteroidOreSizePower = 0.55;
        [Tooltip("Mission price in seconds of income for the reference delta-v; more delta-v costs more (rocket equation).")]
        public double recoveryCostSeconds = 12;
        [Tooltip("Delta-v of an average mission (velocity units).")]
        public double recoveryReferenceDeltaV = 1.473;
        [Tooltip("Income per second used for a company that earns less than this.")]
        public double asteroidMinimumIncome = 10;
        [Tooltip("Seconds a ship spends at the asteroid loading ore.")]
        public double recoveryMiningTime = 12;
        [Tooltip("Longest a ship may wait on the pad for its launch window (seconds).")]
        public double recoveryMaxWait = 90;

        [Header("Moon base")]
        [Tooltip("The Moon opens once this much has been earned in total and a satellite is in the highest band.")]
        public double moonUnlockEarned = 1e7;
        [Tooltip("Seconds the quick flight takes to climb to the Moon's distance (the cheap one takes about 690).")]
        public double moonFastFlight = 300;
        [Tooltip("Seconds the landing burn is shown for. It really takes 1.2 (twelve minutes): it plays in slow motion, like the climb.")]
        public double moonLandingTime = 9;
        [Tooltip("Delta-v of the cheapest flights (velocity units): building prices are for these, more delta-v costs more.")]
        public double moonReferenceDeltaV = 1.52;
        public MoonBuildingDefinition[] moonBuildings = CreateDefaultMoonBuildings();

        [Header("Upgrades")]
        public UpgradeDefinition[] upgrades = CreateDefaultUpgrades();

        public double TickInterval => 1.0 / ticksPerSecond;
        /// <summary>Distances are in Earth radii.</summary>
        public double earthRadius => 1;
        public int FamilyCount => inclinationFamilies.Length;
        /// <summary>Inclination (radians) a launch in plane <paramref name="family"/> climbs into.</summary>
        public double LaunchInclination(int family) => inclinationFamilies[family] * System.Math.PI / 180.0;
        /// <summary>Inclination (radians) satellites of a plane end up in: over the equator for GEO's lowest one.</summary>
        public double FamilyInclination(int shell, int family) => IsEquatorial(shell, family) ? 0 : LaunchInclination(family);
        /// <summary>The upper stage turns this plane onto the equator when it arrives (a geostationary orbit).</summary>
        public bool IsEquatorial(int shell, int family) => family == 0 && shells[shell].equatorial;
        public double LaunchLatitude => launchSiteLatitude * System.Math.PI / 180.0;
        public string FamilyName(int shell, int family) => IsEquatorial(shell, family) ? "Equator 0\u00b0" :
            inclinationNames != null && family < inclinationNames.Length ? inclinationNames[family] : inclinationFamilies[family] + "\u00b0";

        public Orbital.Physics.PhysicsConstants Physics
        {
            get
            {
                var k = Orbital.Physics.PhysicsConstants.RealEarth(earthRotationPeriod);
                k.j2 = j2;
                k.reentryRadius = reentryRadius;
                k.dragStrength = dragAreaToMass * Orbital.Physics.PhysicsConstants.EarthRadiusKm * 1000 * dragSpeedup;
                return k;
            }
        }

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

        /// <summary>Price of a payload's rocket relative to a plain satellite's.</summary>
        public double PayloadCost(Payload payload)
        {
            switch (payload)
            {
                case Payload.HunterShip: return hunterCost;
                case Payload.SweeperShip: return sweeperCost;
                default: return 1;
            }
        }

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
            // Real proportions (Earth radii): LEO 130-2200 km with traffic near 765 km, MEO up to 25,000 km with
            // the GPS ring at 20,200 km (two orbits a day), GEO at 35,790 km (one). Only LEO has drag; MEO and GEO
            // debris stays forever, and it stays near the ring where the traffic is (trafficThickness).
            // Planes pay for what they see: polar LEO passes over the whole planet, tilted MEO is where navigation
            // satellites fly, and an equatorial GEO satellite hovers over one spot.
            return new[]
            {
                new ShellConfig
                {
                    name = "LEO", launchCost = 9, crowdingScale = 15, incomePerSatellite = 1, cleanCost = 15,
                    satelliteLifespan = 240, launchDebris = 1, ringRadius = 1.12, innerRadius = 1.02, outerRadius = 1.35,
                    debrisDecayTime = 450, planeIncome = new[] { 1, 1.05, 1.15 }, hunterRange = 0.4
                },
                new ShellConfig
                {
                    name = "MEO", launchCost = 500, crowdingScale = 12, incomePerSatellite = 12, cleanCost = 600,
                    satelliteLifespan = 480, launchDebris = 1, ringRadius = 4.1644, innerRadius = 1.35, outerRadius = 5.0,
                    trafficThickness = 0.06, planeIncome = new[] { 1, 1.05, 1.15 }, hunterRange = 2, shipOffset = 0.3
                },
                new ShellConfig
                {
                    name = "GEO", launchCost = 25000, crowdingScale = 8, incomePerSatellite = 150, cleanCost = 30000,
                    satelliteLifespan = 900, launchDebris = 1, ringRadius = 6.61106, innerRadius = 5.0, outerRadius = 8.0,
                    trafficThickness = 0.04, equatorial = true, slotSpread = 0, planeIncome = new[] { 1.12, 1, 1.05 },
                    hunterRange = 3, shipOffset = 0.6
                },
            };
        }

        public static MoonBuildingDefinition[] CreateDefaultMoonBuildings()
        {
            return new[]
            {
                new MoonBuildingDefinition("ice_mine", "Ice Mine", "Launches cost 10% less", "Shackleton crater, south pole", -89.5, 0,
                    UpgradeEffect.LaunchCostMultiplier, 1e6, 3, 5, 0.10),
                new MoonBuildingDefinition("solar_field", "Solar Field", "Satellites earn 10% more", "Sea of Tranquility", 0.7, 23.5,
                    UpgradeEffect.SatelliteIncome, 1.5e6, 3, 5, 0.10),
                new MoonBuildingDefinition("far_side_radar", "Far-side Radar", "Small debris hits satellites 15% less", "Daedalus crater, far side", -5.9, 179.4,
                    UpgradeEffect.HitReduction, 1.2e6, 3, 5, 0.15),
            };
        }

        public static UpgradeDefinition[] CreateDefaultUpgrades()
        {
            return new[]
            {
                // Launch
                new UpgradeDefinition("launch_cost", "Bulk Contracts", "Launches cost 10% less per level.",
                    UpgradeCategory.Launch, UpgradeEffect.LaunchCostMultiplier, 60, 3, 5, 0.10),
                new UpgradeDefinition("launch_cooldown", "Pad Turnaround", "Launches 15% sooner per level, by hand and with the Auto-Launcher.",
                    UpgradeCategory.Launch, UpgradeEffect.LaunchCooldownMultiplier, 40, 2.5, 4, 0.15),
                new UpgradeDefinition("reusable_boosters", "Clean Separation", "20% fewer fairings and small pieces left by a launch, per level. Boosters and upper stages need the launch add-ons.",
                    UpgradeCategory.Launch, UpgradeEffect.LaunchDebrisReduction, 90, 2, 4, 0.20),
                new UpgradeDefinition("auto_launcher", "Auto-Launcher", "Launches by itself to a band you choose. Extra levels: 20% sooner.",
                    UpgradeCategory.Launch, UpgradeEffect.AutoLauncher, 250, 3, 5, 0.20),
                new UpgradeDefinition("heavy_lift", "Traffic Control", "Crowding fees are 5% lower per level.",
                    UpgradeCategory.Launch, UpgradeEffect.CrowdingFee, 60000, 2.2, 15, 0.05),

                // Satellites
                // Absorbed the retired "solar_arrays" line (GameState.Normalize converts old saves).
                new UpgradeDefinition("sat_lifespan", "Long-Life Buses", "Satellite lifespan +50% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.SatelliteLifespan, 100, 2.6, 6, 0.5),
                new UpgradeDefinition("sat_income", "Better Transponders", "Satellite income +25% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.SatelliteIncome, 80, 2.5, 5, 0.25),
                new UpgradeDefinition("global_network", "Global Network", "Satellite income +7% per level for each band you have satellites in.",
                    UpgradeCategory.Satellites, UpgradeEffect.NetworkIncome, 40000, 1.7, 25, 0.07),
                new UpgradeDefinition("ore_refinery", "Orbital Refinery", "Asteroid ore is worth +15% per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.AsteroidIncome, 5000, 2.2, 12, 0.15),
                new UpgradeDefinition("sat_deorbit", "Onboard Deorbit", "25% of expired satellites per level deorbit themselves. The rest unfold a sail and fall 5 times faster in LEO.",
                    UpgradeCategory.Satellites, UpgradeEffect.DeorbitChance, 110, 2, 4, 0.25),
                new UpgradeDefinition("formation_flying", "Compact Buses", "Smaller satellites: 10% fewer debris hits per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.SatelliteSize, 220, 2.3, 4, 0.10),
                new UpgradeDefinition("avoidance", "Collision Avoidance", "Satellites dodge by themselves: 2 large objects a minute and 20% of small debris hits per level.",
                    UpgradeCategory.Satellites, UpgradeEffect.DodgeChance, 180, 2, 4, 0.20),

                // Cleanup
                new UpgradeDefinition("catalog", "Debris Catalog", "You fire +100% faster per level while sweeping.",
                    UpgradeCategory.Cleanup, UpgradeEffect.ManualCleanPower, 80, 4, 4, 1.0),
                new UpgradeDefinition("gunnery", "Fire Control", "Guns hit more often: +7% per level, from 50% to 85% at best. For your own guns and Hunter Ships.",
                    UpgradeCategory.Cleanup, UpgradeEffect.GunAccuracy, 120, 2.5, 5, 0.07),
                // "nets" and "sweepers" were Capture Nets and Sweeper Drones, which worked in every band by themselves; the
                // drones absorbed the retired "tugs" line (GameState.Normalize converts old saves).
                new UpgradeDefinition("nets", "Hunter Ships", "Unlocks Hunter Ships to launch: their gun destroys large debris, when it hits. More levels: 30% faster, 15% more range.",
                    UpgradeCategory.Cleanup, UpgradeEffect.HunterShips, 200, 1.8, 6, 0.30),
                new UpgradeDefinition("sweepers", "Sweeper Ships", "Unlocks Sweeper Ships to launch: they collect their band's small debris. More levels: 30% faster.",
                    UpgradeCategory.Cleanup, UpgradeEffect.SweeperShips, 1000, 2, 6, 0.30),
                new UpgradeDefinition("lasers", "Laser Weapons", "Lasers replace your guns and those of Hunter Ships: 98% hit, 50% faster, and sweeping is free.",
                    UpgradeCategory.Cleanup, UpgradeEffect.LaserWeapons, 50000, 1, 1, 0.5).After("gunnery", 5),
                new UpgradeDefinition("laser", "Ground Laser", "A station on the ground. Removes up to 3 small debris/s per level from LEO as they pass over it.",
                    UpgradeCategory.Cleanup, UpgradeEffect.GroundLaser, 1000, 3.6, 4, 3.0).After("lasers", 1),
                new UpgradeDefinition("targeting", "Targeting Data", "Hunters, sweepers and the ground laser work 25% faster per level.",
                    UpgradeCategory.Cleanup, UpgradeEffect.CleanupEfficiency, 300, 2.3, 4, 0.25),
                new UpgradeDefinition("salvage", "Salvage Contracts", "Cleanup refunds 25% of its cost per level, and every large object it clears pays a bounty (more in hot bands).",
                    UpgradeCategory.Cleanup, UpgradeEffect.Salvage, 250, 2.5, 3, 0.25),
            };
        }
    }
}
