# Orbital: Launch & Debris

Unity 2022.3 LTS+ incremental game (C#, built-in render pipeline, no paid or imported assets).
Launch satellites for income. Every launch adds debris, and debris collisions can cascade (Kessler syndrome).

## Run
1. Open this folder with Unity 2022.3 LTS or newer.
2. Press **Play** in any scene, including the default empty one. `Bootstrap` builds the camera, simulation, views and UI at runtime.

Controls: click the UI, or press **Space** (Launch), **C** (Clean), **1–3** (select shell). **Hold** Launch (button or Space) to preview the next launch's trajectory and failure risk; release to launch, drag off the button (or press Esc) to cancel.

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
- **Launches**: real orbital mechanics. The powered ascent ends in a low parking orbit at the perigee speed of a Hohmann transfer. The first stage separates there and stays in orbit on that ellipse. The rocket coasts to the target ring, jettisons the fairing halves on neighboring ellipses, then circularizes at apogee. The payload drops into its satellite slot, and the spent upper stage stays behind as debris. Everything the rocket sheds stays in orbit.
- **Launch failures**: the simulation can fail a launch. The chance is `min(launchFailureMax, launchFailureRiskScale * risk)`, reduced by dodge x tracking upgrades. A failed launch delivers no satellite and adds `launchFailureDebris` extra debris. In the view, a debris impactor strikes the rocket mid-transfer and it breaks up into wrecks and fragments.
- **Trajectory preview**: holding Launch draws the exact planned flight. It shows the ascent and transfer path, the stage-separation point, the orbit the first stage is left on, the fairing jettison point and the insertion point. The path is colored by failure risk.
- **Collisions**: an impactor, a real debris body on a crossing orbit, hits the actual target. Satellites and wrecks break into fragments that carry real momentum onto new orbits. Big fragments shatter into smaller ones, and fragments below a size threshold are vaporized completely.
- **Real contacts**: every contact is a collision. A grid broadphase finds overlapping, approaching bodies every frame. Wrecks break up, big fragments shatter, and small ones vaporize. Debris that touches a satellite or a rocket in flight hits it, and the result is reported to the simulation: the satellite or launch is lost unless a debris shield saves it. The breakup then adds more debris. The headless simulation (balance tool, offline progress) still uses its statistical collision model only.
- **Launch mods** (loadout toggles in the bottom bar, applied to manual and auto launches, each adds a fraction of the base cost):
  - *Debris Shield*: launch failure x0.3. Shielded rockets and satellites survive 60% of hits, shown as a cyan shield flash.
  - *Reusable Booster*: the first stage flies back and lands on the pad. Launch debris -35%.
  - *Stage Disposal*: the upper stage burns back into the atmosphere after insertion. Launch debris -25%.
  - *Deorbit Kit*: the satellite deorbits cleanly at end of life instead of becoming debris.
- **Debris never fades**: upper stages, dead satellites, fragments and missed impactors all stay in orbit. They leave only physically: drag-driven reentry (LEO quickly, MEO slowly, GEO never), deorbit pushes from cleanup lasers, or destruction in a collision. When the simulation's debris count drops, the removed cloud pieces visibly fall and burn up, or vaporize.
- **Other events**: dodges show an avoidance burn and a near miss. Expired satellites tumble dead in orbit. Deorbit tech fires a retro-burn and the satellite reenters. Cleaning fires laser beams at individual debris pieces.
- **Debris**: each piece follows its own ellipse.
The simulation stays the single source of truth; these visuals never change it.

## Tools menu
- **Tools > Orbital > Run Balance Sim**: runs both scripted strategies headlessly and logs money, debris, risk and runaway timing at 2/5/15/30 minutes, plus PASS/FAIL for each balance target.
- **Create GameConfig Asset**: writes `Assets/Resources/GameConfig.asset` so you can tune values in the Inspector. Once it exists, the asset overrides the code defaults.
- **Delete Save File** / **Open Save Folder**.

## Tests
Window > General > Test Runner > EditMode > Run All. Covers collision scaling, launch failure rate and wreckage, launch mods, physical strikes, drag decay, save/load round trip, determinism after load, offline cap, number formatting, and a balance-target regression test.

## Balance model
- Collisions per second = `collisionRate * (debris/capacity)^2`. Risk shown in the UI = `(debris/capacity)^2`.
- LEO and MEO are tuned so the cascade becomes self-sustaining near 50% risk, which is also the RUNAWAY threshold.
- Sustainability multiplier = `(average shell health)^2`, where health = 1 - risk.
