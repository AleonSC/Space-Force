using System;
using NUnit.Framework;
using Orbital.Physics;

namespace Orbital.Tests
{
    public class PhysicsTests
    {
        private static PhysicsConstants K(double j2 = 0) => new PhysicsConstants
        {
            mu = 1.5, earthRadius = 1, reentryRadius = 1.12, j2 = j2, scaleHeight = 0.29, dragStrength = 0.0806,
            earthRotationPeriod = 120, kmPerSecondPerUnit = 8.7
        };

        private static OrbitalElements Orbit(double a, double e, double iDeg, double raan, double argp, double m0, PhysicsConstants k)
        {
            var el = new OrbitalElements { a = a, e = e, i = iDeg * Math.PI / 180, raan = raan, argp = argp, m0 = m0, epoch = 0 };
            el.UpdateRates(k);
            return el;
        }

        [Test]
        public void StateVector_RoundTrip_ReproducesTheOrbit()
        {
            var k = K();
            var rng = new Random(1);
            for (int n = 0; n < 50; n++)
            {
                var el = Orbit(1.3 + rng.NextDouble() * 3, rng.NextDouble() * 0.6, rng.NextDouble() * 170 + 1,
                    rng.NextDouble() * 6, rng.NextDouble() * 6, rng.NextDouble() * 6, k);
                el.StateAt(3.7, k, out Vec3d p, out Vec3d v);
                var back = OrbitalElements.FromState(p, v, 3.7, k);
                Assert.AreEqual(el.a, back.a, 1e-9);
                Assert.AreEqual(el.e, back.e, 1e-9);
                Assert.AreEqual(el.i, back.i, 1e-9);
                for (double t = 3.7; t < 40; t += 6.1)
                    Assert.Less((el.PositionAt(t, k) - back.PositionAt(t, k)).Length, 1e-8, "same trajectory");
            }
        }

        [Test]
        public void KeplerPropagation_MatchesNumericalIntegration()
        {
            // Independent check: brute-force RK4 integration of Newtonian gravity vs the analytic Kepler solver.
            var k = K();
            var el = Orbit(2.2, 0.35, 63, 0.4, 1.1, 2.0, k);
            el.StateAt(0, k, out Vec3d r, out Vec3d v);
            const double h = 0.002;
            double t = 0, end = 2 * el.Period;
            while (t < end - 1e-12)
            {
                double s = Math.Min(h, end - t);
                Vec3d A(Vec3d p) => p * (-k.mu / (p.Length * p.Length * p.Length));
                Vec3d a1 = A(r), v1 = v;
                Vec3d v2 = v + a1 * (s / 2), a2 = A(r + v1 * (s / 2));
                Vec3d v3 = v + a2 * (s / 2), a3 = A(r + v2 * (s / 2));
                Vec3d v4 = v + a3 * s, a4 = A(r + v3 * s);
                r = r + (v1 + v2 * 2 + v3 * 2 + v4) * (s / 6);
                v = v + (a1 + a2 * 2 + a3 * 2 + a4) * (s / 6);
                t += s;
            }
            Assert.Less((el.PositionAt(t, k) - r).Length, 1e-6, "two orbits later the integrator and Kepler agree");
        }

        [Test]
        public void DebugNumberFormatting()
        {
            var b = new Orbital.Core.CharBuffer();
            b.AppendFixed2(1.906).Append(' ').AppendFixed3(-0.0021).Append(' ').AppendSci(-0.39473).Append(' ')
             .AppendSci(3.2e-15).Append(' ').AppendSci(0).Append(' ').AppendSci(9.999);
            Assert.AreEqual("1.91 -0.002 -3.95e-01 3.20e-15 0 1.00e+01", b.ToString());
        }

        [Test]
        public void Orbit_ConservesEnergy_AndClosesAfterOnePeriod()
        {
            var k = K();
            var el = Orbit(2.5, 0.3, 40, 1, 2, 0.5, k);
            el.StateAt(0, k, out Vec3d p0, out Vec3d v0);
            double e0 = v0.SqrLength / 2 - k.mu / p0.Length;
            for (double t = 0; t < el.Period; t += el.Period / 17)
            {
                el.StateAt(t, k, out Vec3d p, out Vec3d v);
                Assert.AreEqual(e0, v.SqrLength / 2 - k.mu / p.Length, 1e-10, "vis-viva energy");
            }
            Assert.Less((el.PositionAt(el.Period, k) - p0).Length, 1e-9);
            Assert.AreEqual(2 * Math.PI * Math.Sqrt(2.5 * 2.5 * 2.5 / k.mu), el.Period, 1e-9, "Kepler's third law");
        }

        [Test]
        public void J2_TurnsPrograde_NodesWest_AndRetrogradeEast()
        {
            var k = K(0.02);
            Assert.Less(Orbit(1.9, 0, 28.5, 0, 0, 0, k).raanDot, 0);
            Assert.Greater(Orbit(1.9, 0, 97.5, 0, 0, 0, k).raanDot, 0);
            Assert.AreEqual(0, Orbit(1.9, 0, 90, 0, 0, 0, k).raanDot, 1e-12, "polar orbits do not precess");
            Assert.Greater(Math.Abs(Orbit(1.9, 0, 28.5, 0, 0, 0, k).raanDot), Math.Abs(Orbit(3.5, 0, 28.5, 0, 0, 0, k).raanDot),
                "precession falls off with altitude");
        }

        [Test]
        public void Drag_CircularisesThenReenters_LowFirst_GeoNever()
        {
            var k = K();
            double Lifetime(double a, double e)
            {
                var el = Orbit(a, e, 30, 0, 0, 0, k);
                double t = 0;
                while (OrbitMath.ApplyDrag(ref el, t, 0.5, 1, k)) { t += 0.5; if (t > 20000) return double.PositiveInfinity; }
                return t;
            }
            double leo = Lifetime(1.9, 0), low = Lifetime(1.6, 0);
            Assert.Less(low, leo, "lower orbits decay faster");
            Assert.Less(leo, 600, "LEO debris clears within minutes");
            Assert.IsTrue(double.IsPositiveInfinity(Lifetime(3.5, 0)), "GEO does not decay");

            var ecc = Orbit(2.2, 0.2, 30, 0, 0, 0, k);
            double ra0 = ecc.Apoapsis, rp0 = ecc.Periapsis;
            for (int s = 0; s < 40; s++) OrbitMath.ApplyDrag(ref ecc, s, 1, 1, k);
            Assert.Greater(ra0 - ecc.Apoapsis, 5 * (rp0 - ecc.Periapsis), "apoapsis comes down first");
        }

        [Test]
        public void Hohmann_TransferArrivesAtTheTargetRadius()
        {
            var k = K();
            OrbitMath.Hohmann(1.6, 3.5, k, out double dv1, out double dv2, out double time);
            Assert.Greater(dv1, 0); Assert.Greater(dv2, 0);
            var el = Orbit(0.5 * (1.6 + 3.5), (3.5 - 1.6) / (3.5 + 1.6), 28.5, 0, 0, 0, k);
            Assert.AreEqual(1.6, el.PositionAt(0, k).Length, 1e-9);
            Assert.AreEqual(3.5, el.PositionAt(time, k).Length, 1e-9);
        }

        [Test]
        public void LaunchPlane_PassesOverTheSite_AndPolarCostsMoreDeltaV()
        {
            var k = K();
            double lat = 28.5 * Math.PI / 180;
            foreach (double incDeg in new[] { 28.5, 53.0, 97.5 })
            {
                double inc = incDeg * Math.PI / 180;
                double lon = 1.234;
                OrbitMath.LaunchPlane(lat, lon, inc, out double raan, out double u0);
                Vec3d site = OrbitMath.SitePosition(lat, lon, 0, k);
                Assert.Less((OrbitMath.PlanePoint(raan, inc, u0, 1) - site).Length, 1e-9, "orbit plane contains the pad");
            }
            double east = OrbitMath.LaunchDeltaV(1.6, 1.9, lat, lat, 0.15, k);
            double polar = OrbitMath.LaunchDeltaV(1.6, 1.9, 97.5 * Math.PI / 180, lat, 0.15, k);
            Assert.Greater(polar, east, "launching against the Earth's rotation costs delta-v");
        }

        [Test]
        public void ClosestApproach_FindsTheMeetingPoint()
        {
            var a0 = new Vec3d(-1, 0, 0); var a1 = new Vec3d(1, 0, 0);
            var b0 = new Vec3d(0, -1, 0.01); var b1 = new Vec3d(0, 1, 0.01);
            double d = OrbitMath.ClosestApproach(a0, a1, b0, b1, 0.1, out double t);
            Assert.AreEqual(0.01, d, 1e-12);
            Assert.AreEqual(0.05, t, 1e-12);
        }

        [Test]
        public void BreakupModel_PowerLaw_AndCatastrophicThreshold()
        {
            Assert.AreEqual(Math.Pow(2, 1.71), BreakupModel.CumulativeCount(500, 1, 1) / BreakupModel.CumulativeCount(500, 2, 1), 1e-9);
            Assert.IsTrue(BreakupModel.IsCatastrophic(500, 1, 10), "1 kg at 10 km/s destroys a 500 kg satellite (100 J/g)");
            Assert.IsFalse(BreakupModel.IsCatastrophic(500, 0.1, 1), "a slow pebble only craters it");
            var k = K();
            var p = new BreakupParams { trackedSize = 1.5, untrackedSize = 0.9, countScale = 1, spreadBoost = 1, maxTrackedFragments = 100 };
            var rng = new Random(3);
            double sumT = 0, sumU = 0;
            for (int n = 0; n < 2000; n++)
            {
                var r = BreakupModel.Collision(500, 1, 1.1, k, p, rng.NextDouble);
                sumT += r.tracked; sumU += r.untracked;
            }
            double expectT = BreakupModel.CumulativeCount(501, 1.5, 1);
            Assert.AreEqual(expectT, sumT / 2000, 0.15);
            Assert.AreEqual(BreakupModel.CumulativeCount(501, 0.9, 1) - expectT, sumU / 2000, 0.25);
        }
    }
}
