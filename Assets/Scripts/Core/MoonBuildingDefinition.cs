using System;

namespace Orbital.Core
{
    /// <summary>
    /// A building of the Moon base: where it stands and what it does for the company. Each cargo ship that lands there
    /// adds a level. Its effect works like an upgrade's (see <see cref="UpgradeEffect"/>).
    /// </summary>
    [Serializable]
    public class MoonBuildingDefinition
    {
        /// <summary>Stable id used in save files; never rename once shipped.</summary>
        public string id;
        public string displayName;
        /// <summary>What one more level does, in a few words.</summary>
        public string description;
        public string siteName;
        /// <summary>Place on the Moon, in degrees (north and east positive; longitude 0 faces the Earth).</summary>
        public double latitude, longitude;
        public UpgradeEffect effect;
        /// <summary>Price of the first level, flown there the cheap way.</summary>
        public double baseCost;
        public double costGrowth = 3;
        public int maxLevel = 5;
        public double valuePerLevel;

        public MoonBuildingDefinition() { }

        public MoonBuildingDefinition(string id, string displayName, string description, string siteName, double latitude, double longitude,
            UpgradeEffect effect, double baseCost, double costGrowth, int maxLevel, double valuePerLevel)
        {
            this.id = id;
            this.displayName = displayName;
            this.description = description;
            this.siteName = siteName;
            this.latitude = latitude;
            this.longitude = longitude;
            this.effect = effect;
            this.baseCost = baseCost;
            this.costGrowth = costGrowth;
            this.maxLevel = maxLevel;
            this.valuePerLevel = valuePerLevel;
        }

        public double CostForLevel(int currentLevel) => baseCost * Math.Pow(costGrowth, currentLevel);
    }
}
