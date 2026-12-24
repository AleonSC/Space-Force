using System.Text.RegularExpressions;
using NUnit.Framework;
using Orbital.Core;
using Orbital.Simulation;

namespace Orbital.Tests
{
    /// <summary>Texts on a touch screen: no keys, no clicks, and nothing else lost.</summary>
    public class WordingTests
    {
        [TestCase("[S] closes", "")]
        [TestCase("click a satellite to watch it", "tap a satellite to watch it")]
        [TestCase("<b>Paused</b> [Z]\nClick to go on.", "<b>Paused</b>\nTap to go on.")]
        [TestCase("<b>Launch to LEO</b>  <color=#8AA0C0>[Space]</color>\nBuys a rocket", "<b>Launch to LEO</b>\nBuys a rocket")]
        [TestCase("<b>Satellite</b>  <color=#8AA0C0>[L] next</color>\nEarns money", "<b>Satellite</b>\nEarns money")]
        [TestCase("Hide upgrades<color=#8AA0C0>  [H] all</color>", "Hide upgrades")]
        [TestCase("</b>  <color=#8AA0C0>[Shift+A]</color>\nClick for the next band.", "</b>\nTap for the next band.")]
        [TestCase("<b>Game speed 2x</b>\n[T] next, [Shift+T] back.", "<b>Game speed 2x</b>")]
        [TestCase("CLOSE APPROACH  [M]", "CLOSE APPROACH")]
        [TestCase("Hold [C] to sweep, or ride it", "Hold SWEEP, or ride it")]
        [TestCase("3 buildings · [B]", "3 buildings")]
        [TestCase("Bought Hunter Ships Lv 1: pick one above Launch, or press [L]</color>", "Bought Hunter Ships Lv 1: pick one above Launch</color>")]
        [TestCase("<color=#6F84A6>12:30</color> LEO: 3 dodges", "<color=#6F84A6>12:30</color> LEO: 3 dodges")]
        public void KeysAndClicks_AreReworded(string written, string touch) => Assert.AreEqual(touch, Wording.ForTouch(written));

        [Test]
        public void Goals_NameNoKeys()
        {
            foreach (var m in Milestones.All)
                foreach (string text in new[] { m.goal, m.title })
                    Assert.IsFalse(Regex.IsMatch(Wording.ForTouch(text), @"\[|  |\s$"), text);
        }
    }
}
