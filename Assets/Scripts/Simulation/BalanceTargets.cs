using System.Text;

namespace Orbital.Simulation
{
    /// <summary>
    /// Pass/fail checks for the design's balance targets, shared by the Editor menu and EditMode tests.
    /// Expects snapshots at 2, 5, 15 and 30 minutes (BalanceSimulator.DefaultCheckpoints).
    /// </summary>
    public static class BalanceTargets
    {
        public static bool EarlyLaunchesRewarding(BalanceResult dirty) =>
            dirty.snapshots[0].satellites[0] >= 12 && dirty.snapshots[0].incomePerSecond >= 15;

        /// <summary>LEO debris visibly building up by 5 min without cleanup (vs. the clean run).</summary>
        public static bool CrowdingVisibleAt5Min(BalanceResult dirty, BalanceResult clean) =>
            dirty.snapshots[1].debris[0] >= 100 && dirty.snapshots[1].risk[0] >= 0.03 &&
            dirty.snapshots[1].debris[0] > clean.snapshots[1].debris[0] * 1.5;

        /// <summary>Ignoring cleanup sends LEO runaway around the 15 minute mark (10-20 min window).</summary>
        public static bool DirtyRunawayNear15Min(BalanceResult dirty) =>
            dirty.firstRunaway[0] >= 600 && dirty.firstRunaway[0] <= 1200;

        public static bool CleanAvoidsRunaway(BalanceResult clean) => clean.firstRunaway[0] < 0;

        /// <summary>Clean strategy has higher income by 15 min and higher total earnings by 30 min.</summary>
        public static bool CleanOutEarnsLongTerm(BalanceResult dirty, BalanceResult clean) =>
            clean.snapshots[2].incomePerSecond > dirty.snapshots[2].incomePerSecond &&
            clean.snapshots[3].totalEarned > dirty.snapshots[3].totalEarned;

        /// <summary>
        /// Riding the hot zone is a real strategy: it stays out of runaway, beats ignoring debris, and ends within
        /// 15% of the careful player's 30-minute earnings (the premium pays for the losses it takes).
        /// </summary>
        public static bool EdgeRidingViable(BalanceResult dirty, BalanceResult clean, BalanceResult edge) =>
            edge.firstRunaway[0] < 0 &&
            edge.snapshots[3].totalEarned > dirty.snapshots[3].totalEarned &&
            edge.snapshots[3].totalEarned >= clean.snapshots[3].totalEarned * 0.85;

        public static string Evaluate(BalanceResult dirty, BalanceResult clean, BalanceResult edge = null)
        {
            var sb = new StringBuilder("Balance targets:\n");
            Line(sb, "2 min: manual LEO launches rewarding", EarlyLaunchesRewarding(dirty));
            Line(sb, "5 min: LEO crowding visible, risk climbing", CrowdingVisibleAt5Min(dirty, clean));
            Line(sb, "~15 min: ignoring cleanup -> LEO runaway (10-20 min)", DirtyRunawayNear15Min(dirty));
            Line(sb, "clean strategy never goes runaway", CleanAvoidsRunaway(clean));
            Line(sb, "clean out-earns dirty long-term", CleanOutEarnsLongTerm(dirty, clean));
            if (edge != null) Line(sb, "riding the hot zone is viable (no runaway, near clean earnings)", EdgeRidingViable(dirty, clean, edge));
            return sb.ToString();
        }

        private static void Line(StringBuilder sb, string label, bool pass) =>
            sb.Append(pass ? "  [PASS] " : "  [FAIL] ").AppendLine(label);
    }
}
