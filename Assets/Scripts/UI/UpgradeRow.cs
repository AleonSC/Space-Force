using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>One upgrade in the scrollable list. Texts only change when the level changes; affordability
    /// toggles the button's interactable state, so steady-state refreshes allocate nothing.</summary>
    public sealed class UpgradeRow
    {
        public const float Height = 78f;

        private readonly int _index;
        private readonly Button _button;
        private readonly Image _background;
        private readonly TextMeshProUGUI _title, _cost;
        private int _shownLevel = -1;
        private int _shownState = -1; // 0 = unaffordable, 1 = affordable, 2 = maxed

        public UpgradeRow(Transform content, int index, UpgradeDefinition def, GameController controller)
        {
            _index = index;
            _button = UIFactory.Button(def.id, content, UIFactory.RowColor, () => controller.BuyUpgrade(index), out _background);
            var layout = _background.gameObject.AddComponent<LayoutElement>();
            layout.preferredHeight = Height;
            layout.minHeight = Height;

            var t = _background.transform;
            _title = UIFactory.Text("Title", t, 19, UIFactory.TextColor);
            UIFactory.Stretch(_title.rectTransform, 12, 6, 110, 40);
            var desc = UIFactory.Text("Desc", t, 15, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft, def.description);
            UIFactory.Stretch(desc.rectTransform, 12, 32, 12, 4);
            _cost = UIFactory.Text("Cost", t, 19, UIFactory.TextColor, TextAlignmentOptions.TopRight);
            UIFactory.Stretch(_cost.rectTransform, 200, 6, 12, 40);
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
                _title.text = def.displayName + "  <size=15><color=#8fa0bf>Lv " + level + "/" + def.maxLevel + "</color></size>";
                _cost.text = maxed ? "MAX" : "$" + NumberFormatter.Format(sim.GetUpgradeCost(_index));
            }

            int state = maxed ? 2 : sim.CanAffordUpgrade(_index) ? 1 : 0;
            if (state == _shownState) return;
            _shownState = state;
            _button.interactable = state == 1;
            _background.color = state == 2 ? new Color(0.10f, 0.22f, 0.16f, 0.95f)
                              : state == 1 ? new Color(0.15f, 0.30f, 0.50f, 1f)
                              : UIFactory.RowColor;
            _cost.color = state == 1 ? new Color(0.6f, 1f, 0.7f) : state == 2 ? new Color(0.5f, 0.85f, 0.6f) : new Color(1f, 0.55f, 0.5f);
        }
    }
}
