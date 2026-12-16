using System;
using Orbital.Physics;

namespace Orbital.Core
{
    /// <summary>
    /// A small asteroid captured into Earth orbit: a target for recovery missions. It falls in on a hyperbolic
    /// path, is captured at <see cref="arrival"/> (the periapsis of that path, which is where its <see cref="orbit"/>
    /// starts) and leaves again at <see cref="departure"/>. Recovering it pays <see cref="reward"/>.
    /// Not a tracked object: it does not collide with debris and only recovery ships interact with it.
    /// </summary>
    [Serializable]
    public class Asteroid
    {
        public int id;
        public OrbitalElements orbit;
        /// <summary>Capture time: before it the asteroid is still falling in and cannot be met.</summary>
        public double arrival;
        public double departure;
        public double reward;
        /// <summary>Entry speed as a multiple of the orbit's speed at capture (for the fall-in animation, > sqrt 2).</summary>
        public double entryFactor;

        public bool InOrbitAt(double t) => t >= arrival && t < departure;
    }
}
