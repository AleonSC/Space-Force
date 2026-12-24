using System;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>What the auto-launcher is doing. The last three are why it waits.</summary>
    public enum AutoLaunchStatus
    {
        Locked, Off, Counting, Ready,
        /// <summary>It cannot pay for the launch.</summary>
        NeedsMoney,
        /// <summary>So many satellites are up there that another launch would hardly earn its price back.</summary>
        BandFull,
        /// <summary>The launch would pay, but debris takes too much of what it would earn.</summary>
        TooMuchDebris
    }

    /// <summary>
    /// Pure game logic. Advances a <see cref="GameState"/> in fixed ticks and executes player commands. No
    /// UnityEngine calls, so it runs in EditMode tests, the balance simulator and offline catch-up exactly as in play.
    ///
    /// The world is physical (see SimulationService.World.cs): every tracked object (satellite, stage, fairing,
    /// fragment, rocket in flight) moves on a Keplerian orbit with J2 precession and atmospheric drag, and
    /// collides with other tracked objects it actually meets (conjunction screening). Small debris is too
    /// numerous to track: each shell keeps counts per inclination family and its collisions come from the
    /// kinetic-gas flux (density x cross-section x relative speed). Breakups follow the NASA Standard Breakup
    /// Model. The economy (this file) reads that world. Views read state and <see cref="Events"/>; they never write.
    /// </summary>
    public sealed partial class SimulationService
    {
        /// <summary>The auto-launcher reports debris as the reason it waits when debris takes at least this share of what a
        /// launch could earn; below it, the band is simply full.</summary>
        private const double DebrisToll = 0.2;

        public GameConfig Config { get; }
        public GameState State { get; }
        public Modifiers Mods { get; } = new Modifiers();
        public SimEventBuffer Events { get; } = new SimEventBuffer(1024);

        /// <summary>Income per second from the last tick (after all multipliers).</summary>
        public double IncomePerSecond { get; private set; }
        public double SustainabilityMultiplier { get; private set; } = 1;

        public double TickInterval => Config.TickInterval;
        public int ShellCount => State.shells.Length;

        public SimulationService(GameConfig config, GameState state)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            State = state ?? throw new ArgumentNullException(nameof(state));
            _rand = NextDouble;
            State.Normalize(config);
            bool hadTools = State.version < 5; // tools instead of ships
            InitWorld();
            Mods.Recompute(config, state);
            for (int i = 0; i < config.upgrades.Length; i++) // older saves that already own cleanup tech
                if (config.upgrades[i].category == UpgradeCategory.Cleanup && state.upgrades[i].level > 0) state.cleanupRevealed = true;
            RefreshCounts();
            if (hadTools) { GrantShips(); RefreshCounts(); }
            RefreshDerived();
        }

        // ------------------------------------------------------------------ queries

        /// <summary>Satellites that earn money (ships are counted apart: <see cref="GetShipCount(int)"/>).</summary>
        public int GetSatelliteCount(int shell) => _satellites[shell];
        /// <summary>Satellites on their way to the shell (already paid for, counted in the crowding fee).</summary>
        public int GetInFlightCount(int shell) => _inFlight[shell];
        public int GetTrackedDebris(int shell) => _trackedDebris[shell];
        public double GetUntrackedDebris(int shell) => State.shells[shell].UntrackedTotal;
        /// <summary>All debris in a shell: untracked pieces plus tracked debris objects.</summary>
        public double GetDebris(int shell) => GetUntrackedDebris(shell) + _trackedDebris[shell];

        /// <summary>
        /// Expected hits per second on one operational satellite: flux from the untracked field plus the tracked
        /// debris (as a density), after dodges and the smaller target Compact Buses make.
        /// </summary>
        public double GetSatelliteHitRate(int shell)
        {
            double sigma = CrossSection(Config.satelliteRadius) * Mods.sizeMultiplier;
            double rate = 0;
            for (int f = 0; f < _familyCount; f++) rate += FluxPerArea(shell, f) * sigma;
            rate /= _familyCount;
            double trackedSigma = CrossSection(Config.satelliteRadius + Config.fragmentRadius) * Mods.sizeMultiplier;
            rate += _trackedDebris[shell] * trackedSigma * ShellSpeed(shell) * _meanRelSpeed[shell] / Config.shells[shell].DebrisVolume;
            return rate * (1 - Mods.AvoidChance);
        }

        /// <summary>Risk shown to the player: the chance a satellite is destroyed by debris before its end of life.</summary>
        public double GetRisk(int shell)
        {
            double life = Config.shells[shell].satelliteLifespan * Mods.lifespanMultiplier;
            return 1 - Math.Exp(-GetSatelliteHitRate(shell) * life);
        }

        /// <summary>
        /// Risk for a satellite launched now with loadout <paramref name="mods"/> (a Shield stops part of the hits, and
        /// the modules change how long it is exposed); <see cref="GetRisk"/> is the figure without modules.
        /// </summary>
        public double GetNewSatelliteRisk(int shell, int mods)
        {
            double rate = GetSatelliteHitRate(shell);
            if (LaunchMods.Has(mods, LaunchMod.Shield)) rate *= 1 - Config.shieldSatelliteSaveChance;
            return 1 - Math.Exp(-rate * GetSatelliteLifespan(shell, mods) / GetDrain(mods));
        }

        /// <summary>
        /// Orbital health of a shell for the economy: the chance a satellite survives the shell's base lifespan.
        /// Unlike <see cref="GetRisk"/> it ignores lifespan upgrades, so a longer-lived bus does not count as a
        /// dirtier orbit (only the debris, the dodges and the bus cross-section move it).
        /// </summary>
        public double GetHealth(int shell) => Math.Exp(-GetSatelliteHitRate(shell) * Config.shells[shell].satelliteLifespan);

        /// <summary>
        /// Kessler pressure: how close the band is to runaway. Debris-on-debris growth divided by what runaway has
        /// to beat (drag + paid cleanup + the doubling-time margin), faded in below the minimum debris for runaway.
        /// 1 = the runaway line; it can read above 1 in runaway.
        /// </summary>
        public double GetPressure(int shell)
        {
            double n = GetUntrackedDebris(shell);
            if (n <= 0) return 0;
            double total = GetDebris(shell);
            double growth = DebrisCollisionRate(shell) * (Config.fragmentsPerDebrisHit - 2);
            double threshold = DragRemovalRate(shell) * n + GetEffectiveCleanupRate(shell) + total * Ln2 / Config.runawayDoublingTime;
            double p = threshold > 0 ? growth / threshold : 0;
            if (total < Config.runawayMinimumDebris) p *= total / Config.runawayMinimumDebris;
            return p;
        }

        /// <summary>
        /// Hot-band premium: crowded bands are where the customers are, so their satellites pay more. Rises with the
        /// satellite risk shown on the band's bar, from <see cref="GameConfig.hotRiskStart"/> to the full
        /// <see cref="GameConfig.hotBandPremium"/> at <see cref="GameConfig.hotRiskFull"/>, and is gone the moment
        /// the band tips into runaway. The catch: the same risk destroys satellites and drags down sustainability.
        /// </summary>
        public double GetHotPremium(int shell)
        {
            if (State.shells[shell].runaway) return 0;
            double t = (GetRisk(shell) - Config.hotRiskStart) / Math.Max(1e-6, Config.hotRiskFull - Config.hotRiskStart);
            return Config.hotBandPremium * Math.Max(0, Math.Min(1, t));
        }

        /// <summary>Near misses per minute expected across the band's satellites right now (display only).</summary>
        public double GetCloseCallsPerMinute(int shell) => _closeCallRate[shell] * 60;

        /// <summary>Satellites per minute the band should lose to small debris as things are, after shields and dodges.
        /// These hits cannot be seen coming; large objects are left out (see <see cref="Warnings"/>).</summary>
        public double GetSmallDebrisLossesPerMinute(int shell) => _smallLossRate[shell] * 60;

        /// <summary>Satellites one launch with loadout <paramref name="mods"/> puts in orbit.</summary>
        public int SatellitesPerLaunch(int mods) =>
            LaunchMods.Has(mods, LaunchMod.Rideshare) ? Math.Max(1, Config.rideshareSatellites) : 1;

        /// <summary>Lifespan of a satellite launched with <paramref name="mods"/> at the normal drain rate (rideshare
        /// smallsats are shorter-lived). Divide by <see cref="GetDrain(int)"/> for the time it really lasts.</summary>
        public double GetSatelliteLifespan(int shell, int mods) =>
            Config.shells[shell].satelliteLifespan * Mods.lifespanMultiplier *
            (LaunchMods.Has(mods, LaunchMod.Rideshare) ? Config.rideshareLifespan : 1);

        /// <summary>Bounty Salvage Contracts pay for one tracked object pulled down in <paramref name="shell"/> now.</summary>
        public double GetSalvageBounty(int shell) =>
            Mods.salvageLevel * Config.salvageBountyFactor * Config.shells[shell].launchCost * (1 + Math.Min(1, GetPressure(shell)));

        private const double Ln2 = 0.6931471805599453;

        /// <summary>Collisions per second between untracked pieces in the shell.</summary>
        public double GetCollisionRate(int shell) => DebrisCollisionRate(shell);

        /// <summary>Delta-v (velocity units) to reach a shell in an inclination family from the launch site.</summary>
        public double GetLaunchDeltaV(int shell, int family) =>
            OrbitMath.LaunchDeltaV(Config.parkingRadius, Config.shells[shell].ringRadius, Config.LaunchInclination(family),
                Config.LaunchLatitude, Config.ascentLosses, _k, Config.IsEquatorial(shell, family) ? Config.LaunchInclination(family) : 0);

        /// <summary>Rocket-equation cost factor of a plane relative to the cheapest one.</summary>
        public double GetFamilyCostFactor(int shell, int family)
        {
            double best = double.MaxValue;
            for (int f = 0; f < _familyCount; f++) best = Math.Min(best, GetLaunchDeltaV(shell, f));
            return Math.Exp((GetLaunchDeltaV(shell, family) - best) / Config.exhaustVelocity);
        }

        public double GetLaunchCost(int shell) => GetLaunchCost(shell, State.selectedFamily);

        public double GetLaunchCost(int shell, int family) => GetLaunchCost(shell, family, State.launchMods);

        /// <summary>Launch cost with loadout <paramref name="mods"/> (what the add-on buttons compare): the rocket and the
        /// crowding fee.</summary>
        public double GetLaunchCost(int shell, int family, int mods) =>
            GetRocketPrice(shell, family, mods) * (1 + GetCrowdingFee(shell));

        public double GetRocketPrice(int shell) => GetRocketPrice(shell, State.selectedFamily, State.launchMods);

        /// <summary>The rocket's share of the launch cost. It does not depend on what is in orbit.</summary>
        public double GetRocketPrice(int shell, int family, int mods) =>
            Config.shells[shell].launchCost * Mods.launchCostMultiplier * GetFamilyCostFactor(shell, family) * (1 + GetLaunchModCostFraction(mods));

        /// <summary>
        /// Crowding fee of a launch, as a fraction of the rocket's price. It climbs with everything in the band, dead or
        /// alive, so wreckage keeps launches expensive until it is cleaned up or falls down.
        /// </summary>
        public double GetCrowdingFee(int shell) => CrowdingFee(shell, GetCrowd(shell));

        private double CrowdingFee(int shell, double crowd) =>
            Math.Pow(crowd / Config.shells[shell].crowdingScale, Config.crowdingPower) * Mods.crowdingFeeMultiplier;

        /// <summary>What a launch would cost if there were no debris in the band, only its satellites and ships.</summary>
        public double GetCleanLaunchCost(int shell) => GetRocketPrice(shell) * (1 + CrowdingFee(shell, GetTraffic(shell)));

        /// <summary>Satellites and ships, working or on their way.</summary>
        public int GetTraffic(int shell) => _satellites[shell] + _inFlight[shell] + GetShipCount(shell) + _shipsInFlight[shell];

        /// <summary>What the crowding fee counts: satellites, ships, those on their way, large debris, and small debris at a
        /// fraction each. A satellite lost to debris leaves about as much as it was, so losses do not make launches cheaper.</summary>
        public double GetCrowd(int shell) => GetTraffic(shell) + _capturable[shell] + GetUntrackedDebris(shell) / Config.crowdingSmallDebris;

        /// <summary>Large debris in the shell that is not already falling into the atmosphere.</summary>
        public int GetLargeDebris(int shell) => _capturable[shell];

        /// <summary>Extra launch cost of one mod, as a fraction of the base cost. The Deorbit Kit is free once Onboard
        /// Deorbit makes every satellite deorbit itself: it would add nothing.</summary>
        public double GetLaunchModCost(LaunchMod mod) =>
            mod == LaunchMod.DeorbitKit && Mods.deorbitChance >= 1 ? 0 : Config.LaunchModCost(mod);

        /// <summary>Extra launch cost from the loadout, as a fraction of the base cost.</summary>
        public double GetLaunchModCostFraction() => GetLaunchModCostFraction(State.launchMods);

        public double GetLaunchModCostFraction(int mods)
        {
            double extra = 0;
            for (int i = 0; i < LaunchMods.Count; i++)
            {
                var mod = LaunchMods.At(i);
                if (!LaunchMods.Has(mods, mod)) continue;
                // Every satellite on board needs its own module.
                extra += GetLaunchModCost(mod) * (LaunchMods.IsModule(mod) ? SatellitesPerLaunch(mods) * ModuleSize(mods) : 1);
            }
            return extra;
        }

        public bool HasLaunchMod(LaunchMod mod) => LaunchMods.Has(State.launchMods, mod);

        /// <summary>Fits or removes a mod from the launch loadout (applies to manual and auto launches).</summary>
        public void ToggleLaunchMod(LaunchMod mod) => State.launchMods ^= (int)mod;

        /// <summary>
        /// Debris a launch leaves: small untracked pieces plus the tracked hardware it sheds (first stage unless
        /// it flies home, two fairing halves, the upper stage unless it is disposed of).
        /// </summary>
        public double GetLaunchDebris(int shell) => GetLaunchDebris(shell, State.launchMods);

        /// <summary>Chance each fairing half is left in orbit (Clean Separation catches the rest).</summary>
        private double FairingKeepChance => Math.Min(1, Mods.launchDebrisMultiplier);

        /// <summary>Expected debris of a launch with loadout <paramref name="mods"/> (fairings may be caught: Clean Separation).</summary>
        public double GetLaunchDebris(int shell, int mods)
        {
            double tracked = 2 * FairingKeepChance;
            if (!LaunchMods.Has(mods, LaunchMod.ReusableBooster)) tracked++;
            if (!LaunchMods.Has(mods, LaunchMod.StageDisposal)) tracked++;
            double small = Config.shells[shell].launchDebris * Mods.launchDebrisMultiplier;
            if (LaunchMods.Has(mods, LaunchMod.Rideshare)) small += Config.rideshareDebris;
            return small + tracked;
        }

        /// <summary>
        /// Estimated chance the next launch is destroyed on the way: flux exposure of the rocket through the
        /// parking region and the target shell during the transfer, after shielding.
        /// </summary>
        public double GetLaunchFailureChance(int shell)
        {
            int f = State.selectedFamily;
            double rp = Config.parkingRadius, ra = Config.shells[shell].ringRadius;
            var transfer = new OrbitalElements { a = 0.5 * (rp + ra), e = (ra - rp) / (ra + rp) };
            transfer.UpdateRates(_k);
            double exposure = 0;
            for (int s = 0; s <= shell; s++) // time spent among each band's debris on the way up
                exposure += FluxPerArea(s, f) * (OrbitMath.TimeFromApoapsis(transfer, Config.shells[s].DebrisInner) -
                                                 OrbitMath.TimeFromApoapsis(transfer, Config.shells[s].DebrisOuter));
            double p = 1 - Math.Exp(-exposure * CrossSection(Config.stageRadius));
            if (HasLaunchMod(LaunchMod.Shield)) p *= 1 - Config.shieldSatelliteSaveChance;
            return p;
        }

        public double GetLaunchCooldownDuration() => Config.baseLaunchCooldown * Mods.launchCooldownMultiplier;

        /// <summary>Income of a shell's satellites before the sustainability multiplier, hot-band premium included.</summary>
        public double GetShellIncome(int shell) => _incomeWeight[shell] * BaseSatelliteIncome(shell);

        /// <summary>Income multiplier from upgrades now: Global Network pays for every band with satellites in it.</summary>
        public double IncomeMultiplier => Mods.incomeMultiplier * (1 + Mods.networkIncomePerBand * CoveredBands);

        /// <summary>Bands with at least one working satellite.</summary>
        public int CoveredBands
        {
            get
            {
                int n = 0;
                for (int s = 0; s < _satellites.Length; s++) if (_satellites[s] > 0) n++;
                return n;
            }
        }

        private double BaseSatelliteIncome(int shell) =>
            Config.shells[shell].incomePerSatellite * IncomeMultiplier * (1 + GetHotPremium(shell));

        /// <summary>What a satellite earns relative to a plain one in the band's basic plane: its plane and its modules.</summary>
        public double GetIncomeFactor(int shell, int family, int mods)
        {
            double f = Config.shells[shell].PlaneIncome(family);
            if (LaunchMods.Has(mods, LaunchMod.SolarPanels)) f *= 1 + Config.solarPanelsIncome;
            if (LaunchMods.Has(mods, LaunchMod.IonDrive)) f *= 1 + Config.ionDriveIncome;
            return f;
        }

        /// <summary>Income per second of one satellite, before the sustainability multiplier. Ships earn nothing.</summary>
        public double GetSatelliteIncome(SpaceObject sat) => sat.IsShip ? 0 : BaseSatelliteIncome(sat.shell) * GetIncomeFactor(sat.shell, sat.family, sat.mods);

        /// <summary>What a launch with the current plane and loadout can expect to earn over its life, given the debris in
        /// the band now.</summary>
        public double GetExpectedEarnings(int shell)
        {
            int mods = State.launchMods;
            double seconds = ExpectedSeconds(shell, GetSatelliteHitRate(shell));
            return SatellitesPerLaunch(mods) * BaseSatelliteIncome(shell) * GetIncomeFactor(shell, State.selectedFamily, mods) *
                   SustainabilityMultiplier * seconds * (1 - GetLaunchFailureChance(shell));
        }

        /// <summary>How long a satellite with the current loadout can expect to last at a given rate of debris hits.</summary>
        private double ExpectedSeconds(int shell, double hits)
        {
            int mods = State.launchMods;
            if (LaunchMods.Has(mods, LaunchMod.Shield)) hits *= 1 - Config.shieldSatelliteSaveChance;
            double life = GetSatelliteLifespan(shell, mods) / GetDrain(mods);
            return hits * life > 1e-6 ? (1 - Math.Exp(-hits * life)) / hits : life;
        }

        /// <summary>The same launch's earnings if there were no debris anywhere.</summary>
        public double GetCleanEarnings(int shell)
        {
            int mods = State.launchMods;
            return SatellitesPerLaunch(mods) * Config.shells[shell].incomePerSatellite * IncomeMultiplier *
                   GetIncomeFactor(shell, State.selectedFamily, mods) * ExpectedSeconds(shell, 0);
        }

        /// <summary>False when a launch would hardly earn its price back (the crowding fee is too high): the
        /// auto-launcher saves the money.</summary>
        public bool IsLaunchWorthIt(int shell) => GetExpectedEarnings(shell) > GetLaunchCost(shell) * Config.autoLaunchMinReturn;

        public double GetUpgradeCost(int index) => Config.upgrades[index].CostForLevel(State.upgrades[index].level);

        public bool IsUpgradeMaxed(int index) => State.upgrades[index].level >= Config.upgrades[index].maxLevel;

        /// <summary>False until the upgrade it builds on is far enough. What a save already owns stays unlocked.</summary>
        public bool IsUpgradeUnlocked(int index)
        {
            var def = Config.upgrades[index];
            if (string.IsNullOrEmpty(def.requires) || State.upgrades[index].level > 0) return true;
            int needed = Config.FindUpgradeIndex(def.requires);
            return needed < 0 || State.upgrades[needed].level >= def.requiredLevel;
        }

        public bool CanAffordUpgrade(int index) => !IsUpgradeMaxed(index) && IsUpgradeUnlocked(index) && State.money >= GetUpgradeCost(index);

        public bool CanLaunch(int shell) => State.launchCooldown <= 0 && State.money >= GetLaunchCost(shell);

        public bool CanClean(int shell) =>
            ValidShell(shell) && State.cleanCooldown <= 0 && GetDebris(shell) >= 1 && State.money >= GetCleanCost(shell);

        /// <summary>Money spent on ammunition per manual Clean of <paramref name="shell"/> (after the Salvage Contracts refund).
        /// Lasers need none.</summary>
        public double GetCleanCost(int shell) => HasLasers ? 0 : Config.shells[shell].cleanCost * (1 - Mods.salvageRefund);

        /// <summary>Small debris per second that Sweeper Ships and the Ground Laser remove in <paramref name="shell"/> now (no
        /// more than there is).</summary>
        public double GetEffectiveCleanupRate(int shell) =>
            Math.Min(_sweepers[shell] * GetSweeperRate() + (shell == LaserBand ? GetLaserRate() : 0), GetUntrackedDebris(shell));

        /// <summary>Money per second automatic cleanup is costing in <paramref name="shell"/> right now (ships run for free).</summary>
        public double GetAutoCleanSpendRate(int shell) => shell == LaserBand ? GetLaserRate() * GetLaserCostPerPiece() : 0;

        /// <summary>The Ground Laser has debris to shoot at in <paramref name="shell"/>, but no money.</summary>
        public bool IsCleanupUnpaid(int shell) => shell == LaserBand && GetLaserRate() <= 0 && PotentialLaserRate() > 0 && GetUntrackedDebris(shell) >= 1;

        /// <summary>Small debris one Clean destroys: the rounds that hit.</summary>
        public double GetManualCleanAmount() => Config.manualCleanAmount * Mods.manualCleanMultiplier * HitChance;

        /// <summary>Small debris per second a held Clean sweeps (same throughput as one Clean per cooldown).</summary>
        public double GetSweepRate() => GetManualCleanAmount() / Config.manualCleanCooldown;

        /// <summary>Money per second a held Clean costs in <paramref name="shell"/> while there is debris to sweep.</summary>
        public double GetSweepCostRate(int shell) => GetCleanCost(shell) / Config.manualCleanCooldown;

        public bool CanSweep(int shell) => ValidShell(shell) && GetDebris(shell) >= 1 && (HasLasers || State.money > 0);

        /// <summary>Cleanup upgrades stay hidden until debris has become a problem once.</summary>
        public bool IsUpgradeRevealed(int index) =>
            State.cleanupRevealed || Config.upgrades[index].category != UpgradeCategory.Cleanup;

        // ------------------------------------------------------------------ commands

        /// <summary>Manual launch into <paramref name="shell"/> (selected plane and loadout).</summary>
        public bool Launch(int shell, Payload payload = Payload.Satellite)
        {
            if (!ValidShell(shell) || !CanLaunch(shell, payload)) return false;
            DoLaunch(shell, SimEventType.Launch, State.selectedFamily, payload);
            State.launchCooldown = GetLaunchCooldownDuration();
            return true;
        }

        public bool BuyUpgrade(int index)
        {
            if (index < 0 || index >= Config.upgrades.Length || !CanAffordUpgrade(index)) return false;
            State.money -= GetUpgradeCost(index);
            State.upgrades[index].level++;
            bool wasAuto = Mods.autoLauncherUnlocked;
            Mods.Recompute(Config, State);
            if (!wasAuto && Mods.autoLauncherUnlocked)
            {
                State.autoLaunchTimer = Mods.autoLaunchInterval;
                State.autoLaunchShell = State.selectedShell;
            }
            Push(SimEventType.UpgradeBought, -1, index, State.upgrades[index].level);
            return true;
        }

        /// <summary>
        /// Manual clean: costs <see cref="GetCleanCost"/>, fires a burst at the small debris of a shell and one shot at a tracked
        /// debris object, then goes on cooldown.
        /// </summary>
        public bool Clean(int shell)
        {
            if (!ValidShell(shell) || !CanClean(shell)) return false;
            State.money -= GetCleanCost(shell);
            double removed = RemoveUntracked(shell, GetManualCleanAmount());
            if (ShootLargeDebris(shell)) removed += 1;
            State.cleanCooldown = Config.manualCleanCooldown;
            Push(SimEventType.ManualClean, shell, removed, Config.manualCleanCooldown * GetSweepRounds() * (1 - HitChance));
            return true;
        }

        /// <summary>Starts or stops sweeping the selected shell (hold Clean). Applied in the ticks that follow.</summary>
        public void SetSweeping(bool on) => State.sweeping = on;

        public void SelectShell(int shell)
        {
            if (ValidShell(shell)) State.selectedShell = shell;
        }

        /// <summary>Picks what the player launches next. False if it is not unlocked yet.</summary>
        public bool SelectPayload(Payload payload)
        {
            if (!IsUnlocked(payload)) return false;
            State.selectedPayload = payload;
            return true;
        }

        /// <summary>Switches the auto-launcher on or off (it keeps its countdown while off).</summary>
        public void SetAutoLaunch(bool on) => State.autoLaunchPaused = !on;

        public bool AutoLaunchActive => Mods.autoLauncherUnlocked && !State.autoLaunchPaused;

        /// <summary>Aims the auto-launcher. It has its own target, so looking at or sweeping another band does not move it.</summary>
        public void SetAutoLaunchShell(int shell)
        {
            if (ValidShell(shell)) State.autoLaunchShell = shell;
        }

        /// <summary>What the auto-launcher is doing, and if it waits, why.</summary>
        public AutoLaunchStatus GetAutoLaunchStatus()
        {
            if (!Mods.autoLauncherUnlocked) return AutoLaunchStatus.Locked;
            if (State.autoLaunchPaused) return AutoLaunchStatus.Off;
            if (State.autoLaunchTimer > 0) return AutoLaunchStatus.Counting;
            int shell = State.autoLaunchShell;
            double cost = GetLaunchCost(shell);
            if (!IsLaunchWorthIt(shell))
            {
                // Debris costs twice over: satellites earn less, and the crowding fee is higher.
                double clean = GetCleanEarnings(shell) / GetCleanLaunchCost(shell);
                bool debris = clean > Config.autoLaunchMinReturn && GetExpectedEarnings(shell) / cost < clean * (1 - DebrisToll);
                return debris ? AutoLaunchStatus.TooMuchDebris : AutoLaunchStatus.BandFull;
            }
            return State.money >= cost ? AutoLaunchStatus.Ready : AutoLaunchStatus.NeedsMoney;
        }

        /// <summary>The band to sweep first to make launches into a band pay again. Debris anywhere lowers all income;
        /// debris in the band itself also shortens the satellite's life and raises the crowding fee, but can earn the
        /// hot-band premium.</summary>
        public int GetBandToSweep(int target)
        {
            int n = State.shells.Length, best = target;
            double total = 0, bestValue = 0;
            for (int s = 0; s < n; s++) total += GetHealth(s);
            double cleanPay = Config.shells[target].incomePerSatellite * IncomeMultiplier * ExpectedSeconds(target, 0);
            double pay = BaseSatelliteIncome(target) * ExpectedSeconds(target, GetSatelliteHitRate(target));
            cleanPay /= GetCleanLaunchCost(target);
            pay /= GetLaunchCost(target);
            for (int s = 0; s < n; s++)
            {
                double value = SustainabilityFor((total - GetHealth(s) + 1) / n) * (s == target ? cleanPay : pay);
                if (value > bestValue) { bestValue = value; best = s; }
            }
            return best;
        }

        public void SelectFamily(int family)
        {
            if (family >= 0 && family < _familyCount) State.selectedFamily = family;
        }

        // ------------------------------------------------------------------ time

        /// <summary>Advances the simulation by exactly one fixed tick (full physics, conjunctions included).</summary>
        public void Tick() => Step(TickInterval, true);

        /// <summary>Runs whole ticks covering <paramref name="seconds"/>. Returns ticks run.</summary>
        public int Advance(double seconds)
        {
            int ticks = (int)Math.Floor(seconds / TickInterval + 1e-9);
            for (int i = 0; i < ticks; i++) Tick();
            return ticks;
        }

        /// <summary>
        /// Offline catch-up: simulates elapsed time (capped by config) in coarse one-second steps with per-event
        /// output suppressed. Tracked-tracked conjunctions are skipped (too fine-grained for coarse steps); the
        /// debris flux still applies. Emits one OfflineProgress event (value = seconds, value2 = money earned).
        /// </summary>
        public double SimulateOffline(double elapsedSeconds)
        {
            double seconds = Math.Max(0, Math.Min(elapsedSeconds, Config.offlineCapSeconds));
            if (seconds < TickInterval) return 0;
            double before = State.totalEarned;
            bool wasEnabled = Events.Enabled;
            Events.Enabled = false;
            try
            {
                const double Coarse = 1.0;
                double left = seconds;
                while (left >= Coarse) { Step(Coarse, false); left -= Coarse; }
                while (left >= TickInterval - 1e-9) { Step(TickInterval, false); left -= TickInterval; }
            }
            finally { Events.Enabled = wasEnabled; }
            Push(SimEventType.OfflineProgress, -1, seconds, State.totalEarned - before);
            return seconds;
        }

        private void Step(double dt, bool conjunctions)
        {
            State.simTime += dt;
            if (State.launchCooldown > 0) State.launchCooldown = Math.Max(0, State.launchCooldown - dt);
            if (State.cleanCooldown > 0) State.cleanCooldown = Math.Max(0, State.cleanCooldown - dt);

            TickSweep(dt);
            TickAutoLauncher(dt);
            StepWorld(dt, conjunctions);

            RefreshDerived();
            CheckCleanupReveal();
            CheckMoonOpen();
            double earned = IncomePerSecond * dt;
            State.money += earned;
            State.totalEarned += earned;
        }

        // ------------------------------------------------------------------ internals

        private double _sweptPending, _missedPending, _sweepEventTimer;

        /// <summary>
        /// Held Clean: the guns sweep small debris from the selected shell and, every cooldown's worth of sweeping, take
        /// one shot at a tracked object. Paid per second as far as the money goes; free when there is nothing to sweep.
        /// </summary>
        private void TickSweep(double dt)
        {
            int s = State.selectedShell;
            if (!State.sweeping || !CanSweep(s))
            {
                FlushSweepEvent(s);
                return;
            }
            double cost = GetSweepCostRate(s) * dt;
            double frac = cost > 0 ? Math.Min(1, State.money / cost) : 1;
            State.money -= cost * frac;
            double removed = RemoveUntracked(s, GetSweepRate() * dt * frac);
            State.sweepProgress += dt * frac / Config.manualCleanCooldown;
            if (State.sweepProgress >= 1)
            {
                State.sweepProgress -= 1;
                if (ShootLargeDebris(s)) removed += 1;
            }
            _sweptPending += removed;
            _missedPending += GetSweepRounds() * (1 - HitChance) * dt * frac;
            _sweepEventTimer += dt;
            if (_sweepEventTimer >= 0.5) FlushSweepEvent(s);
        }

        private void FlushSweepEvent(int shell)
        {
            if (_sweptPending > 0 && ValidShell(shell)) Push(SimEventType.ManualClean, shell, _sweptPending, _missedPending);
            _sweptPending = _missedPending = 0;
            _sweepEventTimer = 0;
        }

        /// <summary>Unlocks the Cleanup upgrades the first time a populated shell gets risky or loses a satellite.</summary>
        private void CheckCleanupReveal()
        {
            if (State.cleanupRevealed) return;
            for (int s = 0; s < State.shells.Length; s++)
            {
                double risk = GetRisk(s);
                if (State.shells[s].satellitesLost > 0 || _satellites[s] > 0 && risk >= Config.cleanupRevealRisk)
                {
                    State.cleanupRevealed = true;
                    Push(SimEventType.CleanupRevealed, s, risk);
                    return;
                }
            }
        }

        private void TickAutoLauncher(double dt)
        {
            if (!Mods.autoLauncherUnlocked || State.autoLaunchPaused) return;
            State.autoLaunchTimer -= dt;
            if (State.autoLaunchTimer > 0) return;
            // The auto-launcher has its own pad (ignores the manual cooldown). If a launch is unaffordable, or would
            // hardly pay, it tries again next tick.
            if (!ReplaceShip())
            {
                if (GetAutoLaunchStatus() != AutoLaunchStatus.Ready) return;
                DoLaunch(State.autoLaunchShell, SimEventType.AutoLaunch, State.selectedFamily, Payload.Satellite);
            }
            State.autoLaunchTimer = Mods.autoLaunchInterval;
        }

        private double SustainabilityFor(double averageHealth) =>
            Math.Max(Config.sustainabilityMinimum, Math.Pow(averageHealth, Config.sustainabilityExponent));

        private void RefreshDerived()
        {
            // Plain average over every shell, on purpose: a ruined shell keeps costing income even after the
            // player moves on to cleaner ones. (Weighting by income share let a dirty strategy abandon LEO for free.)
            double healthSum = 0, income = 0;
            for (int i = 0; i < State.shells.Length; i++)
            {
                healthSum += GetHealth(i);
                income += GetShellIncome(i);
            }
            double avgHealth = State.shells.Length > 0 ? healthSum / State.shells.Length : 1;
            SustainabilityMultiplier = SustainabilityFor(avgHealth);
            IncomePerSecond = income * SustainabilityMultiplier;
        }

        private bool ValidShell(int shell) => shell >= 0 && shell < State.shells.Length;

        /// <summary>Xorshift32 on the serialized state: deterministic, allocation-free.</summary>
        private double NextDouble()
        {
            uint x = State.rngState;
            x ^= x << 13;
            x ^= x >> 17;
            x ^= x << 5;
            State.rngState = x;
            return x / 4294967296.0;
        }

        private void Push(SimEventType type, int shell, double value, double value2 = 0, int flags = 0,
            int id = 0, int id2 = 0, Vec3d pos = default, Payload payload = Payload.Satellite)
        {
            if (!Events.Enabled) return;
            Events.Push(new SimEvent
            {
                type = type, shell = shell, time = State.simTime, value = value, value2 = value2, flags = flags,
                id = id, id2 = id2, payload = payload, x = pos.x, y = pos.y, z = pos.z
            });
        }
    }
}
