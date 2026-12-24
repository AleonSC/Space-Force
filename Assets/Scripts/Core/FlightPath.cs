using System;
using Orbital.Physics;

namespace Orbital.Core
{
    /// <summary>
    /// Where a tracked object will be over the next seconds: one position per tick, in a ring buffer that all objects
    /// share the indexing of. Worked out by SimulationService (Warnings); never saved.
    /// </summary>
    public sealed class FlightPath
    {
        public Vec3d[] at = Array.Empty<Vec3d>();
        /// <summary>The orbit as it will be at the end of the path.</summary>
        public OrbitalElements orbit;
        public double stationAt;
        /// <summary>What it was worked out for: if the object changes, the path no longer holds.</summary>
        public ObjectKind kind;
        public double ballistic;
        /// <summary>It burns up before the end.</summary>
        public bool down;
        /// <summary>Just worked out anew: hits found on the old path are void.</summary>
        public bool fresh;
        /// <summary>The threat the player has been warned of (its id).</summary>
        public int warnedOf;

        /// <summary>The object, now at <paramref name="position"/>, is where the path said it would be.</summary>
        public bool Fits(SpaceObject o, Vec3d position, int slot) =>
            o.kind == kind && o.ballistic == ballistic && (at[slot] - position).SqrLength < 1e-16;
    }
}
