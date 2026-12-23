using System.Collections.Generic;
using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Satellite tracker: every working satellite with the lifespan it has left, and its modules (energy shield, solar
    /// panels, ion drive) to fit or switch right there. Above the list: a band filter, the same modules for the whole
    /// fleet, and what new launches are fitted with. Clicking a satellite sends the close-up camera to it.
    /// It takes the place of the upgrade panel while open. Only the rows in view exist, so big fleets stay cheap.
    /// </summary>
    public sealed class SatelliteTracker
    {
        private const float Pad = 16f, Gap = 6f, FilterTop = 58f, FleetTop = 102f, NewTop = 176f, ListTop = 254f;
        private const float RowHeight = 100f, RowStep = RowHeight + 8f;

        private readonly GameController _controller;
        private readonly RectTransform _panel, _viewport, _content;
        private readonly ScrollRect _scroll;
        private readonly float _inner;
        private readonly Image[] _filterBgs;
        private readonly BufferedText[] _filterLabels;
        private readonly ModuleButton[] _fleet = new ModuleButton[LaunchMods.Modules.Length], _new = new ModuleButton[LaunchMods.Modules.Length];
        private readonly ModuleButton _shieldSwitch;
        private readonly BufferedText _fleetText, _newText;
        private readonly TextMeshProUGUI _empty;
        private readonly List<Row> _rows = new List<Row>();

        // The list, newest satellite first. While the pointer is over it nothing moves: satellites that are gone keep
        // their place (greyed out) until it leaves, so a click never lands on the wrong one.
        private readonly List<int> _ids = new List<int>(), _scratch = new List<int>();
        private readonly HashSet<int> _listed = new HashSet<int>();
        private readonly Dictionary<int, SpaceObject> _live = new Dictionary<int, SpaceObject>();
        private int _band = -1; // -1 = every band

        private SimulationService Sim => _controller.Sim;

        /// <param name="panel">An empty side panel with its heading; <paramref name="inner"/> is the width inside its padding.</param>
        public SatelliteTracker(RectTransform panel, float inner, GameController controller)
        {
            _controller = controller;
            _panel = panel;
            _inner = inner;
            var hint = UIFactory.Text("Hint", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "[S] closes");
            UIFactory.Place(hint.rectTransform, Pad, 19, inner, 18);

            // Band filter.
            int bands = controller.Config.shells.Length;
            var seg = UIFactory.Plate("Filter", panel, UIFactory.SegmentColor);
            UIFactory.Border(seg, UIFactory.LineColor);
            UIFactory.Place(seg.rectTransform, Pad, FilterTop, inner, 34);
            _filterBgs = new Image[bands + 1];
            _filterLabels = new BufferedText[bands + 1];
            float w = (inner - 6) / (bands + 1);
            for (int i = 0; i <= bands; i++)
            {
                int band = i - 1;
                UIFactory.Button("Band " + band, seg.transform, UIFactory.Clear, () => ShowBand(band), out _filterBgs[i]);
                UIFactory.Place(_filterBgs[i].rectTransform, 3 + i * w, 3, w, 28);
                var t = UIFactory.Text("Label", _filterBgs[i].transform, 13.5f, UIFactory.TextColor, TextAlignmentOptions.Center);
                UIFactory.Stretch(t.rectTransform);
                _filterLabels[i] = new BufferedText(t, 96);
            }

            // Whole fleet: a master switch for the shields, then "fit to all" for each module.
            var fleetLabel = UIFactory.Label("FleetLabel", panel, "");
            UIFactory.Place(fleetLabel.rectTransform, Pad + 2, FleetTop, inner, 16);
            _fleetText = new BufferedText(fleetLabel, 64);
            var watchHint = UIFactory.Text("WatchHint", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "click a satellite to watch it");
            UIFactory.Place(watchHint.rectTransform, Pad, FleetTop - 1, inner, 18);
            float fw = (inner - Gap * 3) / 4;
            _shieldSwitch = new ModuleButton(panel, Pad, FleetTop + 20, fw, Icon.Shield, "Shields", SwitchFleetShields);
            for (int i = 0; i < _fleet.Length; i++)
            {
                var mod = LaunchMods.Modules[i];
                _fleet[i] = new ModuleButton(panel, Pad + (i + 1) * (fw + Gap), FleetTop + 20, fw, IconFor(mod),
                    mod == LaunchMod.IonDrive ? "+ Ion" : "+ " + ShortName(mod), () => _controller.FitFleet(_band, mod));
            }

            // New launches: the launch loadout's satellite modules.
            var newLabel = UIFactory.Label("NewLabel", panel, "NEW LAUNCHES");
            UIFactory.Place(newLabel.rectTransform, Pad + 2, NewTop, inner, 16);
            _newText = new BufferedText(UIFactory.Text("NewText", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight));
            UIFactory.Place(_newText.Target.rectTransform, Pad, NewTop - 1, inner, 18);
            float nw = (inner - Gap * 2) / 3;
            for (int i = 0; i < _new.Length; i++)
            {
                var mod = LaunchMods.Modules[i];
                _new[i] = new ModuleButton(panel, Pad + i * (nw + Gap), NewTop + 20, nw, IconFor(mod), ShortName(mod),
                    () => { Sim.ToggleLaunchMod(mod); GameAudio.Play(Sfx.Click, 0.5f); });
            }
            var line = UIFactory.Panel("Line", panel, UIFactory.LineColor);
            UIFactory.Place(line.rectTransform, Pad, ListTop - 10, inner, 1);

            // The list: ScrollRect > Viewport (mask) > Content, with a pool of rows placed by hand.
            _viewport = UIFactory.Rect("Viewport", panel);
            UIFactory.Stretch(_viewport, Pad, ListTop, Pad, Pad);
            _viewport.gameObject.AddComponent<RectMask2D>();
            _viewport.gameObject.AddComponent<Image>().color = UIFactory.Clear; // receives scroll and drag over gaps
            _content = UIFactory.Rect("Content", _viewport);
            _content.anchorMin = new Vector2(0, 1);
            _content.anchorMax = new Vector2(1, 1);
            _content.pivot = new Vector2(0.5f, 1);
            _content.offsetMin = _content.offsetMax = Vector2.zero;
            _scroll = panel.gameObject.AddComponent<ScrollRect>();
            _scroll.viewport = _viewport;
            _scroll.content = _content;
            _scroll.horizontal = false;
            _scroll.movementType = ScrollRect.MovementType.Clamped;
            _scroll.scrollSensitivity = 40;

            _empty = UIFactory.Text("Empty", _viewport, 14, UIFactory.LabelColor, TextAlignmentOptions.Center, "No working satellites here.\nLaunch one to see it on the tracker.");
            UIFactory.Stretch(_empty.rectTransform);
            _panel.gameObject.SetActive(false);
        }

        // ------------------------------------------------------------------ commands

        private void ShowBand(int band)
        {
            _band = band;
            _ids.Clear();
            _content.anchoredPosition = Vector2.zero;
            _scroll.velocity = Vector2.zero;
            Refresh();
        }

        private void SwitchFleetShields()
        {
            Sim.CountShields(_band, out int on);
            _controller.SetFleetShields(_band, on == 0);
            ShieldSound(on == 0);
            Refresh();
        }

        private void UseModule(int id, LaunchMod mod)
        {
            bool fitted = _live.TryGetValue(id, out var o) && LaunchMods.Has(o.mods, mod);
            if (!_controller.UseModule(id, mod)) return;
            if (fitted) ShieldSound(o.ShieldOn); // a new fit already rings the till
            Refresh();
        }

        private static void ShieldSound(bool on) => GameAudio.Play(Sfx.Ping, 0.5f, on ? 1.2f : 0.7f);

        // ------------------------------------------------------------------ per frame

        /// <summary>Follows the open state, sizes the panel to its list and keeps the rows under the scroll position.
        /// <paramref name="space"/> is the tallest it may be.</summary>
        public void Update(float dt, float space)
        {
            bool open = _controller.TrackerOpen;
            if (_panel.gameObject.activeSelf != open)
            {
                _panel.gameObject.SetActive(open);
                if (open) { _ids.Clear(); Refresh(); }
            }
            if (!open) return;

            float list = _ids.Count == 0 ? 70f : _ids.Count * RowStep - (RowStep - RowHeight);
            float target = Mathf.Min(space, ListTop + list + Pad);
            var size = _panel.sizeDelta;
            if (!Mathf.Approximately(size.y, target))
            {
                size.y = Mathf.Abs(size.y - target) < 0.5f ? target : Mathf.Lerp(size.y, target, 1f - Mathf.Exp(-dt * 16f));
                _panel.sizeDelta = size;
            }
            PlaceRows(false);
        }

        /// <summary>10 Hz: the list and every figure.</summary>
        public void Refresh()
        {
            if (!_panel.gameObject.activeSelf) return;
            var sim = Sim;
            var state = sim.State;

            RebuildList();
            int all = 0;
            for (int s = 0; s < sim.ShellCount; s++) all += sim.GetSatelliteCount(s);
            for (int i = 0; i < _filterLabels.Length; i++)
            {
                bool on = i - 1 == _band;
                Tint(_filterBgs[i], on ? UIFactory.SegmentOnColor : UIFactory.Clear);
                _filterLabels[i].Begin().Append(on ? "<b>" : "<color=#B3C2D8><b>").Append(i == 0 ? "All" : sim.Config.shells[i - 1].name)
                    .Append(on ? "</b>" : "</b></color>").Append(" <size=12><color=#8AA0C0>").AppendInt(i == 0 ? all : sim.GetSatelliteCount(i - 1)).Append("</color></size>");
                _filterLabels[i].Commit();
            }

            _fleetText.Begin().Append("EVERY ").Append(_band < 0 ? "" : sim.Config.shells[_band].name).Append(_band < 0 ? "SATELLITE" : " SAT");
            _fleetText.Commit();
            int shielded = sim.CountShields(_band, out int shieldsOn);
            _shieldSwitch.Set(shielded == 0 ? ModuleState.None : shieldsOn > 0 ? ModuleState.On : ModuleState.Off);
            if (shieldsOn > 0 && shieldsOn < shielded) _shieldSwitch.Note.Begin().AppendInt(shieldsOn).Append('/').AppendInt(shielded).Append(" on");
            _shieldSwitch.Note.Commit();
            for (int i = 0; i < _fleet.Length; i++)
            {
                double cost = sim.GetFleetModuleCost(_band, LaunchMods.Modules[i], out int missing);
                if (missing > 0) _fleet[i].SetPrice(cost, state.money >= cost);
                else _fleet[i].Set(_live.Count == 0 ? ModuleState.None : ModuleState.Fitted);
                _fleet[i].Note.Commit();
            }

            int mods = state.launchMods, shell = state.selectedShell;
            for (int i = 0; i < _new.Length; i++)
            {
                var mod = LaunchMods.Modules[i];
                bool on = LaunchMods.Has(mods, mod);
                _new[i].Set(on ? ModuleState.On : ModuleState.Off);
                _new[i].Note.Begin().Append(on ? "on, +" : "off, +").AppendPercent(sim.Config.LaunchModCost(mod)).Append(" cost");
                _new[i].Note.Commit();
            }
            var nt = _newText.Begin().Append("life in ").Append(sim.Config.shells[shell].name).Append(' ');
            AppendTime(nt, sim.GetSatelliteLifespan(shell, mods) / sim.GetDrain(mods));
            nt.Append("  ·  risk ").AppendPercent(sim.GetNewSatelliteRisk(shell, mods));
            double pay = sim.GetIncomeFactor(shell, state.selectedFamily, mods) / sim.GetIncomeFactor(shell, state.selectedFamily, 0) - 1;
            if (pay > 0.005) nt.Append("  ·  <color=#5CF0AE>+").AppendPercent(pay).Append(" pay</color>");
            _newText.Commit();

            PlaceRows(true);
        }

        private void RebuildList()
        {
            _live.Clear();
            _scratch.Clear();
            var objects = Sim.State.objects;
            for (int i = objects.Count - 1; i >= 0; i--)
            {
                var o = objects[i];
                if (o.kind != ObjectKind.Satellite || _band >= 0 && o.shell != _band) continue;
                _live[o.id] = o;
                _scratch.Add(o.id);
            }

            bool hold = _ids.Count > 0 && RectTransformUtility.RectangleContainsScreenPoint(_viewport, GameInput.MousePosition, null);
            if (hold)
            {
                // New ones go on top, and the scroll moves with them so the rows under the pointer stay put.
                _listed.Clear();
                foreach (int id in _ids) _listed.Add(id);
                _scratch.RemoveAll(_listed.Contains);
                if (_scratch.Count == 0) return;
                _ids.InsertRange(0, _scratch);
                SizeContent();
                _content.anchoredPosition += new Vector2(0, _scratch.Count * RowStep);
                return;
            }
            _ids.Clear();
            _ids.AddRange(_scratch);
            SizeContent();
        }

        private void SizeContent()
        {
            float h = Mathf.Max(0, _ids.Count * RowStep - (RowStep - RowHeight));
            if (_content.sizeDelta.y != h) _content.sizeDelta = new Vector2(0, h);
            bool empty = _ids.Count == 0;
            if (_empty.enabled != empty) _empty.enabled = empty;
        }

        /// <summary>Puts a row on every list entry in view. Rows that changed satellite (or all, with
        /// <paramref name="refresh"/>) get their figures redone.</summary>
        private void PlaceRows(bool refresh)
        {
            float height = _viewport.rect.height, top = Mathf.Max(0, _content.anchoredPosition.y);
            int first = Mathf.Max(0, (int)(top / RowStep)), last = Mathf.Min(_ids.Count - 1, (int)((top + height) / RowStep));
            int used = Mathf.Max(0, last - first + 1);
            while (_rows.Count < used) _rows.Add(new Row(this, _content, _inner));
            int pool = _rows.Count;
            for (int r = 0; r < pool; r++)
            {
                // Each entry keeps the same row while it is in view, so a press on a button survives scrolling.
                int index = first + ((r - first) % pool + pool) % pool;
                bool shown = index <= last;
                _rows[r].Show(shown ? index : -1, shown ? _ids[index] : -1, refresh);
            }
        }

        // ------------------------------------------------------------------ rows

        private sealed class Row
        {
            private readonly SatelliteTracker _owner;
            private readonly Image _background, _border, _icon;
            private readonly BufferedText _name, _time;
            private readonly Meter _life;
            private readonly ModuleButton[] _modules = new ModuleButton[LaunchMods.Modules.Length];
            private int _index = -1, _id = -1;

            public Row(SatelliteTracker owner, Transform content, float width)
            {
                _owner = owner;
                UIFactory.Button("Satellite", content, UIFactory.RowColor, () => { if (_owner._live.ContainsKey(_id)) { _owner._controller.WatchSatellite(_id); GameAudio.Play(Sfx.Click, 0.5f); } }, out _background);
                UIFactory.Place(_background.rectTransform, 0, 0, width, RowHeight);
                UIFactory.Shade(_background, new Color(1.25f, 1.25f, 1.25f), new Color(0.75f, 0.75f, 0.8f));
                var t = _background.transform;
                _border = UIFactory.Border(_background, UIFactory.LineColor);
                _icon = UIFactory.Glyph("Icon", t, Icon.Satellite, UIFactory.Cyan);
                UIFactory.Place(_icon.rectTransform, 12, 9, 20, 20);
                _name = new BufferedText(UIFactory.Display("Name", t, 15, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft));
                _name.Target.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Place(_name.Target.rectTransform, 40, 7, 170, 24);
                _time = new BufferedText(UIFactory.Display("Life", t, 16, UIFactory.TextColor, TextAlignmentOptions.MidlineRight));
                _time.Target.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Place(_time.Target.rectTransform, width - 12 - 170, 7, 170, 24);
                _life = new Meter("LifeBar", t, UIFactory.Green);
                UIFactory.Place(_life.Track, 12, 37, width - 24, 7);
                float w = (width - 24 - Gap * 2) / 3;
                for (int i = 0; i < _modules.Length; i++)
                {
                    var mod = LaunchMods.Modules[i];
                    _modules[i] = new ModuleButton(t, 12 + i * (w + Gap), 52, w, IconFor(mod), ShortName(mod), () => _owner.UseModule(_id, mod));
                }
            }

            public void Show(int index, int id, bool refresh)
            {
                bool on = index >= 0;
                if (_background.gameObject.activeSelf != on) _background.gameObject.SetActive(on);
                if (!on) { _index = _id = -1; return; }
                if (index != _index)
                {
                    _index = index;
                    _background.rectTransform.anchoredPosition = new Vector2(0, -index * RowStep);
                }
                if (id == _id && !refresh) return;
                _id = id;
                Fill();
            }

            private void Fill()
            {
                var sim = _owner.Sim;
                bool watched = _owner._controller.WatchedSatellite == _id;
                bool live = _owner._live.TryGetValue(_id, out var o);
                var n = _name.Begin().Append("<b>SAT ").AppendInt(_id).Append("</b>");
                if (live) n.Append("  <size=12><color=#8AA0C0>").Append(sim.Config.shells[o.shell].name).Append("</color></size>");
                _name.Commit();
                Tint(_background, watched && live ? UIFactory.SelectedRowColor : UIFactory.RowColor);
                Tint(_border, watched && live ? UIFactory.Cyan : UIFactory.LineColor);
                Tint(_icon, live ? UIFactory.Cyan : UIFactory.Hex(0x56657E));

                var time = _time.Begin();
                if (!live)
                {
                    time.Append("<size=13><color=#FF7A7A>").Append(sim.TryGetObject(_id, out _) ? "end of life" : "lost").Append("</color></size>");
                    _life.Set(0f);
                }
                else
                {
                    double drain = sim.GetDrain(o), left = sim.GetLifeFraction(o);
                    // How fast life runs down, when modules change it.
                    if (drain > 1.005) time.Append("<size=12><color=#FF9C6B>x").AppendFixed2(drain).Append(" drain</color></size>  ");
                    else if (drain < 0.995) time.Append("<size=12><color=#5CF0AE>x").AppendFixed2(drain).Append(" drain</color></size>  ");
                    time.Append("<b>");
                    AppendTime(time, sim.GetLifeLeft(o));
                    time.Append("</b>");
                    Color c = left > 0.5 ? UIFactory.Green : left > 0.2 ? UIFactory.Gold : UIFactory.Red;
                    _life.Color = c;
                    _life.Set((float)left);
                    Tint(_time.Target, left > 0.2 ? UIFactory.TextColor : UIFactory.Red);
                }
                _time.Commit();

                for (int i = 0; i < _modules.Length; i++)
                {
                    var mod = LaunchMods.Modules[i];
                    var b = _modules[i];
                    if (!live) b.Set(ModuleState.None);
                    else if (!LaunchMods.Has(o.mods, mod))
                    {
                        double cost = sim.GetModuleCost(o, mod);
                        b.SetPrice(cost, sim.State.money >= cost);
                    }
                    else if (mod == LaunchMod.Shield) b.Set(o.ShieldOn ? ModuleState.On : ModuleState.Off);
                    else b.Set(ModuleState.Fitted);
                    b.Note.Commit();
                }
            }
        }

        private enum ModuleState { None, Price, TooDear, On, Off, Fitted }

        /// <summary>A module's button: icon, name, and under it the price or the state. Change <see cref="Note"/> after
        /// setting the state to say something else, then commit it.</summary>
        private sealed class ModuleButton
        {
            private const float Height = 38f;

            public readonly BufferedText Note;
            private readonly Button _button;
            private readonly Image _bg, _border, _icon;
            private readonly TextMeshProUGUI _name;

            public ModuleButton(Transform parent, float x, float y, float w, Icon icon, string name, UnityEngine.Events.UnityAction onClick)
            {
                _button = UIFactory.Button(name, parent, UIFactory.SegmentColor, onClick, out _bg);
                var colors = _button.colors;
                colors.disabledColor = Color.white; // the state's own colours say it
                _button.colors = colors;
                UIFactory.Place(_bg.rectTransform, x, y, w, Height);
                _border = UIFactory.Border(_bg, UIFactory.LineColor);
                _icon = UIFactory.Glyph("Icon", _bg.transform, icon, UIFactory.LabelColor);
                UIFactory.Place(_icon.rectTransform, 7, 11, 16, 16);
                _name = UIFactory.Text("Name", _bg.transform, 12.5f, UIFactory.TextColor, TextAlignmentOptions.TopLeft, "<b>" + name + "</b>");
                _name.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(_name.rectTransform, 28, 4, 0, 0);
                var note = UIFactory.Text("Note", _bg.transform, 11.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft);
                note.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(note.rectTransform, 28, 19, 0, 0);
                Note = new BufferedText(note, 48);
            }

            public void SetPrice(double cost, bool affordable)
            {
                Set(affordable ? ModuleState.Price : ModuleState.TooDear);
                Note.Begin().Append('$').AppendNumber(cost);
            }

            public void Set(ModuleState state)
            {
                bool lit = state == ModuleState.On || state == ModuleState.Fitted, usable = state == ModuleState.Price || state == ModuleState.On || state == ModuleState.Off;
                if (_button.interactable != usable) _button.interactable = usable;
                Color accent = state == ModuleState.Fitted ? UIFactory.Green : UIFactory.Cyan;
                Tint(_bg, state == ModuleState.On ? UIFactory.SegmentOnColor : state == ModuleState.Fitted ? UIFactory.Alpha(UIFactory.Green, 0.12f) : UIFactory.SegmentColor);
                Tint(_border, lit ? UIFactory.Alpha(accent, 0.8f) : state == ModuleState.Price ? UIFactory.Alpha(UIFactory.Gold, 0.45f) : UIFactory.LineColor);
                Tint(_icon, lit ? accent : usable ? UIFactory.DimTextColor : UIFactory.Hex(0x56657E));
                Tint(_name, lit || usable ? UIFactory.TextColor : UIFactory.Hex(0x7F92B0));
                Tint(Note.Target, lit ? accent : state == ModuleState.Price ? UIFactory.Gold : UIFactory.Hex(0x7F92B0));
                Note.Begin().Append(state == ModuleState.On ? "on" : state == ModuleState.Off ? "off" : state == ModuleState.Fitted ? "fitted" : "-");
            }
        }

        // ------------------------------------------------------------------ helpers

        private static void Tint(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }

        /// <summary>"3m 05s", "1h 02m".</summary>
        private static void AppendTime(CharBuffer b, double seconds)
        {
            long s = (long)System.Math.Max(0, seconds), big = s / 60, small = s % 60;
            char bigUnit = 'm', smallUnit = 's';
            if (big >= 60) { small = big % 60; big /= 60; bigUnit = 'h'; smallUnit = 'm'; }
            if (big > 0) b.AppendInt(big).Append(bigUnit).Append(' ');
            if (big > 0 && small < 10) b.Append('0');
            b.AppendInt(small).Append(smallUnit);
        }

        private static string ShortName(LaunchMod mod)
        {
            switch (mod)
            {
                case LaunchMod.Shield: return "Shield";
                case LaunchMod.SolarPanels: return "Solar";
                default: return "Ion drive";
            }
        }

        private static Icon IconFor(LaunchMod mod)
        {
            switch (mod)
            {
                case LaunchMod.Shield: return Icon.Shield;
                case LaunchMod.SolarPanels: return Icon.Solar;
                default: return Icon.Thruster;
            }
        }
    }
}
