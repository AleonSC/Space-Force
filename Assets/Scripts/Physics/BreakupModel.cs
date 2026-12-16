using System;

namespace Orbital.Physics
{
    /// <summary>Tunable inputs of the breakup model (from GameConfig).</summary>
    [Serializable]
    public struct BreakupParams
    {
        /// <summary>Smallest fragment the game tracks as an individual object (m).</summary>
        public double trackedSize;
        /// <summary>Smallest fragment counted as (untracked) debris at all (m).</summary>
        public double untrackedSize;
        /// <summary>Overall fragment-count scale (1 = the NASA model).</summary>
        public double countScale;
        /// <summary>Multiplies fragment ejection speeds so a breakup visibly spreads in game time.</summary>
        public double spreadBoost;
        /// <summary>Cap on individually tracked fragments per event (the rest become untracked debris).</summary>
        public int maxTrackedFragments;
    }

    /// <summary>
    /// NASA Standard Breakup Model (Johnson et al. 2001), collision case:
    ///  - catastrophic if the specific energy of the impactor on the target exceeds 40 J/g; then the mass
    ///    involved is both masses, otherwise impactor mass x v^2 (km/s);
    ///  - cumulative number of fragments larger than L (m): N(L) = 0.1 M^0.75 L^-1.71;
    ///  - ejection speed: log10(dv [m/s]) ~ Normal(0.9 chi + 2.9, 0.4), chi = log10(A/m).
    /// </summary>
    public static class BreakupModel
    {
        public const double SizeExponent = 1.71;

        public struct Result
        {
            public bool catastrophic;
            public double massInvolved;
            public int tracked;
            public int untracked;
        }

        public static bool IsCatastrophic(double targetMass, double impactorMass, double vKmS) =>
            0.5 * impactorMass * vKmS * vKmS * 1e6 / (targetMass * 1000.0) >= 40.0; // J / g

        public static double CumulativeCount(double massInvolved, double size, double scale) =>
            scale * 0.1 * Math.Pow(massInvolved, 0.75) * Math.Pow(size, -SizeExponent);

        /// <summary>
        /// Fragment counts for a collision between masses m1 and m2 (kg) at relative speed v (game units).
        /// Fractional expectations are rounded stochastically with <paramref name="rand"/>.
        /// </summary>
        public static Result Collision(double m1, double m2, double vGame, in PhysicsConstants k, in BreakupParams p, Func<double> rand)
        {
            double target = Math.Max(m1, m2), impactor = Math.Min(m1, m2);
            double v = vGame * k.kmPerSecondPerUnit;
            var r = new Result { catastrophic = IsCatastrophic(target, impactor, v) };
            r.massInvolved = r.catastrophic ? m1 + m2 : impactor * v * v;
            double nTracked = CumulativeCount(r.massInvolved, p.trackedSize, p.countScale);
            double nAll = CumulativeCount(r.massInvolved, p.untrackedSize, p.countScale);
            r.tracked = StochasticRound(nTracked, rand);
            r.untracked = StochasticRound(Math.Max(0, nAll - nTracked), rand);
            if (r.tracked > p.maxTrackedFragments)
            {
                r.untracked += r.tracked - p.maxTrackedFragments;
                r.tracked = p.maxTrackedFragments;
            }
            return r;
        }

        /// <summary>Expected number of fragments (tracked + untracked) from a collision, without random rounding.</summary>
        public static double ExpectedFragments(double m1, double m2, double vGame, in PhysicsConstants k, in BreakupParams p)
        {
            double target = Math.Max(m1, m2), impactor = Math.Min(m1, m2);
            double v = vGame * k.kmPerSecondPerUnit;
            double mass = IsCatastrophic(target, impactor, v) ? m1 + m2 : impactor * v * v;
            return CumulativeCount(mass, p.untrackedSize, p.countScale);
        }

        /// <summary>Size (m) of a tracked fragment, drawn from the power law above the tracking threshold.</summary>
        public static double SampleSize(in BreakupParams p, double maxSize, Func<double> rand)
        {
            double u = Math.Max(1e-6, rand());
            double L = p.trackedSize * Math.Pow(u, -1.0 / SizeExponent);
            return Math.Min(L, Math.Max(p.trackedSize, maxSize));
        }

        /// <summary>Fragment mass (kg) from its characteristic length (SBM density/size relation).</summary>
        public static double MassFromSize(double L) => 48.66 * Math.Pow(L, 2.26);

        public static double AreaFromSize(double L) => 0.556945 * Math.Pow(L, 2.0047077);

        /// <summary>Ejection speed in game units for a fragment of size L.</summary>
        public static double SampleDeltaV(double L, in PhysicsConstants k, in BreakupParams p, Func<double> rand)
        {
            double chi = Math.Log10(AreaFromSize(L) / MassFromSize(L));
            double mean = 0.9 * chi + 2.9;
            double log = mean + 0.4 * Normal(rand);
            double mps = Math.Pow(10, log);
            return mps / 1000.0 / k.kmPerSecondPerUnit * p.spreadBoost;
        }

        /// <summary>Random unit vector (uniform on the sphere).</summary>
        public static Vec3d RandomDirection(Func<double> rand)
        {
            double z = 2 * rand() - 1;
            double t = 2 * Math.PI * rand();
            double s = Math.Sqrt(Math.Max(0, 1 - z * z));
            return new Vec3d(s * Math.Cos(t), s * Math.Sin(t), z);
        }

        public static int StochasticRound(double x, Func<double> rand)
        {
            int n = (int)Math.Floor(x);
            return rand() < x - n ? n + 1 : n;
        }

        private static double Normal(Func<double> rand)
        {
            double u1 = Math.Max(1e-12, rand()), u2 = rand();
            return Math.Sqrt(-2 * Math.Log(u1)) * Math.Cos(2 * Math.PI * u2);
        }
    }
}
