using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// The recovery planner's picture, while it is open: the target asteroid's orbit, the flight the current
    /// settings would fly (ascent, parking coast, the transfer orbit the ship searches for one full turn), and the
    /// closest approach: where the ship will be, where the asteroid will be at that moment, the gap between them
    /// and a bubble showing the capture range (green when the ship passes inside it). Once a ship is on its way
    /// to the target, it shows that flight instead.
    /// </summary>
    public sealed class RecoveryPreview : MonoBehaviour
    {
        private const int AscentPoints = 32, SearchPoints = 128, OrbitPoints = 160;

        private static readonly Color Hit = new Color(0.4f, 1f, 0.55f, 0.95f);
        private static readonly Color Miss = new Color(1f, 0.55f, 0.3f, 0.95f);

        private GameController _controller;
        private OrbitCamera _camera;
        private AsteroidView _asteroids;
        private LineRenderer _ascent, _search, _rockOrbit, _gap;
        private Transform _shipMarker, _rockMarker, _bubble, _selection;
        private Material _bubbleMat;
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
            p._search = WorldSpace.Line("Search", go.transform, new Color(1f, 0.86f, 0.42f, 0.9f), false, WorldSpace.Glow(1.8f, 40f, 2.5f));
            p._rockOrbit = WorldSpace.Line("AsteroidOrbit", go.transform, new Color(0.85f, 0.70f, 0.52f, 0.5f), true);
            p._gap = WorldSpace.Line("Gap", go.transform, Miss, false, WorldSpace.Glow(1.6f, 9f, 1f));
            p._shipMarker = Marker("Ship", go.transform, WorldSpace.Bubble(new Color(1.7f, 1.4f, 0.6f), 0.35f, 1.4f));
            p._rockMarker = Marker("AsteroidThen", go.transform, WorldSpace.Bubble(new Color(1.2f, 1.0f, 0.75f), 0.35f, 1.4f));
            p._bubbleMat = WorldSpace.Bubble(Miss, 0.06f, 2f);
            p._bubble = Marker("CaptureRange", go.transform, p._bubbleMat);
            p._selection = Marker("Selection", go.transform, WorldSpace.Bubble(new Color(1.3f, 1f, 0.4f), 0.05f, 2.2f));
            p.SetVisible(false);
            return p;
        }

        private static Transform Marker(string name, Transform parent, Material material) =>
            WorldSpace.MeshObject(name, parent, WorldSpace.Sphere, material);

        private void SetVisible(bool on)
        {
            if (_search.enabled == on) return;
            _ascent.enabled = _search.enabled = _rockOrbit.enabled = _gap.enabled = on;
            _shipMarker.gameObject.SetActive(on);
            _rockMarker.gameObject.SetActive(on);
            _bubble.gameObject.SetActive(on);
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
            LaunchRecord l = null;
            foreach (var flight in sim.State.launches)
                if (flight.targetAsteroid == a.id) { l = flight; break; }
            l ??= _controller.PlanRecovery();

            float unit = 0.0019f * _camera.Distance, width = unit * WorldSpace.GlowWidth;
            _ascent.widthMultiplier = _search.widthMultiplier = width;
            _rockOrbit.widthMultiplier = _gap.widthMultiplier = width * 0.8f;
            float pulse = 1f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f);

            // Target: its orbit, plus a halo on the rock itself.
            double period = a.orbit.Period;
            for (int i = 0; i < OrbitPoints; i++)
                _buffer[i] = WorldSpace.ToUnity(a.orbit.PositionAt(t + period * i / OrbitPoints, k));
            _rockOrbit.positionCount = OrbitPoints;
            _rockOrbit.SetPositions(_buffer);
            if (_asteroids.TryGetDrawnPosition(a.id, out Vector3 rockNow))
            {
                _selection.gameObject.SetActive(true);
                _selection.localPosition = rockNow;
                _selection.localScale = Vector3.one * ((rockNow - _camera.transform.position).magnitude * _camera.PixelAngle * 34f * pulse);
            }
            else _selection.gameObject.SetActive(false);

            // Ascent and parking coast (still to come), then the transfer orbit the ship searches.
            if (t < l.ascentEnd)
            {
                double from = System.Math.Max(t, l.t0);
                _ascent.positionCount = AscentPoints;
                for (int i = 0; i < AscentPoints; i++)
                    _ascent.SetPosition(i, Trajectory.Ascent(sim, l, from + (l.ascentEnd - from) * i / (AscentPoints - 1), out _));
            }
            else _ascent.positionCount = 0;

            var ship = sim.TransferOrbit(l);
            double s0 = System.Math.Max(t, l.ascentEnd), s1 = sim.RecoveryEnd(l);
            _search.positionCount = s1 > s0 ? SearchPoints : 0;
            for (int i = 0; i < _search.positionCount; i++)
                _search.SetPosition(i, WorldSpace.ToUnity(ship.PositionAt(s0 + (s1 - s0) * i / (SearchPoints - 1), k)));

            // Closest approach.
            double miss = sim.PredictMiss(l, a, out double tMin);
            bool hit = miss <= sim.CaptureRange(a);
            bool valid = !double.IsInfinity(miss);
            _gap.positionCount = valid ? 2 : 0;
            _shipMarker.gameObject.SetActive(valid);
            _rockMarker.gameObject.SetActive(valid);
            _bubble.gameObject.SetActive(valid);
            if (!valid) return;
            Vector3 shipThen = WorldSpace.ToUnity(ship.PositionAt(tMin, k));
            Vector3 rockThen = WorldSpace.ToUnity(a.orbit.PositionAt(tMin, k));
            Color c = hit ? Hit : Miss;
            _gap.startColor = _gap.endColor = c;
            _gap.SetPosition(0, shipThen);
            _gap.SetPosition(1, rockThen);
            _shipMarker.localPosition = shipThen;
            _shipMarker.localScale = Vector3.one * (unit * 9f * pulse);
            _rockMarker.localPosition = rockThen;
            _rockMarker.localScale = Vector3.one * (unit * 7f);
            _bubble.localPosition = rockThen;
            _bubble.localScale = Vector3.one * (float)(2 * sim.CaptureRange(a));
            _bubbleMat.SetColor("_Color", c);
        }
    }
}
