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
    /// Builds the whole UGUI layout at runtime (1920x1080 reference) and keeps it in sync with the simulation.
    /// Reads state; sends commands only through <see cref="GameController"/>.
    /// Text refreshes run at 10 Hz through <see cref="BufferedText"/> (no allocations); cooldown fills update every frame.
    /// Layout, all frosted glass over the scene: top bar = money, health, totals and view controls; left = shell cards
    /// (also the target picker); right = tabbed upgrades or, instead of them, the satellite tracker; centre = orbit view with the date and next goal at the top,
    /// an event feed, and the action dock (plane, mission add-ons, Sweep, Launch, Auto) along its bottom.
    /// </summary>
    public sealed class UIController : MonoBehaviour
    {
        // Keep in step with OrbitCamera's screen fractions.
        public const float TopBarHeight = 72f;
        public const float LeftWidth = 320f;
        public const float RightWidth = 380f;
        public const float DockHeight = 156f;
        public const float DockBottom = 20f;
        /// <summary>Gap between the panels and the edge of the screen.</summary>
        private const float Edge = 10f;
        /// <summary>Where the upgrade cards start below the top of their panel.</summary>
        private const float UpgradeListTop = 110f;
        private const float Pad = 16f;
        private const float CenterPad = 24f;
        private const float TextRefreshInterval = 0.1f;
        /// <summary>Hold Launch this long to see the trajectory preview (a quick tap just launches).</summary>
        private const float PreviewHoldDelay = 0.15f;

        private static readonly int CanvasId = Shader.PropertyToID("_OrbitalCanvas");

        private GameController _controller;
        private RectTransform _root;
        private SimulationService Sim => _controller.Sim;

        // Top bar
        private BufferedText _money, _healthText, _satsTotal, _debrisTotal, _lostTotal, _salvageTotal;
        private GameObject _salvageRoot;
        private Gauge _health;
        private ToggleChip _cam, _orbits, _recoveryToggle, _trackerToggle;
        private Image[] _speedBgs;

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
        private BufferedText _target, _date;
        private Image _dateBg, _dateGlow;

        // Dock
        private BufferedText _launchTitle, _launchCost, _launchNote, _cleanLabel, _autoStatus;
        private Button _launchButton, _cleanButton, _autoButton;
        private HoldButton _launchHold;
        private Image _launchCooldown, _launchGlow, _launchIcon, _cleanCooldown, _cleanGlow, _cleanIcon;
        private Sheen _launchSheen;
        private HoldButton _cleanHold;
        private BufferedText[] _modDesc;
        private BufferedText _moduleNote;
        private Image[] _familyBgs, _modBgs, _modIcons, _familyBorders, _modBorders;
        private BufferedText[] _familyDv;
        private TextMeshProUGUI[] _familyName;
        private int _familyNamesFor = -1;
        private Image _autoTrack, _autoKnobImage;
        private RectTransform _autoKnob;

        private PauseMenu _menu;
        private FollowDebugPanel _followDebug;
        private RecoveryPanel _recovery;
        private SatelliteTracker _tracker;
        private bool _spaceHeld, _spaceCancelled;
        private float _spaceDownTime;
        private float _textTimer;

        // Feedback: popups, banners, goals, danger cues and the money counter's motion.
        private FloatingText _popups;
        private Banner _banner;
        private MilestoneTracker _milestones;
        private DangerOverlay _danger;
        private RectTransform _moneyRt, _launchRt, _upgradePanel;
        private Vector2 _launchOffsetMin, _launchOffsetMax;
        private double _moneyShown;
        private float _moneyPunch, _moneyGain, _moneyFlash, _launchShake, _launchGlowShown;
        private long _moneyCursor;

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
            _root = root;
            _danger = new DangerOverlay(controller);
            BuildTopBar(root);
            BuildShellPanel(root);
            BuildUpgradePanel(root);
            _tracker = new SatelliteTracker(SidePanel("SatelliteTracker", root, false, RightWidth, Icon.Satellite, "SATELLITE TRACKER", false),
                RightWidth - Edge - Pad * 2, controller);
            BuildCenter(root);
            BuildDock(root);
            var date = BuildDate(root);
            _followDebug = new FollowDebugPanel(root, (LeftWidth - RightWidth) * 0.5f);
            // Recovery planner: bottom-right of the orbit view, beside the event feed, above the dock.
            _recovery = new RecoveryPanel(root, controller, RightWidth + CenterPad, DockBottom + DockHeight + 12);
            HoverInfo.Create(root, controller, () => _menu != null && _menu.IsOpen);
            BuildFeedback(root, date);
            _menu = new PauseMenu(root, controller); // last: drawn above everything
            SelectTab(0);
            LayoutTabs();
            RefreshTexts();
        }

        /// <summary>Anchors to the parent's right edge, vertically centred, <paramref name="right"/> px in.</summary>
        private static RectTransform PlaceRight(RectTransform rt, float right, float w, float h) =>
            UIFactory.Pin(rt, new Vector2(1, 0.5f), -right, 0, w, h);

        private void BuildTopBar(RectTransform root)
        {
            const float height = TopBarHeight - Edge;
            var bar = UIFactory.Glass("TopBar", root).rectTransform;
            bar.anchorMin = new Vector2(0, 1);
            bar.anchorMax = new Vector2(1, 1);
            bar.pivot = new Vector2(0.5f, 1);
            bar.offsetMin = new Vector2(Edge, -TopBarHeight);
            bar.offsetMax = new Vector2(-Edge, -Edge);

            UIFactory.Place(UIFactory.Glyph("Logo", bar, Icon.Orbit, UIFactory.Cyan).rectTransform, 20, 16, 30, 30);
            var brand = UIFactory.Display("Brand", bar, 17, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft, "<b>ORBITAL</b>");
            brand.characterSpacing = 14;
            UIFactory.Place(brand.rectTransform, 60, 0, 112, height);
            VerticalLine(bar, 180);

            _money = new BufferedText(UIFactory.Display("Money", bar, 33, UIFactory.Gold, TextAlignmentOptions.MidlineLeft));
            _money.Target.textWrappingMode = TextWrappingModes.NoWrap;
            _moneyRt = UIFactory.Place(_money.Target.rectTransform, 200, 0, 300, height);
            _moneyRt.pivot = new Vector2(0, 0.5f); // punch scales from the left edge, centred vertically
            _moneyRt.anchoredPosition = new Vector2(200, -height * 0.5f);
            _moneyShown = _controller.State.money;
            _moneyCursor = _controller.Sim.Events.Head;
            VerticalLine(bar, 496);

            _health = new Gauge("Health", bar, 13);
            UIFactory.Place(_health.Root, 512, 6, 50, 50);
            var healthLabel = UIFactory.Text("HealthLabel", bar, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, "Orbital health");
            UIFactory.Place(healthLabel.rectTransform, 572, 13, 110, 18);
            _healthText = new BufferedText(UIFactory.Display("HealthValue", bar, 15, UIFactory.TextColor));
            UIFactory.Place(_healthText.Target.rectTransform, 572, 30, 110, 20);
            VerticalLine(bar, 684);

            _satsTotal = Total(bar, 700, 104, Icon.Satellite, "Satellites", UIFactory.TextColor, out _);
            _debrisTotal = Total(bar, 804, 132, Icon.Debris, "Tracked debris", UIFactory.TextColor, out _);
            _lostTotal = Total(bar, 936, 88, Icon.Lost, "Lost", UIFactory.TextColor, out _);
            _salvageTotal = Total(bar, 1024, 100, Icon.Recycle, "Salvage", UIFactory.Gold, out _salvageRoot);
            _salvageRoot.SetActive(false);

            // Right-hand controls, laid out from the right edge.
            const float h = 40, gap = 8;
            float right = 16;
            UIFactory.Button("Menu", bar, UIFactory.SegmentColor, () => _menu.Open(), out var menuBg);
            UIFactory.Border(menuBg, UIFactory.StrongLineColor);
            PlaceRight(menuBg.rectTransform, right, h, h);
            UIFactory.Stretch(UIFactory.Glyph("Icon", menuBg.transform, Icon.Menu, UIFactory.TextColor).rectTransform, 10, 10, 10, 10);
            right += h + gap;

            _cam = new ToggleChip(bar, "Launch cam", "F", Icon.Camera, UIFactory.Cyan, () => _controller.LaunchCamOn = !_controller.LaunchCamOn);
            PlaceRight(_cam.Root, right, 142, h);
            right += 142 + gap;
            _orbits = new ToggleChip(bar, "Orbits", "O", Icon.Orbit, UIFactory.Cyan, () => _controller.ShowOrbits = !_controller.ShowOrbits);
            PlaceRight(_orbits.Root, right, 106, h);
            right += 106 + gap;
            _recoveryToggle = new ToggleChip(bar, "Mining", "M", Icon.Asteroid, UIFactory.Gold, () => _controller.RecoveryMode = !_controller.RecoveryMode);
            PlaceRight(_recoveryToggle.Root, right, 126, h);
            right += 126 + gap;
            _trackerToggle = new ToggleChip(bar, "Tracker", "S", Icon.Satellite, UIFactory.Cyan, () => _controller.TrackerOpen = !_controller.TrackerOpen);
            PlaceRight(_trackerToggle.Root, right, 118, h);
            right += 118 + gap;

            // Time scale: a segmented control, one segment per speed ([T] cycles).
            int speeds = GameController.TimeScales.Length;
            const float segW = 42f;
            var seg = UIFactory.Plate("Speed", bar, UIFactory.SegmentColor);
            UIFactory.Border(seg, UIFactory.LineColor);
            PlaceRight(seg.rectTransform, right, segW * speeds + 6, h);
            _speedBgs = new Image[speeds];
            for (int i = 0; i < speeds; i++)
            {
                int scale = GameController.TimeScales[i];
                UIFactory.Button("x" + scale, seg.transform, UIFactory.Clear, () => _controller.SetTimeScale(scale), out var bg);
                UIFactory.Place(bg.rectTransform, 3 + i * segW, 3, segW, h - 6);
                var t = UIFactory.Display("Label", bg.transform, 14.5f, UIFactory.TextColor, TextAlignmentOptions.Center, scale + "x");
                UIFactory.Stretch(t.rectTransform);
                _speedBgs[i] = bg;
            }
            SlideIn.Play(bar, new Vector2(0, 90), 0.1f);
        }

        private static void VerticalLine(RectTransform bar, float x) =>
            UIFactory.Place(UIFactory.Panel("Divider", bar, UIFactory.LineColor).rectTransform, x, 14, 1, TopBarHeight - Edge - 28);

        /// <summary>A figure in the top bar: icon, value, and what it is underneath.</summary>
        private static BufferedText Total(RectTransform bar, float x, float w, Icon icon, string label, Color color, out GameObject root)
        {
            var rt = UIFactory.Place(UIFactory.Rect(label, bar), x, 0, w, TopBarHeight - Edge);
            root = rt.gameObject;
            UIFactory.Place(UIFactory.Glyph("Icon", rt, icon, UIFactory.LabelColor).rectTransform, 0, 21, 20, 20);
            var v = new BufferedText(UIFactory.Display("Value", rt, 18, color), 64);
            v.Target.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Place(v.Target.rectTransform, 28, 11, w - 28, 22);
            UIFactory.Place(UIFactory.Text("Label", rt, 12, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, label).rectTransform, 28, 34, w - 28, 16);
            return v;
        }

        /// <summary>A glass side panel hanging below the top bar, with a heading. The caller sets its height.</summary>
        private static RectTransform SidePanel(string name, RectTransform root, bool left, float width, Icon icon, string heading, bool slide = true)
        {
            var panel = UIFactory.Glass(name, root).rectTransform;
            float x = left ? 0 : 1;
            UIFactory.Pin(panel, new Vector2(x, 1), left ? Edge : -Edge, -TopBarHeight - Edge, width - Edge, 400);
            UIFactory.Place(UIFactory.Glyph("Icon", panel, icon, UIFactory.Cyan).rectTransform, Pad + 2, 17, 18, 18);
            var title = UIFactory.Label("Title", panel, heading, 14);
            title.color = UIFactory.TextColor;
            UIFactory.Place(title.rectTransform, Pad + 28, 17, 200, 20);
            var line = UIFactory.Panel("Line", panel, UIFactory.Alpha(UIFactory.Cyan, 0.45f), UITheme.FadeRight);
            UIFactory.Place(line.rectTransform, Pad, 44, width - Edge - Pad * 2, 1);
            if (slide) SlideIn.Play(panel, new Vector2(left ? -width - 20 : width + 20, 0), 0.25f);
            return panel;
        }

        private void BuildShellPanel(RectTransform root)
        {
            var panel = SidePanel("ShellPanel", root, true, LeftWidth, Icon.Orbit, "ORBIT SHELLS");
            float inner = LeftWidth - Edge - Pad * 2;

            var hint = UIFactory.Text("Hint", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "click to target");
            UIFactory.Place(hint.rectTransform, Pad, 19, inner, 18);

            int n = _controller.Config.shells.Length;
            const float step = ShellStatsRow.Height + ShellStatsRow.Gap;
            _shellRows = new ShellStatsRow[n];
            var rowsRoot = UIFactory.Rect("Shells", panel);
            UIFactory.Place(rowsRoot, Pad, 58, inner, step * n);
            for (int i = 0; i < n; i++)
                _shellRows[i] = new ShellStatsRow(rowsRoot, i * step, inner, i, _controller);

            var foot = UIFactory.Text("Footnote", panel, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft,
                "<color=#FFD27A>Gold line</color>: crowded, income premium starts.\n<color=#FF7A7A>Red line</color>: full premium, but most satellites die young.");
            UIFactory.Place(foot.rectTransform, Pad, 58 + step * n + 2, inner, 34);
            panel.sizeDelta = new Vector2(panel.sizeDelta.x, 58 + step * n + 2 + 34 + Pad);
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
            float space = _root.rect.height - TopBarHeight - Edge * 2;
            float target = Mathf.Min(space, UpgradeListTop + _upgradeScroll.content.rect.height + Pad);
            var size = _upgradePanel.sizeDelta;
            if (Mathf.Approximately(size.y, target)) return;
            size.y = Mathf.Abs(size.y - target) < 0.5f ? target : Mathf.Lerp(size.y, target, 1f - Mathf.Exp(-dt * 16f));
            _upgradePanel.sizeDelta = size;
        }

        private void BuildCenter(RectTransform root)
        {
            var top = new Vector2(0, 1);
            var plate = UIFactory.Panel("Target", root, UIFactory.Hex(0x0A1424, 0.75f), UITheme.FadeRight);
            UIFactory.Pin(plate.rectTransform, top, LeftWidth + CenterPad - 6, -(TopBarHeight + 14), 330, 30);
            UIFactory.Place(UIFactory.Glyph("Icon", plate.transform, Icon.Target, UIFactory.Cyan).rectTransform, 8, 6, 18, 18);
            _target = new BufferedText(UIFactory.Text("Label", plate.transform, 14, UIFactory.DimTextColor, TextAlignmentOptions.MidlineLeft));
            UIFactory.Stretch(_target.Target.rectTransform, 34, 0, 0, 0);

            var feed = UIFactory.Glass("EventFeed", root, UITheme.Cut.Large, false).rectTransform;
            UIFactory.Pin(feed, Vector2.zero, LeftWidth + CenterPad, DockBottom + DockHeight + 12, 440, 178);
            var title = UIFactory.Label("Title", feed, "MISSION LOG");
            UIFactory.Place(title.rectTransform, 18, 12, 200, 16);
            var lines = UIFactory.Rect("Lines", feed);
            UIFactory.Stretch(lines, 18, 34, 12, 12);
            lines.gameObject.AddComponent<RectMask2D>(); // oldest lines scroll off the top
            _log = new EventLogView(lines, Sim);
            SlideIn.Play(feed, new Vector2(0, -60), 0.6f);
        }

        /// <summary>Calendar and next goal, top-centre of the orbit view, just under the top bar.</summary>
        private RectTransform BuildDate(RectTransform root)
        {
            _dateBg = UIFactory.Glass("Date", root, UITheme.Cut.Large, false);
            _dateGlow = UIFactory.Glow(_dateBg, UIFactory.Clear, UITheme.Cut.Large);
            var rt = UIFactory.Pin(_dateBg.rectTransform, new Vector2(0.5f, 1), (LeftWidth - RightWidth) * 0.5f, -(TopBarHeight + 14), 400, 88);
            var t = UIFactory.Display("Label", rt, 21, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Place(t.rectTransform, 4, 6, 392, 40);
            _date = new BufferedText(t);
            SlideIn.Play(rt, new Vector2(0, 60), 0.45f);
            return rt;
        }

        private void BuildDock(RectTransform root)
        {
            var dock = UIFactory.Glass("Dock", root).rectTransform;
            dock.anchorMin = Vector2.zero;
            dock.anchorMax = new Vector2(1, 0);
            dock.pivot = new Vector2(0.5f, 0);
            dock.offsetMin = new Vector2(LeftWidth + CenterPad, DockBottom);
            dock.offsetMax = new Vector2(-(RightWidth + CenterPad), DockBottom + DockHeight);

            const float pad = 16, top = 40;
            const float bodyH = DockHeight - top - pad;

            // --- Orbital plane (inclination family): changes the launch's delta-v cost and which debris it meets.
            const float planeW = 172;
            var pl = UIFactory.Label("PlaneLabel", dock, "PLANE  <color=#B3C2D8>[P]</color>");
            UIFactory.Place(pl.rectTransform, pad + 4, pad, planeW, 16);
            int families = _controller.Config.FamilyCount;
            _familyBgs = new Image[families];
            _familyBorders = new Image[families];
            _familyDv = new BufferedText[families];
            _familyName = new TextMeshProUGUI[families];
            float famH = (bodyH - 5 * (families - 1)) / families;
            for (int i = 0; i < families; i++)
            {
                int family = i;
                UIFactory.Button("Plane " + i, dock, UIFactory.SegmentColor, () => { _controller.SelectFamily(family); GameAudio.Play(Sfx.Click, 0.5f); }, out var bg);
                UIFactory.Place(bg.rectTransform, pad, top + i * (famH + 5), planeW, famH);
                _familyBorders[i] = UIFactory.Border(bg, UIFactory.LineColor);
                PlaneIcon(bg.transform, (float)_controller.Config.inclinationFamilies[i]);
                var name = UIFactory.Text("Name", bg.transform, 13.5f, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft);
                _familyName[i] = name;
                UIFactory.Stretch(name.rectTransform, 36, 0, 8, 0);
                var dv = UIFactory.Text("Dv", bg.transform, 12, UIFactory.DimTextColor, TextAlignmentOptions.MidlineRight);
                UIFactory.Stretch(dv.rectTransform, 36, 0, 9, 0);
                _familyBgs[i] = bg;
                _familyDv[i] = new BufferedText(dv);
            }

            var divider = UIFactory.Panel("Divider", dock, UIFactory.LineColor);
            UIFactory.Place(divider.rectTransform, pad + planeW + 13, pad, 1, DockHeight - pad * 2);
            const float modsLeft = pad + planeW + 27;

            // --- Right side, laid out from the right edge: Auto, Launch, Sweep.
            const float autoW = 86, launchW = 236, cleanW = 128, gap = 14;
            float right = pad - 4;
            BuildAuto(dock, right, autoW);
            right += autoW + gap - 4;
            BuildLaunch(dock, right, launchW, pad);
            right += launchW + gap;
            BuildSweep(dock, right, cleanW, pad);
            right += cleanW + gap;

            // --- Mission add-ons: toggles in a 2x2 grid between the plane column and Sweep, applied to every launch.
            // (Shield, solar panels and ion drive belong to the satellites: they are in the satellite tracker.)
            var ml = UIFactory.Label("ModsLabel", dock, "MISSION ADD-ONS");
            UIFactory.Place(ml.rectTransform, modsLeft + 4, pad, 160, 16);
            var note = UIFactory.Text("ModuleNote", dock, 12, UIFactory.LabelColor, TextAlignmentOptions.TopRight);
            note.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(note.rectTransform, modsLeft + 160, pad, right, 0);
            _moduleNote = new BufferedText(note);
            var grid = UIFactory.Rect("AddOns", dock);
            UIFactory.Stretch(grid, modsLeft, top, right, pad);
            var cfg = _controller.Config;
            int count = LaunchMods.Mission.Length;
            _modBgs = new Image[count];
            _modIcons = new Image[count];
            _modBorders = new Image[count];
            _modDesc = new BufferedText[count];
            for (int i = 0; i < count; i++)
            {
                var mod = LaunchMods.Mission[i];
                UIFactory.Button("Mod " + mod, grid, UIFactory.SegmentColor, () => { _controller.Sim.ToggleLaunchMod(mod); GameAudio.Play(Sfx.Click, 0.5f); }, out var bg);
                var rt = bg.rectTransform;
                const int Cols = 2;
                int col = i % Cols, row = i / Cols;
                rt.anchorMin = new Vector2(col / (float)Cols, row == 0 ? 0.5f : 0f);
                rt.anchorMax = new Vector2((col + 1) / (float)Cols, row == 0 ? 1f : 0.5f);
                rt.offsetMin = new Vector2(col == 0 ? 0 : 3, row == 0 ? 3 : 0);
                rt.offsetMax = new Vector2(col == Cols - 1 ? 0 : -3, row == 0 ? 0 : -3);
                _modBorders[i] = UIFactory.Border(bg, UIFactory.LineColor);

                _modIcons[i] = UIFactory.Glyph("Icon", bg.transform, IconFor(mod), UIFactory.LabelColor);
                UIFactory.Place(_modIcons[i].rectTransform, 11, 6, 21, 21);
                var cost = UIFactory.Text("Cost", bg.transform, 11.5f, UIFactory.Hex(0xFFB36B), TextAlignmentOptions.Top,
                    "+" + Mathf.RoundToInt((float)cfg.LaunchModCost(mod) * 100f) + "%");
                UIFactory.Place(cost.rectTransform, 2, 29, 39, 15);
                var name = UIFactory.Text("Name", bg.transform, 13.5f, UIFactory.TextColor, TextAlignmentOptions.TopLeft, "<b>" + LaunchMods.Name(mod) + "</b>");
                name.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(name.rectTransform, 42, 7, 2, 0);
                var desc = UIFactory.Text("Desc", bg.transform, 12, UIFactory.LabelColor);
                desc.textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(desc.rectTransform, 42, 26, 2, 0);
                _modDesc[i] = new BufferedText(desc);
                _modBgs[i] = bg;
            }
            SlideIn.Play(dock, new Vector2(0, -200), 0.4f);
        }

        /// <summary>A small globe with the plane's tilt drawn across it.</summary>
        private static void PlaneIcon(Transform parent, float degrees)
        {
            var ring = UIFactory.Panel("Globe", parent, UIFactory.StrongLineColor, UITheme.Ring);
            UIFactory.Pin(ring.rectTransform, new Vector2(0, 0.5f), 11, 0, 16, 16);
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

        private void BuildLaunch(RectTransform dock, float right, float w, float pad)
        {
            const UITheme.Cut cut = UITheme.Cut.Large;
            _launchButton = UIFactory.Button("Launch", dock, UIFactory.Amber, () => TryLaunch(), out var bg, cut);
            UIFactory.Shade(bg, new Color(1.25f, 1.25f, 1.25f), new Color(0.88f, 0.7f, 0.55f));
            _launchRt = PlaceDockRight(bg.rectTransform, right, w, pad);
            _launchOffsetMin = _launchRt.offsetMin;
            _launchOffsetMax = _launchRt.offsetMax;
            _launchHold = bg.gameObject.AddComponent<HoldButton>();
            var t = bg.transform;
            _launchGlow = UIFactory.Glow(bg, UIFactory.Clear, cut);
            var clip = UIFactory.Rect("Clip", t);
            UIFactory.Stretch(clip, 1, 1, 1, 1);
            clip.gameObject.AddComponent<RectMask2D>();
            _launchSheen = Sheen.Create(clip, new Color(1f, 0.95f, 0.8f, 0.55f));
            _launchCooldown = UIFactory.Cover(t, UIFactory.Hex(0x1A0D04, 0.72f), cut);
            UIFactory.Border(bg, UIFactory.Hex(0xFFE0A8, 0.8f), cut);

            _launchIcon = UIFactory.Glyph("Icon", t, Icon.Rocket, UIFactory.Ink);
            UIFactory.Place(_launchIcon.rectTransform, 16, 20, 46, 46);
            _launchTitle = new BufferedText(UIFactory.Display("Title", t, 24, UIFactory.Ink));
            UIFactory.Place(_launchTitle.Target.rectTransform, 74, 12, w - 78, 48);
            _launchTitle.Target.lineSpacing = -14;
            _launchCost = new BufferedText(UIFactory.Display("Cost", t, 16, UIFactory.Ink, TextAlignmentOptions.TopLeft));
            UIFactory.Place(_launchCost.Target.rectTransform, 74, 62, w - 78, 22);
            _launchNote = new BufferedText(UIFactory.Text("Note", t, 13, UIFactory.Ink, TextAlignmentOptions.Top));
            UIFactory.Place(_launchNote.Target.rectTransform, 4, 97, w - 8, 18);
        }

        private void BuildSweep(RectTransform dock, float right, float w, float pad)
        {
            // Held to sweep (the click itself does nothing; HoldButton tracks the press).
            const UITheme.Cut cut = UITheme.Cut.Large;
            _cleanButton = UIFactory.Button("Clean", dock, UIFactory.Hex(0x12483F, 0.85f), () => { }, out var bg, cut);
            UIFactory.Shade(bg, new Color(1.3f, 1.3f, 1.3f), new Color(0.7f, 0.75f, 0.8f));
            _cleanHold = bg.gameObject.AddComponent<HoldButton>();
            PlaceDockRight(bg.rectTransform, right, w, pad);
            _cleanGlow = UIFactory.Glow(bg, UIFactory.Clear, cut);
            _cleanCooldown = UIFactory.Cover(bg.transform, UIFactory.Hex(0x5CF0AE, 0.28f), cut);
            UIFactory.Border(bg, UIFactory.Hex(0x4FD8B0, 0.75f), cut);
            _cleanIcon = UIFactory.Glyph("Icon", bg.transform, Icon.Sweep, UIFactory.Green);
            UIFactory.Pin(_cleanIcon.rectTransform, new Vector2(0.5f, 1), 0, -12, 34, 34);
            var t = UIFactory.Display("Label", bg.transform, 19, UIFactory.Hex(0xC9FFE8), TextAlignmentOptions.Top);
            UIFactory.Stretch(t.rectTransform, 2, 52, 2, 4);
            _cleanLabel = new BufferedText(t);
        }

        private static RectTransform PlaceDockRight(RectTransform rt, float right, float w, float pad)
        {
            rt.anchorMin = new Vector2(1, 0);
            rt.anchorMax = new Vector2(1, 1);
            rt.pivot = new Vector2(1, 0.5f);
            rt.offsetMin = new Vector2(-right - w, pad);
            rt.offsetMax = new Vector2(-right, -pad);
            return rt;
        }

        private void BuildAuto(RectTransform dock, float right, float w)
        {
            _autoButton = UIFactory.Button("Auto", dock, UIFactory.Clear, () => _controller.ToggleAutoLaunch(), out var bg);
            PlaceDockRight(bg.rectTransform, right, w, 16);

            _autoTrack = UIFactory.Panel("Track", bg.transform, UIFactory.TrackColor, UITheme.Pill);
            UIFactory.Pin(_autoTrack.rectTransform, new Vector2(0.5f, 1), 0, -18, 52, 26);
            _autoKnobImage = UIFactory.Panel("Knob", _autoTrack.transform, UIFactory.Hex(0x7F92B0), UITheme.Pill);
            _autoKnob = UIFactory.Pin(_autoKnobImage.rectTransform, new Vector2(0, 0.5f), 4, 0, 18, 18);

            var label = UIFactory.Display("Label", bg.transform, 14, UIFactory.TextColor, TextAlignmentOptions.Top, "AUTO  <size=12><color=#8AA0C0>[A]</color></size>");
            UIFactory.Place(label.rectTransform, 0, 56, w, 20);
            _autoStatus = new BufferedText(UIFactory.Text("Status", bg.transform, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.Top));
            UIFactory.Place(_autoStatus.Target.rectTransform, 0, 77, w, 36);
        }

        /// <summary>
        /// Live effect of each add-on on the selected band, as "without -> with" (debris per launch for the stage
        /// options), and the satellite modules new launches carry. Cheap enough for the text refresh (no allocations).
        /// </summary>
        private void RefreshModDescriptions()
        {
            var sim = Sim;
            int shell = sim.State.selectedShell, mods = sim.State.launchMods;
            for (int i = 0; i < _modDesc.Length; i++)
            {
                var mod = LaunchMods.Mission[i];
                int off = mods & ~(int)mod, on = mods | (int)mod;
                var d = _modDesc[i].Begin();
                switch (mod)
                {
                    case LaunchMod.ReusableBooster:
                    case LaunchMod.StageDisposal:
                        d.Append("debris ").AppendFixed1(sim.GetLaunchDebris(shell, off)).Append(" \u2192 <color=#5CF0AE>")
                         .AppendFixed1(sim.GetLaunchDebris(shell, on)).Append("</color>");
                        break;
                    case LaunchMod.DeorbitKit:
                        d.Append(shell == 0 ? "dead bus burns up" : "leaves no dead bus");
                        break;
                    case LaunchMod.Rideshare:
                        // Cost per satellite, and the catch.
                        d.Append("<color=#5CF0AE>$").AppendNumber(sim.GetLaunchCost(shell, sim.State.selectedFamily, on) / sim.SatellitesPerLaunch(on))
                         .Append("</color> ea, life x").AppendFixed1(sim.Config.rideshareLifespan);
                        break;
                }
                _modDesc[i].Commit();
            }

            // Modules picked in the tracker raise the launch price, so say so next to it.
            int modules = 0;
            foreach (var mod in LaunchMods.Modules) if (LaunchMods.Has(mods, mod)) modules |= (int)mod;
            var n = _moduleNote.Begin();
            if (modules == 0) n.Append("satellite modules: tracker [S]");
            else n.Append("<color=#4FD8FF>satellite modules +").AppendPercent(sim.GetLaunchModCostFraction(modules)).Append("</color>  [S]");
            _moduleNote.Commit();
        }

        // ------------------------------------------------------------------ update

        private void Update()
        {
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
            bool tracker = _controller.TrackerOpen;
            if (_upgradePanel.gameObject.activeSelf == tracker) _upgradePanel.gameObject.SetActive(!tracker); // they share the place
            _tracker.Update(dt, _root.rect.height - TopBarHeight - Edge * 2);
            FitUpgradePanel(dt);
            if (!_menu.IsOpen) _recovery.Update(dt);
            RefreshButtons();
        }

        // ------------------------------------------------------------------ feedback

        private void BuildFeedback(RectTransform root, RectTransform date)
        {
            _popups = new FloatingText(root, _controller);
            _popups.MoneyAnchor = () => (Vector2)_moneyRt.position + new Vector2(262f, 9f) * root.lossyScale.x; // canvas units -> pixels
            var clean = (RectTransform)_cleanButton.transform;
            _popups.SweepAnchor = () => (Vector2)clean.TransformPoint(new Vector3(clean.rect.center.x, clean.rect.yMax + 12f, 0f));
            _banner = new Banner(root, (LeftWidth - RightWidth) * 0.5f, TopBarHeight + 116);
            _milestones = new MilestoneTracker(date, _controller, _banner);
            _danger.Banner = _banner;
        }

        /// <summary>Launch, or say clearly why not: a buzz, a shaking button and a red money flash when broke.</summary>
        private void TryLaunch()
        {
            if (_controller.Launch()) return;
            var sim = Sim;
            if (sim.State.launchCooldown > 0) return; // just not ready yet: the cooldown fill already says so
            if (sim.State.money < sim.GetLaunchCost(sim.State.selectedShell))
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
            _banner.Update(dt);
            _milestones.Update(dt);
            _danger.Update(dt);
            UpdateMoney(dt);

            _launchShake = Mathf.Max(0f, _launchShake - dt * 3f);
            var shake = new Vector2(Mathf.Sin(Time.unscaledTime * 55f) * 9f * _launchShake * _launchShake, 0f);
            _launchRt.offsetMin = _launchOffsetMin + shake;
            _launchRt.offsetMax = _launchOffsetMax + shake;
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
                    case SimEventType.Launch:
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

            _money.Begin().Append("<b>$").AppendNumber(_moneyShown).Append("</b>  <size=17><color=#5CF0AE>+$")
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

        /// <summary>Clean is held (button or C key) to sweep the selected band.</summary>
        private void UpdateSweep()
        {
            bool held = _cleanHold.HeldFor > 0 || GameInput.Held(KeyCode.C);
            _controller.SetSweeping(held && !_menu.IsOpen);
        }

        private void HandleKeyboard()
        {
            if (_menu.IsOpen) _menu.Update();
            // Esc: cancel a held launch, else leave the launch cam, else open/close the pause menu.
            if (GameInput.Down(KeyCode.Escape) && !_spaceHeld)
            {
                if (_menu.IsOpen) _menu.Close();
                else if (_controller.LaunchCamOn) _controller.LaunchCamOn = false;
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
            if (GameInput.Down(KeyCode.P)) { _controller.CycleFamily(); GameAudio.Play(Sfx.Click, 0.5f); }
            if (GameInput.Down(KeyCode.A)) _controller.ToggleAutoLaunch();
            if (GameInput.Down(KeyCode.T)) _controller.CycleTimeScale();
            if (GameInput.Down(KeyCode.O)) _controller.ShowOrbits = !_controller.ShowOrbits;
            if (GameInput.Down(KeyCode.F)) _controller.LaunchCamOn = !_controller.LaunchCamOn;
            if (GameInput.Down(KeyCode.S)) _controller.TrackerOpen = !_controller.TrackerOpen;
            if (GameInput.Down(KeyCode.M)) _controller.RecoveryMode = !_controller.RecoveryMode;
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
            bool canLaunch = sim.CanLaunch(shell);
            SetInteractable(_launchButton, canLaunch);
            float breathe = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * 2.4f);
            _launchGlowShown = Mathf.MoveTowards(_launchGlowShown, canLaunch ? 1f : 0f, Time.unscaledDeltaTime * 5f);
            SetColor(_launchGlow, UIFactory.Alpha(UIFactory.Amber, _launchGlowShown * (0.55f + 0.25f * breathe)));
            _launchSheen.On = canLaunch;

            // While sweeping, the fill shows progress to the next tracked object pushed down.
            bool canSweep = sim.CanSweep(shell), sweeping = state.sweeping && canSweep;
            UIFactory.SetCover(_cleanCooldown, sweeping ? 1f - (float)state.sweepProgress : 0f);
            SetInteractable(_cleanButton, canSweep);
            SetColor(_cleanGlow, UIFactory.Alpha(UIFactory.Green, sweeping ? 0.55f + 0.25f * breathe : 0f));
            _cleanIcon.rectTransform.localRotation = Quaternion.Euler(0, 0, sweeping ? Mathf.Sin(Time.unscaledTime * 14f) * 14f : 0f);
            if (_cleanupTabShown != state.cleanupRevealed) LayoutTabs();

            for (int i = 0; i < _modBgs.Length; i++)
            {
                bool on = sim.HasLaunchMod(LaunchMods.Mission[i]);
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
            SetColor(_autoTrack, autoOn ? UIFactory.Green : UIFactory.TrackColor);
            SetColor(_autoKnobImage, autoOn ? Color.white : UIFactory.Hex(0x7F92B0));
            var knob = _autoKnob.anchoredPosition;
            float knobX = Mathf.MoveTowards(knob.x, autoOn ? 30f : 4f, Time.unscaledDeltaTime * 180f);
            if (knob.x != knobX) _autoKnob.anchoredPosition = new Vector2(knobX, 0);

            for (int i = 0; i < _speedBgs.Length; i++)
                SetColor(_speedBgs[i], GameController.TimeScales[i] == _controller.TimeScale ? UIFactory.SegmentOnColor : UIFactory.Clear);

            _orbits.Set(_controller.ShowOrbits);
            _cam.Set(_controller.LaunchCamOn);
            _recoveryToggle.Set(_controller.RecoveryMode);
            _trackerToggle.Set(_controller.TrackerOpen);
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
            var d = _date.Begin();
            d.Append(controlLost ? "<color=#FF7A7A><b>" : "<b>");
            GameCalendar.Append(d, GameCalendar.Now(state, cfg.calendarDaysPerSecond));
            d.Append("</b>");
            if (controlLost) d.Append("\n<size=12>KESSLER CASCADE: CONTROL LOST</size></color>");
            _date.Commit();
            float beat = controlLost ? 0.5f + 0.5f * Mathf.Sin(time * 3f) : 0f;
            SetColor(_dateBg, Color.Lerp(UIFactory.GlassColor, new Color(0.45f, 0.06f, 0.06f, 0.96f), beat));
            SetColor(_dateGlow, UIFactory.Alpha(UIFactory.Red, 0.7f * beat));

            // --- top bar

            double mult = sim.SustainabilityMultiplier;
            Color healthColor = mult >= 0.9 ? UIFactory.Green : mult >= 0.6 ? UIFactory.Gold : UIFactory.Red;
            _health.Set(Mathf.Clamp01((float)mult), healthColor, 0.35f);
            _health.Value.Begin().AppendInt((long)System.Math.Round(mult * 100));
            _health.Value.Commit();
            _healthText.Begin().Append(mult >= 0.9 ? "<color=#5CF0AE>x" : mult >= 0.6 ? "<color=#FFD27A>x" : "<color=#FF7A7A>x")
                .AppendFixed1(mult).Append("</color> <size=13>income</size>");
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
            if (_salvageRoot.activeSelf != salvage > 0) _salvageRoot.SetActive(salvage > 0);
            _salvageTotal.Begin().Append('$').AppendNumber(salvage);
            _salvageTotal.Commit();

            // --- panels
            for (int i = 0; i < _shellRows.Length; i++) _shellRows[i].Refresh(sim, time);
            for (int i = 0; i < _upgradeRows.Length; i++) _upgradeRows[i].Refresh(sim);

            for (int t = 0; t < _tabs.Count; t++)
            {
                int affordable = 0;
                for (int i = 0; i < _upgradeRows.Length; i++)
                    if (_upgradeRows[i].Category == _tabs[t] && _upgradeRows[i].Affordable) affordable++;
                var tl = _tabLabels[t].Begin();
                tl.Append(t == _tab ? "<b>" : "<color=#B3C2D8><b>").Append(CategoryName(_tabs[t])).Append(t == _tab ? "</b>" : "</b></color>");
                if (affordable > 0) tl.Append(" <size=12.5><color=#FFD27A>").AppendInt(affordable).Append("</color></size>");
                _tabLabels[t].Commit();
            }

            _target.Begin().Append("Target <b><color=#4FD8FF>").Append(cfg.shells[shell].name).Append("</color></b>  ·  ")
                .Append(cfg.FamilyName(shell, state.selectedFamily)).Append("  ·  ")
                .AppendFixed1(sim.GetLaunchDeltaV(shell, state.selectedFamily) * sim.Physics.kmPerSecondPerUnit).Append(" km/s");
            _target.Commit();

            // --- dock
            double launchCost = sim.GetLaunchCost(shell);
            bool canPay = state.money >= launchCost;
            _launchTitle.Begin().Append("<b>LAUNCH</b>\n<size=15>to ").Append(cfg.shells[shell].name).Append("</size>");
            _launchTitle.Commit();
            _launchCost.Begin().Append(canPay ? "<b>$" : "<color=#5E0800><b>$").AppendNumber(launchCost).Append(canPay ? "</b>" : "</b></color>")
                .Append("  <size=13>+").AppendFixed1(sim.GetLaunchDebris(shell)).Append(" debris</size>");
            _launchCost.Commit();
            double fail = sim.GetLaunchFailureChance(shell);
            _launchNote.Begin().Append(fail < 0.05 ? "Fail risk " : "<color=#8E1000><b>Fail risk ").AppendPercent(fail).Append(fail < 0.05 ? "" : "</b></color>")
                .Append(_controller.LaunchPreviewHeld ? "  ·  release to launch" : "  ·  hold to preview  [Space]");
            _launchNote.Commit();

            _cleanLabel.Begin().Append("<b>SWEEP</b> <size=12><color=#9FD8C4>[C]</color></size>\n<size=13>")
             .Append(state.money > 0 ? "<color=#FFD27A>$" : "<color=#FF7A7A>$")
             .AppendNumber(sim.GetSweepCostRate(shell)).Append("/s</color>  -")
             .AppendFixed1(sim.GetSweepRate()).Append("/s</size>\n<size=12><color=#9FD8C4>hold to clean</color></size>");
            _cleanLabel.Commit();

            var a = _autoStatus.Begin();
            if (!sim.Mods.autoLauncherUnlocked) a.Append("locked");
            else if (state.autoLaunchPaused) a.Append("paused");
            else if (sim.AutoLaunchHolding) a.Append("<color=#FFB36B>").Append(cfg.shells[shell].name).Append(" is full:\nlow profit</color>");
            else a.Append("every ").AppendFixed1(sim.Mods.autoLaunchInterval).Append("s\nnext ")
                  .AppendFixed1(System.Math.Max(0, state.autoLaunchTimer)).Append('s');
            _autoStatus.Commit();

            for (int i = 0; i < _familyDv.Length; i++)
            {
                // What the plane adds to the price, and to what the satellite earns.
                double cost = sim.GetFamilyCostFactor(shell, i) - 1, pay = cfg.shells[shell].PlaneIncome(i) - 1;
                var f = _familyDv[i].Begin();
                if (cost >= 0.005) f.Append("<color=#FFB36B>+").AppendPercent(cost).Append("</color> cost");
                if (pay >= 0.005) f.Append(cost >= 0.005 ? "\n" : "").Append("<color=#5CF0AE>+").AppendPercent(pay).Append("</color> pay");
                _familyDv[i].Commit();
                if (_familyNamesFor != shell) _familyName[i].text = "<b>" + cfg.FamilyName(shell, i) + "</b>"; // rare: strings are fine
            }
            _familyNamesFor = shell;

            _followDebug.Refresh(_controller);
            _recovery.Refresh();
            _tracker.Refresh();
            RefreshModDescriptions();
        }

        private static string CategoryName(UpgradeCategory c)
        {
            switch (c)
            {
                case UpgradeCategory.Launch: return "Launch";
                case UpgradeCategory.Satellites: return "Satellites";
                case UpgradeCategory.Tracking: return "Tracking";
                case UpgradeCategory.Cleanup: return "Cleanup";
                default: return c.ToString();
            }
        }
    }
}
