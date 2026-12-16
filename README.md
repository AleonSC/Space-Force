# Orbital: Launch & Debris

Unity 2022.3 LTS+ incremental game (C#, built-in render pipeline, no paid or imported assets).
Launch satellites for income. Every launch adds debris, and debris collisions can cascade (Kessler syndrome).

## Run
1. Open this folder with Unity 2022.3 LTS or newer.
2. Press **Play** in any scene, including the default empty one. `Bootstrap` builds the camera, simulation, views and UI at runtime.

Controls: click the UI, or press **Space** (Launch), **C** (Clean), **1–3** (select shell).

## Layout
```
Assets/Scripts/
  Core/        GameConfig (ScriptableObject + code defaults), ShellConfig, UpgradeDefinition, UpgradeEnums,
               GameState, ShellState, SimEvent, SimEventBuffer, NumberFormatter, CharBuffer,
               SaveSystem, GameController, Bootstrap
  Simulation/  SimulationService (pure, 10 ticks/s), Modifiers, BalanceSimulator, BalanceTargets
  View/        OrbitalMechanics, PhysicsBodies, ParticleFx, VisualEventRouter, ShellView, LaunchView,
               CollisionView, CleanupBeams, OrbitRenderer, CameraRig, ProceduralSprites, PixelCanvas, ViewColors
  UI/          UIFactory, UIController, BufferedText, ShellStatsRow, UpgradeRow, EventLogView
  Editor/      BalanceSimMenu (Tools > Orbital > ...), TmpEssentialsImporter
  Tests/       SimulationTests, SaveSystemTests (EditMode)
```
`Core` and `Simulation` use no Unity APIs at runtime, except `GameConfig` being a ScriptableObject, and the Unity-only `SaveSystem`, `GameController` and `Bootstrap`. Views and UI only read state; commands go through `GameController`.

## Visual physics
The world view has its own gravity model (`OrbitalMechanics`, Earth at the origin), so ring speeds follow Kepler's third law. The simulation's events are replayed as physical action:
- **Launches**: multi-stage rockets fly a gravity turn and reach orbital speed at the ring. The first stage separates and falls back, burning up on reentry. The fairing halves peel away. The payload is released into its satellite slot, and the spent upper stage drifts off as debris.
- **Collisions**: an impactor, a real debris body on a crossing orbit, hits the actual target. Satellites and wrecks break into fragments that carry real momentum onto new orbits. Big fragments shatter into smaller ones, and fragments below a size threshold are vaporized completely.
- **Debris never fades**: upper stages, dead satellites, fragments and missed impactors all stay in orbit. They leave only physically: drag-driven reentry (LEO quickly, MEO slowly, GEO never), deorbit pushes from cleanup lasers, or destruction in a collision. When the simulation's debris count drops, the removed cloud pieces visibly fall and burn up, or vaporize.
- **Other events**: dodges show an avoidance burn and a near miss. Expired satellites tumble dead in orbit. Deorbit tech fires a retro-burn and the satellite reenters. Cleaning fires laser beams at individual debris pieces.
- **Debris**: each piece follows its own ellipse.
The simulation stays the single source of truth; these visuals never change it.

## Tools menu
- **Tools > Orbital > Run Balance Sim**: runs both scripted strategies headlessly and logs money, debris, risk and runaway timing at 2/5/15/30 minutes, plus PASS/FAIL for each balance target.
- **Create GameConfig Asset**: writes `Assets/Resources/GameConfig.asset` so you can tune values in the Inspector. Once it exists, the asset overrides the code defaults.
- **Delete Save File** / **Open Save Folder**.

## Tests
Window > General > Test Runner > EditMode > Run All. Covers collision scaling, drag decay, save/load round trip, determinism after load, offline cap, number formatting, and a balance-target regression test.

## Balance model
- Collisions per second = `collisionRate * (debris/capacity)^2`. Risk shown in the UI = `(debris/capacity)^2`.
- LEO and MEO are tuned so the cascade becomes self-sustaining near 50% risk, which is also the RUNAWAY threshold.
- Sustainability multiplier = `(average shell health)^2`, where health = 1 - risk.
