# Graphics round 7: a world that moves, and the tools brought up to date (11 November 2026)

Andrew asked, after 2.6.1, for big graphics and animation improvements (with levels, gameplay, the office and staff and
the world's realism in four other threads), for anything the work needs to be downloaded, and for every tool in use to
be on its latest version; then for the threads to be merged in order and published. This is the graphics and animation
lane, and it also carries the tools. Branch `claude/project-thread-tatl3p`, off main `76fd3ce` (2.6.1).

## What the pictures of 2.6.1 showed

The world was well lit and well built but stood still: the trees, hedges and shrubs never moved whatever the weather (the
flags streamed in a gale beside motionless trees), the crowns were smooth plastic blobs close up, a lorry or a car gave
off nothing in the coldest, wettest weather, the roof's plant breathed nothing out on a foggy morning, and the river and
the harbour were a flat pale blue with nothing moving on them. What round 7 adds is aimed at exactly those.

## What changed

### Wind in the trees (every preset)
Every tree crown, hedge and shrub on and around the site moves with the site's own wind, the breeze the flags already
streamed in, from the same way and as hard:
- a crown bends more the higher it stands (as a real tree does: with the square of its height), leans downwind as a gust
  goes through and sways back about its own period, each tree in a phase of its own;
- gusts run across the site in bands some 25-40 m apart, so the trees along a fence lean one after another;
- the leaves stir in a quicker, smaller motion, so a hedge rustles too;
- with the finer shading (Balanced and up on dedicated graphics), patches of leaves turn as the breeze runs over a
  crown and the light on it shimmers.

A fresh breeze barely stirs them; rain and snow bring more wind; fog lies in still air. The shadows sway with the trees
(the same offset in every pass). Still in Reduced motion, held while the game is paused.

### Leaves (every preset)
A crown, a hedge or a shrub is shaded as a mass of leaves rather than a smooth skin: broad clumps some 70 cm across,
lighter and darker masses where the leaves bunch, and in them sprays of leaves 15-20 cm across, each a shade of its own
and tipped its own way, with darker gaps between them and a waxy glint. The sprays fade out where a pixel would hold
several (they could only shimmer there); the clumps stay at every distance.

### The air round the vehicles: exhaust, spray, dust, vapour
Soft, ragged puffs, lit as the world is (the hour's sky light, the sun's, brighter looking towards the sun through
them), carried off by the wind:
- **Exhaust:** a lorry with its engine running shows a faint wisp from under its chassis behind the cab, a grey puff as
  it pulls away or puts its foot down, and in cold, damp air (rain, fog, snow, the night, the early morning) a white
  plume of vapour; the yard tractor's upright stack puffs upwards as it works; the lorries, buses and vans on the road
  outside do the same as they pull off, and a car's vapour shows in the cold.
- **Spray:** on a wet road a moving vehicle throws a mist up from its rear wheels, more the faster it goes and the wetter
  the road (in the rain most, less as the ground dries): the road's traffic and the interstate trail it.
- **Dust:** in a heatwave, off the parched yard behind a lorry and off the road behind the traffic.
- **Vapour off the roof:** on a cold, damp day the roof plant's fans and vents breathe out white plumes that stream
  downwind, seen from the opening view.

At most 1600 at a time, worked out on the CPU and drawn in one draw call; Balanced makes three quarters as many, Low
half; Reduced motion turns them off; nothing is emitted or moves while the game is paused.

### Moving water (Riverside and Eastport)
The river and the harbour were a flat pale blue. Now they are water as a drone sees it: dark and clear, lit by the sky
they reflect and the sun's glitter, with three trains of waves of different lengths running downwind at their own
speeds, rougher as the wind rises; in a shower the rain rings on all of it. Ultra and High reflect the barge and the
ship in it too (their screen-space reflections).

### For the pictures and the bench
- HudShot `film:N[:name]`: a picture every frame for N frames, the game's clock stepped a 30th of a second each, so
  what moves can be filmed; `puffs:x:z` puts a test plume at a plan point; each picture's log line says how many puffs
  are in the air and how hard the wind blows.
- `-wareflowBenchOff wind,puffs`: the foliage held still and no puffs made, to measure what they cost.

## Tools brought up to date

Checked on 11 November 2026 against each tool's own release feed.

| Tool | Was | Now | Notes |
| --- | --- | --- | --- |
| Unity editor | 6000.6.8f1 | 6000.6.8f1 | The newest supported release (3 November). 6000.7 is in beta (0b9 today) and Unity 7 in alpha: not for a release |
| URP, uGUI, Newtonsoft (Unity) | 17.6.0, 2.6.0, 3.2.2 | same | Built into 6000.6.8f1 / already the newest |
| Input System | 1.20.0 | **1.20.1** | The version 6000.6.8f1 bundles |
| Visual Studio integration | 2.0.28 | **2.0.29** | |
| .NET for the simulation's tests and tools | .NET 9 (SDK 9.0.318) | **.NET 11** (SDK 11.0.100) | .NET 9 left support on 10 November 2026; .NET 11 came out the same day and is supported to November 2028, as .NET 10 is |
| xUnit | 2.9.2 (v2) | **xUnit v3 4.0.3** | `xunit.v3.mtp-off`, so `dotnet test` and its `--filter` work as before; runner 4.0.1, Test SDK 18.11.1 |
| Newtonsoft.Json (.NET side) | 13.0.3 | **13.0.4** | |
| Node in CI | 24 | **26** | Node 26 became the LTS line on 28 October 2026 |
| npm packages | | newest | @types/node 26, three and @types/three 0.187, Electron 45.3, electron-builder 26.18, Vite 8.3.8, ESLint 10.14 and the rest raised to their newest; lockfile refreshed |
| GitHub Actions | checkout v7, setup-node v7, setup-dotnet v6, upload v7, download v8 | same | Already the newest majors |
| NSIS (the installer) | 3.0.4 (electron-builder's cache) | **3.13 when installed** | `build-installer.ps1` now uses an NSIS installed in Program Files before the old cache; 3.13's installers no longer use the low-integrity temp folder when elevated |

On the PC itself (each install asks Windows for permission, so they wait for Andrew): the .NET 11 SDK (needed to run the
simulation's tests once this branch is merged; a private copy in this thread's scratchpad ran them here), Node 26.13 LTS
(26.12.1 now), NSIS 3.13, Git 2.56.0.4, GitHub CLI 2.103, Python 3.14.10 and Visual Studio 2022 17.14.45. PowerShell
reports 7.6.10, as Andrew's rule says; 7.7.0 is out and is his call.

## Checks

- **Simulation on .NET 11 / xUnit v3** (a private .NET 11.0.100 SDK, the PC's system one being 9.0.318): the whole
  suite 1,334 passed, 0 failed, 25 skipped of 1,359 (2.6.1 on .NET 9: 1,334 / 0 / 25), 24 min. Its one failure on the
  first run was a real catch: the shipped third-party notices still named Input System 1.20.0 (fixed). Acceptance 19 of
  19. The peaks suite passes its gates and reproduces `tests/fixtures/peaks/baseline-hub.json` exactly (gates,
  summaries and all 216 run values), so the new runtime changes no number the game works out.
- **Web game's toolchain** (Node 26.12.1 on the PC, npm.cmd): typecheck, lint, the 762 TypeScript tests, the 19
  acceptance checks and the Vite build all pass on the new packages.
- **Player** (on 6b6e36e, the last code commit): build 183.8 MB (2.6.1: 183 MB), smoke 0 errors, save check 5 of 5 (the hub too), Steam
  self-test 111 of 111; every shader 0 messages.

## Frame rate

The player's own bench (`-wareflowBench`: the hub, 1920×1080 full screen, 10 s a preset), frames a second, the 2.6.1
release player against this pass, interleaved (2.6.1, this, this, 2.6.1) on the Intel GPU. The PC was busy throughout
(the four other round 7 threads' test suites, about a dozen dotnet and testhost processes), and a first pass at
15:38-15:58Z overlapped another thread's editor and player build, so it was repeated (16:00-16:13Z). Each figure is a
run; the runs drift (the second pair of each hour ran faster for both builds), so compare within a pair:

| Intel GPU | 2.6.1 | This pass |
| --- | --- | --- |
| 15:00 Ultra | 43.0 / 37.5 | 41.4 / 41.7 |
| 15:00 High | 76.1 / 68.0 | 74.8 / 74.9 |
| 15:00 Balanced | 90.5 / 79.7 | 89.4 / 88.9 |
| 15:00 Low | 133.6 / 111.8 | 133.4 / 132.7 |
| 22:00 rain Ultra | 33.8 / 38.7 | 33.9 / 37.6 |
| 22:00 rain High | 65.6 / 75.5 | 64.7 / 72.4 |
| 22:00 rain Balanced | 78.3 / 90.3 | 76.6 / 86.7 |
| 22:00 rain Low | 119.1 / 136.5 | 122.8 / 133.6 |

Against the steadier 2.6.1 run of each hour this pass is 0.4-3.5 % slower at 15:00 and 0-4 % at 22:00 in rain; GPU time
by day is no higher (13.1 against 13.6 ms on High), at night in rain +0.4 ms. What the new motion costs on its own, from
a pair of this pass's own runs at 22:00 in rain (everything on, then the wind held still and no puffs:
`-wareflowBenchOff wind,puffs`): Ultra 37.8 / 38.2, High 72.8 / 74.0, Balanced 86.7 / 88.1, Low 132.3 / 135.5, so
about 1-2.5 % and 0.2 ms of GPU in the busiest case (rain at night: spray, vapour and the roof's plumes all at once);
the draw calls rise by one or two. A quiet bench before release is worth it, as in earlier rounds; the RTX runs of the
first pass (300-450 fps) were too noisy to read. Frame-time bench: NOT RUN.

## Pictures and films

Labelled pairs, 2.6.1 on the left and this pass on the right, the same HudShot steps on the classic building (a scratch
2.6.1 checkout for the left), High as the editor draws it on the RTX card, the HUD left out. What moves shows best in the
films (`films/`, 1280×720, 30 frames a second, made with HudShot's new `film` step).

| Picture | What it shows |
| --- | --- |
| `01-opening-view` | The opening view at 15:00: the crowns shaded as leaves, in clumps, rather than smooth blobs (the trees sway in the film) |
| `02-trees-close` | Trees by the road close in: sprays of leaves with darker gaps between them, the conifer's tiers leafy too |
| `03-gate-trees-hedges` | The trees and hedges by the gate |
| `04-road-rain` | The public road in the rain: the car transporter and the car trail mist off their wheels, the trees lean in the wind |
| `05-roof-fog` | A foggy afternoon from the opening view: white plumes stream downwind off every rooftop unit and vent |
| `06-riverside-water` | Riverside's river: dark, clear water with waves and the sky in it, where 2.6.1 had a flat pale blue |
| `07-eastport-harbour` | Eastport's harbour: the same, round the ship |

| Film | What it shows |
| --- | --- |
| `films/trees.mp4` | Three seconds of a fresh breeze at 15:00: the crowns sway, the shadows with them |
| `films/spray.mp4` | The road in the rain: spray behind the traffic, the trees bending in the wetter wind |
| `films/plumes.mp4` | The foggy afternoon from the opening view: the roof's plumes drifting downwind |
| `films/water.mp4` | Riverside's river: the waves running downwind |

## Merge notes

- `VertexLit.shader`: new `_WfWind` global, `WfWind()` and `WfPositionInputs()` in the shared block; the lit, depth and
  depth-normals passes place their vertices with `WfPositionInputs` (in place of `GetVertexPositionInputs`) and the
  shadow caster adds `WfWind`; its `Attributes` gained `kindSeed` (TEXCOORD0). `WfSurface` gained the water block
  (`_Water`, a new material float in `UnityPerMaterial`), the leaves block and the leaf shimmer (`_WF_FINE`).
- New `WorldWind.cs`, `WorldEffects.cs`, `Shaders/Puff.shader`, `Resources/WareFlowPuff.mat` (SceneTools.EnsureMaterials).
  Hooks: one line at the end of `WorldView.Update` (`UpdateGraphics7`); `WorldBuilding`'s rooftop units and vents call
  `RoofPlant`; `WorldScenery.Waterfront` takes a water builder and `SceneryMeshes` draws it with `WaterMaterial()`.
- `HudShot.cs`: the `film` and `puffs` steps and the capture log line; `BenchPasses.cs`: the `wind` and `puffs` switches.
- A thread that adds foliage needs nothing more: anything of the grass surface kind standing over 25 cm clear of the
  ground sways. A new vehicle can add itself to `WorldEffects` (`EmitTrucks` reads `truckViews`).
- Tools: `unity/Sim/*.csproj` (net11.0, xUnit v3), `unity-sim.yml` (.NET 11.0.x, `bin/Release/net11.0`), `.nvmrc`,
  `package.json` and `package-lock.json`, `unity/WareFlow/Packages/manifest.json` and `packages-lock.json`,
  `build-installer.ps1`. After the merge the PC needs the .NET 11 SDK for `dotnet test`.
