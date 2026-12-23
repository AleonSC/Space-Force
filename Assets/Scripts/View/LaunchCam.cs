using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// Close-up "launch cam": while <see cref="GameController.LaunchCamOn"/> is set, the camera chases the
    /// newest launch from the pad (ascent), through staging and the transfer, to orbit insertion, then stays
    /// on the new satellite until the next launch (which waits until a rocket still climbing is in orbit). If the flight is destroyed it holds on the breakup for a
    /// moment, then returns to the overview. With no launch in flight it picks the newest satellite. A satellite
    /// picked in the tracker (<see cref="GameController.WatchedSatellite"/>) is followed instead, whatever launches.
    /// </summary>
    [DefaultExecutionOrder(50)]
    public sealed class LaunchCam : MonoBehaviour
    {
        private const float LostHoldTime = 2.5f;

        private GameController _controller;
        private OrbitCamera _camera;
        private int _launchId = -1, _objectId = -1;
        private float _lostTimer = -1;

        public static LaunchCam Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("LaunchCam");
            go.transform.SetParent(parent, false);
            var c = go.AddComponent<LaunchCam>();
            c._controller = controller;
            c._camera = camera;
            return c;
        }

        private void LateUpdate()
        {
            if (!_controller.LaunchCamOn)
            {
                if (_camera.IsFollowing) _camera.StopFollow();
                _launchId = _objectId = -1;
                _lostTimer = -1;
                _controller.FollowedLaunchId = _controller.FollowedObjectId = -1;
                return;
            }

            int watched = _controller.WatchedSatellite;
            if (watched >= 0 && watched != _objectId)
            {
                _objectId = watched;
                _launchId = -1;
                _lostTimer = -1;
                _picked = true;
            }

            if (_lostTimer >= 0)
            {
                // Watching a breakup: keep the last point, then give up.
                _lostTimer += Time.unscaledDeltaTime;
                if (_lostTimer < LostHoldTime && !NewerLaunchExists()) return;
                _lostTimer = -1;
                _objectId = _launchId = -1;
                if (!NewerLaunchExists()) { _controller.LaunchCamOn = false; return; }
            }

            if (TryTarget(out Vector3 pos, out Vector3 vel, out bool switched))
            {
                if (!_camera.IsFollowing) _camera.Follow(pos, vel);
                else if (switched) _camera.Retarget(pos);
                else _camera.UpdateTarget(pos);
                _controller.FollowedLaunchId = _launchId;
                _controller.FollowedObjectId = _objectId; // -1 during the ascent
            }
            else if (_objectId >= 0 || _launchId >= 0) _lostTimer = 0; // the flight we watched is gone
            else _controller.LaunchCamOn = false;                      // nothing to look at
        }

        private bool _picked; // a new satellite was picked: glide over to it

        private bool NewerLaunchExists()
        {
            if (_controller.WatchedSatellite >= 0) return false;
            var launches = _controller.State.launches;
            return launches.Count > 0 && launches[launches.Count - 1].id != _launchId;
        }

        private bool TryTarget(out Vector3 pos, out Vector3 vel, out bool switched)
        {
            var sim = _controller.Sim;
            var state = sim.State;
            double t = _controller.RenderTime;
            switched = _picked;
            _picked = false;
            pos = vel = Vector3.zero;

            // Newest launch in flight takes priority.
            var launches = state.launches;
            if (launches.Count > 0 && _controller.WatchedSatellite < 0)
            {
                var l = launches[launches.Count - 1];
                // See a climb through to the end before turning to a newer launch.
                for (int i = 0; i < launches.Count; i++)
                    if (launches[i].id == _launchId && launches[i].phase == 0 && t >= launches[i].t0) l = launches[i];
                if (l.id != _launchId)
                {
                    switched = _launchId >= 0 || _objectId >= 0;
                    _launchId = l.id;
                    _objectId = -1;
                }
                if (l.phase == 0)
                {
                    if (t < l.t0) t = l.t0;
                    pos = Trajectory.Ascent(sim, l, t, out _);
                    // It starts straight up: look along the way it will go instead, to see it rise from the side.
                    vel = Trajectory.Ascent(sim, l, l.ascentEnd - l.coast, out _) - Trajectory.Ascent(sim, l, l.t0, out _);
                    return true;
                }
                _objectId = l.rocketId; // the rocket keeps its id when it becomes the satellite
            }

            if (_objectId < 0)
            {
                if (_launchId >= 0) return false; // our launch ended without a rocket
                _objectId = NewestSatellite(state);
                if (_objectId < 0) return false;
            }
            if (!sim.TryGetObject(_objectId, out var o)) return false;
            o.orbit.StateAt(t, sim.Physics, out Vec3d p, out Vec3d v);
            pos = WorldSpace.ToUnity(p);
            vel = WorldSpace.ToUnity(v);
            return true;
        }

        private static int NewestSatellite(GameState state)
        {
            int best = -1;
            foreach (var o in state.objects)
                if (o.kind == ObjectKind.Satellite && o.id > best) best = o.id;
            return best;
        }
    }
}
