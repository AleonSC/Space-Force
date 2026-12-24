using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// What the next launch carries: a satellite, a Hunter Ship or a Sweeper Ship. A small strip on top of the Launch button
    /// that appears with the first ship upgrade.
    /// </summary>
    public sealed class PayloadPicker
    {
        public const float Height = 34f, Gap = 8f;
        private const float Width = 104f;

        private static readonly string[] Names = { "Satellite", "Hunter", "Sweeper" };

        private readonly GameController _controller;
        private readonly RectTransform _rt;
        private readonly GameObject _root;
        private readonly CanvasGroup _group;
        private readonly Image[] _backgrounds = new Image[Payloads.Count], _icons = new Image[Payloads.Count];
        private readonly TextMeshProUGUI[] _names = new TextMeshProUGUI[Payloads.Count];
        private readonly CharBuffer _tip = new CharBuffer(512);

        private SimulationService Sim => _controller.Sim;

        /// <param name="dock">The panel it sits on; <paramref name="right"/> is where its right edge goes, from the dock's left.</param>
        public PayloadPicker(RectTransform dock, float right, GameController controller)
        {
            _controller = controller;
            float width = Payloads.Count * Width + 6;
            var bg = UIFactory.Glass("Payload", dock, UITheme.Cut.Small);
            UIFactory.Border(bg, UIFactory.LineColor);
            _rt = UIFactory.Place(bg.rectTransform, right - width, -(Height + Gap), width, Height);
            _root = bg.gameObject;
            _group = _root.AddComponent<CanvasGroup>();
            for (int i = 0; i < Payloads.Count; i++)
            {
                var payload = (Payload)i;
                UIFactory.Button("Payload " + Names[i], bg.transform, UIFactory.Clear, () => Pick(payload), out _backgrounds[i]);
                UIFactory.Place(_backgrounds[i].rectTransform, 3 + i * Width, 3, Width, Height - 6);
                _icons[i] = UIFactory.Glyph("Icon", _backgrounds[i].transform, IconFor(payload), UIFactory.LabelColor);
                UIFactory.Place(_icons[i].rectTransform, 9, 6, 16, 16);
                _names[i] = UIFactory.Text("Name", _backgrounds[i].transform, 13, UIFactory.TextColor, TextAlignmentOptions.MidlineLeft, "<b>" + Names[i] + "</b>");
                _names[i].textWrappingMode = TextWrappingModes.NoWrap;
                UIFactory.Stretch(_names[i].rectTransform, 31, 0, 0, 0);
                Tip.Attach(_backgrounds[i], Tip.Side.Above, () => PayloadTip(payload));
            }
            _root.SetActive(false);
        }

        /// <summary>How much of it is on screen, 0..1 (the dock slides it away).</summary>
        public float Shown => _root.activeSelf ? _group.alpha : 0f;

        /// <summary>Raises it above its place on the dock, to make room for something in between.</summary>
        public void Lift(float by)
        {
            float y = Height + Gap + by;
            if (Mathf.Abs(_rt.anchoredPosition.y - y) > 0.01f) _rt.anchoredPosition = new Vector2(_rt.anchoredPosition.x, y);
        }

        public static Icon IconFor(Payload payload) =>
            payload == Payload.HunterShip ? Icon.Hunter : payload == Payload.SweeperShip ? Icon.Sweeper : Icon.Satellite;

        private void Pick(Payload payload)
        {
            if (Sim.IsUnlocked(payload)) GameAudio.Play(Sfx.Click, 0.5f);
            else GameAudio.Play(Sfx.Denied, 0.7f);
            _controller.SelectPayload(payload);
        }

        /// <summary>[L]: the next one that is unlocked.</summary>
        public void Cycle()
        {
            int at = (int)Sim.State.selectedPayload;
            for (int i = 1; i < Payloads.Count; i++)
                if (_controller.SelectPayload((Payload)((at + i) % Payloads.Count))) { GameAudio.Play(Sfx.Click, 0.5f); return; }
        }

        /// <summary>Per frame. <paramref name="open"/>: how far the dock is out.</summary>
        public void Update(float open)
        {
            var sim = Sim;
            bool on = sim.IsUnlocked(Payload.HunterShip) || sim.IsUnlocked(Payload.SweeperShip);
            if (_root.activeSelf != on) _root.SetActive(on);
            if (!on) return;
            float alpha = Mathf.Clamp01(open * 2f - 1f);
            if (_group.alpha != alpha) _group.alpha = alpha;
            _group.blocksRaycasts = open > 0.5f;
            for (int i = 0; i < Payloads.Count; i++)
            {
                bool picked = i == (int)sim.State.selectedPayload, unlocked = sim.IsUnlocked((Payload)i);
                Tint(_backgrounds[i], picked ? UIFactory.SegmentOnColor : UIFactory.Clear);
                Tint(_icons[i], picked ? i == 0 ? UIFactory.Cyan : UIFactory.Green : unlocked ? UIFactory.LabelColor : UIFactory.Hex(0x56657E));
                Tint(_names[i], picked ? UIFactory.TextColor : unlocked ? UIFactory.DimTextColor : UIFactory.Hex(0x7F92B0));
            }
        }

        private string PayloadTip(Payload payload)
        {
            var sim = Sim;
            int shell = sim.State.selectedShell;
            var d = _tip.Clear().Append("<b>").Append(Payloads.Name(payload)).Append("</b>  <color=#8AA0C0>[L] next</color>\n");
            if (!sim.IsUnlocked(payload))
                return d.Append("Buy ").Append(payload == Payload.HunterShip ? "Hunter Ships" : "Sweeper Ships").Append(" (Cleanup upgrades) to unlock it").ToString();
            AppendAbout(d, sim, shell, payload).Append("\n$").AppendNumber(sim.GetLaunchCost(shell, payload)).Append(" to ").Append(sim.Config.shells[shell].name);
            if (Payloads.IsShip(payload)) d.Append(". It has <color=#5CF0AE>").AppendInt(sim.GetShipCount(shell, payload)).Append("</color> now");
            return d.ToString();
        }

        /// <summary>What a payload does, and for how long.</summary>
        public static CharBuffer AppendAbout(CharBuffer d, SimulationService sim, int shell, Payload payload)
        {
            int mods = Payloads.Mods(payload, sim.State.launchMods);
            switch (payload)
            {
                case Payload.HunterShip:
                    d.Append(sim.HasLasers ? "Its laser" : "Its gun").Append(" destroys large debris within ").AppendNumber(System.Math.Round(sim.GetHunterRange(shell) * Orbital.Physics.PhysicsConstants.EarthRadiusKm / 100) * 100)
                     .Append(" km. A shot every ").AppendFixed1(sim.GetHunterReload()).Append("s, ").AppendPercent(sim.HitChance).Append(" hit. Threats to satellites first");
                    break;
                case Payload.SweeperShip:
                    d.Append("Collects ").AppendFixed1(sim.GetSweeperRate()).Append(" small debris/s in its band");
                    break;
                default:
                    return d.Append("Earns money");
            }
            return d.Append(".\nEarns nothing, runs for free, lasts ").AppendInt((long)System.Math.Round(sim.GetLifespan(shell, mods, payload) / sim.GetDrain(mods) / 60)).Append(" min");
        }

        private static void Tint(Graphic g, Color c)
        {
            if (g.color != c) g.color = c;
        }
    }
}
