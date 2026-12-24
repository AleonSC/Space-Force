# Orbital: Launch & Debris

Unity 6.7 LTS incremental game (C#, built-in render pipeline). Planet, sky, icons, panels and sounds are all generated in code; the only imported assets are two open-licence fonts, the music, and the spacecraft and buildings, which are modelled in Blender by a script.
Launch satellites for income. Every launch leaves hardware in orbit, and debris collisions can cascade (Kessler syndrome).
The world is 3D with real orbital mechanics: every tracked object flies its own Kepler orbit.

## Run
1. Open this folder with Unity **6000.7.1f1** (6.7 LTS). The first open downloads packages and imports the TextMeshPro essentials. If Unity asks to enable the new input backends, either answer works.
2. Press **Play** in any scene, including the default empty one. `Bootstrap` builds the camera, simulation, views and UI at runtime.

Controls:
- **H**: slide every panel off its edge for a clear view, or bring them all back. Click a panel's tab to move just that one. Remembered between sessions.
- **Space**: Launch. Hold it (or hold the button) to preview the flight; release to launch, Esc or drag off to cancel.
- **C** (hold, or hold the SWEEP button): sweep the selected band with your guns, paid per second whether they hit or miss (free with *Lasers*). They fire at small debris all the time, and at one tracked object every 2 s. A window shows them at work up close (see *Feedback*). **1–3**: select the band. **P**: cycle the orbit plane. **A** (or the AUTO button): switch the auto-launcher on/off once unlocked. **Shift+A** (or the band button beside it): choose the band it launches to.
- **L** (or the strip above LAUNCH, once a ship is unlocked): what the next launch carries, a satellite, a Hunter Ship or a Sweeper Ship (see *Cleanup ships*).
- **F** (or the LAUNCH CAM button): close-up camera that chases the newest launch from the pad to orbit, then stays on the new satellite. Drag to circle it, or middle-drag to orbit it freely; scroll to zoom, F or Esc to go back. During the climb a telemetry panel (bottom right) shows time, altitude, speed and g-force; after it, the orbit and live checks: vis-viva energy match, energy drift (zero unless drag), and an independent RK4 integration compared against the Kepler propagation.
- **Z** (or the pause button in the top bar): stop the clock, and go on. While it is stopped you can still look around, plan, buy, launch and dodge; what you order plays out when time runs again. Only sweeping has to wait.
- **T** (or the speed buttons): game speed ½x, 1x, 2x, 4x, 8x. **Shift+T** goes back a step. Picking a speed also ends a pause.
- **S** (or TRACKER): satellite tracker, in place of the upgrades panel. Lists every cleanup ship and working satellite with the lifespan it has left, and fits or switches its modules (see *Satellite modules*). Click a satellite to watch it up close; click it again (or Esc) to go back.
- **D**: dodge the collision that comes first (see *Collision warnings*). Click a warning to watch its satellite.
- **O** (or ORBITS): draw the orbit path of every satellite in the selected band. The launch cam always shows its target's orbit.
- **M** (or MINING): asteroid mining. Shows the asteroid (**Tab** for the next one) and two ready-made flights to it, the cheapest and the fastest (**N** swaps). **Enter** (or SEND SHIP) sends the ship. It waits for its launch window, flies there, loads ore and lands with the money; the panel follows it all the way.
- **B** (or MOON): the Moon base. Pick a building (**Tab** for the next one) and a flight, the cheapest or the fastest (**N** swaps). **Enter** (or BUILD) sends the cargo ship; **W** follows it down to its landing. Zoom out to see the whole way there.
- **Esc** (or MENU): pause menu with Resume, New Game (click twice; it deletes the save), Quit and the music volume. The game is paused while it is open.
- **Date** (top bar): an in-game calendar from Sputnik 1 (4 Oct 1957), running fast (20 days per game second, `GameConfig.calendarDaysPerSecond`). It stops for good the moment any band goes into Kessler runaway.
- **V**: mute or unmute all sound, music included (remembered).
- **Middle-drag**: orbit the camera freely, in any direction and over the poles, in every view (planet, Moon, close-up). It can start anywhere, even on top of a panel. A left or right drag beside the panels does the same, but keeps the close-up's horizon level. **Scroll**: zoom. **R**: reset the view.

## Android
1. In the Unity Hub, add **Android Build Support** (with OpenJDK and the SDK & NDK Tools) to Unity 6000.7.1f1.
2. Open the project and choose **Tools > Orbital > Build Android APK**. It sets everything up and writes `Builds/Android/Orbital.apk`; copy that to the phone and open it. With a phone on USB (USB debugging on), **Build Android APK and Run on Phone** installs and starts it.

It needs a 64-bit phone and plays in landscape. The app has the project's product name, the package name `com.orbital.launchdebris` and a debug signature: for a store release, change those in Project Settings > Player. To see the phone layout without a phone, play in the Device Simulator (Window > General > Device Simulator).

Touch controls:
- **Drag** to turn the view, **pinch** to zoom, drag with **two fingers** to turn freely, **double tap** to reset.
- **Tap** an object in space for its details, tap elsewhere to close them. **Hold** any button to read what it does.
- Hold LAUNCH to preview the flight and let go to launch, or slide off it to cancel. Hold SWEEP to sweep.
- **Back** closes the open panel, then opens the menu, which also has a sound switch.

Phones get a compact interface (`ScreenLayout`, `UIController.Compact`): shell cards, goal and log share the left panel, the right side shows one panel at a time, and LOADOUT opens band, orbit plane and add-ons above the dock. Tablets get the full one. While another app is in front the game stands still, and it catches up when you return, like after a restart. If a phone cannot hold the frame rate, the game lowers its resolution (`RenderScaler`).

### Feedback
- **Music**: the files in `Assets/Resources/Orbital/Music` are the playlist (`MusicPlayer`). To use your own, delete the three there and drop yours in (.mp3, .ogg or .wav); there is nothing else to change. They play in order of file name; a single file loops. Three original ambient tracks are included.
- **Sound**: every sound effect is synthesised at startup (`GameAudio`), with no audio files. They are soft and low, with slow attacks and a light echo, and the notes are ones the included music shares. Launches rumble, new satellites and ships chime, collisions boom far off, guns thud, lasers sigh, purchases ring, and a refused launch plays two low notes. `Synth.Make` sets each one's loudness. Busy events are rate-limited, and events outside the selected band play quieter.
- **Popups**: `+$x/s` where a satellite starts earning, `-$x/s` where one is lost, `+$x` for an asteroid, `-N debris` while sweeping, `MISSED` where your shot at a tracked object went past, and `-$cost` beside the money counter for each spend.
- **Sweep window** (`SweepCam`, `SweepWindow`): opens while you sweep, with a second camera beside the debris being hit, at its real place in orbit. Tracers fly up at the piece, past it as often as the guns really miss, until one breaks it up (a laser beam locks on and burns through it instead); then it cuts to the next one, in slow motion at every game speed. Smaller pieces around it are shot at as fast as the sweep fires (at most a few at once), and tracked objects are hit or missed as in the simulation. The models are stand-ins: the simulation only counts small debris. Below the picture: pieces cleared, rate, share of rounds that hit, price, and progress to the next shot at a tracked object.
- **Money counter**: rolls towards the real figure, punches on income, flashes red on spends. A launch you can't afford shakes the button.
- **Impacts**: screen-sized shockwave rings and camera shake for launches, losses, breakups, ore landings and runaway. In orbit, an explosion always means a collision; reentering debris vanishes without a flash or a sound.
- **Danger**: as a band nears runaway, its ring throbs, the edges of the view pulse red and a heartbeat speeds up. Banners warn when a band becomes crowded and again when it nears a cascade.
- **Milestones**: a "next goal" strip above the mission log (satellite counts, new bands, money earned, asteroids, clean busy bands). Reaching one plays a fanfare banner. They are cosmetic, with no rewards, so balance is unchanged.

### Manual editor steps
- If you made `Assets/Resources/GameConfig.asset` with an earlier version, delete or recreate it (**Tools > Orbital > Create GameConfig Asset**). An old asset keeps the old balance values, which override the new defaults.
- None for colours, input or player builds: the project switches itself to linear colour space, keeps the instanced shaders in builds, reads input through whichever system is enabled, and ships its shaders from `Resources`.

### Look
- **Scene**: day and night Earth with city lights, clouds and scattering atmosphere, Milky Way sky, satellite trails, and a post stack (HDR bloom, tone mapping, vignette, grain) in `Assets/Resources/Orbital/Shaders`.
- **Interface**: frosted-glass panels over the live scene. The canvas is 1920x1080 at 16:9 (1240x560 on phones) and grows on wider or taller screens, so panels never overlap.
- **Panels** (`Drawer`): all docked to an edge, leaving the middle clear. A hidden panel leaves a tab with its key figure (money, worst risk, affordable upgrades, launch cost), and the planet recentres and grows into the space. Hover a dock button for its full effect (`Tip`).
- **Fonts**: Chakra Petch and Saira Semi Condensed, both under the SIL Open Font License (texts next to the fonts in `Assets/Resources/Orbital/Fonts`).
- **Render pipeline**: Unity 6.7 still supports the built-in pipeline but marks it deprecated. Moving to URP would mean porting the shaders and `PostFx`.

## 3D models
The satellites, ships, rockets, Moon lander, Ground Laser and Moon base are built by `Art/spacecraft.py` in Blender (`Art/kit.py` holds the shapes it uses).
- **Play**: nothing to install. The finished models are in `Assets/Resources/Orbital/Models`.
- **Change them in the script**: `pip install bpy` (Blender as a Python module), then `python Art/spacecraft.py`. It takes a few seconds and rewrites the models and `Art/spacecraft.blend`.
- **Change them by hand**: edit `Art/spacecraft.blend`, then `blender -b Art/spacecraft.blend -P Art/spacecraft.py -- --export`. Running the script without `--export` overwrites edits made by hand.

What keeps them cheap:
- *Two versions of everything that flies*: `_LOD0` (460 to 3,500 triangles) in the launch cam and the sweep window, `_LOD1` (about 90 to 580) for the map, where everything is a few pixels wide. `ObjectsView` picks by size on screen. Buildings always show at about the same size and need only one (up to 7,600).
- *No textures*: colour, baked corner shadows and glow (alpha) are in the vertices, so each kind of object is still one instanced draw with the game's own shader.

Asteroids and the small junk in the sweep window are still built in code.

## Layout
```
Art/           spacecraft.py (every spacecraft and building), kit.py (modelling kit), spacecraft.blend. Outside Assets, so Unity ignores it.
Assets/Scripts/
  Physics/     Vec3d, OrbitalElements (+ Kepler), OrbitMath (drag, Hohmann, launch geometry, closest approach), AscentProfile (the climb to orbit), ReturnProfile (a reusable stage's flight home), Atmosphere,
               MoonOrbit, LunarPath (the last part of a flight to the Moon), BreakupModel (NASA standard breakup model), PhysicsConstants. Pure C#, doubles, no Unity.
  Core/        GameConfig, ShellConfig, SpaceObject (+ LaunchRecord), Asteroid, LaunchMods, Payload, GameInput, GameState, ShellState,
               SimEvent(Buffer), UpgradeDefinition, MoonBuildingDefinition, SaveSystem, GameController, Bootstrap, ScreenLayout (phone, tablet or computer; cutouts), TouchInput (gestures), Wording (texts for touch screens), ...
  Simulation/  Milestones, SimulationService (+ .World: objects, launches, conjunctions, flux, breakups; + .Ascent: the climb in slow motion, the booster's return; + .Recovery: asteroids,
               mining missions; + .Moon: cargo flights and the Moon base; + .Modules: satellite modules, lifespan drain; + .Ships: Hunter and Sweeper Ships, Ground Laser; + .Guns: hits and misses, lasers), Modifiers,
               BalanceSimulator, BalanceTargets
  View/        OrbitCamera, LaunchCam, SpaceBackdrop (sun, stars, Milky Way), EarthView (+ EarthSurface, Noise3D, SphereMesh), PostFx (bloom, tone mapping), TrailsView, OrbitTracks, ObjectsView (GPU instanced; + ShipModels, which loads the Blender models), GroundLaserView, DebrisCloudView, EffectsView (event FX, shockwaves, shake), GameAudio (synthesised sound), MusicPlayer,
               SweepCam (the sweep window's camera), SweepModels (detailed junk),
               LaunchPreview, RecoveryPreview, AsteroidView, MoonView (+ MoonSurface), MoonFlightView, Trajectory, WorldSpace, ViewColors, RenderScaler (resolution on phones)
  UI/          UIFactory, UITheme (generated panel sprites, glass), UIIcons, UIFonts, UIEffects, UIController (+ .Compact: phones), Drawer (panels that slide off their edge), Tip (tooltips), PayloadPicker, PauseMenu, HoverInfo, FollowDebugPanel, RecoveryPanel, MoonPanel, SatelliteTracker, BufferedText, ShellStatsRow, UpgradeRow, EventLogView, HoldButton,
               FloatingText (popups), Banner, MilestoneTracker, DangerOverlay (red alarm tint + warnings), SweepWindow (the guns or lasers up close)
  Editor/      BalanceSimMenu (Tools > Orbital > ...), TmpEssentialsImporter, ProjectSetup (linear colour space, what builds would drop), AndroidBuild, MusicImporter (streams files dropped into the music folder), ModelsImporter (import settings of the models)
  Tests/       PhysicsTests, SimulationTests, SaveSystemTests, GameCalendarTests, ModelTests, WordingTests (EditMode)
```
The simulation is authoritative and deterministic. Views only read `State.objects`, `State.launches` and events, and propagate orbits to a smooth render time. Commands go through `GameController`.

## Physical model
Units: Earth radii and game seconds. Gravity, the Earth's size, spin and bulge, orbit heights, speeds, periods and delta-v are the real ones.

**What is not to scale**, so that a game fits in an evening (all in `GameConfig`):
- *Time*: 1 game second = 10.4 real minutes (one Earth day = 138 s, an ISS-height orbit = 9 s).
- *Orbital decay* runs 150,000× faster on top of that (`dragSpeedup`). Its shape is real: which orbits decay first, and how.
- *Collision sizes* are enlarged (about 20 km for a satellite). With true sizes, collisions would take decades.
- *Satellite lifespans, the calendar and debris counts* are game values.
- *The climb to orbit* plays in slow motion: nine real minutes take 7 s on screen (`ascentTime`) instead of 0.9. It speeds up to game speed as the engine stops.
- *Left out*: the pull of the Sun, and of the Moon on everything but the ships that go there. Real asteroids are not captured this easily: the braking burn at the start of their orbit is a stand-in.

- **Bands** (real altitudes): LEO 130–2,200 km, traffic near 765 km; MEO up to 25,000 km, ring at the GPS altitude of 20,200 km; GEO at 35,790 km, over the equator for the lowest plane: those satellites hover over one spot. The camera frames whichever band is selected.
- **Scale on screen**: objects are drawn a few pixels wide wherever they are, like a tracking map, so the real gaps between them show at every zoom. Only the launch cam's target is drawn as a big model.
- **Orbits**: two-body Kepler propagation plus secular J2 (planes precess, apsides rotate) with the real value, so polar LEO is sun-synchronous. Burns only change speed: every flight is one continuous path.
- **Drag**: the real atmosphere (CIRA-72 density table up to 1,000 km and beyond), averaged round the orbit. The apoapsis drops first, then the whole orbit sinks, and the object reenters. LEO debris decays in minutes. MEO and GEO debris stays forever, as in real life. Spent core stages reenter within seconds. Dead satellites sink too; with the *Onboard Deorbit* upgrade they unfold a sail and fall 5 times faster.
- **Planes**: three inclination families: 28° (0° for GEO), 53° and polar 98°. Harder planes cost more, pay more (up to +15%) and cross more traffic. In GEO the equator pays best.
- **Tracked objects**: satellites, dead satellites, boosters, upper stages, fairings, fragments and rockets in flight, up to 2500.
- **Conjunctions**: a 3D grid hash finds tracked-tracked approaches. Contact happens at the closest approach within each tick.
- **Collision warnings** (`SimulationService.Warnings`): every large object is flown 20 seconds ahead exactly as the simulation will move it, so a hit on a satellite is announced before it happens and is never wrong. Both objects are marked, and a card above the dock counts down with the choices:
  - *Dodge*: a small burn, and one orbit later a second one to come back. The fuel costs 10% of the satellite's lifespan.
  - *Shield*: fit it or switch it on, and it survives 80% of hits.
  - *Pull down*: burns up the debris for good, for 25% of a launch into that band. Cleanup also takes such debris first.
  - Or do nothing and lose the satellite.

  Launches, dropped stages, retired satellites and debris pulled down are timed to miss everything large for those 20 seconds, so they never hit without a warning. Only fragments of a fresh crash can come sooner. Rockets on their way up can only be hit by small debris.
- **Untracked debris**: small debris is a count per band and family, spread through LEO but concentrated round the ring in MEO and GEO, where the traffic is. It hits things through a kinetic-gas flux, `n · σ · v_rel`. Relative speed depends on the angle between planes, so polar debris hits a 28° satellite harder than debris in its own plane.
- **Breakups**: NASA standard breakup model. A hit above 40 J/g is catastrophic; a weaker one, usual in MEO and GEO, knocks a satellite out and leaves it up there dead. The fragment count follows `0.1 M^0.75 L^-1.71`, fragments get log-normal Δv, and big fragments become tracked objects while small ones join the untracked cloud.
- **Launches**: they lift off from a 28.5° latitude site on the rotating Earth. Δv depends on the target band and the plane, so polar launches cost more (rocket equation) and the cost is shown on the plane buttons. The flight is:
  - the climb to a 383 km parking orbit, simulated (`AscentProfile`): thrust, fuel burn, gravity and air drag. Straight up, a gravity turn, side boosters off after 150 s, then the core stage steers all the way to orbit, like the rocket that launched Sputnik. It needs about 9.5 km/s, which is what the price is based on;
  - a coast in the parking orbit when needed;
  - Hohmann transfer;
  - fairing jettison;
  - circularization at apogee (for GEO also the turn onto the equator, then one slow lap to reach its slot).
  The core stage and upper stage stay in orbit as real objects. The side boosters fall into the sea.
- **Launch price**: a rocket at a fixed price, plus a crowding fee (`SimulationService.GetCrowdingFee`). The fee follows everything in the band: satellites, those on their way, large debris, and small debris (20 pieces count as one object). It equals the rocket's price at 15 objects in LEO, 12 in MEO and 8 in GEO, and climbs with their number to the power 2.5. A lost satellite leaves about as much debris as it was, so losses never make launches cheaper; cleaning up does. The launch button and its tooltip show both parts.
- **Launch mods**:
  - *Reusable Booster*: no core stage left in orbit. It flies home by itself, simulated (`ReturnProfile`): a braking burn, reentry and a glide back to the pad on fold-out wings, steering like the Space Shuttle. That takes about 11 s. After a polar launch the Earth has turned the pad too far away, so it circles for about a minute (half a day of game time) until the pad comes back under its orbit. It avoids traffic, so it never collides.
  - *Stage Disposal*: the upper stage deorbits.
  - *Deorbit Kit*: the satellite burns into the atmosphere at end of life. Free once *Onboard Deorbit* is maxed, which does the same for every satellite.
  - *Rideshare*: three smallsats per launch for +80%, so each satellite costs about 40% less. The catch: they live 0.6× as long and the dispenser leaves 2 extra small debris.

  Hover an add-on button for its live effect on the selected band (debris per launch, without → with).
- **Satellite modules** (in the satellite tracker, per satellite, for a whole band, or for new launches). They change the satellite's model, and how fast its lifespan runs down; the factors multiply (`GameConfig`, Satellite modules section):
  - *Debris Shield*: an energy bubble that stops 80% of debris hits, but burns lifespan 1.25x as fast while it is on. Once fitted it switches on and off for free.
  - *Solar Panels*: two more pairs of wings, lifespan x0.7 as fast, +25% income.
  - *Ion Drive*: fuel tanks and a glowing engine, lifespan x0.8 as fast, +15% income. All three together drain x0.7.

  Fitting costs what the module adds to a launch at that moment (+15%, +30%, +20%). A shield picked for new launches also protects the rocket on its way up.
- **Guns** (`SimulationService.Guns.cs`): your own on the ground, which sweep a band by hand, and the one on each Hunter Ship. A hit destroys debris of any size and leaves nothing behind. But only 50% of the rounds hit; *Fire Control* raises that to 85%, and never higher (`GameConfig.gunAccuracy`, `maxGunAccuracy`). A miss costs as much as a hit: money when sweeping, a reload for a Hunter Ship.
- **Lasers** (*Laser Weapons*, $50K, needs *Fire Control* at level 5): replace your guns and those of all Hunter Ships. 98% of the shots hit (`GameConfig.laserAccuracy`), they come 50% faster, and there is no ammunition to pay for: sweeping is free. The Hunter Ships change model, from `GunHunterShip` to `HunterShip`.
- **Cleanup ships** are launched like satellites, into the selected band and plane (`SimulationService.Ships.cs`). They earn nothing and cost nothing to run, add to the crowding fee, last twice as long as a satellite there, can be destroyed like one, and burn up when they wear out. The rocket costs 4x a satellite's; the crowding fee is the same. Once *Auto-Launcher* is on, it replaces them as they wear out. They take the satellite modules, but not Rideshare.
  - *Hunter Ship*: its gun (later its laser) destroys large debris within range, threats to satellites first, then the nearest. One shot every 12 s to start with, hit or miss.
  - *Sweeper Ship*: collects 1.5 small debris a second in its band, to start with.

  In MEO and GEO ships fly a little above or below the ring, so they drift round it and reach everything.
- **Ground Laser** (needs *Laser Weapons*): a station on the turning Earth, near the launch site. It shoots down the small debris of LEO that is over it, paid per piece, so with little debris about it has to wait.
- **Asteroids**: 300 m to 10 km wide, one every 7–14 minutes, and they stay 10–15 minutes. Nearly all orbit far beyond GEO (at least 57,000 km up); about 1 in 20 swings down among the satellites. Small ones are the most common, as in space.
- **Mining missions**: the planner tries every meeting time and flies the real thing: lift-off when the pad is under the right plane, a coast, half a transfer orbit that ends exactly at the asteroid, a burn to match its speed, and a burn home. The price follows the rocket equation. Ore pays by asteroid size and by your income at launch, so missions stay worth it all game. Only debris can stop a ship.
- **Moon base**: the Moon opens once you have earned $10M and have a satellite in GEO. Each cargo ship that lands adds a level to its building, and its bonus starts at touchdown (`GameConfig.moonBuildings`; 5 levels each, every level costs 3x the last):
  - *Ice Mine* (south pole): launches cost 10% less per level.
  - *Solar Field* (Sea of Tranquility): satellites earn 10% more per level.
  - *Far-side Radar*: small debris hits satellites 15% less per level.

  The Moon has its real size, distance and orbit. A ship climbs from the parking orbit to where the Moon will be, falls in once the Moon's pull takes over, brakes into an orbit 110 km up, drops to 15 km and lands at its site, like Apollo. The cheapest flight lands in 11 to 15 minutes, the fastest in about 6 for some 10 to 25% more. On its way up through the bands debris can destroy it.
- **Auto-launcher**: has its own target band, so selecting another band does not redirect it. It skips launches that would not earn back at least twice their price, and says why it waits: "needs $25K", "band full" or "too much debris".
- **Upgrades**: the Cleanup tab appears the first time a band with satellites reaches 3% risk or loses a satellite to debris. Each of the 20 upgrades has its own job (`UpgradeDefinition.After` locks one until another is far enough; its card says which):
  - *Launch*: *Bulk Contracts* cut every launch price, *Traffic Control* cuts crowding fees by 5% per level. *Pad Turnaround* speeds up launches by hand and by the *Auto-Launcher*. *Clean Separation* catches fairings and small pieces; boosters and upper stages need the add-ons above.
  - *Satellites*: *Better Transponders* raise all income, *Global Network* pays per band with satellites in it, so losing a band to a cascade costs that share too. *Compact Buses* get hit less, *Collision Avoidance* dodges by itself: 2 large objects a minute and 20% of small debris hits per level.
  - *Cleanup*: *Hunter Ships* and *Sweeper Ships* unlock the two ships; further levels make those in orbit work 30% faster too, and give hunters 15% more range. *Ground Laser* builds the station and makes it stronger. *Targeting Data* speeds up all three, *Debris Catalog* makes the guns you sweep with fire faster, and *Fire Control* makes all guns hit more often. At its top level it opens *Laser Weapons*, which in turn open the *Ground Laser*. *Salvage Contracts* refund 25% of all cleanup spending per level and pay a bounty for every large object cleanup destroys or pulls down (bigger in hot bands).
  - Upgrades that were merged (*Solar Arrays*, *Drag Sails*, *Radar Network*, *Debris Tugs*) are converted when an older save loads (`GameState.WithRetired`).
- **Risk**: `1 - exp(-hit rate × lifespan)`, the chance that a satellite is lost before it expires. It fills the bar on the band card. Small debris cannot be seen coming, so the card also says what it costs now, such as "1 loss / 4 min".
- **The core tension: greed vs. sustainability.**
  - *Hot-band premium*: a crowded band pays more. Income per satellite rises with the band's risk, from the gold line (10%) to +75% at the red line (60%), and drops to zero the moment the band goes runaway. The same risk destroys satellites and lowers sustainability, so the best play is to run a band hot and sweep it back before it tips over.
  - *Cascade pressure*: how close a band is to runaway (100% = the Kessler criterion below). At 80% the log warns once; it re-arms below 60%.
  - *Near misses*: small debris passing close to a satellite blinks amber and shows as near misses per minute on the band card. About 12 per real hit. Display only: they run on their own random stream and never change the simulation.
- **Runaway**: Kessler criterion. A band is in runaway when debris-debris collisions alone would double its debris faster than drag and cleanup remove it.
- **Offline progress**: coarse 1 s steps without tracked conjunctions.
- **Saves**: version 5. Version 4 saves with *Capture Nets*, *Debris Tugs* or *Sweeper Drones* get free ships in every band with satellites, one per three levels. Saves from before the Moon base start with an empty Moon. Older saves lose asteroids and the ships sent to them; everything else carries over. Version 2 saves (compressed space) have their orbits moved to the same relative place in the real-scale bands; flights in progress are dropped. Version 1 saves migrate too.

## Tools menu
- **Tools > Orbital > Run Balance Sim**: runs the three scripted strategies (ignore cleanup, clean early, ride the hot zone; the last two also act on collision warnings) headlessly and logs money, debris, risk and runaway timing at 2/5/15/30 minutes, plus PASS/FAIL for each balance target.
- **Create GameConfig Asset**: writes `Assets/Resources/GameConfig.asset` so you can tune values in the Inspector. Once it exists, the asset overrides the code defaults.
- **Build Android APK** / **Build Android APK and Run on Phone**: see *Android*.
- **Delete Save File** / **Open Save Folder**.

## Tests
Window > General > Test Runner > EditMode > Run All.
- Physics against real reference values: ISS, GPS and GEO periods and speeds, escape speed, sun-synchronous precession, atmosphere density, drag against numerical integration, and the breakup model.
- The climb: reaching orbit in every direction, obeying Newton's laws, matching the launch price, leaving the pad and joining the orbit without a jump.
- The reusable booster's flight home: landing softly on the pad from every orbit, with only gravity and air acting on it after the braking burn.
- Geostationary satellites hovering, launches without jumps, mining missions meeting their asteroid.
- Flights to the Moon: one unbroken path from the pad down to the site, cheapest and fastest, cargo lost to debris, bonuses starting at touchdown.
- The crowding fee: what it counts, crashes in every band not lowering it, and cleaning up lowering it.
- Launch lifecycle and mods, plane costs, n² collision scaling and inclination-dependent flux.
- Collision warnings: on time, always right, never missing, and every way out of one.
- Conjunctions, shields, expiry, v1 migration, save/load and determinism, offline cap.
- Balance targets: early income, debris at 5 minutes, dirty LEO runaway at 10–20 minutes, the clean strategy never running away, clean out-earning dirty, and riding the hot zone staying out of runaway within 15% of clean earnings (averaged over four seeds, which run at the same time).
- Cascade pressure matching the runaway criterion, the critical warning, the hot-band premium, near misses not changing outcomes, Salvage Contracts and Rideshare.
- Upgrades: every level of every upgrade changes something, cards match the numbers, and retired ones convert once.
- Guns: how often they hit, the cap, paying for misses, and hits leaving nothing behind. Lasers: what unlocks them, hit rate, speed, free sweeping, and old saves keeping their Ground Laser.
- Cleanup ships and the Ground Laser: price, orbits, wearing out, what each one shoots or collects, only hitting what is overhead, automatic replacement, working offline, and version 4 saves getting theirs.
- Models: every one there with its colours, facing the right way at the right size, and light enough for the map; a model for every level of the Moon base.
- Satellite modules: lifespan drain and its offsets, fitting, switching shields, whole-fleet fitting, new launches.
