using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Left-panel card for one shell. The card is also the target picker: click it (or press its number) to
    /// aim launches there. Shows status, satellites / income / debris, a satellite-risk bar with the hot zone and
    /// the danger line, the band's cascade pressure and near misses, and what a launch there costs and earns.
    /// </summary>
    public sealed class ShellStatsRow
    {
        public const float Height = 206f;

        private readonly int _shell;
        private readonly Image _background, _statusBg, _riskFill;
        private readonly Outline _border;
        private readonly BufferedText _name, _status, _sats, _income, _debris, _risk, _pressure, _launch;

        public ShellStatsRow(Transform parent, float y, float width, int shell, GameController controller)
        {
            _shell = shell;
            var button = UIFactory.Button("Shell " + shell, parent, UIFactory.RowColor, () => controller.SelectShell(shell), out _background);
            UIFactory.Place(_background.rectTransform, 0, y, width, Height - 12);
            _border = UIFactory.Border(_background, UIFactory.LineColor);
            var colors = button.colors;
            colors.highlightedColor = new Color(1.2f, 1.2f, 1.3f, 1f);
            button.colors = colors;

            var t = _background.transform;
            float inner = width - 32;

            _name = new BufferedText(UIFactory.Text("Name", t, 24, Color.white));
            UIFactory.Place(_name.Target.rectTransform, 16, 12, inner - 100, 30);

            _statusBg = UIFactory.Panel("StatusChip", t, new Color(0, 0, 0, 0));
            _statusBg.raycastTarget = false;
            UIFactory.Place(_statusBg.rectTransform, width - 16 - 92, 16, 92, 22);
            _status = new BufferedText(UIFactory.Text("Status", _statusBg.transform, 12, UIFactory.Green, TextAlignmentOptions.Center));
            UIFactory.Stretch(_status.Target.rectTransform, 0, 0, 0, 0);

            float col = inner / 3f;
            _sats = Stat(t, "Sats", 16, col, UIFactory.TextColor);
            _income = Stat(t, "Income", 16 + col, col, UIFactory.Green);
            _debris = Stat(t, "Debris", 16 + col * 2, col, UIFactory.TextColor);

            var riskLabel = UIFactory.Label("RiskLabel", t, "Satellite risk", 12);
            UIFactory.Place(riskLabel.rectTransform, 16, 100, 120, 16);
            _risk = new BufferedText(UIFactory.Text("Risk", t, 12, UIFactory.LabelColor, TextAlignmentOptions.TopRight));
            UIFactory.Place(_risk.Target.rectTransform, width - 16 - 180, 100, 180, 16);

            _riskFill = UIFactory.Bar("RiskBar", t, UIFactory.LineColor, 0f);
            var barRt = (RectTransform)_riskFill.transform.parent;
            UIFactory.Place(barRt, 16, 120, inner, 6);
            barRt.GetComponent<Image>().raycastTarget = false;
            // Hot zone: from the gold line the band pays a premium, rising to the full premium at the red line.
            var cfg = controller.Config;
            Marker(barRt, "HotLine", (float)cfg.hotRiskStart, UIFactory.Gold);
            Marker(barRt, "DangerLine", (float)cfg.hotRiskFull, UIFactory.Red);

            _pressure = new BufferedText(UIFactory.Text("Pressure", t, 12, UIFactory.LabelColor));
            UIFactory.Place(_pressure.Target.rectTransform, 16, 134, inner, 18);

            _launch = new BufferedText(UIFactory.Text("Launch", t, 14, UIFactory.DimTextColor));
            UIFactory.Place(_launch.Target.rectTransform, 16, 158, inner, 22);
        }

        private static void Marker(RectTransform bar, string name, float at, Color color)
        {
            var marker = UIFactory.Panel(name, bar, color);
            marker.raycastTarget = false;
            var mrt = marker.rectTransform;
            mrt.anchorMin = mrt.anchorMax = new Vector2(Mathf.Clamp01(at), 0.5f);
            mrt.pivot = new Vector2(0.5f, 0.5f);
            mrt.sizeDelta = new Vector2(2, 14);
        }

        private static BufferedText Stat(Transform parent, string label, float x, float w, Color valueColor)
        {
            var l = UIFactory.Label(label + "Label", parent, label, 12);
            UIFactory.Place(l.rectTransform, x, 52, w, 16);
            var v = new BufferedText(UIFactory.Text(label, parent, 19, valueColor));
            UIFactory.Place(v.Target.rectTransform, x, 68, w, 26);
            return v;
        }

        public void Refresh(SimulationService sim, float time)
        {
            var cfg = sim.Config.shells[_shell];
            var s = sim.State.shells[_shell];
            double risk = sim.GetRisk(_shell);
            bool selected = sim.State.selectedShell == _shell;

            var n = _name.Begin();
            n.Append("<b>").Append(cfg.name).Append("</b>  <size=13><color=#8FA0B8>[").AppendInt(_shell + 1).Append("]</color></size>");
            if (selected) n.Append("  <size=12><color=#4CC9F0>TARGET</color></size>");
            _name.Commit();

            double pressure = sim.GetPressure(_shell), premium = sim.GetHotPremium(_shell);
            Color statusColor;
            var st = _status.Begin();
            if (s.runaway) { st.Append("<b>RUNAWAY</b>"); statusColor = UIFactory.Red; }
            else if (pressure >= sim.Config.pressureWarning) { st.Append("<b>CRITICAL</b>"); statusColor = UIFactory.Red; }
            else if (premium > 0) { st.Append("<b>HOT +").AppendPercent(premium).Append("</b>"); statusColor = UIFactory.Amber; }
            else if (risk >= ViewColors.CrowdedRisk) { st.Append("<b>CROWDED</b>"); statusColor = UIFactory.Gold; }
            else { st.Append("<b>STABLE</b>"); statusColor = UIFactory.Green; }
            _status.Commit();
            if (_status.Target.color != statusColor)
            {
                _status.Target.color = statusColor;
                _statusBg.color = new Color(statusColor.r, statusColor.g, statusColor.b, 0.14f);
            }

            var sa = _sats.Begin().AppendInt(sim.GetSatelliteCount(_shell));
            int inFlight = sim.GetInFlightCount(_shell);
            if (inFlight > 0) sa.Append(" <size=13><color=#FFD27A>+").AppendInt(inFlight).Append("</color></size>");
            _sats.Commit();

            _income.Begin().Append("+$").AppendNumber(sim.GetShellIncome(_shell) * sim.SustainabilityMultiplier).Append("/s");
            _income.Commit();

            // Tracked = big objects with known orbits (stages, dead buses, fragments); small = untracked cloud.
            var d = _debris.Begin().AppendInt(sim.GetTrackedDebris(_shell)).Append(" <size=12><color=#8FA0B8>+")
                .AppendNumber(System.Math.Floor(sim.GetUntrackedDebris(_shell))).Append("</color></size>");
            _debris.Commit();

            var r = _risk.Begin().AppendPercent(risk);
            double cleanup = sim.Mods.cleanupRate[_shell];
            if (cleanup > 0)
            {
                double spend = sim.GetAutoCleanSpendRate(_shell);
                if (spend > 0)
                    r.Append("  <color=#4CC9F0>-").AppendFixed1(cleanup).Append("/s</color> <color=#FFB36B>-$")
                     .AppendNumber(spend).Append("/s</color>");
                else if (sim.GetUntrackedDebris(_shell) >= 1)
                    r.Append("  <color=#FFB36B>cleanup unpaid</color>");
            }
            _risk.Commit();

            // Cascade pressure: how close debris is to breeding debris on its own (100% = runaway).
            var pr = _pressure.Begin().Append("Cascade ");
            string pc = s.runaway || pressure >= sim.Config.pressureWarning ? "#FF6B6B" : pressure >= 0.5 ? "#FFD27A" : "#5BE0A0";
            pr.Append("<color=").Append(pc).Append(">").AppendPercent(System.Math.Min(pressure, 9.99)).Append("</color>");
            double calls = sim.GetCloseCallsPerMinute(_shell);
            if (calls >= 0.05) pr.Append("  ·  ").AppendFixed1(calls).Append(" near misses/min");
            _pressure.Commit();

            var l = _launch.Begin();
            l.Append("Launch <b><color=#FFD27A>$").AppendNumber(sim.GetLaunchCost(_shell)).Append("</color></b>  ·  +$")
             .AppendNumber(cfg.incomePerSatellite * sim.Mods.incomeMultiplier * (1 + premium)).Append("/s each");
            if (s.satellitesLost > 0) l.Append("  ·  <color=#FF6B6B>").AppendInt(s.satellitesLost).Append(" lost</color>");
            _launch.Commit();

            Color riskColor = ViewColors.Risk(risk);
            _riskFill.fillAmount = Mathf.Max(0.02f, (float)risk);
            if (s.runaway) riskColor = Color.Lerp(riskColor, Color.white, 0.35f * (0.5f + 0.5f * Mathf.Sin(time * 8f)));
            _riskFill.color = riskColor;

            Color bg = selected ? UIFactory.SelectedRowColor : UIFactory.RowColor;
            if (s.runaway) bg = Color.Lerp(bg, new Color(0.45f, 0.08f, 0.08f, 0.98f), 0.5f + 0.5f * Mathf.Sin(time * 5f));
            _background.color = bg;

            Color border = selected ? UIFactory.Cyan : UIFactory.LineColor;
            if (_border.effectColor != border)
            {
                _border.effectColor = border;
                _border.effectDistance = selected ? new Vector2(2, -2) : new Vector2(1, -1);
            }
        }
    }
}
