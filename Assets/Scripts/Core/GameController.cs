using Orbital.Simulation;
using UnityEngine;

namespace Orbital.Core
{
    /// <summary>
    /// Owns the state and simulation for a play session. Drives <see cref="SimulationService"/> at its fixed
    /// tick rate from real time, applies offline progress on start, autosaves, and is the single entry point
    /// for player commands (the UI never touches GameState directly).
    /// </summary>
    [DefaultExecutionOrder(-100)] // tick the sim before views consume its events
    public sealed class GameController : MonoBehaviour
    {
        /// <summary>Max ticks per frame, so a long hitch cannot cause a spiral of death.</summary>
        private const int MaxTicksPerFrame = 20;

        public GameConfig Config { get; private set; }
        public SimulationService Sim { get; private set; }
        public GameState State => Sim.State;

        /// <summary>Seconds of offline progress applied at startup (0 if none).</summary>
        public double OfflineSecondsApplied { get; private set; }

        /// <summary>UI intent: the player is holding Launch, so views show the next launch's trajectory.</summary>
        public bool LaunchPreviewHeld { get; set; }

        /// <summary>UI intent: close-up camera chasing the newest launch, or <see cref="WatchedSatellite"/> if one is
        /// picked (views clear it when there is nothing to show).</summary>
        public bool LaunchCamOn
        {
            get => _launchCamOn;
            set { _launchCamOn = value; if (!value) WatchedSatellite = -1; }
        }
        private bool _launchCamOn;

        /// <summary>UI intent: the satellite tracker is open.</summary>
        public bool TrackerOpen { get; set; }

        /// <summary>Satellite picked in the tracker for the close-up camera, or -1.</summary>
        public int WatchedSatellite { get; private set; } = -1;

        /// <summary>Points the close-up camera at a satellite; picking the watched one again goes back to the overview.</summary>
        public void WatchSatellite(int id)
        {
            if (id == WatchedSatellite) { LaunchCamOn = false; return; }
            _launchCamOn = true;
            WatchedSatellite = id;
        }

        /// <summary>What the launch cam is watching (for the debug overlay): object id, or the launch id during ascent; -1 if none.</summary>
        public int FollowedObjectId { get; set; } = -1;
        public int FollowedLaunchId { get; set; } = -1;

        /// <summary>Game-speed multipliers the speed button cycles through.</summary>
        public static readonly int[] TimeScales = { 1, 2, 4, 8 };

        /// <summary>Simulation seconds per real second (the sim still ticks at its fixed 10 Hz step, just more often).</summary>
        public int TimeScale { get; private set; } = 1;

        public void SetTimeScale(int scale)
        {
            if (System.Array.IndexOf(TimeScales, scale) >= 0) TimeScale = scale;
        }

        public void CycleTimeScale()
        {
            int i = System.Array.IndexOf(TimeScales, TimeScale);
            TimeScale = TimeScales[(i + 1) % TimeScales.Length];
        }

        /// <summary>UI intent: draw the orbit path of every satellite in the selected band.</summary>
        public bool ShowOrbits { get; set; }

        // ---------------------------------------------------------------- recovery mission planner (UI intents)

        /// <summary>The recovery planner is open: views draw the planned flight to the target asteroid.</summary>
        public bool RecoveryMode { get; set; }
        /// <summary>Target asteroid id, or -1.</summary>
        public int RecoveryTarget { get; private set; } = -1;
        /// <summary>Planned launch time (sim time). Kept no earlier than now: a past time means "launch now".</summary>
        public double RecoveryLaunchAt { get; set; }
        /// <summary>Planned inclination (radians), parking coast (seconds) and transfer apoapsis (Earth radii).</summary>
        public double RecoveryInclination { get; set; }
        public double RecoveryCoast { get; set; }
        public double RecoveryApogee { get; set; }
        /// <summary>Latest window search: its miss distance (infinity if none ran since the last target change).</summary>
        public double RecoveryWindowMiss { get; private set; } = double.PositiveInfinity;

        /// <summary>Furthest ahead the planner schedules launches (one Earth turn: every plane comes round once).</summary>
        public double RecoveryHorizon => Config.earthRotationPeriod;

        public bool TryGetRecoveryTarget(out Asteroid asteroid)
        {
            asteroid = null;
            return RecoveryTarget >= 0 && Sim.TryGetAsteroid(RecoveryTarget, out asteroid);
        }

        /// <summary>The flight the current settings would fly (what the preview draws and the launch uses).</summary>
        public LaunchRecord PlanRecovery() =>
            Sim.PlanRecovery(RecoveryTarget, System.Math.Max(State.simTime, RecoveryLaunchAt), RecoveryInclination, RecoveryApogee, RecoveryCoast);

        /// <summary>Targets an asteroid and resets the plan: launch now, its inclination (as near as the site allows), no coast, its altitude.</summary>
        public void SelectRecoveryTarget(int asteroidId)
        {
            if (!Sim.TryGetAsteroid(asteroidId, out var a)) { RecoveryTarget = -1; return; }
            RecoveryTarget = asteroidId;
            RecoveryLaunchAt = State.simTime;
            RecoveryInclination = System.Math.Max(Sim.MinRecoveryInclination, System.Math.Min(Sim.MaxRecoveryInclination, a.orbit.i));
            RecoveryCoast = 0;
            RecoveryApogee = a.orbit.a;
            RecoveryWindowMiss = double.PositiveInfinity;
        }

        /// <summary>Next (+1) or previous (-1) asteroid in the sky, in list order.</summary>
        public void CycleRecoveryTarget(int dir)
        {
            var list = State.asteroids;
            if (list.Count == 0) { RecoveryTarget = -1; return; }
            int at = -1;
            for (int i = 0; i < list.Count; i++)
                if (list[i].id == RecoveryTarget) { at = i; break; }
            int next = at < 0 ? 0 : ((at + dir) % list.Count + list.Count) % list.Count;
            SelectRecoveryTarget(list[next].id);
        }

        public void NudgeRecoveryLaunch(double seconds) =>
            RecoveryLaunchAt = System.Math.Max(State.simTime, System.Math.Min(State.simTime + RecoveryHorizon, System.Math.Max(State.simTime, RecoveryLaunchAt) + seconds));

        public void NudgeRecoveryInclination(double radians) =>
            RecoveryInclination = System.Math.Max(Sim.MinRecoveryInclination, System.Math.Min(Sim.MaxRecoveryInclination, RecoveryInclination + radians));

        /// <summary>Coast wraps round the parking orbit (a full turn is the same as none).</summary>
        public void NudgeRecoveryCoast(double seconds)
        {
            double p = Sim.ParkingPeriod;
            RecoveryCoast = ((RecoveryCoast + seconds) % p + p) % p;
        }

        public void NudgeRecoveryApogee(double factor) =>
            RecoveryApogee = System.Math.Max(Sim.MinRecoveryApogee, System.Math.Min(Sim.MaxRecoveryApogee, RecoveryApogee * factor));

        /// <summary>
        /// Window search: sets the launch time to the one in the next Earth turn whose flight passes closest to the
        /// target, keeping the player's inclination, coast and apoapsis.
        /// </summary>
        public void FindRecoveryWindow()
        {
            if (!TryGetRecoveryTarget(out var a)) return;
            double now = State.simTime + 0.5; // a moment ahead, so the window has not slipped by the time it is used
            RecoveryLaunchAt = Sim.FindBestLaunchTime(a, RecoveryInclination, RecoveryApogee, RecoveryCoast, now, now + RecoveryHorizon, 0.5, out double miss);
            RecoveryWindowMiss = miss;
        }

        public bool LaunchRecovery()
        {
            if (!TryGetRecoveryTarget(out _)) return false;
            return Sim.LaunchRecovery(RecoveryTarget, System.Math.Max(State.simTime, RecoveryLaunchAt), RecoveryInclination, RecoveryApogee, RecoveryCoast);
        }

        /// <summary>Pause menu open: no ticks, no autosave.</summary>
        public bool Paused { get; set; }

        /// <summary>
        /// Smooth time for rendering: sim time plus the part of a tick already elapsed. Views propagate orbits
        /// to this time, so motion is continuous between 10 Hz ticks.
        /// </summary>
        public double RenderTime => State.simTime + System.Math.Min(_accumulator, Sim.TickInterval);

        private double _accumulator;
        private float _autosaveTimer;

        public void Initialize(GameConfig config)
        {
            Config = config;
            GameState state;
            bool loaded = SaveSystem.TryLoad(out state);
            if (!loaded) state = GameState.CreateNew(config);
            Sim = new SimulationService(config, state);

            if (loaded && state.lastSaveUnixSeconds > 0)
            {
                double elapsed = SaveSystem.NowUnixSeconds() - state.lastSaveUnixSeconds;
                if (elapsed > 1) OfflineSecondsApplied = Sim.SimulateOffline(elapsed);
            }
        }

        private void Update()
        {
            if (Sim == null) return;
            if (RecoveryTarget >= 0 && !Sim.TryGetAsteroid(RecoveryTarget, out _)) RecoveryTarget = -1; // recovered or gone
            if (RecoveryMode && RecoveryTarget < 0 && State.asteroids.Count > 0) CycleRecoveryTarget(1);

            // Fixed-timestep accumulator, independent of frame rate and Time.timeScale.
            if (Paused) { _accumulator = 0; return; } // pause menu open: the world stands still
            _accumulator += Time.unscaledDeltaTime * TimeScale;
            double dt = Sim.TickInterval;
            int ticks = 0;
            while (_accumulator >= dt && ticks < MaxTicksPerFrame)
            {
                Sim.Tick();
                _accumulator -= dt;
                ticks++;
            }
            if (ticks == MaxTicksPerFrame && _accumulator > dt) _accumulator = 0; // drop the backlog

            _autosaveTimer += Time.unscaledDeltaTime;
            if (_autosaveTimer >= Config.autosaveIntervalSeconds)
            {
                _autosaveTimer = 0;
                Save();
            }
        }

        // ---------------------------------------------------------------- commands (called by UI)

        public bool Launch() => Sim.Launch(State.selectedShell);
        public bool Clean() => Sim.Clean(State.selectedShell);
        /// <summary>Hold Clean: sweep the selected shell while on.</summary>
        public void SetSweeping(bool on) => Sim.SetSweeping(on);
        public bool BuyUpgrade(int index) => Sim.BuyUpgrade(index);
        /// <summary>Fits a module to a satellite in orbit, or switches its fitted shield on or off.</summary>
        public bool UseModule(int satelliteId, LaunchMod mod) => Sim.UseModule(satelliteId, mod);
        /// <summary>Fits a module to every satellite in a band (-1 = all bands) that lacks it.</summary>
        public bool FitFleet(int shell, LaunchMod mod) => Sim.FitFleet(shell, mod);
        public void SetFleetShields(int shell, bool on) => Sim.SetFleetShields(shell, on);
        public void SelectShell(int shell) => Sim.SelectShell(shell);
        public void SelectFamily(int family) => Sim.SelectFamily(family);
        /// <summary>Wipes the save and starts a fresh game (rebuilds the scene objects).</summary>
        public void NewGame() => Bootstrap.NewGame(this);

        public void ToggleAutoLaunch() => Sim.SetAutoLaunch(State.autoLaunchPaused);
        public void CycleFamily() => Sim.SelectFamily((State.selectedFamily + 1) % Config.FamilyCount);

        // ---------------------------------------------------------------- persistence

        public void Save()
        {
            if (Sim == null) return;
            State.lastSaveUnixSeconds = SaveSystem.NowUnixSeconds();
            SaveSystem.TrySave(State);
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) Save();
        }

        private void OnApplicationQuit() => Save();
    }
}
