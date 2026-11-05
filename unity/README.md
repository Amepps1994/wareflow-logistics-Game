# WareFlow in Unity

The game moving from Electron, Three.js and TypeScript (`src/`) to Unity 6. The plan, what carries over and the order
of work are in the port plan (a Claude Doc shared in the project). This folder holds:

| Path | What it is |
| --- | --- |
| `WareFlow/` | The Unity 6 project (6000.6.8f1, Universal Render Pipeline, Input System), made from the 3D URP template |
| `WareFlow/Assets/WareFlow/Sim/` | The simulation in C#: a translation of `src/game` (model, config, data, layout, systems, saves). Assembly `WareFlow.Sim`, no engine references, C# 9 |
| `WareFlow/Assets/WareFlow/Game/` | The Unity side: the world, camera, HUD, audio, input and window (to come) |
| `Sim/WareFlow.Sim/` | The same simulation sources compiled as a .NET library (netstandard2.1), so tests and tools run without the editor |
| `Sim/WareFlow.Sim.Tests/` | xUnit tests. `Fixtures/*.json.gz` are what the TypeScript game computes, for the port to be checked against |
| `Sim/WareFlow.Sim.Tools/` | Headless runs of the simulation (acceptance, peaks, soak, career, trace; to come) |
| `Sim/Dump/` | The scripts that write the fixtures from the TypeScript sources |

## Running the tests

```
pwsh unity/Sim/test.ps1
```

The .NET 9 SDK is all it needs. `pwsh unity/Sim/test.ps1 --filter LayoutTests` runs one class.

## Refreshing a fixture

From the repository root, with the TypeScript game's `node_modules` in place:

```
npx.cmd tsx unity/Sim/Dump/layout-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/layout-ts.json
node unity/Sim/Dump/math-dump.mjs unity/Sim/WareFlow.Sim.Tests/Fixtures/math-ts.json
```

then gzip each to `*.json.gz` and delete the `.json`.

## Exactness

The port computes the same doubles as the TypeScript game, not merely close ones: `JsMath` reproduces V8's sin, cos,
atan2, exp (fdlibm), hypot and round, `OrderedMap` keeps the insertion order JavaScript objects iterate in, and
`Js.Sort` is stable as `Array.prototype.sort` is. That is what lets a seeded run be compared tick for tick with the
original.

## Opening the project

Unity Hub → Add → `unity/WareFlow`, or from the command line:

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor\Unity.exe" -projectPath unity/WareFlow
```
