using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The climb from the pad, which is not a tracked object, in Unity space (see <see cref="SimulationService.AscentAt"/>).
    /// </summary>
    public static class Trajectory
    {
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
    }
}
