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
        /// <summary>Height of the whole panel; the caller provides the heading in the top <see cref="Top"/> units.</summary>
        public const float Height = 552f;
        private const float Top = 54f, Pad = 16f, RowH = 60f, RepeatDelay = 0.35f, RepeatInterval = 0.06f;
        private const double Deg = System.Math.PI / 180;

        private readonly GameController _controller;
        private readonly RectTransform _root;
        private readonly BufferedText[] _values = new BufferedText[5], _notes = new BufferedText[5];
        private readonly BufferedText _status, _launchLabel;
        private readonly Button _launchButton, _windowButton;
        private readonly Image _launchCooldown;
        private float _repeatTimer;
        private KeyCode _repeatKey;

        private SimulationService Sim => _controller.Sim;

        private static readonly string[] Labels = { "TARGET", "LAUNCH", "PLANE", "COAST", "APOGEE" };
        private static readonly string[] Keys = { "Tab", "[ ]", "; '", ", .", "- ="};

        private static readonly string[] Help =
        {
            "Which asteroid to go for. They fall in every minute or so and leave after a few.",
            "When to launch. The launch site turns with the Earth, so timing sets the orbit's plane.",
            "Tilt of the orbit. The site's latitude is the lowest you can fly; past 90° flies against the Earth's spin.",
            "Wait in the parking orbit before the transfer burn. Moves where the highest point is.",
            "Highest point of the transfer. Longer climbs take longer."
        };

        /// <summary>Fills <paramref name="panel"/> (<paramref name="width"/> wide) below its heading.</summary>
        public RecoveryPanel(RectTransform panel, float width, GameController controller)
        {
            _controller = controller;
            _root = panel;
            float inner = width - Pad * 2;

            for (int row = 0; row < 5; row++)
            {
                int r = row;
                var strip = UIFactory.Panel("Row " + Labels[row], _root, UIFactory.SegmentColor, UITheme.Plate(UITheme.Cut.Small), true);
                UIFactory.Place(strip.rectTransform, Pad, Top + row * (RowH + 5), inner, RowH);
                Tip.Attach(strip, Tip.Side.Left, () => "<b>" + Labels[r] + "</b>  " + Tip.Dim(Keys[r]) + "\n" + Help[r] + "\n" + Tip.Dim("Shift: big steps. Hold to repeat."));
                var label = UIFactory.Text("Label", strip.transform, 13.5f, UIFactory.TextColor, TextAlignmentOptions.TopLeft,
                    "<b>" + Labels[row] + "</b> <size=12><color=#8AA0C0>" + Keys[row] + "</color></size>");
                UIFactory.Place(label.rectTransform, 10, 6, 110, 18);
                var note = UIFactory.Text("Note", strip.transform, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight);
                note.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Place(note.rectTransform, 110, 7, inner - 120, 18);
                _notes[row] = new BufferedText(note, 128);
                StepButton(strip.transform, r, "<<", 6, -1, true);
                StepButton(strip.transform, r, "<", 41, -1, false);
                var value = UIFactory.Text("Value", strip.transform, 15.5f, UIFactory.TextColor, TextAlignmentOptions.Center);
                value.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Place(value.rectTransform, 76, 28, inner - 152, 26);
                _values[row] = new BufferedText(value, 256);
                StepButton(strip.transform, r, ">", inner - 74, 1, false);
                StepButton(strip.transform, r, ">>", inner - 39, 1, true);
            }

            float y = Top + 5 * (RowH + 5) + 6;
            _status = new BufferedText(UIFactory.Text("Status", _root, 14.5f, UIFactory.TextColor), 384);
            UIFactory.Place(_status.Target.rectTransform, Pad + 4, y, inner - 8, 58);

            _windowButton = UIFactory.Button("FindWindow", _root, UIFactory.Hex(0x1E4E70, 0.85f), () => _controller.FindRecoveryWindow(), out var wbg);
            UIFactory.Border(wbg, UIFactory.Alpha(UIFactory.Cyan, 0.7f));
            UIFactory.Place(wbg.rectTransform, Pad, Height - Pad - 48 - 6 - 34, inner, 34);
            var wt = UIFactory.Display("Label", wbg.transform, 15, Color.white, TextAlignmentOptions.Center, "<b>FIND WINDOW</b> <size=12>[N]</size>");
            UIFactory.Stretch(wt.rectTransform, 2, 2, 2, 2);
            Tip.Attach(wbg, Tip.Side.Left, () => "Sets the best launch time in the next Earth turn, for your plane, coast and apogee.");

            _launchButton = UIFactory.Button("LaunchRecovery", _root, UIFactory.Amber, () => _controller.LaunchRecovery(), out var lbg);
            UIFactory.Shade(lbg, new Color(1.25f, 1.25f, 1.25f), new Color(0.88f, 0.7f, 0.55f));
            UIFactory.Place(lbg.rectTransform, Pad, Height - Pad - 48, inner, 48);
            _launchCooldown = UIFactory.Cover(lbg.transform, UIFactory.Hex(0x1A0D04, 0.72f));
            UIFactory.Border(lbg, UIFactory.Hex(0xFFE0A8, 0.8f));
            var lt = UIFactory.Display("Label", lbg.transform, 16, UIFactory.Ink, TextAlignmentOptions.Center);
            UIFactory.Stretch(lt.rectTransform, 4, 2, 4, 2);
            _launchLabel = new BufferedText(lt);
            Tip.Attach(lbg, Tip.Side.Left, () => "A hit pays the reward and sweeps small debris from the asteroid's band. A miss deorbits the ship.");
        }

        private void StepButton(Transform strip, int row, string text, float x, int dir, bool coarse)
        {
            UIFactory.Button(text, strip, UIFactory.Hex(0x1C3454, 0.9f), () => Step(row, dir, coarse), out var bg);
            UIFactory.Border(bg, UIFactory.LineColor);
            UIFactory.Place(bg.rectTransform, x, 28, 33, 26);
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

        // ------------------------------------------------------------------ per frame

        public void Update(float dt)
        {
            if (!_controller.RecoveryMode) return;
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
            if (!_controller.RecoveryMode) return;
            var sim = Sim;
            var cfg = sim.Config;
            var state = sim.State;
            double now = state.simTime;
            bool has = _controller.TryGetRecoveryTarget(out var a);

            var v = _values[0].Begin();
            var n = _notes[0].Begin();
            if (!has) v.Append(state.asteroids.Count == 0 ? "<color=#8AA0C0>None in the sky yet</color>" : "<color=#8AA0C0>None</color>");
            else
            {
                v.Append("<b>#").AppendInt(a.id).Append("  <color=#FFD27A>$").AppendNumber(sim.GetRecoveryPayout(a)).Append("</color></b>  <size=12.5><color=#8AA0C0>");
                if (now < a.arrival) v.Append("here in ").AppendFixed1(a.arrival - now).Append('s');
                else v.AppendInt((long)(a.departure - now)).Append("s left");
                v.Append("</color></size>");
                n.Append(cfg.shells[sim.BandOf(a.orbit.a)].name).Append(' ').AppendInt((long)((a.orbit.a - cfg.earthRadius) * 6371)).Append(" km  ·  ")
                 .AppendInt(state.asteroids.Count).Append(" in sky");
            }
            _values[0].Commit();
            _notes[0].Commit();

            double launchIn = System.Math.Max(0, _controller.RecoveryLaunchAt - now);
            var t = _values[1].Begin();
            if (launchIn <= 0.05) t.Append("<b>NOW</b>");
            else t.Append("<b>T-").AppendFixed1(launchIn).Append("s</b>");
            _values[1].Commit();

            double inc = _controller.RecoveryInclination / Deg;
            _values[2].Begin().Append("<b>").AppendFixed1(inc).Append("°</b>").Append(inc > 90 ? "  <size=12.5><color=#8AA0C0>retrograde</color></size>" : "");
            _values[2].Commit();
            n = _notes[2].Begin();
            if (has) n.Append("asteroid ").AppendFixed1(a.orbit.i / Deg).Append("°");
            _notes[2].Commit();

            double coast = _controller.RecoveryCoast, period = sim.ParkingPeriod;
            _values[3].Begin().Append("<b>").AppendFixed1(coast).Append("s</b>");
            _values[3].Commit();
            _notes[3].Begin().AppendInt((long)(coast / period * 360)).Append("° round the parking orbit");
            _notes[3].Commit();

            double apo = _controller.RecoveryApogee;
            _values[4].Begin().Append("<b>").AppendInt((long)((apo - cfg.earthRadius) * 6371)).Append(" km</b>  <size=12.5><color=#8AA0C0>")
                .Append(cfg.shells[sim.BandOf(apo)].name).Append("</color></size>");
            _values[4].Commit();
            n = _notes[4].Begin();
            if (has) n.Append("asteroid ").AppendInt((long)((a.orbit.Periapsis - cfg.earthRadius) * 6371)).Append('-').AppendInt((long)((a.orbit.Apoapsis - cfg.earthRadius) * 6371)).Append(" km");
            _notes[4].Commit();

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
                    s.Append(flight != null ? "<b>Ship en route</b>  " : "").Append(hit ? "<color=#5CF0AE><b>ON TARGET</b> passes at " : "<color=#FF9C6B><b>MISS</b> passes at ")
                     .AppendInt((long)(miss * 6371)).Append(" km</color> in ").AppendFixed1(System.Math.Max(0, tMin - now))
                     .Append("s  <color=#8AA0C0>(needs ").AppendInt((long)(range * 6371)).Append(")</color>");
                    if (flight == null && !double.IsInfinity(_controller.RecoveryWindowMiss))
                        s.Append("\n<size=12.5><color=#8AA0C0>Best window: ").AppendInt((long)(_controller.RecoveryWindowMiss * 6371))
                         .Append(" km. Too far? Change plane, coast or apogee, then search again.</color></size>");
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
                lb.Append("</size>");
            }
            _launchLabel.Commit();
        }
    }
}
