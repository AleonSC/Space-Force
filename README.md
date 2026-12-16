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
  View/        ProceduralSprites, CameraRig, OrbitRenderer, ShellView, EffectsPool, LaunchView, ViewColors
  UI/          UIFactory, UIController, BufferedText, ShellStatsRow, UpgradeRow, EventLogView
  Editor/      BalanceSimMenu (Tools > Orbital > ...), TmpEssentialsImporter
  Tests/       SimulationTests, SaveSystemTests (EditMode)
```
`Core` and `Simulation` use no Unity APIs at runtime, except `GameConfig` being a ScriptableObject, and the Unity-only `SaveSystem`, `GameController` and `Bootstrap`. Views and UI only read state; commands go through `GameController`.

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
