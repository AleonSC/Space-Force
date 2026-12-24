using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// The Moon base: a card per building (what it does, its level, its price), then two ready-made flights to the picked
    /// one's site, the cheapest and the fastest, and one button to send the cargo ship. While a ship is on its way there,
    /// the panel follows it instead. Before the Moon is open it says what that takes.
    /// </summary>
    public sealed class MoonPanel
    {
        private const float Pad = 16f, Top = 58f, CardH = 80f, CardGap = 8f, FlightH = 78f, SendH = 50f;

        /// <summary>Height of the whole panel, for a number of buildings.</summary>
        public static float HeightFor(int buildings) => Top + buildings * (CardH + CardGap) + 6 + FlightH + 10 + SendH + Pad;

        private readonly GameController _controller;
        private readonly BuildingCard[] _cards;
        private readonly GameObject _openGroup, _lockedGroup, _pickGroup, _trackGroup;
        private readonly BufferedText _status, _sendLabel, _trackText;
        private readonly BufferedText[] _flightText = new BufferedText[2], _needText = new BufferedText[2];
        private readonly Image[] _flights = new Image[2], _flightBorders = new Image[2];
        private readonly Meter[] _needs = new Meter[2];
        private readonly Meter _progress;
        private readonly Button _send;
        private readonly Image _sendCooldown;
        private readonly ToggleChip _watch;

        private SimulationService Sim => _controller.Sim;

        /// <summary>Fills <paramref name="panel"/> below its heading; <paramref name="inner"/> is the width between its margins.</summary>
        public MoonPanel(RectTransform panel, float inner, GameController controller)
        {
            _controller = controller;
            var hint = UIFactory.Text("Hint", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "[B] closes");
            UIFactory.Place(hint.rectTransform, Pad, 19, inner, 18);

            var defs = controller.Config.moonBuildings;
            float height = HeightFor(defs.Length) - Top;
            var open = UIFactory.Place(UIFactory.Rect("Open", panel), Pad, Top, inner, height);
            _openGroup = open.gameObject;
            _cards = new BuildingCard[defs.Length];
            for (int i = 0; i < defs.Length; i++) _cards[i] = new BuildingCard(open, i * (CardH + CardGap), inner, i, controller);
            float y = defs.Length * (CardH + CardGap) + 6;

            _status = new BufferedText(UIFactory.Text("Status", open, 15, UIFactory.DimTextColor, TextAlignmentOptions.Center), 256);
            UIFactory.Place(_status.Target.rectTransform, 0, y, inner, FlightH + SendH);

            // Pick a flight.
            var pick = UIFactory.Place(UIFactory.Rect("Pick", open), 0, y, inner, height - y);
            _pickGroup = pick.gameObject;
            float flightW = (inner - 10) / 2;
            for (int i = 0; i < 2; i++)
            {
                var priority = (MissionPriority)i;
                UIFactory.Button("Flight " + i, pick, UIFactory.SegmentColor, () => { _controller.MoonPriority = priority; Click(); }, out _flights[i]);
                UIFactory.Place(_flights[i].rectTransform, i * (flightW + 10), 0, flightW, FlightH);
                _flightBorders[i] = UIFactory.Border(_flights[i], UIFactory.LineColor);
                var text = UIFactory.Text("Text", _flights[i].transform, 14, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft);
                UIFactory.Stretch(text.rectTransform, 11, 4, 2, 4);
                _flightText[i] = new BufferedText(text, 256);
            }
            _send = UIFactory.Button("SendCargo", pick, UIFactory.Amber, () => Send(), out var bg);
            UIFactory.Shade(bg, new Color(1.25f, 1.25f, 1.25f), new Color(0.88f, 0.7f, 0.55f));
            UIFactory.Place(bg.rectTransform, 0, FlightH + 10, inner, SendH);
            _sendCooldown = UIFactory.Cover(bg.transform, UIFactory.Hex(0x1A0D04, 0.72f));
            UIFactory.Border(bg, UIFactory.Hex(0xFFE0A8, 0.8f));
            var label = UIFactory.Display("Label", bg.transform, 18, UIFactory.Ink, TextAlignmentOptions.Center);
            UIFactory.Stretch(label.rectTransform, 4, 2, 4, 2);
            _sendLabel = new BufferedText(label, 192);

            // Follow the ship.
            var track = UIFactory.Place(UIFactory.Rect("Track", open), 0, y, inner, height - y);
            _trackGroup = track.gameObject;
            _trackText = new BufferedText(UIFactory.Text("Text", track, 17, UIFactory.TextColor, TextAlignmentOptions.Center), 256);
            UIFactory.Place(_trackText.Target.rectTransform, 0, 4, inner, 50);
            _progress = new Meter("Bar", track, UIFactory.Gold);
            UIFactory.Place(_progress.Track, 4, 66, inner - 8, 8);
            _watch = new ToggleChip(track, "Watch the flight", "W", Icon.Camera, UIFactory.Cyan, Watch);
            UIFactory.Place(_watch.Root, (inner - 190) / 2, FlightH + 14, 190, 40);

            // Not open yet: what it takes, and what it brings.
            var locked = UIFactory.Place(UIFactory.Rect("Locked", panel), Pad, Top, inner, height);
            _lockedGroup = locked.gameObject;
            var intro = UIFactory.Text("Intro", locked, 14.5f, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft,
                "Land cargo ships on the Moon and build a base there. Its buildings help everything you do in orbit.");
            UIFactory.Place(intro.rectTransform, 0, 4, inner, 60);
            for (int i = 0; i < 2; i++)
            {
                _needText[i] = new BufferedText(UIFactory.Text("Need " + i, locked, 15, UIFactory.TextColor, TextAlignmentOptions.TopLeft), 128);
                UIFactory.Place(_needText[i].Target.rectTransform, 0, 78 + i * 46, inner, 22);
                _needs[i] = new Meter("Bar " + i, locked, UIFactory.Gold);
                UIFactory.Place(_needs[i].Track, 0, 102 + i * 46, inner, 6);
            }
            for (int i = 0; i < defs.Length; i++)
            {
                float at = 186 + i * 46;
                var icon = UIFactory.Glyph("Icon " + i, locked, IconFor(defs[i].id), UIFactory.LabelColor);
                UIFactory.Place(icon.rectTransform, 4, at + 4, 28, 28);
                var text = UIFactory.Text("Building " + i, locked, 14.5f, UIFactory.TextColor, TextAlignmentOptions.TopLeft,
                    "<b>" + defs[i].displayName + "</b>\n<size=13><color=#8AA0C0>" + defs[i].description + "</color></size>");
                UIFactory.Place(text.rectTransform, 46, at, inner - 46, 40);
            }
        }

        public static Icon IconFor(string id)
        {
            switch (id)
            {
                case "ice_mine": return Icon.Ice;
                case "solar_field": return Icon.Solar;
                case "far_side_radar": return Icon.Radar;
                default: return Icon.Star;
            }
        }

        private static void Click() => View.GameAudio.Play(View.Sfx.Click, 0.5f);

        private void Send()
        {
            if (!_controller.SendMoonCargo()) View.GameAudio.Play(View.Sfx.Denied, 0.6f);
        }

        private void Watch()
        {
            var ship = Sim.GetMoonFlight(_controller.MoonBuilding);
            if (ship != null) _controller.WatchShip(ship.id);
        }

        // ------------------------------------------------------------------ per frame

        public void Update(float dt)
        {
            if (!_controller.MoonMode) return;
            var sim = Sim;
            if (sim.State.moonOpen)
            {
                if (GameInput.Down(KeyCode.Tab)) { _controller.SelectMoonBuilding(_controller.MoonBuilding + 1); Click(); }
                if (GameInput.Down(KeyCode.N))
                    _controller.MoonPriority = _controller.MoonPriority == MissionPriority.Cheapest ? MissionPriority.Fastest : MissionPriority.Cheapest;
                if (GameInput.Down(KeyCode.Return) || GameInput.Down(KeyCode.KeypadEnter)) Send();
                if (GameInput.Down(KeyCode.W)) Watch();
            }
            double duration = sim.GetLaunchCooldownDuration();
            UIFactory.SetCover(_sendCooldown, duration > 0 ? (float)(sim.State.launchCooldown / duration) : 0);
            bool ready = sim.CanSendMoonCargo(_controller.MoonPlan);
            if (_send.interactable != ready) _send.interactable = ready;
            var ship = sim.GetMoonFlight(_controller.MoonBuilding);
            _watch.Set(ship != null && _controller.LaunchCamOn && _controller.WatchedLaunch == ship.id);
            foreach (var card in _cards) card.Update(dt);
        }

        // ------------------------------------------------------------------ 10 Hz text

        public void Refresh()
        {
            if (!_controller.MoonMode) return;
            var sim = Sim;
            var state = sim.State;
            Show(_lockedGroup, !state.moonOpen);
            Show(_openGroup, state.moonOpen);
            if (!state.moonOpen) { RefreshNeeds(sim); return; }

            foreach (var card in _cards) card.Refresh();
            int building = _controller.MoonBuilding;
            var ship = sim.GetMoonFlight(building);
            bool plan = ship == null && _controller.MoonPlan != null;
            Show(_pickGroup, plan);
            Show(_trackGroup, ship != null);
            Show(_status.Target.gameObject, ship == null && !plan);
            if (ship != null) RefreshShip(ship, state.simTime);
            else if (plan) RefreshFlights(state, building);
            else
            {
                var s = _status.Begin();
                if (sim.IsMoonBuildingMaxed(building)) s.Append("<color=#5CF0AE>Fully built</color>");
                else s.Append("Working out a flight...");
                _status.Commit();
            }
        }

        private void RefreshNeeds(SimulationService sim)
        {
            double earned = sim.State.totalEarned, target = sim.Config.moonUnlockEarned;
            int top = sim.ShellCount - 1;
            bool rich = earned >= target, there = sim.GetSatelliteCount(top) > 0;
            var t = _needText[0].Begin().Append(rich ? "<color=#5CF0AE>Earn $" : "Earn $").AppendNumber(target).Append(rich ? "</color>" : "");
            if (!rich) t.Append("  <color=#8AA0C0>$").AppendNumber(earned).Append(" so far</color>");
            _needText[0].Commit();
            _needText[1].Begin().Append(there ? "<color=#5CF0AE>" : "").Append("Have a satellite in ").Append(sim.Config.shells[top].name).Append(there ? "</color>" : "");
            _needText[1].Commit();
            _needs[0].Set((float)(earned / target));
            _needs[1].Set(there ? 1f : 0f);
            _needs[0].Color = rich ? UIFactory.Green : UIFactory.Gold;
            _needs[1].Color = UIFactory.Green;
        }

        /// <summary>The two flights on offer and the send button.</summary>
        private void RefreshFlights(GameState state, int building)
        {
            double now = state.simTime;
            for (int i = 0; i < 2; i++)
            {
                bool on = (int)_controller.MoonPriority == i;
                Set(_flights[i], on ? UIFactory.SegmentOnColor : UIFactory.SegmentColor);
                Set(_flightBorders[i], on ? UIFactory.Cyan : UIFactory.LineColor);
                var plan = _controller.GetMoonPlan((MissionPriority)i);
                var c = _flightText[i].Begin();
                c.Append(i == 0 ? "<b>CHEAPEST</b>" : "<b>FASTEST</b>");
                if (plan != null)
                {
                    double price = Sim.GetMoonCost(building, plan.TotalDv);
                    c.Append(state.money >= price ? "  <color=#FFD27A><b>$" : "  <color=#FF7A7A><b>$").AppendNumber(price)
                     .Append("</b></color>\n<size=13>lands in <b>").AppendClock(plan.flight.landTime - now)
                     .Append("</b>\n<color=#8AA0C0>lifts off in ").AppendClock(plan.flight.t0 - now).Append("</color></size>");
                }
                _flightText[i].Commit();
            }
            double cost = Sim.GetMoonCost(building, _controller.MoonPlan.TotalDv);
            var s = _sendLabel.Begin().Append(Sim.GetMoonLevel(building) == 0 ? "<b>BUILD</b>  <size=14>" : "<b>UPGRADE</b>  <size=14>");
            if (state.money >= cost) s.Append(ScreenLayout.Touch ? "</size>" : "[Enter]</size>");
            else s.Append("<color=#FFE3D6>needs $").AppendNumber(cost).Append("</color></size>");
            _sendLabel.Commit();
        }

        /// <summary>Where the ship is on its way.</summary>
        private void RefreshShip(LaunchRecord l, double now)
        {
            var path = l.phase == 3 ? Sim.GetLunarPath(l) : null;
            var s = _trackText.Begin();
            if (now < l.t0) s.Append("<b>Ship on the pad</b>\n<size=14><color=#8AA0C0>lifts off in ").AppendClock(l.t0 - now).Append(", lands");
            else if (now < l.ascentEnd) s.Append("<b>Climbing to orbit</b>\n<size=14><color=#8AA0C0>lands");
            else if (path == null || now < path.CaptureTime) s.Append("<b>On its way to the Moon</b>\n<size=14><color=#8AA0C0>lands");
            else if (now < path.DropTime) s.Append("<b>In orbit round the Moon</b>\n<size=14><color=#8AA0C0>lands");
            else if (now < path.BrakingTime) s.Append("<b>Coming down</b>\n<size=14><color=#8AA0C0>lands");
            else s.Append("<b>Landing</b>\n<size=14><color=#8AA0C0>touchdown");
            s.Append(" in ").AppendClock(l.landTime - now).Append("</color></size>");
            _trackText.Commit();
            double from = System.Math.Min(l.t0, now);
            _progress.Set((float)((now - from) / System.Math.Max(1, l.landTime - from)));
        }

        private static void Show(GameObject go, bool on)
        {
            if (go.activeSelf != on) go.SetActive(on);
        }

        private static void Set(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }

        /// <summary>One building: icon, name, site, what it does now and at the next level, level pips, price or ship.</summary>
        private sealed class BuildingCard
        {
            private readonly GameController _controller;
            private readonly int _index;
            private readonly Image _bg, _border, _tile, _icon;
            private readonly Image[] _pips;
            private readonly BufferedText _effect, _side;
            private int _shownLevel = -1;
            private float _flash;

            public BuildingCard(RectTransform parent, float y, float width, int index, GameController controller)
            {
                _controller = controller;
                _index = index;
                var def = controller.Config.moonBuildings[index];
                UIFactory.Button(def.id, parent, UIFactory.RowColor, () => { controller.SelectMoonBuilding(index); Click(); }, out _bg);
                UIFactory.Shade(_bg, new Color(1.25f, 1.25f, 1.25f), new Color(0.75f, 0.75f, 0.8f));
                UIFactory.Place(_bg.rectTransform, 0, y, width, CardH);
                _border = UIFactory.Border(_bg, UIFactory.LineColor);
                var t = _bg.transform;
                _tile = UIFactory.Plate("Tile", t, UIFactory.SegmentColor);
                UIFactory.Place(_tile.rectTransform, 11, 13, 46, 46);
                _icon = UIFactory.Glyph("Icon", _tile.transform, IconFor(def.id), UIFactory.Cyan);
                UIFactory.Stretch(_icon.rectTransform, 10, 10, 10, 10);

                const float left = 69f, sideW = 96f;
                var title = UIFactory.Display("Title", t, 15.5f, UIFactory.TextColor, TextAlignmentOptions.TopLeft, def.displayName);
                UIFactory.Place(title.rectTransform, left, 9, width - left - sideW - 8, 20);
                _side = new BufferedText(UIFactory.Display("Side", t, 14.5f, UIFactory.Gold, TextAlignmentOptions.TopRight), 96);
                UIFactory.Place(_side.Target.rectTransform, width - sideW - 12, 9, sideW, 20);
                var site = UIFactory.Text("Site", t, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, def.siteName);
                UIFactory.Place(site.rectTransform, left, 29, width - left - 12, 17);
                _effect = new BufferedText(UIFactory.Text("Effect", t, 13, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft), 160);
                UIFactory.Place(_effect.Target.rectTransform, left, 46, width - left - 12, 18);
                _pips = new Image[Mathf.Max(1, def.maxLevel)];
                float step = Mathf.Min(28f, (width - left - 12) / _pips.Length);
                for (int i = 0; i < _pips.Length; i++)
                {
                    _pips[i] = UIFactory.Panel("Pip " + i, t, UIFactory.TrackColor, UITheme.Pill);
                    UIFactory.Pin(_pips[i].rectTransform, Vector2.zero, left + i * step, 9, step - 4, 4);
                }
            }

            public void Update(float dt)
            {
                _flash = Mathf.Max(0f, _flash - dt * 0.8f);
                bool on = _index == _controller.MoonBuilding;
                Set(_bg, Color.Lerp(on ? UIFactory.SegmentOnColor : UIFactory.RowColor, UIFactory.Alpha(UIFactory.Gold, 0.5f), _flash));
                Set(_border, on ? UIFactory.Cyan : UIFactory.LineColor);
            }

            public void Refresh()
            {
                var sim = _controller.Sim;
                var def = sim.Config.moonBuildings[_index];
                int level = sim.GetMoonLevel(_index);
                bool full = sim.IsMoonBuildingMaxed(_index);
                if (level != _shownLevel)
                {
                    if (_shownLevel >= 0 && level > _shownLevel) _flash = 1f; // just landed
                    _shownLevel = level;
                    for (int i = 0; i < _pips.Length; i++) _pips[i].color = i < level ? full ? UIFactory.Green : UIFactory.Cyan : UIFactory.TrackColor;
                    Set(_tile, level == 0 ? UIFactory.SegmentColor : UIFactory.Alpha(full ? UIFactory.Green : UIFactory.Cyan, 0.14f));
                    Set(_icon, full ? UIFactory.Green : level > 0 ? UIFactory.Cyan : UIFactory.Hex(0x6F8AB0));
                    var e = _effect.Begin();
                    if (level == 0) e.Append(def.description);
                    else
                    {
                        AppendEffect(e.Append("<color=#5CF0AE>").Append(EffectName(def.effect)).Append(' '), def, level).Append("</color>");
                        if (!full) AppendEffect(e.Append("  next "), def, level + 1);
                    }
                    _effect.Commit();
                }
                var ship = sim.GetMoonFlight(_index);
                var s = _side.Begin();
                if (ship != null) s.Append("<color=#4FD8FF>lands ").AppendClock(ship.landTime - sim.State.simTime).Append("</color>");
                else if (full) s.Append("<color=#5CF0AE>MAX</color>");
                else
                {
                    double about = sim.GetMoonCost(_index, sim.Config.moonReferenceDeltaV);
                    s.Append(sim.State.money >= about ? "<color=#FFD27A>~$" : "<color=#8AA0C0>~$").AppendNumber(about).Append("</color>");
                }
                _side.Commit();
            }

            private static string EffectName(UpgradeEffect effect)
            {
                switch (effect)
                {
                    case UpgradeEffect.LaunchCostMultiplier: return "Launch cost";
                    case UpgradeEffect.SatelliteIncome: return "Income";
                    case UpgradeEffect.HitReduction: return "Debris hits";
                    default: return "Bonus";
                }
            }

            /// <summary>What a level comes to in all, as <see cref="Modifiers"/> applies it.</summary>
            private static CharBuffer AppendEffect(CharBuffer b, MoonBuildingDefinition def, int level)
            {
                bool less = def.effect == UpgradeEffect.LaunchCostMultiplier || def.effect == UpgradeEffect.HitReduction;
                return b.Append(less ? '-' : '+').AppendPercent(less ? 1 - System.Math.Pow(1 - def.valuePerLevel, level) : def.valuePerLevel * level);
            }
        }
    }
}
