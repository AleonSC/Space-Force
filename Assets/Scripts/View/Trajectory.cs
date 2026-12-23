using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The parts of a flight that are not tracked objects, in Unity space: the simulated climb from the pad (see
    /// <see cref="SimulationService.AscentAt"/>) and a reusable booster's fly-back to the launch site, which is a drawn path.
    /// </summary>
    public static class Trajectory
    {
        public const double BoosterReturnTime = 3.0;

        /// <summary>The rocket on its way to the transfer burn at time t: where it is and which way it points.</summary>
        public static Vector3 Ascent(SimulationService sim, LaunchRecord l, double t, out Vector3 direction)
        {
            sim.AscentAt(l, t, out Vec3d p, out Vec3d d);
            direction = WorldSpace.ToUnity(d);
            return WorldSpace.ToUnity(p);
        }

        /// <summary>
        /// Draws the climb as a line from time <paramref name="from"/> to the transfer burn. Points are closest together
        /// near the end, where the rocket is fastest.
        /// </summary>
        public static void DrawAscent(LineRenderer line, SimulationService sim, LaunchRecord l, double from, int points)
        {
            line.positionCount = from < l.ascentEnd ? points : 0;
            double cutOff = l.ascentEnd - l.coast;
            int coasting = l.coast > 0 ? points / 2 : 0, climbing = points - coasting;
            for (int i = 0; i < line.positionCount; i++)
            {
                double t;
                if (i < climbing && from < cutOff)
                {
                    double left = 1 - (double)i / (climbing - 1);
                    t = cutOff - (cutOff - from) * left * left * left;
                }
                else
                {
                    double start = System.Math.Max(from, cutOff);
                    int first = from < cutOff ? climbing : 0;
                    t = start + (l.ascentEnd - start) * (i - first + 1) / (points - first);
                }
                line.SetPosition(i, Ascent(sim, l, t, out _));
            }
        }

        /// <summary>A reusable booster flying back from cut-off to the (moving) launch site.</summary>
        public static Vector3 BoosterReturn(SimulationService sim, LaunchRecord l, double t, out Vector3 direction, out float progress)
        {
            progress = Mathf.Clamp01((float)((t - l.ascentEnd) / BoosterReturnTime));
            Vector3 start = WorldSpace.ToUnity(sim.TransferOrbit(l).PositionAt(l.ascentEnd, sim.Physics));
            Vector3 site = WorldSpace.ToUnity(sim.SitePosition(t)) * 1.01f;
            Vector3 p = ReturnPoint(start, site, progress);
            Vector3 q = ReturnPoint(start, site, Mathf.Min(1f, progress + 0.02f));
            direction = (q - p).sqrMagnitude > 1e-10f ? (q - p).normalized : -site.normalized;
            return p;
        }

        private static Vector3 ReturnPoint(Vector3 start, Vector3 site, float s)
        {
            float r = Mathf.Lerp(start.magnitude, site.magnitude, s * s) + Mathf.Sin(s * Mathf.PI) * 0.08f;
            return Vector3.Slerp(start.normalized, site.normalized, Mathf.SmoothStep(0, 1, s)) * r;
        }
    }
}
