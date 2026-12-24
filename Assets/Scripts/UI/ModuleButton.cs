using Orbital.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    public enum ModuleState { None, Price, TooDear, On, Off, Fitted }

    /// <summary>A small button: icon, name, and under it a price or the state it is in. Change <see cref="Note"/> after
    /// setting the state to say something else, then commit it.</summary>
    public sealed class ModuleButton
    {
        private const float Height = 38f;

        public readonly BufferedText Note;
        public Graphic Background => _bg;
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

        private static void Tint(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }
    }
}
