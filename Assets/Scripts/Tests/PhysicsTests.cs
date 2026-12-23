using System;
using NUnit.Framework;
using Orbital.Physics;

namespace Orbital.Tests
{
    public class PhysicsTests
    {
        private static PhysicsConstants K(double j2 = 0)
        {
            var k = PhysicsConstants.RealEarth(138);
            k.j2 = j2;
            k.reentryRadius = 1.02;
            k.dragStrength = 2.1e10;
            return k;
        }

        private const double Deg = Math.PI / 180;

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
        public void Constants_AreTheRealEarth()
        {
            var k = PhysicsConstants.RealEarth(138);
            double real = PhysicsConstants.SiderealDaySeconds / 138; // real seconds per game second
            double Hours(double r) => OrbitMath.Period(r, k) * real / 3600;
            double KmS(double r) => OrbitMath.CircularSpeed(r, k) * k.kmPerSecondPerUnit;
            double Radius(double km) => 1 + km / PhysicsConstants.EarthRadiusKm;
            Assert.AreEqual(92.4 / 60, Hours(Radius(400)), 0.01, "the ISS goes round in 92 minutes");
            Assert.AreEqual(7.67, KmS(Radius(400)), 0.01, "at 7.67 km/s");
            Assert.AreEqual(11.967, Hours(Radius(20182)), 0.01, "GPS: twice a sidereal day");
            Assert.AreEqual(23.934, Hours(Radius(35786)), 0.01, "GEO: once a sidereal day");
            Assert.AreEqual(3.07, KmS(Radius(35786)), 0.01);
            Assert.AreEqual(11.19, Math.Sqrt(2 * k.mu) * k.kmPerSecondPerUnit, 0.02, "escape speed from the surface");
        }

        [Test]
        public void SunSynchronousOrbit_TurnsOncePerYear()
        {
            var k = PhysicsConstants.RealEarth(138);
            double DegPerDay(double km, double inc) =>
                Orbit(1 + km / PhysicsConstants.EarthRadiusKm, 0, inc, 0, 0, 0, k).raanDot * 138 * (86400 / PhysicsConstants.SiderealDaySeconds) / Deg;
            Assert.AreEqual(360 / 365.24, DegPerDay(765, 98.45), 0.01, "a 765 km orbit at 98.45 degrees keeps up with the Sun");
            Assert.AreEqual(-5.0, DegPerDay(400, 51.6), 0.05, "the ISS's orbit turns 5 degrees west a day");
        }

        [Test]
        public void Atmosphere_MatchesTheReferenceTable()
        {
            Assert.AreEqual(3.725e-12, Atmosphere.Density(400), 1e-15);
            Assert.AreEqual(6.967e-13, Atmosphere.Density(500), 1e-16);
            Assert.AreEqual(3.019e-15, Atmosphere.Density(1000), 1e-18);
            Assert.AreEqual(1.225, Atmosphere.Density(0), 1e-9, "sea level");
            for (double km = 1; km < 2100; km += 1)
                Assert.Less(Atmosphere.Density(km), Atmosphere.Density(km - 1), "thinner with height, at " + km);
            Assert.AreEqual(0, Atmosphere.Density(20200), "nothing left at GPS height");
        }

        [Test]
        public void Ascent_ReachesOrbit_InEveryDirection()
        {
            const double lat = 28.5 * Deg, rp = 1.06;
            double orbitSpeed = Math.Sqrt(PhysicsConstants.EarthMuKm / (rp * PhysicsConstants.EarthRadiusKm));
            foreach (double inc in new[] { 28.5, 28.6, 33, 45, 53, 63.4, 75, 90, 98.5, 110, 130, 151.4 })
                foreach (bool north in new[] { true, false })
                {
                    string which = inc + " degrees, " + (north ? "north" : "south");
                    var climb = new AscentProfile(lat, inc * Deg, north, rp);
                    Assert.Less(climb.Miss, 1e-3, "solved: " + which);
                    climb.At(AscentProfile.BurnTime, out Vec3d r, out Vec3d v, out _);
                    Assert.AreEqual(rp, r.Length, 1e-12, which);
                    Assert.AreEqual(orbitSpeed, v.Length, 1e-9, which);
                    Assert.AreEqual(0, Vec3d.Dot(r, v), 1e-9, "level flight: " + which);
                    Assert.AreEqual(inc * Deg, Math.Acos(Vec3d.Cross(r, v).Normalized.z), 1e-9, which);
                    for (double t = 0; t <= AscentProfile.BurnTime; t += 2.5)
                    {
                        climb.At(t, out r, out _, out _);
                        Assert.Greater(r.Length, 1 - 1e-9, "above ground at " + t + " s: " + which);
                        Assert.Less(climb.AccelerationG(t), 6, "bearable: " + which);
                    }
                }
        }

        [Test]
        public void Ascent_ObeysNewton_AndLooksLikeARealLaunch()
        {
            // Independent check: take the flown path, work out its acceleration from positions alone, remove gravity and
            // air drag, and what is left must be the engines' push.
            const double lat = 28.5 * Deg, km = PhysicsConstants.EarthRadiusKm, g = 9.80665e-3;
            var climb = new AscentProfile(lat, 53 * Deg, true, 1.06);
            foreach (double t in new[] { 40.0, 60, 90, 120, 200, 300, 400, 500 })
            {
                climb.At(t - 5, out Vec3d r0, out _, out _);
                climb.At(t, out Vec3d r, out Vec3d v, out _);
                climb.At(t + 5, out Vec3d r2, out _, out _);
                Vec3d a = (r2 - r * 2 + r0) * (km / 25), gravity = r * (-PhysicsConstants.EarthMuKm / (km * km * Math.Pow(r.Length, 3)));
                double push = (a - gravity).Length / g, drag = 0;
                double speed = AscentProfile.GroundSpeed(r, v);
                if (t < AscentProfile.BoosterTime) // side boosters on: drag area over mass as in AscentProfile
                    drag = 0.5 * Atmosphere.Density(PhysicsConstants.AltitudeKm(r.Length)) * 1e9 * speed * speed * 2e-11 / (1 - 1.4 * g / 2.9 * t) / g;
                Assert.AreEqual(climb.AccelerationG(t), push + drag, 0.03 * climb.AccelerationG(t), "at " + t + " s");
            }
            climb.At(60, out Vec3d p, out Vec3d u, out _);
            Assert.That(PhysicsConstants.AltitudeKm(p.Length), Is.InRange(6.0, 15.0), "a minute up");
            climb.At(AscentProfile.BoosterTime, out p, out u, out _);
            Assert.That(PhysicsConstants.AltitudeKm(p.Length), Is.InRange(50.0, 100.0), "side boosters drop");
            Assert.That(AscentProfile.GroundSpeed(p, u), Is.InRange(1.8, 3.0));
            Assert.That(climb.DeltaV, Is.InRange(9.3, 9.9), "real rockets need 9.3 to 10 km/s");
            Assert.That(climb.ImpactTime, Is.InRange(300.0, 1000.0), "side boosters hit the sea");
            Assert.AreEqual(1, climb.SideBoosterAt(climb.ImpactTime).Length, 2e-3);
            climb.At(AscentProfile.BoosterTime, out p, out _, out _);
            Assert.Less((climb.SideBoosterAt(AscentProfile.BoosterTime) - p).Length, 1e-12, "they fall from where they let go");
        }

        [Test]
        public void Return_LandsOnThePad_FromEveryOrbit()
        {
            const double lat = 28.5 * Deg, rp = 1.06, spin = 2 * Math.PI / PhysicsConstants.SiderealDaySeconds;
            foreach (double inc in new[] { 28.5, 40, 53, 75, 98.5, 151 })
                foreach (double coast in new[] { 0.0, 1100, 3900 })
                {
                    string which = inc + " degrees, coast " + coast;
                    var home = new ReturnProfile(lat, inc * Deg, true, coast, rp, PhysicsConstants.EarthJ2);
                    Assert.Less(home.Miss, 0.05, "km, solved: " + which);
                    Assert.GreaterOrEqual(home.BurnTime, home.ReleaseTime, which);
                    Assert.Less(home.LandTime - home.ReleaseTime, 90000, "home within about a day: " + which);
                    home.At(home.LandTime, out Vec3d r, out _, out _, out _);
                    double angle = spin * home.LandTime;
                    var pad = new Vec3d(Math.Cos(lat) * Math.Cos(angle), Math.Cos(lat) * Math.Sin(angle), Math.Sin(lat));
                    Assert.Less((r - pad).Length, 1e-6, "touches down on the pad: " + which);
                    Assert.Less(home.TouchdownSpeed, 0.1, "no faster than an airliner: " + which);
                    Assert.That(home.SinkRate, Is.InRange(0.0, 0.004), "softly: " + which);
                    for (double t = home.BurnTime; t < home.LandTime; t += 10)
                    {
                        home.At(t, out r, out _, out Vec3d nose, out Vec3d back);
                        Assert.Greater(r.Length, 1, "above ground at " + t + ": " + which);
                        Assert.AreEqual(1, nose.Length, 1e-6);
                        Assert.AreEqual(0, Vec3d.Dot(nose, back), 1e-6);
                    }
                }
        }

        [Test]
        public void Return_IsFlownByGravityAndAirAlone()
        {
            // Independent check: take the flown path, work out its acceleration from positions alone and remove gravity.
            // What is left after the braking burn must be air: it only ever takes energy, and gives no more lift than the wings can.
            const double km = PhysicsConstants.EarthRadiusKm, g = 9.80665e-3, spin = 2 * Math.PI / PhysicsConstants.SiderealDaySeconds;
            var home = new ReturnProfile(28.5 * Deg, 53 * Deg, true, 0, 1.06, PhysicsConstants.EarthJ2);
            double hottest = 0, hottestAt = 0, most = 0, last = double.MaxValue;
            int inAir = 0;
            for (double t = home.BurnTime + ReturnProfile.BurnLength + 40; t < home.LandTime - 400; t += 4)
            {
                home.At(t - 4, out Vec3d r0, out _, out _, out _);
                home.At(t, out Vec3d r, out Vec3d v, out _, out _);
                home.At(t + 4, out Vec3d r2, out _, out _, out _);
                Vec3d air = (r2 - r * 2 + r0) * (km / 16) + r * (PhysicsConstants.EarthMuKm / (km * km * Math.Pow(r.Length, 3)));
                Vec3d wind = v - new Vec3d(-r.y, r.x, 0) * (spin * km);
                double push = air.Length / g, along = Vec3d.Dot(air, wind.Normalized) / g;
                double altitude = PhysicsConstants.AltitudeKm(r.Length);
                // Energy as seen from the turning Earth: gravity cannot change it, air only lowers it.
                double energy = 0.5 * wind.SqrLength - PhysicsConstants.EarthMuKm / (km * r.Length) - 0.5 * spin * spin * km * km * (r.x * r.x + r.y * r.y);
                Assert.Less(energy, last + 1e-5, "no free energy at " + t);
                last = energy;
                if (altitude > 150) Assert.Less(push, 0.002, "free fall up there, at " + t);
                most = Math.Max(most, push);
                double glow = home.Glow(t);
                if (glow > hottest) { hottest = glow; hottestAt = altitude; }
                if (push < 0.1) continue;
                inAir++;
                Assert.Less(along, 0, "drag, at " + t);
                double ratio = Math.Sqrt(Math.Max(0, push * push - along * along)) / -along;
                Assert.Less(ratio, (wind.Length > 1.5 ? ReturnProfile.FastGlide : ReturnProfile.SlowGlide) * 1.05, "lift/drag at " + t);
            }
            Assert.Greater(inAir, 500, "a long glide");
            Assert.That(most, Is.InRange(1.0, 3.0), "g: as gentle as the Shuttle");
            Assert.That(hottestAt, Is.InRange(60.0, 85.0), "km: hottest where the Shuttle was");
        }

        [Test]
        public void Drag_LowFirst_GeoNever_AndApoapsisComesDownFirst()
        {
            var k = K();
            double Lifetime(double a, double e)
            {
                var el = Orbit(a, e, 30, 0, 0, 0, k);
                double t = 0;
                while (OrbitMath.ApplyDrag(ref el, t, 0.25, 1, k)) { t += 0.25; if (t > 20000) return double.PositiveInfinity; }
                return t;
            }
            Assert.Less(Lifetime(1.08, 0), Lifetime(1.12, 0) / 2, "lower orbits decay much faster");
            Assert.Less(Lifetime(1.12, 0), 120, "LEO debris clears within minutes");
            Assert.IsTrue(double.IsPositiveInfinity(Lifetime(4.17, 0)), "MEO does not decay");

            var ecc = Orbit(1.3, 0.17, 30, 0, 0, 0, k);
            double ra0 = ecc.Apoapsis, rp0 = ecc.Periapsis;
            for (int s = 0; s < 40; s++) OrbitMath.ApplyDrag(ref ecc, s * 0.1, 0.1, 1, k);
            Assert.Greater(ra0 - ecc.Apoapsis, 0.01);
            Assert.Greater(ra0 - ecc.Apoapsis, 10 * (rp0 - ecc.Periapsis), "apoapsis comes down first");
        }

        [Test]
        public void DragRates_MatchNumericalIntegration()
        {
            // Independent check: fly two orbits with the drag force itself and compare with the orbit-averaged rates.
            var k = K();
            k.dragStrength *= 1e-3; // gentle, so the orbit hardly changes while it is averaged
            foreach (var (a, e) in new[] { (1.09, 0.0), (1.10, 0.02), (1.3, 0.2), (3.0, 0.64) })
            {
                var el = Orbit(a, e, 50, 0.3, 0.7, Math.PI, k);
                el.StateAt(0, k, out Vec3d r, out Vec3d v);
                Vec3d A(Vec3d p, Vec3d u)
                {
                    double d = p.Length;
                    return p * (-k.mu / (d * d * d)) - u * (0.5 * k.dragStrength * OrbitMath.Density(d) * u.Length);
                }
                int n = 40000;
                double h = 2 * el.Period / n;
                for (int s = 0; s < n; s++)
                {
                    Vec3d a1 = A(r, v), v1 = v;
                    Vec3d v2 = v + a1 * (h / 2), a2 = A(r + v1 * (h / 2), v2);
                    Vec3d v3 = v + a2 * (h / 2), a3 = A(r + v2 * (h / 2), v3);
                    Vec3d v4 = v + a3 * h, a4 = A(r + v3 * h, v4);
                    r = r + (v1 + v2 * 2 + v3 * 2 + v4) * (h / 6);
                    v = v + (a1 + a2 * 2 + a3 * 2 + a4) * (h / 6);
                }
                var after = OrbitalElements.FromState(r, v, n * h, k);
                OrbitMath.DragRates(a, e, 1, k, out double da, out double de);
                Assert.AreEqual(after.a - a, da * n * h, 0.03 * Math.Abs(after.a - a), "size of the orbit, e = " + e);
                if (e > 0) Assert.AreEqual(after.e - e, de * n * h, 0.05 * Math.Abs(after.e - e), "its shape, e = " + e);
            }
        }

        [Test]
        public void Kepler_SolvesVeryStretchedOrbits()
        {
            foreach (double e in new[] { 0.0, 0.5, 0.9, 0.95, 0.98 })
                for (double E = -3.1; E <= 3.1; E += 0.05)
                    Assert.AreEqual(E, Kepler.SolveEccentric(E - e * Math.Sin(E), e), 1e-7, "e = " + e);
        }

        [Test]
        public void Hohmann_TransferArrivesAtTheTargetRadius()
        {
            var k = K();
            OrbitMath.Hohmann(1.6, 3.5, k, out double dv1, out double dv2, out double time);
            Assert.Greater(dv1, 0); Assert.Greater(dv2, 0);
            OrbitMath.Hohmann(1 + 300 / PhysicsConstants.EarthRadiusKm, 1 + 35786 / PhysicsConstants.EarthRadiusKm, k, out double up, out double round, out _);
            Assert.AreEqual(3.89, (up + round) * k.kmPerSecondPerUnit, 0.02, "300 km to GEO takes 3.9 km/s, as in the textbooks");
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
