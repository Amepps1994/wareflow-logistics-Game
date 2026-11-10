# Realistic models pass (9 November 2026)

Andrew asked for the most realistic models the Unity engine can give WareFlow. This pass reworks the models in code
(procedural, as decided earlier); lighting, material shaders and post-processing belong to the rendering thread and are
not touched here. Each picture below is a pair: 2.2.0 on the left, this pass on the right, from the same game at the
same moment (classic site or parcel hub, day 1, 15:00, the same camera), taken with the HUD left out.

| Picture | What it shows |
| --- | --- |
| `01-site-default-view.jpg` | The opening view: full-size trees round the site, clipped hedges in place of rows of balls. |
| `02-whole-site.jpg` | The whole site: trees at their true size, town blocks with a plinth, a cornice and window sills. |
| `03-box-truck-at-dock.jpg` | A box truck backed onto its door: new wheels, twin rear tyres. |
| `04-box-truck-cab.jpg` | The cab lofted with rounded corners and a raked screen, the door's shut lines, grab handle, mudguard lip, wheels with dished rims, ten nuts and vent holes. |
| `05-checker.jpg` | A dock checker: jointed body at adult proportions, shaped vest with its tape, hard hat with a peak, tablet in a bent arm. |
| `06-forklift-driver.jpg` | The forklift and its driver: lofted body and rounded counterweight, lugged tyres, the driver seated with hands on the wheel. |
| `07-break-area.jpg` | Someone on a break, seated with bent knees. |
| `08-yard-trees.jpg` | Trees with tapered trunks, limbs and crowns of overlapping lobes; the clipped hedge. |
| `09-aisles-cutaway.jpg` | The aisles with the roof lifted: round LED high-bay lamps in place of grey domes. |
| `10-hub-sorters.jpg` | Sorters in the parcel hub. |
| `11-hub-forklifts.jpg` | The hub's forklifts, chutes and cages; the new high-bay lamps. |

## What changed

- **People** (`Game/WorldPeople.cs`): one skinned mesh per person on an 18-bone rig (pelvis, chest, head, upper arms,
  forearms, hands, thighs, shins, feet, and a bone each for the scanner, tablet and label), so a person draws in one
  call (it was up to nine) and bends at the hips, knees, ankles, shoulders and elbows. Adult proportions (about 1.76 m,
  shoulders 0.38 m apart), an oval head with jaw, nose, ears, eyes and brows, four hair styles, heights varying ±6 %.
  A heel-to-toe walk (the knee folds through the swing, the pelvis dips at double support, the chest turns against the
  hips), drivers with their hands on the wheel, seated bench and desk poses, the work poses with bent elbows. A lighter
  mesh on the same bones far out (LODGroup).
- **Wheels** (`Game/VehicleModels.cs`, `Game/WorldVehicles.cs`): lathe-turned tyres (bead, sidewall, rounded shoulders,
  grooves; lugs on drive axles and forklifts), dished rims with lips, wheel nuts and vent holes, a van's hub trim, real
  twin tyres on drive axles and wide singles on trailers; three levels of detail per wheel.
- **Cabs and bodies**: truck cabs lofted from slices (rounded corners, raked windscreen, crowned roof, the high roof's
  deflector), door shut lines, grab handles, mudguard lips, a wide-angle mirror; a Luton van with a bonnet and its box
  over the cab; a glasshouse yard tractor (corner posts, glazed panels, wiper, crowned roof, lofted hood); a lofted
  forklift body and counterweight.
- **Site** (`Game/WorldSite.cs`): trees grown to 5 to 7 m (tapered trunks with root flare and limbs, crowns of lobes;
  five-tier conifers, columnar trees, birches), clipped hedges, town blocks with plinth, cornice and sills.
- **Hall lamps** (`Game/WorldInterior.cs`): round LED high-bays with a finned heat sink, a lens and a cable.
- **Tools** (`Game/GeoBuilder.cs`, `Game/Editor/HudShot.cs`, `Game/WorldShowroom.cs`): GeoBuilder gains per-part scale,
  bones for skinned models, Lathe, Loft, Capsule and welded (indexed) meshes; HudShot gains `hud:off`,
  `near:kind:id:distance:yaw:pitch` (staff by what they do, trucks by kind) and `showroom:x:z` (every vehicle and some
  staff lined up in the yard for model pictures) and `stats` (triangles by part of the world, in the log).

## Frame rate (the player bench: parcel hub at 15:00, 1920 × 1080 window)

The released 2.2.0 player against this pass, measured the same way on the same PC within two hours. The first build of
this pass was 10 to 19 % slower on the Intel GPU at Balanced to Ultra (1.52 M triangles at Ultra). Counting triangles
by part showed the trees, hedges and town detail and the people (5,000 triangles each) as the cost, so those were
trimmed (people 2,500 near and 1,000 far, six-lobe crowns, chamfered hedge runs, no window mullions). The trimmed build:

| Preset | Intel 2.2.0 fps | Intel this pass fps | RTX 2.2.0 fps | RTX this pass fps | Triangles 2.2.0 → this pass | Draw calls |
| --- | --- | --- | --- | --- | --- | --- |
| Ultra | 76.3 | 75.3 | 1048 | 1088 | 906 k → 1,040 k | 1386 → 1271 |
| High | 103.2 | 101.0 | 1166 | 1089 | 779 k → 891 k | 1303 → 1200 |
| Balanced | 125.0 | 126.6 | 1164 | 1169 | 560 k → 580 k | 1123 → 1052 |
| Low | 196.1 | 200.1 | 1339 | 1328 | 185 k → 190 k | 528 → 511 |

The differences are within the bench's run-to-run noise. The fewer draw calls come from each person drawing in one call.

## Checks

- Simulation tests: 925 passed, 0 failed, 23 skipped of 948 (the pass changes no simulation code); acceptance 19/19.
- Player build (103 MB) and its smoke run: 0 errors.
