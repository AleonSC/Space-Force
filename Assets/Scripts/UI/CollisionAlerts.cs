using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Collision warnings: a short stack of cards above the dock, one per satellite that something large will hit, with
    /// the seconds left and what can be done about it (dodge, shield, pull the debris down). Both objects are marked in
    /// orbit. A card keeps its place until it is settled, so that it never moves away from under the pointer, and
    /// then says how it ended. Click a card to watch the satellite.
    /// </summary>
    public sealed class CollisionAlerts
    {
        private const int MaxCards = 3, MaxMarks = 6;
        private const float Height = 52f, Step = Height + 6f;
        private static float Width => ScreenLayout.Compact ? 508f : 600f;
        private const float RefreshInterval = 0.1f, OutcomeTime = 1.6f;
        /// <summary>Seconds left from which it is urgent.</summary>
        private const float Urgent = 6f;
        /// <summary>From the Moon the Earth is so small that the marks would all pile up in one place.</summary>
        private const float TooFar = 45f;

        private readonly GameController _controller;
        private readonly RectTransform _stack, _marksLayer;
        private readonly Card[] _cards = new Card[MaxCards];
        private readonly Mark[] _satellites = new Mark[MaxMarks], _threats = new Mark[MaxMarks];
        private readonly BufferedText _more;
        private long _cursor;
        private float _refresh, _sinceSound = 10f;

        private SimulationService Sim => _controller.Sim;

        public CollisionAlerts(RectTransform root, GameController controller)
        {
            _controller = controller;
            _marksLayer = UIFactory.Rect("CollisionMarks", root);
            UIFactory.Stretch(_marksLayer);
            _marksLayer.SetAsFirstSibling(); // over the scene, under the panels
            for (int i = 0; i < MaxMarks; i++)
            {
                _threats[i] = new Mark(_marksLayer, UIFactory.Amber);
                _satellites[i] = new Mark(_marksLayer, UIFactory.Red);
            }

            _stack = UIFactory.Pin(UIFactory.Rect("CollisionAlerts", root), new Vector2(0.5f, 0), 0, 0, Width, Step * MaxCards + 20);
            for (int i = 0; i < MaxCards; i++) _cards[i] = new Card(this, _stack, i * Step);
            _more = new BufferedText(UIFactory.Text("More", _stack, 13, UIFactory.Gold, TextAlignmentOptions.Bottom), 48);
            UIFactory.Pin(_more.Target.rectTransform, new Vector2(0.5f, 0), 0, Step * MaxCards, Width, 18);
            _cursor = controller.Sim.Events.Head;
        }

        /// <summary>Horizontal centre from the middle of the screen, and height of the lowest card above its bottom.</summary>
        public void MoveTo(float x, float bottom) => _stack.anchoredPosition = new Vector2(x, bottom);

        /// <summary>[D]: moves the satellite that is hit first, of those that can still dodge.</summary>
        public void DodgeSoonest()
        {
            var warnings = Sim.Warnings;
            if (warnings.Count == 0) return;
            for (int i = 0; i < warnings.Count; i++)
                if (_controller.Dodge(warnings[i].satellite.id)) return;
            GameAudio.Play(Sfx.Denied, 0.7f);
        }

        public void Update(float dt)
        {
            ReadOutcomes();
            var warnings = Sim.Warnings;
            _sinceSound += dt;

            // Settled ones first, then new ones into the lowest free place.
            foreach (var card in _cards)
                if (card.Open && !Find(card.Satellite, out _)) card.Settle();
            int waiting = 0;
            for (int i = 0; i < warnings.Count; i++)
            {
                int id = warnings[i].satellite.id;
                Card free = null;
                bool shown = false;
                foreach (var card in _cards)
                {
                    shown |= card.Open && card.Satellite == id;
                    if (free == null && !card.Busy) free = card;
                }
                if (shown) continue;
                if (free == null) { waiting++; continue; }
                free.Show(id);
                _refresh = 0;
                if (_sinceSound < 1.5f) continue;
                _sinceSound = 0;
                GameAudio.Play(Sfx.Warning, 0.55f);
            }

            _refresh -= dt;
            if (_refresh <= 0)
            {
                _refresh = RefreshInterval;
                foreach (var card in _cards)
                    if (card.Open && Find(card.Satellite, out int at)) card.Fill(warnings[at], at);
                var more = _more.Begin();
                if (waiting > 0) more.Append('+').AppendInt(waiting).Append(waiting == 1 ? " more warning" : " more warnings");
                _more.Commit();
            }
            foreach (var card in _cards) card.Update(dt);
            UpdateMarks();
        }

        private bool Find(int satellite, out int at)
        {
            var warnings = Sim.Warnings;
            for (at = 0; at < warnings.Count; at++)
                if (warnings[at].satellite.id == satellite) return true;
            return false;
        }

        /// <summary>How each warning ends is in the simulation's events.</summary>
        private void ReadOutcomes()
        {
            var events = Sim.Events;
            _cursor = events.ClampCursor(_cursor);
            for (; _cursor < events.Head; _cursor++)
            {
                ref readonly var e = ref events.Get(_cursor);
                foreach (var card in _cards)
                {
                    if (!card.Open) continue;
                    if (e.type == SimEventType.CleanupDeorbit && e.id == card.Threat) card.Say("Debris pulled down", UIFactory.Green);
                    else if (e.type == SimEventType.GunHit && e.id == card.Threat) card.Say(e.id2 > 0 ? "Shot down by a Hunter" : "Debris shot down", UIFactory.Green);
                    if (e.id != card.Satellite) continue;
                    if (e.type == SimEventType.SatelliteDestroyed) card.Say(Payloads.IsShip(e.payload) ? "Ship lost" : "Satellite lost", UIFactory.Red);
                    else if (e.type == SimEventType.Dodge && e.value > 0) card.Say("Dodged", UIFactory.Green);
                    else if (e.type == SimEventType.ShieldHit && e.id2 > 0) card.Say("The shield held", UIFactory.Cyan);
                }
            }
        }

        // ------------------------------------------------------------------ marks in orbit

        private void UpdateMarks()
        {
            var cam = Camera.main;
            var warnings = Sim.Warnings;
            double t = _controller.RenderTime;
            for (int i = 0; i < MaxMarks; i++)
            {
                bool on = cam != null && i < warnings.Count;
                float left = on ? (float)(warnings[i].time - t) : 0f;
                _satellites[i].Update(cam, on ? warnings[i].satellite : null, t, Sim, left, true);
                _threats[i].Update(cam, on ? warnings[i].threat : null, t, Sim, left, false);
            }
        }

        /// <summary>A bracket around an object in orbit that blinks faster as the hit comes closer.</summary>
        private sealed class Mark
        {
            private readonly Image _bracket;
            private readonly BufferedText _label;
            private readonly Color _color;

            public Mark(RectTransform layer, Color color)
            {
                _color = color;
                _bracket = UIFactory.Panel("Mark", layer, color, UITheme.Bracket);
                UIFactory.Pin(_bracket.rectTransform, new Vector2(0.5f, 0.5f), 0, 0, 28, 28);
                var label = UIFactory.Display("Seconds", _bracket.transform, 15, color, TextAlignmentOptions.MidlineLeft);
                label.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Pin(label.rectTransform, new Vector2(1, 0.5f), 66, 0, 60, 20);
                _label = new BufferedText(label, 16);
                _bracket.gameObject.SetActive(false);
            }

            public void Update(Camera cam, SpaceObject o, double t, SimulationService sim, float left, bool seconds)
            {
                Vector3 screen = default;
                bool on = o != null;
                if (on)
                {
                    Vector3 p = WorldSpace.ToUnity(o.orbit.PositionAt(t, sim.Physics));
                    screen = cam.WorldToScreenPoint(p);
                    on = screen.z > 0 && screen.z < TooFar && !HoverInfo.Behind(cam.transform.position, p, 0.98f);
                }
                if (_bracket.gameObject.activeSelf != on) _bracket.gameObject.SetActive(on);
                if (!on) return;
                _bracket.rectTransform.position = new Vector3(screen.x, screen.y, 0);
                float blink = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * (left < Urgent ? 16f : 6f));
                _bracket.color = UIFactory.Alpha(_color, 0.55f + 0.45f * blink);
                _bracket.rectTransform.sizeDelta = Vector2.one * ((seconds ? 28f : 22f) + 5f * blink);
                var text = _label.Begin();
                if (seconds) text.AppendInt(Mathf.Max(0, Mathf.CeilToInt(left))).Append('s');
                _label.Commit();
            }
        }

        // ------------------------------------------------------------------ cards

        private sealed class Card
        {
            private const float ButtonGap = 5f;
            private static float ButtonWidth => ScreenLayout.Compact ? 86f : 104f;

            /// <summary>Ids of the two objects.</summary>
            public int Satellite { get; private set; }
            public int Threat { get; private set; }
            /// <summary>Not settled yet.</summary>
            public bool Open { get; private set; }
            /// <summary>Open, or still saying how it ended.</summary>
            public bool Busy => Open || _outcomeLeft > 0;

            private readonly CollisionAlerts _owner;
            private readonly Image _background, _border, _glow, _icon;
            private readonly CanvasGroup _group;
            private readonly GameObject _buttons;
            private readonly BufferedText _seconds, _name, _about, _outcome;
            private readonly ModuleButton _dodge, _shield, _pull;
            private string _say;
            private Color _sayColor;
            private float _outcomeLeft, _shown;
            private double _hitAt;

            public Card(CollisionAlerts owner, RectTransform stack, float y)
            {
                _owner = owner;
                UIFactory.Button("Warning", stack, UIFactory.GlassColor, Watch, out _background);
                _background.material = UITheme.Glass;
                UIFactory.Pin(_background.rectTransform, new Vector2(0.5f, 0), 0, y, Width, Height);
                _group = _background.gameObject.AddComponent<CanvasGroup>();
                var t = _background.transform;
                _glow = UIFactory.Glow(_background, UIFactory.Clear);
                _border = UIFactory.Border(_background, UIFactory.Gold);
                _icon = UIFactory.Glyph("Icon", t, Icon.Warning, UIFactory.Gold);
                UIFactory.Place(_icon.rectTransform, 12, 14, 24, 24);
                _seconds = new BufferedText(UIFactory.Display("Seconds", t, 23, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft), 32);
                UIFactory.Place(_seconds.Target.rectTransform, 44, 0, 54, Height);
                _name = new BufferedText(UIFactory.Display("Name", t, 15, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft), 96);
                UIFactory.Place(_name.Target.rectTransform, 98, 6, 170, 22);
                _about = new BufferedText(UIFactory.Text("About", t, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.MidlineLeft), 128);
                UIFactory.Place(_about.Target.rectTransform, 98, 27, 170, 18);
                _outcome = new BufferedText(UIFactory.Display("Outcome", t, 17, UIFactory.Green, TextAlignmentOptions.Midline), 48);
                UIFactory.Place(_outcome.Target.rectTransform, Width - 8 - ButtonWidth * 3 - ButtonGap * 2, 0, ButtonWidth * 3 + ButtonGap * 2, Height);
                foreach (var text in new[] { _seconds, _name, _about, _outcome }) text.Target.textWrappingMode = TextWrappingModes.NoWrap;

                var buttons = UIFactory.Rect("Buttons", t);
                UIFactory.Stretch(buttons);
                _buttons = buttons.gameObject;
                float x = Width - 8 - ButtonWidth * 3 - ButtonGap * 2;
                _dodge = new ModuleButton(buttons, x, 7, ButtonWidth, Icon.Thruster, "Dodge", () => Act(_owner._controller.Dodge(Satellite)));
                _shield = new ModuleButton(buttons, x + ButtonWidth + ButtonGap, 7, ButtonWidth, Icon.Shield, "Shield", UseShield);
                _pull = new ModuleButton(buttons, x + (ButtonWidth + ButtonGap) * 2, 7, ButtonWidth, Icon.Tug, "Pull down", () => Act(_owner._controller.PullDown(Threat)));
                Tip.Attach(_dodge.Background, Tip.Side.Above, () => "<b>Dodge</b>  " + Tip.Dim("[D] the first one") + "\nMoves the satellite out of the way. The fuel costs it " +
                    Percent(_owner.Sim.Config.dodgeLifeCost) + " of its lifespan");
                Tip.Attach(_shield.Background, Tip.Side.Above, () => "<b>Energy shield</b>\nSurvives " + Percent(_owner.Sim.Config.shieldSatelliteSaveChance) +
                    " of hits. The debris still breaks up");
                Tip.Attach(_pull.Background, Tip.Side.Above, () => "<b>Pull down</b>\nBurns up the debris, so it can never hit anything again");
                _background.gameObject.SetActive(false);
            }

            public void Show(int satellite)
            {
                Satellite = satellite;
                Threat = 0;
                Open = true;
                _say = null;
                _outcomeLeft = 0;
                _shown = 0;
                _outcome.Begin();
                _outcome.Commit();
                _buttons.SetActive(true);
                _background.gameObject.SetActive(true);
            }

            public void Say(string outcome, Color color)
            {
                _say = outcome;
                _sayColor = color;
            }

            /// <summary>The warning is over: say how it ended, then make room.</summary>
            public void Settle()
            {
                Open = false;
                _outcomeLeft = OutcomeTime;
                _buttons.SetActive(false);
                _outcome.Target.color = _say != null ? _sayColor : UIFactory.Green;
                _outcome.Begin().Append(_say ?? "Clear");
                _outcome.Commit();
                _seconds.Begin();
                _seconds.Commit();
            }

            public void Fill(in CollisionWarning w, int place)
            {
                var sim = _owner.Sim;
                var o = w.satellite;
                Threat = w.threat.id;
                _hitAt = w.time;
                double left = w.time - _owner._controller.RenderTime;
                _seconds.Begin().Append("<b>").AppendInt((long)System.Math.Ceiling(System.Math.Max(0, left))).Append("</b><size=15>s</size>");
                _seconds.Commit();
                _name.Begin().Append("<b>").Append(Payloads.Tag(o.payload)).Append(' ').AppendInt(o.id).Append("</b>  <size=12><color=#8AA0C0>").Append(sim.Config.shells[o.shell].name).Append("</color></size>");
                _name.Commit();
                var about = _about.Begin().Append(HoverInfo.KindName(w.threat));
                // Collision Avoidance takes them in this order, one each time it is ready.
                double rate = sim.Mods.autoDodgesPerMinute, wait = rate > 0 ? sim.AutoDodgeWait + place * 60 / rate : double.MaxValue;
                if (wait < left && sim.CanDodge(o)) about.Append("  <color=#4FD8FF>").Append(ScreenLayout.Compact ? "auto " : "auto-dodge ").AppendInt((long)System.Math.Ceiling(wait)).Append("s</color>");
                _about.Commit();

                bool canDodge = sim.CanDodge(o);
                _dodge.Set(canDodge ? ModuleState.Price : ModuleState.TooDear);
                if (canDodge) _dodge.Note.Begin().Append('-').AppendPercent(sim.Config.dodgeLifeCost).Append(" life");
                else _dodge.Note.Begin().Append("too old");
                _dodge.Note.Commit();

                double money = sim.State.money;
                if (LaunchMods.Has(o.mods, LaunchMod.Shield)) _shield.Set(o.ShieldOn ? ModuleState.On : ModuleState.Off);
                else
                {
                    double cost = sim.GetModuleCost(o, LaunchMod.Shield);
                    _shield.SetPrice(cost, money >= cost);
                }
                _shield.Note.Commit();

                if (sim.CanPullDown(w.threat))
                {
                    double cost = sim.GetPullDownCost(w.threat);
                    _pull.SetPrice(cost, money >= cost);
                }
                else
                {
                    _pull.Set(ModuleState.TooDear);
                    _pull.Note.Begin().Append("falling");
                }
                _pull.Note.Commit();
            }

            public void Update(float dt)
            {
                if (!Busy) return;
                if (!Open && (_outcomeLeft -= dt) <= 0)
                {
                    _background.gameObject.SetActive(false);
                    return;
                }
                _shown = Mathf.MoveTowards(_shown, 1f, dt * 6f);
                _group.alpha = Mathf.Min(_shown, Open ? 1f : _outcomeLeft * 3f);
                Color accent = _outcome.Target.color;
                float glow = 0.35f;
                if (Open)
                {
                    float left = (float)(_hitAt - _owner._controller.RenderTime);
                    bool urgent = left < Urgent;
                    accent = urgent ? UIFactory.Red : UIFactory.Gold;
                    glow = urgent ? 0.4f + 0.3f * Mathf.Sin(Time.unscaledTime * 10f) : 0.18f;
                }
                Tint(_border, accent);
                Tint(_icon, accent);
                Tint(_glow, UIFactory.Alpha(accent, glow));
                Tint(_seconds.Target, accent);
            }

            private void Watch()
            {
                if (!_owner.Sim.TryGetObject(Satellite, out var o) || o.kind != ObjectKind.Satellite) return;
                _owner._controller.WatchSatellite(Satellite);
                GameAudio.Play(Sfx.Click, 0.5f);
            }

            private void UseShield()
            {
                bool fitted = _owner.Sim.TryGetObject(Satellite, out var o) && LaunchMods.Has(o.mods, LaunchMod.Shield);
                bool done = _owner._controller.UseModule(Satellite, LaunchMod.Shield);
                if (done && fitted) GameAudio.Play(Sfx.Ping, 0.5f, o.ShieldOn ? 1.125f : 0.75f); // a new fit already rings the till
                Act(done);
            }

            private void Act(bool done)
            {
                if (!done) GameAudio.Play(Sfx.Denied, 0.7f);
                _owner._refresh = 0;
            }

            private static string Percent(double share) => Mathf.RoundToInt((float)share * 100f) + "%";

            private static void Tint(Graphic g, Color c)
            {
                if (g.color != c) g.color = c;
            }
        }
    }
}
