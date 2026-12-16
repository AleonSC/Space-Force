using Orbital.Core;
using Orbital.View;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Makes rising danger felt before it is too late: a red vignette around the orbit view that deepens and pulses
    /// as the worst band nears runaway (see <see cref="ViewColors.DangerLevel"/>), and banners when a band crosses
    /// into "crowded" and "near cascade". Warning levels have hysteresis so a band on a threshold does not nag.
    /// </summary>
    public sealed class DangerOverlay
    {
        private const float CrowdedOn = 0.5f, CascadeOn = 0.85f, Hysteresis = 0.12f;

        private readonly GameController _controller;
        /// <summary>Where warnings go; set once the banner exists (it is built later so it draws above the panels).</summary>
        public Banner Banner;
        private readonly RawImage _vignette;
        private readonly int[] _level;
        private readonly bool[] _runaway;
        private float _shown;

        public DangerOverlay(RectTransform root, GameController controller, float left, float top, float right, float bottom)
        {
            _controller = controller;
            var rt = UIFactory.Rect("DangerVignette", root);
            UIFactory.Stretch(rt, left, top, right, bottom);
            _vignette = rt.gameObject.AddComponent<RawImage>();
            _vignette.texture = WorldSpace.Radial("Vignette", 128, r => Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.55f, 1.35f, r)));
            _vignette.raycastTarget = false;
            _vignette.color = new Color(1f, 0.12f, 0.08f, 0f);

            var sim = controller.Sim;
            _level = new int[sim.ShellCount];
            _runaway = new bool[sim.ShellCount];
            for (int s = 0; s < _level.Length; s++)
            {
                _level[s] = LevelFor(ViewColors.DangerLevel(sim, s), 0);
                _runaway[s] = sim.State.shells[s].runaway;
            }
        }

        private static int LevelFor(float danger, int current)
        {
            float pad = Hysteresis;
            if (danger >= CascadeOn || (current >= 2 && danger >= CascadeOn - pad)) return 2;
            if (danger >= CrowdedOn || (current >= 1 && danger >= CrowdedOn - pad)) return 1;
            return 0;
        }

        public void Update(float dt)
        {
            var sim = _controller.Sim;
            float worst = ViewColors.MaxDangerLevel(sim, out _);

            // Vignette: nothing below 35% danger, then deeper and faster-pulsing towards runaway.
            float target = Mathf.InverseLerp(0.35f, 1f, worst);
            _shown = Mathf.MoveTowards(_shown, target, dt * 0.8f);
            float rate = Mathf.Lerp(4.5f, 11f, _shown);
            float pulse = 0.5f + 0.5f * Mathf.Sin(Time.unscaledTime * rate);
            float alpha = _shown * (0.28f + 0.22f * pulse);
            var c = _vignette.color;
            if (!Mathf.Approximately(c.a, alpha)) _vignette.color = new Color(c.r, c.g, c.b, alpha);

            for (int s = 0; s < _level.Length; s++)
            {
                bool runaway = sim.State.shells[s].runaway;
                if (runaway != _runaway[s])
                {
                    _runaway[s] = runaway;
                    if (runaway) // the alarm itself comes from GameAudio's event feed
                        Banner?.Show("KESSLER CASCADE", sim.Config.shells[s].name + " runaway: debris is breeding debris", UIFactory.Red, null);
                }
                if (runaway) { _level[s] = 2; continue; }
                int next = LevelFor(ViewColors.DangerLevel(sim, s), _level[s]);
                if (next > _level[s])
                {
                    string name = sim.Config.shells[s].name;
                    if (next == 1)
                        Banner?.Show("WARNING", name + " is getting crowded: risk " + Mathf.RoundToInt((float)sim.GetRisk(s) * 100f) + "%",
                            UIFactory.Amber, Sfx.Warning);
                    else
                        Banner?.Show("DANGER", name + " is close to a Kessler cascade", UIFactory.Red, Sfx.Warning);
                }
                _level[s] = next;
            }
        }
    }
}
