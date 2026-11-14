# Real-world pass 8: drivers at the wheel (13–14 November 2026)

Andrew asked for the game to feel more real. Round 8 has five threads; this one owns the world itself: vehicles, people
on site, sound and real warehouse detail (graphics and animation, levels and progression, gameplay, and the office and
staff are the other four). Branch `claude/project-thread-l3xb95` off main `8f8144c` (2.7.0). Nothing in the simulation
changed (no file under `Sim/` differs from main), so saves, old careers, the acceptance run and the peaks gates are as
before; everything here is drawn or heard from the state the simulation already keeps.

## 1. What still looked unreal in 2.7.0

Every vehicle in the game drove itself. The lorries, vans and the yard tractor had solid, dark-tinted windows with
nothing behind them, and so did every car, van, bus and gritter on the public road. A driver appeared only when they
climbed down at a door (round 3) and vanished into the solid cab when they climbed back in. Close up, that is the
biggest thing that gives the game away: real yards and roads are full of people sitting in their cabs, waiting in the
bays, watching their mirrors as they back onto a door.

Three other things were missing on the yard:

- **Artics had nothing between the tractor and the trailer.** A real tractor unit carries a catwalk behind the cab and
  coiled air and electrical lines ("suzies") to the trailer's front: the red emergency line, the yellow service line and
  the black electrical lead. Seen from above, as the game's camera mostly is, the 40 cm gap was empty.
- **Engines ran on silently at the doors.** UK sites ask drivers to switch off on the bay, as the Highway Code asks of a
  vehicle standing still (rule 123, [gov.uk](https://www.gov.uk/guidance/the-highway-code/general-rules-techniques-and-advice-for-all-drivers-and-riders-103-to-158));
  nothing was heard stopping or starting.
- Round 7 left drivers in cabs for later three times running because the glass was solid. The game's material already
  had a see-through mode (the roof as it lifts, the fence's mesh), so the cabs could be opened without a new shader.

## 2. What changed

### Drivers in their cabs (`Game/WorldCabs.cs`, `Game/CabInteriors.cs`, `VehicleModels.Cab`)
- **The cab opened up.** A lorry's or a van's cab is lofted in two now, below the windows and the roof over them, with
  the sleeper (or a day cab's back, or a van's bulkhead) as a body of its own between them, the corner pillars leaning
  with the windscreen, and the windscreen and door windows in a mesh of their own drawn see-through (55 % of what is
  behind them hidden by the tint and the sky's reflection; no rain or snow on them).
- **What is inside:** the dash across under the screen with the instrument hood before the driver (its dials lit while
  the engine runs), the paperwork on the passenger's side, the steering wheel on its column (lying flatter on a lorry than
  a van), both seats with their head restraints, the floor and the roof lining, and in a sleeper cab the bunk's curtain
  drawn across behind the seats. The insides are drawn with the people's material, out of the weather.
- **The driver at the wheel** is the same person who climbs down at the door (WorldDrivers: same face, hair, hi-vis
  vest), seated with their hands on the wheel at a quarter to three. Backing onto a door they look from one mirror to
  the other; on the move their eyes are on the road with a look at a mirror every several seconds; standing in the bays
  they look down at the paperwork or a phone and up now and then. While they are out at the door the cab is empty. With
  reduced motion they keep still.
- The drivers are posed once and baked into plain meshes (body, and the head on its own about the neck), so no rig moves
  each frame. A cab's inside and driver draw only while the cab is a few per cent of the screen high (a LODGroup).
- **The yard tractor** has its shunter inside its glasshouse, glass all round.
- **On the road** every hatchback, saloon, estate and SUV has its glasshouse see-through with the corner and door
  pillars in the car's paint, an inside (floor, dash, wheel, seats, rear bench) and a driver in their own clothes; the
  panel van's cab is opened like a lorry's with its driver; the bus has its driver at the front behind the big
  windscreen (in the operator's navy jacket), with the window by the driver and the one by the front door filled in
  (2.7.0 had a gap there); the council's gritter and the passing lorries have drivers in hi-vis. A staff car parked in
  its bay is empty; its driver gets in to leave.
- The showroom (`showroom:x:z`) has its drivers in place too.

### Between an artic's tractor and trailer
- **A catwalk** behind the cab (a tread-plate deck on its frame over the chassis), a grab handle on the cab's back, and
  the post the lines hang from.
- **The air lines** (`VehicleModels.AirLines`): the red, yellow and black coils side by side with their couplings,
  stretched every frame from the post to the trailer's front wherever the trailer swings on its kingpin, so the coils
  open out and close up on a turn.

### Sound (`Game/GameAudioReal8.cs`, `Game/WorldSynth8.cs`)
- **The engine switched off** as a lorry stops on its door (half a second of idle running down through a shudder), and
  **started** when the driver is back in the cab to leave (the starter cranking against the compression, the catch, a
  flare of revs, the idle settling, and the air dryer's purge as the compressor cuts out). Heard where the cab is, at
  the World sounds level. Both are made by the game (seeded tones and noise); `listen/` has them as MP3s. Nothing was
  downloaded, so nothing new needs crediting.

### Tools
- HudShot steps `real8:cab:bay:6:18:45[:semi]` (run on until a truck is waiting in the bays, backing onto a door
  (`reverse`), on the move in the yard (`road`), at the gate (`gate`) or at its door (`door`), and frame its cab from the
  driver's side), `real8:tractor:7:20:60` and `real8:road:hatch:6:12:70` (a car, `saloon`, `suv`, `van`, `bus`, `rigid`,
  `luton`, `artic` or `gritter` on the road). The sound's debug state counts the engines started and stopped.

## 3. Pictures

Pairs: the released 2.7.0 on the left (main `8f8144c`), this pass on the right; the same new career, the same moment and
camera (HudShot, the editor's High preset, the HUD left out). The rest are this pass only.

| Picture | What it shows |
| --- | --- |
| `01-drivers-side.jpg` | An Atlas artic's sleeper cab from the driver's side in the showroom: the solid window, and now the driver at the wheel inside, the seat behind them and the floor. |
| `02-cab-fronts.jpg` | Three cabs from the front: dark glass, and now the drivers, dashes, wheels and paperwork through the windscreens. |
| `03-air-lines.jpg` | From above, the gap between an artic's cab and its trailer: empty, and now the catwalk, the post and the red, yellow and black lines to the trailer's front. |
| `04-yard-tractor.jpg` | The yard tractor's glasshouse: solid, and now its shunter inside. |
| `05-car-on-the-road.jpg` | A hatchback passing the gate: a solid glasshouse, and now its pillars, glass, seats and driver. |
| `06-van-on-the-road.jpg` | A panel van passing the gate sign, its cab opened with its driver at the wheel. |
| `07-waiting-in-the-bays.jpg` | In play: a WareFlow Fleet Luton van waiting in the marshalling bays by the drivers' welfare cabin, its driver in the cab. |
| `08-reversing-mirrors.jpg` | The same van backing onto its door, the driver turned to the mirror. |
| `09-evening-reversing.jpg` | A Kestrel lorry backing onto a door in the evening, lamps on, the driver at the wheel. |

## Frame rate

The player bench (`-wareflowBench`, 1920 × 1080 fullscreen, parcel hub, the four bench views, 10 s a preset) on the
released 2.7.0 player and this branch's (`ae869c4`), run in turn (before, after, after, before, twice over at each hour
on the Intel GPU; once over on the RTX), 07:05 to 07:33 UTC on 14 November. **The PC was not quiet**: other threads'
editors and test hosts were running (CPU 50 to 100 % before most runs), so compare the columns with each other and
expect swings of several per cent. Frames per second, the mean of the runs:

| Preset | Intel 15:00 | Intel 22:00 (night) | RTX 15:00 |
| --- | --- | --- | --- |
| Ultra | 45.6 → 46.8 | 34.6 → 42.5 | 704 → 702 |
| High | 84.7 → 86.7 | 70.1 → 83.4 | 949 → 931 |
| Balanced | 95.7 → 100.8 | 82.1 → 97.8 | 998 → 974 |
| Low | 140.7 → 145.3 | 118.2 → 143.9 | 957 → 956 |

The first 2.7.0 run at 22:00 was taken with the CPU at 100 % (33 fps on Balanced, against 98 to 99 for its other three
runs); without it the 22:00 columns are level (Balanced 98.5 → 97.8, High 83.9 → 83.4, Ultra 42.1 → 42.5, Low 142.3 →
143.9). At 15:00 the last 2.7.0 run came in low the same way; the steady runs give about +1 to +2 %. The RTX runs are
within 2 %. No slowdown shows: the bench's views are the tactical camera's, from which a cab's inside and driver are
under their few per cent of the screen and not drawn; what is drawn is the cab glass (one more renderer a truck, in the
see-through queue) and the road vehicles' two extra submeshes. Draw calls: +5 to +15 at each preset. Close up, each cab
in view adds its inside and driver (three small meshes; not measured on their own). Frame-time bench: NOT RUN.

## 4. Checks

- Simulation tests: 1,418 passed, 0 failed, 25 skipped of 1,443 (as main); acceptance 19/19; the peaks suite's gates pass
  against `tests/fixtures/peaks/baseline-hub.json`. Run on `ae869c4`; no file under `Sim/` differs from `8f8144c`.
- The player (184 MB, as 2.7.0) built from `ae869c4` with 0 errors and 0 warnings; the smoke check wrote its picture
  with 0 errors logged; the save check loaded back all 5 of its points (Southfield, Riverside and past midnight) as
  saved; the Steam self-test passed 111 of 111; the leak check counted 45 rebuilds (door changes, new games, site
  switches) with the mesh counts back after every one and 0 errors.
- HudShot runs in play: drivers found in their cabs waiting in the bays, backing onto a door (head turned to the mirror),
  on the move in the yard and in the evening; a car and a van with their drivers on the road (no bus or passing artic
  came by in the runs pictured, so those were not looked at in play); with the game running at 8×
  for two minutes the sound's debug state counted 5 engines stopped and 5 started. The made sounds rendered to WAV: no
  clipping or NaN (peaks 0.6 and 0.5).
- The game code compiles with no warnings against Unity 6000.6.8f1's assemblies; no exceptions from the game in any run
  (the one logged is Unity's own search index in a copied Library, as on main).

## 5. Merge notes

Touch points with the other round 8 threads: `WorldView.Sync` (one line, `SyncReal8`), `WorldVehicles.MakeTruck` (one
line, `AddCab`) and `SyncTractor` (one line), `WorldTraffic.NewTrafficObject` and `WorldCarPark.MakeStaffCar` (their
renderers take three materials: `TrafficMaterials()`), `WorldCarPark.PlaceStaffCar` (one line: parked cars are empty),
`WorldShowroom` (three lines), `GameAudio` (three lines), `HudShotHooks` (one case after `real7`), `VehicleModels`
(`TruckMeshes` gains `glass`, `interior`, `seat`; `Cab` takes the glass and inside builders and gives back the seat;
`SemiCab` gains the catwalk; `Tractor`'s panes go to its glass), `WinterModels.Gritter` and `TrafficModels` (their
meshes have three submeshes now: body, inside and driver, glass). Every mesh `TrafficModels.Get` returns has exactly
three submeshes, so any renderer showing one needs the three materials. No shader, package, ProjectSettings or `Sim/`
file is changed; graphics-8 changes VertexLit, WorldSeasons and WorldSite, which this pass leaves alone.

## 6. Left for later

- The drivers of the trucks waiting a long time in the bays could walk over to the welfare cabin and back.
- A bus's saloon could be opened the same way, with passengers (its windows stay as they were: solid, lit after dark).
- The passing lorries' air lines (they are one still mesh each; only the site's artics have them).
