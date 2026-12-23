using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Recovery mission planner: pick an asteroid, then shape the recovery ship's flight with four settings
    /// (launch time, orbit inclination, parking-orbit coast, transfer apoapsis) while the preview shows how close
    /// the ship will pass. Every setting has fine (&lt; &gt;) and coarse (&lt;&lt; &gt;&gt;) buttons and keys
    /// (Shift = coarse; hold to repeat).
    /// </summary>
    public sealed class RecoveryPanel
    {
        public const float Width = 600f, Height = 350f;
        private const float RowH = 38f, RepeatDelay = 0.35f, RepeatInterval = 0.06f;
        private const double Deg = System.Math.PI / 180;

        private readonly GameController _controller;
        private readonly RectTransform _root;
        private readonly BufferedText[] _values = new BufferedText[5];
        private readonly BufferedText _status, _launchLabel;
        private readonly Button _launchButton, _windowButton;
        private readonly Image _launchCooldown;
        private float _repeatTimer;
        private KeyCode _repeatKey;

        private SimulationService Sim => _controller.Sim;

        private static readonly string[] Labels = { "TARGET", "LAUNCH", "PLANE", "COAST", "APOGEE" };
        private static readonly string[] Keys = { "Tab", "[ ]", "; '", ", .", "- ="};

        /// <summary>Anchored to the bottom-right of the screen, <paramref name="right"/> px in and <paramref name="bottom"/> px up.</summary>
        public RecoveryPanel(RectTransform parent, GameController controller, float right, float bottom)
        {
            _controller = controller;
            _root = UIFactory.Glass("RecoveryPanel", parent).rectTransform;
            UIFactory.Pin(_root, new Vector2(1, 0), -right, bottom, Width, Height);

            UIFactory.Place(UIFactory.Glyph("Icon", _root, Icon.Asteroid, UIFactory.Gold).rectTransform, 18, 13, 20, 20);
            var title = UIFactory.Label("Title", _root, "ASTEROID RECOVERY", 14);
            title.color = UIFactory.TextColor;
            UIFactory.Place(title.rectTransform, 48, 14, 220, 20);
            var hint = UIFactory.Text("Hint", _root, 13, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "steer until the gap turns green  ·  [M] closes");
            UIFactory.Place(hint.rectTransform, 260, 15, Width - 276, 20);

            for (int row = 0; row < 5; row++)
            {
                float y = 42 + row * (RowH + 4);
                var strip = UIFactory.Plate("Row", _root, UIFactory.SegmentColor);
                UIFactory.Place(strip.rectTransform, 14, y, Width - 28, RowH);
                var label = UIFactory.Text("Label", _root, 14, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft,
                    "<b>" + Labels[row] + "</b> <size=12><color=#8AA0C0>" + Keys[row] + "</color></size>");
                UIFactory.Place(label.rectTransform, 26, y, 84, RowH);
                int r = row;
                StepButton(r, "<<", 108, y, -1, true);
                StepButton(r, "<", 144, y, -1, false);
                var value = UIFactory.Text("Value", _root, 15.5f, UIFactory.TextColor, TextAlignmentOptions.Center);
                value.lineSpacing = -8;
                UIFactory.Place(value.rectTransform, 180, y, Width - 180 - 90, RowH);
                _values[row] = new BufferedText(value, 256);
                StepButton(r, ">", Width - 86, y, 1, false);
                StepButton(r, ">>", Width - 50, y, 1, true);
            }

            _status = new BufferedText(UIFactory.Text("Status", _root, 15, UIFactory.TextColor), 384);
            UIFactory.Place(_status.Target.rectTransform, 20, 254, Width - 40, 36);

            _windowButton = UIFactory.Button("FindWindow", _root, UIFactory.Hex(0x1E4E70, 0.85f), () => _controller.FindRecoveryWindow(), out var wbg);
            UIFactory.Border(wbg, UIFactory.Alpha(UIFactory.Cyan, 0.7f));
            UIFactory.Place(wbg.rectTransform, 14, Height - 58, 192, 44);
            var wt = UIFactory.Display("Label", wbg.transform, 15, Color.white, TextAlignmentOptions.Center,
                "<b>FIND WINDOW</b> <size=12>[N]</size>\n<size=11.5>best launch time for this plane</size>");
            UIFactory.Stretch(wt.rectTransform, 2, 2, 2, 2);

            _launchButton = UIFactory.Button("LaunchRecovery", _root, UIFactory.Amber, () => _controller.LaunchRecovery(), out var lbg);
            UIFactory.Shade(lbg, new Color(1.25f, 1.25f, 1.25f), new Color(0.88f, 0.7f, 0.55f));
            UIFactory.Place(lbg.rectTransform, 216, Height - 58, Width - 230, 44);
            _launchCooldown = UIFactory.Cover(lbg.transform, UIFactory.Hex(0x1A0D04, 0.72f));
            UIFactory.Border(lbg, UIFactory.Hex(0xFFE0A8, 0.8f));
            var lt = UIFactory.Display("Label", lbg.transform, 16, UIFactory.Ink, TextAlignmentOptions.Center);
            UIFactory.Stretch(lt.rectTransform, 4, 2, 4, 2);
            _launchLabel = new BufferedText(lt);

            _root.gameObject.SetActive(false);
        }

        private void StepButton(int row, string text, float x, float y, int dir, bool coarse)
        {
            UIFactory.Button(text, _root, UIFactory.Hex(0x1C3454, 0.9f), () => Step(row, dir, coarse), out var bg);
            UIFactory.Border(bg, UIFactory.LineColor);
            UIFactory.Place(bg.rectTransform, x, y + 4, 33, RowH - 8);
            var t = UIFactory.Display("Label", bg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center, text);
            UIFactory.Stretch(t.rectTransform);
        }

        /// <summary>One step of a setting: fine, or coarse (5-10x).</summary>
        private void Step(int row, int dir, bool coarse)
        {
            var c = _controller;
            switch (row)
            {
                case 0: c.CycleRecoveryTarget(dir); break;
                case 1: c.NudgeRecoveryLaunch(dir * (coarse ? 5.0 : 0.2)); break;
                case 2: c.NudgeRecoveryInclination(dir * (coarse ? 5.0 : 0.5) * Deg); break;
                case 3: c.NudgeRecoveryCoast(dir * Sim.ParkingPeriod * (coarse ? 1.0 / 12 : 1.0 / 120)); break;
                case 4: c.NudgeRecoveryApogee(System.Math.Pow(coarse ? 1.05 : 1.005, dir)); break;
            }
        }

        public bool Visible => _root.gameObject.activeSelf;

        // ------------------------------------------------------------------ per frame

        public void Update(float dt)
        {
            bool open = _controller.RecoveryMode;
            if (Visible != open) _root.gameObject.SetActive(open);
            if (!open) return;
            HandleKeys(dt);
            var sim = Sim;
            double duration = sim.GetLaunchCooldownDuration();
            UIFactory.SetCover(_launchCooldown, duration > 0 ? (float)(sim.State.launchCooldown / duration) : 0);
            bool target = _controller.TryGetRecoveryTarget(out _);
            Set(_launchButton, target && !ShipEnRoute() && sim.CanLaunchRecovery(_controller.RecoveryApogee));
            Set(_windowButton, target);
        }

        private static void Set(Button b, bool on)
        {
            if (b.interactable != on) b.interactable = on;
        }

        private bool ShipEnRoute()
        {
            foreach (var l in Sim.State.launches)
                if (l.targetAsteroid == _controller.RecoveryTarget) return true;
            return false;
        }

        private void HandleKeys(float dt)
        {
            bool shift = GameInput.Held(KeyCode.LeftShift) || GameInput.Held(KeyCode.RightShift);
            if (GameInput.Down(KeyCode.Tab)) _controller.CycleRecoveryTarget(shift ? -1 : 1);
            if (GameInput.Down(KeyCode.N)) _controller.FindRecoveryWindow();
            if (GameInput.Down(KeyCode.Return) || GameInput.Down(KeyCode.KeypadEnter)) _controller.LaunchRecovery();
            Repeat(KeyCode.LeftBracket, 1, -1, shift, dt);
            Repeat(KeyCode.RightBracket, 1, 1, shift, dt);
            Repeat(KeyCode.Semicolon, 2, -1, shift, dt);
            Repeat(KeyCode.Quote, 2, 1, shift, dt);
            Repeat(KeyCode.Comma, 3, -1, shift, dt);
            Repeat(KeyCode.Period, 3, 1, shift, dt);
            Repeat(KeyCode.Minus, 4, -1, shift, dt);
            Repeat(KeyCode.Equals, 4, 1, shift, dt);
        }

        /// <summary>A step on key down, then repeated steps while the key stays held.</summary>
        private void Repeat(KeyCode key, int row, int dir, bool coarse, float dt)
        {
            if (GameInput.Down(key))
            {
                Step(row, dir, coarse);
                _repeatKey = key;
                _repeatTimer = RepeatDelay;
                return;
            }
            if (_repeatKey != key) return;
            if (!GameInput.Held(key)) { _repeatKey = KeyCode.None; return; }
            _repeatTimer -= dt;
            if (_repeatTimer > 0) return;
            _repeatTimer = RepeatInterval;
            Step(row, dir, coarse);
        }

        // ------------------------------------------------------------------ 10 Hz text

        public void Refresh()
        {
            if (!Visible) return;
            var sim = Sim;
            var cfg = sim.Config;
            var state = sim.State;
            double now = state.simTime;
            bool has = _controller.TryGetRecoveryTarget(out var a);

            var v = _values[0].Begin();
            if (!has) v.Append(state.asteroids.Count == 0 ? "<color=#8AA0C0>No asteroids yet - wait for one to fall in</color>" : "<color=#8AA0C0>None</color>");
            else
            {
                int band = sim.BandOf(a.orbit.a);
                v.Append("<b>Asteroid ").AppendInt(a.id).Append("</b>  ").Append(cfg.shells[band].name).Append(' ')
                 .AppendInt((long)((a.orbit.a - cfg.earthRadius) * 6371)).Append(" km  ")
                 .AppendFixed1(a.orbit.i / Deg).Append("°  <color=#FFD27A>$").AppendNumber(sim.GetRecoveryPayout(a)).Append("</color>\n<size=12><color=#8AA0C0>");
                if (now < a.arrival) v.Append("falling in, captured in ").AppendFixed1(a.arrival - now).Append('s');
                else v.Append("leaves in ").AppendInt((long)(a.departure - now)).Append('s');
                v.Append("  (").AppendInt(state.asteroids.Count).Append(" in sky)</color></size>");
            }
            _values[0].Commit();

            double launchIn = System.Math.Max(0, _controller.RecoveryLaunchAt - now);
            var t = _values[1].Begin();
            if (launchIn <= 0.05) t.Append("<b>NOW</b>");
            else t.Append("<b>T-").AppendFixed1(launchIn).Append("s</b>");
            t.Append("\n<size=12><color=#8AA0C0>the launch site turns with the Earth: timing sets the plane</color></size>");
            _values[1].Commit();

            double inc = _controller.RecoveryInclination / Deg;
            var p = _values[2].Begin();
            p.Append("<b>").AppendFixed1(inc).Append("°</b>");
            if (has) p.Append("  <size=13><color=#8AA0C0>asteroid ").AppendFixed1(a.orbit.i / Deg).Append("°</color></size>");
            p.Append("\n<size=12><color=#8AA0C0>").Append(inc > 90 ? "retrograde: flies against the Earth's spin"
                : "tilt of the orbit (the site's latitude is the lowest you can fly)").Append("</color></size>");
            _values[2].Commit();

            double coast = _controller.RecoveryCoast, period = sim.ParkingPeriod;
            var c = _values[3].Begin();
            c.Append("<b>").AppendFixed1(coast).Append("s</b>  <size=13><color=#8AA0C0>").AppendInt((long)(coast / period * 360)).Append("° round the parking orbit</color></size>")
             .Append("\n<size=12><color=#8AA0C0>wait before the transfer burn: moves where the apogee is</color></size>");
            _values[3].Commit();

            double apo = _controller.RecoveryApogee;
            var ap = _values[4].Begin();
            ap.Append("<b>").AppendInt((long)((apo - cfg.earthRadius) * 6371)).Append(" km</b>  <size=13><color=#8AA0C0>")
              .Append(cfg.shells[sim.BandOf(apo)].name);
            if (has) ap.Append(", asteroid ").AppendInt((long)((a.orbit.Periapsis - cfg.earthRadius) * 6371)).Append('-').AppendInt((long)((a.orbit.Apoapsis - cfg.earthRadius) * 6371)).Append(" km");
            ap.Append("</color></size>\n<size=12><color=#8AA0C0>highest point of the transfer: longer climbs take longer</color></size>");
            _values[4].Commit();

            var s = _status.Begin();
            LaunchRecord flight = null;
            if (has)
                foreach (var l in state.launches)
                    if (l.targetAsteroid == a.id) { flight = l; break; }
            if (has)
            {
                var l = flight ?? _controller.PlanRecovery();
                double miss = sim.PredictMiss(l, a, out double tMin);
                double range = sim.CaptureRange(a);
                if (double.IsInfinity(miss)) s.Append("<color=#FF9C6B>The ship's search ends before the asteroid is captured: launch later</color>");
                else
                {
                    bool hit = miss <= range;
                    s.Append(flight != null ? "<b>Ship en route</b>  " : "").Append(hit ? "<color=#5CF0AE><b>ON TARGET</b> " : "<color=#FF9C6B><b>MISS</b> ")
                     .Append("closest pass ").AppendInt((long)(miss * 6371)).Append(" km</color> (capture ").AppendInt((long)(range * 6371))
                     .Append(" km), in ").AppendFixed1(System.Math.Max(0, tMin - now)).Append('s');
                    if (flight == null && !double.IsInfinity(_controller.RecoveryWindowMiss))
                        s.Append("\n<size=12><color=#8AA0C0>last window search: best pass ").AppendInt((long)(_controller.RecoveryWindowMiss * 6371))
                         .Append(" km. Still far? Change the plane, coast or apogee and search again</color></size>");
                }
            }
            _status.Commit();

            double cost = sim.GetRecoveryCost(apo);
            var lb = _launchLabel.Begin();
            lb.Append("<b>LAUNCH RECOVERY</b> <size=13>[Enter]</size>  ")
              .Append(state.money >= cost ? "<color=#1C0F02>$" : "<color=#8E1000>$").AppendNumber(cost).Append("</color>");
            if (has)
            {
                lb.Append("\n<size=12>pays $").AppendNumber(sim.GetRecoveryPayout(a));
                if (sim.SustainabilityMultiplier < 0.995) lb.Append(" (x").AppendFixed1(sim.SustainabilityMultiplier).Append(" health)");
                double sweep = sim.GetRecoverySweep(a);
                if (sweep >= 1) lb.Append(", sweeps ").AppendNumber(sweep).Append(" debris");
                lb.Append(" - a miss deorbits the ship</size>");
            }
            _launchLabel.Commit();
        }
    }
}
