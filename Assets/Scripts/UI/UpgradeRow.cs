using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>One upgrade card: icon, name, description, level pips and a price button. Texts only change when the
    /// level changes; affordability restyles the button, so steady-state refreshes allocate nothing.</summary>
    public sealed class UpgradeRow
    {
        private const float MinHeight = 98f, TextLeft = 72f, ButtonWidth = 78f;

        private readonly int _index;
        private readonly Button _button;
        private readonly Image _background, _border, _tile, _icon, _costBg, _costBorder, _costGlow;
        private readonly TextMeshProUGUI _cost, _level, _needs;
        private readonly Image[] _pips;
        private int _shownLevel = -1;
        private int _shownState = -1; // 0 = unaffordable, 1 = affordable, 2 = maxed, 3 = needs another upgrade first
        private float _flash;

        public GameObject Root { get; }
        public UpgradeCategory Category { get; }
        public bool Affordable => _shownState == 1;

        public UpgradeRow(Transform content, float width, int index, UpgradeDefinition def, GameController controller)
        {
            _index = index;
            Category = def.category;
            _background = UIFactory.Plate(def.id, content, UIFactory.RowColor);
            UIFactory.Shade(_background, new Color(1.25f, 1.25f, 1.25f), new Color(0.75f, 0.75f, 0.8f));
            _border = UIFactory.Border(_background, UIFactory.LineColor);
            Root = _background.gameObject;

            var t = _background.transform;
            _tile = UIFactory.Plate("Tile", t, UIFactory.SegmentColor);
            UIFactory.Place(_tile.rectTransform, 12, 13, 48, 48);
            _icon = UIFactory.Glyph("Icon", _tile.transform, IconFor(def.id), UIFactory.Cyan);
            UIFactory.Stretch(_icon.rectTransform, 11, 11, 11, 11);
            _level = UIFactory.Text("Level", t, 11.5f, UIFactory.LabelColor, TextAlignmentOptions.Top);
            UIFactory.Place(_level.rectTransform, 6, 66, 60, 16);

            float textW = width - TextLeft - ButtonWidth - 22;
            var title = UIFactory.Display("Title", t, 15.5f, UIFactory.TextColor, TextAlignmentOptions.TopLeft, def.displayName);
            UIFactory.Place(title.rectTransform, TextLeft, 11, textW + 6, 20);
            var desc = UIFactory.Text("Desc", t, 13, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft, def.description);
            // Cards grow with their description, so nothing is cut off.
            float titleH = title.GetPreferredValues(def.displayName, textW + 6, 0).y, descH = desc.GetPreferredValues(def.description, textW, 0).y;
            title.rectTransform.sizeDelta = new Vector2(textW + 6, titleH);
            UIFactory.Place(desc.rectTransform, TextLeft, 13 + titleH, textW, descH);
            float height = Mathf.Max(MinHeight, 13 + titleH + descH + 22);
            var layout = Root.AddComponent<LayoutElement>();
            layout.preferredHeight = layout.minHeight = height;

            int max = Mathf.Max(1, def.maxLevel);
            _pips = new Image[max];
            float step = Mathf.Min(20f, (textW + 4) / max);
            for (int i = 0; i < max; i++)
            {
                _pips[i] = UIFactory.Panel("Pip " + i, t, UIFactory.TrackColor, UITheme.Pill);
                UIFactory.Pin(_pips[i].rectTransform, Vector2.zero, TextLeft + i * step, 11, step - 4, 4);
            }
            if (!string.IsNullOrEmpty(def.requires))
            {
                // In place of the pips, until it can be bought.
                var first = controller.Config.upgrades[controller.Config.FindUpgradeIndex(def.requires)];
                _needs = UIFactory.Text("Needs", t, 12.5f, UIFactory.Gold, TextAlignmentOptions.BottomLeft,
                    "Needs " + first.displayName + (first.maxLevel > 1 ? " Lv " + def.requiredLevel : ""));
                UIFactory.Pin(_needs.rectTransform, Vector2.zero, TextLeft, 6, textW + 6, 17);
            }

            _button = UIFactory.Button("Buy", t, UIFactory.Gold, () => { controller.BuyUpgrade(index); _flash = 1f; }, out _costBg);
            UIFactory.Pin(_costBg.rectTransform, new Vector2(1, 0.5f), -12, 0, ButtonWidth, 44);
            var colors = _button.colors;
            colors.disabledColor = Color.white; // unaffordable and maxed are styled below
            _button.colors = colors;
            _costGlow = UIFactory.Glow(_costBg, UIFactory.Clear);
            _costBorder = UIFactory.Border(_costBg, UIFactory.Clear);
            _cost = UIFactory.Display("Cost", _costBg.transform, 16, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(_cost.rectTransform, 2, 2, 2, 2);
        }

        private static Icon IconFor(string id)
        {
            switch (id)
            {
                case "launch_cost": return Icon.Coin;
                case "launch_cooldown": return Icon.Rocket;
                case "reusable_boosters": return Icon.Booster;
                case "auto_launcher": return Icon.Auto;
                case "heavy_lift": return Icon.Rocket;
                case "global_network": return Icon.Orbit;
                case "ore_refinery": return Icon.Asteroid;
                case "sat_lifespan": return Icon.Clock;
                case "sat_income": return Icon.Satellite;
                case "sat_deorbit": return Icon.Disposal;
                case "formation_flying": return Icon.Formation;
                case "avoidance": return Icon.Radar;
                case "catalog": return Icon.List;
                case "gunnery": return Icon.Gun;
                case "targeting": return Icon.Target;
                case "nets": return Icon.Hunter;
                case "lasers": return Icon.Laser;
                case "laser": return Icon.Laser;
                case "salvage": return Icon.Recycle;
                case "sweepers": return Icon.Sweeper;
                default: return Icon.Star;
            }
        }

        public void Refresh(SimulationService sim)
        {
            var def = sim.Config.upgrades[_index];
            int level = sim.State.upgrades[_index].level;
            bool maxed = level >= def.maxLevel;
            if (level != _shownLevel)
            {
                // Rare (only on purchase), so string building here is fine.
                _shownLevel = level;
                _level.text = "Lv " + level + "/" + def.maxLevel;
                for (int i = 0; i < _pips.Length; i++) _pips[i].color = i < level ? maxed ? UIFactory.Green : UIFactory.Cyan : UIFactory.TrackColor;
                _shownState = -1; // price changed: restyle
            }

            if (_flash > 0f)
            {
                // Just bought: the card lights up and settles.
                _flash = Mathf.Max(0f, _flash - 0.2f);
                _background.color = Color.Lerp(UIFactory.RowColor, UIFactory.Alpha(UIFactory.Cyan, 0.5f), _flash);
            }

            int state = maxed ? 2 : !sim.IsUpgradeUnlocked(_index) ? 3 : sim.CanAffordUpgrade(_index) ? 1 : 0;
            if (state == _shownState) return;
            bool locked = state == 3;
            if (_shownState < 0 || locked != (_shownState == 3))
            {
                _cost.text = maxed ? "MAX" : locked ? "LOCKED" : "$" + NumberFormatter.Format(sim.GetUpgradeCost(_index));
                if (_needs != null) _needs.gameObject.SetActive(locked);
                foreach (var pip in _pips) pip.gameObject.SetActive(!locked);
            }
            _shownState = state;
            _button.interactable = state == 1;
            _costBg.color = state == 1 ? UIFactory.Gold : UIFactory.Clear;
            _costGlow.color = state == 1 ? UIFactory.Alpha(UIFactory.Amber, 0.55f) : UIFactory.Clear;
            _costBorder.color = state == 1 ? UIFactory.Alpha(Color.white, 0.5f) : state == 2 ? UIFactory.Alpha(UIFactory.Green, 0.5f) : UIFactory.StrongLineColor;
            _cost.color = state == 1 ? UIFactory.Ink : state == 2 ? UIFactory.Green : UIFactory.Hex(0x7F92B0);
            _border.color = state == 1 ? UIFactory.Alpha(UIFactory.Gold, 0.45f) : UIFactory.LineColor;
            _icon.color = state == 2 ? UIFactory.Green : state == 1 ? UIFactory.Cyan : UIFactory.Hex(0x6F8AB0);
            _tile.color = state == 0 || locked ? UIFactory.SegmentColor : UIFactory.Alpha(state == 2 ? UIFactory.Green : UIFactory.Cyan, 0.14f);
        }
    }
}
