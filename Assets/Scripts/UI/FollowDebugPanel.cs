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

        private readonly BufferedText _text;

        // Baselines for the followed object; reset when it changes or is re-orbited (burn, insertion, drag).
        private int _id = -1;
        private double _e0, _lastA, _lastE, _maxDrift;
        private bool _drag;
        private Vec3d _r, _v;          // RK4 state
        private double _tInt;          // RK4 time
        private OrbitalElements _kepler; // pure two-body elements from the same start
        private double _maxDeviation;

        /// <summary>Whether there is something to show: the launch cam has a target.</summary>
        public bool Active { get; private set; }

        public FollowDebugPanel(RectTransform panel)
        {
            var t = UIFactory.Text("Text", panel, 14, UIFactory.TextColor);
            UIFactory.Stretch(t.rectTransform, 18, 14, 12, 8);
            _text = new BufferedText(t, 1024);
        }

        /// <summary>10 Hz.</summary>
        public void Refresh(GameController controller)
        {
            // Watching a satellite from the tracker: its row has what matters, so keep the view clear.
            bool show = controller.LaunchCamOn && controller.WatchedSatellite < 0 && (controller.FollowedObjectId >= 0 || controller.FollowedLaunchId >= 0);
            Active = show;
            if (!show) { _id = -1; return; }

            var sim = controller.Sim;
            var b = _text.Begin();
            if (controller.FollowedObjectId < 0) Ascent(b, sim, controller.FollowedLaunchId);
            else if (sim.TryGetObject(controller.FollowedObjectId, out var o)) Orbit(b, sim, o);
            else b.Append("<b><color=#FF9C6B>CONTACT LOST</color></b>  #").AppendInt(controller.FollowedObjectId)
                  .Append("\nDestroyed or reentered.");
            _text.Commit();
        }

        private static void Ascent(CharBuffer b, SimulationService sim, int launchId)
        {
            b.Append("<b><color=#ffd0b0>ASCENT</color></b>  launch #").AppendInt(launchId).Append('\n');
            foreach (var l in sim.State.launches)
            {
                if (l.id != launchId) continue;
                double t = sim.State.simTime;
                if (l.IsLunar && l.phase == 3) { Landing(b, sim, l, t); return; }
                if (t < l.t0) { b.Append("On the pad, waiting for its launch window."); return; }
                if (t > l.ascentEnd - l.coast)
                {
                    b.Append("In parking orbit, engine off\n<color=#8AA0C0>Coasting to the point where it burns for its target.</color>");
                    return;
                }
                var climb = sim.GetClimb(l);
                double time = sim.GetClimbTime(l, t);
                climb.At(time, out Vec3d r, out Vec3d v, out _);
                b.Append("T+").AppendInt((long)time).Append(" s   ").Append(time < AscentProfile.BoosterTime ? "side boosters burning" : "core stage burning")
                 .Append("\nAltitude ").AppendFixed1(Math.Max(0, PhysicsConstants.AltitudeKm(r.Length))).Append(" km   speed ").AppendFixed2(AscentProfile.GroundSpeed(r, v))
                 .Append(" km/s   ").AppendFixed1(climb.AccelerationG(time)).Append(" g\n")
                 .Append("<color=#8AA0C0>Simulated: thrust, fuel, gravity, air drag. Slow motion, real seconds.</color>");
                return;
            }
            b.Append("<color=#8AA0C0>Staging...</color>");
        }

        /// <summary>A cargo ship in the Moon's gravity. <see cref="Ascent"/> has written the heading already.</summary>
        private static void Landing(CharBuffer b, SimulationService sim, LaunchRecord l, double t)
        {
            var path = sim.GetLunarPath(l);
            sim.MoonShipAt(l, t, out _, out Vec3d v, out _);
            b.Clear();
            b.Append("<b><color=#ffd0b0>MOON FLIGHT</color></b>  launch #").AppendInt(l.id).Append('\n')
             .Append(t < path.CaptureTime ? "Falling towards the Moon" : t < path.DropTime ? "In orbit round the Moon" : t < path.BrakingTime ? "Dropping to 15 km" : "Landing burn")
             .Append("\nHeight ").AppendFixed1(Math.Max(0, path.HeightAt(t)) * PhysicsConstants.EarthRadiusKm).Append(" km   speed ")
             .AppendFixed2(v.Length * sim.Physics.kmPerSecondPerUnit).Append(" km/s\nTouchdown in ").AppendInt((long)Math.Max(0, l.landTime - t))
             .Append(" s\n<color=#8AA0C0>Two-body motion in the Moon's gravity, joined to the Earth orbit where the Moon's pull takes over.</color>");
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
                             el.Periapsis < OrbitMath.AtmosphereTop;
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
            b.Append("<b><color=#4FD8FF>").Append(KindName(o)).Append("</color></b>  #").AppendInt(o.id)
             .Append("   <color=#8AA0C0>").Append(sim.Config.shells[sim.BandOf(rl)].name).Append(", ")
             .Append(sim.Config.FamilyName(o.shell, o.family)).Append("</color>\n");
            b.Append("r ").AppendFixed2(rl).Append(" R   v ").AppendFixed2(vl * km).Append(" km/s   i ")
             .AppendFixed1(el.i * 180 / Math.PI).Append("°\n");
            b.Append("peri ").AppendFixed2(el.Periapsis).Append(" R   apo ").AppendFixed2(el.Apoapsis).Append(" R   e ")
             .AppendFixed3(el.e).Append("   T ").AppendFixed1(el.Period).Append(" s\n");

            b.Append("Energy ").AppendSci(eState).Append("  vis-viva ").Append(visViva < 1e-9 ? "<color=#5CF0AE>" : "<color=#FF7A7A>")
             .AppendSci(visViva).Append(visViva < 1e-9 ? " OK" : " MISMATCH").Append("</color>\n");

            b.Append("Drift ").AppendSci(drift).Append(" (max ").AppendSci(_maxDrift).Append(")  ");
            if (_drag) b.Append(drift <= 1e-12 ? "<color=#FFD27A>drag: falling</color>" : "<color=#FF7A7A>drag but rising!</color>");
            else b.Append(_maxDrift < 1e-9 ? "<color=#5CF0AE>conserved</color>" : "<color=#FF7A7A>NOT conserved</color>");
            b.Append('\n');

            b.Append("RK4 vs Kepler ");
            if (_drag) b.Append("<color=#8AA0C0>n/a under drag</color>");
            else
            {
                double dev = StepIntegrator(t, k);
                _maxDeviation = Math.Max(_maxDeviation, dev);
                b.Append(dev < 1e-4 ? "<color=#5CF0AE>" : "<color=#FF7A7A>").AppendSci(dev).Append(" R")
                 .Append(dev < 1e-4 ? " agree" : " DIVERGE").Append("</color>  (max ").AppendSci(_maxDeviation).Append(")");
            }
            b.Append("\n<size=12><color=#8AA0C0>Watched ").AppendFixed1(t - _tStart).Append(" s. J2 off for the RK4 check.</color></size>");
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

        private static string KindName(SpaceObject o) => o.IsShip ? o.IsHunter ? "HUNTER SHIP" : "SWEEPER SHIP" : o.kind switch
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
