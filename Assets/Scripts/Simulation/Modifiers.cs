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
        public double launchCooldownMultiplier = 1;
        public double launchDebrisMultiplier = 1;
        public bool autoLauncherUnlocked;
        public double autoLaunchInterval;
        public double lifespanMultiplier = 1;
        public double incomeMultiplier = 1;
        public double deorbitChance;
        public bool dragSails;
        public double capacityMultiplier = 1;
        public double trackedFraction;
        public double dodgeChance;
        public double manualCleanMultiplier = 1;
        public double cleanupEfficiency = 1;
        /// <summary>Share of cleanup spending refunded (Salvage Contracts).</summary>
        public double salvageRefund;
        /// <summary>Salvage Contracts level (bounty per tracked object pulled down scales with it).</summary>
        public int salvageLevel;
        /// <summary>Multiplier on the ore asteroid missions bring home.</summary>
        public double asteroidMultiplier = 1;
        /// <summary>Debris removed per second per shell by cleanup tech (already includes efficiency).</summary>
        public double[] cleanupRate = Array.Empty<double>();
        /// <summary>Hits that still get through to satellites (far-side radar on the Moon).</summary>
        public double hitMultiplier = 1;

        /// <summary>Chance a satellite avoids a tracked object on a collision course.</summary>
        public double TrackedDodge => 1 - (1 - dodgeChance) * hitMultiplier;
        /// <summary>Chance a satellite avoids a small piece: only part of those can be predicted.</summary>
        public double SmallDebrisDodge => 1 - (1 - dodgeChance * trackedFraction) * hitMultiplier;

        public void Recompute(GameConfig config, GameState state)
        {
            launchCostMultiplier = launchCooldownMultiplier = launchDebrisMultiplier = 1;
            lifespanMultiplier = incomeMultiplier = capacityMultiplier = manualCleanMultiplier = cleanupEfficiency = asteroidMultiplier = hitMultiplier = 1;
            deorbitChance = dodgeChance = salvageRefund = 0;
            salvageLevel = 0;
            dragSails = false;
            trackedFraction = config.baseTrackedFraction;
            autoLauncherUnlocked = false;
            autoLaunchInterval = config.autoLaunchBaseInterval;
            if (cleanupRate.Length != config.shells.Length) cleanupRate = new double[config.shells.Length];
            Array.Clear(cleanupRate, 0, cleanupRate.Length);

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
                if (level <= 0 || defs[i].effect != UpgradeEffect.CleanupRate) continue;
                double rate = defs[i].valuePerLevel * level * cleanupEfficiency;
                for (int s = 0; s < cleanupRate.Length; s++)
                    if (defs[i].AffectsShell(s)) cleanupRate[s] += rate;
            }

            deorbitChance = Math.Min(1, deorbitChance);
            salvageRefund = Math.Min(0.9, salvageRefund); // cleaning stays a cost, never a money printer
            trackedFraction = Math.Min(1, Math.Max(0, trackedFraction));
            dodgeChance = Math.Min(config.maxDodgeChance, dodgeChance);
        }

        private void Apply(GameConfig config, UpgradeEffect effect, double v, int level)
        {
            switch (effect)
            {
                case UpgradeEffect.LaunchCostMultiplier: launchCostMultiplier *= Math.Pow(1 - v, level); break;
                case UpgradeEffect.LaunchCooldownMultiplier: launchCooldownMultiplier *= Math.Pow(1 - v, level); break;
                case UpgradeEffect.LaunchDebrisReduction: launchDebrisMultiplier *= Math.Max(0, 1 - v * level); break;
                case UpgradeEffect.AutoLauncher:
                    autoLauncherUnlocked = true;
                    autoLaunchInterval = config.autoLaunchBaseInterval * Math.Pow(1 - v, level - 1);
                    break;
                case UpgradeEffect.SatelliteLifespan: lifespanMultiplier *= 1 + v * level; break;
                case UpgradeEffect.SatelliteIncome: incomeMultiplier *= 1 + v * level; break;
                case UpgradeEffect.DeorbitChance: deorbitChance += v * level; break;
                case UpgradeEffect.DragSails: dragSails = true; break;
                case UpgradeEffect.ShellCapacity: capacityMultiplier *= 1 + v * level; break;
                case UpgradeEffect.TrackedFraction: trackedFraction += v * level; break;
                case UpgradeEffect.DodgeChance: dodgeChance += v * level; break;
                case UpgradeEffect.ManualCleanPower: manualCleanMultiplier *= 1 + v * level; break;
                case UpgradeEffect.CleanupEfficiency: cleanupEfficiency *= 1 + v * level; break;
                case UpgradeEffect.Salvage: salvageRefund += v * level; salvageLevel += level; break;
                case UpgradeEffect.AsteroidIncome: asteroidMultiplier *= 1 + v * level; break;
                case UpgradeEffect.HitReduction: hitMultiplier *= Math.Pow(1 - v, level); break;
                case UpgradeEffect.CleanupRate: break; // pass 2
            }
        }
    }
}
