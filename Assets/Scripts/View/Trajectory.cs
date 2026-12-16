using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The visual-only parts of a flight the simulation does not track as objects: the ascent from the pad to
    /// main-engine cut-off (vertical rise, then a pitch-over onto the transfer orbit's perigee) and a reusable
    /// booster's fly-back to the launch site.
    /// </summary>
    public static class Trajectory
    {
        public const double BoosterReturnTime = 3.0;

        /// <summary>
        /// Ascent position at time t (clamped to the ascent window), in Unity space. A launch with a parking coast
        /// climbs to the parking orbit, then glides round it until the transfer burn.
        /// </summary>
        public static Vector3 Ascent(SimulationService sim, LaunchRecord l, double t, out Vector3 direction)
        {
            double poweredEnd = l.ascentEnd - l.coast;
            double period = sim.ParkingPeriod;
            double coastStartU = l.perigeeU - l.coast * 2 * System.Math.PI / period;
            double parking = sim.Config.parkingRadius;
            if (l.coast > 0 && t > poweredEnd)
            {
                double u = coastStartU + 2 * System.Math.PI * (System.Math.Min(t, l.ascentEnd) - poweredEnd) / period;
                direction = WorldSpace.ToUnity(OrbitMath.PlaneDirection(l.raan, l.inclination, u)).normalized;
                return WorldSpace.ToUnity(OrbitMath.PlanePoint(l.raan, l.inclination, u, parking));
            }
            double span = System.Math.Max(1e-3, poweredEnd - l.t0);
            float s = Mathf.Clamp01((float)((t - l.t0) / span));
            Vector3 site = WorldSpace.ToUnity(sim.SitePosition(System.Math.Min(t, poweredEnd)));
            Vector3 end = WorldSpace.ToUnity(OrbitMath.PlanePoint(l.raan, l.inclination, coastStartU, parking));
            Vector3 p = Point(site, end, s);
            Vector3 q = Point(site, end, Mathf.Min(1f, s + 0.02f));
            direction = s >= 0.999f ? (end - Point(site, end, 0.98f)).normalized : (q - p).normalized;
            return p;
        }

        private static Vector3 Point(Vector3 site, Vector3 end, float s)
        {
            // Climb first (radius rises like sqrt), pitch over late (angle like s^2).
            float r = Mathf.Lerp(site.magnitude, end.magnitude, Mathf.Sqrt(s));
            return Vector3.Slerp(site.normalized, end.normalized, s * s) * r;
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
