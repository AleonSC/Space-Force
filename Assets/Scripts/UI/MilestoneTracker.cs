using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace Orbital.UI
{
    /// <summary>
    /// Celebrates <see cref="Milestones"/> with a banner and fanfare, and keeps a "next goal" strip with a progress bar
    /// under the date so there is always a near target. Milestones already met when the game loads (older saves,
    /// offline progress) are marked quietly.
    /// </summary>
    public sealed class MilestoneTracker
    {
        private const float CheckInterval = 0.25f;

        private readonly GameController _controller;
        private readonly Banner _banner;
        private readonly BufferedText _goal;
        private readonly Image _fill;
        private readonly RectTransform _strip;
        private float _timer, _punch;

        public MilestoneTracker(RectTransform root, GameController controller, Banner banner, float centerX, float top)
        {
            _controller = controller;
            _banner = banner;

            var bg = UIFactory.Panel("NextGoal", root, UIFactory.Hex(0x0B111C, 0.8f));
            bg.raycastTarget = false;
            UIFactory.Border(bg, UIFactory.LineColor);
            _strip = bg.rectTransform;
            _strip.anchorMin = _strip.anchorMax = new Vector2(0.5f, 1);
            _strip.pivot = new Vector2(0.5f, 1);
            _strip.anchoredPosition = new Vector2(centerX, -top);
            _strip.sizeDelta = new Vector2(360, 34);

            var t = UIFactory.Text("Goal", _strip, 13, UIFactory.DimTextColor, TextAlignmentOptions.Center);
            UIFactory.Stretch(t.rectTransform, 8, 2, 8, 8);
            _goal = new BufferedText(t);
            _fill = UIFactory.Bar("Progress", _strip, UIFactory.LineColor, 0f);
            var bar = (RectTransform)_fill.transform.parent;
            bar.GetComponent<Image>().raycastTarget = false;
            _fill.raycastTarget = false;
            _fill.color = UIFactory.Gold;
            bar.anchorMin = new Vector2(0, 0);
            bar.anchorMax = new Vector2(1, 0);
            bar.pivot = new Vector2(0.5f, 0);
            bar.offsetMin = new Vector2(10, 5);
            bar.offsetMax = new Vector2(-10, 9);

            // Quietly mark what is already done.
            var sim = controller.Sim;
            for (int i = 0; i < Milestones.All.Length; i++)
                if (Milestones.IsReached(sim, i)) sim.State.milestones |= 1 << i;
            Refresh();
        }

        public void Update(float dt)
        {
            _timer += dt;
            if (_timer >= CheckInterval)
            {
                _timer = 0f;
                var sim = _controller.Sim;
                for (int i = 0; i < Milestones.All.Length; i++)
                {
                    if (Milestones.IsMarked(sim.State.milestones, i) || !Milestones.IsReached(sim, i)) continue;
                    sim.State.milestones |= 1 << i;
                    _banner.Show("MILESTONE", Milestones.All[i].title, UIFactory.Gold, Sfx.Milestone);
                    _punch = 1f;
                }
                Refresh();
            }
            _punch = Mathf.Max(0f, _punch - dt * 2f);
            _strip.localScale = Vector3.one * (1f + 0.08f * _punch * _punch);
        }

        private void Refresh()
        {
            var sim = _controller.Sim;
            int next = Milestones.Next(sim);
            var g = _goal.Begin();
            if (next < 0)
            {
                g.Append("<color=#FFD27A>All goals complete</color>");
                _fill.fillAmount = 1f;
            }
            else
            {
                var m = Milestones.All[next];
                double p = System.Math.Min(m.progress(sim), m.target);
                g.Append("<color=#8FA0B8>NEXT</color>  ").Append(m.goal).Append("  <color=#FFD27A>");
                if (m.target >= 1000) g.AppendNumber(p).Append('/').AppendNumber(m.target);
                else g.AppendInt((long)p).Append('/').AppendInt((long)m.target);
                g.Append("</color>");
                _fill.fillAmount = (float)(p / m.target);
            }
            _goal.Commit();
        }
    }
}
