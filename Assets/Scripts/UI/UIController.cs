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
    /// Layout: top bar = money, health, totals and view controls; left = shell cards (also the target picker);
    /// right = tabbed upgrades; centre = orbit view with an event feed and the action dock
    /// (plane, mission add-ons, Clean, Launch, Auto) along its bottom.
    /// </summary>
    public sealed class UIController : MonoBehaviour
    {
        // Keep in step with OrbitCamera's screen fractions.
        public const float TopBarHeight = 72f;
        public const float LeftWidth = 320f;
        public const float RightWidth = 380f;
        public const float DockHeight = 140f;
        public const float DockBottom = 20f;
        private const float Pad = 20f;
        private const float CenterPad = 24f;
        private const float TextRefreshInterval = 0.1f;
        /// <summary>Hold Launch this long to see the trajectory preview (a quick tap just launches).</summary>
        private const float PreviewHoldDelay = 0.15f;

        private static readonly Color Transparent = new Color(0, 0, 0, 0);
        private static readonly Color ModOnColor = UIFactory.Hex(0x1B2A40);
        private static readonly Color ModOffColor = UIFactory.Hex(0x111A28);
        private static readonly Color PlaneOnColor = UIFactory.Hex(0x1B3A55);

        private GameController _controller;
        private SimulationService Sim => _controller.Sim;

        // Top bar
        private BufferedText _money, _healthValue, _totals, _camLabel;
        private Image _healthFill, _camBg, _orbitsBg, _recoveryBg;
        private Outline _camBorder, _orbitsBorder, _recoveryBorder;
        private Image[] _speedBgs;

        // Panels
        private ShellStatsRow[] _shellRows;
        private UpgradeRow[] _upgradeRows;
        private readonly List<UpgradeCategory> _tabs = new List<UpgradeCategory>();
        private Image[] _tabBgs;
        private float _tabInner;
        private bool _cleanupTabShown = true;
        private BufferedText[] _tabLabels;
        private int _tab = -1;
        private ScrollRect _upgradeScroll;
        private EventLogView _log;
        private BufferedText _target, _date;
        private Image _dateBg;

        // Dock
        private BufferedText _launchLabel, _cleanLabel, _autoStatus;
        private Button _launchButton, _cleanButton, _autoButton;
        private HoldButton _launchHold;
        private Image _launchCooldown, _cleanCooldown;
        private HoldButton _cleanHold;
        private BufferedText[] _modDesc;
        private Image[] _familyBgs, _modBgs;
        private Outline[] _familyBorders, _modBorders;
        private BufferedText[] _familyDv;
        private Image _autoTrack;
        private RectTransform _autoKnob;

        private PauseMenu _menu;
        private FollowDebugPanel _followDebug;
        private RecoveryPanel _recovery;
#if ENABLE_LEGACY_INPUT_MANAGER
        private bool _spaceHeld, _spaceCancelled;
        private float _spaceDownTime;
#endif
        private float _textTimer;

        // Feedback: popups, banners, goals, danger cues and the money counter's motion.
        private FloatingText _popups;
        private Banner _banner;
        private MilestoneTracker _milestones;
        private DangerOverlay _danger;
        private RectTransform _moneyRt, _launchRt;
        private Vector2 _launchOffsetMin, _launchOffsetMax;
        private double _moneyShown;
        private float _moneyPunch, _moneyGain, _moneyFlash, _launchShake;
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
            // Danger vignette first: it frames the orbit view, under every panel.
            _danger = new DangerOverlay(root, controller, LeftWidth, TopBarHeight, RightWidth, 0);
            BuildTopBar(root);
            BuildShellPanel(root);
            BuildUpgradePanel(root);
            BuildCenter(root);
            BuildDock(root);
            BuildDate(root);
            _followDebug = new FollowDebugPanel(root, (LeftWidth - RightWidth) * 0.5f);
            // Recovery planner: bottom-right of the orbit view, beside the event feed, above the dock.
            _recovery = new RecoveryPanel(root, controller, RightWidth + CenterPad, DockBottom + DockHeight + 12);
            HoverInfo.Create(root, controller, () => _menu != null && _menu.IsOpen);
            BuildFeedback(root);
            _menu = new PauseMenu(root, controller); // last: drawn above everything
            SelectTab(0);
            LayoutTabs();
            RefreshTexts();
        }

        /// <summary>Anchors to the parent's right edge, vertically centred, <paramref name="right"/> px in.</summary>
        private static RectTransform PlaceRight(RectTransform rt, float right, float w, float h)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(1, 0.5f);
            rt.pivot = new Vector2(1, 0.5f);
            rt.anchoredPosition = new Vector2(-right, 0);
            rt.sizeDelta = new Vector2(w, h);
            return rt;
        }

        private void BuildTopBar(RectTransform root)
        {
            var bar = UIFactory.Panel("TopBar", root, UIFactory.TopBarColor).rectTransform;
            bar.anchorMin = new Vector2(0, 1);
            bar.anchorMax = new Vector2(1, 1);
            bar.pivot = new Vector2(0.5f, 1);
            bar.offsetMin = new Vector2(0, -TopBarHeight);
            bar.offsetMax = Vector2.zero;
            var line = UIFactory.Panel("Line", bar, UIFactory.LineColor).rectTransform;
            line.anchorMin = Vector2.zero;
            line.anchorMax = new Vector2(1, 0);
            line.pivot = new Vector2(0.5f, 0);
            line.sizeDelta = new Vector2(0, 1);

            var brand = UIFactory.Text("Brand", bar, 18, UIFactory.LabelColor, TextAlignmentOptions.MidlineLeft, "<b>ORBITAL</b>");
            brand.characterSpacing = 12;
            UIFactory.Place(brand.rectTransform, 24, 0, 120, TopBarHeight);

            _money = new BufferedText(UIFactory.Text("Money", bar, 34, UIFactory.Gold, TextAlignmentOptions.MidlineLeft));
            _moneyRt = UIFactory.Place(_money.Target.rectTransform, 150, 0, 320, TopBarHeight);
            _moneyRt.pivot = new Vector2(0, 0.5f); // punch scales from the left edge, centred vertically
            _moneyRt.anchoredPosition = new Vector2(150, -TopBarHeight * 0.5f);
            _moneyShown = _controller.State.money;
            _moneyCursor = _controller.Sim.Events.Head;

            var healthLabel = UIFactory.Text("HealthLabel", bar, 13, UIFactory.DimTextColor, TextAlignmentOptions.TopLeft, "Orbital health");
            UIFactory.Place(healthLabel.rectTransform, 490, 18, 120, 18);
            _healthValue = new BufferedText(UIFactory.Text("HealthValue", bar, 13, UIFactory.DimTextColor, TextAlignmentOptions.TopRight));
            UIFactory.Place(_healthValue.Target.rectTransform, 580, 18, 170, 18);
            _healthFill = UIFactory.Bar("HealthBar", bar, UIFactory.LineColor, 0f);
            UIFactory.Place((RectTransform)_healthFill.transform.parent, 490, 42, 260, 6);

            _totals = new BufferedText(UIFactory.Text("Totals", bar, 14, UIFactory.DimTextColor, TextAlignmentOptions.MidlineLeft));
            UIFactory.Place(_totals.Target.rectTransform, 790, 0, 420, TopBarHeight);

            // Right-hand controls, laid out from the right edge.
            float right = 24;
            UIFactory.Button("Menu", bar, Transparent, () => _menu.Open(), out var menuBg);
            UIFactory.Border(menuBg, UIFactory.StrongLineColor);
            PlaceRight(menuBg.rectTransform, right, 44, 44);
            for (int i = 0; i < 3; i++) // hamburger icon
            {
                var stripe = UIFactory.Panel("Stripe", menuBg.transform, UIFactory.TextColor);
                stripe.raycastTarget = false;
                UIFactory.Place(stripe.rectTransform, 13, 14 + i * 7, 18, 2);
            }
            right += 44 + 8;

            UIFactory.Button("LaunchCam", bar, Transparent, () => _controller.LaunchCamOn = !_controller.LaunchCamOn, out _camBg);
            _camBorder = UIFactory.Border(_camBg, UIFactory.StrongLineColor);
            PlaceRight(_camBg.rectTransform, right, 170, 44);
            var ct = UIFactory.Text("Label", _camBg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(ct.rectTransform, 4, 2, 4, 2);
            _camLabel = new BufferedText(ct);
            right += 170 + 8;

            UIFactory.Button("Orbits", bar, Transparent, () => _controller.ShowOrbits = !_controller.ShowOrbits, out _orbitsBg);
            _orbitsBorder = UIFactory.Border(_orbitsBg, UIFactory.StrongLineColor);
            PlaceRight(_orbitsBg.rectTransform, right, 112, 44);
            var ot = UIFactory.Text("Label", _orbitsBg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center,
                "Orbits  <size=12><color=#A9B4C8>[O]</color></size>");
            UIFactory.Stretch(ot.rectTransform, 4, 2, 4, 2);
            right += 112 + 8;

            UIFactory.Button("Recovery", bar, Transparent, () => _controller.RecoveryMode = !_controller.RecoveryMode, out _recoveryBg);
            _recoveryBorder = UIFactory.Border(_recoveryBg, UIFactory.StrongLineColor);
            PlaceRight(_recoveryBg.rectTransform, right, 136, 44);
            var rt = UIFactory.Text("Label", _recoveryBg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center,
                "Recovery  <size=12><color=#A9B4C8>[M]</color></size>");
            UIFactory.Stretch(rt.rectTransform, 4, 2, 4, 2);
            right += 136 + 8;

            // Time scale: a segmented control, one segment per speed ([T] cycles).
            int speeds = GameController.TimeScales.Length;
            const float segW = 50f;
            var seg = UIFactory.Panel("Speed", bar, UIFactory.SegmentColor);
            PlaceRight(seg.rectTransform, right, segW * speeds + 6, 44);
            _speedBgs = new Image[speeds];
            for (int i = 0; i < speeds; i++)
            {
                int scale = GameController.TimeScales[i];
                UIFactory.Button("x" + scale, seg.transform, Transparent, () => _controller.SetTimeScale(scale), out var bg);
                UIFactory.Place(bg.rectTransform, 3 + i * segW, 3, segW, 38);
                var t = UIFactory.Text("Label", bg.transform, 15, UIFactory.TextColor, TextAlignmentOptions.Center, "<b>" + scale + "x</b>");
                UIFactory.Stretch(t.rectTransform, 0, 0, 0, 0);
                _speedBgs[i] = bg;
            }
        }

        /// <summary>A full-height side panel below the top bar.</summary>
        private static RectTransform SidePanel(string name, RectTransform root, bool left, float width)
        {
            var panel = UIFactory.Panel(name, root, UIFactory.PanelColor).rectTransform;
            float x = left ? 0 : 1;
            panel.anchorMin = new Vector2(x, 0);
            panel.anchorMax = new Vector2(x, 1);
            panel.pivot = new Vector2(x, 1);
            panel.offsetMin = new Vector2(left ? 0 : -width, 0);
            panel.offsetMax = new Vector2(left ? width : 0, -TopBarHeight);
            var edge = UIFactory.Panel("Edge", panel, UIFactory.LineColor).rectTransform;
            float ex = left ? 1 : 0;
            edge.anchorMin = new Vector2(ex, 0);
            edge.anchorMax = new Vector2(ex, 1);
            edge.pivot = new Vector2(ex, 0.5f);
            edge.sizeDelta = new Vector2(1, 0);
            return panel;
        }

        private void BuildShellPanel(RectTransform root)
        {
            var panel = SidePanel("ShellPanel", root, true, LeftWidth);
            float inner = LeftWidth - Pad * 2;

            var title = UIFactory.Label("Title", panel, "ORBIT SHELLS");
            title.characterSpacing = 8;
            UIFactory.Place(title.rectTransform, Pad, 20, inner, 18);
            var hint = UIFactory.Text("Hint", panel, 12, UIFactory.LabelColor, TextAlignmentOptions.TopRight, "click to target");
            UIFactory.Place(hint.rectTransform, Pad, 21, inner, 18);

            int n = _controller.Config.shells.Length;
            _shellRows = new ShellStatsRow[n];
            var rowsRoot = UIFactory.Rect("Shells", panel);
            UIFactory.Place(rowsRoot, Pad, 48, inner, ShellStatsRow.Height * n);
            for (int i = 0; i < n; i++)
                _shellRows[i] = new ShellStatsRow(rowsRoot, i * ShellStatsRow.Height, inner, i, _controller);

            var foot = UIFactory.Text("Footnote", panel, 12, UIFactory.LabelColor, TextAlignmentOptions.BottomLeft,
                "<color=#FFD27A>Gold line</color>: crowded, income premium starts. <color=#FF6B6B>Red line</color>: full premium, but most satellites die young.");
            var frt = foot.rectTransform;
            frt.anchorMin = Vector2.zero;
            frt.anchorMax = new Vector2(1, 0);
            frt.pivot = new Vector2(0.5f, 0);
            frt.offsetMin = new Vector2(Pad, Pad);
            frt.offsetMax = new Vector2(-Pad, Pad + 36);
        }

        private void BuildUpgradePanel(RectTransform root)
        {
            var panel = SidePanel("Upgrades", root, false, RightWidth);
            float inner = RightWidth - Pad * 2;

            var title = UIFactory.Label("Title", panel, "UPGRADES");
            title.characterSpacing = 8;
            UIFactory.Place(title.rectTransform, Pad, 20, inner, 18);

            var defs = _controller.Config.upgrades;
            foreach (UpgradeCategory c in System.Enum.GetValues(typeof(UpgradeCategory)))
                for (int i = 0; i < defs.Length; i++)
                    if (defs[i].category == c) { _tabs.Add(c); break; }

            // Category tabs (segmented control).
            var seg = UIFactory.Panel("Tabs", panel, UIFactory.SegmentColor);
            UIFactory.Place(seg.rectTransform, Pad, 46, inner, 44);
            _tabInner = inner;
            _tabBgs = new Image[_tabs.Count];
            _tabLabels = new BufferedText[_tabs.Count];
            float tabW = (inner - 6) / Mathf.Max(1, _tabs.Count);
            for (int i = 0; i < _tabs.Count; i++)
            {
                int tab = i;
                UIFactory.Button("Tab " + _tabs[i], seg.transform, Transparent, () => SelectTab(tab), out var bg);
                UIFactory.Place(bg.rectTransform, 3 + i * tabW, 3, tabW, 38);
                var t = UIFactory.Text("Label", bg.transform, 13, UIFactory.TextColor, TextAlignmentOptions.Center);
                UIFactory.Stretch(t.rectTransform, 2, 0, 2, 0);
                _tabBgs[i] = bg;
                _tabLabels[i] = new BufferedText(t);
            }

            // ScrollRect > Viewport (RectMask2D) > Content (VerticalLayoutGroup + ContentSizeFitter)
            var viewport = UIFactory.Rect("Viewport", panel);
            UIFactory.Stretch(viewport, Pad - 2, 104, Pad - 2, Pad);
            viewport.gameObject.AddComponent<RectMask2D>();
            var hitArea = viewport.gameObject.AddComponent<Image>(); // receives scroll/drag events over gaps
            hitArea.color = Transparent;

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
                _upgradeRows[i] = new UpgradeRow(content, i, defs[i], _controller);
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
                UIFactory.Place(_tabBgs[t].rectTransform, 3 + slot * tabW, 3, tabW, 38);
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
            for (int i = 0; i < _tabBgs.Length; i++) _tabBgs[i].color = i == _tab ? UIFactory.SegmentOnColor : Transparent;
        }

        private void BuildCenter(RectTransform root)
        {
            _target = new BufferedText(UIFactory.Text("Target", root, 13, UIFactory.LabelColor, TextAlignmentOptions.TopLeft));
            var trt = _target.Target.rectTransform;
            trt.anchorMin = trt.anchorMax = trt.pivot = new Vector2(0, 1);
            trt.anchoredPosition = new Vector2(LeftWidth + CenterPad, -(TopBarHeight + 18));
            trt.sizeDelta = new Vector2(360, 20);

            var feed = UIFactory.Panel("EventFeed", root, UIFactory.Hex(0x0B111C, 0.8f));
            UIFactory.Border(feed, UIFactory.LineColor);
            feed.raycastTarget = false;
            var frt = feed.rectTransform;
            frt.anchorMin = frt.anchorMax = frt.pivot = Vector2.zero;
            frt.anchoredPosition = new Vector2(LeftWidth + CenterPad, DockBottom + DockHeight + 12);
            frt.sizeDelta = new Vector2(440, 150);
            feed.gameObject.AddComponent<RectMask2D>(); // oldest lines scroll off the top
            _log = new EventLogView(frt, Sim);
        }

        /// <summary>Calendar strip, top-centre of the orbit view, just under the top bar.</summary>
        private void BuildDate(RectTransform root)
        {
            _dateBg = UIFactory.Panel("Date", root, UIFactory.Hex(0x0B111C, 0.8f));
            _dateBg.raycastTarget = false;
            UIFactory.Border(_dateBg, UIFactory.LineColor);
            var rt = _dateBg.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1);
            rt.pivot = new Vector2(0.5f, 1);
            rt.anchoredPosition = new Vector2((LeftWidth - RightWidth) * 0.5f, -(TopBarHeight + 12));
            rt.sizeDelta = new Vector2(360, 48);
            var t = UIFactory.Text("Label", rt, 20, UIFactory.TextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(t.rectTransform, 4, 2, 4, 2);
            _date = new BufferedText(t);
        }

        private void BuildDock(RectTransform root)
        {
            var dockImg = UIFactory.Panel("Dock", root, UIFactory.Hex(0x0B111C, 0.94f));
            UIFactory.Border(dockImg, UIFactory.StrongLineColor);
            var dock = dockImg.rectTransform;
            dock.anchorMin = Vector2.zero;
            dock.anchorMax = new Vector2(1, 0);
            dock.pivot = new Vector2(0.5f, 0);
            dock.offsetMin = new Vector2(LeftWidth + CenterPad, DockBottom);
            dock.offsetMax = new Vector2(-(RightWidth + CenterPad), DockBottom + DockHeight);

            const float pad = 16, labelH = 18, top = pad + labelH + 4;
            float bodyH = DockHeight - top - pad;

            // --- Orbital plane (inclination family): changes the launch's delta-v cost and which debris it meets.
            const float planeW = 190;
            var pl = UIFactory.Label("PlaneLabel", dock, "ORBIT PLANE  <color=#A9B4C8>[P]</color>", 12);
            UIFactory.Place(pl.rectTransform, pad, pad - 2, planeW, labelH);
            int families = _controller.Config.FamilyCount;
            _familyBgs = new Image[families];
            _familyBorders = new Outline[families];
            _familyDv = new BufferedText[families];
            float famH = (bodyH - 4 * (families - 1)) / families;
            for (int i = 0; i < families; i++)
            {
                int family = i;
                UIFactory.Button("Plane " + i, dock, UIFactory.SegmentColor, () => { _controller.SelectFamily(family); GameAudio.Play(Sfx.Click, 0.5f); }, out var bg);
                UIFactory.Place(bg.rectTransform, pad, top + i * (famH + 4), planeW, famH);
                _familyBorders[i] = UIFactory.Border(bg, Transparent);
                var name = UIFactory.Text("Name", bg.transform, 13, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft,
                    "<b>" + _controller.Config.FamilyName(i) + "</b>");
                UIFactory.Stretch(name.rectTransform, 10, 0, 10, 0);
                var dv = UIFactory.Text("Dv", bg.transform, 11, UIFactory.DimTextColor, TextAlignmentOptions.MidlineRight);
                UIFactory.Stretch(dv.rectTransform, 10, 0, 10, 0);
                _familyBgs[i] = bg;
                _familyDv[i] = new BufferedText(dv);
            }

            var divider = UIFactory.Panel("Divider", dock, UIFactory.StrongLineColor);
            UIFactory.Place(divider.rectTransform, pad + planeW + 16, pad, 1, DockHeight - pad * 2);
            float modsLeft = pad + planeW + 33;

            // --- Right side, laid out from the right edge: Auto, Launch, Clean.
            const float autoW = 96, launchW = 240, cleanW = 140, gap = 12;
            float right = pad;
            BuildAuto(dock, right, autoW);
            right += autoW + gap;

            _launchButton = UIFactory.Button("Launch", dock, UIFactory.Amber, () => TryLaunch(), out var launchBg);
            _launchRt = PlaceDockRight(launchBg.rectTransform, right, launchW, pad);
            _launchOffsetMin = _launchRt.offsetMin;
            _launchOffsetMax = _launchRt.offsetMax;
            _launchHold = launchBg.gameObject.AddComponent<HoldButton>();
            _launchCooldown = UIFactory.CooldownOverlay(launchBg.transform);
            var lt = UIFactory.Text("Label", launchBg.transform, 22, UIFactory.Hex(0x1A0E02), TextAlignmentOptions.Center);
            UIFactory.Stretch(lt.rectTransform, 6, 6, 6, 6);
            _launchLabel = new BufferedText(lt, 512);
            right += launchW + gap;

            // Clean is held to sweep (the click itself does nothing; HoldButton tracks the press).
            _cleanButton = UIFactory.Button("Clean", dock, UIFactory.Hex(0x0F2E2A), () => { }, out var cleanBg);
            _cleanHold = cleanBg.gameObject.AddComponent<HoldButton>();
            UIFactory.Border(cleanBg, UIFactory.Hex(0x2F9E83));
            PlaceDockRight(cleanBg.rectTransform, right, cleanW, pad);
            _cleanCooldown = UIFactory.CooldownOverlay(cleanBg.transform);
            var cl = UIFactory.Text("Label", cleanBg.transform, 20, UIFactory.Hex(0x7FF0C8), TextAlignmentOptions.Center);
            UIFactory.Stretch(cl.rectTransform, 4, 4, 4, 4);
            _cleanLabel = new BufferedText(cl);
            right += cleanW + gap + 4;

            // --- Mission add-ons: toggles in a 3x2 grid between the plane column and Clean, applied to every launch.
            var ml = UIFactory.Label("ModsLabel", dock, "MISSION ADD-ONS", 12);
            UIFactory.Place(ml.rectTransform, modsLeft, pad - 2, 300, labelH);
            var grid = UIFactory.Rect("AddOns", dock);
            UIFactory.Stretch(grid, modsLeft, top, right, pad);
            var cfg = _controller.Config;
            _modBgs = new Image[LaunchMods.Count];
            _modBorders = new Outline[LaunchMods.Count];
            _modDesc = new BufferedText[LaunchMods.Count];
            for (int i = 0; i < LaunchMods.Count; i++)
            {
                var mod = LaunchMods.At(i);
                UIFactory.Button("Mod " + mod, grid, ModOffColor, () => { _controller.Sim.ToggleLaunchMod(mod); GameAudio.Play(Sfx.Click, 0.5f); }, out var bg);
                var rt = bg.rectTransform;
                const int Cols = 3;
                int col = i % Cols, row = i / Cols;
                rt.anchorMin = new Vector2(col / (float)Cols, row == 0 ? 0.5f : 0f);
                rt.anchorMax = new Vector2((col + 1) / (float)Cols, row == 0 ? 1f : 0.5f);
                rt.offsetMin = new Vector2(col == 0 ? 0 : 3, row == 0 ? 4 : 0);
                rt.offsetMax = new Vector2(col == Cols - 1 ? 0 : -3, row == 0 ? 0 : -4);
                _modBorders[i] = UIFactory.Border(bg, UIFactory.StrongLineColor);

                var name = UIFactory.Text("Name", bg.transform, 13, UIFactory.TextColor, TextAlignmentOptions.TopLeft,
                    "<b>" + LaunchMods.Name(mod) + "</b>");
                UIFactory.Stretch(name.rectTransform, 10, 5, 46, 0);
                var cost = UIFactory.Text("Cost", bg.transform, 12, UIFactory.Hex(0xFFB36B), TextAlignmentOptions.TopRight,
                    "+" + Mathf.RoundToInt((float)cfg.LaunchModCost(mod) * 100f) + "%");
                UIFactory.Stretch(cost.rectTransform, 10, 6, 10, 0);
                var desc = UIFactory.Text("Desc", bg.transform, 11, UIFactory.LabelColor, TextAlignmentOptions.BottomLeft);
                UIFactory.Stretch(desc.rectTransform, 10, 0, 10, 5);
                _modDesc[i] = new BufferedText(desc);
                _modBgs[i] = bg;
            }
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
            _autoButton = UIFactory.Button("Auto", dock, Transparent, () => _controller.ToggleAutoLaunch(), out var bg);
            PlaceDockRight(bg.rectTransform, right, w, 16);
            var colors = _autoButton.colors;
            colors.disabledColor = new Color(1, 1, 1, 0.55f);
            _autoButton.colors = colors;

            _autoTrack = UIFactory.Panel("Track", bg.transform, UIFactory.LineColor);
            _autoTrack.raycastTarget = false;
            var trt = _autoTrack.rectTransform;
            trt.anchorMin = trt.anchorMax = trt.pivot = new Vector2(0.5f, 1);
            trt.anchoredPosition = new Vector2(0, -14);
            trt.sizeDelta = new Vector2(48, 24);
            var knob = UIFactory.Panel("Knob", trt, UIFactory.Hex(0x5A6A82));
            knob.raycastTarget = false;
            _autoKnob = knob.rectTransform;
            _autoKnob.anchorMin = _autoKnob.anchorMax = _autoKnob.pivot = new Vector2(0, 0.5f);
            _autoKnob.sizeDelta = new Vector2(18, 18);
            _autoKnob.anchoredPosition = new Vector2(3, 0);

            var label = UIFactory.Text("Label", bg.transform, 12, UIFactory.DimTextColor, TextAlignmentOptions.Top,
                "Auto  <color=#8FA0B8>[A]</color>");
            UIFactory.Place(label.rectTransform, 0, 46, w, 18);
            _autoStatus = new BufferedText(UIFactory.Text("Status", bg.transform, 11, UIFactory.LabelColor, TextAlignmentOptions.Top));
            UIFactory.Place(_autoStatus.Target.rectTransform, 0, 66, w, 30);
        }

        /// <summary>
        /// Live effect of each add-on on the selected band, as "without -> with": risk for the Shield, debris per
        /// launch for the stage options. Cheap enough for the text refresh (no allocations).
        /// </summary>
        private void RefreshModDescriptions()
        {
            var sim = Sim;
            int shell = sim.State.selectedShell, mods = sim.State.launchMods;
            for (int i = 0; i < _modDesc.Length; i++)
            {
                var mod = LaunchMods.At(i);
                int off = mods & ~(int)mod, on = mods | (int)mod;
                var d = _modDesc[i].Begin();
                switch (mod)
                {
                    case LaunchMod.Shield:
                        d.Append("risk ").AppendPercent(sim.GetNewSatelliteRisk(shell, off)).Append(" \u2192 <color=#7FF0C8>")
                         .AppendPercent(sim.GetNewSatelliteRisk(shell, on)).Append("</color>");
                        break;
                    case LaunchMod.ReusableBooster:
                    case LaunchMod.StageDisposal:
                        d.Append("debris ").AppendFixed1(sim.GetLaunchDebris(shell, off)).Append(" \u2192 <color=#7FF0C8>")
                         .AppendFixed1(sim.GetLaunchDebris(shell, on)).Append("</color> /launch");
                        break;
                    case LaunchMod.DeorbitKit:
                        d.Append(shell == 0 ? "dead bus burns up" : "no dead bus left forever");
                        break;
                    case LaunchMod.Rideshare:
                        // Cost per satellite without -> with, and the catch.
                        d.Append("$").AppendNumber(sim.GetLaunchCost(shell, sim.State.selectedFamily, off) / sim.SatellitesPerLaunch(off))
                         .Append(" \u2192 <color=#7FF0C8>$").AppendNumber(sim.GetLaunchCost(shell, sim.State.selectedFamily, on) / sim.SatellitesPerLaunch(on))
                         .Append("</color>/sat, life x").AppendFixed1(sim.Config.rideshareLifespan);
                        break;
                }
                _modDesc[i].Commit();
            }
        }

        // ------------------------------------------------------------------ update

        private void Update()
        {
            HandleKeyboard();
            UpdateSweep();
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
            UpdateFeedback(dt);
            if (!_menu.IsOpen) _recovery.Update(dt);
            RefreshButtons();
        }

        // ------------------------------------------------------------------ feedback

        private void BuildFeedback(RectTransform root)
        {
            float centerX = (LeftWidth - RightWidth) * 0.5f; // the date strip's centre line
            _popups = new FloatingText(root, _controller);
            _popups.MoneyAnchor = () => (Vector2)_moneyRt.position + new Vector2(90f, -40f) * root.lossyScale.x; // canvas units -> pixels
            var clean = (RectTransform)_cleanButton.transform;
            _popups.SweepAnchor = () => (Vector2)clean.TransformPoint(new Vector3(clean.rect.center.x, clean.rect.yMax + 12f, 0f));
            _banner = new Banner(root, centerX, TopBarHeight + 110);
            _milestones = new MilestoneTracker(root, _controller, _banner, centerX, TopBarHeight + 66);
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
                    case SimEventType.Launch:
                    case SimEventType.RecoveryLaunch:
                    case SimEventType.UpgradeBought:
                        _moneyFlash = Mathf.Max(_moneyFlash, 0.45f);
                        break;
                }
            }

            double money = sim.State.money;
            double diff = money - _moneyShown;
            // Roll quickly; snap when the gap is below what the display can show.
            if (System.Math.Abs(diff) <= System.Math.Max(0.05, System.Math.Abs(money) * 1e-4)) _moneyShown = money;
            else _moneyShown += diff * (1f - Mathf.Exp(-dt * 9f));

            _money.Begin().Append("<b>$").AppendNumber(_moneyShown).Append("</b>  <size=17><color=#5BE0A0>+$")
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
            bool held = _cleanHold.HeldFor > 0;
#if ENABLE_LEGACY_INPUT_MANAGER
            held |= Input.GetKey(KeyCode.C);
#endif
            _controller.SetSweeping(held && !_menu.IsOpen);
        }

        private void HandleKeyboard()
        {
            if (_menu.IsOpen) _menu.Update();
#if ENABLE_LEGACY_INPUT_MANAGER
            // Esc: cancel a held launch, else leave the launch cam, else open/close the pause menu.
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
                if (!_spaceCancelled) TryLaunch();
            }
            if (Input.GetKeyDown(KeyCode.P)) { _controller.CycleFamily(); GameAudio.Play(Sfx.Click, 0.5f); }
            if (Input.GetKeyDown(KeyCode.A)) _controller.ToggleAutoLaunch();
            if (Input.GetKeyDown(KeyCode.T)) _controller.CycleTimeScale();
            if (Input.GetKeyDown(KeyCode.O)) _controller.ShowOrbits = !_controller.ShowOrbits;
            if (Input.GetKeyDown(KeyCode.F)) _controller.LaunchCamOn = !_controller.LaunchCamOn;
            if (Input.GetKeyDown(KeyCode.M)) _controller.RecoveryMode = !_controller.RecoveryMode;
            for (int i = 0; i < _controller.Config.shells.Length && i < 9; i++)
                if (Input.GetKeyDown(KeyCode.Alpha1 + i)) _controller.SelectShell(i);
#endif
        }

        private static void SetColor(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }

        private static void SetBorder(Outline o, Color c)
        {
            if (o.effectColor != c) o.effectColor = c;
        }

        /// <summary>Per-frame: cooldown fills, toggle styles and interactable flags (cheap, no allocations).</summary>
        private void RefreshButtons()
        {
            var sim = Sim;
            var state = sim.State;
            int shell = state.selectedShell;

            double launchDuration = sim.GetLaunchCooldownDuration();
            _launchCooldown.fillAmount = launchDuration > 0 ? (float)(state.launchCooldown / launchDuration) : 0;
            SetInteractable(_launchButton, sim.CanLaunch(shell));

            // While sweeping, the fill shows progress to the next tracked object pushed down.
            _cleanCooldown.fillAmount = state.sweeping && sim.CanSweep(shell) ? (float)state.sweepProgress : 0f;
            SetInteractable(_cleanButton, sim.CanSweep(shell));
            if (_cleanupTabShown != state.cleanupRevealed) LayoutTabs();

            for (int i = 0; i < _modBgs.Length; i++)
            {
                bool on = sim.HasLaunchMod(LaunchMods.At(i));
                SetColor(_modBgs[i], on ? ModOnColor : ModOffColor);
                SetBorder(_modBorders[i], on ? UIFactory.Cyan : UIFactory.StrongLineColor);
            }

            for (int i = 0; i < _familyBgs.Length; i++)
            {
                bool on = i == state.selectedFamily;
                SetColor(_familyBgs[i], on ? PlaneOnColor : UIFactory.SegmentColor);
                SetBorder(_familyBorders[i], on ? UIFactory.Cyan : Transparent);
            }

            bool autoUnlocked = sim.Mods.autoLauncherUnlocked;
            bool autoOn = autoUnlocked && !state.autoLaunchPaused;
            SetInteractable(_autoButton, autoUnlocked);
            SetColor(_autoTrack, autoOn ? UIFactory.Green : UIFactory.LineColor);
            var knobPos = new Vector2(autoOn ? 27 : 3, 0);
            if (_autoKnob.anchoredPosition != knobPos) _autoKnob.anchoredPosition = knobPos;

            for (int i = 0; i < _speedBgs.Length; i++)
                SetColor(_speedBgs[i], GameController.TimeScales[i] == _controller.TimeScale ? UIFactory.SegmentOnColor : Transparent);

            SetColor(_orbitsBg, _controller.ShowOrbits ? UIFactory.SegmentOnColor : Transparent);
            SetBorder(_orbitsBorder, _controller.ShowOrbits ? UIFactory.Cyan : UIFactory.StrongLineColor);
            SetColor(_camBg, _controller.LaunchCamOn ? UIFactory.SegmentOnColor : Transparent);
            SetBorder(_camBorder, _controller.LaunchCamOn ? UIFactory.Cyan : UIFactory.StrongLineColor);
            SetColor(_recoveryBg, _controller.RecoveryMode ? UIFactory.SegmentOnColor : Transparent);
            SetBorder(_recoveryBorder, _controller.RecoveryMode ? UIFactory.Gold : UIFactory.StrongLineColor);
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
            d.Append(controlLost ? "<color=#FF6B6B><b>" : "<b>");
            GameCalendar.Append(d, GameCalendar.Now(state, cfg.calendarDaysPerSecond));
            d.Append("</b>");
            if (controlLost) d.Append("\n<size=12>KESSLER CASCADE: CONTROL LOST</size></color>");
            _date.Commit();
            Color dateBg = UIFactory.Hex(0x0B111C, 0.8f);
            _dateBg.color = controlLost ? Color.Lerp(dateBg, new Color(0.45f, 0.08f, 0.08f, 0.95f), 0.5f + 0.5f * Mathf.Sin(time * 3f)) : dateBg;

            // --- top bar

            double mult = sim.SustainabilityMultiplier;
            string healthHex = mult >= 0.9 ? "#5BE0A0" : mult >= 0.6 ? "#FFD27A" : "#FF6B6B";
            Color healthColor = mult >= 0.9 ? UIFactory.Green : mult >= 0.6 ? UIFactory.Gold : UIFactory.Red;
            _healthValue.Begin().Append("<color=").Append(healthHex).Append(">").AppendPercent(mult).Append("</color>  x")
                .AppendFixed1(mult).Append(" income");
            _healthValue.Commit();
            _healthFill.fillAmount = Mathf.Clamp01((float)mult);
            SetColor(_healthFill, healthColor);

            int sats = 0, tracked = 0, lost = 0;
            double salvage = 0;
            for (int i = 0; i < sim.ShellCount; i++)
            {
                sats += sim.GetSatelliteCount(i);
                tracked += sim.GetTrackedDebris(i);
                lost += state.shells[i].satellitesLost;
                salvage += state.shells[i].salvageEarned;
            }
            var tot = _totals.Begin().Append("Satellites <b><color=#E6ECF5>").AppendInt(sats).Append("</color></b>     Tracked debris <b><color=#E6ECF5>")
                .AppendInt(tracked).Append("</color></b>     Lost <b><color=#E6ECF5>").AppendInt(lost).Append("</color></b>");
            if (salvage > 0) tot.Append("     Salvage <b><color=#FFD27A>$").AppendNumber(salvage).Append("</color></b>");
            _totals.Commit();

            var cam = _camLabel.Begin();
            cam.Append(_controller.LaunchCamOn ? "Launch cam <color=#4CC9F0>ON</color>  <size=12><color=#A9B4C8>[F]</color></size>"
                                               : "Launch cam  <size=12><color=#A9B4C8>[F]</color></size>");
            _camLabel.Commit();

            // --- panels
            for (int i = 0; i < _shellRows.Length; i++) _shellRows[i].Refresh(sim, time);
            for (int i = 0; i < _upgradeRows.Length; i++) _upgradeRows[i].Refresh(sim);

            for (int t = 0; t < _tabs.Count; t++)
            {
                int affordable = 0;
                for (int i = 0; i < _upgradeRows.Length; i++)
                    if (_upgradeRows[i].Category == _tabs[t] && _upgradeRows[i].Affordable) affordable++;
                var tl = _tabLabels[t].Begin();
                tl.Append(t == _tab ? "<b>" : "<color=#A9B4C8><b>").Append(CategoryName(_tabs[t])).Append(t == _tab ? "</b>" : "</b></color>");
                if (affordable > 0) tl.Append(" <size=12><color=#FFD27A>").AppendInt(affordable).Append("</color></size>");
                _tabLabels[t].Commit();
            }

            _target.Begin().Append("TARGET  <b><color=#4CC9F0>").Append(cfg.shells[shell].name).Append("</color></b>   ")
                .Append(cfg.FamilyName(state.selectedFamily)).Append("  ·  ")
                .AppendFixed1(sim.GetLaunchDeltaV(shell, state.selectedFamily) * sim.Physics.kmPerSecondPerUnit).Append(" km/s");
            _target.Commit();

            // --- dock
            var l = _launchLabel.Begin();
            l.Append("<b>LAUNCH to ").Append(cfg.shells[shell].name).Append("</b>\n<size=15><b>");
            l.Append(state.money >= sim.GetLaunchCost(shell) ? "$" : "<color=#7A1400>$").AppendNumber(sim.GetLaunchCost(shell));
            if (state.money < sim.GetLaunchCost(shell)) l.Append("</color>");
            l.Append("  ·  +").AppendFixed1(sim.GetLaunchDebris(shell)).Append(" debris</b></size>\n<size=12>");
            double fail = sim.GetLaunchFailureChance(shell);
            l.Append(fail < 0.05 ? "Fail risk " : "<color=#7A1400><b>Fail risk ").AppendPercent(fail).Append(fail < 0.05 ? "" : "</b></color>");
            l.Append(_controller.LaunchPreviewHeld ? "  ·  release to launch" : "  ·  hold to preview  [Space]").Append("</size>");
            _launchLabel.Commit();

            var c = _cleanLabel.Begin();
            c.Append("<b>SWEEP</b>  <size=12><color=#A9B4C8>hold [C]</color></size>\n<size=13>")
             .Append(state.money > 0 ? "<color=#FFD27A>$" : "<color=#FF6B6B>$")
             .AppendNumber(sim.GetSweepCostRate(shell)).Append("/s</color>  <color=#A9B4C8>-")
             .AppendFixed1(sim.GetSweepRate()).Append("/s</color></size>");
            _cleanLabel.Commit();

            var a = _autoStatus.Begin();
            if (!sim.Mods.autoLauncherUnlocked) a.Append("locked");
            else if (state.autoLaunchPaused) a.Append("paused");
            else a.Append("every ").AppendFixed1(sim.Mods.autoLaunchInterval).Append("s\nnext ")
                  .AppendFixed1(System.Math.Max(0, state.autoLaunchTimer)).Append('s');
            _autoStatus.Commit();

            for (int i = 0; i < _familyDv.Length; i++)
            {
                _familyDv[i].Begin().AppendFixed1(sim.GetLaunchDeltaV(shell, i) * sim.Physics.kmPerSecondPerUnit).Append(" km/s  x")
                    .AppendFixed1(sim.GetFamilyCostFactor(shell, i));
                _familyDv[i].Commit();
            }

            _followDebug.Refresh(_controller);
            _recovery.Refresh();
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
