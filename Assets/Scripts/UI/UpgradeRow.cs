using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>One upgrade card: name, description, level pips and a price button. Texts only change when the
    /// level changes; affordability restyles the button, so steady-state refreshes allocate nothing.</summary>
    public sealed class UpgradeRow
    {
        public const float Height = 92f;

        private readonly int _index;
        private readonly Button _button;
        private readonly Image _costBg;
        private readonly Outline _costBorder;
        private readonly TextMeshProUGUI _cost;
        private readonly Image[] _pips;
        private int _shownLevel = -1;
        private int _shownState = -1; // 0 = unaffordable, 1 = affordable, 2 = maxed

        public GameObject Root { get; }
        public UpgradeCategory Category { get; }
        public bool Affordable => _shownState == 1;

        public UpgradeRow(Transform content, int index, UpgradeDefinition def, GameController controller)
        {
            _index = index;
            Category = def.category;
            var bg = UIFactory.Panel(def.id, content, UIFactory.RowColor);
            UIFactory.Border(bg, UIFactory.LineColor);
            Root = bg.gameObject;
            var layout = Root.AddComponent<LayoutElement>();
            layout.preferredHeight = Height;
            layout.minHeight = Height;

            var t = bg.transform;
            var title = UIFactory.Text("Title", t, 17, UIFactory.TextColor, TextAlignmentOptions.TopLeft, "<b>" + def.displayName + "</b>");
            UIFactory.Stretch(title.rectTransform, 14, 12, 110, 50);
            var desc = UIFactory.Text("Desc", t, 13, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, def.description);
            UIFactory.Stretch(desc.rectTransform, 14, 36, 110, 20);

            _pips = new Image[Mathf.Max(1, def.maxLevel)];
            for (int i = 0; i < _pips.Length; i++)
            {
                var pip = UIFactory.Panel("Pip " + i, t, UIFactory.StrongLineColor);
                pip.raycastTarget = false;
                var rt = pip.rectTransform;
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0, 0);
                rt.anchoredPosition = new Vector2(14 + i * 26, 12);
                rt.sizeDelta = new Vector2(22, 4);
                _pips[i] = pip;
            }

            _button = UIFactory.Button("Buy", t, UIFactory.Gold, () => controller.BuyUpgrade(index), out _costBg);
            var brt = _costBg.rectTransform;
            brt.anchorMin = brt.anchorMax = brt.pivot = new Vector2(1, 0.5f);
            brt.anchoredPosition = new Vector2(-14, 0);
            brt.sizeDelta = new Vector2(84, 44);
            _costBorder = UIFactory.Border(_costBg, new Color(0, 0, 0, 0));
            _cost = UIFactory.Text("Cost", _costBg.transform, 16, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(_cost.rectTransform, 2, 2, 2, 2);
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
                _cost.text = maxed ? "<b>MAX</b>" : "<b>$" + NumberFormatter.Format(sim.GetUpgradeCost(_index)) + "</b>";
                for (int i = 0; i < _pips.Length; i++) _pips[i].color = i < level ? UIFactory.Cyan : UIFactory.StrongLineColor;
                _shownState = -1; // price changed: restyle
            }

            int state = maxed ? 2 : sim.CanAffordUpgrade(_index) ? 1 : 0;
            if (state == _shownState) return;
            _shownState = state;
            _button.interactable = state == 1;
            // Keep the disabled tint off: unaffordable/maxed are styled explicitly.
            var colors = _button.colors;
            colors.disabledColor = Color.white;
            _button.colors = colors;
            _costBg.color = state == 1 ? UIFactory.Gold : new Color(0, 0, 0, 0);
            _costBorder.effectColor = state == 1 ? new Color(0, 0, 0, 0) : UIFactory.StrongLineColor;
            _cost.color = state == 1 ? UIFactory.Hex(0x1A1204) : state == 2 ? UIFactory.Green : UIFactory.Hex(0x6B7A92);
        }
    }
}
