using UnityEngine;

namespace Orbital.View
{
    /// <summary>Shared palette and the risk colour ramp used by both world views and UI.</summary>
    public static class ViewColors
    {
        public static readonly Color Safe = new Color(0.30f, 0.85f, 0.45f);
        public static readonly Color Warning = new Color(0.98f, 0.82f, 0.25f);
        public static readonly Color Danger = new Color(0.95f, 0.25f, 0.20f);

        /// <summary>Risk at which a band reads as "crowded" (yellow) in the UI.</summary>
        public const double CrowdedRisk = 0.25;
        /// <summary>Risk at which the colour ramp is fully red.</summary>
        public const double DangerRisk = 0.6;

        /// <summary>Green (0) to yellow (<see cref="CrowdedRisk"/>) to red (<see cref="DangerRisk"/> and above).</summary>
        public static Color Risk(double risk)
        {
            if (risk < CrowdedRisk) return Color.Lerp(Safe, Warning, (float)(risk / CrowdedRisk));
            return Color.Lerp(Warning, Danger, Mathf.Clamp01((float)((risk - CrowdedRisk) / (DangerRisk - CrowdedRisk))));
        }
    }
}
