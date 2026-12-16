# Orbital: Launch & Debris

Unity 2022.3 LTS+ incremental game (C#, built-in render pipeline, no paid or imported assets).
Launch satellites for income. Every launch leaves hardware in orbit, and debris collisions can cascade (Kessler syndrome).
The world is 3D with real orbital mechanics: every tracked object flies its own Kepler orbit.

## Run
1. Open this folder with Unity 2022.3 LTS or newer.
2. Press **Play** in any scene, including the default empty one. `Bootstrap` builds the camera, simulation, views and UI at runtime.

Controls:
- **Space**: Launch. Hold it (or hold the button) to preview the flight; release to launch, Esc or drag off to cancel.
- **C**: Clean. **1–3**: select the band. **P**: cycle the orbit plane. **A** (or the AUTO button): switch the auto-launcher on/off once unlocked.
- **F** (or the LAUNCH CAM button): close-up camera that chases the newest launch from the pad to orbit, then stays on the new satellite. Drag to circle it, scroll to zoom, F or Esc to go back. A debug overlay shows its orbit and live checks: vis-viva energy match, energy drift (zero unless drag), and an independent RK4 integration compared against the Kepler propagation.
- **T** (or the speed button): game speed x1, x2, x4, x8.
- **Esc** (or MENU): pause menu with Resume, New Game (click twice; it deletes the save) and Quit. The game is paused while it is open.
- **Drag**: tilt and rotate the camera. **Scroll**: zoom. **R**: reset the view.

### Manual editor steps
- If you made `Assets/Resources/GameConfig.asset` with an earlier version, delete it or recreate it (**Tools > Orbital > Create GameConfig Asset**). An old asset overrides the new physics fields with zeros.
- For player builds only: add **Standard** and **Sprites/Default** to *Project Settings > Graphics > Always Included Shaders*. The views create their materials at runtime; the editor finds the shaders either way.
- Camera controls use the legacy Input Manager (Unity's default). With the Input System package only, the camera stays at its default view.

## Layout
```
Assets/Scripts/
  Physics/     Vec3d, OrbitalElements (+ Kepler), OrbitMath (drag, Hohmann, launch geometry, closest approach),
               BreakupModel (NASA standard breakup model), PhysicsConstants. Pure C#, doubles, no Unity.
  Core/        GameConfig, ShellConfig, SpaceObject (+ LaunchRecord), LaunchMods, GameState, ShellState,
               SimEvent(Buffer), UpgradeDefinition, SaveSystem, GameController, Bootstrap, ...
  Simulation/  SimulationService (+ .World: objects, launches, conjunctions, flux, breakups), Modifiers,
               BalanceSimulator, BalanceTargets
  View/        OrbitCamera, LaunchCam, EarthView, ObjectsView (GPU instanced), DebrisCloudView, EffectsView (event FX),
               LaunchPreview, Trajectory, WorldSpace, ViewColors
  UI/          UIFactory, UIController, BufferedText, ShellStatsRow, UpgradeRow, EventLogView, HoldButton
  Editor/      BalanceSimMenu (Tools > Orbital > ...), TmpEssentialsImporter
  Tests/       PhysicsTests, SimulationTests, SaveSystemTests (EditMode)
```
The simulation is authoritative and deterministic. Views only read `State.objects`, `State.launches` and events, and propagate orbits to a smooth render time. Commands go through `GameController`.

## Physical model
Units: Earth radii and game seconds (time is compressed, so orbits take seconds).
- **Orbits**: two-body Kepler propagation plus secular J2 (planes precess, apsides rotate).
- **Drag**: exponential atmosphere. The apoapsis drops first, then the whole orbit sinks, and the object reenters below the reentry radius. LEO debris decays in minutes, MEO slowly, GEO never.
- **Bands**: LEO, MEO and GEO are altitude ranges, not slots. There are three inclination families: 28°, 53° and polar 98°.
- **Tracked objects**: satellites, dead satellites, boosters, upper stages, fairings, fragments and rockets in flight, up to 2500.
- **Conjunctions**: a 3D grid hash finds tracked-tracked approaches. Contact happens at the closest approach within each tick.
- **Untracked debris**: small debris is a count per band and family. It hits things through a kinetic-gas flux, `n · σ · v_rel`. Relative speed depends on the angle between planes, so polar debris hits a 28° satellite harder than debris in its own plane.
- **Breakups**: NASA standard breakup model. A hit above 40 J/g is catastrophic. The fragment count follows `0.1 M^0.75 L^-1.71`, fragments get log-normal Δv, and big fragments become tracked objects while small ones join the untracked cloud.
- **Launches**: they lift off from a 28.5° latitude site on the rotating Earth. Δv depends on the target band and the plane, so polar launches cost more (rocket equation) and the cost is shown on the plane buttons. The flight is:
  - ascent to a parking radius;
  - Hohmann transfer;
  - fairing jettison;
  - circularization at apogee.
  The first stage and upper stage stay in orbit as real objects.
- **Launch mods**:
  - *Shield*: stops 60% of small-debris hits.
  - *Reusable Booster*: no first stage left in orbit.
  - *Stage Disposal*: the upper stage deorbits.
  - *Deorbit Kit*: the satellite burns into the atmosphere at end of life.
- **Risk**: `1 - exp(-hit rate × lifespan)`, the chance that a satellite is lost before it expires.
- **Runaway**: Kessler criterion. A band is in runaway when debris-debris collisions alone would double its debris faster than drag and cleanup remove it.
- **Offline progress**: coarse 1 s steps without tracked conjunctions.
- **Saves**: version 2. Version 1 saves migrate: their satellites and debris are placed on orbits.

## Tools menu
- **Tools > Orbital > Run Balance Sim**: runs both scripted strategies headlessly and logs money, debris, risk and runaway timing at 2/5/15/30 minutes, plus PASS/FAIL for each balance target.
- **Create GameConfig Asset**: writes `Assets/Resources/GameConfig.asset` so you can tune values in the Inspector. Once it exists, the asset overrides the code defaults.
- **Delete Save File** / **Open Save Folder**.

## Tests
Window > General > Test Runner > EditMode > Run All.
- Physics: Kepler, J2, drag and the breakup model.
- Launch lifecycle and mods, plane costs, n² collision scaling and inclination-dependent flux.
- Conjunctions, shields, expiry, v1 migration, save/load and determinism, offline cap.
- Balance targets: early income, crowding at 5 minutes, dirty LEO runaway at 10–20 minutes, the clean strategy never running away, and clean out-earning dirty.
