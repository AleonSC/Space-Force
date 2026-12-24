using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// The sweep window: a small picture in the picture that opens while a band is being swept, and shows the guns at work
    /// from close by (see <see cref="SweepCam"/>). Around the target: what it is, how high and how fast it flies, and
    /// the round on its way to it. Below: pieces cleared since the window opened, rate, share of the rounds that hit, price,
    /// and the way to the next shot at a large object. It closes shortly after the sweep ends, and takes no clicks.
    /// </summary>
    public sealed class SweepWindow
    {
        private const float Pad = 8f, HeaderHeight = 32f;
        private static float Width => ScreenLayout.Compact ? 300f : 372f;
        private static float PictureWidth => Width - Pad * 2;
        private static float PictureHeight => ScreenLayout.Compact ? 118f : 200f;
        /// <summary>Phones go without the line about the next large object: the Sweep button shows it too.</summary>
        private static float FooterHeight => ScreenLayout.Compact ? 38f : 66f;
        private static float Height => HeaderHeight + PictureHeight + FooterHeight;
        /// <summary>Seconds it stays after the sweep, so that the last hit can be seen to the end.</summary>
        private const float Linger = 1.1f;
        private const float OpenSpeed = 7f, RefreshInterval = 0.1f;

        private readonly GameController _controller;
        private readonly SweepCam _cam;
        private readonly RectTransform _rt, _bracket;
        private readonly CanvasGroup _group;
        private readonly RawImage _picture;
        private readonly Image _border, _glow, _light, _bracketImage, _statusBg, _icon;
        private readonly TextMeshProUGUI _title;
        private readonly BufferedText _band, _status, _target, _orbit, _cleared, _rate, _cost, _next;
        private readonly Meter _round, _nextBar;
        private long _cursor;
        private double _removed;
        private float _open, _linger, _refresh, _time;
        private Color _accent = UIFactory.Amber;

        private SimulationService Sim => _controller.Sim;

        public SweepWindow(RectTransform root, GameController controller, SweepCam cam)
        {
            _controller = controller;
            _cam = cam;
            var glass = UIFactory.Glass("SweepWindow", root, UITheme.Cut.Large, false);
            _rt = UIFactory.Pin(glass.rectTransform, Vector2.one, 0, 0, Width, Height);
            _group = glass.gameObject.AddComponent<CanvasGroup>();
            _group.blocksRaycasts = false;
            _group.interactable = false;
            _glow = UIFactory.Glow(glass, UIFactory.Alpha(UIFactory.Amber, 0.35f), UITheme.Cut.Large);
            _border = UIFactory.Border(glass, UIFactory.Alpha(UIFactory.Amber, 0.7f), UITheme.Cut.Large);

            _icon = UIFactory.Glyph("Icon", _rt, Icon.Gun, UIFactory.Amber);
            UIFactory.Place(_icon.rectTransform, 16, 7, 18, 18);
            _title = UIFactory.Label("Title", _rt, "SWEEP GUNS", 13);
            _title.color = UIFactory.TextColor;
            UIFactory.Place(_title.rectTransform, 40, 8, 170, 18);
            _light = UIFactory.Panel("Live", _rt, UIFactory.Amber, UITheme.Dot);
            UIFactory.Place(_light.rectTransform, 170, 7, 18, 18);
            _band = Text(UIFactory.Display("Band", _rt, 14, UIFactory.Cyan, TextAlignmentOptions.TopRight), Width - 16 - 120, 7, 120, 18, 32);

            // The picture, and what is written on it.
            var frame = UIFactory.Panel("Frame", _rt, UIFactory.StrongLineColor).rectTransform;
            UIFactory.Place(frame, Pad - 1, HeaderHeight - 1, PictureWidth + 2, PictureHeight + 2);
            _picture = UIFactory.Rect("Picture", _rt).gameObject.AddComponent<RawImage>();
            _picture.raycastTarget = false;
            _picture.color = Color.black;
            var view = UIFactory.Place(_picture.rectTransform, Pad, HeaderHeight, PictureWidth, PictureHeight);
            view.gameObject.AddComponent<RectMask2D>();

            _bracketImage = UIFactory.Panel("Bracket", view, UIFactory.Cyan, UITheme.Bracket);
            _bracket = _bracketImage.rectTransform;
            _bracket.anchorMin = _bracket.anchorMax = Vector2.zero;
            _bracket.pivot = new Vector2(0.5f, 0.5f);

            _statusBg = UIFactory.Panel("StatusChip", view, UIFactory.Hex(0x050A14, 0.72f), UITheme.Pill);
            UIFactory.Place(_statusBg.rectTransform, 8, 8, 112, 20);
            _status = new BufferedText(UIFactory.Display("Status", _statusBg.transform, 11.5f, UIFactory.Cyan, TextAlignmentOptions.Center), 48);
            _status.Target.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(_status.Target.rectTransform);

            var shade = UIFactory.Panel("Shade", view, UIFactory.Hex(0x03060D, 0.62f)).rectTransform;
            UIFactory.Place(shade, 0, PictureHeight - 26, PictureWidth, 26);
            _target = Text(UIFactory.Display("Target", view, 13.5f, Color.white, TextAlignmentOptions.MidlineLeft), 9, PictureHeight - 25, 180, 20, 48);
            _orbit = Text(UIFactory.Text("Orbit", view, 12.5f, UIFactory.DimTextColor, TextAlignmentOptions.MidlineRight), PictureWidth - 9 - 190, PictureHeight - 25, 190, 20, 64);
            _round = new Meter("Round", view, UIFactory.Amber);
            UIFactory.Place(_round.Track, 0, PictureHeight - 4, PictureWidth, 4);

            // Below the picture.
            bool small = ScreenLayout.Compact;
            float row = HeaderHeight + PictureHeight + 7f;
            _cleared = Text(UIFactory.Display("Cleared", _rt, 17, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft), 16, row, small ? 100 : 128, 24, 64);
            _rate = Text(UIFactory.Text("Rate", _rt, 14, UIFactory.Green, TextAlignmentOptions.Midline), small ? 104 : 144, row, small ? 104 : 122, 24, 64);
            _cost = Text(UIFactory.Text("Cost", _rt, 14, UIFactory.Gold, TextAlignmentOptions.MidlineRight), Width - 16 - 88, row, 88, 24, 48);
            _next = Text(UIFactory.Text("Next", _rt, 12.5f, UIFactory.LabelColor, TextAlignmentOptions.MidlineLeft), 16, row + 28, 172, 18, 64);
            _nextBar = new Meter("NextBar", _rt, UIFactory.Cyan);
            UIFactory.Place(_nextBar.Track, 192, row + 34, Width - 192 - 16, 6);
            _next.Target.gameObject.SetActive(!small);
            _nextBar.Track.gameObject.SetActive(!small);
            glass.gameObject.SetActive(false);
        }

        private static BufferedText Text(TextMeshProUGUI t, float x, float y, float w, float h, int capacity)
        {
            t.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Place(t.rectTransform, x, y, w, h);
            return new BufferedText(t, capacity);
        }

        /// <summary>Distance of its top right corner from that of the screen.</summary>
        public void MoveTo(float right, float top) => _rt.anchoredPosition = new Vector2(-right, -top);

        public void Update(float dt)
        {
            var state = Sim.State;
            int shell = state.selectedShell;
            // It opens when there is something to shoot at, and then stays for as long as the key is held.
            if (state.sweeping && (_linger > 0f || Sim.CanSweep(shell))) _linger = Linger;
            else _linger -= dt;
            bool show = _linger > 0f;
            if (show && !_rt.gameObject.activeSelf) Open();
            if (!_rt.gameObject.activeSelf) return;

            _open = Mathf.MoveTowards(_open, show ? 1f : 0f, dt * OpenSpeed);
            if (_open <= 0f && !show)
            {
                _cam.Watch(false);
                _rt.gameObject.SetActive(false);
                return;
            }
            // Switches on like an old screen: a bright line first, then the picture.
            float wide = Mathf.Clamp01(_open * 2f), high = Mathf.Clamp01(_open * 2f - 0.7f);
            _rt.localScale = new Vector3(1f - (1f - wide) * (1f - wide), Mathf.Max(0.02f, 1f - (1f - high) * (1f - high)), 1f);
            _group.alpha = Mathf.Clamp01(_open * 3f);

            _time += dt;
            for (_cursor = Sim.Events.ClampCursor(_cursor); _cursor < Sim.Events.Head; _cursor++)
            {
                ref readonly var e = ref Sim.Events.Get(_cursor);
                if (e.type == SimEventType.ManualClean) _removed += e.value;
            }
            Resize();
            Mark();
            _refresh -= dt;
            if (_refresh > 0f) return;
            _refresh = RefreshInterval;
            Write(shell);
        }

        private void Open()
        {
            _rt.gameObject.SetActive(true);
            Arm();
            _cursor = Sim.Events.Head;
            _removed = 0;
            _open = _refresh = 0f;
            Resize();
            _cam.Watch(true);
        }

        /// <summary>Amber for guns, red for lasers.</summary>
        private void Arm()
        {
            bool lasers = Sim.HasLasers;
            _accent = lasers ? UIFactory.Red : UIFactory.Amber;
            _icon.sprite = UIIcons.Get(lasers ? Icon.Laser : Icon.Gun);
            _icon.color = _accent;
            _title.text = lasers ? "SWEEP LASERS" : "SWEEP GUNS";
            _glow.color = UIFactory.Alpha(_accent, 0.35f);
            _border.color = UIFactory.Alpha(_accent, 0.7f);
        }

        /// <summary>The picture has as many pixels as it covers on the screen.</summary>
        private void Resize()
        {
            float scale = _rt.parent.lossyScale.x;
            _cam.SetSize(Mathf.Clamp(Mathf.RoundToInt(PictureWidth * scale), 64, 2048), Mathf.Clamp(Mathf.RoundToInt(PictureHeight * scale), 36, 1152));
            if (_picture.texture != _cam.Picture) _picture.texture = _cam.Picture;
        }

        /// <summary>The crosshairs, and the flicker when the camera cuts to the next target.</summary>
        private void Mark()
        {
            bool on = _cam.HasTarget;
            float cut = Mathf.Clamp01(_cam.SinceCut / 0.16f);
            float bright = on ? Mathf.Lerp(0.25f, 1f, cut) : 0f;
            _picture.color = new Color(bright, bright, bright, 1f);
            _light.color = UIFactory.Alpha(_accent, Sim.State.sweeping ? 0.55f + 0.45f * Mathf.Sin(_time * 7f) : 0.25f);
            var color = StageColor();
            _round.Set(_cam.State == SweepCam.Stage.Searching || _cam.State == SweepCam.Stage.Aiming ? 0f : _cam.Progress);
            _round.Color = color;

            bool marked = on && (_cam.State == SweepCam.Stage.Aiming || _cam.State == SweepCam.Stage.Firing);
            if (_bracketImage.enabled != marked) _bracketImage.enabled = marked;
            if (!marked) return;
            float lockOn = 1f + 1.4f * Mathf.Exp(-_cam.SinceCut * 8f); // closes in on it
            float size = _cam.TargetSize * 2f * PictureHeight * lockOn;
            _bracket.anchoredPosition = new Vector2(_cam.TargetAt.x * PictureWidth, _cam.TargetAt.y * PictureHeight);
            _bracket.sizeDelta = new Vector2(size, size);
            _bracketImage.color = UIFactory.Alpha(color, 0.85f);
        }

        private Color StageColor()
        {
            switch (_cam.State)
            {
                case SweepCam.Stage.Firing: return _accent;
                case SweepCam.Stage.Missed: return UIFactory.Red;
                case SweepCam.Stage.Destroyed: return UIFactory.Green;
                default: return UIFactory.Cyan;
            }
        }

        private void Write(int shell)
        {
            var sim = Sim;
            bool working = sim.CanSweep(shell);
            _band.Begin().Append(sim.Config.shells[shell].name);
            _band.Commit();

            string status;
            Color color = StageColor();
            if (sim.GetDebris(shell) < 1) { status = "BAND CLEAR"; color = UIFactory.Green; }
            else if (!working) { status = "OUT OF MONEY"; color = UIFactory.Amber; }
            else
                switch (_cam.State)
                {
                    case SweepCam.Stage.Firing: status = "FIRING"; break;
                    case SweepCam.Stage.Destroyed: status = "DESTROYED"; break;
                    case SweepCam.Stage.Missed: status = "MISSED"; break;
                    case SweepCam.Stage.Aiming: status = "TAKING AIM"; break;
                    default: status = "SEARCHING"; break;
                }
            _status.Begin().Append(status);
            _status.Commit();
            if (_status.Target.color != color) _status.Target.color = color;

            _target.Begin().Append(_cam.TargetName);
            _target.Commit();
            var text = _orbit.Begin();
            if (_cam.HasTarget) text.AppendInt((long)System.Math.Round(_cam.AltitudeKm)).Append(" km up, ").AppendFixed1(_cam.Speed).Append(" km/s");
            _orbit.Commit();

            _cleared.Begin().AppendInt((long)System.Math.Round(_removed)).Append(" <size=13><color=#8AA0C0>cleared</color></size>");
            _cleared.Commit();
            _rate.Begin().AppendFixed1(working ? sim.GetSweepRate() : 0).Append("/s  <color=#8AA0C0>").AppendPercent(sim.HitChance).Append(" hit</color>");
            _rate.Commit();
            if (sim.HasLasers) _cost.Begin().Append("Free");
            else _cost.Begin().Append("-$").AppendNumber(working ? sim.GetSweepCostRate(shell) : 0).Append("/s");
            _cost.Commit();
            int large = sim.GetLargeDebris(shell);
            _next.Begin().Append(large > 0 ? "Next shot at large debris" : "No large debris left");
            _next.Commit();
            _nextBar.Set(large > 0 ? (float)sim.State.sweepProgress : 0f);
        }
    }
}
