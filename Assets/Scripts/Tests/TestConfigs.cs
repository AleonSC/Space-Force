using Orbital.Core;
using UnityEngine;

namespace Orbital.Tests
{
    /// <summary>Builds isolated GameConfig instances for tests (never touches Resources or save files).</summary>
    internal static class TestConfigs
    {
        /// <summary>One-shell config with no drag, no launches, and debris-debris collisions that are net-zero,
        /// so debris stays constant and collision statistics are stationary.</summary>
        public static GameConfig StationaryShell(double capacity = 1000, double collisionRate = 2)
        {
            var config = ScriptableObject.CreateInstance<GameConfig>();
            config.shells = new[]
            {
                new ShellConfig { name = "TEST", capacity = capacity, collisionRate = collisionRate, dragDecayPerSecond = 0 }
            };
            config.fragmentsPerDebrisHit = 2;        // two pieces in, two pieces out
            config.runawayRiskThreshold = 2;         // never runaway (risk is clamped to 1)
            config.runawayExitThreshold = 1.5;
            config.maxCollisionsPerTick = 1000;
            config.collisionDensityCap = 100;
            return config;
        }
    }
}
