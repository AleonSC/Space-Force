using Orbital.Simulation;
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
    
        /// <summary>
        /// One 0..1 "how worried should the player be" figure for a band, driving the danger cues (ring pulse,
        /// screen vignette, heartbeat, warnings): satellite risk past the crowded mark, or closeness to the Kessler
        /// criterion, whichever is worse. 1 in runaway. Risk counts half in a band with no satellites to lose.
        /// </summary>
        public static float DangerLevel(SimulationService sim, int shell)
        {
            if (sim.State.shells[shell].runaway) return 1f;
            float risk = Mathf.Clamp01((float)((sim.GetRisk(shell) - CrowdedRisk) / (DangerRisk - CrowdedRisk)));
            if (sim.GetSatelliteCount(shell) == 0) risk *= 0.5f;
            float pressure = Mathf.Clamp01((float)sim.GetRunawayPressure(shell));
            return Mathf.Max(risk, pressure);
        }

        /// <summary>Worst <see cref="DangerLevel"/> over all bands, and which band it is.</summary>
        public static float MaxDangerLevel(SimulationService sim, out int shell)
        {
            float best = 0;
            shell = 0;
            for (int s = 0; s < sim.ShellCount; s++)
            {
                float d = DangerLevel(sim, s);
                if (d > best) { best = d; shell = s; }
            }
            return best;
        }
    }
}
