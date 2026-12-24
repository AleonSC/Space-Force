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
        /// <summary>Id of the upgrade that has to be at <see cref="requiredLevel"/> before this one can be bought; empty if none.</summary>
        public string requires = "";
        public int requiredLevel;

        public UpgradeDefinition() { }

        public UpgradeDefinition(string id, string displayName, string description, UpgradeCategory category,
            UpgradeEffect effect, double baseCost, double costGrowth, int maxLevel, double valuePerLevel)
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
        }

        /// <summary>Locks it until the upgrade <paramref name="id"/> has reached <paramref name="level"/>.</summary>
        public UpgradeDefinition After(string id, int level)
        {
            requires = id;
            requiredLevel = level;
            return this;
        }

        public double CostForLevel(int currentLevel) => baseCost * Math.Pow(costGrowth, currentLevel);
    }
}
