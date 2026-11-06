# WareFlow in Unity

The game moving from Electron, Three.js and TypeScript (`src/`) to Unity 6. The plan, what carries over and the order
of work are in the port plan (a Claude Doc shared in the project). This folder holds:

| Path | What it is |
| --- | --- |
| `WareFlow/` | The Unity 6 project (6000.6.8f1, Universal Render Pipeline, Input System), made from the 3D URP template |
| `WareFlow/Assets/WareFlow/Sim/` | The simulation in C#: a translation of `src/game` (model, config, data, layout, systems, commands, network, saves). Assembly `WareFlow.Sim`, no engine references, C# 9 |
| `WareFlow/Assets/WareFlow/Game/` | The Unity side: the world view, camera, HUD and title screen (UI Toolkit), sound, settings, the game runner and its save slots; Steam to come |
| `WareFlow/Assets/WareFlow/Scenes/WareFlow.unity` | The game's scene (build scene 0) |
| `Sim/WareFlow.Sim/` | The same simulation sources compiled as a .NET library (netstandard2.1), so tests and tools run without the editor |
| `Sim/WareFlow.Sim.Tests/` | xUnit tests. `Fixtures/*.json.gz` are what the TypeScript game computes, for the port to be checked against |
| `Sim/WareFlow.Sim.Tools/` | Headless runs of the simulation (acceptance, peaks, soak, career, trace; to come) |
| `Sim/Dump/` | The scripts that write the fixtures from the TypeScript sources |

## Playing it in the editor

Open `unity/WareFlow` in Unity 6000.6.8f1 (Unity Hub → Add), open `Assets/WareFlow/Scenes/WareFlow.unity` and press
Play. The title screen opens over a live world: Continue, New game (with the guided first shift) or Quick start, the
three save slots (load, export, delete), Import a save, Settings and Quit. Untick **Show Title** on the WareFlow
object's Game Runner to go straight into a game (slot 1 if it holds a career; tick **Unit** for a new career's unit).

- Space pauses and resumes; 0, 1, 2, 4 and 8 set the speed, as in the original game.
- Right-drag turns the camera, middle-drag or WASD and the arrow keys pan, the wheel zooms, Q and E turn.
- Click a truck, forklift, door or person for its panel and orders (dock assignment, hold, priority, staging, send
  away; charge, automatic work, service; door repair and direction).
- Decisions come up as a card at the bottom with their options and timer.
- The career on screen is saved to its slot every 30 seconds of play, on Menu and on quitting
  (`%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves\slot1.json` … `slot3.json`; the save format is the original
  game's, field for field, so a save exported from the original imports here). Settings live beside them in
  `settings.json`. `-wareflowSaveDir <folder>` on the command line uses another folder (checks).

## Building the Windows player

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe" -batchmode -quit -projectPath unity/WareFlow `
  -executeMethod WareFlow.Game.EditorTools.BuildTools.Windows
```

(or WareFlow > Build Windows player in the editor) builds `unity/Build/WareFlow/WareFlow.exe` with the sounds' credits
beside it. `WareFlow.exe -wareflowSmoke -wareflowShot shot.png` checks a build: a new game that never touches the saves,
the screen written to the picture after ten seconds, then it quits. Nothing signs, packages or publishes the build.
The GitHub copy only checks for a newer release at launch and links to it (`Game/UpdateCheck.cs`).

## Running the tests

```
pwsh unity/Sim/test.ps1
```

The .NET 9 SDK is all it needs. `pwsh unity/Sim/test.ps1 --filter LayoutTests` runs one class. The tests compare the
C# simulation with the TypeScript game: the layouts, the maths, seven whole-game scenarios over up to three game days
(every value of the game state at every snapshot), and four saved careers from 1.4.0 to 1.11.0 loaded and played on as
a network of sites.

### The original's unit tests

`WareFlow.Sim.Tests/Ported/` holds the TypeScript unit tests (`tests/*.test.ts`) in C#, on the same shared helpers:

- `Harness.cs` is `tests/harness.ts`. `harness(opts)` is `Harness.Create(tutorial:, seed:, start:)` (named options, as
  the original's object literal: `Harness.Create(start: "unit")`), returning a `SimHarness` (the original's `Harness`)
  with `sim`, `cmd`, `s`, `L()`, `Ctx()` and `Run(seconds, until)`. `ClassicUnit`, `Quiet`, `AutoResolve`,
  `FillRacks` and `Fingerprint` keep their names; `Spread(s, "traffic", x)` is `{ ...s, traffic: x }` and
  `Stringify` is `JSON.stringify` as V8 writes it. A fingerprint compares with other fingerprints made in C#, not with
  the TypeScript game's string (key order and null members differ).
- `Invariants.cs` is `tests/invariants.ts`: `CheckInvariants` (locks, pallets, tasks, numbers; each also on its own)
  with the original's messages word for word, `FootprintDepth` and `FootprintsOverlap`.
- `HarnessTests` and `InvariantsTests` check both against the TypeScript helpers (`Fixtures/harness-ts.json.gz`, made
  by `Dump/harness-dump.ts`): the same runs to the same ticks and states, the same footprints, and the same violation
  lists for states broken one way at a time.

`pwsh unity/Sim/test.ps1 --filter FullyQualifiedName~WareFlow.Sim.Tests.Ported` runs them all.

## Refreshing a fixture

From the repository root, with the TypeScript game's `node_modules` in place:

```
npx.cmd tsx unity/Sim/Dump/layout-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/layout-ts.json
node unity/Sim/Dump/math-dump.mjs unity/Sim/WareFlow.Sim.Tests/Fixtures/math-ts.json
npx.cmd tsx unity/Sim/Dump/sim-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/sim-ts.json
npx.cmd tsx unity/Sim/Dump/save-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/saves-ts.json
```

(and the others in `Dump/` the same way, such as `npx.cmd tsx unity/Sim/Dump/harness-dump.ts
unity/Sim/WareFlow.Sim.Tests/Fixtures/harness-ts.json`), then gzip each to `*.json.gz` and delete the `.json`. The save dump reads `tests/fixtures/saves`, copied to
`Fixtures/saves` for the C# side.

## Screenshots from the command line

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe" -batchmode -quit -projectPath unity/WareFlow `
  -executeMethod WareFlow.Game.EditorTools.SceneTools.Shot -shotOut shot.png -shotTicks 27000 -shotTarget -14,8 -shotDistance 105
```

renders the world (not the HUD) after so many ticks of a new game; `-shotUnit` starts the unit instead. Run it without
`-nographics`.

With the HUD, as a player sees it (the main scene in play mode; slot 1 is neither read nor written):

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe" -batchmode -projectPath unity/WareFlow `
  -executeMethod WareFlow.Game.EditorTools.HudShot.Run -shotOut hud.png -shotTicks 36000 `
  -shotTab overview,contracts,staff -shotSelect truck:first,forklift:first
```

writes `hud-tab-overview.png`, `hud-tab-contracts.png`, … and `hud-truck-first.png` beside `-shotOut` (a single shot
is written to `-shotOut` itself). Leave out `-quit`: it quits once the pictures are written. In `-shotSelect`,
`run:N` runs the same game on by N more ticks before its picture (10,800 ticks are an hour on the site clock, so
`run:80000` takes the noon game into the evening), `zoom:D` clears the selection and sets the camera's distance,
`look:x:z:d` closes the panel and puts the camera on a plan point (`look:x:z:d:yaw:pitch` turns it too; yaw 15 looks
north, 195 south), `cutaway:on` (off, auto, setting) overrides the Cutaway setting for the pictures that follow, `weather:rain` (snow, fog, overcast, site) forces
the weather, `cash:N`, `level:x`, `upgrade:Id` and `conveyor:D1` set the game up, `title:menu` and
`title:settings` open the title screen, and with `-shotSaves -wareflowSaveDir <folder>` also `new:quick`,
`new:guided`, `save:x`, `import:<file>` and `load:N` work the save slots in that folder. `-shotUnit` starts the
parcel hub.

## The world

The world is drawn from code, as the original's was: `Game/GeoBuilder.cs` builds each model from boxes, cylinders and
flats in three.js's frame with its colours in the vertices (`Game/P.cs` is the palette), and one material,
`Shaders/VertexLit.shader`, lights them with URP's physically based lighting and the original's tone mapping. The
vehicles, pallets and loads, racks and equipment, the building with its cutaway (walls drop and the roof lifts when the
camera comes close or something inside is selected), people, the yard and its surroundings, and the light of each hour
(`Game/Daylight.cs`), the markers and labels, the office block and car park, night lights, the weather, the conveyors and
the parcel hub's chute bank, the pallets inside a truck standing open at its dock, the dock gear (the leveller's deck
and lip, the bay lamp, the shelter's curtains: `Game/DockPose.cs`), contact shadows (`Game/ContactShadows.cs`), the
floor's and the yard's wear and standing water after rain, the ground's grain and concrete slabs (laid over the plan by
VertexLit's `_GroundTex`), the signs and dock plates, and the staff's work poses are in. The textures the original drew
on a canvas are drawn in code (`Game/WearTextures.cs`).

The Graphics setting (Ultra, High, Balanced, Low) sets the resolution, shadows, MSAA and the ground's texture; Upscaling
and Render scale draw the world smaller and scale it up with URP's FSR 1 (`Game/GraphicsQuality.cs`). The render
settings go on a copy of the URP asset made at start in a player build only, so the editor's own are never changed.

## Sound

`Game/GameAudio.cs` plays the original's samples (`Resources/Audio`, licences and sources in `Resources/Audio/CREDITS.md`, which
ships with the game): the yard's ambience, an engine or motor loop for each of the few busiest trucks and forklifts near
the view, and the simulation's one-off sounds where they happen. The listener stands where the camera looks, so sounds
fade out between 15 and 70 m from it, and closer views are louder, as in the original.

## The HUD

The HUD is UI Toolkit built in code (`Game/Hud*.cs`, widgets in `Game/UiKit.cs`): the top bar, the tabs, the
operations panel on the right with each tab's page (overview, contracts, stock, staff, upgrades, performance, goals,
dock schedule) and the page of whatever is selected, the decision cards and the notices. Every figure and sentence on
it comes from `Sim/UiModel`, the original HUD's view models in C#; `ViewTests` checks them against the TypeScript game
in seven scenarios, every eighth of a day (`Dump/views-dump.ts` makes `Fixtures/views-ts.json.gz`).

## Exactness

The port computes the same doubles as the TypeScript game, not merely close ones: `JsMath` reproduces V8's sin, cos,
atan2, exp (fdlibm), hypot and round, `OrderedMap` keeps the insertion order JavaScript objects iterate in, and
`Js.StableSort` is stable as `Array.prototype.sort` is. That is what lets a seeded run be compared tick for tick with
the original.

## Opening the project

Unity Hub → Add → `unity/WareFlow`, or from the command line:

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe" -projectPath unity/WareFlow
```
