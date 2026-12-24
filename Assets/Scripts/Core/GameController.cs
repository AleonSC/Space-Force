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
            set { _launchCamOn = value; if (!value) WatchedSatellite = WatchedLaunch = -1; }
        }
        private bool _launchCamOn;

        /// <summary>UI intent: the satellite tracker is open. It shares its place with the Moon base, and on small screens
        /// with the mining planner.</summary>
        public bool TrackerOpen
        {
            get => _trackerOpen;
            set
            {
                _trackerOpen = value;
                if (!value) return;
                MoonMode = false;
                if (ScreenLayout.Compact) _recoveryMode = false;
            }
        }
        private bool _trackerOpen;

        /// <summary>Satellite picked in the tracker for the close-up camera, or -1.</summary>
        public int WatchedSatellite { get; private set; } = -1;

        /// <summary>Points the close-up camera at a satellite; picking the watched one again goes back to the overview.</summary>
        public void WatchSatellite(int id)
        {
            if (id == WatchedSatellite) { LaunchCamOn = false; return; }
            _launchCamOn = true;
            WatchedSatellite = id;
            WatchedLaunch = -1;
        }

        /// <summary>Cargo ship to the Moon picked for the close-up camera (its launch id), or -1.</summary>
        public int WatchedLaunch { get; private set; } = -1;

        /// <summary>Points the close-up camera at a cargo ship, all the way to its landing; again goes back.</summary>
        public void WatchShip(int launchId)
        {
            if (_launchCamOn && launchId == WatchedLaunch) { LaunchCamOn = false; return; }
            _launchCamOn = true;
            WatchedLaunch = launchId;
            WatchedSatellite = -1;
        }

        /// <summary>What the launch cam is watching (for the debug overlay): object id, or the launch id during ascent; -1 if none.</summary>
        public int FollowedObjectId { get; set; } = -1;
        public int FollowedLaunchId { get; set; } = -1;

        /// <summary>Game speeds to choose from.</summary>
        public static readonly float[] Speeds = { 0.5f, 1f, 2f, 4f, 8f };

        /// <summary>The game speed chosen; it is kept while the game is paused.</summary>
        public float Speed { get; private set; } = 1f;

        /// <summary>
        /// The player has stopped the clock. Unlike with the menu open, one can look around, plan and give orders:
        /// they are carried out at once, and play out when time runs again.
        /// </summary>
        public bool ClockStopped { get; private set; }

        /// <summary>
        /// Simulation seconds per real second, now; 0 while the game stands still. (The sim still ticks at its fixed 10 Hz
        /// step, just more or less often.)
        /// </summary>
        public float TimeScale => MenuOpen || ClockStopped ? 0f : Speed;

        /// <summary>How fast blasts, flames and the like play: real time from x1 up, slower at half speed, frozen when the game is.</summary>
        public float EffectSpeed => Mathf.Min(1f, TimeScale);

        /// <summary>Picks one of <see cref="Speeds"/>, and lets time run if it was stopped.</summary>
        public void SetSpeed(float speed)
        {
            if (System.Array.IndexOf(Speeds, speed) < 0) return;
            Speed = speed;
            ClockStopped = false;
        }

        /// <summary>The next speed up (+1) or down (-1), round from one end to the other.</summary>
        public void CycleSpeed(int dir)
        {
            int n = Speeds.Length;
            SetSpeed(Speeds[(System.Array.IndexOf(Speeds, Speed) + dir + n) % n]);
        }

        public void ToggleClock() => ClockStopped = !ClockStopped;

        /// <summary>UI intent: draw the orbit path of every satellite in the selected band.</summary>
        public bool ShowOrbits { get; set; }

        // ---------------------------------------------------------------- asteroid mining planner (UI intents)

        /// <summary>The mining planner is open: views draw the flight to the target asteroid and frame its orbit.</summary>
        public bool RecoveryMode
        {
            get => _recoveryMode;
            set
            {
                _recoveryMode = value;
                if (!value) return;
                MoonMode = false;
                if (ScreenLayout.Compact) _trackerOpen = false;
            }
        }
        private bool _recoveryMode;
        /// <summary>Target asteroid id, or -1.</summary>
        public int RecoveryTarget { get; private set; } = -1;
        /// <summary>Which of the two planned flights is picked.</summary>
        public MissionPriority RecoveryPriority { get; set; } = MissionPriority.Cheapest;

        private readonly MiningPlan[] _plans = new MiningPlan[2];
        private int _planTarget = -1, _planMods;
        private double _planRetryAt;

        /// <summary>The planned flight to the target, or null if there is none to fly (or a ship is already on its way).</summary>
        public MiningPlan GetPlan(MissionPriority priority) => _plans[(int)priority];
        public MiningPlan RecoveryPlan => _plans[(int)RecoveryPriority];

        public bool TryGetRecoveryTarget(out Asteroid asteroid)
        {
            asteroid = null;
            return RecoveryTarget >= 0 && Sim.TryGetAsteroid(RecoveryTarget, out asteroid);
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
            RecoveryTarget = list[next].id;
        }

        /// <summary>Sends a mining ship on the picked flight. It waits on the pad for its launch window by itself.</summary>
        public bool LaunchRecovery() => Sim.LaunchMission(RecoveryPlan);

        /// <summary>
        /// Keeps the planned flights current while the planner is open. A plan stays the same, counting down to its
        /// launch window, until the window has passed or the target or loadout changes; only its price follows income.
        /// </summary>
        private void UpdatePlans()
        {
            if (RecoveryTarget >= 0 && !Sim.TryGetAsteroid(RecoveryTarget, out _)) RecoveryTarget = -1; // it has gone
            if (!RecoveryMode) return;
            if (RecoveryTarget < 0 && State.asteroids.Count > 0) CycleRecoveryTarget(1);
            bool changed = _planTarget != RecoveryTarget || _planMods != State.launchMods;
            _planTarget = RecoveryTarget;
            _planMods = State.launchMods;
            bool possible = TryGetRecoveryTarget(out var a) && Sim.IsMineable(a);
            for (int i = 0; i < _plans.Length; i++)
            {
                if (!possible) { _plans[i] = null; continue; }
                bool stale = _plans[i] == null ? State.simTime >= _planRetryAt : _plans[i].flight.t0 <= State.simTime;
                if (changed || stale) _plans[i] = Sim.PlanMission(a, (MissionPriority)i);
                if (_plans[i] != null) _plans[i].cost = Sim.GetMissionCost(_plans[i].TotalDv);
            }
            if (changed || State.simTime >= _planRetryAt) _planRetryAt = State.simTime + 1; // no way there yet: look again soon
        }

        // ---------------------------------------------------------------- Moon base (UI intents)

        /// <summary>The Moon base is open: the camera is at the Moon, and views draw the flight to the picked site.</summary>
        public bool MoonMode
        {
            get => _moonMode;
            set { _moonMode = value; if (value) _trackerOpen = _recoveryMode = false; } // both are about the Earth's orbits
        }
        private bool _moonMode;
        /// <summary>Building picked in the base's panel (index in the config).</summary>
        public int MoonBuilding { get; private set; }
        public MissionPriority MoonPriority { get; set; } = MissionPriority.Cheapest;

        private readonly MoonPlan[] _moonPlans = new MoonPlan[2];
        private int _moonPlanFor = -1, _moonPlanMods, _moonPlanLevel;
        private double _moonRetryAt;

        /// <summary>The planned flight to the picked site, or null if none can be sent now.</summary>
        public MoonPlan GetMoonPlan(MissionPriority priority) => _moonPlans[(int)priority];
        public MoonPlan MoonPlan => _moonPlans[(int)MoonPriority];

        public void SelectMoonBuilding(int building)
        {
            int n = Config.moonBuildings.Length;
            MoonBuilding = (building % n + n) % n;
        }

        /// <summary>Sends a cargo ship on the picked flight.</summary>
        public bool SendMoonCargo() => Sim.SendMoonCargo(MoonPlan);

        /// <summary>The cargo ship to the Moon that the launch cam is on, or null.</summary>
        public LaunchRecord FollowedMoonShip
        {
            get
            {
                if (LaunchCamOn && FollowedLaunchId >= 0)
                    foreach (var l in State.launches)
                        if (l.id == FollowedLaunchId) return l.IsLunar ? l : null;
                return null;
            }
        }

        /// <summary>Keeps the flights to the Moon current while its panel is open, as <see cref="UpdatePlans"/> does for mining.</summary>
        private void UpdateMoonPlans()
        {
            if (!MoonMode) return;
            bool possible = Sim.CanBuildOnMoon(MoonBuilding);
            int level = Sim.GetMoonLevel(MoonBuilding);
            bool changed = _moonPlanFor != MoonBuilding || _moonPlanMods != State.launchMods || _moonPlanLevel != level;
            _moonPlanFor = MoonBuilding;
            _moonPlanMods = State.launchMods;
            _moonPlanLevel = level;
            for (int i = 0; i < _moonPlans.Length; i++)
            {
                if (!possible) { _moonPlans[i] = null; continue; }
                bool stale = _moonPlans[i] == null ? State.simTime >= _moonRetryAt : _moonPlans[i].flight.t0 <= State.simTime;
                if (changed || stale) _moonPlans[i] = Sim.PlanMoonFlight(MoonBuilding, (MissionPriority)i);
            }
            if (changed || State.simTime >= _moonRetryAt) _moonRetryAt = State.simTime + 1;
        }

        /// <summary>The menu is open: no ticks, no autosave.</summary>
        public bool MenuOpen { get; set; }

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
            // The world stands still. The part of a tick already gone by is kept, so nothing jumps back.
            if (MenuOpen) return;
            // Fixed-timestep accumulator, independent of frame rate and Time.timeScale.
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
            UpdatePlans();
            UpdateMoonPlans();

            _autosaveTimer += Time.unscaledDeltaTime;
            if (_autosaveTimer >= Config.autosaveIntervalSeconds)
            {
                _autosaveTimer = 0;
                Save();
            }
        }

        // ---------------------------------------------------------------- commands (called by UI)

        /// <summary>Launches the picked payload. Ships go up one at a time: the next launch carries a satellite again.</summary>
        public bool Launch()
        {
            if (!Sim.Launch(State.selectedShell, State.selectedPayload)) return false;
            Sim.SelectPayload(Payload.Satellite);
            return true;
        }
        /// <summary>Picks what the next launch carries. False if it is still locked.</summary>
        public bool SelectPayload(Payload payload) => Sim.SelectPayload(payload);
        public bool Clean() => Sim.Clean(State.selectedShell);
        /// <summary>Hold Clean: sweep the selected shell while on.</summary>
        public void SetSweeping(bool on) => Sim.SetSweeping(on);
        public bool BuyUpgrade(int index) => Sim.BuyUpgrade(index);
        /// <summary>Fits a module to a satellite in orbit, or switches its fitted shield on or off.</summary>
        public bool UseModule(int satelliteId, LaunchMod mod) => Sim.UseModule(satelliteId, mod);
        /// <summary>Moves a satellite out of the way of what is about to hit it.</summary>
        public bool Dodge(int satelliteId) => Sim.Dodge(satelliteId);
        /// <summary>Pays to pull one large piece of debris down at once.</summary>
        public bool PullDown(int objectId) => Sim.PullDown(objectId);
        /// <summary>Fits a module to every satellite and ship in a band (-1 = all bands) that lacks it.</summary>
        public bool FitFleet(int shell, LaunchMod mod) => Sim.FitFleet(shell, mod);
        public void SetFleetShields(int shell, bool on) => Sim.SetFleetShields(shell, on);
        public void SelectShell(int shell) => Sim.SelectShell(shell);
        public void SelectFamily(int family) => Sim.SelectFamily(family);
        /// <summary>Wipes the save and starts a fresh game (rebuilds the scene objects).</summary>
        public void NewGame() => Bootstrap.NewGame(this);

        public void ToggleAutoLaunch() => Sim.SetAutoLaunch(State.autoLaunchPaused);
        /// <summary>Aims the auto-launcher at the next band.</summary>
        public void CycleAutoLaunchShell() => Sim.SetAutoLaunchShell((State.autoLaunchShell + 1) % Config.shells.Length);
        public void CycleFamily() => Sim.SelectFamily((State.selectedFamily + 1) % Config.FamilyCount);

        // ---------------------------------------------------------------- persistence

        public void Save()
        {
            if (Sim == null) return;
            State.lastSaveUnixSeconds = SaveSystem.NowUnixSeconds();
            SaveSystem.TrySave(State);
        }

        /// <summary>When the game went to the background (Unix seconds), 0 while it is in front.</summary>
        private double _leftAt;

        /// <summary>Phones stop a game while another app is in front: it catches up on that time as it does after a restart.</summary>
        private void OnApplicationPause(bool paused)
        {
            if (paused)
            {
                Save();
                _leftAt = SaveSystem.NowUnixSeconds();
                return;
            }
            double away = _leftAt > 0 ? SaveSystem.NowUnixSeconds() - _leftAt : 0;
            _leftAt = 0;
            // Short looks elsewhere are not worth a line in the log.
            if (Sim == null || !Application.isMobilePlatform || TimeScale <= 0f || away < 5) return;
            Sim.SetSweeping(false);
            Sim.SimulateOffline(away);
            _accumulator = 0;
        }

        private void OnApplicationQuit() => Save();
    }
}
