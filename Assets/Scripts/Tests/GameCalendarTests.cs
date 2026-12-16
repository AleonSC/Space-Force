using NUnit.Framework;
using Orbital.Core;
using UnityEngine;

namespace Orbital.Tests
{
    public class GameCalendarTests
    {
        [Test]
        public void StartsAtSputnikAndAdvances()
        {
            var config = TestConfigs.Default();
            var state = GameState.CreateNew(config);
            Assert.AreEqual(GameCalendar.Start, GameCalendar.Now(state, 20));
            state.simTime = 10;
            Assert.AreEqual(GameCalendar.Start.AddDays(200), GameCalendar.Now(state, 20));
            var b = GameCalendar.Append(new CharBuffer(), GameCalendar.Start);
            Assert.AreEqual("04 OCT 1957  19:28 UTC", new string(b.Chars, 0, b.Length));
            Object.DestroyImmediate(config);
        }

        [Test]
        public void StopsAtFirstRunawayEvenAfterItEnds()
        {
            var config = TestConfigs.Default();
            var state = GameState.CreateNew(config);
            state.shells[1].firstRunawayTime = 50;
            state.shells[0].firstRunawayTime = 30;
            state.shells[0].runaway = false; // the cascade calmed down: the date stays frozen
            state.simTime = 500;
            Assert.AreEqual(GameCalendar.Start.AddDays(600), GameCalendar.Now(state, 20));
            Object.DestroyImmediate(config);
        }
    }
}
