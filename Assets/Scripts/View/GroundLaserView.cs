using Orbital.Core;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>The Ground Laser on the turning Earth: a station that grows with its level, and a barrel that follows what it shoots at.</summary>
    public sealed class GroundLaserView : MonoBehaviour
    {
        /// <summary>Size on screen, and the largest it gets on the ground (Earth radii).</summary>
        private const float Pixels = 26f, MaxSize = 0.05f;

        /// <summary>The station of the running game.</summary>
        public static GroundLaserView Current { get; private set; }

        private GameController _controller;
        private OrbitCamera _camera;
        private Transform _station, _barrel;
        private MeshFilter _mesh;
        private int _index, _level;
        private Vector3 _aim;
        private float _aimUntil, _now;

        public static GroundLaserView Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("GroundLaser");
            go.transform.SetParent(parent, false);
            var v = go.AddComponent<GroundLaserView>();
            v._controller = controller;
            v._camera = camera;
            v._index = controller.Config.FindUpgradeIndex("laser");
            var material = WorldSpace.Lit(Color.white, 0.45f, new Color(2.2f, 0.5f, 0.6f), 0.12f);
            v._station = WorldSpace.MeshObject("Station", go.transform, null, material);
            v._mesh = v._station.GetComponent<MeshFilter>();
            v._barrel = WorldSpace.MeshObject("Barrel", v._station, ShipModels.Load("GroundLaserBarrel"), material);
            v._barrel.localPosition = new Vector3(0, ShipModels.BarrelHeight, 0);
            v._station.gameObject.SetActive(false);
            return v;
        }

        private void OnEnable() => Current = this;

        private void OnDisable()
        {
            if (Current == this) Current = null;
        }

        public bool Built => _level > 0;

        /// <summary>Where it stands, as drawn this frame.</summary>
        public Vector3 Position => _station.position;

        /// <summary>Where the beam leaves the barrel, as drawn now.</summary>
        public Vector3 Muzzle => _barrel.TransformPoint(new Vector3(0, 0, ShipModels.BarrelLength));

        /// <summary>Turns the barrel to a target; it stays there for a moment.</summary>
        public void AimAt(Vector3 target)
        {
            _aim = target;
            _aimUntil = _now + 1.2f;
            Point(1f);
        }

        private void LateUpdate()
        {
            int level = _index >= 0 ? _controller.State.upgrades[_index].level : 0;
            if (level != _level)
            {
                _level = level;
                _station.gameObject.SetActive(level > 0);
                if (level > 0) _mesh.sharedMesh = ShipModels.Load("GroundLaser" + level);
            }
            if (level == 0) return;
            float dt = Time.unscaledDeltaTime * _controller.EffectSpeed; // stands still while the game does
            _now += dt;

            Vector3 at = WorldSpace.ToUnity(_controller.Sim.LaserPosition(_controller.RenderTime)), up = at.normalized;
            float distance = (_camera.transform.position - at).magnitude;
            float size = Mathf.Min(MaxSize, _camera.PixelsAt(at, Pixels * OrbitCamera.SizeDistance(at, distance) / Mathf.Max(distance, 1e-4f)));
            _station.SetPositionAndRotation(at * 1.001f, Quaternion.LookRotation(Vector3.Cross(up, Vector3.up), up));
            _station.localScale = Vector3.one * size;
            Point(1f - Mathf.Exp(-dt * 3f));
        }

        private void Point(float share)
        {
            Vector3 up = _station.up, dir = _aim - _barrel.position;
            // Nothing to shoot at: look round the sky.
            if (_now > _aimUntil || Vector3.Dot(dir, up) <= 0)
                dir = Quaternion.AngleAxis(_now * 14f, up) * (up + _station.forward * 0.8f);
            _barrel.rotation = Quaternion.Slerp(_barrel.rotation, Quaternion.LookRotation(dir, _station.forward), share);
        }
    }
}
