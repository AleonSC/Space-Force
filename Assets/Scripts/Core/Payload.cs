namespace Orbital.Core
{
    /// <summary>What a launch carries. Saved as a number: add new ones at the end.</summary>
    public enum Payload
    {
        /// <summary>Earns money.</summary>
        Satellite,
        /// <summary>Shoots at large debris that comes within range of its gun, and destroys what it hits.</summary>
        HunterShip,
        /// <summary>Collects the small debris of its band.</summary>
        SweeperShip
    }

    public static class Payloads
    {
        public const int Count = 3;

        /// <summary>A working ship: it earns nothing, and burns itself up at the end of its life.</summary>
        public static bool IsShip(Payload p) => p != Payload.Satellite;

        public static string Name(Payload p)
        {
            switch (p)
            {
                case Payload.HunterShip: return "Hunter Ship";
                case Payload.SweeperShip: return "Sweeper Ship";
                default: return "Satellite";
            }
        }

        /// <summary>For lists and tags: "SAT", "HUNTER", "SWEEPER".</summary>
        public static string Tag(Payload p)
        {
            switch (p)
            {
                case Payload.HunterShip: return "HUNTER";
                case Payload.SweeperShip: return "SWEEPER";
                default: return "SAT";
            }
        }

        /// <summary>The launch add-ons that make sense for a payload: ships fly alone, and take themselves down.</summary>
        public static int Mods(Payload p, int mods) =>
            IsShip(p) ? mods & ~(int)(LaunchMod.Rideshare | LaunchMod.DeorbitKit) : mods;
    }
}
