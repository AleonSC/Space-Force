using Orbital.Core;
using Orbital.Physics;
using UnityEngine;

namespace Orbital.View
{
    /// <summary>
    /// While the player holds Launch: the exact flight a launch made now would take (from the simulation's
    /// own planner): the ascent, the Hohmann transfer to apogee, the final circular orbit in its plane, the
    /// first stage's leftover orbit (unless reusable) and a marker where it inserts.
    /// </summary>
    public sealed class LaunchPreview : MonoBehaviour
    {
        private const int AscentPoints = 24, TransferPoints = 64, OrbitPoints = 160, BoosterPoints = 90;

        private GameController _controller;
        private OrbitCamera _camera;
        private LineRenderer _ascent, _transfer, _orbit, _booster;
        private Transform _marker;
        private Vector3[] _buffer = new Vector3[OrbitPoints];

        public static LaunchPreview Create(Transform parent, GameController controller, OrbitCamera camera)
        {
            var go = new GameObject("LaunchPreview");
            go.transform.SetParent(parent, false);
            var p = go.AddComponent<LaunchPreview>();
            p._controller = controller;
            p._camera = camera;
            p._ascent = WorldSpace.Line("Ascent", go.transform, new Color(1f, 0.62f, 0.22f, 0.95f), false);
            p._transfer = WorldSpace.Line("Transfer", go.transform, new Color(1f, 0.86f, 0.42f, 0.95f), false, WorldSpace.Glow(1.8f, 26f, 2.5f));
            p._orbit = WorldSpace.Line("Orbit", go.transform, new Color(0.32f, 0.86f, 1f, 0.75f), true);
            p._booster = WorldSpace.Line("Booster", go.transform, new Color(1f, 0.36f, 0.26f, 0.6f), false, WorldSpace.Glow(1.2f, 40f));
            p._marker = WorldSpace.MeshObject("Insertion", go.transform, WorldSpace.Sphere, WorldSpace.Bubble(new Color(0.5f, 1.4f, 1.6f), 0.35f, 1.4f));
            p.SetVisible(false);
            return p;
        }

        private void SetVisible(bool on)
        {
            if (_ascent.enabled == on) return;
            _ascent.enabled = _transfer.enabled = _orbit.enabled = _booster.enabled = on;
            _marker.gameObject.SetActive(on);
        }

        private void LateUpdate()
        {
            bool show = _controller.LaunchPreviewHeld;
            SetVisible(show);
            if (!show) return;

            var sim = _controller.Sim;
            var state = sim.State;
            var k = sim.Physics;
            double t = _controller.RenderTime;
            var l = sim.PlanLaunch(state.selectedShell, state.selectedFamily, t);
            float unit = 0.0019f * _camera.Distance, width = unit * WorldSpace.GlowWidth;
            _ascent.widthMultiplier = _transfer.widthMultiplier = width;
            _orbit.widthMultiplier = width * 0.85f;
            _booster.widthMultiplier = width * 0.6f;

            _ascent.positionCount = AscentPoints;
            for (int i = 0; i < AscentPoints; i++)
                _ascent.SetPosition(i, Trajectory.Ascent(sim, l, l.t0 + (l.ascentEnd - l.t0) * i / (AscentPoints - 1), out _));

            var transfer = sim.TransferOrbit(l);
            _transfer.positionCount = TransferPoints;
            for (int i = 0; i < TransferPoints; i++)
                _transfer.SetPosition(i, WorldSpace.ToUnity(transfer.PositionAt(l.ascentEnd + (l.arrivalTime - l.ascentEnd) * i / (TransferPoints - 1), k)));

            // Final orbit: circular at the band's ring radius in the transfer plane at arrival.
            Vec3d apogee = transfer.PositionAt(l.arrivalTime, k);
            double r = sim.Config.shells[l.shell].ringRadius;
            double raan = transfer.RaanAt(l.arrivalTime);
            for (int i = 0; i < OrbitPoints; i++)
                _buffer[i] = WorldSpace.ToUnity(OrbitMath.PlanePoint(raan, l.inclination, i * System.Math.PI * 2 / OrbitPoints, r));
            _orbit.positionCount = OrbitPoints;
            _orbit.SetPositions(_buffer);
            _marker.localPosition = WorldSpace.ToUnity(apogee.Normalized * r);
            _marker.localScale = Vector3.one * (unit * 9f * (1f + 0.25f * Mathf.Sin(Time.unscaledTime * 6f)));

            if (LaunchMods.Has(l.mods, LaunchMod.ReusableBooster)) _booster.positionCount = 0;
            else
            {
                var booster = sim.BoosterOrbit(l);
                double span = System.Math.Min(booster.Period, 30);
                _booster.positionCount = BoosterPoints;
                for (int i = 0; i < BoosterPoints; i++)
                {
                    double tb = l.ascentEnd + span * i / (BoosterPoints - 1);
                    Vec3d p = booster.PositionAt(tb, k);
                    if (p.Length < sim.Config.reentryRadius) { _booster.positionCount = i; break; }
                    _booster.SetPosition(i, WorldSpace.ToUnity(p));
                }
            }
        }
    }
}
