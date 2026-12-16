using UnityEngine;

namespace Orbital.View
{
    /// <summary>Shared palette and the risk colour ramp used by both world views and UI.</summary>
    public static class ViewColors
    {
        public static readonly Color Safe = new Color(0.30f, 0.85f, 0.45f);
        public static readonly Color Warning = new Color(0.98f, 0.82f, 0.25f);
        public static readonly Color Danger = new Color(0.95f, 0.25f, 0.20f);
        public static readonly Color Satellite = new Color(0.75f, 0.92f, 1f);
        public static readonly Color DebrisTracked = new Color(0.85f, 0.35f, 0.30f, 0.85f);
        public static readonly Color DebrisUntracked = new Color(0.55f, 0.52f, 0.52f, 0.45f);

        /// <summary>Green (0) to yellow (0.5 * threshold) to red (runaway threshold and above).</summary>
        public static Color Risk(double risk, double runawayThreshold)
        {
            float t = Mathf.Clamp01((float)(risk / runawayThreshold));
            return t < 0.5f ? Color.Lerp(Safe, Warning, t * 2f) : Color.Lerp(Warning, Danger, (t - 0.5f) * 2f);
        }
    }
}
