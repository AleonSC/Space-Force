using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Orbit paths, like a tracking map: the launch cam's target always shows its full orbit (bright), and with
    /// <see cref="GameController.ShowOrbits"/> every satellite in the selected band shows its own (faint).
    /// Each path is the object's real ellipse, sampled over one period, so it is easy to see that LEO tracks
    /// loop around the planet even where they pass in front of the globe or behind its edge.
    /// </summary>
    public sealed class OrbitTracks : MonoBehaviour
    {
        private const int Points = 96;
        private const int MaxTracks = 160;
        private const float RefreshInterval = 0.1f;

        private GameController _controller;
        private OrbitCamera _camera;
        private LineRenderer _hero;
        private LineRenderer[] _tracks = new LineRenderer[MaxTracks];
        private readonly Vector3[] _buffer = new Vector3[Points];
        private int _used;
        private float _timer;

        public static OrbitTracks Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("OrbitTracks");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<OrbitTracks>();
            v._controller = controller;
            v._camera = camera;
            v._hero = WorldSpace.Line("FollowedOrbit", go.transform, new Color(0.45f, 1f, 0.82f, 0.9f), true, WorldSpace.Glow(1.5f, 48f, 1.5f));
            v._hero.enabled = false;
            return v;
        }

        private void LateUpdate()
        {
            var sim = _controller.Sim;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            float width = 0.0011f * WorldSpace.GlowWidth * _camera.Distance;

            // Followed object: every frame (it may be manoeuvring).
            SpaceObject followed = null;
            bool hero = _controller.FollowedObjectId >= 0 && _controller.FollowedMoonShip == null /* has its own lines */ && sim.TryGetObject(_controller.FollowedObjectId, out followed);
            _hero.enabled = hero;
            if (hero)
            {
                _hero.widthMultiplier = width * 1.4f;
                Sample(followed.orbit, t, k, _hero);
            }

            _timer -= Time.unscaledDeltaTime;
            if (_timer > 0) return;
            _timer = RefreshInterval;

            int used = 0;
            if (_controller.ShowOrbits)
            {
                int shell = sim.State.selectedShell;
                foreach (var o in sim.State.objects)
                {
                    if (used == MaxTracks) break;
                    if (o.kind != ObjectKind.Satellite || o.shell != shell) continue;
                    var lr = _tracks[used] ?? (_tracks[used] = WorldSpace.Line("Track", transform, Color.white, true));
                    float h = WorldSpace.Hash01(o.id);
                    lr.startColor = lr.endColor = Color.HSVToRGB(o.IsShip ? 0.4f : 0.5f + 0.12f * h, 0.45f, 1f) * new Color(1, 1, 1, o.IsShip ? 0.3f : 0.13f);
                    lr.widthMultiplier = width;
                    lr.enabled = true;
                    Sample(o.orbit, t, k, lr);
                    used++;
                }
            }
            for (int i = used; i < _used; i++) _tracks[i].enabled = false;
            _used = used;
        }

        private void Sample(in OrbitalElements el, double t, in PhysicsConstants k, LineRenderer lr)
        {
            double period = el.Period;
            for (int i = 0; i < Points; i++) _buffer[i] = WorldSpace.ToUnity(el.PositionAt(t + period * i / Points, k));
            lr.positionCount = Points;
            lr.SetPositions(_buffer);
        }
    }
}
