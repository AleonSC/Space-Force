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
    /// aim launches there. A second mark shows where the auto-launcher aims. Shows status, satellites / income / debris, a gauge of the band's cascade pressure, a
    /// satellite-risk bar with the hot zone and the danger line, near misses, and what a launch there costs and earns.
    /// </summary>
    public sealed class ShellStatsRow
    {
        /// <summary>Phones get a tighter card, so that nearly two show at once.</summary>
        public static float Height => ScreenLayout.Compact ? 184f : 222f;
        public static float Gap => ScreenLayout.Compact ? 8f : 12f;

        private readonly int _shell;
        private readonly Image _background, _statusBg, _accent, _wash, _border, _glow, _targetIcon, _autoIcon;
        private readonly Meter _risk;
        private readonly Gauge _pressure;
        private readonly BufferedText _name, _status, _sats, _income, _debris, _riskText, _calls, _launch;

        public ShellStatsRow(Transform parent, float y, float width, int shell, GameController controller)
        {
            _shell = shell;
            UIFactory.Button("Shell " + shell, parent, UIFactory.RowColor, () => controller.SelectShell(shell), out _background);
            UIFactory.Place(_background.rectTransform, 0, y, width, Height);
            UIFactory.Shade(_background, new Color(1.25f, 1.25f, 1.25f), new Color(0.75f, 0.75f, 0.8f));
            var t = _background.transform;
            _glow = UIFactory.Glow(_background, UIFactory.Clear);

            // Status colour down the left edge, washing into the card.
            _wash = UIFactory.Panel("Wash", t, UIFactory.Clear, UITheme.FadeRight);
            UIFactory.Place(_wash.rectTransform, 1, 8, width * 0.6f, Height - 9);
            _accent = UIFactory.Panel("Accent", t, UIFactory.Green, UITheme.Pill);
            UIFactory.Place(_accent.rectTransform, 0, 16, 4, Height - 24);
            _border = UIFactory.Border(_background, UIFactory.LineColor);

            bool small = ScreenLayout.Compact;
            const float left = 18;
            float inner = width - left - 14;
            _name = new BufferedText(UIFactory.Display("Name", t, 27, Color.white, TextAlignmentOptions.MidlineLeft));
            UIFactory.Place(_name.Target.rectTransform, left, small ? 3 : 8, 140, 36);
            _targetIcon = UIFactory.Glyph("Target", t, Icon.Target, UIFactory.Cyan);
            UIFactory.Place(_targetIcon.rectTransform, left + 104, small ? 11 : 16, 20, 20);
            _autoIcon = UIFactory.Glyph("AutoTarget", t, Icon.Auto, UIFactory.Green);
            UIFactory.Place(_autoIcon.rectTransform, left + 127, small ? 13 : 18, 16, 16);

            _statusBg = UIFactory.Panel("StatusChip", t, UIFactory.Clear, UITheme.Pill);
            UIFactory.Place(_statusBg.rectTransform, width - 14 - 100, small ? 11 : 16, 100, 21);
            _status = new BufferedText(UIFactory.Display("Status", _statusBg.transform, 11.5f, UIFactory.Green, TextAlignmentOptions.Center));
            UIFactory.Stretch(_status.Target.rectTransform);

            _sats = Stat(t, Icon.Satellite, "Satellites", left, small ? 40 : 52, UIFactory.TextColor);
            _income = Stat(t, Icon.Coin, "Income", left, small ? 62 : 78, UIFactory.Green);
            _debris = Stat(t, Icon.Debris, "Debris", left, small ? 84 : 104, UIFactory.TextColor);

            _pressure = new Gauge("Pressure", t, 17);
            UIFactory.Place(_pressure.Root, width - 14 - (small ? 61 : 66), small ? 36 : 48, small ? 56 : 66, small ? 56 : 66);
            var pl = UIFactory.Text("PressureLabel", t, 11.5f, UIFactory.LabelColor, TextAlignmentOptions.Top, "Cascade");
            UIFactory.Place(pl.rectTransform, width - 14 - 74, small ? 92 : 116, 82, 16);

            var riskLabel = UIFactory.Text("RiskLabel", t, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, "Satellite risk");
            UIFactory.Place(riskLabel.rectTransform, left, small ? 111 : 137, 100, 16);
            _riskText = new BufferedText(UIFactory.Text("Risk", t, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight));
            UIFactory.Place(_riskText.Target.rectTransform, width - 14 - 206, small ? 111 : 137, 206, 16);
            _risk = new Meter("RiskBar", t, UIFactory.Green);
            UIFactory.Place(_risk.Track, left, small ? 130 : 157, inner, 7);
            // Hot zone: from the gold line the band pays a premium, rising to the full premium at the red line.
            var cfg = controller.Config;
            Marker(_risk.Track, "HotLine", (float)cfg.hotRiskStart, UIFactory.Gold);
            Marker(_risk.Track, "DangerLine", (float)cfg.hotRiskFull, UIFactory.Red);

            _launch = new BufferedText(UIFactory.Text("Launch", t, 14, UIFactory.DimTextColor));
            UIFactory.Place(_launch.Target.rectTransform, left, small ? 141 : 173, inner, 20);
            _calls = new BufferedText(UIFactory.Text("NearMisses", t, 12.5f, UIFactory.LabelColor));
            UIFactory.Place(_calls.Target.rectTransform, left, small ? 160 : 194, inner, 18);
        }

        private static void Marker(RectTransform bar, string name, float at, Color color)
        {
            var marker = UIFactory.Panel(name, bar, color);
            UIFactory.Pin(marker.rectTransform, new Vector2(0.5f, 0.5f), 0, 0, 2, 13);
            marker.rectTransform.anchorMin = marker.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(at), 0.5f);
        }

        private static BufferedText Stat(Transform parent, Icon icon, string label, float x, float y, Color color)
        {
            UIFactory.Place(UIFactory.Glyph(label + "Icon", parent, icon, UIFactory.LabelColor).rectTransform, x, y + 3, 16, 16);
            var l = UIFactory.Text(label + "Label", parent, 13, UIFactory.LabelColor, TextAlignmentOptions.MidlineLeft, label);
            UIFactory.Place(l.rectTransform, x + 23, y, 60, 22);
            var v = new BufferedText(UIFactory.Display(label, parent, 16.5f, color, TextAlignmentOptions.MidlineLeft));
            UIFactory.Place(v.Target.rectTransform, x + 84, y, 100, 22);
            v.Target.textWrappingMode = TextWrappingModes.NoWrap;
            return v;
        }

        public void Refresh(SimulationService sim, float time)
        {
            var cfg = sim.Config.shells[_shell];
            var s = sim.State.shells[_shell];
            double risk = sim.GetRisk(_shell);
            bool selected = sim.State.selectedShell == _shell;

            var name = _name.Begin().Append("<b>").Append(cfg.name).Append("</b>");
            if (!ScreenLayout.Touch) name.Append(" <size=13><color=#8AA0C0>[").AppendInt(_shell + 1).Append("]</color></size>");
            _name.Commit();
            if (_targetIcon.enabled != selected) _targetIcon.enabled = selected;
            bool auto = sim.AutoLaunchActive && sim.State.autoLaunchShell == _shell;
            if (_autoIcon.enabled != auto) _autoIcon.enabled = auto;
            if (auto) Set(_autoIcon, sim.GetAutoLaunchStatus() >= AutoLaunchStatus.NeedsMoney ? UIFactory.Amber : UIFactory.Green);

            double pressure = sim.GetPressure(_shell), premium = sim.GetHotPremium(_shell);
            Color statusColor;
            var st = _status.Begin();
            if (s.runaway) { st.Append("<b>RUNAWAY</b>"); statusColor = UIFactory.Red; }
            else if (pressure >= sim.Config.pressureWarning) { st.Append("<b>CRITICAL</b>"); statusColor = UIFactory.Red; }
            else if (premium > 0) { st.Append("<b>HOT +").AppendPercent(premium).Append("</b>"); statusColor = UIFactory.Amber; }
            else if (risk >= ViewColors.CrowdedRisk) { st.Append("<b>CROWDED</b>"); statusColor = UIFactory.Gold; }
            else { st.Append("<b>STABLE</b>"); statusColor = UIFactory.Green; }
            _status.Commit();
            if (_accent.color != statusColor)
            {
                _status.Target.color = _accent.color = statusColor;
                _statusBg.color = UIFactory.Alpha(statusColor, 0.16f);
                _wash.color = UIFactory.Alpha(statusColor, 0.10f);
            }

            var sa = _sats.Begin().AppendInt(sim.GetSatelliteCount(_shell));
            int inFlight = sim.GetInFlightCount(_shell);
            if (inFlight > 0) sa.Append(" <size=13><color=#FFD27A>+").AppendInt(inFlight).Append("</color></size>");
            _sats.Commit();

            _income.Begin().Append("+$").AppendNumber(sim.GetShellIncome(_shell) * sim.SustainabilityMultiplier).Append("/s");
            _income.Commit();

            // Tracked = big objects with known orbits (stages, dead buses, fragments); small = untracked cloud.
            _debris.Begin().AppendInt(sim.GetTrackedDebris(_shell)).Append(" <size=13><color=#8AA0C0>+")
                .AppendNumber(System.Math.Floor(sim.GetUntrackedDebris(_shell))).Append("</color></size>");
            _debris.Commit();

            // Cascade pressure: how close debris is to breeding debris on its own (100% = runaway).
            Color pc = s.runaway || pressure >= sim.Config.pressureWarning ? UIFactory.Red : pressure >= 0.5 ? UIFactory.Gold : UIFactory.Green;
            _pressure.Set((float)pressure, pc, Mathf.InverseLerp(0.4f, 1f, (float)pressure));
            _pressure.Value.Begin().AppendPercent(System.Math.Min(pressure, 9.99));
            _pressure.Value.Commit();

            var r = _riskText.Begin();
            // Small debris that sweepers and the Ground Laser take away, and what the laser costs.
            double cleanup = sim.GetEffectiveCleanupRate(_shell), spend = sim.GetAutoCleanSpendRate(_shell);
            if (cleanup >= 0.05) r.Append("<color=#4FD8FF>-").AppendFixed1(cleanup).Append("/s</color>  ");
            if (spend >= 0.05) r.Append("<color=#FFB36B>-$").AppendNumber(spend).Append("/s</color>  ");
            else if (sim.IsCleanupUnpaid(_shell)) r.Append("<color=#FFB36B>laser unpaid</color>  ");
            r.Append("<b><color=#EAF2FC>");
            AppendLosses(r, sim, risk);
            r.Append("</color></b>");
            _riskText.Commit();

            var l = _launch.Begin();
            l.Append("Launch <b><color=#FFD27A>$").AppendNumber(sim.GetLaunchCost(_shell)).Append("</color></b>  ·  each earns <b><color=#5CF0AE>$")
             .AppendNumber(cfg.incomePerSatellite * sim.IncomeMultiplier * (1 + premium) * sim.GetIncomeFactor(_shell, sim.State.selectedFamily, sim.State.launchMods)).Append("/s</color></b>");
            _launch.Commit();

            double calls = sim.GetCloseCallsPerMinute(_shell);
            var c = _calls.Begin();
            if (calls >= 0.05) c.AppendFixed1(calls).Append(" near misses/min");
            else c.Append("No near misses");
            if (s.satellitesLost > 0) c.Append("  ·  <color=#FF8A7A>").AppendInt(s.satellitesLost).Append(" lost</color>");
            int ships = sim.GetShipCount(_shell), coming = sim.GetShipsInFlight(_shell);
            if (ships + coming > 0)
            {
                c.Append("  ·  <color=#5CF0AE>").AppendInt(ships);
                if (coming > 0) c.Append("<color=#FFD27A>+").AppendInt(coming).Append("</color>");
                c.Append(ships + coming == 1 ? " ship</color>" : " ships</color>");
            }
            _calls.Commit();

            Color riskColor = ViewColors.Risk(risk);
            if (s.runaway) riskColor = Color.Lerp(riskColor, Color.white, 0.35f * (0.5f + 0.5f * Mathf.Sin(time * 8f)));
            _risk.Set(Mathf.Max(0.02f, (float)risk));
            _risk.Color = riskColor;

            Color bg = selected ? UIFactory.SelectedRowColor : UIFactory.RowColor;
            Color border = selected ? UIFactory.Cyan : UIFactory.LineColor, glow = selected ? UIFactory.Alpha(UIFactory.Cyan, 0.42f) : UIFactory.Clear;
            if (s.runaway)
            {
                float beat = 0.5f + 0.5f * Mathf.Sin(time * 5f);
                bg = Color.Lerp(bg, new Color(0.5f, 0.07f, 0.07f, 0.9f), beat);
                glow = UIFactory.Alpha(UIFactory.Red, 0.3f + 0.4f * beat);
            }
            Set(_background, bg);
            Set(_border, border);
            Set(_glow, glow);
        }

        /// <summary>What small debris costs the band: "1 loss / 4 min". An empty band shows the odds a satellite there would face.</summary>
        private void AppendLosses(CharBuffer b, SimulationService sim, double risk)
        {
            double perMinute = sim.GetSmallDebrisLossesPerMinute(_shell);
            if (sim.GetSatelliteCount(_shell) == 0) b.AppendPercent(risk);
            else if (perMinute < 1 / 30.0) b.Append("losses rare");
            else if (perMinute < 1 / 1.5) b.Append("1 loss / ").AppendInt((long)System.Math.Round(1 / perMinute)).Append(" min");
            else b.AppendFixed1(perMinute).Append(" losses/min");
        }

        private static void Set(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }
    }
}
