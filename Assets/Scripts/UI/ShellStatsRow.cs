using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>Left-panel block for one shell: status, satellites, debris (tracked share), risk bar. Click to select.</summary>
    public sealed class ShellStatsRow
    {
        public const float Height = 128f;

        private readonly int _shell;
        private readonly Image _background;
        private readonly Image _riskFill;
        private readonly BufferedText _header, _stats, _risk;
        private readonly Color _baseColor = UIFactory.RowColor;

        public ShellStatsRow(Transform parent, float y, float width, int shell, GameController controller)
        {
            _shell = shell;
            var button = UIFactory.Button("Shell " + shell, parent, _baseColor, () => controller.SelectShell(shell), out _background);
            UIFactory.Place(_background.rectTransform, 0, y, width, Height - 8);
            var colors = button.colors;
            colors.highlightedColor = new Color(1.25f, 1.25f, 1.35f, 1f);
            button.colors = colors;

            var t = _background.transform;
            _header = new BufferedText(UIFactory.Text("Header", t, 24, UIFactory.TextColor));
            UIFactory.Place(_header.Target.rectTransform, 12, 6, width - 24, 30);
            _stats = new BufferedText(UIFactory.Text("Stats", t, 17, UIFactory.DimTextColor));
            UIFactory.Place(_stats.Target.rectTransform, 12, 36, width - 24, 46);

            _riskFill = UIFactory.Bar("RiskBar", t, new Color(0, 0, 0, 0.5f));
            UIFactory.Place((RectTransform)_riskFill.transform.parent, 12, 88, width - 110, 18);
            _risk = new BufferedText(UIFactory.Text("Risk", t, 17, UIFactory.TextColor, TextAlignmentOptions.MidlineRight));
            UIFactory.Place(_risk.Target.rectTransform, width - 96, 84, 84, 26);
        }

        public void Refresh(SimulationService sim, float time)
        {
            var cfg = sim.Config.shells[_shell];
            var s = sim.State.shells[_shell];
            double risk = sim.GetRisk(_shell);
            bool selected = sim.State.selectedShell == _shell;

            var h = _header.Begin();
            h.Append(selected ? "<color=#7fd4ff>> " : "").Append(cfg.name).Append(selected ? "</color>" : "").Append("   ");
            if (s.runaway) h.Append("<color=#ff4a3a><b>RUNAWAY</b></color>");
            else if (risk >= ViewColors.CrowdedRisk) h.Append("<color=#ffd24a>CROWDED</color>");
            else h.Append("<color=#5cd97a>STABLE</color>");
            _header.Commit();

            var st = _stats.Begin();
            st.Append("Sats ").AppendInt(sim.GetSatelliteCount(_shell));
            int inFlight = sim.GetInFlightCount(_shell);
            if (inFlight > 0) st.Append(" <color=#ffd0b0>(+").AppendInt(inFlight).Append(")</color>");
            st.Append("  <color=#9fe8a8>+").AppendNumber(sim.GetShellIncome(_shell) * sim.SustainabilityMultiplier).Append("/s</color>")
              .Append("  Lost ").AppendInt(s.satellitesLost).Append('\n');
            // Tracked = big objects with known orbits (stages, dead buses, fragments); small = untracked cloud.
            st.Append("Debris ").AppendInt(sim.GetTrackedDebris(_shell)).Append(" tracked <color=#8a8a8a>+")
              .AppendNumber(System.Math.Floor(sim.GetUntrackedDebris(_shell))).Append(" small</color>");
            double cleanup = sim.Mods.cleanupRate[_shell];
            if (cleanup > 0)
            {
                double spend = sim.GetAutoCleanSpendRate(_shell);
                if (spend > 0)
                    st.Append("  <color=#7fd4ff>-").AppendFixed1(cleanup).Append("/s</color> <color=#ffb0a0>-$")
                      .AppendNumber(spend).Append("/s</color>");
                else if (sim.GetUntrackedDebris(_shell) >= 1)
                    st.Append("  <color=#ffb0a0>cleanup unpaid</color>");
            }
            _stats.Commit();

            var r = _risk.Begin();
            r.AppendPercent(risk);
            _risk.Commit();

            Color riskColor = ViewColors.Risk(risk);
            _riskFill.fillAmount = Mathf.Max(0.02f, (float)risk);
            if (s.runaway) riskColor = Color.Lerp(riskColor, Color.white, 0.35f * (0.5f + 0.5f * Mathf.Sin(time * 8f)));
            _riskFill.color = riskColor;

            Color bg = selected ? new Color(0.16f, 0.22f, 0.34f, 0.98f) : _baseColor;
            if (s.runaway) bg = Color.Lerp(bg, new Color(0.45f, 0.08f, 0.08f, 0.98f), 0.5f + 0.5f * Mathf.Sin(time * 5f));
            _background.color = bg;
        }
    }
}
