using Orbital.Core;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Esc (the back button on Android) / menu overlay: Resume, New Game (asks for a second click, since it wipes the save),
    /// Quit and the music volume; on touch screens also the sound switch, which is a key elsewhere.
    /// The simulation is paused and the scene goes out of focus while it is open.
    /// </summary>
    public sealed class PauseMenu
    {
        private const float ConfirmWindow = 3f, Width = 440f;
        private static readonly Color NewGameColor = UIFactory.Hex(0x4A2230, 0.85f);

        private readonly GameController _controller;
        private readonly GameObject _root;
        private readonly CanvasGroup _group;
        private readonly RectTransform _panel;
        private readonly TextMeshProUGUI _newGameLabel;
        private readonly Image _newGameBg;
        private float _confirmUntil = -1, _shown;

        public bool IsOpen => _root.activeSelf;

        public PauseMenu(RectTransform canvas, GameController controller)
        {
            _controller = controller;

            // Full-screen dimmer that also swallows clicks on the HUD behind it.
            var dim = UIFactory.Panel("PauseMenu", canvas, UIFactory.Hex(0x02060E, 0.62f), null, true);
            UIFactory.Stretch(dim.rectTransform);
            _root = dim.gameObject;
            _group = _root.AddComponent<CanvasGroup>();

            var glass = UIFactory.Glass("Panel", dim.transform);
            UIFactory.Glow(glass, UIFactory.Alpha(UIFactory.Cyan, 0.35f), UITheme.Cut.Large);
            _panel = UIFactory.Pin(glass.rectTransform, new Vector2(0.5f, 0.5f), 0, 0, Width, ScreenLayout.Touch ? 500 : 448);

            var kicker = UIFactory.Label("Kicker", _panel, "ORBITAL", 13);
            kicker.alignment = TextAlignmentOptions.Top;
            kicker.color = UIFactory.Cyan;
            UIFactory.Place(kicker.rectTransform, 0, 30, Width, 18);
            var title = UIFactory.Display("Title", _panel, 42, UIFactory.TextColor, TextAlignmentOptions.Center, "<b>PAUSED</b>");
            title.characterSpacing = 10;
            UIFactory.Place(title.rectTransform, 0, 48, Width, 54);
            UIFactory.Place(UIFactory.Panel("Line", _panel, UIFactory.Alpha(UIFactory.Cyan, 0.5f), UITheme.FadeRight).rectTransform, Width / 2, 112, 150, 1);
            var mirrored = UIFactory.Place(UIFactory.Panel("Line", _panel, UIFactory.Alpha(UIFactory.Cyan, 0.5f), UITheme.FadeRight).rectTransform, Width / 2, 112, 150, 1);
            mirrored.localScale = new Vector3(-1, 1, 1);

            AddButton("Resume", 136, UIFactory.Hex(0x1E5E86, 0.9f), UIFactory.Cyan, Close, out _);
            _newGameLabel = AddButton("New Game", 208, NewGameColor, UIFactory.Red, OnNewGame, out _newGameBg);
            AddButton("Quit", 280, UIFactory.RowColor, UIFactory.StrongLineColor, Quit, out _);

            AddMusicSlider(350);
            if (ScreenLayout.Touch) AddSoundSwitch(392);

            var hint = UIFactory.Text("Hint", _panel, 14, UIFactory.LabelColor, TextAlignmentOptions.Center, "[Esc] to resume  ·  [H] hides the panels  ·  saves by itself");
            UIFactory.Place(hint.rectTransform, 0, ScreenLayout.Touch ? 452 : 398, Width, 26);

            _root.SetActive(false);
        }

        private TextMeshProUGUI AddButton(string label, float y, Color color, Color edge, UnityEngine.Events.UnityAction onClick, out Image bg)
        {
            UIFactory.Button(label, _panel, color, onClick, out bg);
            UIFactory.Border(bg, UIFactory.Alpha(edge, 0.7f));
            UIFactory.Place(bg.rectTransform, 60, y, Width - 120, 58);
            var t = UIFactory.Display("Label", bg.transform, 20, Color.white, TextAlignmentOptions.Center, label);
            UIFactory.Stretch(t.rectTransform, 4, 4, 4, 4);
            return t;
        }

        private void AddSoundSwitch(float y)
        {
            const float left = 130f;
            var label = UIFactory.Label("Sound", _panel, "SOUND", 13);
            label.alignment = TextAlignmentOptions.Left;
            UIFactory.Place(label.rectTransform, 60, y, left - 60, 42);
            TextMeshProUGUI state = null;
            Image bg = null;
            void Show()
            {
                bool on = GameAudio.Instance == null || !GameAudio.Instance.Muted;
                state.text = on ? "<b>ON</b>" : "OFF";
                bg.color = on ? UIFactory.SegmentOnColor : UIFactory.SegmentColor;
            }
            UIFactory.Button("Sound", _panel, UIFactory.SegmentColor, () =>
            {
                if (GameAudio.Instance != null) GameAudio.Instance.Muted = !GameAudio.Instance.Muted;
                Show();
            }, out bg);
            UIFactory.Border(bg, UIFactory.StrongLineColor);
            UIFactory.Place(bg.rectTransform, left, y, 90, 42);
            state = UIFactory.Display("State", bg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(state.rectTransform);
            Show();
        }

        private void AddMusicSlider(float y)
        {
            const float height = 32f, left = 130f, width = 200f;
            var label = UIFactory.Label("Music", _panel, "MUSIC", 13);
            label.alignment = TextAlignmentOptions.Left;
            UIFactory.Place(label.rectTransform, 60, y, left - 60, height);
            var percent = UIFactory.Text("Percent", _panel, 15, UIFactory.DimTextColor, TextAlignmentOptions.Right);
            UIFactory.Place(percent.rectTransform, left + width, y, Width - 60 - left - width, height);

            // The whole row takes clicks, not just the thin bar.
            var area = UIFactory.Panel("Volume", _panel, UIFactory.Clear, null, true);
            UIFactory.Place(area.rectTransform, left, y, width, height);
            var track = UIFactory.Panel("Track", area.transform, UIFactory.TrackColor, UITheme.Pill);
            UIFactory.Stretch(track.rectTransform, 0, 12, 0, 12);
            var fill = UIFactory.Panel("Fill", track.transform, UIFactory.Cyan, UITheme.Pill);
            UIFactory.Stretch(fill.rectTransform);

            var slider = area.gameObject.AddComponent<Slider>();
            slider.transition = Selectable.Transition.None;
            var nav = slider.navigation;
            nav.mode = Navigation.Mode.None; // as for the buttons: keys belong to the game
            slider.navigation = nav;
            slider.fillRect = fill.rectTransform;
            void Show(float v) => percent.text = Mathf.RoundToInt(v * 100f) + "%";
            slider.value = MusicPlayer.Volume;
            Show(slider.value);
            slider.onValueChanged.AddListener(v => { MusicPlayer.Volume = v; Show(v); });
        }

        public void Open()
        {
            _root.SetActive(true);
            _root.transform.SetAsLastSibling(); // above the HUD
            _controller.MenuOpen = true;
            _shown = 0f;
            Animate();
            if (PostFx.Current != null) PostFx.Current.DefocusTarget = 1f;
            ResetConfirm();
        }

        public void Close()
        {
            _root.SetActive(false);
            _controller.MenuOpen = false;
            if (PostFx.Current != null) PostFx.Current.DefocusTarget = 0f;
        }

        public void Toggle()
        {
            if (IsOpen) Close();
            else Open();
        }

        /// <summary>Per frame while open: the opening motion, and the confirm prompt timing out.</summary>
        public void Update()
        {
            if (_shown < 1f)
            {
                _shown = Mathf.MoveTowards(_shown, 1f, Time.unscaledDeltaTime * 6f);
                Animate();
            }
            if (_confirmUntil >= 0 && Time.unscaledTime > _confirmUntil) ResetConfirm();
        }

        private void Animate()
        {
            float k = 1f - (1f - _shown) * (1f - _shown);
            _group.alpha = k;
            _panel.localScale = Vector3.one * Mathf.Lerp(0.94f, 1f, k);
        }

        private void OnNewGame()
        {
            if (_confirmUntil < 0)
            {
                _confirmUntil = Time.unscaledTime + ConfirmWindow;
                _newGameLabel.text = Wording.For("Sure? Click again\n<size=13>this deletes your save</size>");
                _newGameBg.color = UIFactory.Hex(0xB83434);
                return;
            }
            _controller.MenuOpen = false;
            _controller.NewGame(); // destroys this UI and builds a new one
        }

        private void ResetConfirm()
        {
            _confirmUntil = -1;
            _newGameLabel.text = "New Game";
            _newGameBg.color = NewGameColor;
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
