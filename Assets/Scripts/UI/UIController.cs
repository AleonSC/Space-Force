using Orbital.Core;
using Orbital.Simulation;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Builds the whole UGUI layout at runtime (1920x1080 reference) and keeps it in sync with the simulation.
    /// Reads state; sends commands only through <see cref="GameController"/>.
    /// Text refreshes run at 10 Hz through <see cref="BufferedText"/> (no allocations); cooldown fills update every frame.
    /// Layout: left = economy + shell stats, bottom = shell selector / Launch / Clean / plane / mods, right = event log + upgrades.
    /// </summary>
    public sealed class UIController : MonoBehaviour
    {
        private const float LeftWidth = 400f;
        private const float RightWidth = 420f;
        private const float BottomHeight = 138f;
        private const float Margin = 12f;
        private const float LogHeight = 232f;
        private const float TextRefreshInterval = 0.1f;
        /// <summary>Hold Launch this long to see the trajectory preview (a quick tap just launches).</summary>
        private const float PreviewHoldDelay = 0.15f;

        private GameController _controller;
        private SimulationService Sim => _controller.Sim;

        private BufferedText _money, _income, _sustain, _autoLaunch, _launchLabel, _cleanLabel;
        private BufferedText[] _shellButtonLabels;
        private Image[] _shellButtonBgs;
        private ShellStatsRow[] _shellRows;
        private UpgradeRow[] _upgradeRows;
        private EventLogView _log;
        private Button _launchButton, _cleanButton;
        private HoldButton _launchHold;
        private Image[] _modBgs, _familyBgs;
        private BufferedText[] _familyLabels;
        private PauseMenu _menu;
        private Image _speedBg, _orbitsBg;
        private BufferedText _speedLabel;
        private FollowDebugPanel _followDebug;
        private RecoveryPanel _recovery;
        private Image _recoveryBg;
        private Image _camBg, _autoBg;
        private Button _autoButton;
        private BufferedText _autoToggleLabel;
        private BufferedText _camLabel;
        private BufferedText _date;
        private Image _dateBg;
        private BufferedText[] _modLabels;
#if ENABLE_LEGACY_INPUT_MANAGER
        private bool _spaceHeld, _spaceCancelled;
        private float _spaceDownTime;
#endif
        private Image _launchCooldown, _cleanCooldown;
        private float _textTimer;

        public static UIController Create(Transform parent, GameController controller)
        {
            UIFactory.EnsureEventSystem();
            var canvas = UIFactory.CreateCanvas(parent);
            var ui = canvas.gameObject.AddComponent<UIController>();
            ui.Build(controller, (RectTransform)canvas.transform);
            return ui;
        }

        // ------------------------------------------------------------------ build

        private void Build(GameController controller, RectTransform root)
        {
            _controller = controller;
            BuildLeftPanel(root);
            BuildBottomBar(root);
            BuildEventLog(root);
            BuildUpgradePanel(root);
            BuildCameraButton(root);
            BuildDate(root);
            _followDebug = new FollowDebugPanel(root, (LeftWidth - RightWidth) * 0.5f);
            _recovery = new RecoveryPanel(root, controller, (LeftWidth - RightWidth) * 0.5f, BottomHeight + Margin * 2);
            HoverInfo.Create(root, controller, () => _menu != null && _menu.IsOpen);
            _menu = new PauseMenu(root, controller); // last: drawn above everything
            RefreshTexts();
        }

        private void BuildLeftPanel(RectTransform root)
        {
            var panel = UIFactory.Panel("LeftPanel", root, UIFactory.PanelColor).rectTransform;
            panel.anchorMin = new Vector2(0, 0);
            panel.anchorMax = new Vector2(0, 1);
            panel.pivot = new Vector2(0, 1);
            panel.offsetMin = new Vector2(Margin, BottomHeight + Margin * 2);
            panel.offsetMax = new Vector2(Margin + LeftWidth, -Margin);

            float inner = LeftWidth - 24;
            var title = UIFactory.Text("Title", panel, 20, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft, "ORBITAL: LAUNCH & DEBRIS");
            UIFactory.Place(title.rectTransform, 12, 10, inner, 26);

            _money = new BufferedText(UIFactory.Text("Money", panel, 46, new Color(1f, 0.92f, 0.55f)));
            UIFactory.Place(_money.Target.rectTransform, 12, 38, inner, 56);
            _income = new BufferedText(UIFactory.Text("Income", panel, 22, new Color(0.62f, 0.92f, 0.66f)));
            UIFactory.Place(_income.Target.rectTransform, 12, 96, inner, 28);
            _sustain = new BufferedText(UIFactory.Text("Sustain", panel, 18, UIFactory.TextColor));
            UIFactory.Place(_sustain.Target.rectTransform, 12, 126, inner, 48);

            int n = _controller.Config.shells.Length;
            _shellRows = new ShellStatsRow[n];
            var rowsRoot = UIFactory.Rect("Shells", panel);
            UIFactory.Place(rowsRoot, 12, 182, inner, ShellStatsRow.Height * n);
            for (int i = 0; i < n; i++)
                _shellRows[i] = new ShellStatsRow(rowsRoot, i * ShellStatsRow.Height, inner, i, _controller);
        }

        private void BuildBottomBar(RectTransform root)
        {
            var bar = UIFactory.Panel("BottomBar", root, UIFactory.PanelColor).rectTransform;
            bar.anchorMin = new Vector2(0, 0);
            bar.anchorMax = new Vector2(1, 0);
            bar.pivot = new Vector2(0.5f, 0);
            bar.offsetMin = new Vector2(Margin, Margin);
            bar.offsetMax = new Vector2(-Margin, Margin + BottomHeight);

            float x = 12, y = 12, h = BottomHeight - 24;
            var label = UIFactory.Text("TargetLabel", bar, 16, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft, "TARGET SHELL");
            UIFactory.Place(label.rectTransform, x, 2, 200, 20);

            int n = _controller.Config.shells.Length;
            _shellButtonLabels = new BufferedText[n];
            _shellButtonBgs = new Image[n];
            for (int i = 0; i < n; i++)
            {
                int shell = i;
                UIFactory.Button("Select " + i, bar, UIFactory.RowColor, () => _controller.SelectShell(shell), out var bg);
                UIFactory.Place(bg.rectTransform, x, y + 12, 140, h - 12);
                _shellButtonBgs[i] = bg;
                var t = UIFactory.Text("Label", bg.transform, 20, UIFactory.TextColor, TextAlignmentOptions.Center);
                UIFactory.Stretch(t.rectTransform, 4, 4, 4, 4);
                _shellButtonLabels[i] = new BufferedText(t);
                x += 148;
            }

            x += 16;
            _launchButton = UIFactory.Button("Launch", bar, new Color(0.85f, 0.45f, 0.15f), () => _controller.Launch(), out var launchBg);
            UIFactory.Place(launchBg.rectTransform, x, y, 320, h);
            _launchHold = launchBg.gameObject.AddComponent<HoldButton>();
            _launchCooldown = UIFactory.CooldownOverlay(launchBg.transform);
            var lt = UIFactory.Text("Label", launchBg.transform, 24, Color.white, TextAlignmentOptions.Center);
            UIFactory.Stretch(lt.rectTransform, 6, 6, 6, 6);
            _launchLabel = new BufferedText(lt, 512);
            x += 332;

            _cleanButton = UIFactory.Button("Clean", bar, new Color(0.15f, 0.55f, 0.45f), () => _controller.Clean(), out var cleanBg);
            UIFactory.Place(cleanBg.rectTransform, x, y, 240, h);
            _cleanCooldown = UIFactory.CooldownOverlay(cleanBg.transform);
            var ct = UIFactory.Text("Label", cleanBg.transform, 22, Color.white, TextAlignmentOptions.Center);
            UIFactory.Stretch(ct.rectTransform, 6, 6, 6, 6);
            _cleanLabel = new BufferedText(ct);
            x += 256;

            _autoLaunch = new BufferedText(UIFactory.Text("AutoLaunch", bar, 16, UIFactory.TextColor, TextAlignmentOptions.TopLeft));
            UIFactory.Place(_autoLaunch.Target.rectTransform, x, y - 4, 206, 44);
            _autoButton = UIFactory.Button("AutoToggle", bar, UIFactory.RowColor, () => _controller.ToggleAutoLaunch(), out _autoBg);
            UIFactory.Place(_autoBg.rectTransform, x + 210, y, 90, 38);
            var at = UIFactory.Text("Label", _autoBg.transform, 15, Color.white, TextAlignmentOptions.Center);
            UIFactory.Stretch(at.rectTransform, 2, 2, 2, 2);
            _autoToggleLabel = new BufferedText(at);

            // Orbital plane (inclination family): changes the launch's delta-v cost and which debris it meets.
            int families = _controller.Config.FamilyCount;
            _familyBgs = new Image[families];
            _familyLabels = new BufferedText[families];
            float famW = (300 - 6 * (families - 1)) / (float)families;
            for (int i = 0; i < families; i++)
            {
                int family = i;
                UIFactory.Button("Plane " + i, bar, UIFactory.RowColor, () => _controller.SelectFamily(family), out var bg);
                UIFactory.Place(bg.rectTransform, x + i * (famW + 6), y + 44, famW, h - 44);
                var t = UIFactory.Text("Label", bg.transform, 14, UIFactory.TextColor, TextAlignmentOptions.Center);
                UIFactory.Stretch(t.rectTransform, 2, 2, 2, 2);
                _familyBgs[i] = bg;
                _familyLabels[i] = new BufferedText(t);
            }
            x += 308;

            // Launch loadout: 2x2 toggles, applied to every launch (manual and auto).
            _modBgs = new Image[LaunchMods.Count];
            _modLabels = new BufferedText[LaunchMods.Count];
            const float modW = 196, gap = 6;
            float modH = (h - gap) * 0.5f;
            for (int i = 0; i < LaunchMods.Count; i++)
            {
                var mod = LaunchMods.At(i);
                UIFactory.Button("Mod " + mod, bar, UIFactory.RowColor, () => _controller.Sim.ToggleLaunchMod(mod), out var bg);
                UIFactory.Place(bg.rectTransform, x + (i % 2) * (modW + gap), y + (i / 2) * (modH + gap), modW, modH);
                var t = UIFactory.Text("Label", bg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center);
                UIFactory.Stretch(t.rectTransform, 4, 2, 4, 2);
                _modBgs[i] = bg;
                _modLabels[i] = new BufferedText(t);
            }
        }

        /// <summary>Top-centre toggle for the close-up launch camera.</summary>
        private void BuildCameraButton(RectTransform root)
        {
            UIFactory.Button("LaunchCam", root, UIFactory.RowColor, () => _controller.LaunchCamOn = !_controller.LaunchCamOn, out _camBg);
            var rt = _camBg.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2((LeftWidth - RightWidth) * 0.5f, -Margin);
            rt.sizeDelta = new Vector2(300, 44);
            var t = UIFactory.Text("Label", rt, 18, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(t.rectTransform, 4, 2, 4, 2);
            _camLabel = new BufferedText(t);

            UIFactory.Button("Speed", root, UIFactory.RowColor, () => _controller.CycleTimeScale(), out _speedBg);
            var srt = _speedBg.rectTransform;
            srt.anchorMin = srt.anchorMax = new Vector2(0.5f, 1);
            srt.pivot = new Vector2(0, 1);
            srt.anchoredPosition = new Vector2((LeftWidth - RightWidth) * 0.5f + 158, -Margin);
            srt.sizeDelta = new Vector2(140, 44);
            var stx = UIFactory.Text("Label", srt, 18, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(stx.rectTransform, 4, 2, 4, 2);
            _speedLabel = new BufferedText(stx);

            UIFactory.Button("Orbits", root, UIFactory.RowColor, () => _controller.ShowOrbits = !_controller.ShowOrbits, out _orbitsBg);
            var ort = _orbitsBg.rectTransform;
            ort.anchorMin = ort.anchorMax = new Vector2(0.5f, 1);
            ort.pivot = new Vector2(0, 1);
            ort.anchoredPosition = new Vector2((LeftWidth - RightWidth) * 0.5f + 306, -Margin);
            ort.sizeDelta = new Vector2(140, 44);
            var otx = UIFactory.Text("Label", ort, 18, UIFactory.TextColor, TextAlignmentOptions.Center, "<b>ORBITS</b> <size=14>[O]</size>");
            UIFactory.Stretch(otx.rectTransform, 4, 2, 4, 2);

            UIFactory.Button("Menu", root, UIFactory.RowColor, () => _menu.Open(), out var menuBg);
            var mrt = menuBg.rectTransform;
            mrt.anchorMin = mrt.anchorMax = new Vector2(0.5f, 1);
            mrt.pivot = new Vector2(1, 1);
            mrt.anchoredPosition = new Vector2((LeftWidth - RightWidth) * 0.5f - 158, -Margin);
            mrt.sizeDelta = new Vector2(120, 44);
            var mt = UIFactory.Text("Label", mrt, 18, UIFactory.TextColor, TextAlignmentOptions.Center, "<b>MENU</b> <size=14>[Esc]</size>");
            UIFactory.Stretch(mt.rectTransform, 4, 2, 4, 2);

            UIFactory.Button("Recovery", root, UIFactory.RowColor, () => _controller.RecoveryMode = !_controller.RecoveryMode, out _recoveryBg);
            var rrt = _recoveryBg.rectTransform;
            rrt.anchorMin = rrt.anchorMax = new Vector2(0.5f, 1);
            rrt.pivot = new Vector2(1, 1);
            rrt.anchoredPosition = new Vector2((LeftWidth - RightWidth) * 0.5f - 286, -Margin);
            rrt.sizeDelta = new Vector2(170, 44);
            var rtx = UIFactory.Text("Label", rrt, 18, UIFactory.TextColor, TextAlignmentOptions.Center, "<b>RECOVERY</b> <size=14>[M]</size>");
            UIFactory.Stretch(rtx.rectTransform, 4, 2, 4, 2);
        }

        /// <summary>Top-centre calendar strip under the button row.</summary>
        private void BuildDate(RectTransform root)
        {
            _dateBg = UIFactory.Panel("Date", root, UIFactory.PanelColor);
            var rt = _dateBg.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2((LeftWidth - RightWidth) * 0.5f, -Margin - 44 - 8);
            rt.sizeDelta = new Vector2(420, 60);
            var t = UIFactory.Text("Label", rt, 24, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(t.rectTransform, 4, 2, 4, 2);
            _date = new BufferedText(t);
        }

        private void BuildEventLog(RectTransform root)
        {
            var panel = UIFactory.Panel("EventLog", root, UIFactory.PanelColor).rectTransform;
            panel.anchorMin = panel.anchorMax = new Vector2(1, 1);
            panel.pivot = new Vector2(1, 1);
            panel.anchoredPosition = new Vector2(-Margin, -Margin);
            panel.sizeDelta = new Vector2(RightWidth, LogHeight);
            _log = new EventLogView(panel, Sim);
        }

        private void BuildUpgradePanel(RectTransform root)
        {
            var panel = UIFactory.Panel("Upgrades", root, UIFactory.PanelColor).rectTransform;
            panel.anchorMin = new Vector2(1, 0);
            panel.anchorMax = new Vector2(1, 1);
            panel.pivot = new Vector2(1, 1);
            panel.offsetMin = new Vector2(-Margin - RightWidth, BottomHeight + Margin * 2);
            panel.offsetMax = new Vector2(-Margin, -Margin * 2 - LogHeight);

            var title = UIFactory.Text("Title", panel, 18, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft, "UPGRADES  (scroll)");
            UIFactory.Place(title.rectTransform, 12, 8, RightWidth - 24, 24);

            // ScrollRect > Viewport (RectMask2D) > Content (VerticalLayoutGroup + ContentSizeFitter)
            var viewport = UIFactory.Rect("Viewport", panel);
            UIFactory.Stretch(viewport, 8, 36, 8, 8);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hitArea = viewport.gameObject.AddComponent<Image>(); // receives scroll/drag events over gaps
            hitArea.color = new Color(0, 0, 0, 0);

            var content = UIFactory.Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6;
            layout.padding = new RectOffset(2, 2, 2, 2);
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            var scroll = panel.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;

            var defs = _controller.Config.upgrades;
            _upgradeRows = new UpgradeRow[defs.Length];
            bool headerAdded = false;
            UpgradeCategory current = default;
            for (int i = 0; i < defs.Length; i++)
            {
                if (!headerAdded || defs[i].category != current)
                {
                    current = defs[i].category;
                    headerAdded = true;
                    var header = UIFactory.Text("Header " + current, content, 20, new Color(0.55f, 0.8f, 1f),
                        TextAlignmentOptions.BottomLeft, current.ToString().ToUpperInvariant());
                    var le = header.gameObject.AddComponent<LayoutElement>();
                    le.preferredHeight = 32;
                }
                _upgradeRows[i] = new UpgradeRow(content, i, defs[i], _controller);
            }
        }

        // ------------------------------------------------------------------ update

        private void Update()
        {
            HandleKeyboard();
#if ENABLE_LEGACY_INPUT_MANAGER
            float spaceHeldFor = _spaceHeld && !_spaceCancelled ? Time.unscaledTime - _spaceDownTime : 0f;
#else
            const float spaceHeldFor = 0f;
#endif
            _controller.LaunchPreviewHeld = Mathf.Max(_launchHold.HeldFor, spaceHeldFor) >= PreviewHoldDelay;

            float dt = Time.unscaledDeltaTime;
            _textTimer += dt;
            if (_textTimer >= TextRefreshInterval)
            {
                _textTimer = 0;
                RefreshTexts();
            }
            _log.Update(dt);
            if (!_menu.IsOpen) _recovery.Update(dt);
            RefreshButtons();
        }

        private void HandleKeyboard()
        {
            if (_menu.IsOpen) _menu.Update();
#if ENABLE_LEGACY_INPUT_MANAGER
            // Esc: cancel a held launch, else leave the launch cam, else close the recovery planner, else open/close the pause menu.
            if (Input.GetKeyDown(KeyCode.Escape) && !_spaceHeld)
            {
                if (_menu.IsOpen) _menu.Close();
                else if (_controller.LaunchCamOn) _controller.LaunchCamOn = false;
                else if (_controller.RecoveryMode) _controller.RecoveryMode = false;
                else _menu.Open();
            }
            if (_menu.IsOpen) { _spaceHeld = false; return; } // no game shortcuts behind the menu
            // Space works like the Launch button: hold to preview the trajectory, release to launch, Esc to cancel.
            if (Input.GetKeyDown(KeyCode.Space))
            {
                _spaceHeld = true;
                _spaceCancelled = false;
                _spaceDownTime = Time.unscaledTime;
            }
            if (_spaceHeld && Input.GetKeyDown(KeyCode.Escape)) _spaceCancelled = true;
            if (_spaceHeld && Input.GetKeyUp(KeyCode.Space))
            {
                _spaceHeld = false;
                if (!_spaceCancelled) _controller.Launch();
            }
            if (Input.GetKeyDown(KeyCode.C)) _controller.Clean();
            if (Input.GetKeyDown(KeyCode.P)) _controller.CycleFamily();
            if (Input.GetKeyDown(KeyCode.A)) _controller.ToggleAutoLaunch();
            if (Input.GetKeyDown(KeyCode.T)) _controller.CycleTimeScale();
            if (Input.GetKeyDown(KeyCode.O)) _controller.ShowOrbits = !_controller.ShowOrbits;
            if (Input.GetKeyDown(KeyCode.F)) _controller.LaunchCamOn = !_controller.LaunchCamOn;
            if (Input.GetKeyDown(KeyCode.M)) _controller.RecoveryMode = !_controller.RecoveryMode;
            for (int i = 0; i < _controller.Config.shells.Length && i < 9; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) _controller.SelectShell(i);
#endif
        }

        /// <summary>Per-frame: cooldown fills and interactable flags (cheap, no allocations).</summary>
        private void RefreshButtons()
        {
            var sim = Sim;
            var state = sim.State;
            int shell = state.selectedShell;

            double launchDuration = sim.GetLaunchCooldownDuration();
            _launchCooldown.fillAmount = launchDuration > 0 ? (float)(state.launchCooldown / launchDuration) : 0;
            SetInteractable(_launchButton, sim.CanLaunch(shell));

            _cleanCooldown.fillAmount = (float)(state.cleanCooldown / sim.Config.manualCleanCooldown);
            SetInteractable(_cleanButton, sim.CanClean(shell));

            for (int i = 0; i < _modBgs.Length; i++)
            {
                Color target = sim.HasLaunchMod(LaunchMods.At(i)) ? new Color(0.16f, 0.5f, 0.42f, 1f) : UIFactory.RowColor;
                if (_modBgs[i].color != target) _modBgs[i].color = target;
            }

            bool autoUnlocked = sim.Mods.autoLauncherUnlocked;
            SetInteractable(_autoButton, autoUnlocked);
            Color autoTarget = !autoUnlocked ? UIFactory.RowColor
                : state.autoLaunchPaused ? new Color(0.45f, 0.2f, 0.16f, 1f) : new Color(0.16f, 0.5f, 0.42f, 1f);
            if (_autoBg.color != autoTarget) _autoBg.color = autoTarget;

            Color speedTarget = _controller.TimeScale > 1 ? new Color(0.62f, 0.45f, 0.12f, 1f) : UIFactory.RowColor;
            if (_speedBg.color != speedTarget) _speedBg.color = speedTarget;

            Color orbitsTarget = _controller.ShowOrbits ? new Color(0.2f, 0.42f, 0.7f, 1f) : UIFactory.RowColor;
            if (_orbitsBg.color != orbitsTarget) _orbitsBg.color = orbitsTarget;

            Color recoveryTarget = _controller.RecoveryMode ? new Color(0.62f, 0.45f, 0.12f, 1f) : UIFactory.RowColor;
            if (_recoveryBg.color != recoveryTarget) _recoveryBg.color = recoveryTarget;

            Color camTarget = _controller.LaunchCamOn ? new Color(0.2f, 0.42f, 0.7f, 1f) : UIFactory.RowColor;
            if (_camBg.color != camTarget) _camBg.color = camTarget;

            for (int i = 0; i < _familyBgs.Length; i++)
            {
                Color target = i == state.selectedFamily ? new Color(0.2f, 0.42f, 0.7f, 1f) : UIFactory.RowColor;
                if (_familyBgs[i].color != target) _familyBgs[i].color = target;
            }

            for (int i = 0; i < _shellButtonBgs.Length; i++)
            {
                Color target = i == shell ? new Color(0.2f, 0.42f, 0.7f, 1f) : UIFactory.RowColor;
                if (_shellButtonBgs[i].color != target) _shellButtonBgs[i].color = target;
            }
        }

        private static void SetInteractable(Button b, bool value)
        {
            if (b.interactable != value) b.interactable = value;
        }

        /// <summary>10 Hz: all numeric text.</summary>
        private void RefreshTexts()
        {
            var sim = Sim;
            var state = sim.State;
            var cfg = sim.Config;
            float time = Time.unscaledTime;
            int shell = state.selectedShell;

            bool lost = GameCalendar.ControlLostTime(state) >= 0;
            var d = _date.Begin();
            d.Append(lost ? "<color=#ff4a3a><b>" : "<b>");
            GameCalendar.Append(d, GameCalendar.Now(state, cfg.calendarDaysPerSecond));
            d.Append("</b>");
            if (lost) d.Append("\n<size=14>KESSLER CASCADE: CONTROL LOST</size></color>");
            _date.Commit();
            _dateBg.color = lost ? Color.Lerp(UIFactory.PanelColor, new Color(0.45f, 0.08f, 0.08f, 0.95f), 0.5f + 0.5f * Mathf.Sin(time * 3f)) : UIFactory.PanelColor;

            _money.Begin().Append('$').AppendNumber(state.money);
            _money.Commit();
            _income.Begin().Append('+').Append('$').AppendNumber(sim.IncomePerSecond).Append("/s");
            _income.Commit();

            double mult = sim.SustainabilityMultiplier;
            var s = _sustain.Begin().Append("Sustainability ");
            s.Append(mult >= 0.9 ? "<color=#5cd97a>" : mult >= 0.6 ? "<color=#ffd24a>" : "<color=#ff4a3a>");
            s.Append('x').AppendFixed1(mult).Append(" (").AppendPercent(mult).Append(")</color>\n");
            s.Append("<size=14><color=#8fa0bf>Income x average orbital health</color></size>");
            _sustain.Commit();

            for (int i = 0; i < _shellRows.Length; i++) _shellRows[i].Refresh(sim, time);

            for (int i = 0; i < _shellButtonLabels.Length; i++)
            {
                var b = _shellButtonLabels[i].Begin();
                b.Append("<b>").Append(cfg.shells[i].name).Append("</b>  <size=15>[").AppendInt(i + 1).Append("]</size>\n");
                b.Append("<size=16>$").AppendNumber(sim.GetLaunchCost(i)).Append("  +").AppendNumber(cfg.shells[i].incomePerSatellite * sim.Mods.incomeMultiplier).Append("/s</size>");
                _shellButtonLabels[i].Commit();
            }

            var l = _launchLabel.Begin();
            l.Append("<b>LAUNCH</b> to ").Append(cfg.shells[shell].name).Append("  <size=16>[Space]</size>\n<size=20>");
            l.Append(state.money >= sim.GetLaunchCost(shell) ? "<color=#ffffff>$" : "<color=#ffb0a0>$").AppendNumber(sim.GetLaunchCost(shell));
            l.Append("</color>  <color=#ffd0b0>+").AppendFixed1(sim.GetLaunchDebris(shell)).Append(" debris</color></size>\n<size=15>");
            double fail = sim.GetLaunchFailureChance(shell);
            l.Append(fail < 0.05 ? "<color=#5cd97a>" : fail < 0.2 ? "<color=#ffd24a>" : "<color=#ff4a3a>");
            l.Append("Fail risk ").AppendPercent(fail).Append("</color>");
            l.Append(_controller.LaunchPreviewHeld ? "  <color=#ffffff>release to launch</color>" : "  <color=#c8d0e0>hold to preview</color>");
            _launchLabel.Commit();

            for (int i = 0; i < _modLabels.Length; i++)
            {
                var mod = LaunchMods.At(i);
                bool on = sim.HasLaunchMod(mod);
                var m = _modLabels[i].Begin();
                m.Append(on ? "<b><color=#9fffd8>[x] " : "<b>[ ] ").Append(LaunchMods.Name(mod)).Append(on ? "</color></b>" : "</b>");
                m.Append("\n<size=12><color=#ffd0b0>+").AppendPercent(cfg.LaunchModCost(mod)).Append(" cost</color> ");
                switch (mod)
                {
                    case LaunchMod.Shield: m.Append("stops ").AppendPercent(cfg.shieldSatelliteSaveChance).Append(" of small hits"); break;
                    case LaunchMod.ReusableBooster: m.Append("1st stage flies home"); break;
                    case LaunchMod.StageDisposal: m.Append("upper stage deorbits"); break;
                    case LaunchMod.DeorbitKit: m.Append("no debris at end of life"); break;
                }
                m.Append("</size>");
                _modLabels[i].Commit();
            }

            var c = _cleanLabel.Begin();
            c.Append("<b>CLEAN</b> ").Append(cfg.shells[shell].name).Append("  <size=16>[C]</size>\n<size=18>-")
             .AppendNumber(sim.GetManualCleanAmount()).Append(" debris  ")
             .Append(state.money >= sim.GetCleanCost(shell) ? "<color=#ffffff>$" : "<color=#ffb0a0>$")
             .AppendNumber(sim.GetCleanCost(shell)).Append("</color></size>");
            _cleanLabel.Commit();

            var a = _autoLaunch.Begin();
            if (!sim.Mods.autoLauncherUnlocked) a.Append("<color=#8fa0bf>Auto-launcher locked</color>");
            else if (state.autoLaunchPaused) a.Append("<color=#7fd4ff>Auto-launch</color> <color=#ffb0a0>paused</color>");
            else a.Append("<color=#7fd4ff>Auto</color> every ").AppendFixed1(sim.Mods.autoLaunchInterval).Append("s, next ")
                  .AppendFixed1(System.Math.Max(0, state.autoLaunchTimer)).Append('s');
            a.Append("\n<size=13><color=#8fa0bf>ORBIT PLANE [P]</color></size>");
            _autoLaunch.Commit();

            var at = _autoToggleLabel.Begin();
            if (!sim.Mods.autoLauncherUnlocked) at.Append("<color=#8fa0bf>AUTO</color>");
            else at.Append(state.autoLaunchPaused ? "<b>AUTO OFF</b>" : "<b>AUTO ON</b>");
            at.Append("\n<size=12>[A]</size>");
            _autoToggleLabel.Commit();

            var sp = _speedLabel.Begin();
            sp.Append(_controller.TimeScale > 1 ? "<b>>> x" : "<b>> x").AppendInt(_controller.TimeScale).Append("</b> <size=14>[T]</size>");
            _speedLabel.Commit();

            var cam = _camLabel.Begin();
            cam.Append(_controller.LaunchCamOn ? "<b>LAUNCH CAM</b> on  <size=14>[F / Esc] back</size>"
                                               : "<b>LAUNCH CAM</b>  <size=14>[F] close-up</size>");
            _camLabel.Commit();

            for (int i = 0; i < _familyLabels.Length; i++)
            {
                var f = _familyLabels[i].Begin();
                f.Append("<b>").Append(cfg.FamilyName(i)).Append("</b>\n<size=12>")
                 .AppendFixed1(sim.GetLaunchDeltaV(shell, i) * sim.Physics.kmPerSecondPerUnit).Append(" km/s  x").AppendFixed1(sim.GetFamilyCostFactor(shell, i)).Append("</size>");
                _familyLabels[i].Commit();
            }

            for (int i = 0; i < _upgradeRows.Length; i++) _upgradeRows[i].Refresh(sim);
            _followDebug.Refresh(_controller);
            _recovery.Refresh();
        }
    }
}
