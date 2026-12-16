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

        /// <summary>UI intent: close-up camera chasing the newest launch (views clear it when there is nothing to show).</summary>
        public bool LaunchCamOn { get; set; }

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
        public bool BuyUpgrade(int index) => Sim.BuyUpgrade(index);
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
