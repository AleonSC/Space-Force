using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The way to the Moon, while its base is open or the launch cam follows a cargo ship: the climb and the parking orbit
    /// (orange), the long coast (yellow) and the last part near the Moon (green), with the Moon's orbit and where the Moon
    /// will be. The Moon moves on during the flight, so from afar the path leads to the place where the two will meet. Near
    /// the Moon it is drawn round the Moon as it is now instead: that is what the ship flies as seen from there.
    /// </summary>
    public sealed class MoonFlightView : MonoBehaviour
    {
        private const int AscentPoints = 80, CoastPoints = 96, InPoints = 72, RoundPoints = 72, DownPoints = 24, NearPoints = InPoints + RoundPoints + DownPoints;
        private const int OrbitPoints = 180, GhostPoints = 48;
        /// <summary>Camera distances from the Moon between which the two pictures fade into each other.</summary>
        private const float Close = 4f, Far = 9f;

        private GameController _controller;
        private OrbitCamera _camera;
        private LineRenderer _ascent, _coast, _arrival, _near, _orbit, _ghost;
        private readonly Vector3[] _buffer = new Vector3[OrbitPoints];

        public static MoonFlightView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("MoonFlight");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<MoonFlightView>();
            v._controller = controller;
            v._camera = camera;
            v._ascent = WorldSpace.Line("Ascent", go.transform, new Color(1f, 0.62f, 0.22f, 0.95f), false);
            v._coast = WorldSpace.Line("Coast", go.transform, new Color(1f, 0.86f, 0.42f, 0.95f), false, WorldSpace.Glow(1.8f, 60f, 3f));
            v._arrival = WorldSpace.Line("Arrival", go.transform, new Color(0.4f, 1f, 0.6f, 0.8f), false, WorldSpace.Glow(1.5f));
            v._near = WorldSpace.Line("NearTheMoon", go.transform, new Color(0.4f, 1f, 0.6f, 0.9f), false, WorldSpace.Glow(1.7f, 70f, 3f));
            v._orbit = WorldSpace.Line("MoonOrbit", go.transform, new Color(0.62f, 0.72f, 0.88f, 0.35f), true);
            v._ghost = WorldSpace.Line("MeetingPlace", go.transform, new Color(0.62f, 0.95f, 0.8f, 0.8f), true);
            v.SetVisible(false);
            return v;
        }

        private void SetVisible(bool on) =>
            _ascent.enabled = _coast.enabled = _arrival.enabled = _near.enabled = _orbit.enabled = _ghost.enabled = on;

        /// <summary>The ship followed by the launch cam, else the picked site's ship or planned flight.</summary>
        private LaunchRecord Flight() =>
            _controller.LaunchCamOn ? _controller.FollowedMoonShip
            : _controller.MoonMode ? _controller.Sim.GetMoonFlight(_controller.MoonBuilding) ?? _controller.MoonPlan?.flight : null;

        private void LateUpdate()
        {
            var l = Flight();
            bool show = l != null || _controller.MoonMode;
            if (_orbit.enabled != show) SetVisible(show);
            if (!show) return;

            var sim = _controller.Sim;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            Vector3 moon = WorldSpace.ToUnity(sim.Moon.PositionAt(t));
            float afar = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(Close, Far, (_camera.transform.position - moon).magnitude));

            double period = sim.Moon.Period;
            for (int i = 0; i < OrbitPoints; i++) _buffer[i] = WorldSpace.ToUnity(sim.Moon.PositionAt(t + period * i / OrbitPoints));
            _orbit.positionCount = OrbitPoints;
            _orbit.SetPositions(_buffer);
            Look(_orbit, 0.35f * afar, _camera.PixelsAt(Vector3.zero, 1.1f), 0);

            if (l == null)
            {
                _ascent.positionCount = _coast.positionCount = _arrival.positionCount = _near.positionCount = _ghost.positionCount = 0;
                return;
            }

            Trajectory.DrawAscent(_ascent, sim, l, System.Math.Max(t, l.t0), AscentPoints);
            _ascent.widthMultiplier = _camera.PixelsAt(Vector3.zero, 2f * WorldSpace.GlowWidth);

            double from = System.Math.Max(t, l.ascentEnd);
            _coast.positionCount = from < l.arrivalTime ? CoastPoints : 0;
            var transfer = sim.TransferOrbit(l);
            for (int i = 0; i < _coast.positionCount; i++)
            {
                double x = (double)i / (CoastPoints - 1); // closer together near the Earth, where it bends
                _coast.SetPosition(i, WorldSpace.ToUnity(transfer.PositionAt(from + (l.arrivalTime - from) * x * x, k)));
            }
            Look(_coast, 0.95f * afar, Width(_coast, 0), Width(_coast, CoastPoints - 1));

            // The last part, as it lies in space and as it lies round the Moon.
            var path = sim.GetLunarPath(l);
            _near.positionCount = _arrival.positionCount = path != null ? NearPoints : 0;
            _ghost.positionCount = path != null && t < path.CaptureTime ? GhostPoints : 0;
            if (path == null) return;
            double start = System.Math.Max(t, path.EntryTime);
            for (int i = 0; i < NearPoints; i++)
            {
                double left = 1 - (double)i / (InPoints - 1); // falling in: closer together near the Moon, where it bends
                double at = i < InPoints ? path.CaptureTime - (path.CaptureTime - System.Math.Min(start, path.CaptureTime)) * left * left
                    : i < InPoints + RoundPoints ? Step(path.CaptureTime, path.BrakingTime, i - InPoints, RoundPoints)
                    : Step(path.BrakingTime, path.LandTime, i - InPoints - RoundPoints + 1, DownPoints);
                at = System.Math.Max(at, start);
                path.At(at, out Vec3d p, out _, out _);
                _near.SetPosition(i, moon + WorldSpace.ToUnity(p));
                _arrival.SetPosition(i, WorldSpace.ToUnity(sim.Moon.PositionAt(System.Math.Min(at, path.CaptureTime)) + p));
            }
            Look(_near, 0.9f * (1f - afar), Width(_near, 0), _camera.PixelsAt(moon, 1.8f * WorldSpace.GlowWidth));
            Look(_arrival, 0.8f * afar, Width(_arrival, 0), Width(_arrival, InPoints));

            // Where the Moon will be when the ship gets there.
            if (_ghost.positionCount == 0) return;
            Vector3 meeting = WorldSpace.ToUnity(sim.Moon.PositionAt(path.CaptureTime));
            float radius = Mathf.Max((float)sim.Moon.Radius * 1.25f, _camera.PixelsAt(meeting, 9f + Mathf.Sin(Time.unscaledTime * 4f)));
            Vector3 right = _camera.transform.right, up = _camera.transform.up;
            for (int i = 0; i < GhostPoints; i++)
            {
                float a = i * Mathf.PI * 2f / GhostPoints;
                _ghost.SetPosition(i, meeting + (right * Mathf.Cos(a) + up * Mathf.Sin(a)) * radius);
            }
            Look(_ghost, 0.8f * afar, _camera.PixelsAt(meeting, 1.6f), 0);
        }

        private static double Step(double from, double to, int i, int count) => from + (to - from) * i / (count - 1);

        private float Width(LineRenderer line, int point) =>
            point < line.positionCount ? _camera.PixelsAt(line.GetPosition(point), 1.8f * WorldSpace.GlowWidth) : 0f;

        /// <summary>Opacity, and width at either end (0 = the same).</summary>
        private static void Look(LineRenderer line, float alpha, float startWidth, float endWidth)
        {
            var c = line.startColor;
            c.a = alpha;
            line.startColor = line.endColor = c;
            line.startWidth = startWidth;
            line.endWidth = endWidth > 0f ? endWidth : startWidth;
        }
    }
}
