# Realistic models pass (9 November 2026)

Andrew asked for the most realistic models the Unity engine can give WareFlow. This pass reworks the models in code
(procedural, as decided earlier); lighting, material shaders and post-processing belong to the rendering thread and are
not touched here. Each picture below is a pair: 2.2.0 on the left, this pass on the right, from the same game at the
same moment (classic site or parcel hub, day 1, 15:00, the same camera), taken with the HUD left out.

| Picture | What it shows |
| --- | --- |
| `01-site-default-view.jpg` | The opening view: full-size trees round the site, clipped hedges in place of rows of balls. |
| `02-whole-site.jpg` | The whole site: trees at their true size, town blocks with a plinth, a cornice and mullions. |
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
  five-tier conifers, columnar trees, birches), clipped hedges, town blocks with plinth, cornice, mullions and sills.
- **Hall lamps** (`Game/WorldInterior.cs`): round LED high-bays with a finned heat sink, a lens and a cable.
- **Tools** (`Game/GeoBuilder.cs`, `Game/Editor/HudShot.cs`, `Game/WorldShowroom.cs`): GeoBuilder gains per-part scale,
  bones for skinned models, Lathe, Loft, Capsule and welded (indexed) meshes; HudShot gains `hud:off`,
  `near:kind:id:distance:yaw:pitch` (staff by what they do, trucks by kind) and `showroom:x:z` (every vehicle and some
  staff lined up in the yard for model pictures).
