using System;
using Orbital.Core;
using Orbital.Physics;
using Orbital.Simulation;
using TMPro;
using UnityEngine;

namespace Orbital.UI
{
    /// <summary>
    /// Launch-cam debug overlay: live orbital data of the followed object plus three independent checks that
    /// the orbital simulation is behaving:
    /// 1. vis-viva: energy from the state vector (v²/2 - μ/r) equals the orbit's energy (-μ/2a);
    /// 2. drift: that energy stays constant while watched (it should only fall under drag);
    /// 3. integrator: a separate RK4 two-body integration started from the same state stays on top of the
    ///    analytic Kepler propagation.
    /// </summary>
    public sealed class FollowDebugPanel
    {
        private const double IntegratorStep = 0.005;

        private readonly GameObject _root;
        private readonly BufferedText _text;

        // Baselines for the followed object; reset when it changes or is re-orbited (burn, insertion, drag).
        private int _id = -1;
        private double _e0, _lastA, _lastE, _maxDrift;
        private bool _drag;
        private Vec3d _r, _v;          // RK4 state
        private double _tInt;          // RK4 time
        private OrbitalElements _kepler; // pure two-body elements from the same start
        private double _maxDeviation;

        public FollowDebugPanel(RectTransform canvas, float xOffset)
        {
            var panel = UIFactory.Panel("FollowDebug", canvas, new Color(0.03f, 0.05f, 0.1f, 0.82f)).rectTransform;
            panel.anchorMin = panel.anchorMax = new Vector2(0.5f, 1);
            panel.pivot = new Vector2(0.5f, 1);
            panel.anchoredPosition = new Vector2(xOffset, -128); // below the button row and the date strip
            panel.sizeDelta = new Vector2(470, 232);
            var t = UIFactory.Text("Text", panel, 15, UIFactory.TextColor, TextAlignmentOptions.TopLeft);
            UIFactory.Stretch(t.rectTransform, 12, 8, 12, 8);
            _text = new BufferedText(t, 1024);
            _root = panel.gameObject;
            _root.SetActive(false);
        }

        /// <summary>10 Hz.</summary>
        public void Refresh(GameController controller)
        {
            bool show = controller.LaunchCamOn && (controller.FollowedObjectId >= 0 || controller.FollowedLaunchId >= 0);
            if (_root.activeSelf != show) _root.SetActive(show);
            if (!show) { _id = -1; return; }

            var sim = controller.Sim;
            var b = _text.Begin();
            if (controller.FollowedObjectId < 0) Ascent(b, sim, controller.FollowedLaunchId);
            else if (sim.TryGetObject(controller.FollowedObjectId, out var o)) Orbit(b, sim, o);
            else b.Append("<b><color=#ff8a5a>CONTACT LOST</color></b>  #").AppendInt(controller.FollowedObjectId)
                  .Append("\nDestroyed or reentered.");
            _text.Commit();
        }

        private static void Ascent(CharBuffer b, SimulationService sim, int launchId)
        {
            b.Append("<b><color=#ffd0b0>ASCENT</color></b>  launch #").AppendInt(launchId).Append('\n');
            foreach (var l in sim.State.launches)
            {
                if (l.id != launchId) continue;
                double p = Math.Max(0, Math.Min(1, (sim.State.simTime - l.t0) / Math.Max(1e-6, l.ascentEnd - l.t0)));
                b.Append("Powered flight to ").Append(sim.Config.shells[l.shell].name).Append(", ").Append(sim.Config.FamilyName(l.family))
                 .Append("\nProgress ").AppendPercent(p).Append("   cut-off at r ").AppendFixed2(sim.Config.parkingRadius).Append(" R\n")
                 .Append("<color=#8fa0bf>Not a free orbit yet: orbital checks start at cut-off.</color>");
                return;
            }
            b.Append("<color=#8fa0bf>Staging...</color>");
        }

        private void Orbit(CharBuffer b, SimulationService sim, SpaceObject o)
        {
            var k = sim.Physics;
            double t = sim.State.simTime;
            var el = o.orbit;
            el.StateAt(t, k, out Vec3d r, out Vec3d v);
            double rl = r.Length, vl = v.Length;
            double eState = 0.5 * vl * vl - k.mu / rl;
            double eOrbit = -k.mu / (2 * el.a);
            double visViva = Math.Abs(eState - eOrbit) / Math.Abs(eOrbit);

            // Baselines: new object, or its orbit was changed by a burn / insertion (a or e jumped).
            // Objects low enough for drag get re-epoched every tick instead: their energy should only fall.
            bool draggable = o.kind != ObjectKind.Satellite && o.kind != ObjectKind.Rocket &&
                             el.Periapsis < sim.Config.earthRadius + 7 * sim.Config.atmosphereScaleHeight;
            bool reorbited = o.id == _id && (Math.Abs(el.a - _lastA) > 1e-9 || Math.Abs(el.e - _lastE) > 1e-9);
            if (o.id != _id || (reorbited && !draggable))
            {
                _id = o.id;
                _e0 = eState;
                _maxDrift = 0;
                StartIntegrator(r, v, t, k);
            }
            if (draggable) _drag = true;
            _lastA = el.a;
            _lastE = el.e;
            double drift = (eState - _e0) / Math.Abs(_e0);
            _maxDrift = Math.Max(_maxDrift, Math.Abs(drift));

            double km = k.kmPerSecondPerUnit;
            b.Append("<b><color=#7fd4ff>").Append(KindName(o.kind)).Append("</color></b>  #").AppendInt(o.id)
             .Append("   <color=#8fa0bf>").Append(sim.Config.shells[sim.BandOf(rl)].name).Append(", ")
             .Append(sim.Config.FamilyName(o.family)).Append("</color>\n");
            b.Append("r ").AppendFixed2(rl).Append(" R   v ").AppendFixed2(vl * km).Append(" km/s   i ")
             .AppendFixed1(el.i * 180 / Math.PI).Append("°\n");
            b.Append("peri ").AppendFixed2(el.Periapsis).Append(" R   apo ").AppendFixed2(el.Apoapsis).Append(" R   e ")
             .AppendFixed3(el.e).Append("   T ").AppendFixed1(el.Period).Append(" s\n");

            b.Append("Energy ").AppendSci(eState).Append("  vis-viva ").Append(visViva < 1e-9 ? "<color=#5cd97a>" : "<color=#ff4a3a>")
             .AppendSci(visViva).Append(visViva < 1e-9 ? " OK" : " MISMATCH").Append("</color>\n");

            b.Append("Drift ").AppendSci(drift).Append(" (max ").AppendSci(_maxDrift).Append(")  ");
            if (_drag) b.Append(drift <= 1e-12 ? "<color=#ffd24a>drag: falling</color>" : "<color=#ff4a3a>drag but rising!</color>");
            else b.Append(_maxDrift < 1e-9 ? "<color=#5cd97a>conserved</color>" : "<color=#ff4a3a>NOT conserved</color>");
            b.Append('\n');

            b.Append("RK4 vs Kepler ");
            if (_drag) b.Append("<color=#8fa0bf>n/a under drag</color>");
            else
            {
                double dev = StepIntegrator(t, k);
                _maxDeviation = Math.Max(_maxDeviation, dev);
                b.Append(dev < 1e-4 ? "<color=#5cd97a>" : "<color=#ff4a3a>").AppendSci(dev).Append(" R")
                 .Append(dev < 1e-4 ? " agree" : " DIVERGE").Append("</color>  (max ").AppendSci(_maxDeviation).Append(")");
            }
            b.Append("\n<size=12><color=#8fa0bf>Watched ").AppendFixed1(t - _tStart).Append(" s. J2 off for the RK4 check.</color></size>");
        }

        private double _tStart;

        private void StartIntegrator(Vec3d r, Vec3d v, double t, in PhysicsConstants k)
        {
            _r = r;
            _v = v;
            _tInt = _tStart = t;
            var twoBody = k;
            twoBody.j2 = 0;
            _kepler = OrbitalElements.FromState(r, v, t, twoBody);
            _maxDeviation = 0;
            _drag = false;
        }

        /// <summary>Advances the RK4 two-body integration to t; returns its distance from the analytic orbit.</summary>
        private double StepIntegrator(double t, in PhysicsConstants k)
        {
            double mu = k.mu;
            while (_tInt < t - 1e-12)
            {
                double h = Math.Min(IntegratorStep, t - _tInt);
                Vec3d a1 = Accel(_r, mu), v1 = _v;
                Vec3d r2 = _r + v1 * (h / 2), v2 = _v + a1 * (h / 2), a2 = Accel(r2, mu);
                Vec3d r3 = _r + v2 * (h / 2), v3 = _v + a2 * (h / 2), a3 = Accel(r3, mu);
                Vec3d r4 = _r + v3 * h, v4 = _v + a3 * h, a4 = Accel(r4, mu);
                _r = _r + (v1 + v2 * 2 + v3 * 2 + v4) * (h / 6);
                _v = _v + (a1 + a2 * 2 + a3 * 2 + a4) * (h / 6);
                _tInt += h;
            }
            var twoBody = k;
            twoBody.j2 = 0;
            return (_kepler.PositionAt(_tInt, twoBody) - _r).Length;
        }

        private static Vec3d Accel(Vec3d r, double mu)
        {
            double d = r.Length;
            return r * (-mu / (d * d * d));
        }

        private static string KindName(ObjectKind kind) => kind switch
        {
            ObjectKind.Rocket => "TRANSFER",
            ObjectKind.Satellite => "SATELLITE",
            ObjectKind.DeadSatellite => "DEAD SATELLITE",
            ObjectKind.Booster => "BOOSTER",
            ObjectKind.UpperStage => "UPPER STAGE",
            ObjectKind.Fairing => "FAIRING",
            _ => "FRAGMENT"
        };
    }
}
