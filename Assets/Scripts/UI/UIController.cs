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
    /// Builds the whole UGUI layout at runtime (1920x1080 reference; phones get a layout of their own, see
    /// <see cref="Compact"/> and UIController.Compact.cs) and keeps it in sync with the simulation.
    /// Reads state; sends commands only through <see cref="GameController"/>.
    /// Text refreshes run at 10 Hz through <see cref="BufferedText"/> (no allocations); cooldown fills update every frame.
    /// Everything is docked to an edge and the middle stays clear: top bar = money, health, totals, date and view controls;
    /// left = shell cards (also the target picker) over the next goal and mission log; right = tabbed upgrades or, instead of
    /// them, the satellite tracker or the Moon base, over the mining planner and the launch cam's telemetry; bottom = the action dock (plane,
    /// mission add-ons, Sweep, Launch, Auto) with the choice of payload and collision warnings above it. Each is a <see cref="Drawer"/> that can be slid off its edge ([H] for all).
    /// </summary>
    public sealed partial class UIController : MonoBehaviour
    {
        /// <summary>Screen edges covered by the open panels, including their gap to the edge.</summary>
        private static float TopBarHeight => Compact ? 58f : 72f;
        private static float LeftWidth => Compact ? 316f : 320f;
        private static float RightWidth => Compact ? 376f : 380f;
        private static float DockHeight => Compact ? 62f : 72f;
        private const float LogHeight = 166f, TelemetryHeight = 146f;
        /// <summary>Gap between the panels and the edge of the screen.</summary>
        private static float Edge => Compact ? 6f : 10f;
        /// <summary>Where the upgrade cards start below the top of their panel.</summary>
        private const float UpgradeListTop = 110f;
        private const float Pad = 16f;
        private const float TextRefreshInterval = 0.1f;
        /// <summary>Hold Launch this long to see the trajectory preview (a quick tap just launches).</summary>
        private const float PreviewHoldDelay = 0.15f;

        private static readonly int CanvasId = Shader.PropertyToID("_OrbitalCanvas");

        private GameController _controller;
        /// <summary>The whole canvas, and the part of it clear of camera cutouts and the like, which holds the panels.</summary>
        private RectTransform _root, _safe;
        private CanvasScaler _scaler;
        private SimulationService Sim => _controller.Sim;

        // Top bar
        private BufferedText _money, _healthText, _satsTotal, _debrisTotal, _lostTotal, _salvageTotal;
        private GameObject _salvageRoot;
        private Gauge _health;
        private ToggleChip _cam, _orbits, _recoveryToggle, _trackerToggle, _moonToggle;
        private Image[] _speedBgs;
        private Image _pauseBg, _pauseIcon;
        private RectTransform _pausedSign;

        // Panels
        private ShellStatsRow[] _shellRows;
        private UpgradeRow[] _upgradeRows;
        private readonly List<UpgradeCategory> _tabs = new List<UpgradeCategory>();
        private Image[] _tabBgs, _tabMarks;
        private float _tabInner;
        private bool _cleanupTabShown = true;
        private BufferedText[] _tabLabels;
        private int _tab = -1;
        private ScrollRect _upgradeScroll;
        private EventLogView _log;
        private BufferedText _date;
        private Image _dateBg;

        // Dock
        private BufferedText _launchTitle, _launchCost, _launchNote, _cleanLabel, _autoStatus;
        private Button _launchButton, _cleanButton, _autoButton;
        private HoldButton _launchHold;
        private Image _launchCooldown, _launchGlow, _cleanCooldown, _cleanGlow, _cleanIcon;
        private Sheen _launchSheen;
        private HoldButton _cleanHold;
        private PayloadPicker _payloads;
        private Image[] _familyBgs, _modBgs, _modIcons, _familyBorders, _modBorders;
        private BufferedText[] _modCosts;
        private TextMeshProUGUI[] _familyName;
        private int _familyNamesFor = -1;
        private BufferedText[] _familyCost;
        private readonly CharBuffer _tip = new CharBuffer(512);
        private Image _autoTrack, _autoKnobImage, _autoTarget;
        private BufferedText _autoTargetName;
        private RectTransform _autoKnob;

        // Panels that slide off their edge.
        private Drawer _topDrawer, _shellDrawer, _logDrawer, _upgradeDrawer, _trackerDrawer, _moonDrawer, _recoveryDrawer, _telemetryDrawer, _dockDrawer;
        private Drawer[] _drawers;
        private OrbitCamera _camera;
        private SweepCam _sweepCam;
        private SweepWindow _sweepWindow;
        private TipLayer _tips;

        private PauseMenu _menu;
        private FollowDebugPanel _followDebug;
        private RecoveryPanel _recovery;
        private SatelliteTracker _tracker;
        private MoonPanel _moon;
        private bool _spaceHeld, _spaceCancelled;
        private float _spaceDownTime;
        private float _textTimer;

        // Feedback: popups, banners, goals, danger cues and the money counter's motion.
        private FloatingText _popups;
        private Banner _banner;
        private MilestoneTracker _milestones;
        private DangerOverlay _danger;
        private CollisionAlerts _alerts;
        private RectTransform _moneyRt, _launchRt, _upgradePanel;
        private Vector2 _launchHome;
        private double _moneyShown;
        private float _moneyPunch, _moneyGain, _moneyFlash, _launchShake, _launchGlowShown;
        private long _moneyCursor;

        public static UIController Create(Transform parent, GameController controller, OrbitCamera camera, SweepCam sweepCam)
        {
            UIFactory.EnsureEventSystem();
            var canvas = UIFactory.CreateCanvas(parent);
            var ui = canvas.gameObject.AddComponent<UIController>();
            ui._camera = camera;
            ui._sweepCam = sweepCam;
            ui.Build(controller, (RectTransform)canvas.transform);
            return ui;
        }

        // ------------------------------------------------------------------ build

        private void Build(GameController controller, RectTransform root)
        {
            _controller = controller;
            _root = root;
            _danger = new DangerOverlay(controller);
            _scaler = root.GetComponent<CanvasScaler>();
            _safe = UIFactory.Rect("Safe", root);
            FitScreen();
            RectTransform goal = null;
            if (Compact) goal = BuildSmallSide(_safe);
            else BuildShellPanel(_safe);
            BuildUpgradePanel(_safe);
            BuildTracker(_safe);
            BuildMoon(_safe);
            BuildRecovery(_safe);
            BuildTelemetry(_safe);
            if (!Compact) goal = BuildLog(_safe);
            if (Compact) BuildSmallDock(_safe);
            else BuildDock(_safe);
            BuildTopBar(_safe);
            _drawers = System.Array.FindAll(new[] { _topDrawer, _shellDrawer, _logDrawer, _upgradeDrawer, _trackerDrawer, _moonDrawer, _recoveryDrawer, _telemetryDrawer, _dockDrawer }, d => d != null);
            HoverInfo.Create(_safe, controller, () => _menu != null && _menu.IsOpen);
            BuildFeedback(_safe, goal);
            _tips = new TipLayer(_safe);
            _menu = new PauseMenu(root, controller); // last: drawn above everything
            SelectTab(0);
            LayoutTabs();
            RefreshTexts();
        }

        /// <summary>Sizes the canvas to the screen and keeps the panels clear of its cutouts.</summary>
        private void FitScreen()
        {
            _scaler.referenceResolution = ScreenLayout.Reference;
            UIFactory.Stretch(_safe, ScreenLayout.Left, ScreenLayout.Top, ScreenLayout.Right, ScreenLayout.Bottom);
            var events = UnityEngine.EventSystems.EventSystem.current;
            if (ScreenLayout.Touch && events != null) events.pixelDragThreshold = Mathf.RoundToInt(ScreenLayout.DragThreshold);
            if (_drawers == null) return;
            foreach (var d in _drawers) d.Place();
        }

        /// <summary>Anchors to the parent's right edge, vertically centred, <paramref name="right"/> px in.</summary>
        private static RectTransform PlaceRight(RectTransform rt, float right, float w, float h) =>
            UIFactory.Pin(rt, new Vector2(1, 0.5f), -right, 0, w, h);

        private void BuildTopBar(RectTransform root)
        {
            float height = TopBarHeight - Edge;
            var bar = UIFactory.Glass("TopBar", root).rectTransform;
            bar.anchorMin = new Vector2(0, 1);
            bar.anchorMax = new Vector2(1, 1);
            bar.pivot = new Vector2(0.5f, 1);
            bar.offsetMin = new Vector2(Edge, -TopBarHeight);
            bar.offsetMax = new Vector2(-Edge, -Edge);
            if (Compact)
            {
                FillSmallTopBar(bar, height);
                _topDrawer = new Drawer("status bar", bar, Drawer.Side.Top, Edge, Icon.Coin, 0, 168, 0.1f);
                return;
            }

            UIFactory.Place(UIFactory.Glyph("Logo", bar, Icon.Orbit, UIFactory.Cyan).rectTransform, 20, 16, 30, 30);
            VerticalLine(bar, 62);

            BuildMoney(bar, 78, 300, height, 33);
            VerticalLine(bar, 374);

            _health = new Gauge("Health", bar, 13);
            UIFactory.Place(_health.Root, 390, 6, 50, 50);
            var healthLabel = UIFactory.Text("HealthLabel", bar, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, "Orbital health");
            UIFactory.Place(healthLabel.rectTransform, 450, 13, 110, 18);
            _healthText = new BufferedText(UIFactory.Display("HealthValue", bar, 15, UIFactory.TextColor));
            UIFactory.Place(_healthText.Target.rectTransform, 450, 30, 110, 20);
            VerticalLine(bar, 562);

            _satsTotal = Total(bar, 578, 104, Icon.Satellite, "Satellites", UIFactory.TextColor, out _);
            _debrisTotal = Total(bar, 682, 132, Icon.Debris, "Tracked debris", UIFactory.TextColor, out _);
            _lostTotal = Total(bar, 814, 88, Icon.Lost, "Lost", UIFactory.TextColor, out _);
            _salvageTotal = Total(bar, 902, 100, Icon.Recycle, "Salvage", UIFactory.Gold, out _salvageRoot);
            _salvageRoot.SetActive(false);

            VerticalLine(bar, 1008);
            BuildDate(bar, 1012, 112, height, 17);

            // Right-hand controls, laid out from the right edge.
            const float h = 40, gap = 5;
            float right = 16;
            UIFactory.Button("Menu", bar, UIFactory.SegmentColor, () => _menu.Open(), out var menuBg);
            UIFactory.Border(menuBg, UIFactory.StrongLineColor);
            PlaceRight(menuBg.rectTransform, right, h, h);
            UIFactory.Stretch(UIFactory.Glyph("Icon", menuBg.transform, Icon.Menu, UIFactory.TextColor).rectTransform, 10, 10, 10, 10);
            right += h + gap;

            _cam = new ToggleChip(bar, "Cam", "F", Icon.Camera, UIFactory.Cyan, () => _controller.LaunchCamOn = !_controller.LaunchCamOn);
            PlaceRight(_cam.Root, right, 90, h);
            Tip.Attach(_cam.Root.GetComponent<Image>(), Tip.Side.Below, () => "<b>Launch cam</b>\nFollows the newest launch from close by.");
            right += 90 + gap;
            _orbits = new ToggleChip(bar, "Orbits", "O", Icon.Orbit, UIFactory.Cyan, () => _controller.ShowOrbits = !_controller.ShowOrbits);
            PlaceRight(_orbits.Root, right, 104, h);
            right += 104 + gap;
            _recoveryToggle = new ToggleChip(bar, "Mining", "M", Icon.Asteroid, UIFactory.Gold, ToggleRecovery);
            PlaceRight(_recoveryToggle.Root, right, 108, h);
            right += 108 + gap;
            _moonToggle = new ToggleChip(bar, "Moon", "B", Icon.Moon, UIFactory.Gold, ToggleMoon);
            PlaceRight(_moonToggle.Root, right, 98, h);
            right += 98 + gap;
            _trackerToggle = new ToggleChip(bar, "Tracker", "S", Icon.Satellite, UIFactory.Cyan, ToggleTracker);
            PlaceRight(_trackerToggle.Root, right, 110, h);
            right += 110 + gap;

            // Time: a segmented control with pause, then one segment per speed ([T] cycles).
            int speeds = GameController.Speeds.Length;
            const float segW = 28f;
            var seg = UIFactory.Plate("Speed", bar, UIFactory.SegmentColor);
            UIFactory.Border(seg, UIFactory.LineColor);
            PlaceRight(seg.rectTransform, right, segW * (speeds + 1) + 6, h);
            UIFactory.Button("Pause", seg.transform, UIFactory.Clear, ToggleClock, out _pauseBg);
            UIFactory.Place(_pauseBg.rectTransform, 3, 3, segW, h - 6);
            _pauseIcon = UIFactory.Glyph("Icon", _pauseBg.transform, Icon.Pause, UIFactory.TextColor);
            UIFactory.Pin(_pauseIcon.rectTransform, new Vector2(0.5f, 0.5f), 0, 0, 17, 17);
            Tip.Attach(_pauseBg, Tip.Side.Below, PauseTip);
            _speedBgs = new Image[speeds];
            for (int i = 0; i < speeds; i++)
            {
                float speed = GameController.Speeds[i];
                string label = speed < 1f ? "\u00bdx" : (int)speed + "x";
                UIFactory.Button(label, seg.transform, UIFactory.Clear, () => _controller.SetSpeed(speed), out var bg);
                UIFactory.Place(bg.rectTransform, 3 + (i + 1) * segW, 3, segW, h - 6);
                Tip.Attach(bg, Tip.Side.Below, () => "<b>Game speed " + label + "</b>\n[T] next, [Shift+T] back.");
                var t = UIFactory.Display("Label", bg.transform, 14.5f, UIFactory.TextColor, TextAlignmentOptions.Center, label);
                UIFactory.Stretch(t.rectTransform);
                _speedBgs[i] = bg;
            }
            _topDrawer = new Drawer("status bar", bar, Drawer.Side.Top, Edge, Icon.Coin, 0, 168, 0.1f);
        }

        private string PauseTip() => _controller.ClockStopped ? "<b>Paused</b> [Z]\nClick to go on."
            : "<b>Pause</b> [Z]\nStops the clock. You can still look around, plan, buy and launch.";

        private void BuildMoney(RectTransform bar, float x, float w, float height, float size)
        {
            _money = new BufferedText(UIFactory.Display("Money", bar, size, UIFactory.Gold, TextAlignmentOptions.MidlineLeft));
            _money.Target.textWrappingMode = TextWrappingModes.NoWrap;
            _moneyRt = UIFactory.Place(_money.Target.rectTransform, x, 0, w, height);
            _moneyRt.pivot = new Vector2(0, 0.5f); // punch scales from the left edge, centred vertically
            _moneyRt.anchoredPosition = new Vector2(x, -height * 0.5f);
            _moneyShown = _controller.State.money;
            _moneyCursor = _controller.Sim.Events.Head;
        }

        /// <summary>Calendar: flashes red once control is lost.</summary>
        private void BuildDate(RectTransform bar, float x, float w, float height, float size)
        {
            _dateBg = UIFactory.Plate("Date", bar, UIFactory.Clear, UITheme.Cut.Small, true);
            UIFactory.Place(_dateBg.rectTransform, x, 4, w, height - 8);
            var date = UIFactory.Display("Label", _dateBg.transform, size, UIFactory.TextColor, TextAlignmentOptions.Center);
            date.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(date.rectTransform);
            _date = new BufferedText(date);
            Tip.Attach(_dateBg, Tip.Side.Below, () => GameCalendar.ControlLostTime(Sim.State) >= 0
                ? "<b>Control lost</b>\nThe calendar stopped when the Kessler cascade began." : "Today, counted from Sputnik 1 in October 1957.");
        }

        private static void VerticalLine(RectTransform bar, float x) =>
            UIFactory.Place(UIFactory.Panel("Divider", bar, UIFactory.LineColor).rectTransform, x, 14, 1, TopBarHeight - Edge - 28);

        /// <summary>A figure in the top bar: icon, value, and what it is underneath.</summary>
        private static BufferedText Total(RectTransform bar, float x, float w, Icon icon, string label, Color color, out GameObject root)
        {
            float height = TopBarHeight - Edge, top = height * 0.5f - 20;
            var rt = UIFactory.Place(UIFactory.Rect(label, bar), x, 0, w, height);
            root = rt.gameObject;
            UIFactory.Place(UIFactory.Glyph("Icon", rt, icon, UIFactory.LabelColor).rectTransform, 0, top + 10, 20, 20);
            var v = new BufferedText(UIFactory.Display("Value", rt, 18, color), 64);
            v.Target.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Place(v.Target.rectTransform, 28, top, w - 28, 22);
            UIFactory.Place(UIFactory.Text("Label", rt, 12, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, label).rectTransform, 28, top + 23, w - 28, 16);
            return v;
        }

        /// <summary>A glass side panel hanging below the top bar, with a heading. The caller sets its height.</summary>
        private static RectTransform SidePanel(string name, RectTransform root, bool left, float width, Icon icon, string heading)
        {
            var panel = UIFactory.Glass(name, root).rectTransform;
            float x = left ? 0 : 1;
            UIFactory.Pin(panel, new Vector2(x, 1), left ? Edge : -Edge, -TopBarHeight - Edge, width - Edge, 400);
            Heading(panel, width - Edge, icon, heading);
            return panel;
        }

        private static void Heading(RectTransform panel, float width, Icon icon, string heading)
        {
            UIFactory.Place(UIFactory.Glyph("Icon", panel, icon, UIFactory.Cyan).rectTransform, Pad + 2, 17, 18, 18);
            var title = UIFactory.Label("Title", panel, heading, 14);
            title.color = UIFactory.TextColor;
            UIFactory.Place(title.rectTransform, Pad + 28, 17, 220, 20);
            var line = UIFactory.Panel("Line", panel, UIFactory.Alpha(UIFactory.Cyan, 0.45f), UITheme.FadeRight);
            UIFactory.Place(line.rectTransform, Pad, 44, width - Pad * 2, 1);
        }

        private const string ShellFootnote =
            "<color=#FFD27A>Gold line</color>: crowded, income premium starts.\n<color=#FF7A7A>Red line</color>: full premium, but most satellites die young.";

        private void BuildShellPanel(RectTransform root)
        {
            var panel = SidePanel("ShellPanel", root, true, LeftWidth, Icon.Orbit, "ORBIT SHELLS");
            float inner = LeftWidth - Edge - Pad * 2;

            var hint = UIFactory.Text("Hint", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "click to target");
            UIFactory.Place(hint.rectTransform, Pad, 19, inner, 18);

            int n = _controller.Config.shells.Length;
            float step = ShellStatsRow.Height + ShellStatsRow.Gap;
            _shellRows = new ShellStatsRow[n];
            var rowsRoot = UIFactory.Rect("Shells", panel);
            UIFactory.Place(rowsRoot, Pad, 58, inner, step * n);
            for (int i = 0; i < n; i++)
                _shellRows[i] = new ShellStatsRow(rowsRoot, i * step, inner, i, _controller);

            var foot = UIFactory.Text("Footnote", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, ShellFootnote);
            UIFactory.Place(foot.rectTransform, Pad, 58 + step * n + 2, inner, 34);
            panel.sizeDelta = new Vector2(panel.sizeDelta.x, 58 + step * n + 2 + 34 + Pad);
            _shellDrawer = new Drawer("orbit shells", panel, Drawer.Side.Left, Edge, Icon.Orbit, 14, 1, 0.25f);
        }

        private void BuildUpgradePanel(RectTransform root)
        {
            var panel = SidePanel("Upgrades", root, false, RightWidth, Icon.Gauge, "UPGRADES");
            _upgradePanel = panel;
            float inner = RightWidth - Edge - Pad * 2;

            var defs = _controller.Config.upgrades;
            foreach (UpgradeCategory c in System.Enum.GetValues(typeof(UpgradeCategory)))
                for (int i = 0; i < defs.Length; i++)
                    if (defs[i].category == c) { _tabs.Add(c); break; }

            // Category tabs (segmented control).
            var seg = UIFactory.Plate("Tabs", panel, UIFactory.SegmentColor);
            UIFactory.Border(seg, UIFactory.LineColor);
            UIFactory.Place(seg.rectTransform, Pad, 58, inner, 42);
            _tabInner = inner;
            _tabBgs = new Image[_tabs.Count];
            _tabMarks = new Image[_tabs.Count];
            _tabLabels = new BufferedText[_tabs.Count];
            for (int i = 0; i < _tabs.Count; i++)
            {
                int tab = i;
                UIFactory.Button("Tab " + _tabs[i], seg.transform, UIFactory.Clear, () => SelectTab(tab), out var bg);
                _tabMarks[i] = UIFactory.Panel("Mark", bg.transform, UIFactory.Clear, UITheme.Pill);
                UIFactory.Pin(_tabMarks[i].rectTransform, new Vector2(0.5f, 0), 0, 1, 34, 3);
                var t = UIFactory.Text("Label", bg.transform, 14, UIFactory.TextColor, TextAlignmentOptions.Center);
                t.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(t.rectTransform);
                _tabBgs[i] = bg;
                _tabLabels[i] = new BufferedText(t);
            }

            // ScrollRect > Viewport (RectMask2D) > Content (VerticalLayoutGroup + ContentSizeFitter)
            var viewport = UIFactory.Rect("Viewport", panel);
            UIFactory.Stretch(viewport, Pad - 2, UpgradeListTop, Pad - 2, Pad);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hitArea = viewport.gameObject.AddComponent<Image>(); // receives scroll/drag events over gaps
            hitArea.color = UIFactory.Clear;

            var content = UIFactory.Rect("Content", viewport);
            content.anchorMin = new Vector2(0, 1);
            content.anchorMax = new Vector2(1, 1);
            content.pivot = new Vector2(0.5f, 1);
            content.offsetMin = content.offsetMax = Vector2.zero;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 10;
            layout.padding = new RectOffset(2, 2, 2, 2);
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = true;
            var fitter = content.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            _upgradeScroll = panel.gameObject.AddComponent<ScrollRect>();
            _upgradeScroll.viewport = viewport;
            _upgradeScroll.content = content;
            _upgradeScroll.horizontal = false;
            _upgradeScroll.vertical = true;
            _upgradeScroll.movementType = ScrollRect.MovementType.Clamped;
            _upgradeScroll.scrollSensitivity = 40;

            _upgradeRows = new UpgradeRow[defs.Length];
            for (int i = 0; i < defs.Length; i++)
                _upgradeRows[i] = new UpgradeRow(content, inner, i, defs[i], _controller);
            _upgradeDrawer = new Drawer("upgrades", panel, Drawer.Side.Right, Edge, Icon.Gauge, 14, 1, 0.25f);
        }

        /// <summary>Every satellite and its modules. Takes the upgrades' place at the right edge while open.</summary>
        private void BuildTracker(RectTransform root)
        {
            var panel = SidePanel("SatelliteTracker", root, false, RightWidth, Icon.Satellite, "SATELLITE TRACKER");
            _tracker = new SatelliteTracker(panel, RightWidth - Edge - Pad * 2, _controller);
            _trackerDrawer = new Drawer("satellite tracker", panel, Drawer.Side.Right, Edge, Icon.Satellite, 14, 0, 0f) { InUse = false };
        }

        /// <summary>The Moon base, in the same place.</summary>
        private void BuildMoon(RectTransform root)
        {
            var panel = SidePanel("MoonBase", root, false, RightWidth, Icon.Moon, "MOON BASE");
            panel.sizeDelta = new Vector2(panel.sizeDelta.x, MoonPanel.HeightFor(_controller.Config.moonBuildings.Length));
            _moon = new MoonPanel(panel, RightWidth - Edge - Pad * 2, _controller);
            _moonDrawer = new Drawer("moon base", panel, Drawer.Side.Right, Edge, Icon.Moon, 14, 0, 0f) { InUse = false };
        }

        /// <summary>Asteroid mining planner, bottom right.</summary>
        private void BuildRecovery(RectTransform root)
        {
            float width = RightWidth - Edge;
            var panel = UIFactory.Glass("Mining", root).rectTransform;
            UIFactory.Pin(panel, new Vector2(1, 0), -Edge, Edge, width, RecoveryPanel.Height);
            Heading(panel, width, Icon.Asteroid, "ASTEROID MINING");
            var hint = UIFactory.Text("Hint", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "[M] closes");
            UIFactory.Place(hint.rectTransform, Pad, 19, width - Pad * 2, 18);
            _recovery = new RecoveryPanel(panel, width, _controller);
            _recoveryDrawer = new Drawer("asteroid mining", panel, Drawer.Side.Right, Edge, Icon.Asteroid, 14, 0, 0f) { InUse = false };
        }

        /// <summary>Live orbital data of the launch cam's target, bottom right.</summary>
        private void BuildTelemetry(RectTransform root)
        {
            var panel = UIFactory.Glass("Telemetry", root).rectTransform;
            UIFactory.Pin(panel, new Vector2(1, 0), -Edge, Edge, RightWidth - Edge, TelemetryHeight);
            _followDebug = new FollowDebugPanel(panel);
            _telemetryDrawer = new Drawer("telemetry", panel, Drawer.Side.Right, Edge, Icon.Radar, 14, 0, 0f) { InUse = false };
        }

        private bool TabRevealed(int t) => _tabs[t] != UpgradeCategory.Cleanup || Sim.State.cleanupRevealed;

        /// <summary>Spreads the visible tabs across the segmented control (Cleanup stays hidden until revealed).</summary>
        private void LayoutTabs()
        {
            _cleanupTabShown = Sim.State.cleanupRevealed;
            int visible = 0;
            for (int t = 0; t < _tabs.Count; t++) if (TabRevealed(t)) visible++;
            float tabW = (_tabInner - 6) / Mathf.Max(1, visible);
            int slot = 0;
            for (int t = 0; t < _tabs.Count; t++)
            {
                bool show = TabRevealed(t);
                if (_tabBgs[t].gameObject.activeSelf != show) _tabBgs[t].gameObject.SetActive(show);
                if (!show) continue;
                UIFactory.Place(_tabBgs[t].rectTransform, 3 + slot * tabW, 3, tabW, 36);
                slot++;
            }
            if (_tab >= 0 && !TabRevealed(_tab)) SelectTab(0);
        }

        private void SelectTab(int tab)
        {
            if (_tabs.Count == 0 || tab == _tab) return;
            _tab = Mathf.Clamp(tab, 0, _tabs.Count - 1);
            var category = _tabs[_tab];
            for (int i = 0; i < _upgradeRows.Length; i++)
            {
                bool show = _upgradeRows[i].Category == category;
                if (_upgradeRows[i].Root.activeSelf != show) _upgradeRows[i].Root.SetActive(show);
            }
            _upgradeScroll.verticalNormalizedPosition = 1;
            for (int i = 0; i < _tabBgs.Length; i++)
            {
                _tabBgs[i].color = i == _tab ? UIFactory.SegmentOnColor : UIFactory.Clear;
                _tabMarks[i].color = i == _tab ? UIFactory.Cyan : UIFactory.Clear;
            }
        }

        /// <summary>The upgrade panel is as tall as its cards, up to the bottom of the screen, where they start to scroll.</summary>
        private void FitUpgradePanel(float dt)
        {
            float space = SideSpace;
            float target = Mathf.Min(space, UpgradeListTop + _upgradeScroll.content.rect.height + Pad);
            var size = _upgradePanel.sizeDelta;
            if (Mathf.Approximately(size.y, target)) return;
            size.y = Mathf.Abs(size.y - target) < 0.5f ? target : Mathf.Lerp(size.y, target, 1f - Mathf.Exp(-dt * 16f));
            _upgradePanel.sizeDelta = size;
        }

        /// <summary>Next goal and the mission log, bottom left. Returns the goal's strip.</summary>
        private RectTransform BuildLog(RectTransform root)
        {
            var panel = UIFactory.Glass("Log", root).rectTransform;
            UIFactory.Pin(panel, Vector2.zero, Edge, Edge, LeftWidth - Edge, LogHeight);
            var goal = UIFactory.Place(UIFactory.Rect("Goal", panel), Pad, 13, LeftWidth - Edge - Pad * 2, 28);
            var lines = UIFactory.Rect("Lines", panel);
            UIFactory.Stretch(lines, Pad, 50, 10, 10);
            lines.gameObject.AddComponent<RectMask2D>();
            _log = new EventLogView(lines, Sim);
            _logDrawer = new Drawer("goal and log", panel, Drawer.Side.Left, Edge, Icon.List, 14, 0, 0.45f);
            return goal;
        }

        /// <summary>
        /// One slim row of controls, centred between the side panels. Buttons carry the essentials; hovering one explains
        /// it and shows its live effect.
        /// </summary>
        private void BuildDock(RectTransform root)
        {
            const float pad = 10, gap = 4, split = 21;
            const float planeW = 92, modW = 72, cleanW = 138, launchW = 230, autoW = 92;
            float h = DockHeight - pad * 2;
            int families = _controller.Config.FamilyCount;
            float width = pad * 2 + families * (planeW + gap) - gap + (LaunchMods.Mission.Length + 1) * (modW + gap) - gap + cleanW + launchW + autoW + split * 2 + gap * 5;

            var dock = UIFactory.Glass("Dock", root).rectTransform;
            UIFactory.Pin(dock, new Vector2(0.5f, 0), (LeftWidth - RightWidth) * 0.5f, Edge, width, DockHeight);
            float x = pad;

            BuildPlanes(dock, x, pad, planeW, h, gap);
            x = DockDivider(dock, x + families * (planeW + gap) - gap, split);
            BuildMods(dock, x, pad, modW, h, gap);
            x = DockDivider(dock, x + (LaunchMods.Mission.Length + 1) * (modW + gap) - gap, split);

            BuildSweep(dock, x, pad, cleanW, h);
            x += cleanW + gap * 2;
            BuildLaunch(dock, x, pad, launchW, h);
            _payloads = new PayloadPicker(dock, x + launchW, _controller);
            x += launchW + gap * 3;
            BuildAuto(dock, x, pad, autoW, h);
            _dockDrawer = new Drawer("launch dock", dock, Drawer.Side.Bottom, Edge, Icon.Rocket, 0, 92, 0.35f);
        }

        /// <summary>Orbital plane (inclination family): changes the launch's delta-v cost and which debris it meets.</summary>
        private void BuildPlanes(RectTransform parent, float x, float y, float w, float h, float gap)
        {
            int families = _controller.Config.FamilyCount;
            _familyBgs = new Image[families];
            _familyBorders = new Image[families];
            _familyCost = new BufferedText[families];
            _familyName = new TextMeshProUGUI[families];
            for (int i = 0; i < families; i++)
            {
                int family = i;
                UIFactory.Button("Plane " + i, parent, UIFactory.SegmentColor, () => { _controller.SelectFamily(family); GameAudio.Play(Sfx.Click, 0.5f); }, out var bg);
                UIFactory.Place(bg.rectTransform, x, y, w, h);
                x += w + gap;
                _familyBorders[i] = UIFactory.Border(bg, UIFactory.LineColor);
                PlaneIcon(bg.transform, (float)_controller.Config.inclinationFamilies[i]);
                var name = UIFactory.Text("Name", bg.transform, 13, UIFactory.TextColor, TextAlignmentOptions.TopLeft);
                _familyName[i] = name;
                name.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(name.rectTransform, 29, 8, 0, 0);
                var cost = UIFactory.Text("Cost", bg.transform, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft);
                cost.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(cost.rectTransform, 29, 27, 0, 0);
                _familyBgs[i] = bg;
                _familyCost[i] = new BufferedText(cost);
                Tip.Attach(bg, Tip.Side.Above, () => PlaneTip(family));
            }
        }

        /// <summary>
        /// Mission add-ons: toggles applied to every launch. The last button is for the satellite modules (shield, solar
        /// panels, ion drive), which are picked in the satellite tracker.
        /// </summary>
        private void BuildMods(RectTransform parent, float x, float y, float w, float h, float gap)
        {
            int count = LaunchMods.Mission.Length;
            _modBgs = new Image[count + 1];
            _modIcons = new Image[count + 1];
            _modBorders = new Image[count + 1];
            _modCosts = new BufferedText[count + 1];
            for (int i = 0; i <= count; i++)
            {
                bool modules = i == count;
                var mod = modules ? LaunchMod.None : LaunchMods.Mission[i];
                UIFactory.Button(modules ? "Modules" : "Mod " + mod, parent, UIFactory.SegmentColor, () =>
                {
                    if (modules) ToggleTracker(); else _controller.Sim.ToggleLaunchMod(mod);
                    GameAudio.Play(Sfx.Click, 0.5f);
                }, out var bg);
                UIFactory.Place(bg.rectTransform, x, y, w, h);
                x += w + gap;
                _modBorders[i] = UIFactory.Border(bg, UIFactory.LineColor);
                _modIcons[i] = UIFactory.Glyph("Icon", bg.transform, modules ? Icon.Satellite : IconFor(mod), UIFactory.LabelColor);
                UIFactory.Place(_modIcons[i].rectTransform, 8, 7, 20, 20);
                var cost = UIFactory.Text("Cost", bg.transform, 12, UIFactory.Hex(0xFFB36B), TextAlignmentOptions.TopRight);
                _modCosts[i] = new BufferedText(cost, 48);
                UIFactory.Place(cost.rectTransform, 28, 9, w - 36, 16);
                var name = UIFactory.Text("Name", bg.transform, 12.5f, UIFactory.TextColor, TextAlignmentOptions.Top, "<b>" + (modules ? "Modules" : ShortName(mod)) + "</b>");
                name.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(name.rectTransform, 2, h - 22, 2, 0);
                _modBgs[i] = bg;
                Tip.Attach(bg, Tip.Side.Above, () => modules ? ModulesTip() : ModTip(mod));
            }
        }

        private static float DockDivider(RectTransform dock, float x, float split)
        {
            UIFactory.Place(UIFactory.Panel("Divider", dock, UIFactory.LineColor).rectTransform, x + split * 0.5f, 14, 1, DockHeight - 28);
            return x + split;
        }

        private static string ShortName(LaunchMod mod)
        {
            switch (mod)
            {
                case LaunchMod.ReusableBooster: return "Reuse";
                case LaunchMod.StageDisposal: return "Disposal";
                case LaunchMod.DeorbitKit: return "Deorbit";
                default: return LaunchMods.Name(mod);
            }
        }

        /// <summary>A small globe with the plane's tilt drawn across it.</summary>
        private static void PlaneIcon(Transform parent, float degrees)
        {
            var ring = UIFactory.Panel("Globe", parent, UIFactory.StrongLineColor, UITheme.Ring);
            UIFactory.Pin(ring.rectTransform, new Vector2(0, 0.5f), 7, 0, 16, 16);
            var line = UIFactory.Panel("Tilt", ring.transform, UIFactory.Cyan, UITheme.Pill);
            var rt = UIFactory.Pin(line.rectTransform, new Vector2(0.5f, 0.5f), 0, 0, 22, 2);
            rt.localRotation = Quaternion.Euler(0, 0, degrees);
        }

        private static Icon IconFor(LaunchMod mod)
        {
            switch (mod)
            {
                case LaunchMod.ReusableBooster: return Icon.Booster;
                case LaunchMod.StageDisposal: return Icon.Disposal;
                case LaunchMod.DeorbitKit: return Icon.Parachute;
                case LaunchMod.Rideshare: return Icon.Rideshare;
                default: return Icon.Star;
            }
        }

        private void BuildLaunch(RectTransform dock, float x, float y, float w, float h)
        {
            _launchButton = UIFactory.Button("Launch", dock, UIFactory.Amber, () => TryLaunch(), out var bg);
            UIFactory.Shade(bg, new Color(1.25f, 1.25f, 1.25f), new Color(0.88f, 0.7f, 0.55f));
            _launchRt = UIFactory.Place(bg.rectTransform, x, y, w, h);
            _launchHome = _launchRt.anchoredPosition;
            _launchHold = bg.gameObject.AddComponent<HoldButton>();
            var t = bg.transform;
            _launchGlow = UIFactory.Glow(bg, UIFactory.Clear);
            var clip = UIFactory.Rect("Clip", t);
            UIFactory.Stretch(clip, 1, 1, 1, 1);
            clip.gameObject.AddComponent<RectMask2D>();
            _launchSheen = Sheen.Create(clip, new Color(1f, 0.95f, 0.8f, 0.55f));
            _launchCooldown = UIFactory.Cover(t, UIFactory.Hex(0x1A0D04, 0.72f));
            UIFactory.Border(bg, UIFactory.Hex(0xFFE0A8, 0.8f));

            UIFactory.Place(UIFactory.Glyph("Icon", t, Icon.Rocket, UIFactory.Ink).rectTransform, 13, 9, 34, 34);
            _launchTitle = new BufferedText(UIFactory.Display("Title", t, 19, UIFactory.Ink));
            UIFactory.Place(_launchTitle.Target.rectTransform, 58, 4, w - 60, 25);
            _launchCost = new BufferedText(UIFactory.Display("Cost", t, 14.5f, UIFactory.Ink));
            UIFactory.Place(_launchCost.Target.rectTransform, 58, 28, 60, 20);
            _launchNote = new BufferedText(UIFactory.Text("Note", t, 12, UIFactory.Ink, TextAlignmentOptions.TopRight));
            UIFactory.Place(_launchNote.Target.rectTransform, 108, 29, w - 116, 20);
            _launchTitle.Target.textWrappingMode = _launchCost.Target.textWrappingMode = _launchNote.Target.textWrappingMode = TextWrappingModes.NoWrap;
            Tip.Attach(bg, Tip.Side.Above, LaunchTip);
        }

        private void BuildSweep(RectTransform dock, float x, float y, float w, float h)
        {
            // Held to sweep (the click itself does nothing; HoldButton tracks the press).
            _cleanButton = UIFactory.Button("Clean", dock, UIFactory.Hex(0x12483F, 0.85f), () => { }, out var bg);
            UIFactory.Shade(bg, new Color(1.3f, 1.3f, 1.3f), new Color(0.7f, 0.75f, 0.8f));
            _cleanHold = bg.gameObject.AddComponent<HoldButton>();
            UIFactory.Place(bg.rectTransform, x, y, w, h);
            _cleanGlow = UIFactory.Glow(bg, UIFactory.Clear);
            _cleanCooldown = UIFactory.Cover(bg.transform, UIFactory.Hex(0x5CF0AE, 0.28f));
            UIFactory.Border(bg, UIFactory.Hex(0x4FD8B0, 0.75f));
            _cleanIcon = UIFactory.Glyph("Icon", bg.transform, Icon.Sweep, UIFactory.Green);
            UIFactory.Pin(_cleanIcon.rectTransform, new Vector2(0, 0.5f), 10, 0, 28, 28);
            var t = UIFactory.Display("Label", bg.transform, 15.5f, UIFactory.Hex(0xC9FFE8), TextAlignmentOptions.MidlineLeft);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(t.rectTransform, 47, 0, 0, 0);
            _cleanLabel = new BufferedText(t);
            Tip.Attach(bg, Tip.Side.Above, SweepTip, true); // a finger that holds it sweeps
        }

        private void BuildAuto(RectTransform dock, float x, float y, float w, float h)
        {
            _autoButton = UIFactory.Button("Auto", dock, UIFactory.Clear, () => _controller.ToggleAutoLaunch(), out var bg);
            UIFactory.Place(bg.rectTransform, x, y, w, h);

            _autoTrack = UIFactory.Panel("Track", bg.transform, UIFactory.TrackColor, UITheme.Pill);
            UIFactory.Pin(_autoTrack.rectTransform, new Vector2(1, 1), -2, -6, 44, 20);
            _autoKnobImage = UIFactory.Panel("Knob", _autoTrack.transform, UIFactory.Hex(0x7F92B0), UITheme.Pill);
            _autoKnob = UIFactory.Pin(_autoKnobImage.rectTransform, new Vector2(0, 0.5f), KnobOff, 0, 14, 14);

            _autoStatus = new BufferedText(UIFactory.Text("Status", bg.transform, 12.5f, UIFactory.DimTextColor, TextAlignmentOptions.Top));
            _autoStatus.Target.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Place(_autoStatus.Target.rectTransform, 0, 31, w, 18);
            Tip.Attach(bg, Tip.Side.Above, AutoTip);

            // Its own target band, next to the switch.
            UIFactory.Button("AutoTarget", dock, UIFactory.SegmentOnColor, CycleAutoTarget, out _autoTarget);
            UIFactory.Place(_autoTarget.rectTransform, x, y + 4, 42, 24);
            UIFactory.Border(_autoTarget, UIFactory.StrongLineColor);
            _autoTargetName = new BufferedText(UIFactory.Text("Band", _autoTarget.transform, 12.5f, UIFactory.TextColor, TextAlignmentOptions.Center), 48);
            UIFactory.Stretch(_autoTargetName.Target.rectTransform);
            Tip.Attach(_autoTarget, Tip.Side.Above, AutoTargetTip);
        }

        private void CycleAutoTarget()
        {
            if (!Sim.Mods.autoLauncherUnlocked) return;
            _controller.CycleAutoLaunchShell();
            GameAudio.Play(Sfx.Click, 0.5f);
        }

        private const float KnobOff = 3f, KnobOn = 27f;

        // ------------------------------------------------------------------ tooltips

        private string PlaneTip(int family)
        {
            var sim = Sim;
            int shell = sim.State.selectedShell;
            double cost = sim.GetFamilyCostFactor(shell, family) - 1, pay = sim.Config.shells[shell].PlaneIncome(family) - 1;
            var d = _tip.Clear().Append("<b>").Append(sim.Config.FamilyName(shell, family)).Append(" orbit</b>  <color=#8AA0C0>[P]</color>\n")
                .AppendFixed1(sim.GetLaunchDeltaV(shell, family) * sim.Physics.kmPerSecondPerUnit).Append(" km/s to ").Append(sim.Config.shells[shell].name).Append('\n');
            if (IsShip) pay = 0;
            if (cost < 0.005 && pay < 0.005) d.Append("<color=#8AA0C0>The cheapest plane</color>");
            if (cost >= 0.005) d.Append("<color=#FFB36B>+").AppendPercent(cost).Append("</color> cost");
            if (pay >= 0.005) d.Append(cost >= 0.005 ? ", " : "").Append("<color=#5CF0AE>+").AppendPercent(pay).Append("</color> pay");
            return d.ToString();
        }

        /// <summary>
        /// What an add-on does, with its live effect on the selected band as "without -> with" (debris per
        /// launch for the stage options).
        /// </summary>
        private string ModTip(LaunchMod mod)
        {
            var sim = Sim;
            int shell = sim.State.selectedShell, mods = sim.State.launchMods;
            int off = mods & ~(int)mod, on = mods | (int)mod;
            var d = _tip.Clear().Append("<b>").Append(LaunchMods.Name(mod)).Append("</b>  <color=#FFB36B>+")
                .AppendPercent(sim.GetLaunchModCost(mod)).Append(" cost</color>\n");
            if (!Applies(mod))
                return d.Append(mod == LaunchMod.Rideshare ? "Not for ships: they fly alone" : "Not needed for ships: they burn themselves up").ToString();
            switch (mod)
            {
                case LaunchMod.ReusableBooster:
                case LaunchMod.StageDisposal:
                    d.Append("Launch debris ").AppendFixed1(sim.GetLaunchDebris(shell, off)).Append(" \u2192 <color=#5CF0AE>")
                     .AppendFixed1(sim.GetLaunchDebris(shell, on)).Append("</color>");
                    break;
                case LaunchMod.DeorbitKit:
                    d.Append(sim.Mods.deorbitChance >= 1 ? "Free but not needed: Onboard Deorbit covers every satellite"
                        : shell == 0 ? "The dead satellite burns up" : "Leaves no dead satellite behind");
                    break;
                case LaunchMod.Rideshare:
                    // Cost per satellite, and the catch.
                    d.AppendInt(sim.SatellitesPerLaunch(on)).Append(" satellites at <color=#5CF0AE>$")
                     .AppendNumber(sim.GetLaunchCost(shell, sim.State.selectedFamily, on) / sim.SatellitesPerLaunch(on))
                     .Append("</color> each, life x").AppendFixed1(sim.Config.rideshareLifespan);
                    break;
            }
            return d.ToString();
        }

        /// <summary>The picked payload is a cleanup ship, not a satellite.</summary>
        private bool IsShip => Payloads.IsShip(Sim.State.selectedPayload);

        /// <summary>Does an add-on do anything for the picked payload?</summary>
        private bool Applies(LaunchMod mod) => Payloads.Mods(Sim.State.selectedPayload, (int)mod) != 0;

        /// <summary>The satellite modules new launches carry.</summary>
        private string ModulesTip()
        {
            int on = ModulesOn;
            var d = _tip.Clear().Append("<b>Satellite modules</b>  <color=#8AA0C0>[S]</color>\nNew launches carry: <color=#4FD8FF>").Append(on == 0 ? "none" : "");
            bool first = true;
            foreach (var mod in LaunchMods.Modules)
            {
                if (!LaunchMods.Has(on, mod)) continue;
                d.Append(first ? "" : ", ").Append(LaunchMods.Name(mod));
                first = false;
            }
            return d.Append("</color>\n<color=#8AA0C0>Pick them in the satellite tracker</color>").ToString();
        }

        private string LaunchTip()
        {
            var sim = Sim;
            int shell = sim.State.selectedShell;
            var payload = sim.State.selectedPayload;
            int mods = Payloads.Mods(payload, sim.State.launchMods), traffic = sim.GetTraffic(shell), large = sim.GetLargeDebris(shell);
            double fail = sim.GetLaunchFailureChance(shell), rocket = RocketPrice(shell);
            double small = System.Math.Floor(sim.GetUntrackedDebris(shell));
            _tip.Clear().Append("<b>Launch ").Append(IsShip ? Payloads.Name(payload) : "").Append(IsShip ? " to " : "to ").Append(sim.Config.shells[shell].name).Append("</b>  <color=#8AA0C0>[Space]</color>\n");
            if (IsShip) PayloadPicker.AppendAbout(_tip, sim, shell, payload).Append('\n');
            _tip.Append("Rocket <color=#FFD27A>$").AppendNumber(rocket)
                .Append("</color> + crowding fee <color=#FFB36B>$").AppendNumber(sim.GetLaunchCost(shell, payload) - rocket).Append("</color>\n<color=#8AA0C0>The fee counts ")
                .AppendInt(traffic).Append(sim.GetShipCount(shell) + sim.GetShipsInFlight(shell) > 0 ? " satellites and ships" : traffic == 1 ? " satellite" : " satellites").Append(", ").AppendInt(large).Append(" large debris and ").AppendNumber(small).Append(" small");
            if (large + small > 0) _tip.Append(". Clean up to lower it");
            return _tip.Append("</color>\n").Append(fail < 0.05 ? "Fail risk " : "<color=#FF7A7A>Fail risk ").AppendPercent(fail).Append(fail < 0.05 ? "" : "</color>")
                .Append(", leaves ").AppendFixed1(sim.GetLaunchDebris(shell, mods)).Append(" debris\n<color=#8AA0C0>Hold to preview, release to launch</color>").ToString();
        }

        /// <summary>The rocket for the picked payload, without the crowding fee.</summary>
        private double RocketPrice(int shell)
        {
            var state = Sim.State;
            return Sim.GetRocketPrice(shell, state.selectedFamily, Payloads.Mods(state.selectedPayload, state.launchMods)) * Sim.Config.PayloadCost(state.selectedPayload);
        }

        private string SweepTip()
        {
            var sim = Sim;
            int shell = sim.State.selectedShell;
            _tip.Clear().Append("<b>Sweep ").Append(sim.Config.shells[shell].name).Append("</b>  <color=#8AA0C0>[C]</color>\nHold to fire your ")
                .Append(sim.HasLasers ? "lasers" : "guns").Append(": they clear ").AppendFixed1(sim.GetSweepRate()).Append(" small debris/s for ");
            if (sim.HasLasers) _tip.Append("free");
            else _tip.Append("$").AppendNumber(sim.GetSweepCostRate(shell)).Append("/s");
            return _tip.Append(", and shoot at large debris.\n").AppendPercent(sim.HitChance).Append(sim.HasLasers ? " of shots hit" : " of rounds hit").ToString();
        }

        private string AutoTip()
        {
            var sim = Sim;
            var d = _tip.Clear().Append("<b>Auto-launch</b>  <color=#8AA0C0>[A]</color>\n");
            int shell = sim.State.autoLaunchShell;
            string band = sim.Config.shells[shell].name;
            switch (sim.GetAutoLaunchStatus())
            {
                case AutoLaunchStatus.Locked:
                    d.Append("Buy the Auto-Launcher upgrade to unlock it");
                    break;
                case AutoLaunchStatus.Off:
                    d.Append("Off. Click to launch to ").Append(band).Append(" every ").AppendFixed1(sim.Mods.autoLaunchInterval).Append('s');
                    break;
                case AutoLaunchStatus.NeedsMoney:
                    d.Append("<color=#FFB36B>Saving up:</color> a launch to ").Append(band).Append(" costs $").AppendNumber(sim.GetLaunchCost(shell));
                    break;
                case AutoLaunchStatus.BandFull:
                    d.Append("<color=#FFB36B>").Append(band).Append(" is full:</color> ");
                    AppendReturn(d, shell).Append("\n<color=#8AA0C0>Goes on as old satellites come down</color>");
                    break;
                case AutoLaunchStatus.TooMuchDebris:
                    d.Append("<color=#FFB36B>Too much debris:</color> ");
                    AppendReturn(d, shell).Append(". Without debris it would cost $").AppendNumber(sim.GetCleanLaunchCost(shell))
                     .Append(" and earn $").AppendNumber(sim.GetCleanEarnings(shell)).Append("\n<color=#8AA0C0>Sweep ").Append(sim.Config.shells[sim.GetBandToSweep(shell)].name).Append(" first: it helps the most</color>");
                    break;
                default:
                    d.Append("Launches to ").Append(band).Append(" every ").AppendFixed1(sim.Mods.autoLaunchInterval).Append('s');
                    break;
            }
            if (sim.AutoLaunchActive && (sim.IsUnlocked(Payload.HunterShip) || sim.IsUnlocked(Payload.SweeperShip)))
                d.Append("\n<color=#8AA0C0>Also replaces ships that wear out, in every band</color>");
            return d.ToString();
        }

        /// <summary>Why the auto-launcher holds back: the price of its next launch against what that would earn.</summary>
        private CharBuffer AppendReturn(CharBuffer d, int shell) =>
            d.Append("the next launch costs $").AppendNumber(Sim.GetLaunchCost(shell)).Append(" (it waits for ")
             .AppendFixed1(Sim.Config.autoLaunchMinReturn).Append("x back) and would earn $").AppendNumber(Sim.GetExpectedEarnings(shell));

        private string AutoTargetTip() =>
            _tip.Clear().Append("<b>Auto-launch to ").Append(Sim.Config.shells[Sim.State.autoLaunchShell].name)
                .Append("</b>  <color=#8AA0C0>[Shift+A]</color>\nClick for the next band. Selecting a band does not change it").ToString();

        // ------------------------------------------------------------------ update

        private void Update()
        {
            if (ScreenLayout.Refresh()) FitScreen();
            // Glass panels look up the blurred scene by their position on the canvas.
            var canvas = _root.rect.size;
            if (canvas.x > 0 && canvas.y > 0) Shader.SetGlobalVector(CanvasId, new Vector4(1f / canvas.x, 1f / canvas.y, 0, 0));
            HandleKeyboard();
            UpdateSweep();
            float spaceHeldFor = _spaceHeld && !_spaceCancelled ? Time.unscaledTime - _spaceDownTime : 0f;
            _controller.LaunchPreviewHeld = Mathf.Max(_launchHold.HeldFor, spaceHeldFor) >= PreviewHoldDelay;

            float dt = Time.unscaledDeltaTime;
            _textTimer += dt;
            if (_textTimer >= TextRefreshInterval)
            {
                _textTimer = 0;
                RefreshTexts();
            }
            _log.Update(dt);
            UpdateFeedback(dt);
            UpdateDrawers(dt);
            _tracker.Update(dt, SideSpace);
            FitUpgradePanel(dt);
            _tips.Update(dt);
            if (!_menu.IsOpen) { _recovery.Update(dt); _moon.Update(dt); }
            RefreshButtons();
        }

        /// <summary>Slides panels in and out, and keeps the planet in the middle of the space they leave.</summary>
        private void UpdateDrawers(float dt)
        {
            bool tracker = _controller.TrackerOpen, mining = _controller.RecoveryMode, moon = _controller.MoonMode;
            // Asked for by name: these open even if they were slid away last time.
            if (tracker && !_trackerDrawer.InUse) _trackerDrawer.SetCollapsed(false);
            if (moon && !_moonDrawer.InUse) _moonDrawer.SetCollapsed(false);
            if (mining && !_recoveryDrawer.InUse) _recoveryDrawer.SetCollapsed(false);
            _trackerDrawer.InUse = tracker;
            _moonDrawer.InUse = moon;
            // A small screen has room for one of them at a time.
            _upgradeDrawer.InUse = !tracker && !moon && !(Compact && mining);
            _recoveryDrawer.InUse = mining;
            _telemetryDrawer.InUse = _followDebug.Active && !(Compact && (tracker || moon || mining));
            foreach (var d in _drawers) d.Update(dt);

            float left = _shellDrawer.Open, right = _upgradeDrawer.Open + _trackerDrawer.Open + _moonDrawer.Open; // these trade places
            if (Compact) right += _recoveryDrawer.Open;
            right = Mathf.Min(1f, right);
            _camera.SetInsets(ScreenLayout.Left + left * LeftWidth, ScreenLayout.Right + right * RightWidth,
                ScreenLayout.Top + _topDrawer.Open * TopBarHeight, ScreenLayout.Bottom + _dockDrawer.Open * (DockHeight + Edge * 2));
            float view = (left * LeftWidth - right * RightWidth) * 0.5f;
            _topDrawer.MoveAlong(view);
            _banner.CentreX = view;
            // Between the top bar (or its tab) and the banner.
            _pausedSign.anchoredPosition = new Vector2(view, -Mathf.Lerp(44f, TopBarHeight + 2f, _topDrawer.Open));
            // In the right corner of the free view, under the line that the banner takes.
            _sweepWindow.MoveTo(right * RightWidth + Edge + (Compact ? Drawer.TabThin : 14f), _topDrawer.Open * TopBarHeight + (Compact ? 106f : 118f));
            // The dock keeps clear of the bottom corners too, and the telemetry sits on top of the mining planner.
            if (_logDrawer != null) left = Mathf.Max(left, _logDrawer.Open);
            right = Mathf.Max(right, Mathf.Max(_recoveryDrawer.Open, _telemetryDrawer.Open));
            float dock = (left * LeftWidth - right * RightWidth) * 0.5f;
            _dockDrawer.MoveAlong(dock);
            float above = Compact ? StackOnDock(dt) : _payloads.Shown * (PayloadPicker.Height + PayloadPicker.Gap - 14f);
            _alerts.MoveTo(dock, Mathf.Lerp(44f, Edge + DockHeight + 24f, _dockDrawer.Open) + above); // clear of its tab
            _telemetryDrawer.MoveAlong(Edge + _recoveryDrawer.Present * (RecoveryPanel.Height + Edge));
        }

        /// <summary>Tallest the upgrades and the tracker may be: down to the panels in the corner below them.</summary>
        private float SideSpace => _safe.rect.height - TopBarHeight - Edge * 2
            - (_recoveryDrawer.InUse && !Compact ? RecoveryPanel.Height + Edge : 0) - (_telemetryDrawer.InUse ? TelemetryHeight + Edge : 0);

        /// <summary>Opens or closes the tracker; if it is open but slid away, brings it back instead.</summary>
        private void ToggleTracker()
        {
            if (_controller.TrackerOpen && _trackerDrawer.Collapsed) _trackerDrawer.SetCollapsed(false);
            else _controller.TrackerOpen = !_controller.TrackerOpen;
        }

        /// <summary>The same for the Moon base.</summary>
        private void ToggleMoon()
        {
            if (_controller.MoonMode && _moonDrawer.Collapsed) _moonDrawer.SetCollapsed(false);
            else _controller.MoonMode = !_controller.MoonMode;
        }

        /// <summary>The same for the mining planner.</summary>
        private void ToggleRecovery()
        {
            if (_controller.RecoveryMode && _recoveryDrawer.Collapsed) _recoveryDrawer.SetCollapsed(false);
            else _controller.RecoveryMode = !_controller.RecoveryMode;
        }

        /// <summary>Puts every panel away, or brings all back if none is out.</summary>
        private void ToggleAllDrawers()
        {
            bool anyOut = false;
            foreach (var d in _drawers) anyOut |= d.InUse && !d.Collapsed;
            foreach (var d in _drawers) d.SetCollapsed(anyOut);
            GameAudio.Play(Sfx.Click, 0.5f);
        }

        // ------------------------------------------------------------------ feedback

        private void BuildFeedback(RectTransform root, RectTransform goal)
        {
            _sweepWindow = new SweepWindow(root, _controller, _sweepCam);
            _alerts = new CollisionAlerts(root, _controller); // over it: small screens are tight, and these have buttons
            _popups = new FloatingText(root, _controller);
            _popups.MoneyAnchor = () => _topDrawer.Open < 0.5f
                ? _topDrawer.TabCentre + new Vector2(0f, -34f) * root.lossyScale.x // canvas units -> pixels
                : (Vector2)_moneyRt.position + new Vector2(Compact ? 205f : 264f, 9f) * root.lossyScale.x;
            var clean = (RectTransform)_cleanButton.transform;
            _popups.SweepAnchor = () => _dockDrawer.Open < 0.5f
                ? _dockDrawer.TabCentre + new Vector2(0f, 34f) * root.lossyScale.x
                : (Vector2)clean.TransformPoint(new Vector3(clean.rect.center.x, clean.rect.yMax + 12f, 0f));
            _banner = new Banner(root, (LeftWidth - RightWidth) * 0.5f, TopBarHeight + (Compact ? 26 : 30));
            var sign = UIFactory.Panel("Paused", root, UIFactory.Hex(0x050A14, 0.8f), UITheme.Pill);
            _pausedSign = UIFactory.Pin(sign.rectTransform, new Vector2(0.5f, 1), 0, 0, 150, 24);
            UIFactory.Stretch(UIFactory.Display("Label", _pausedSign, 14, UIFactory.Amber, TextAlignmentOptions.Center,
                "PAUSED <size=12><color=#8AA0C0>[Z]</color></size>").rectTransform);
            sign.gameObject.SetActive(false);
            _milestones = new MilestoneTracker(goal, _controller, _banner);
            _danger.Banner = _banner;
        }

        /// <summary>Launch, or say clearly why not: a buzz, a shaking button and a red money flash when broke.</summary>
        private void TryLaunch()
        {
            if (_controller.Launch()) return;
            var sim = Sim;
            if (sim.State.launchCooldown > 0) return; // just not ready yet: the cooldown fill already says so
            if (sim.State.money < sim.GetLaunchCost(sim.State.selectedShell, sim.State.selectedPayload))
            {
                GameAudio.Play(Sfx.Denied, 0.7f);
                _launchShake = 1f;
                _moneyFlash = 1f;
            }
        }

        /// <summary>Per frame: popups, banners, goals, danger, and the money counter.</summary>
        private void UpdateFeedback(float dt)
        {
            _popups.Update(dt);
            _alerts.Update(dt);
            _sweepWindow.Update(dt);
            _banner.Update(dt);
            _milestones.Update(dt);
            _danger.Update(dt);
            UpdateMoney(dt);

            _launchShake = Mathf.Max(0f, _launchShake - dt * 3f);
            var shake = new Vector2(Mathf.Sin(Time.unscaledTime * 55f) * 9f * _launchShake * _launchShake, 0f);
            _launchRt.anchoredPosition = _launchHome + shake;
        }

        /// <summary>
        /// The money counter rolls towards the real figure instead of jumping, punches up when a satellite starts
        /// earning or an asteroid pays out, and flashes red on a spend (bright red when a launch is refused).
        /// </summary>
        private void UpdateMoney(float dt)
        {
            var sim = Sim;
            var events = sim.Events;
            _moneyCursor = events.ClampCursor(_moneyCursor);
            for (; _moneyCursor < events.Head; _moneyCursor++)
            {
                ref readonly var e = ref events.Get(_moneyCursor);
                switch (e.type)
                {
                    case SimEventType.OrbitInsertion:
                        _moneyPunch = Mathf.Max(_moneyPunch, 0.7f);
                        _moneyGain = 1f;
                        break;
                    case SimEventType.AsteroidRecovered:
                    case SimEventType.OfflineProgress:
                        _moneyPunch = 1f;
                        _moneyGain = 1f;
                        break;
                    case SimEventType.AsteroidSpotted:
                    {
                        bool close = e.flags != 0;
                        string size = e.value < 1000 ? (int)e.value + " m" : (e.value / 1000).ToString("0.0") + " km";
                        _banner.Show(close ? "CLOSE APPROACH  [M]" : "ASTEROID  [M]", size + (close ? " asteroid heading past the Earth" : " asteroid on its way in"),
                            close ? UIFactory.Red : UIFactory.Gold, Icon.Asteroid, close ? Sfx.Alarm : Sfx.Ping);
                        break;
                    }
                    case SimEventType.MoonLanding:
                    {
                        var def = sim.Config.moonBuildings[(int)e.value];
                        _banner.Show("TOUCHDOWN ON THE MOON", def.displayName + " level " + (int)e.value2, UIFactory.Gold, MoonPanel.IconFor(def.id), null);
                        break;
                    }
                    case SimEventType.MoonCargoLost:
                        _banner.Show("CARGO SHIP LOST", "Debris hit it on the way out of low orbit", UIFactory.Red, Icon.Warning, null);
                        break;
                    case SimEventType.Launch:
                    case SimEventType.MoonCargoSent:
                    case SimEventType.RecoveryLaunch:
                    case SimEventType.UpgradeBought:
                    case SimEventType.ModuleFitted:
                        _moneyFlash = Mathf.Max(_moneyFlash, 0.45f);
                        break;
                }
            }

            double money = sim.State.money;
            double diff = money - _moneyShown;
            // Roll quickly; snap when the gap is below what the display can show.
            if (System.Math.Abs(diff) <= System.Math.Max(0.05, System.Math.Abs(money) * 1e-4)) _moneyShown = money;
            else _moneyShown += diff * (1f - Mathf.Exp(-dt * 9f));

            _money.Begin().Append("<b>$").AppendNumber(_moneyShown).Append(Compact ? "</b>  <size=15><color=#5CF0AE>+$" : "</b>  <size=17><color=#5CF0AE>+$")
                .AppendNumber(sim.IncomePerSecond).Append("/s</color></size>");
            _money.Commit();

            _moneyPunch = Mathf.Max(0f, _moneyPunch - dt * 3f);
            _moneyGain = Mathf.Max(0f, _moneyGain - dt * 2.5f);
            _moneyFlash = Mathf.Max(0f, _moneyFlash - dt * 2.5f);
            float punch = _moneyPunch * _moneyPunch;
            _moneyRt.localScale = Vector3.one * (1f + 0.16f * punch);
            Color c = Color.Lerp(UIFactory.Gold, Color.white, 0.6f * _moneyGain);
            c = Color.Lerp(c, UIFactory.Red, _moneyFlash);
            SetColor(_money.Target, c);
        }

        /// <summary>Stops the clock, or lets it run again.</summary>
        private void ToggleClock()
        {
            _controller.ToggleClock();
            GameAudio.Play(Sfx.Click, 0.5f);
        }

        /// <summary>Clean is held (button or C key) to sweep the selected band.</summary>
        private void UpdateSweep()
        {
            bool held = _cleanHold.HeldFor > 0 || GameInput.Held(KeyCode.C);
            _controller.SetSweeping(held && _controller.TimeScale > 0f); // not while the game stands still
            _camera.Locked = _menu.IsOpen;
        }

        private void HandleKeyboard()
        {
            if (_menu.IsOpen) _menu.Update();
            // Esc: cancel a held launch, else leave the launch cam, else open/close the pause menu.
            if (GameInput.Down(KeyCode.Escape) && !_spaceHeld)
            {
                if (_menu.IsOpen) _menu.Close();
                else if (_controller.LaunchCamOn) _controller.LaunchCamOn = false;
                else if (_controller.MoonMode) _controller.MoonMode = false;
                else if (_controller.RecoveryMode) _controller.RecoveryMode = false;
                else if (_controller.TrackerOpen) _controller.TrackerOpen = false;
                else _menu.Open();
            }
            if (_menu.IsOpen) { _spaceHeld = false; return; } // no game shortcuts behind the menu
            // Space works like the Launch button: hold to preview the trajectory, release to launch, Esc to cancel.
            if (GameInput.Down(KeyCode.Space))
            {
                _spaceHeld = true;
                _spaceCancelled = false;
                _spaceDownTime = Time.unscaledTime;
            }
            if (_spaceHeld && GameInput.Down(KeyCode.Escape)) _spaceCancelled = true;
            if (_spaceHeld && GameInput.Up(KeyCode.Space))
            {
                _spaceHeld = false;
                if (!_spaceCancelled) TryLaunch();
            }
            if (GameInput.Down(KeyCode.D)) _alerts.DodgeSoonest();
            if (GameInput.Down(KeyCode.H)) ToggleAllDrawers();
            if (GameInput.Down(KeyCode.L)) _payloads.Cycle();
            if (GameInput.Down(KeyCode.P)) { _controller.CycleFamily(); GameAudio.Play(Sfx.Click, 0.5f); }
            bool shift = GameInput.Held(KeyCode.LeftShift) || GameInput.Held(KeyCode.RightShift);
            if (GameInput.Down(KeyCode.A))
            {
                if (shift) CycleAutoTarget();
                else _controller.ToggleAutoLaunch();
            }
            if (GameInput.Down(KeyCode.T)) _controller.CycleSpeed(shift ? -1 : 1);
            if (GameInput.Down(KeyCode.Z)) ToggleClock();
            if (GameInput.Down(KeyCode.O)) _controller.ShowOrbits = !_controller.ShowOrbits;
            if (GameInput.Down(KeyCode.F)) _controller.LaunchCamOn = !_controller.LaunchCamOn;
            if (GameInput.Down(KeyCode.S)) ToggleTracker();
            if (GameInput.Down(KeyCode.M)) ToggleRecovery();
            if (GameInput.Down(KeyCode.B)) ToggleMoon();
            for (int i = 0; i < _controller.Config.shells.Length && i < 9; i++)
                if (GameInput.Down(KeyCode.Alpha1 + i)) _controller.SelectShell(i);
        }

        private static void SetColor(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }

        /// <summary>Per-frame: cooldown fills, toggle styles and interactable flags (cheap, no allocations).</summary>
        private void RefreshButtons()
        {
            var sim = Sim;
            var state = sim.State;
            int shell = state.selectedShell;

            double launchDuration = sim.GetLaunchCooldownDuration();
            UIFactory.SetCover(_launchCooldown, launchDuration > 0 ? (float)(state.launchCooldown / launchDuration) : 0);
            bool canLaunch = sim.CanLaunch(shell, state.selectedPayload);
            _payloads.Update(_dockDrawer.Open);
            SetInteractable(_launchButton, canLaunch);
            float breathe = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.4f);
            _launchGlowShown = Mathf.MoveTowards(_launchGlowShown, canLaunch ? 1f : 0f, Time.unscaledDeltaTime * 5f);
            SetColor(_launchGlow, UIFactory.Alpha(UIFactory.Amber, _launchGlowShown * _dockDrawer.Open * (0.55f + 0.25f * breathe)));
            _launchSheen.On = canLaunch;

            // While sweeping, the fill shows progress to the next tracked object pushed down.
            bool canSweep = sim.CanSweep(shell), sweeping = state.sweeping && canSweep;
            UIFactory.SetCover(_cleanCooldown, sweeping ? 1f - (float)state.sweepProgress : 0f);
            SetInteractable(_cleanButton, canSweep);
            SetColor(_cleanGlow, UIFactory.Alpha(UIFactory.Green, sweeping ? _dockDrawer.Open * (0.55f + 0.25f * breathe) : 0f));
            _cleanIcon.rectTransform.localRotation = Quaternion.Euler(0, 0, sweeping ? Mathf.Sin(Time.unscaledTime * 14f) * 14f : 0f);
            if (_cleanupTabShown != state.cleanupRevealed) LayoutTabs();

            for (int i = 0; i < _modBgs.Length; i++)
            {
                bool on = i < LaunchMods.Mission.Length ? sim.HasLaunchMod(LaunchMods.Mission[i]) && Applies(LaunchMods.Mission[i]) : ModulesOn != 0;
                SetColor(_modBgs[i], on ? UIFactory.SegmentOnColor : UIFactory.SegmentColor);
                SetColor(_modBorders[i], on ? UIFactory.Cyan : UIFactory.LineColor);
                SetColor(_modIcons[i], on ? UIFactory.Cyan : UIFactory.LabelColor);
            }

            for (int i = 0; i < _familyBgs.Length; i++)
            {
                bool on = i == state.selectedFamily;
                SetColor(_familyBgs[i], on ? UIFactory.SegmentOnColor : UIFactory.SegmentColor);
                SetColor(_familyBorders[i], on ? UIFactory.Cyan : UIFactory.LineColor);
            }

            bool autoUnlocked = sim.Mods.autoLauncherUnlocked;
            bool autoOn = autoUnlocked && !state.autoLaunchPaused;
            SetInteractable(_autoButton, autoUnlocked);
            bool autoWaits = sim.GetAutoLaunchStatus() >= AutoLaunchStatus.NeedsMoney;
            SetColor(_autoTrack, !autoOn ? UIFactory.TrackColor : autoWaits ? UIFactory.Amber : UIFactory.Green);
            SetColor(_autoKnobImage, autoOn ? Color.white : UIFactory.Hex(0x7F92B0));
            var knob = _autoKnob.anchoredPosition;
            float knobX = Mathf.MoveTowards(knob.x, autoOn ? KnobOn : KnobOff, Time.unscaledDeltaTime * 180f);
            if (knob.x != knobX) _autoKnob.anchoredPosition = new Vector2(knobX, 0);

            bool stopped = _controller.ClockStopped;
            SetColor(_pauseBg, stopped ? UIFactory.Alpha(UIFactory.Amber, 0.25f) : UIFactory.Clear);
            SetColor(_pauseIcon, stopped ? UIFactory.Amber : UIFactory.TextColor);
            if (_pausedSign.gameObject.activeSelf != stopped) _pausedSign.gameObject.SetActive(stopped);
            for (int i = 0; i < _speedBgs.Length; i++)
                SetColor(_speedBgs[i], GameController.Speeds[i] != _controller.Speed ? UIFactory.Clear
                    : stopped ? UIFactory.Alpha(UIFactory.SegmentOnColor, 0.35f) : UIFactory.SegmentOnColor); // dim: the speed it goes on at

            _orbits.Set(_controller.ShowOrbits);
            _cam.Set(_controller.LaunchCamOn);
            _recoveryToggle.Set(_controller.RecoveryMode);
            _moonToggle.Set(_controller.MoonMode);
            _trackerToggle.Set(_controller.TrackerOpen);
            if (Compact) RefreshSmallButtons();
        }

        /// <summary>The satellite modules fitted to new launches, as a mask.</summary>
        private int ModulesOn
        {
            get
            {
                int mask = 0;
                foreach (var mod in LaunchMods.Modules) mask |= Sim.State.launchMods & (int)mod;
                return mask;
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

            // --- calendar
            bool controlLost = GameCalendar.ControlLostTime(state) >= 0;
            var now = GameCalendar.Now(state, cfg.calendarDaysPerSecond);
            var d = _date.Begin().Append(controlLost ? "<color=#FF7A7A><b>" : "<b>");
            GameCalendar.AppendDay(d, now).Append("</b>\n<size=12.5>");
            if (controlLost) d.Append("CONTROL LOST</size></color>");
            else GameCalendar.AppendTime(d.Append("<color=#8AA0C0>"), now).Append("</color></size>");
            _date.Commit();
            float beat = controlLost ? 0.5f + 0.5f * Mathf.Sin(time * 3f) : 0f;
            SetColor(_dateBg, new Color(0.6f, 0.06f, 0.06f, 0.7f * beat));

            // --- top bar

            double mult = sim.SustainabilityMultiplier;
            Color healthColor = mult >= 0.9 ? UIFactory.Green : mult >= 0.6 ? UIFactory.Gold : UIFactory.Red;
            _health.Set(Mathf.Clamp01((float)mult), healthColor, 0.35f);
            _health.Value.Begin().AppendInt((long)System.Math.Round(mult * 100));
            _health.Value.Commit();
            _healthText.Begin().Append(mult >= 0.9 ? "<color=#5CF0AE>x" : mult >= 0.6 ? "<color=#FFD27A>x" : "<color=#FF7A7A>x")
                .AppendFixed1(mult).Append(Compact ? "</color>\n<size=12><color=#8AA0C0>income</color></size>" : "</color> <size=13>income</size>");
            _healthText.Commit();

            int sats = 0, tracked = 0, lost = 0;
            double salvage = 0;
            for (int i = 0; i < sim.ShellCount; i++)
            {
                sats += sim.GetSatelliteCount(i);
                tracked += sim.GetTrackedDebris(i);
                lost += state.shells[i].satellitesLost;
                salvage += state.shells[i].salvageEarned;
            }
            _satsTotal.Begin().AppendInt(sats);
            _satsTotal.Commit();
            _debrisTotal.Begin().AppendInt(tracked);
            _debrisTotal.Commit();
            _lostTotal.Begin().AppendInt(lost);
            _lostTotal.Commit();
            if (!Compact) // no room for it there
            {
                if (_salvageRoot.activeSelf != salvage > 0) _salvageRoot.SetActive(salvage > 0);
                _salvageTotal.Begin().Append('$').AppendNumber(salvage);
                _salvageTotal.Commit();
            }

            // --- panels
            for (int i = 0; i < _shellRows.Length; i++) _shellRows[i].Refresh(sim, time);
            for (int i = 0; i < _upgradeRows.Length; i++) _upgradeRows[i].Refresh(sim);

            int affordableTotal = 0;
            for (int t = 0; t < _tabs.Count; t++)
            {
                int affordable = 0;
                for (int i = 0; i < _upgradeRows.Length; i++)
                    if (_upgradeRows[i].Category == _tabs[t] && _upgradeRows[i].Affordable) affordable++;
                if (TabRevealed(t)) affordableTotal += affordable;
                var tl = _tabLabels[t].Begin();
                tl.Append(t == _tab ? "<b>" : "<color=#B3C2D8><b>").Append(CategoryName(_tabs[t])).Append(t == _tab ? "</b>" : "</b></color>");
                if (affordable > 0) tl.Append(" <size=12.5><color=#FFD27A>").AppendInt(affordable).Append("</color></size>");
                _tabLabels[t].Commit();
            }

            // --- dock
            double launchCost = sim.GetLaunchCost(shell, state.selectedPayload);
            bool canPay = state.money >= launchCost;
            double fail = sim.GetLaunchFailureChance(shell);
            _launchTitle.Begin().Append("<b>").Append(IsShip ? Payloads.Tag(state.selectedPayload) : "LAUNCH").Append("</b>  <size=14.5>")
                .Append(IsShip ? "to " : "").Append(cfg.shells[shell].name).Append("</size>");
            _launchTitle.Commit();
            _launchCost.Begin().Append(canPay ? "<b>$" : "<color=#5E0800><b>$").AppendNumber(launchCost).Append(canPay ? "</b>" : "</b></color>");
            _launchCost.Commit();
            var c = _launchNote.Begin();
            double crowding = launchCost - RocketPrice(shell);
            if (_controller.LaunchPreviewHeld) c.Append("release to go");
            else if (fail >= 0.05) c.Append("<color=#8E1000><b>").AppendPercent(fail).Append(" fail risk</b></color>");
            else if (crowding >= 0.05 * launchCost) c.Append("incl. <b>$").AppendNumber(crowding).Append("</b> crowding");
            else c.Append("+").AppendFixed1(sim.GetLaunchDebris(shell, Payloads.Mods(state.selectedPayload, state.launchMods))).Append(" debris");
            _launchNote.Commit();

            var sweep = _cleanLabel.Begin().Append("<b>SWEEP</b>").Append(ScreenLayout.Touch ? "" : " <size=12><color=#9FD8C4>[C]</color></size>").Append("\n<size=13>");
            if (sim.HasLasers) sweep.Append("<color=#5CF0AE>Free</color></size>");
            else sweep.Append(state.money > 0 ? "<color=#FFD27A>$" : "<color=#FF7A7A>$").AppendNumber(sim.GetSweepCostRate(shell)).Append("/s</color></size>");
            _cleanLabel.Commit();

            var a = _autoStatus.Begin();
            switch (sim.GetAutoLaunchStatus())
            {
                case AutoLaunchStatus.Locked: a.Append("Auto locked"); break;
                case AutoLaunchStatus.Off: a.Append("Auto off"); break;
                case AutoLaunchStatus.NeedsMoney: a.Append("<color=#FFB36B>needs $").AppendNumber(sim.GetLaunchCost(state.autoLaunchShell)).Append("</color>"); break;
                case AutoLaunchStatus.BandFull: a.Append("<color=#FFB36B>band full</color>"); break;
                case AutoLaunchStatus.TooMuchDebris: a.Append("<color=#FFB36B>too much debris</color>"); break;
                default: a.Append("Auto ").AppendFixed1(System.Math.Max(0, state.autoLaunchTimer)).Append('s'); break;
            }
            _autoStatus.Commit();
            _autoTargetName.Begin().Append(sim.Mods.autoLauncherUnlocked ? "<b>" : "<color=#7F92B0><b>").Append(cfg.shells[state.autoLaunchShell].name)
                .Append(sim.Mods.autoLauncherUnlocked ? "</b>" : "</b></color>");
            _autoTargetName.Commit();

            for (int i = 0; i < _familyCost.Length; i++)
            {
                // What the plane adds to the price, and to what the satellite earns.
                double cost = sim.GetFamilyCostFactor(shell, i) - 1, pay = IsShip ? 0 : cfg.shells[shell].PlaneIncome(i) - 1;
                bool costs = cost >= 0.005, pays = pay >= 0.005;
                var f = _familyCost[i].Begin();
                if (costs) f.Append("<color=#FFB36B>+").AppendPercent(cost).Append("</color>").Append(pays ? " " : " cost");
                if (pays) f.Append("<color=#5CF0AE>+").AppendPercent(pay).Append("</color>").Append(costs ? "" : " pay");
                if (!costs && !pays) f.Append("cheapest");
                _familyCost[i].Commit();
                if (_familyNamesFor != shell) _familyName[i].text = "<b>" + cfg.FamilyName(shell, i) + "</b>"; // rare: strings are fine
            }
            _familyNamesFor = shell;
            for (int i = 0; i < _modCosts.Length; i++)
            {
                bool modules = i == LaunchMods.Mission.Length;
                var modCost = _modCosts[i].Begin();
                if (!modules) modCost.Append('+').AppendPercent(sim.GetLaunchModCost(LaunchMods.Mission[i]));
                else if (ModulesOn != 0) modCost.Append('+').AppendPercent(sim.GetLaunchModCostFraction(ModulesOn));
                _modCosts[i].Commit();
            }

            // --- key figures on the tabs of panels that are put away
            _topDrawer.Peek.Begin().Append("<b>$").AppendNumber(_moneyShown).Append("</b>  <size=13><color=#5CF0AE>+$").AppendNumber(sim.IncomePerSecond).Append("/s</color></size>");
            _topDrawer.Peek.Commit();
            _dockDrawer.Peek.Begin().Append(canPay ? "<b>$" : "<color=#FF7A7A><b>$").AppendNumber(launchCost).Append(canPay ? "</b>" : "</b></color>");
            _dockDrawer.Peek.Commit();
            double risk = 0;
            for (int i = 0; i < sim.ShellCount; i++) risk = System.Math.Max(risk, sim.GetRisk(i));
            _shellDrawer.Peek.Begin().Append(risk < 0.1 ? "<color=#5CF0AE>" : risk < 0.6 ? "<color=#FFD27A>" : "<color=#FF7A7A>").AppendPercent(risk).Append("</color>");
            _shellDrawer.Peek.Commit();
            _upgradeDrawer.Peek.Begin().Append(affordableTotal > 0 ? "<b>" : "<color=#8AA0C0><b>").AppendInt(affordableTotal);
            _upgradeDrawer.Peek.Commit();

            _followDebug.Refresh(_controller);
            _recovery.Refresh();
            _moon.Refresh();
        }

        private static string CategoryName(UpgradeCategory c)
        {
            switch (c)
            {
                case UpgradeCategory.Launch: return "Launch";
                case UpgradeCategory.Satellites: return "Satellites";
                case UpgradeCategory.Cleanup: return "Cleanup";
                default: return c.ToString();
            }
        }
    }
}
