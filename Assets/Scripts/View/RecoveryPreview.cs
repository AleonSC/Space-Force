using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The mining planner's picture, while it is open: the target asteroid's orbit, the flight that gets a ship there
    /// (ascent and parking orbit in orange, the climb in yellow), where the two meet, and the way home (green). Once a
    /// ship is on its way it shows what is left of that flight.
    /// </summary>
    public sealed class RecoveryPreview : MonoBehaviour
    {
        private const int AscentPoints = 48, PathPoints = 96, OrbitPoints = 160;

        private GameController _controller;
        private OrbitCamera _camera;
        private AsteroidView _asteroids;
        private LineRenderer _ascent, _climb, _home, _rockOrbit;
        private Transform _meeting, _selection;
        private readonly Vector3[] _buffer = new Vector3[OrbitPoints];

        public static RecoveryPreview Create(Transform parent, GameController controller, OrbitCamera camera, AsteroidView asteroids)
        {
            var go = new GameObject("RecoveryPreview");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<RecoveryPreview>();
            p._controller = controller;
            p._camera = camera;
            p._asteroids = asteroids;
            p._ascent = WorldSpace.Line("Ascent", go.transform, new Color(1f, 0.62f, 0.22f, 0.95f), false);
            p._climb = WorldSpace.Line("Climb", go.transform, new Color(1f, 0.86f, 0.42f, 0.95f), false, WorldSpace.Glow(1.8f, 40f, 2.5f));
            p._home = WorldSpace.Line("Home", go.transform, new Color(0.4f, 1f, 0.6f, 0.75f), false, WorldSpace.Glow(1.5f, 40f, 2.5f));
            p._rockOrbit = WorldSpace.Line("AsteroidOrbit", go.transform, new Color(0.85f, 0.70f, 0.52f, 0.5f), true);
            p._meeting = Marker("Meeting", go.transform, WorldSpace.Bubble(new Color(0.6f, 1.7f, 0.9f), 0.35f, 1.4f));
            p._selection = Marker("Selection", go.transform, WorldSpace.Bubble(new Color(1.3f, 1f, 0.4f), 0.05f, 2.2f));
            p._rockOrbit.enabled = true;
            p.SetVisible(false);
            return p;
        }

        private static Transform Marker(string name, Transform parent, Material material) =>
            WorldSpace.MeshObject(name, parent, WorldSpace.Sphere, material);

        private void SetVisible(bool on)
        {
            if (_rockOrbit.enabled == on) return;
            _ascent.enabled = _climb.enabled = _home.enabled = _rockOrbit.enabled = on;
            _meeting.gameObject.SetActive(on);
            _selection.gameObject.SetActive(on);
        }

        private void LateUpdate()
        {
            Asteroid a = null;
            bool show = _controller.RecoveryMode && _controller.TryGetRecoveryTarget(out a);
            SetVisible(show);
            if (!show) return;

            var sim = _controller.Sim;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            float unit = 0.0019f * _camera.Distance, width = unit * WorldSpace.GlowWidth;
            _ascent.widthMultiplier = _climb.widthMultiplier = width;
            _home.widthMultiplier = _rockOrbit.widthMultiplier = width * 0.8f;
            float pulse = 1f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f);

            // Target: its orbit, plus a halo on the rock itself.
            double period = a.orbit.Period;
            for (int i = 0; i < OrbitPoints; i++)
                _buffer[i] = WorldSpace.ToUnity(a.orbit.PositionAt(t + period * i / OrbitPoints, k));
            _rockOrbit.positionCount = OrbitPoints;
            _rockOrbit.SetPositions(_buffer);
            bool drawn = _asteroids.TryGetDrawnPosition(a.id, out Vector3 rockNow);
            _selection.gameObject.SetActive(drawn);
            if (drawn)
            {
                _selection.localPosition = rockNow;
                _selection.localScale = Vector3.one * ((rockNow - _camera.transform.position).magnitude * _camera.PixelAngle * 40f * pulse);
            }

            // The flight: the ship already on its way, or the one being planned.
            var l = sim.GetMission(a.id) ?? _controller.RecoveryPlan?.flight;
            _meeting.gameObject.SetActive(l != null && t < l.leaveTime);
            if (l == null)
            {
                _ascent.positionCount = _climb.positionCount = _home.positionCount = 0;
                return;
            }
            _ascent.positionCount = t < l.ascentEnd ? AscentPoints : 0;
            double from = System.Math.Max(t, l.t0);
            for (int i = 0; i < _ascent.positionCount; i++)
                _ascent.SetPosition(i, Trajectory.Ascent(sim, l, from + (l.ascentEnd - from) * i / (AscentPoints - 1), out _));
            Path(_climb, sim.TransferOrbit(l), System.Math.Max(t, l.ascentEnd), l.arrivalTime, k);
            Path(_home, sim.ReturnOrbit(l, a), System.Math.Max(t, l.leaveTime), l.landTime, k);
            _meeting.localPosition = WorldSpace.ToUnity(a.orbit.PositionAt(System.Math.Max(t, l.arrivalTime), k));
            _meeting.localScale = Vector3.one * (unit * 9f * pulse);
        }

        /// <summary>The part of an orbit flown between two times (nothing once it is behind us).</summary>
        private static void Path(LineRenderer line, in OrbitalElements orbit, double from, double to, in PhysicsConstants k)
        {
            line.positionCount = to > from ? PathPoints : 0;
            for (int i = 0; i < line.positionCount; i++)
                line.SetPosition(i, WorldSpace.ToUnity(orbit.PositionAt(from + (to - from) * i / (PathPoints - 1), k)));
        }
    }
}
