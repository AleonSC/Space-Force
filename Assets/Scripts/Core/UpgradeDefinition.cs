using System;

namespace Orbital.Core
{
    /// <summary>One purchasable upgrade line. Cost of the next level = baseCost * costGrowth^level.</summary>
    [Serializable]
    public class UpgradeDefinition
    {
        /// <summary>Stable id used in save files; never rename once shipped.</summary>
        public string id;
        public string displayName;
        public string description;
        public UpgradeCategory category;
        public UpgradeEffect effect;
        public double baseCost;
        public double costGrowth = 2;
        public int maxLevel = 4;
        /// <summary>Effect strength per level; meaning depends on <see cref="effect"/>.</summary>
        public double valuePerLevel;
        /// <summary>Bit mask of shells affected (bit 0 = LEO, 1 = MEO, 2 = GEO). Only used by CleanupRate and CaptureRate.</summary>
        public int shellMask;

        public UpgradeDefinition() { }

        public UpgradeDefinition(string id, string displayName, string description, UpgradeCategory category,
            UpgradeEffect effect, double baseCost, double costGrowth, int maxLevel, double valuePerLevel, int shellMask = 0)
        {
            this.id = id;
            this.displayName = displayName;
            this.description = description;
            this.category = category;
            this.effect = effect;
            this.baseCost = baseCost;
            this.costGrowth = costGrowth;
            this.maxLevel = maxLevel;
            this.valuePerLevel = valuePerLevel;
            this.shellMask = shellMask;
        }

        public bool AffectsShell(int shellIndex) => (shellMask & (1 << shellIndex)) != 0;

        public double CostForLevel(int currentLevel) => baseCost * Math.Pow(costGrowth, currentLevel);
    }
}
