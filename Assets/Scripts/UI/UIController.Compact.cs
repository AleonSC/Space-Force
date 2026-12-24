using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// The interface on phones: the same panels in less room, with nothing smaller than a finger can hit. The top bar has
    /// icons with their names below; shell cards, goal and log share one panel at the left; the right side shows one panel
    /// at a time; and the dock keeps to sweeping and launching, with band, plane and add-ons in a tray above it.
    /// </summary>
    public sealed partial class UIController
    {
        private static bool Compact => ScreenLayout.Compact;

        private const string TrayPref = "Orbital.LoadoutTray";
        private const float TrayRow = 46f, TrayPad = 7f, TrayGap = 6f, TrayHeight = TrayRow * 2 + TrayPad * 2 + TrayGap;
        /// <summary>Between the dock and what stands on it: room for the dock's tab.</summary>
        private const float AboveDock = 26f;

        private ToggleChip _trayToggle;
        private GameObject _tray;
        private CanvasGroup _trayGroup;
        private bool _trayOpen;
        private float _trayShown;
        private Image[] _bandBgs, _bandBorders;
        private BufferedText _speedText;

        private void FillSmallTopBar(RectTransform bar, float height)
        {
            BuildMoney(bar, 14, 236, height, 26);
            VerticalLine(bar, 254);
            _health = new Gauge("Health", bar, 13);
            UIFactory.Place(_health.Root, 263, (height - 42) * 0.5f, 42, 42);
            _healthText = new BufferedText(UIFactory.Display("HealthValue", bar, 16, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft));
            _healthText.Target.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Place(_healthText.Target.rectTransform, 313, 0, 52, height);
            VerticalLine(bar, 368);
            _satsTotal = Total(bar, 378, 88, Icon.Satellite, "Satellites", UIFactory.TextColor, out _);
            _debrisTotal = Total(bar, 468, 74, Icon.Debris, "Debris", UIFactory.TextColor, out _);
            _lostTotal = Total(bar, 544, 62, Icon.Lost, "Lost", UIFactory.TextColor, out _);
            VerticalLine(bar, 612);
            BuildDate(bar, 616, 106, height, 15.5f);

            // Right-hand controls, laid out from the right edge.
            const float h = 42, gap = 4, chipW = 54;
            float right = 6;
            UIFactory.Button("Menu", bar, UIFactory.SegmentColor, () => _menu.Open(), out var menuBg);
            UIFactory.Border(menuBg, UIFactory.StrongLineColor);
            PlaceRight(menuBg.rectTransform, right, 46, h);
            UIFactory.Pin(UIFactory.Glyph("Icon", menuBg.transform, Icon.Menu, UIFactory.TextColor).rectTransform, new Vector2(0.5f, 0.5f), 0, 0, 22, 22);
            right += 46 + gap;

            ToggleChip Chip(string label, Icon icon, Color accent, UnityEngine.Events.UnityAction onClick)
            {
                var chip = new ToggleChip(bar, label, icon, accent, onClick);
                PlaceRight(chip.Root, right, chipW, h);
                right += chipW + gap;
                return chip;
            }
            _cam = Chip("Cam", Icon.Camera, UIFactory.Cyan, () => _controller.LaunchCamOn = !_controller.LaunchCamOn);
            Tip.Attach(_cam.Root.GetComponent<Image>(), Tip.Side.Below, () => "<b>Launch cam</b>\nFollows the newest launch from close by.");
            _orbits = Chip("Orbits", Icon.Orbit, UIFactory.Cyan, () => _controller.ShowOrbits = !_controller.ShowOrbits);
            _recoveryToggle = Chip("Mining", Icon.Asteroid, UIFactory.Gold, ToggleRecovery);
            _moonToggle = Chip("Moon", Icon.Moon, UIFactory.Gold, ToggleMoon);
            _trackerToggle = Chip("Tracker", Icon.Satellite, UIFactory.Cyan, ToggleTracker);

            // Time: pause, and one button that goes through the speeds.
            var seg = UIFactory.Plate("Speed", bar, UIFactory.SegmentColor);
            UIFactory.Border(seg, UIFactory.LineColor);
            PlaceRight(seg.rectTransform, right, 92, h);
            UIFactory.Button("Pause", seg.transform, UIFactory.Clear, ToggleClock, out _pauseBg);
            UIFactory.Place(_pauseBg.rectTransform, 3, 3, 43, h - 6);
            _pauseIcon = UIFactory.Glyph("Icon", _pauseBg.transform, Icon.Pause, UIFactory.TextColor);
            UIFactory.Pin(_pauseIcon.rectTransform, new Vector2(0.5f, 0.5f), 0, 0, 18, 18);
            Tip.Attach(_pauseBg, Tip.Side.Below, PauseTip);
            UIFactory.Button("Next speed", seg.transform, UIFactory.SegmentOnColor, () => _controller.CycleSpeed(1), out var speed);
            UIFactory.Place(speed.rectTransform, 46, 3, 43, h - 6);
            _speedText = new BufferedText(UIFactory.Display("Label", speed.transform, 16, UIFactory.TextColor, TextAlignmentOptions.Center), 16);
            UIFactory.Stretch(_speedText.Target.rectTransform);
            Tip.Attach(speed, Tip.Side.Below, () => "<b>Game speed</b>\nTap for the next one.");
            _speedBgs = System.Array.Empty<Image>();
        }

        /// <summary>Next goal, shell cards and mission log in one panel, as high as the screen. Returns the goal's strip.</summary>
        private RectTransform BuildSmallSide(RectTransform root)
        {
            const float listTop = 50f, logHeight = 78f;
            float inner = LeftWidth - Edge - Pad * 2;
            var panel = UIFactory.Glass("Shells", root).rectTransform;
            panel.anchorMin = Vector2.zero;
            panel.anchorMax = panel.pivot = new Vector2(0, 1);
            panel.sizeDelta = new Vector2(LeftWidth - Edge, -TopBarHeight - Edge * 2);
            panel.anchoredPosition = new Vector2(Edge, -TopBarHeight - Edge);
            var goal = UIFactory.Place(UIFactory.Rect("Goal", panel), Pad, 11, inner, 28);

            // ScrollRect > Viewport (mask) > Content. The cards glow a little beyond their edges.
            const float glow = 8f;
            var viewport = UIFactory.Rect("Viewport", panel);
            UIFactory.Stretch(viewport, Pad - glow, listTop, Pad - glow, logHeight + 12f);
            viewport.gameObject.AddComponent<RectMask2D>();
            viewport.gameObject.AddComponent<Image>().color = UIFactory.Clear; // receives drags over the gaps
            int n = _controller.Config.shells.Length;
            float step = ShellStatsRow.Height + ShellStatsRow.Gap;
            var content = UIFactory.Place(UIFactory.Rect("Content", viewport), 0, 0, inner + glow * 2, 4 + step * n + 38);
            var cards = UIFactory.Place(UIFactory.Rect("Cards", content), glow, 4, inner, step * n);
            _shellRows = new ShellStatsRow[n];
            for (int i = 0; i < n; i++) _shellRows[i] = new ShellStatsRow(cards, i * step, inner, i, _controller);
            var foot = UIFactory.Text("Footnote", content, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.TopLeft, ShellFootnote);
            UIFactory.Place(foot.rectTransform, glow, 4 + step * n + 2, inner, 34);
            var scroll = panel.gameObject.AddComponent<ScrollRect>();
            scroll.viewport = viewport;
            scroll.content = content;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 40;

            var line = UIFactory.Panel("Line", panel, UIFactory.LineColor).rectTransform;
            UIFactory.Pin(line, Vector2.zero, Pad, logHeight + 9f, inner, 1);
            var lines = UIFactory.Pin(UIFactory.Rect("Lines", panel), Vector2.zero, Pad, 7, inner + 6, logHeight - 2f);
            lines.gameObject.AddComponent<RectMask2D>();
            _log = new EventLogView(lines, Sim);
            _shellDrawer = new Drawer("orbit shells", panel, Drawer.Side.Left, Edge, Icon.Orbit, 14, 1, 0.25f);
            return goal;
        }

        private void BuildSmallDock(RectTransform root)
        {
            const float pad = 7, gap = 6, trayW = 58, cleanW = 122, launchW = 208, autoW = 92;
            const float width = pad * 2 + trayW + cleanW + launchW + autoW + gap * 3 + 4;
            float h = DockHeight - pad * 2, x = pad;
            var dock = UIFactory.Glass("Dock", root).rectTransform;
            UIFactory.Pin(dock, new Vector2(0.5f, 0), (LeftWidth - RightWidth) * 0.5f, Edge, width, DockHeight);

            BuildTray(dock, width);
            _trayOpen = PlayerPrefs.GetInt(TrayPref, 0) == 1;
            _trayToggle = new ToggleChip(dock, "Loadout", Icon.List, UIFactory.Cyan, () =>
            {
                _trayOpen = !_trayOpen;
                PlayerPrefs.SetInt(TrayPref, _trayOpen ? 1 : 0);
                GameAudio.Play(Sfx.Click, 0.5f);
            });
            UIFactory.Place(_trayToggle.Root, x, pad, trayW, h);
            Tip.Attach(_trayToggle.Root.GetComponent<Image>(), Tip.Side.Above, () => "<b>Loadout</b>\nBand, orbit plane and add-ons for your launches.");
            x += trayW + gap;
            BuildSweep(dock, x, pad, cleanW, h);
            x += cleanW + gap;
            BuildLaunch(dock, x, pad, launchW, h);
            _payloads = new PayloadPicker(dock, x + launchW, _controller);
            x += launchW + gap + 4;
            BuildAuto(dock, x, pad, autoW, h);
            _dockDrawer = new Drawer("launch dock", dock, Drawer.Side.Bottom, Edge, Icon.Rocket, 0, 92, 0.35f);
        }

        /// <summary>Two rows above the dock: band and orbit plane, then the add-ons.</summary>
        private void BuildTray(RectTransform dock, float width)
        {
            const float gap = 4, split = 13;
            float inner = width - TrayPad * 2;
            var tray = UIFactory.Glass("Loadout", dock).rectTransform;
            UIFactory.Place(tray, 0, -(TrayHeight + AboveDock), width, TrayHeight);
            _tray = tray.gameObject;
            _trayGroup = _tray.AddComponent<CanvasGroup>();

            int bands = _controller.Config.shells.Length, families = _controller.Config.FamilyCount, mods = LaunchMods.Mission.Length + 1;
            float bandW = (inner * 0.42f - gap * (bands - 1)) / bands, x = TrayPad;
            _bandBgs = new Image[bands];
            _bandBorders = new Image[bands];
            for (int i = 0; i < bands; i++)
            {
                int band = i;
                UIFactory.Button("Band " + i, tray, UIFactory.SegmentColor, () => { _controller.SelectShell(band); GameAudio.Play(Sfx.Click, 0.5f); }, out _bandBgs[i]);
                UIFactory.Place(_bandBgs[i].rectTransform, x, TrayPad, bandW, TrayRow);
                x += bandW + gap;
                _bandBorders[i] = UIFactory.Border(_bandBgs[i], UIFactory.LineColor);
                UIFactory.Stretch(UIFactory.Display("Name", _bandBgs[i].transform, 17, UIFactory.TextColor, TextAlignmentOptions.Center,
                    "<b>" + _controller.Config.shells[i].name + "</b>").rectTransform);
            }
            x += split - gap;
            BuildPlanes(tray, x, TrayPad, (TrayPad + inner - x - gap * (families - 1)) / families, TrayRow, gap);
            BuildMods(tray, TrayPad, TrayPad + TrayRow + TrayGap, (inner - gap * (mods - 1)) / mods, TrayRow, gap);
            _tray.SetActive(false);
        }

        /// <summary>
        /// Slides the tray in or out, with the choice of payload on top of it. Returns how much higher than usual that
        /// makes the dock.
        /// </summary>
        private float StackOnDock(float dt)
        {
            _trayShown = Mathf.MoveTowards(_trayShown, _trayOpen ? 1f : 0f, dt * 6f);
            float shown = _trayShown * _trayShown * (3f - 2f * _trayShown), open = _dockDrawer.Open;
            bool on = _trayShown > 0f && open > 0.5f;
            if (_tray.activeSelf != on) _tray.SetActive(on);
            if (on)
            {
                _trayGroup.alpha = shown * Mathf.Clamp01(open * 2f - 1f);
                ((RectTransform)_tray.transform).anchoredPosition = new Vector2(0, TrayHeight + AboveDock - 14f * (1f - shown));
            }
            float tray = shown * open * (TrayHeight + TrayGap);
            _payloads.Lift(AboveDock - PayloadPicker.Gap + tray);
            return tray + _payloads.Shown * (PayloadPicker.Height + TrayGap);
        }

        private void RefreshSmallButtons()
        {
            _trayToggle.Set(_trayOpen);
            int shell = Sim.State.selectedShell;
            for (int i = 0; i < _bandBgs.Length; i++)
            {
                SetColor(_bandBgs[i], i == shell ? UIFactory.SegmentOnColor : UIFactory.SegmentColor);
                SetColor(_bandBorders[i], i == shell ? UIFactory.Cyan : UIFactory.LineColor);
            }
            float speed = _controller.Speed;
            var text = _speedText.Begin().Append("<b>");
            if (speed == (int)speed) text.AppendInt((long)speed);
            else text.AppendFixed1(speed);
            text.Append("x</b>");
            _speedText.Commit();
            SetColor(_speedText.Target, _controller.ClockStopped ? UIFactory.LabelColor : UIFactory.TextColor);
        }
    }
}
