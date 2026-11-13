# Graphics round 8: trees in leaf, real rain and snow, tracks in the snow, headlights in the weather (13 November 2026)

Andrew asked, after 2.7.0, for big, clearly visible graphics and animation improvements (with levels and progression,
gameplay, the office and staff, and the world's realism in four other threads), for anything the work needs to be
downloaded, and for every tool in use to be on its latest version; then for the threads to be merged in the recommended
order and published. This is the graphics and animation lane, and it carries the tools. Branch
`claude/project-thread-ewef3e`, off main `8f8144c` (2.7.0).

Nothing in the simulation changed: no file under `Sim/` is touched, so saves, old careers, the acceptance run and the
peaks gates are as they were (checked below).

## What the pictures of 2.7.0 showed

The trees were the most toy-like thing on the screen: every crown, hedge and shrub a cluster of smooth, faceted balloons
with hard polygon outlines and round blot shadows, and in autumn the balloons simply shrank. Snow fell as 900 hard white
squares, a few pixels each; rain as 1,500 lines one pixel wide, both moved one by one on the CPU every frame, with no
splash where a drop landed. Lying snow was one even white whatever drove over it, and a wet yard dried everywhere at
once. After dark the headlights lit only the ground, with hard-cut edges, however thick the fog.

## What changed

### Trees in leaf (every preset; `Game/WorldLeaves.cs`, `Game/LeafTextures.cs`, VertexLit's `_WF_LEAVES`)
- Every crown lobe now carries a shell of **leaf cards**: sprays of leaves cut out of a drawn atlas (four sprays in a
  512² texture made in code: broadleaf, small leaves for the birches and poplars, needles, big leaves), set round it facing
  out at random tilts, both faces drawn. The old lobe stays as the crown's dense middle, smaller and in shade, so the sky
  and the ground show between the sprays and the inside of the crown reads dark, as a real one does. 15,000-18,000 cards
  on a site, one mesh, one draw.
- **Conifers** carry sprays of needles round each tier, drooping a little; **hedges** are faced with small leaves on their
  tops and sides, standing a little proud of the clipped box (the old lumps on top are no longer needed); **shrubs** the
  same as a crown.
- Each leaf in a spray has its own shade (darker at its stalk, down its midrib and under the leaves over it) and is tipped
  its own way, so the light breaks up leaf by leaf; with the sun behind a crown its leaves glow green where it comes
  through.
- **Shadows are cut out as the leaves are**: dappled, not round blots.
- **Animation:** the cards sway with the crown in the site's wind (round 7's sway) and each flutters about itself on top,
  its corners a few centimetres to a beat of its own, more in a gust, so a crown in a breeze shimmers. Still in a calm,
  under Reduced motion and while the game is paused.
- **Through the year:** in autumn each spray turns at its own time, some ahead of the rest, and drops on its own, so a crown
  thins spray by spray down to the bare branches instead of shrinking as a whole; in spring they come back. The crown's
  dark middle goes as soon as the leaves start to fall (no dark ball in a bare tree).
- Balanced draws four fifths as many cards, Low three fifths; integrated graphics 0.65 as many again, each a little bigger.

### Rain, snow and falling leaves on the GPU (`Game/WorldPrecip.cs`, `Shaders/Precip.shader`)
Worked out on the GPU from each particle's number and a clock, nothing kept from frame to frame, in a box round the
look-at point as wide as the view and anchored in the world (a drop stays put as the view pans):
- **Rain:** up to 12,000 streaks, as long as a drop falls while the eye takes it in, slanted by the wind, soft-edged and
  faint, lit by the sky, brighter looking towards the sun, and lit by the yard's lamps after dark.
- **Splashes:** crowns of droplets spring up where the rain lands, on the ground and on the roof (close in).
- **Snow:** up to 14,000 soft round flakes of different sizes, each swaying on a path of its own and carried downwind, a
  little bigger than life so a fall reads from the camera's height, and as bright as the lying snow (they never show as
  dark specks on it after dark).
- **Falling leaves (animation):** in autumn the broadleaves drop their leaves, which spin and slide down in each tree's
  colour of the moment, carried by the wind (most halfway through the leaf fall, a few in a summer gale).
- None falls inside the building. Integrated graphics draw half as many, Balanced three quarters, Low half; nothing moves
  while the game is paused. The old CPU rain and snow remain behind a switch (`-wareflowBenchOff precip`).

### Tracks in the snow and drying lanes (`Game/WorldTracks.cs`; VertexLit's ground)
Every wheel of every lorry, trailer, the yard tractor, forklift, staff car and road vehicle, and every person on the
site, leaves a track in a map over the site (1,024 texels a side, 15-20 cm each):
- In **lying snow** the wheels press it to wet grey slush in pairs of ruts that follow the lanes and the turns into the
  doors, deepening as the traffic keeps using them; people tread paths across it; the painted lines show through the
  ruts. Fresh snow fills them in again while it falls (a heavy fall in a minute or so of watching); they stay until it
  melts.
- On a **wet yard** the traffic's lanes dry first, paler and duller than the wet ground either side, as a road's do; a
  shower wets them again.
- Drawn on the CPU ten times a second and uploaded only when it changed; nothing at all is done while there is neither
  snow lying nor a wet yard.

### Headlights in the weather (`Game/WorldAirBeams.cs`, `WorldNight.cs`)
- After dark in rain, fog or snow a lorry's, the yard tractor's or a car's headlights light the air in front of it: a fan
  of light from the lamps down to where the beam meets the ground, bright at the lamps and fading out, most in fog,
  nothing in clear air (only outdoors: a forklift's lamps light no weather in the hall).
- The headlights' pools on the ground now fade softly at their sides, where they were cut hard (it showed most in fog).

### For the pictures and the bench
- HudShot `leaves:off|on`, `precip:off|on` (the headlights in the air go with it) and `tracks:off|on`: the same moment
  with round 8's work and without it, which is how the pairs below were made.
- `-wareflowBenchOff leaves,precip,tracks`: what they cost.

## Tools brought up to date

Checked on 13 November 2026 against each tool's own release feed (Unity's release API, nodejs.org, the npm, NuGet and
Unity package registries, the .NET release metadata, GitHub releases, python.org, winget).

| Tool | Was | Now | Notes |
| --- | --- | --- | --- |
| Unity editor | 6000.6.8f1 | **6000.6.9f1 when installed** | Released 12 November, now Unity's recommended (SUPPORTED) release: DX12, Vulkan and editor crash fixes. 6000.7 is in beta (0b9) and Unity 7 in alpha: not for a release. The installer is downloaded and its MD5 checked; it waits on Andrew's Windows permission click (below) |
| URP, uGUI, Input System, Newtonsoft, VS integration (Unity) | 17.6.0, 2.6.0, 1.20.1, 3.2.2, 2.0.29 | same | Already the newest |
| Electron (the web game's desktop shell) | 45.3.0 | **45.3.1** | Lockfile updated; every other npm package is already its newest |
| Microsoft.NET.Test.Sdk (the simulation's tests) | 18.11.1 | **18.12.0** | xunit.v3.mtp-off 4.0.3, runner 4.0.1, Newtonsoft.Json 13.0.4 are the newest |
| .NET SDK, Node, pwsh, NSIS, VS 2022, Unity Hub, ffmpeg | 11.0.100, 26.13.1, 7.7.0, 3.13, 17.14.45, 3.22.6, 9.0.2 | same | Already the newest (Node 27 is an alpha) |
| GitHub Actions | checkout v7, setup-node v7, setup-dotnet v6, upload v7, download v8 | same | The newest majors |

On the PC itself, newer than installed and waiting on one Windows permission click from Andrew (one elevated run,
`tools\r8-installs-elevated.ps1` in this thread's scratchpad, every installer from its official page and hash-checked):
Unity 6000.6.9f1 (beside 6000.6.8f1, with WebGL support as 6.8 has), Python 3.15.2 (beside 3.14.10), npm 12.2.2
(Node 26.13.1 bundles 11.20.0), GitHub CLI 2.104.0, Git LFS 3.8.1, Visual Studio Build Tools 18.11.3, and Git 2.56.1
last (winget still lists 2.56.0.4; its installer refuses to run while any Git Bash program is open, so it waits for a
moment when none is). Nothing is uninstalled.

## Checks

- **Simulation on the new test SDK** (.NET SDK 11.0.100): the whole suite 1,418 passed, 0 failed, 25 skipped of 1,443
  (as 2.7.0), 23 min; acceptance 19 of 19; the peaks suite passes its gates against `tests/fixtures/peaks/baseline-hub.json`.
- **Web game** (Node 26.13.1, npm.cmd, Electron 45.3.1): `npm ci`, typecheck, lint, the 762 TypeScript tests, the 19
  acceptance checks and the Vite build all pass.
- **Player** (on `8a057c4`, Unity 6000.6.8f1): build 191.6 MB (2.7.0: 184 MB; VertexLit's leaf and tracks variants), smoke 0 errors,
  save check 5 of 5 (the hub, Riverside, past midnight), Steam self-test 111 of 111; 0 shader errors. The hub opens with
  18,405 leaf cards.
- **Compile-only check** of the game and editor code against Unity's assemblies after every change: 0 errors.

## Frame rate

The player's own bench (`-wareflowBench`: the hub, 1920×1080 full screen, all four presets), frames a second, the 2.7.0
release player against this pass (`8a057c4`), interleaved A B B A twice on a quiet PC (no other thread running):

| Case | 2.7.0 | Round 8 | Change |
| --- | --- | --- | --- |
| Intel 15:00 Ultra / High / Balanced / Low | 48.1 / 89.9 / 104.8 / 147.7 | 46.1 / 87.6 / 102.3 / 144.6 | -4.2 / -2.5 / -2.3 / -2.1 % |
| Intel 22:00 rain Ultra / High / Balanced / Low | 42.6 / 85.5 / 100.9 / 145.7 | 40.7 / 83.0 / 97.5 / 142.4 | -4.5 / -3.0 / -3.3 / -2.3 % |
| RTX 15:00 Ultra / High / Balanced / Low | 732 / 982 / 1034 / 982 | 706 / 942 / 1032 / 968 | -3.5 / -4.1 / -0.3 / -1.4 % |

GPU time on the Intel GPU +0.15 to +0.35 ms a frame (Ultra +0.9 to +1.1 ms). The first build cost 4-9 % on the Intel GPU:
the leaf cards about 3 % (4 % on Ultra, whose MSAA draws every card layer), and the tracks 2-4 % at night in rain, where
they showed nothing (the rain wets everything), plus about 2 % in fine weather for the tracks' read in every ground pixel.
Fixed: the tracks are a shader variant of their own (`_WF_TRACKS`, on only while snow lies or the yard dries), off in the
rain, uploaded at most five times a second; integrated graphics draw 0.65 as many leaf cards, each 1.15 times bigger.
With round 8's switches off (`leaves,precip,tracks`) at 22:00 in rain the build runs 0.5-3 % above 2.7.0.

## Pictures and films

Labelled pairs, 2.7.0 on the left and round 8 on the right: the same HudShot moment drawn with round 8's work switched
off (`leaves:off,precip:off,tracks:off`, which draw exactly what 2.7.0 drew) and on, in the editor on the RTX card, the HUD
left out. What moves shows best in the films (`films/`, 1280×720, 30 frames a second).

| Picture | What it shows |
| --- | --- |
| `01-opening-view` | A new career's opening view on a summer afternoon: the trees round the fence in leaf |
| `02-trees-close-summer` | Trees by the road close in: leafy outlines, the conifer's sprays of needles, dappled shadows |
| `03-hedges-shrubs` | The hedges along the fence faced with leaves, and a poplar |
| `04-classic-site-summer` | The classic site from the staging yard |
| `05-autumn` | Early October: each spray turning at its own time, leaves falling |
| `05b-late-autumn` | November: the crowns thinning spray by spray to the branches |
| `06-rain` | Rain in the yard: streaks slanted by the wind, splashes where it lands |
| `07-snow-docks` | Snow at the docks after half a minute's traffic: soft flakes, ruts into the doors |
| `08-snow-ruts-close` | The ruts and the paths trodden across the snow, closer |
| `09-zoomed-out` | Zoomed right out on a summer afternoon |
| `10-night-rain-road` | 21:00 in rain on the road: the rain in the lamps' light, the headlights' soft pools |
| `11-night-rain-yard` | 21:00 in rain over the yard |
| `12-night-fog-headlights` | 21:00 in fog: the headlights lighting the air in front of the traffic |
| `13-night-snow` | 21:00 in snow: soft flakes where 2.7.0 had white squares |

| Film | What it shows |
| --- | --- |
| `films/leaves.mp4` | Three seconds of a breeze in summer: the crowns sway and their sprays flutter |
| `films/autumn.mp4` | Four seconds in October: the leaves coming off and spinning down |
| `films/rain.mp4` | Two and a half seconds of rain in the yard |

## Merge notes

- `VertexLit.shader`: a `_Cull` property (default Back; the leaf material sets Off) and `Cull [_Cull]` in the lit, shadow,
  depth and depth-normals passes; `#pragma multi_compile_local _ _WF_LEAVES` in those four passes (a leaf card's atlas UV
  in `TEXCOORD1`, its cut, shade, tilt, flutter and the sun through it, all inside `#if defined(_WF_LEAVES)`, so no other
  material pays for them); new shared functions `WfFlutter`, `WfLeafPositionInputs`, `WfLeafCut`; the tracks' globals
  (`_WfTrackTex`, `_WfTrackBox`, `_WfTrack`) and one read of them in `WfSurface` for the ground outdoors; `WfSurfaceOut`
  gained `trackSnow`, and the lit pass's `_Lift` is scaled by it. The define line
  `ENABLE_UPSCALER_FRAMEWORK;URP_SCREEN_SPACE_REFLECTION`, the MotionVectors pass, `_WF_FINE` and BuildTools are
  untouched. `Resources/WareFlowVertexLit.mat` gained `_Cull: 2` (Unity added it with the property).
- `WorldSeasons.cs`: `SeasonTree.small`; `SeasonLobe` makes the lobe smaller and shaded when the cards are on and adds its
  cards; `EndSeasons` builds the cards' mesh; `UpdateSeasons` updates the cards and lets the lobe go as the leaves fall;
  `SeasonRatio` (a tree's colour as a ratio, shared with the falling leaves).
- `WorldSite.cs`: `BuildSite` starts the cards (`BeginLeaves`); the conifer's tiers (`NeedleTier`), `Hedge` (no lumps with
  cards; `HedgeCards`) and `Shrubs` (`ShrubCards`). A thread that adds trees through `Tree()` gets leaves for free.
- `WorldWeather.FallWeather` returns early (hiding the old rain and snow) while the GPU's are drawn; `WorldNight.Beam`
  adds the light in the air; `BeamMesh` is four across (soft sides). `WorldView.Update` calls `UpdateGraphics8`.
- `BenchPasses` knows `leaves`, `precip` and `tracks`; HudShot `leaves:`, `precip:`, `tracks:`.
- New: `WorldLeaves.cs`, `LeafTextures.cs`, `WorldPrecip.cs`, `Shaders/Precip.shader` with `Resources/WareFlowPrecip.mat`,
  `WorldTracks.cs`, `WorldAirBeams.cs`, `WorldGraphics8.cs`.
- Movers: the tracks read the same lists as the site field (`forkliftViews`, `truckViews`, `tractorView`, `staffCars`,
  `traffic`, `personViews`, `drivers`, `walkers`); a new kind of mover is added to `StampTracks` as it is to
  `GatherFieldBlobs`.
- Unity 6000.6.9f1: see the tools above; when it is installed, `ProjectSettings/ProjectVersion.txt` and the docs that name
  the editor's path move with it.
