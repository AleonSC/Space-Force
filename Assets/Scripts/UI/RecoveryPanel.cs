using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Asteroid mining: shows the asteroid, offers two ready-made flights to it (the cheapest and the fastest) and one
    /// button to send a ship. Everything else happens by itself: the ship waits for its launch window, flies there,
    /// loads ore and lands with the money. While a ship is out, the panel follows it instead.
    /// </summary>
    public sealed class RecoveryPanel
    {
        /// <summary>Height of the whole panel; the caller provides the heading in the top <see cref="Top"/> units.</summary>
        public const float Height = 280f;
        private const float Top = 56f, Pad = 16f, FlightTop = Top + 68f, CardH = 78f;

        private readonly float _barWidth;
        private readonly GameController _controller;
        private readonly RectTransform _root;
        private readonly BufferedText _target, _status, _sendLabel;
        private readonly BufferedText[] _cardText = new BufferedText[2];
        private readonly Image[] _cards = new Image[2], _cardBorders = new Image[2];
        private readonly GameObject _pickGroup, _trackGroup, _arrows;
        private readonly BufferedText _trackText;
        private readonly RectTransform _progress;
        private readonly Button _send;
        private readonly Image _sendCooldown;

        private SimulationService Sim => _controller.Sim;

        /// <summary>Fills <paramref name="panel"/> (<paramref name="width"/> wide) below its heading.</summary>
        public RecoveryPanel(RectTransform panel, float width, GameController controller)
        {
            _controller = controller;
            _root = panel;
            float inner = width - Pad * 2;
            _barWidth = inner - 8;

            // The asteroid (arrows appear when there is more than one).
            var strip = UIFactory.Plate("Target", _root, UIFactory.SegmentColor);
            UIFactory.Place(strip.rectTransform, Pad, Top, inner, 58);
            _target = new BufferedText(UIFactory.Text("Text", strip.transform, 15.5f, UIFactory.TextColor, TextAlignmentOptions.Center), 384);
            UIFactory.Stretch(_target.Target.rectTransform, 44, 2, 44, 2);
            var arrows = UIFactory.Rect("Arrows", strip.transform);
            UIFactory.Stretch(arrows);
            _arrows = arrows.gameObject;
            Arrow(arrows, "<", 8, -1);
            Arrow(arrows, ">", inner - 41, 1);

            _status = new BufferedText(UIFactory.Text("Status", _root, 15, UIFactory.DimTextColor, TextAlignmentOptions.Center), 256);
            UIFactory.Place(_status.Target.rectTransform, Pad, FlightTop, inner, 100);

            // Pick a flight.
            var pick = UIFactory.Rect("Pick", _root);
            UIFactory.Place(pick, Pad, FlightTop, inner, Height - FlightTop);
            _pickGroup = pick.gameObject;
            float cardW = (inner - 10) / 2;
            for (int i = 0; i < 2; i++)
            {
                var priority = (MissionPriority)i;
                UIFactory.Button("Flight " + i, pick, UIFactory.SegmentColor, () => { _controller.RecoveryPriority = priority; GameAudioClick(); }, out _cards[i]);
                UIFactory.Place(_cards[i].rectTransform, i * (cardW + 10), 0, cardW, CardH);
                _cardBorders[i] = UIFactory.Border(_cards[i], UIFactory.LineColor);
                var text = UIFactory.Text("Text", _cards[i].transform, 14, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft);
                UIFactory.Stretch(text.rectTransform, 11, 4, 2, 4);
                _cardText[i] = new BufferedText(text, 256);
            }

            _send = UIFactory.Button("SendShip", pick, UIFactory.Amber, () => _controller.LaunchRecovery(), out var bg);
            UIFactory.Shade(bg, new Color(1.25f, 1.25f, 1.25f), new Color(0.88f, 0.7f, 0.55f));
            UIFactory.Place(bg.rectTransform, 0, CardH + 10, inner, 50);
            _sendCooldown = UIFactory.Cover(bg.transform, UIFactory.Hex(0x1A0D04, 0.72f));
            UIFactory.Border(bg, UIFactory.Hex(0xFFE0A8, 0.8f));
            var label = UIFactory.Display("Label", bg.transform, 18, UIFactory.Ink, TextAlignmentOptions.Center);
            UIFactory.Stretch(label.rectTransform, 4, 2, 4, 2);
            _sendLabel = new BufferedText(label, 192);

            // Follow the ship.
            var track = UIFactory.Rect("Track", _root);
            UIFactory.Place(track, Pad, FlightTop, inner, Height - FlightTop);
            _trackGroup = track.gameObject;
            _trackText = new BufferedText(UIFactory.Text("Text", track, 17, UIFactory.TextColor, TextAlignmentOptions.Center), 256);
            UIFactory.Place(_trackText.Target.rectTransform, 0, 10, inner, 70);
            var bar = UIFactory.Panel("Bar", track, UIFactory.TrackColor, UITheme.Pill);
            UIFactory.Place(bar.rectTransform, 4, 96, _barWidth, 8);
            _progress = UIFactory.Panel("Fill", bar.transform, UIFactory.Gold, UITheme.Pill).rectTransform;
            UIFactory.Place(_progress, 0, 0, 8, 8);
        }

        private void Arrow(RectTransform parent, string text, float x, int dir)
        {
            UIFactory.Button(text, parent, UIFactory.Hex(0x1C3454, 0.9f), () => _controller.CycleRecoveryTarget(dir), out var bg);
            UIFactory.Border(bg, UIFactory.LineColor);
            UIFactory.Place(bg.rectTransform, x, 12, 33, 34);
            var t = UIFactory.Display("Label", bg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center, text);
            UIFactory.Stretch(t.rectTransform);
        }

        private static void GameAudioClick() => View.GameAudio.Play(View.Sfx.Click, 0.5f);

        // ------------------------------------------------------------------ per frame

        public void Update(float dt)
        {
            if (!_controller.RecoveryMode) return;
            if (GameInput.Down(KeyCode.Tab)) _controller.CycleRecoveryTarget(1);
            if (GameInput.Down(KeyCode.N))
                _controller.RecoveryPriority = _controller.RecoveryPriority == MissionPriority.Cheapest ? MissionPriority.Fastest : MissionPriority.Cheapest;
            if (GameInput.Down(KeyCode.Return) || GameInput.Down(KeyCode.KeypadEnter)) _controller.LaunchRecovery();

            var sim = Sim;
            double duration = sim.GetLaunchCooldownDuration();
            UIFactory.SetCover(_sendCooldown, duration > 0 ? (float)(sim.State.launchCooldown / duration) : 0);
            bool ready = sim.CanLaunchMission(_controller.RecoveryPlan);
            if (_send.interactable != ready) _send.interactable = ready;
        }

        // ------------------------------------------------------------------ 10 Hz text

        public void Refresh()
        {
            if (!_controller.RecoveryMode) return;
            var sim = Sim;
            var state = sim.State;
            double now = state.simTime;
            bool has = _controller.TryGetRecoveryTarget(out var a);
            var ship = has ? sim.GetMission(a.id) : null;
            bool plan = has && ship == null && _controller.RecoveryPlan != null;
            Show(_arrows, state.asteroids.Count > 1);
            Show(_pickGroup, plan);
            Show(_trackGroup, ship != null);
            Show(_status.Target.gameObject, ship == null && !plan);

            var t = _target.Begin();
            if (!has) t.Append("<color=#8AA0C0>No asteroid near the Earth right now</color>");
            else
            {
                t.Append("<b>");
                AppendSize(t, a.diameter);
                t.Append(" asteroid</b>");
                if (!a.mined) t.Append("   <color=#FFD27A>ore $").AppendNumber(ship != null ? ship.payout : sim.GetOreValue(a)).Append("</color>");
                t.Append("\n<size=13><color=#8AA0C0>");
                AppendKm(t, a.orbit.Periapsis);
                t.Append(" - ");
                AppendKm(t, a.orbit.Apoapsis);
                t.Append(" km up  ·  ");
                if (now < a.arrival) t.Append("arrives in ").AppendClock(a.arrival - now);
                else if (now < a.departure) t.Append("leaves in ").AppendClock(a.departure - now);
                else t.Append("leaving");
                t.Append("</color></size>");
            }
            _target.Commit();

            if (ship != null) RefreshShip(ship, now);
            else if (plan) RefreshFlights(state, now);
            else
            {
                var s = _status.Begin();
                if (!has)
                {
                    if (state.asteroids.Count < sim.Config.maxAsteroids) s.Append("Next one expected in ").AppendClock(state.asteroidTimer);
                    s.Append("\n<size=13><color=#8AA0C0>Asteroids are rare. Bigger ones carry more ore.</color></size>");
                }
                else if (a.mined) s.Append("<color=#5CF0AE>Mined out: its ore is yours</color>");
                else s.Append("<color=#FF9C6B>No flight can reach it before it leaves</color>");
                _status.Commit();
            }
        }

        /// <summary>The two flights on offer and the send button.</summary>
        private void RefreshFlights(GameState state, double now)
        {
            for (int i = 0; i < 2; i++)
            {
                bool on = (int)_controller.RecoveryPriority == i;
                Set(_cards[i], on ? UIFactory.SegmentOnColor : UIFactory.SegmentColor);
                Set(_cardBorders[i], on ? UIFactory.Cyan : UIFactory.LineColor);
                var plan = _controller.GetPlan((MissionPriority)i);
                var c = _cardText[i].Begin();
                c.Append(i == 0 ? "<b>CHEAPEST</b>" : "<b>FASTEST</b>");
                if (plan != null)
                {
                    c.Append(state.money >= plan.cost ? "  <color=#FFD27A><b>$" : "  <color=#FF7A7A><b>$").AppendNumber(plan.cost)
                     .Append("</b></color>\n<size=13>home in <b>").AppendClock(plan.flight.landTime - now)
                     .Append("</b>\n<color=#8AA0C0>lifts off in ").AppendClock(plan.flight.t0 - now).Append("</color></size>");
                }
                _cardText[i].Commit();
            }
            var pick = _controller.RecoveryPlan;
            var s = _sendLabel.Begin();
            if (state.money >= pick.cost) s.Append("<b>SEND SHIP</b>").Append(ScreenLayout.Touch ? "" : "  <size=14>[Enter]</size>");
            else s.Append("<b>SEND SHIP</b>  <size=14><color=#FFE3D6>needs $").AppendNumber(pick.cost).Append("</color></size>");
            _sendLabel.Commit();
        }

        /// <summary>Where the ship is on its round trip.</summary>
        private void RefreshShip(LaunchRecord l, double now)
        {
            var s = _trackText.Begin();
            if (now < l.t0) s.Append("<b>Ship on the pad</b>\n<size=14><color=#8AA0C0>lifts off in ").AppendClock(l.t0 - now);
            else if (now < l.arrivalTime) s.Append("<b>Flying to the asteroid</b>\n<size=14><color=#8AA0C0>gets there in ").AppendClock(l.arrivalTime - now);
            else if (now < l.leaveTime) s.Append("<b>Loading ore</b>\n<size=14><color=#8AA0C0>leaves in ").AppendClock(l.leaveTime - now);
            else s.Append("<b>Bringing the ore home</b>\n<size=14><color=#8AA0C0>lands in ").AppendClock(l.landTime - now);
            s.Append("</color></size>\n<size=14><color=#5CF0AE>pays $").AppendNumber(l.payout);
            if (now < l.leaveTime) s.Append("</color><color=#8AA0C0>, home in ").AppendClock(l.landTime - now);
            s.Append("</color></size>");
            _trackText.Commit();
            double from = System.Math.Min(l.t0, now), done = (now - from) / System.Math.Max(1, l.landTime - from);
            _progress.sizeDelta = new Vector2(Mathf.Lerp(8f, _barWidth, Mathf.Clamp01((float)done)), 8);
        }

        /// <summary>"450 m" or "2.3 km".</summary>
        public static void AppendSize(CharBuffer b, double metres)
        {
            if (metres < 1000) b.AppendInt((long)metres).Append(" m");
            else b.AppendFixed1(metres / 1000).Append(" km");
        }

        private static void AppendKm(CharBuffer b, double radius) => b.AppendNumber(Orbital.Physics.PhysicsConstants.AltitudeKm(radius));

        private static void Show(GameObject go, bool on)
        {
            if (go.activeSelf != on) go.SetActive(on);
        }

        private static void Set(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }
    }
}
