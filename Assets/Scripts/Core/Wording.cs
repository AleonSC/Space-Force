using System.Text.RegularExpressions;

namespace Orbital.Core
{
    /// <summary>
    /// The texts are written for mouse and keyboard. On a touch screen this rewords them: "click" becomes "tap", and the
    /// shortcut keys in square brackets go, or turn into the button that does the same.
    /// </summary>
    public static class Wording
    {
        // Sentences that do not work with the key simply left out.
        private static readonly string[,] Sentences =
        {
            { "Hold [C] to sweep", "Hold SWEEP" },
            { "[M] to mine it", "tap Mining to mine it" },
            { "[B] to build a base there", "Tap Moon to build a base there" },
            { ", or press [L]", "" },
            { " [H] hides them all.", " Hold a button to see what it does." },
            { "\n[T] next, [Shift+T] back.", "" },
            { "[Esc] to resume  ·  [H] hides the panels  ·  saves by itself", "Saves by itself, also when you switch to another app" },
        };

        private static readonly Regex DimKey = new Regex(@"\s*<color=#8AA0C0>\s*\[[A-Za-z+0-9]+\][^<]*</color>"),
            Closes = new Regex(@"^\[[A-Z]\] closes$"), Key = new Regex(@" *(· )?\[[A-Z][A-Za-z+]*\]");

        /// <summary><paramref name="text"/> as it should read on this device.</summary>
        public static string For(string text) => ScreenLayout.Touch ? ForTouch(text) : text;

        public static string ForTouch(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            if (text.IndexOf('[') >= 0)
            {
                for (int i = 0; i < Sentences.GetLength(0); i++) text = text.Replace(Sentences[i, 0], Sentences[i, 1]);
                text = Key.Replace(DimKey.Replace(Closes.Replace(text, ""), ""), "");
            }
            return text.Replace("Click", "Tap").Replace("click", "tap");
        }
    }
}
