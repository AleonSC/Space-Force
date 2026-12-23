using System;
using Orbital.Physics;

namespace Orbital.Core
{
    /// <summary>
    /// An asteroid visiting the Earth. It falls in from deep space on a hyperbola and brakes into <see cref="orbit"/> at
    /// that path's lowest point (<see cref="arrival"/>), usually far beyond GEO. At <see cref="departure"/> it speeds up
    /// again and flies off. While it is in orbit a mining ship can meet it and bring back ore, once.
    /// Not a tracked object: nothing collides with it.
    /// </summary>
    [Serializable]
    public class Asteroid
    {
        public int id;
        public OrbitalElements orbit;
        /// <summary>Diameter in metres.</summary>
        public double diameter;
        /// <summary>When it brakes into orbit, and when it leaves again.</summary>
        public double arrival;
        public double departure;
        /// <summary>Speed on the hyperbola as a multiple of the orbit's speed, where the two meet.</summary>
        public double entryFactor;
        /// <summary>A mining ship has taken its ore: there is nothing left to go for.</summary>
        public bool mined;

        public bool InOrbitAt(double t) => t >= arrival && t < departure;
    }
}
