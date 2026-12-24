using System;
using Orbital.Core;

namespace Orbital.Simulation
{
    /// <summary>
    /// Derived stats computed from the levels of upgrades and Moon buildings. Recomputed only when those change,
    /// so the tick loop reads plain fields. Defaults (all levels 0) are neutral.
    /// </summary>
    public sealed class Modifiers
    {
        public double launchCostMultiplier = 1;
        /// <summary>Multiplier on what each satellite in a band adds to its launch price.</summary>
        public double crowdingFeeMultiplier = 1;
        public double launchCooldownMultiplier = 1;
        public double launchDebrisMultiplier = 1;
        public bool autoLauncherUnlocked;
        public double autoLaunchInterval;
        public double lifespanMultiplier = 1;
        /// <summary>Income multiplier without Global Network, which depends on the fleet: use
        /// <see cref="SimulationService.IncomeMultiplier"/>.</summary>
        public double incomeMultiplier = 1;
        /// <summary>Extra income share for each band with satellites in it (Global Network).</summary>
        public double networkIncomePerBand;
        public double deorbitChance;
        public bool dragSails;
        /// <summary>Multiplier on the cross-section satellites show to debris (Compact Buses).</summary>
        public double sizeMultiplier = 1;
        /// <summary>Share of small debris hits satellites dodge (Collision Avoidance).</summary>
        public double dodgeChance;
        /// <summary>Large objects satellites dodge by themselves, per minute (Collision Avoidance).</summary>
        public double autoDodgesPerMinute;
        public double manualCleanMultiplier = 1;
        public double cleanupEfficiency = 1;
        /// <summary>Share of cleanup spending refunded (Salvage Contracts).</summary>
        public double salvageRefund;
        /// <summary>Salvage Contracts level (bounty per tracked object pulled down scales with it).</summary>
        public int salvageLevel;
        /// <summary>Multiplier on the ore asteroid missions bring home.</summary>
        public double asteroidMultiplier = 1;
        /// <summary>Small debris removed per second per shell by cleanup tech (already includes efficiency).</summary>
        public double[] cleanupRate = Array.Empty<double>();
        /// <summary>Large objects pulled down per second per shell by cleanup tech (already includes efficiency).</summary>
        public double[] captureRate = Array.Empty<double>();
        /// <summary>Hits that still get through to satellites (far-side radar on the Moon).</summary>
        public double hitMultiplier = 1;

        /// <summary>Chance a satellite avoids debris on a collision course, large or small.</summary>
        public double AvoidChance => 1 - (1 - dodgeChance) * hitMultiplier;

        public void Recompute(GameConfig config, GameState state)
        {
            launchCostMultiplier = crowdingFeeMultiplier = launchCooldownMultiplier = launchDebrisMultiplier = 1;
            lifespanMultiplier = incomeMultiplier = sizeMultiplier = manualCleanMultiplier = cleanupEfficiency = asteroidMultiplier = hitMultiplier = 1;
            deorbitChance = dodgeChance = autoDodgesPerMinute = salvageRefund = networkIncomePerBand = 0;
            salvageLevel = 0;
            dragSails = false;
            autoLauncherUnlocked = false;
            autoLaunchInterval = config.autoLaunchBaseInterval;
            if (cleanupRate.Length != config.shells.Length) cleanupRate = new double[config.shells.Length];
            Array.Clear(cleanupRate, 0, cleanupRate.Length);
            if (captureRate.Length != config.shells.Length) captureRate = new double[config.shells.Length];
            Array.Clear(captureRate, 0, captureRate.Length);

            var defs = config.upgrades;
            // Pass 1: everything except per-shell cleanup rates (which need the final efficiency).
            for (int i = 0; i < defs.Length; i++)
            {
                int level = state.GetUpgradeLevel(i);
                if (level <= 0) continue;
                Apply(config, defs[i].effect, defs[i].valuePerLevel, level);
            }
            for (int i = 0; i < config.moonBuildings.Length; i++)
                if (state.moonBase[i].level > 0) Apply(config, config.moonBuildings[i].effect, config.moonBuildings[i].valuePerLevel, state.moonBase[i].level);
            // Pass 2: cleanup rates scaled by efficiency.
            for (int i = 0; i < defs.Length; i++)
            {
                int level = state.GetUpgradeLevel(i);
                bool capture = defs[i].effect == UpgradeEffect.CaptureRate;
                if (level <= 0 || !capture && defs[i].effect != UpgradeEffect.CleanupRate) continue;
                double rate = defs[i].valuePerLevel * level * cleanupEfficiency;
                var rates = capture ? captureRate : cleanupRate;
                for (int s = 0; s < rates.Length; s++)
                    if (defs[i].AffectsShell(s)) rates[s] += rate;
            }

            autoLaunchInterval *= launchCooldownMultiplier; // a faster pad serves the auto-launcher too
            deorbitChance = Math.Min(1, deorbitChance);
            salvageRefund = Math.Min(0.9, salvageRefund); // cleaning stays a cost, never a money printer
            dodgeChance = Math.Min(config.maxDodgeChance, dodgeChance);
        }

        private void Apply(GameConfig config, UpgradeEffect effect, double v, int level)
        {
            switch (effect)
            {
                case UpgradeEffect.LaunchCostMultiplier: launchCostMultiplier *= Math.Pow(1 - v, level); break;
                case UpgradeEffect.CrowdingFee: crowdingFeeMultiplier *= Math.Max(0, 1 - v * level); break;
                case UpgradeEffect.LaunchCooldownMultiplier: launchCooldownMultiplier *= Math.Pow(1 - v, level); break;
                case UpgradeEffect.LaunchDebrisReduction: launchDebrisMultiplier *= Math.Max(0, 1 - v * level); break;
                case UpgradeEffect.AutoLauncher:
                    autoLauncherUnlocked = true;
                    autoLaunchInterval = config.autoLaunchBaseInterval * Math.Pow(1 - v, level - 1);
                    break;
                case UpgradeEffect.SatelliteLifespan: lifespanMultiplier *= 1 + v * level; break;
                case UpgradeEffect.SatelliteIncome: incomeMultiplier *= 1 + v * level; break;
                case UpgradeEffect.NetworkIncome: networkIncomePerBand += v * level; break;
                case UpgradeEffect.DeorbitChance: deorbitChance += v * level; dragSails = true; break;
                case UpgradeEffect.SatelliteSize: sizeMultiplier *= Math.Max(0, 1 - v * level); break;
                case UpgradeEffect.DodgeChance:
                    dodgeChance += v * level;
                    autoDodgesPerMinute += config.autoDodgesPerMinute * level;
                    break;
                case UpgradeEffect.ManualCleanPower: manualCleanMultiplier *= 1 + v * level; break;
                case UpgradeEffect.CleanupEfficiency: cleanupEfficiency *= 1 + v * level; break;
                case UpgradeEffect.Salvage: salvageRefund += v * level; salvageLevel += level; break;
                case UpgradeEffect.AsteroidIncome: asteroidMultiplier *= 1 + v * level; break;
                case UpgradeEffect.HitReduction: hitMultiplier *= Math.Pow(1 - v, level); break;
                case UpgradeEffect.CleanupRate:
                case UpgradeEffect.CaptureRate: break; // pass 2
            }
        }
    }
}
