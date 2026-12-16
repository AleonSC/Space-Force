using System;
using Orbital.Core;

namespace Orbital.Simulation
{
    /// <summary>
    /// Pure game logic. Advances a <see cref="GameState"/> in fixed ticks (GameConfig.ticksPerSecond)
    /// and executes player commands. No UnityEngine calls, so it runs in EditMode tests, the balance
    /// simulator and offline catch-up exactly as in play. Views read state and <see cref="Events"/>; they never write.
    /// </summary>
    public sealed class SimulationService
    {
        public GameConfig Config { get; }
        public GameState State { get; }
        public Modifiers Mods { get; } = new Modifiers();
        public SimEventBuffer Events { get; } = new SimEventBuffer(512);

        /// <summary>Income per second from the last tick (after all multipliers).</summary>
        public double IncomePerSecond { get; private set; }
        public double SustainabilityMultiplier { get; private set; } = 1;

        public double TickInterval => Config.TickInterval;
        public int ShellCount => State.shells.Length;

        public SimulationService(GameConfig config, GameState state)
        {
            Config = config ?? throw new ArgumentNullException(nameof(config));
            State = state ?? throw new ArgumentNullException(nameof(state));
            State.Normalize(config);
            Mods.Recompute(config, state);
            RefreshDerived();
        }

        // ------------------------------------------------------------------ queries

        /// <summary>Effective capacity of a shell including upgrades.</summary>
        public double GetCapacity(int shell) => Config.shells[shell].capacity * Mods.capacityMultiplier;

        /// <summary>Debris density: debris / effective capacity.</summary>
        public double GetDensity(int shell) => State.shells[shell].debris / GetCapacity(shell);

        /// <summary>Collision risk 0..1 = density^2 (clamped). This is the "risk %" shown to the player.</summary>
        public double GetRisk(int shell)
        {
            double d = GetDensity(shell);
            return Math.Min(1, d * d);
        }

        public double GetHealth(int shell) => 1 - GetRisk(shell);

        /// <summary>Expected collisions per second right now (before dodges): collisionRate * density^2, x runaway multiplier.</summary>
        public double GetCollisionRate(int shell)
        {
            double d = Math.Min(GetDensity(shell), Config.collisionDensityCap);
            double rate = Config.shells[shell].collisionRate * d * d;
            return State.shells[shell].runaway ? rate * Config.runawayCollisionMultiplier : rate;
        }

        public double GetLaunchCost(int shell)
        {
            var sc = Config.shells[shell];
            return sc.launchCost * Math.Pow(sc.launchCostGrowth, State.shells[shell].SatelliteCount) * Mods.launchCostMultiplier;
        }

        public double GetLaunchDebris(int shell) => Config.shells[shell].launchDebris * Mods.launchDebrisMultiplier;

        /// <summary>
        /// Chance that a launch into this shell is struck by debris during orbit insertion: scales with the shell's
        /// collision risk; tracked debris lets dodge-capable craft avoid some strikes.
        /// </summary>
        public double GetLaunchFailureChance(int shell)
        {
            double chance = Math.Min(Config.launchFailureMax, Config.launchFailureRiskScale * GetRisk(shell));
            return chance * (1 - Mods.dodgeChance * Mods.trackedFraction);
        }

        public double GetLaunchCooldownDuration() => Config.baseLaunchCooldown * Mods.launchCooldownMultiplier;

        public double GetShellIncome(int shell) =>
            State.shells[shell].SatelliteCount * Config.shells[shell].incomePerSatellite * Mods.incomeMultiplier;

        public double GetUpgradeCost(int index) => Config.upgrades[index].CostForLevel(State.upgrades[index].level);

        public bool IsUpgradeMaxed(int index) => State.upgrades[index].level >= Config.upgrades[index].maxLevel;

        public bool CanAffordUpgrade(int index) => !IsUpgradeMaxed(index) && State.money >= GetUpgradeCost(index);

        public bool CanLaunch(int shell) => State.launchCooldown <= 0 && State.money >= GetLaunchCost(shell);

        public bool CanClean(int shell) => State.cleanCooldown <= 0 && State.shells[shell].debris >= 1;

        public double GetManualCleanAmount() => Config.manualCleanAmount * Mods.manualCleanMultiplier;

        // ------------------------------------------------------------------ commands

        /// <summary>Manual launch into <paramref name="shell"/>. Fails on cooldown or insufficient money.</summary>
        public bool Launch(int shell)
        {
            if (!ValidShell(shell) || !CanLaunch(shell)) return false;
            DoLaunch(shell, SimEventType.Launch);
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
            if (!wasAuto && Mods.autoLauncherUnlocked) State.autoLaunchTimer = Mods.autoLaunchInterval;
            Push(SimEventType.UpgradeBought, -1, index, State.upgrades[index].level);
            return true;
        }

        /// <summary>Manual clean: removes a burst of debris from a shell, then goes on cooldown.</summary>
        public bool Clean(int shell)
        {
            if (!ValidShell(shell) || !CanClean(shell)) return false;
            var s = State.shells[shell];
            double removed = Math.Min(s.debris, GetManualCleanAmount());
            s.debris -= removed;
            State.cleanCooldown = Config.manualCleanCooldown;
            Push(SimEventType.ManualClean, shell, removed);
            return true;
        }

        public void SelectShell(int shell)
        {
            if (ValidShell(shell)) State.selectedShell = shell;
        }

        // ------------------------------------------------------------------ time

        /// <summary>Advances the simulation by exactly one fixed tick.</summary>
        public void Tick()
        {
            double dt = TickInterval;
            State.simTime += dt;
            if (State.launchCooldown > 0) State.launchCooldown = Math.Max(0, State.launchCooldown - dt);
            if (State.cleanCooldown > 0) State.cleanCooldown = Math.Max(0, State.cleanCooldown - dt);

            TickAutoLauncher(dt);

            for (int i = 0; i < State.shells.Length; i++)
                TickShell(i, dt);

            RefreshDerived();
            double earned = IncomePerSecond * dt;
            State.money += earned;
            State.totalEarned += earned;
        }

        /// <summary>Runs whole ticks covering <paramref name="seconds"/>. Returns ticks run.</summary>
        public int Advance(double seconds)
        {
            int ticks = (int)Math.Floor(seconds / TickInterval + 1e-9);
            for (int i = 0; i < ticks; i++) Tick();
            return ticks;
        }

        /// <summary>
        /// Offline catch-up: simulates elapsed time (capped by config) with per-event output suppressed,
        /// then emits one OfflineProgress event (value = seconds, value2 = money gained).
        /// </summary>
        public double SimulateOffline(double elapsedSeconds)
        {
            double seconds = Math.Max(0, Math.Min(elapsedSeconds, Config.offlineCapSeconds));
            if (seconds < TickInterval) return 0;
            double before = State.money;
            bool wasEnabled = Events.Enabled;
            Events.Enabled = false;
            try { Advance(seconds); }
            finally { Events.Enabled = wasEnabled; }
            Push(SimEventType.OfflineProgress, -1, seconds, State.money - before);
            return seconds;
        }

        // ------------------------------------------------------------------ internals

        private void TickAutoLauncher(double dt)
        {
            if (!Mods.autoLauncherUnlocked) return;
            State.autoLaunchTimer -= dt;
            if (State.autoLaunchTimer > 0) return;
            int shell = State.selectedShell;
            // The auto-launcher has its own pad (ignores the manual cooldown). If unaffordable it retries next tick.
            if (ValidShell(shell) && State.money >= GetLaunchCost(shell))
            {
                DoLaunch(shell, SimEventType.AutoLaunch);
                State.autoLaunchTimer = Mods.autoLaunchInterval;
            }
        }

        private void DoLaunch(int shell, SimEventType type)
        {
            var s = State.shells[shell];
            double failChance = GetLaunchFailureChance(shell);
            State.money -= GetLaunchCost(shell);
            s.debris += GetLaunchDebris(shell);
            s.totalLaunches++;
            // Roll only when there is a risk, so a clean orbit consumes no randomness.
            if (failChance > 0 && NextDouble() < failChance)
            {
                // Destroyed by debris on the way to orbit: no satellite, and the rocket + payload become debris.
                s.debris += Config.launchFailureDebris;
                s.launchFailures++;
                Push(type, shell, 1, 0.15 + 0.75 * NextDouble()); // value = failed, value2 = where in the transfer
                return;
            }
            s.satelliteExpiry.Add(State.simTime + Config.shells[shell].satelliteLifespan * Mods.lifespanMultiplier);
            Push(type, shell, 0);
        }

        private void TickShell(int index, double dt)
        {
            var cfg = Config.shells[index];
            var s = State.shells[index];

            // 1. Satellite end of life: deorbit cleanly (tech) or become debris.
            var sats = s.satelliteExpiry;
            while (sats.Count > 0 && sats[0] <= State.simTime)
            {
                sats.RemoveAt(0);
                if (Mods.deorbitChance > 0 && NextDouble() < Mods.deorbitChance)
                    Push(SimEventType.SatelliteDeorbited, index, 0);
                else
                {
                    s.debris += Config.expiredSatelliteDebris;
                    Push(SimEventType.SatelliteExpired, index, 0);
                }
            }

            // 2. Atmospheric drag removes a fraction of debris (exponential decay).
            if (cfg.dragDecayPerSecond > 0) s.debris -= s.debris * cfg.dragDecayPerSecond * dt;

            // 3. Cleanup tech removes a flat amount per second.
            double cleanup = Mods.cleanupRate[index];
            if (cleanup > 0) s.debris = Math.Max(0, s.debris - cleanup * dt);

            // 4. Collisions: expected count this tick = rate * density^2 * dt; sample integer part + Bernoulli remainder.
            double expected = GetCollisionRate(index) * dt;
            if (expected > 0)
            {
                int count = (int)expected;
                if (NextDouble() < expected - count) count++;
                if (count > Config.maxCollisionsPerTick) count = Config.maxCollisionsPerTick;
                for (int c = 0; c < count; c++) ResolveCollision(index, s);
            }

            // 5. Runaway state with hysteresis.
            double risk = GetRisk(index);
            if (!s.runaway && risk >= Config.runawayRiskThreshold)
            {
                s.runaway = true;
                if (s.firstRunawayTime < 0) s.firstRunawayTime = State.simTime;
                Push(SimEventType.RunawayStarted, index, risk);
            }
            else if (s.runaway && risk < Config.runawayExitThreshold)
            {
                s.runaway = false;
                Push(SimEventType.RunawayEnded, index, risk);
            }
        }

        /// <summary>
        /// One collision. The struck object is a satellite with probability sats / (sats + debris);
        /// tracked threats to satellites may be dodged. Otherwise two debris pieces shatter into fragments.
        /// </summary>
        private void ResolveCollision(int index, ShellState s)
        {
            int satCount = s.SatelliteCount;
            double total = satCount + s.debris;
            if (total <= 0) return;

            if (satCount > 0 && NextDouble() < satCount / total)
            {
                // Dodge requires the incoming debris to be tracked.
                if (Mods.dodgeChance > 0 && NextDouble() < Mods.dodgeChance * Mods.trackedFraction)
                {
                    Push(SimEventType.Dodge, index, 0);
                    return;
                }
                int victim = (int)(NextDouble() * satCount);
                if (victim >= satCount) victim = satCount - 1;
                s.satelliteExpiry.RemoveAt(victim); // keeps ascending order
                s.debris += Config.fragmentsPerSatelliteHit;
                s.totalCollisions++;
                s.satellitesLost++;
                Push(SimEventType.SatelliteDestroyed, index, Config.fragmentsPerSatelliteHit);
            }
            else if (s.debris >= 2)
            {
                s.debris += Config.fragmentsPerDebrisHit - 2;
                s.totalCollisions++;
                Push(SimEventType.DebrisCollision, index, Config.fragmentsPerDebrisHit);
            }
        }

        private void RefreshDerived()
        {
            double healthSum = 0, income = 0;
            for (int i = 0; i < State.shells.Length; i++)
            {
                healthSum += GetHealth(i);
                income += GetShellIncome(i);
            }
            double avgHealth = State.shells.Length > 0 ? healthSum / State.shells.Length : 1;
            SustainabilityMultiplier = Math.Max(Config.sustainabilityMinimum, Math.Pow(avgHealth, Config.sustainabilityExponent));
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

        private void Push(SimEventType type, int shell, double value, double value2 = 0)
        {
            if (!Events.Enabled) return;
            Events.Push(new SimEvent { type = type, shell = shell, time = State.simTime, value = value, value2 = value2 });
        }
    }
}
