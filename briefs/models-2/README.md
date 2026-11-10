# Models pass 2 (9 November 2026)

Andrew asked for further improvement in parallel threads; this one is the models. It carries on from the first models
pass (people, wheels, cabs, trees, town, high-bay lamps: `briefs/models-real/`), whose branch is merged in here with
main, and takes the things that pass left as they were and that show most in play: the pallet racking, what stands on
the pallets, the parcel hub's chutes and cages, and the forklift's guard and beacon. Everything stays procedural (built
in code); lighting, shaders and post-processing belong to the graphics thread and are not touched. Racks and conveyors
keep Andrew's teal.

Each picture is a pair: the game before this pass on the left (the first models pass with today's main), this pass on
the right, the same game at the same moment (day 1, 15:00, classic site or parcel hub), the same camera, the HUD left
out and the roof lifted.

| Picture | What it shows |
| --- | --- |
| `01-aisle.jpg` | An aisle of racking with its loads. |
| `02-rack-face.jpg` | A rack face from the aisle: slotted uprights, guards, ground beams, crates and cartons. |
| `03-racks-above.jpg` | The racks from above: wire mesh decks, bracing, end barriers. |
| `04-rack-end.jpg` | The end of a run: the steel barrier with its bands. |
| `05-hub-water.jpg` | Pallets of water, crates and cartons by the hub's holding rows. |
| `06-hub-holding.jpg` | The holding rows from further out. |
| `07-hub-chutes.jpg` | The chute bank: stainless gravity chutes over the cages. |
| `08-hub-cages.jpg` | The cages under the chutes, on their castors. |
| `09-forklifts.jpg` | Forklifts from above: the open overhead guard and the beacon. |

## What changed

- **Pallet racking** (`Game/WorldRacking.cs`, new; `WorldInterior.cs` calls it): built as adjustable pallet racking
  is. Each upright is a roll-formed channel open at the back, with its lips turned in, two columns of slots down the
  face towards the aisle and a footplate with two anchor bolts. Each frame is braced across its depth with horizontals
  at the foot and the top and a zig-zag of diagonals between. Every bay has its own pair of beams, each with a step on
  its inside for the deck and an end connector against each upright. The decks are wire mesh on three support
  channels (the floor shows through). Ground beams now run under the floor level, whose pallets used to float 12 cm
  over the floor. Yellow guards with black bands wrap the foot of every upright by the aisle, a steel barrier with two
  rails closes the end of each run, and spacers tie runs that stand back to back. The cold room's racks are built the
  same way. At Ultra and High each run has two levels of detail: all of it within about 38 m, plain steel further out
  (box uprights and beams, fewer braces, decks of bare channels and four wires), and the plain steel casts the run's
  shadow at every distance. At Balanced the uprights and beams are plain boxes and the decks bare channels and wires;
  Low keeps solid decks.
- **Bottled water** (`Game/CargoModels.cs`): shrink-wrapped in layers, the film bulging over each layer of bottles and
  drawn in between, the columns of bottles showing through it, a cap for every bottle across the top (twelve by ten),
  corner boards and two straps over the top; the two-tier look has a card sheet between its tiers. It replaces a
  rounded block with twelve big studs, which read as a toy brick.
- **Plastic crates**: a chamfered body, a thicker rim, the stacking foot set in, ribs moulded down the sides and a hand
  hold in each end, in place of a box with a few slats.
- **Hard hats** on the helmet cartons: turned like the staff's own hats (oval shell, rim, peak and ridge) in place of
  oversized balls.
- **Mail sacks** (`CargoModels.Sack`, also the sacks riding the conveyors and sliding down the chutes): soft sacks
  bulging from a narrower base and gathered at the neck under the tie, in place of rounded boxes, and lighter.
- **Roll cages**: castors with swivel forks and a top plate in place of a wheel under a cube.
- **Hub chutes** (`Game/WorldConveyors.cs`, `GravityChute`): a stainless pan with flared side walls, their top edges
  rolled over, and two angles under it, in place of a flat slab between two boards.
- **Forklifts** (`Game/VehicleModels.cs`, `Game/WorldVehicleDetail.cs`): the overhead guard is a box-section frame with
  open slats, so the driver shows from above (it was a solid plate with bars on top); the beacon is a drum lens with a
  domed cap in place of a ball.
- **Tools**: `GeoBuilder.Face`, a one-sided quad for fine detail seen from one side.

## Triangles (HudShot `stats`, day 1 15:00, all levels of detail, before culling)

| Part | Before | This pass |
| --- | --- | --- |
| Classic racks (5 runs), drawn | 7,340 | 46,000 close in (within about 38 m), 11,500 further out |
| Classic racks, casting shadows | 7,340 | 11,500 |
| A pallet of crates / helmets | 1,440 / 1,572 | 1,200 / 1,332 |
| A cage of mail | 3,372 | 2,284 |
| The empty cage park (60 cages) | 34,320 | 40,080 |
| Whole hub scene | 297,350 | 303,626 |

## Frame rate

The player bench (`-wareflowBench`, 1920 × 1080 fullscreen, day 1 15:00, the four bench views, 10 s a preset) on two
players built the same evening: before (the first models pass with today's main, 53aadec) and this pass (e55239e),
run one after the other for each case so both meet the same conditions. Other threads were running the simulation's
test suites on the PC at the time (three test hosts during the second bench), which loads the processor and the
integrated GPU's power budget alike, so compare the columns with each other rather than with benches from other days.

| Preset | Intel, parcel hub | Intel, classic building | RTX, classic building | RTX, parcel hub (first bench) |
| --- | --- | --- | --- | --- |
| Ultra | 62.0 → 61.5 | 69.2 → 69.7 | 934 → 911 | 899 → 918 |
| High | 80.7 → 79.6 | 93.1 → 92.6 | 1035 → 1020 | 992 → 967 |
| Balanced | 99.8 → 98.2 | 114.2 → 112.4 | 936 → 930 | 988 → 997 |
| Low | 162.6 → 162.1 | 178.0 → 177.6 | 982 → 992 | 941 → 938 |

All within the bench's run-to-run noise (the RTX runs at about 1,000 fps are bound by the processor and swing a few
per cent either way). Triangles a frame at Ultra: hub 1,039 k → 1,064 k, classic 924 k → 957 k.

The first bench of this pass, before the racks had levels of detail, cost the classic building 6.5 % at Ultra and
6.9 % at High on the Intel GPU (111 k more triangles a frame at Ultra: the detailed steel drawn into every shadow
cascade). Each run of racking now draws its detail only within about 38 m and casts its shadow from plain steel at
every distance, which brought it back to the figures above.

## Checks

- Simulation tests: 1,116 passed, 0 failed, 25 skipped of 1,141 (the pass changes no simulation code); acceptance
  19/19; the peaks suite's gates pass against `tests/fixtures/peaks/baseline-hub.json`.
- Players built from clean commits (`build-info.json` not dirty); all 14 bench runs exited 0 (the bench exits 1 on any
  logged error or exception) at every preset, so the Ultra/High level-of-detail racks, the Balanced decks and Low's
  solid decks all built and drew without errors.
- The pictures are HudShot's (`hud:off`, `cutaway:on`) at the editor's High preset, the same steps on both worktrees.
