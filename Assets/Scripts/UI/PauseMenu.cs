using Orbital.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Esc / MENU overlay: Resume, New Game (asks for a second click, since it wipes the save) and Quit.
    /// The simulation is paused while it is open.
    /// </summary>
    public sealed class PauseMenu
    {
        private const float ConfirmWindow = 3f;

        private readonly GameController _controller;
        private readonly GameObject _root;
        private readonly TextMeshProUGUI _newGameLabel;
        private readonly Image _newGameBg;
        private float _confirmUntil = -1;

        public bool IsOpen => _root.activeSelf;

        public PauseMenu(RectTransform canvas, GameController controller)
        {
            _controller = controller;

            // Full-screen dimmer that also swallows clicks on the HUD behind it.
            var dim = UIFactory.Panel("PauseMenu", canvas, new Color(0f, 0.01f, 0.03f, 0.72f));
            UIFactory.Stretch(dim.rectTransform, 0, 0, 0, 0);
            _root = dim.gameObject;

            var panel = UIFactory.Panel("Panel", dim.transform, UIFactory.PanelColor).rectTransform;
            panel.anchorMin = panel.anchorMax = panel.pivot = new Vector2(0.5f, 0.5f);
            panel.sizeDelta = new Vector2(420, 380);

            var title = UIFactory.Text("Title", panel, 40, UIFactory.TextColor, TextAlignmentOptions.Center, "PAUSED");
            UIFactory.Place(title.rectTransform, 0, 22, 420, 50);

            AddButton(panel, "Resume", 96, new Color(0.2f, 0.42f, 0.7f), Close, out _);
            _newGameLabel = AddButton(panel, "New Game", 176, new Color(0.55f, 0.22f, 0.16f), OnNewGame, out _newGameBg);
            AddButton(panel, "Quit", 256, UIFactory.RowColor, Quit, out _);

            var hint = UIFactory.Text("Hint", panel, 15, UIFactory.DimTextColor, TextAlignmentOptions.Center, "Esc to resume. Progress autosaves.");
            UIFactory.Place(hint.rectTransform, 0, 336, 420, 26);

            _root.SetActive(false);
        }

        private static TextMeshProUGUI AddButton(RectTransform panel, string label, float y, Color color,
            UnityEngine.Events.UnityAction onClick, out Image bg)
        {
            UIFactory.Button(label, panel, color, onClick, out bg);
            UIFactory.Place(bg.rectTransform, 60, y, 300, 64);
            var t = UIFactory.Text("Label", bg.transform, 24, Color.white, TextAlignmentOptions.Center, label);
            UIFactory.Stretch(t.rectTransform, 4, 4, 4, 4);
            return t;
        }

        public void Open()
        {
            _root.SetActive(true);
            _root.transform.SetAsLastSibling(); // above the HUD
            _controller.Paused = true;
            ResetConfirm();
        }

        public void Close()
        {
            _root.SetActive(false);
            _controller.Paused = false;
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        /// <summary>Per frame while open: the confirm prompt times out.</summary>
        public void Update()
        {
            if (_confirmUntil >= 0 && Time.unscaledTime > _confirmUntil) ResetConfirm();
        }

        private void OnNewGame()
        {
            if (_confirmUntil < 0)
            {
                _confirmUntil = Time.unscaledTime + ConfirmWindow;
                _newGameLabel.text = "Sure? Click again\n<size=15>this deletes your save</size>";
                _newGameBg.color = new Color(0.85f, 0.25f, 0.15f);
                return;
            }
            _controller.Paused = false;
            _controller.NewGame(); // destroys this UI and builds a new one
        }

        private void ResetConfirm()
        {
            _confirmUntil = -1;
            _newGameLabel.text = "New Game";
            _newGameBg.color = new Color(0.55f, 0.22f, 0.16f);
        }

        private void Quit()
        {
            _controller.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }
    }
}
