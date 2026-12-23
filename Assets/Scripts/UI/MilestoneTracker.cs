using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// Celebrates <see cref="Milestones"/> with a banner and fanfare, and keeps a "next goal" strip with a progress bar
    /// on the date plate so there is always a near target. Milestones already met when the game loads (older saves,
    /// offline progress) are marked quietly.
    /// </summary>
    public sealed class MilestoneTracker
    {
        private const float CheckInterval = 0.25f;

        private readonly GameController _controller;
        private readonly Banner _banner;
        private readonly BufferedText _goal;
        private readonly Meter _progress;
        private readonly RectTransform _plate;
        private float _timer, _punch;

        /// <summary>Fills the lower half of the date plate.</summary>
        public MilestoneTracker(RectTransform plate, GameController controller, Banner banner)
        {
            _controller = controller;
            _banner = banner;
            _plate = plate;
            var t = UIFactory.Text("Goal", plate, 14, UIFactory.DimTextColor, TextAlignmentOptions.Center);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(t.rectTransform, 8, 46, 8, 20);
            _goal = new BufferedText(t);
            _progress = new Meter("Progress", plate, UIFactory.Gold);
            UIFactory.Pin(_progress.Track, new Vector2(0.5f, 0), 0, 11, 340, 5);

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
                    _banner.Show("MILESTONE", Milestones.All[i].title, UIFactory.Gold, Icon.Star, Sfx.Milestone);
                    _punch = 1f;
                }
                Refresh();
            }
            _punch = Mathf.Max(0f, _punch - dt * 2f);
            _plate.localScale = Vector3.one * (1f + 0.06f * _punch * _punch);
        }

        private void Refresh()
        {
            var sim = _controller.Sim;
            int next = Milestones.Next(sim);
            var g = _goal.Begin();
            if (next < 0)
            {
                g.Append("<color=#FFD27A>All goals complete</color>");
                _progress.Set(1f);
            }
            else
            {
                var m = Milestones.All[next];
                double p = System.Math.Min(m.progress(sim), m.target);
                g.Append("<color=#8AA0C0>Next goal</color>  ").Append(m.goal).Append("  <color=#FFD27A>");
                if (m.target >= 1000) g.AppendNumber(p).Append('/').AppendNumber(m.target);
                else g.AppendInt((long)p).Append('/').AppendInt((long)m.target);
                g.Append("</color>");
                _progress.Set((float)(p / m.target));
            }
            _goal.Commit();
        }
    }
}
