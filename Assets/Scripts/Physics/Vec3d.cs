using System;

namespace Orbital.Physics
{
    /// <summary>Double-precision 3D vector for the orbital core (no UnityEngine). Z is the north pole axis.</summary>
    [Serializable]
    public struct Vec3d
    {
        public double x, y, z;

        public Vec3d(double x, double y, double z) { this.x = x; this.y = y; this.z = z; }

        public static readonly Vec3d Zero = new Vec3d(0, 0, 0);
        public static readonly Vec3d UnitX = new Vec3d(1, 0, 0);
        public static readonly Vec3d UnitZ = new Vec3d(0, 0, 1);

        public double SqrLength => x * x + y * y + z * z;
        public double Length => Math.Sqrt(SqrLength);
        public Vec3d Normalized { get { double l = Length; return l > 1e-15 ? this / l : Zero; } }

        public static Vec3d operator +(Vec3d a, Vec3d b) => new Vec3d(a.x + b.x, a.y + b.y, a.z + b.z);
        public static Vec3d operator -(Vec3d a, Vec3d b) => new Vec3d(a.x - b.x, a.y - b.y, a.z - b.z);
        public static Vec3d operator -(Vec3d a) => new Vec3d(-a.x, -a.y, -a.z);
        public static Vec3d operator *(Vec3d a, double s) => new Vec3d(a.x * s, a.y * s, a.z * s);
        public static Vec3d operator *(double s, Vec3d a) => new Vec3d(a.x * s, a.y * s, a.z * s);
        public static Vec3d operator /(Vec3d a, double s) => new Vec3d(a.x / s, a.y / s, a.z / s);

        public static double Dot(Vec3d a, Vec3d b) => a.x * b.x + a.y * b.y + a.z * b.z;
        public static Vec3d Cross(Vec3d a, Vec3d b) =>
            new Vec3d(a.y * b.z - a.z * b.y, a.z * b.x - a.x * b.z, a.x * b.y - a.y * b.x);

        /// <summary>Any unit vector perpendicular to <paramref name="v"/>.</summary>
        public static Vec3d AnyPerpendicular(Vec3d v)
        {
            Vec3d other = Math.Abs(v.z) < 0.9 ? UnitZ : UnitX;
            return Cross(v, other).Normalized;
        }

        public override string ToString() => $"({x:F4}, {y:F4}, {z:F4})";
    }
}
