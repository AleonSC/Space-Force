using Orbital.Core;
using Orbital.Simulation;
using Orbital.View;
using TMPro;
using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// Celebrates <see cref="Milestones"/> with a banner and fanfare, and keeps a "next goal" strip with a progress bar
    /// above the mission log so there is always a near target. Milestones already met when the game loads (older saves,
    /// offline progress) are marked quietly.
    /// </summary>
    public sealed class MilestoneTracker
    {
        private const float CheckInterval = 0.25f;

        private readonly GameController _controller;
        private readonly Banner _banner;
        private readonly BufferedText _goal;
        private readonly Meter _progress;
        private readonly RectTransform _strip;
        private float _timer, _punch;
        private int _named = -1; // the goal that _name is of
        private string _name;

        /// <summary>Fills <paramref name="strip"/>: a line of text over a progress bar.</summary>
        public MilestoneTracker(RectTransform strip, GameController controller, Banner banner)
        {
            _controller = controller;
            _banner = banner;
            _strip = strip;
            UIFactory.Place(UIFactory.Glyph("Icon", strip, Icon.Star, UIFactory.Gold).rectTransform, 0, 1, 16, 16);
            var t = UIFactory.Text("Goal", strip, 13.5f, UIFactory.TextColor, TextAlignmentOptions.TopLeft);
            t.textWrappingMode = TextWrappingModes.NoWrap;
            UIFactory.Stretch(t.rectTransform, 22, 0, 0, 6);
            _goal = new BufferedText(t);
            _progress = new Meter("Progress", strip, UIFactory.Gold);
            UIFactory.Stretch(_progress.Track, 0, 0, 0, 0);
            _progress.Track.anchorMax = new Vector2(1, 0);
            _progress.Track.offsetMax = new Vector2(0, 4);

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
                    _banner.Show("MILESTONE", Wording.For(Milestones.All[i].title), UIFactory.Gold, Icon.Star, Sfx.Milestone);
                    _punch = 1f;
                }
                Refresh();
            }
            _punch = Mathf.Max(0f, _punch - dt * 2f);
            _strip.localScale = Vector3.one * (1f + 0.06f * _punch * _punch);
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
                if (_named != next) { _named = next; _name = Wording.For(m.goal); }
                g.Append(_name).Append("  <color=#FFD27A>");
                if (m.target >= 1000) g.AppendNumber(p).Append('/').AppendNumber(m.target);
                else g.AppendInt((long)p).Append('/').AppendInt((long)m.target);
                g.Append("</color>");
                _progress.Set((float)(p / m.target));
            }
            _goal.Commit();
        }
    }
}
