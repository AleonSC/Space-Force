using System;

namespace Orbital.Core
{
    /// <summary>
    /// In-game calendar. Starts at Sputnik 1's launch (4 Oct 1957, 19:28:34 UTC) and runs at an
    /// exaggerated pace (<see cref="GameConfig.calendarDaysPerSecond"/>). It stops for good at the
    /// moment the first band goes into Kessler runaway.
    /// </summary>
    public static class GameCalendar
    {
        public static readonly DateTime Start = new DateTime(1957, 10, 4, 19, 28, 34, DateTimeKind.Utc);
        private static readonly double MaxDays = (DateTime.MaxValue - Start).TotalDays - 1;
        private static readonly string[] Months = { "JAN", "FEB", "MAR", "APR", "MAY", "JUN", "JUL", "AUG", "SEP", "OCT", "NOV", "DEC" };

        /// <summary>Sim time of the first runaway in any band, or -1 if control has never been lost.</summary>
        public static double ControlLostTime(GameState state)
        {
            double t = -1;
            foreach (var sh in state.shells)
                if (sh != null && sh.firstRunawayTime >= 0 && (t < 0 || sh.firstRunawayTime < t)) t = sh.firstRunawayTime;
            return t;
        }

        /// <summary>Calendar date for the state: advances with sim time, frozen once control is lost.</summary>
        public static DateTime Now(GameState state, double daysPerSecond)
        {
            double lost = ControlLostTime(state);
            double t = lost >= 0 ? lost : state.simTime;
            double days = Math.Min(Math.Max(0, t * daysPerSecond), MaxDays);
            return Start.AddTicks((long)(days * TimeSpan.TicksPerDay));
        }

        /// <summary>Writes e.g. "04 OCT 1957  19:28 UTC".</summary>
        public static CharBuffer Append(CharBuffer b, DateTime d) => AppendTime(AppendDay(b, d).Append("  "), d);

        /// <summary>Writes e.g. "04 OCT 1957".</summary>
        public static CharBuffer AppendDay(CharBuffer b, DateTime d) =>
            Two(b, d.Day).Append(' ').Append(Months[d.Month - 1]).Append(' ').AppendInt(d.Year);

        /// <summary>Writes e.g. "19:28 UTC".</summary>
        public static CharBuffer AppendTime(CharBuffer b, DateTime d) => Two(Two(b, d.Hour).Append(':'), d.Minute).Append(" UTC");

        private static CharBuffer Two(CharBuffer b, int v) => b.Append((char)('0' + v / 10)).Append((char)('0' + v % 10));
    }
}
