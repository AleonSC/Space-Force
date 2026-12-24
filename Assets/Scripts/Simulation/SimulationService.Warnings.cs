using System;
using System.Collections.Generic;
using Orbital.Core;
using Orbital.Physics;

namespace Orbital.Simulation
{
    /// <summary>A satellite and the large object that will hit it unless something is done.</summary>
    public struct CollisionWarning
    {
        public SpaceObject satellite, threat;
        /// <summary>Simulated time of the hit.</summary>
        public double time;
    }

    /// <summary>
    /// Collision warnings. Every tracked object is flown <see cref="GameConfig.warningTime"/> seconds ahead, tick by tick,
    /// exactly as the simulation will move it, so a hit on a satellite is known that long before it happens (less only for
    /// the pieces of a fresh crash). The player, or Collision Avoidance, can then move the satellite, put its shield up,
    /// or pull the debris down.
    /// </summary>
    public sealed partial class SimulationService
    {
        private readonly List<CollisionWarning> _hits = new List<CollisionWarning>();         // every hit ahead, soonest first
        private readonly List<CollisionWarning> _warnings = new List<CollisionWarning>();     // those that will really happen
        private readonly List<int> _fresh = new List<int>();
        private readonly Stack<FlightPath> _sparePaths = new Stack<FlightPath>();
        private readonly Dictionary<(int, int, int), int> _aheadHead = new Dictionary<(int, int, int), int>(); // debris by grid cell
        private int[] _aheadNext = Array.Empty<int>();
        private double[] _slotTime = Array.Empty<double>(); // ring buffer of tick times: _slot is now
        private int _slot;
        private bool _pathsValid;
        private double _closingPerTick; // no two objects close in on each other faster than this

        /// <summary>Satellites that will be hit by something large, soonest first.</summary>
        public IReadOnlyList<CollisionWarning> Warnings => _warnings;

        /// <summary>Seconds until Collision Avoidance can move another satellite (0 = ready).</summary>
        public double AutoDodgeWait => Math.Max(0, State.autoDodgeReadyAt - State.simTime);

        /// <summary>Lifespan (seconds, normal drain) that moving a satellite out of the way costs.</summary>
        public double GetDodgeCost(SpaceObject o) => Config.dodgeLifeCost * FullLifespan(o);

        /// <summary>The satellite has the lifespan left for a dodge.</summary>
        public bool CanDodge(SpaceObject o) => o.kind == ObjectKind.Satellite && o.expiry - State.simTime > GetDodgeCost(o);

        /// <summary>Price of pulling down one large object at once: a share of what a launch there costs.</summary>
        public double GetPullDownCost(SpaceObject o) => Config.pullDownCost * GetLaunchCost(o.shell, o.family, 0);

        /// <summary>False for debris that is already falling.</summary>
        public bool CanPullDown(SpaceObject o) => o.IsDebris && Capturable(o);

        /// <summary>
        /// Moves a satellite out of the way of everything it would hit: a small burn puts it on a slightly longer or
        /// shorter orbit, and one turn later a second one makes the orbit round again. Costs lifespan. False if it cannot
        /// (too little life left), or if it is too late to get clear.
        /// </summary>
        public bool Dodge(int satelliteId)
        {
            int i = IndexOf(satelliteId);
            if (i < 0 || !CanDodge(State.objects[i]) || !_pathsValid) return false;
            var o = State.objects[i];
            if (!PlanDodge(o, out var path, out var orbit, out double stationAt)) return false;
            o.expiry -= GetDodgeCost(o);
            o.orbit = orbit;
            o.stationAt = stationAt;
            DropPath(o);
            o.path = path;
            _fresh.Clear();
            _fresh.Add(i);
            Rescan();
            Push(SimEventType.Dodge, o.shell, 1, 0, 0, o.id, 0, _pos[i]);
            return true;
        }

        /// <summary>Pulls a large piece of debris down into the atmosphere at once (<see cref="GetPullDownCost"/>).</summary>
        public bool PullDown(int objectId)
        {
            int i = IndexOf(objectId);
            if (i < 0 || !CanPullDown(State.objects[i])) return false;
            double cost = GetPullDownCost(State.objects[i]);
            if (State.money < cost) return false;
            State.money -= cost;
            Deorbit(i);
            if (!_pathsValid) return true;
            Trace(State.objects[i], i);
            _fresh.Clear();
            _fresh.Add(i);
            Rescan();
            return true;
        }

        // ------------------------------------------------------------------ every tick

        private int Slot(int step) => (_slot + step) % _slotTime.Length;

        /// <summary>Flies every object one tick further ahead and looks for new hits there.</summary>
        private void UpdateWarnings(double now)
        {
            int steps = (int)Math.Round(Config.warningTime / TickInterval);
            if (steps < 1) return;
            var list = State.objects;
            if (!_pathsValid || _slotTime.Length != steps + 1 || _slotTime[Slot(1)] != now)
            {
                // First tick, or time has jumped: start over.
                if (_slotTime.Length != steps + 1) _slotTime = new double[steps + 1];
                _slot = 0;
                _slotTime[0] = now;
                for (int k = 1; k <= steps; k++) _slotTime[k] = _slotTime[k - 1] + TickInterval;
                foreach (var o in list) DropPath(o);
                _closingPerTick = 2 * Math.Sqrt(2 * _k.mu / _k.earthRadius) * TickInterval;
                _hits.Clear();
                _pathsValid = true;
            }
            else
            {
                _slot = Slot(1);
                _slotTime[Slot(steps)] = _slotTime[Slot(steps - 1)] + TickInterval;
            }

            _fresh.Clear();
            for (int i = 0; i < list.Count; i++)
            {
                var o = list[i];
                if (o.kind == ObjectKind.Rocket) { DropPath(o); continue; }
                if (o.path != null && o.path.Fits(o, _pos[i], _slot)) FlyOn(o.path, Slot(steps));
                else
                {
                    // New, or moved by something that could not be foreseen: a dodge, cleanup, the end of its life.
                    Trace(o, i);
                    _fresh.Add(i);
                }
            }

            ScanAhead(steps);
            Rescan();

            if (Mods.autoDodgesPerMinute <= 0 || now < State.autoDodgeReadyAt) return;
            for (int w = 0; w < _warnings.Count; w++)
            {
                if (!Dodge(_warnings[w].satellite.id)) continue;
                State.autoDodgeReadyAt = now + 60 / Mods.autoDodgesPerMinute;
                break;
            }
        }

        /// <summary>Looks for hits in everybody's newest step (<see cref="Rescan"/> checks fresh paths all the way). A grid of
        /// cells no pair can cross in one tick leaves only the debris around each satellite.</summary>
        private void ScanAhead(int step)
        {
            var list = State.objects;
            int slot = Slot(step);
            double radius = 0;
            foreach (var o in list) radius = Math.Max(radius, o.radius);
            double cell = _closingPerTick + 2 * radius * Math.Max(1, Config.satelliteReach);
            _aheadHead.Clear();
            if (_aheadNext.Length < list.Count) _aheadNext = new int[Math.Max(list.Count, _aheadNext.Length * 2)];
            for (int j = 0; j < list.Count; j++)
            {
                if (!list[j].IsDebris) continue;
                Vec3d p = list[j].path.at[slot];
                if (double.IsNaN(p.x)) continue; // burned up by then
                var key = ((int)Math.Floor(p.x / cell), (int)Math.Floor(p.y / cell), (int)Math.Floor(p.z / cell));
                _aheadNext[j] = _aheadHead.TryGetValue(key, out int head) ? head : -1;
                _aheadHead[key] = j;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (list[i].kind != ObjectKind.Satellite) continue;
                Vec3d p = list[i].path.at[slot];
                int x = (int)Math.Floor(p.x / cell), y = (int)Math.Floor(p.y / cell), z = (int)Math.Floor(p.z / cell);
                for (int dx = -1; dx <= 1; dx++)
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dz = -1; dz <= 1; dz++)
                        {
                            if (!_aheadHead.TryGetValue((x + dx, y + dy, z + dz), out int j)) continue;
                            for (; j >= 0; j = _aheadNext[j]) FindHit(list[i], list[i].path, list[j], step);
                        }
            }
        }

        /// <summary>Time moves in big steps (offline): nothing can be foreseen.</summary>
        private void ClearWarnings()
        {
            _pathsValid = false;
            _hits.Clear();
            _warnings.Clear();
        }

        /// <summary>Checks the objects in <see cref="_fresh"/> against all others, and sorts out which hits will happen.</summary>
        private void Rescan()
        {
            var list = State.objects;
            foreach (int f in _fresh) list[f].path.fresh = true;
            double now = State.simTime;
            for (int h = _hits.Count - 1; h >= 0; h--)
            {
                var hit = _hits[h];
                if (hit.time <= now || Gone(hit.satellite) || Gone(hit.threat)) _hits.RemoveAt(h);
            }
            foreach (int f in _fresh)
            {
                var o = list[f];
                o.path.fresh = false;
                bool satellite = o.kind == ObjectKind.Satellite;
                foreach (var other in list)
                    if (satellite && other.IsDebris) FindHit(o, o.path, other, 1);
                    else if (!satellite && other.kind == ObjectKind.Satellite) FindHit(other, other.path, o, 1);
            }
            _hits.Sort((a, b) => a.time.CompareTo(b.time));

            _warnings.Clear();
            foreach (var hit in _hits)
            {
                // Not if the satellite is at the end of its life by then, or either one has already been hit.
                if (hit.time - now >= GetLifeLeft(hit.satellite)) continue;
                bool gone = false;
                foreach (var w in _warnings) gone |= w.satellite == hit.satellite || w.threat == hit.threat;
                if (gone) continue;
                _warnings.Add(hit);
                var path = hit.satellite.path;
                if (path.warnedOf == hit.threat.id) continue;
                path.warnedOf = hit.threat.id;
                Push(SimEventType.CollisionWarning, hit.satellite.shell, hit.time - now, 0, (int)hit.threat.kind, hit.satellite.id, hit.threat.id, _pos[IndexOf(hit.satellite.id)]);
            }
        }

        /// <summary>Its path is no longer the one the hit was found on.</summary>
        private static bool Gone(SpaceObject o) => o.path == null || o.path.fresh;

        /// <summary>Adds the first hit of a threat on a satellite from step <paramref name="from"/> on, if there is one.</summary>
        private void FindHit(SpaceObject sat, FlightPath path, SpaceObject threat, int from)
        {
            if (!Meet(sat, path, threat, 1, from, out double time)) return;
            foreach (var h in _hits)
                if (h.satellite == sat && h.threat == threat) return;
            _hits.Add(new CollisionWarning { satellite = sat, threat = threat, time = time });
        }

        /// <summary>Do they come within <paramref name="margin"/> times the distance at which they touch?</summary>
        private bool Meet(SpaceObject sat, FlightPath path, SpaceObject threat, double margin, int from, out double time)
        {
            time = 0;
            double reach = Reach(sat, threat) * margin, near = reach + _closingPerTick;
            Vec3d[] a = path.at, b = threat.path.at;
            int steps = _slotTime.Length - 1;
            double earliest = Math.Max(sat.clearUntil, threat.clearUntil);
            for (int k = from; k <= steps; k++)
            {
                int s = Slot(k);
                double d2 = (b[s] - a[s]).SqrLength;
                if (d2 > near * near)
                {
                    k += (int)((Math.Sqrt(d2) - reach) / _closingPerTick) - 1; // they cannot meet before then
                    continue;
                }
                if (_slotTime[s] < earliest) continue;
                int before = Slot(k - 1);
                double d = OrbitMath.ClosestApproach(a[before], a[s], b[before], b[s], TickInterval, out double t);
                if (!(d <= reach)) continue; // also when one has burned up (not a number)
                time = _slotTime[before] + t;
                return true;
            }
            return false;
        }

        // ------------------------------------------------------------------ paths

        /// <summary>Works out where the object at index <paramref name="i"/> will be, from now to the end of the window.</summary>
        private void Trace(SpaceObject o, int i)
        {
            if (o.path == null) o.path = NewPath();
            Begin(o.path, o, o.orbit, o.stationAt);
            o.path.at[_slot] = _pos[i];
        }

        private void Begin(FlightPath path, SpaceObject o, in OrbitalElements orbit, double stationAt)
        {
            path.orbit = orbit;
            path.stationAt = stationAt;
            path.kind = o.kind;
            path.ballistic = o.ballistic;
            path.down = false;
            path.warnedOf = 0;
            path.at[_slot] = o.orbit.PositionAt(State.simTime, _k);
            for (int k = 1; k < _slotTime.Length; k++) FlyOn(path, Slot(k));
        }

        /// <summary>One tick of flight, the same way <see cref="StepWorld"/> and <see cref="DragAndLifetimes"/> do it.</summary>
        private void FlyOn(FlightPath path, int slot)
        {
            if (path.down) { path.at[slot] = new Vec3d(double.NaN, 0, 0); return; }
            double t = _slotTime[slot];
            path.at[slot] = path.orbit.PositionAt(t, _k);
            if (path.kind == ObjectKind.Satellite)
            {
                if (path.stationAt <= 0 || t < path.stationAt) return;
                path.orbit = Circularised(path.orbit, path.stationAt);
                path.stationAt = 0;
            }
            else if (!Sink(ref path.orbit, t, TickInterval, path.ballistic)) path.down = true;
        }

        private FlightPath NewPath()
        {
            var path = _sparePaths.Count > 0 ? _sparePaths.Pop() : new FlightPath();
            if (path.at.Length != _slotTime.Length) path.at = new Vec3d[_slotTime.Length];
            return path;
        }

        private void DropPath(SpaceObject o)
        {
            if (o.path == null) return;
            _sparePaths.Push(o.path);
            o.path = null;
        }

        // ------------------------------------------------------------------ dodging

        /// <summary>How far a dodge misses by, as a multiple of the distance at which they would touch.</summary>
        private const double DodgeMargin = 1.5;

        /// <summary>Finds the smallest burn that takes a satellite clear of everything for the whole warning time.</summary>
        private bool PlanDodge(SpaceObject o, out FlightPath path, out OrbitalElements orbit, out double stationAt)
        {
            double now = State.simTime;
            o.orbit.StateAt(now, _k, out Vec3d p, out Vec3d v);
            double r = p.Length;
            Vec3d along = v.Normalized;
            path = NewPath();
            for (double size = 0.0015; size < 0.05; size *= 2)
                for (int sign = 1; sign >= -1; sign -= 2)
                {
                    orbit = OrbitalElements.FromState(p, along * OrbitMath.VisViva(r, o.orbit.a * (1 + sign * size), _k), now, _k);
                    if (orbit.Periapsis < Config.parkingRadius || orbit.Apoapsis > Config.shells[o.shell].outerRadius) continue;
                    stationAt = now + orbit.Period;
                    Begin(path, o, orbit, stationAt);
                    bool clear = true;
                    foreach (var other in State.objects)
                        if (other.IsDebris && other.path != null && Meet(o, path, other, DodgeMargin, 1, out _)) { clear = false; break; }
                    if (clear) return true;
                }
            _sparePaths.Push(path);
            path = null;
            orbit = o.orbit;
            stationAt = 0;
            return false;
        }
    }
}
