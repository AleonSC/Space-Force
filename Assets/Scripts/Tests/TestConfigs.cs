using Orbital.Core;
using UnityEngine;

namespace Orbital.Tests
{
    /// <summary>Builds isolated GameConfig instances for tests (never touches Resources or save files).</summary>
    internal static class TestConfigs
    {
        public static GameConfig Default() => ScriptableObject.CreateInstance<GameConfig>();

        /// <summary>Default world with no J2, so hand-built orbits stay exactly where they are put.</summary>
        public static GameConfig NoPrecession()
        {
            var c = Default();
            c.j2 = 0;
            return c;
        }
    }
}
