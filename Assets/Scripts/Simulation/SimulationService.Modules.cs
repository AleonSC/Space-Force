using System;
using Orbital.Core;

namespace Orbital.Simulation
{
    /// <summary>
    /// Satellite modules (energy shield, solar panels, ion drive): fitted to satellites in orbit from the satellite
    /// tracker, or to new ones through the launch loadout. A shield that is on burns lifespan faster; solar panels
    /// and the ion drive slow it down again.
    /// </summary>
    public sealed partial class SimulationService
    {
        private double[] _moduleBase = Array.Empty<double>();

        /// <summary>Lifespan used per second by a satellite with <paramref name="mods"/>, shield on (1 = normal).</summary>
        public double GetDrain(int mods) => GetDrain(mods, LaunchMods.Has(mods, LaunchMod.Shield));

        /// <summary>Lifespan this satellite uses per second right now (1 = normal).</summary>
        public double GetDrain(SpaceObject o) => GetDrain(o.mods, o.ShieldOn);

        private double GetDrain(int mods, bool shieldOn)
        {
            double drain = shieldOn ? Config.shieldDrain : 1;
            if (LaunchMods.Has(mods, LaunchMod.SolarPanels)) drain *= Config.solarPanelsDrain;
            if (LaunchMods.Has(mods, LaunchMod.IonDrive)) drain *= Config.ionDriveDrain;
            return drain > 0.01 ? drain : 0.01;
        }

        /// <summary>Seconds until the satellite's end of life if its modules stay as they are.</summary>
        public double GetLifeLeft(SpaceObject o) => Math.Max(0, o.expiry - State.simTime) / GetDrain(o);

        /// <summary>Share of the satellite's lifespan that is left (0..1).</summary>
        public double GetLifeFraction(SpaceObject o)
        {
            double full = FullLifespan(o);
            return full > 0 ? Math.Max(0, Math.Min(1, (o.expiry - State.simTime) / full)) : 0;
        }

        private double FullLifespan(SpaceObject o) => o.lifespan > 0 ? o.lifespan : GetSatelliteLifespan(o.shell, o.mods); // older saves

        /// <summary>
        /// Price of fitting a module to a satellite in orbit: what the same module adds to a launch now (one launch
        /// carries several smallsats on a rideshare, so each of those pays its share).
        /// </summary>
        public double GetModuleCost(SpaceObject o, LaunchMod mod) => ModuleCost(o, mod, GetLaunchCost(o.shell, o.family, 0));

        private double ModuleCost(SpaceObject o, LaunchMod mod, double launchCost) =>
            launchCost * Config.LaunchModCost(mod) * ModuleSize(o.mods);

        /// <summary>Rideshare smallsats carry smaller, cheaper modules.</summary>
        private double ModuleSize(int mods) => LaunchMods.Has(mods, LaunchMod.Rideshare) ? Config.rideshareLifespan : 1;

        /// <summary>
        /// Uses a module on one satellite: fits it if it is missing (paid), or switches a fitted shield on or off
        /// (free). False if nothing changed: not a satellite, not enough money, or already fitted.
        /// </summary>
        public bool UseModule(int satelliteId, LaunchMod mod)
        {
            if (!LaunchMods.IsModule(mod) || !TryGetObject(satelliteId, out var o) || o.kind != ObjectKind.Satellite) return false;
            if (LaunchMods.Has(o.mods, mod))
            {
                if (mod != LaunchMod.Shield) return false;
                o.shieldOff = !o.shieldOff;
                return true;
            }
            double cost = GetModuleCost(o, mod);
            if (State.money < cost) return false;
            State.money -= cost;
            Fit(o, mod);
            Push(SimEventType.ModuleFitted, o.shell, cost, 1, (int)mod, o.id, 0, o.orbit.PositionAt(State.simTime, _k));
            return true;
        }

        private static void Fit(SpaceObject o, LaunchMod mod)
        {
            o.mods |= (int)mod;
            if (mod == LaunchMod.Shield) o.shieldOff = false;
        }

        // ------------------------------------------------------------------ whole fleet

        private bool InFleet(SpaceObject o, int shell) => o.kind == ObjectKind.Satellite && (shell < 0 || o.shell == shell);

        /// <summary>Price of fitting a module to every satellite in <paramref name="shell"/> (-1 = every band) that
        /// lacks it, and how many those are.</summary>
        public double GetFleetModuleCost(int shell, LaunchMod mod, out int missing)
        {
            // One launch price per band and plane: they are the same for every satellite there.
            int n = State.shells.Length * _familyCount;
            if (_moduleBase.Length != n) _moduleBase = new double[n];
            Array.Clear(_moduleBase, 0, n);
            missing = 0;
            double sum = 0;
            foreach (var o in State.objects)
            {
                if (!InFleet(o, shell) || LaunchMods.Has(o.mods, mod)) continue;
                int at = o.shell * _familyCount + o.family;
                if (_moduleBase[at] <= 0) _moduleBase[at] = GetLaunchCost(o.shell, o.family, 0);
                sum += ModuleCost(o, mod, _moduleBase[at]);
                missing++;
            }
            return sum;
        }

        /// <summary>Fits a module to every satellite in <paramref name="shell"/> (-1 = every band) that lacks it. All or
        /// nothing: false if there is nothing to fit or not enough money.</summary>
        public bool FitFleet(int shell, LaunchMod mod)
        {
            if (!LaunchMods.IsModule(mod)) return false;
            double cost = GetFleetModuleCost(shell, mod, out int missing);
            if (missing == 0 || State.money < cost) return false;
            State.money -= cost;
            foreach (var o in State.objects)
                if (InFleet(o, shell) && !LaunchMods.Has(o.mods, mod)) Fit(o, mod);
            Push(SimEventType.ModuleFitted, shell, cost, missing, (int)mod);
            return true;
        }

        /// <summary>How many satellites in <paramref name="shell"/> (-1 = every band) carry a shield, and how many are on.</summary>
        public int CountShields(int shell, out int on)
        {
            int fitted = 0;
            on = 0;
            foreach (var o in State.objects)
            {
                if (!InFleet(o, shell) || !LaunchMods.Has(o.mods, LaunchMod.Shield)) continue;
                fitted++;
                if (o.ShieldOn) on++;
            }
            return fitted;
        }

        /// <summary>Switches every fitted shield in <paramref name="shell"/> (-1 = every band) on or off.</summary>
        public void SetFleetShields(int shell, bool on)
        {
            foreach (var o in State.objects)
                if (InFleet(o, shell) && LaunchMods.Has(o.mods, LaunchMod.Shield)) o.shieldOff = !on;
        }
    }
}
