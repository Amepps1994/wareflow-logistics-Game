# WareFlow (Unity) art bible and asset register

Phase 0 of the 2026-11-06 master brief. This records the game's **actual** look and its technical limits, so later
art work strengthens it instead of replacing it. Everything here was read from the code (CODE REVIEWED) or seen in
the batch screenshots taken on 2026-11-06 (VERIFIED where stated). Triangle counts are estimates from part counts,
not measurements.

## 1. Identity

WareFlow is a 3D management game seen from a tactical camera (fixed 50° pitch, yaw in 90° steps, zoom from close
inspection to the whole site). Its look, carried over part for part from the original three.js game, is a **bright,
clean, low-poly industrial park in daylight**: pale clad sheds with a charcoal base and slate roofs, grey asphalt
yards with crisp paint, concrete floors, lawns and hedges, teal racking and conveyors, orange forklifts, white vans
and lorries, and WareFlow's own blue for the brand and the selection.

The brief proposes "modern industrial realism" with PBR texture maps, imported hero models, rigs and LODs. That is a
change of art approach, not a polish of the current one: the models carry no UVs, one vertex-colour shader lights
everything, and the tone mapping lives in that shader. **Moving to textured, imported hero art is a decision for
Andrew** (see the backlog, item D-ART). Until then this bible treats the procedural style as the target and every
model as a PROXY in the brief's sense.

## 2. Units, axes and pivots

| Rule | Value | Where |
| --- | --- | --- |
| Scale | 1 Unity unit = 1 metre | everywhere (simulation plan in metres) |
| Plan to Unity | plan (x, y, z) → Unity (x, y, −z); meshes are authored in three.js's right-handed frame and mirrored at build | `Game/GeoBuilder.cs` `Build` |
| Truck origin | front axle; a semi's trailer hangs on its kingpin | `Game/VehicleModels.cs` (comments near line 38) |
| Forklift | carriage height from `Forklift.fork`; mast tilts about the mast pivot; the load follows the same pivot | `Game/WorldVehicles.cs`, `Game/WorldPallets.cs` |
| Dock gear | leveller hinged at its back edge, lip swings onto the trailer floor, curtains pressed by the trailer | `Game/DockPose.cs`, `Game/WorldDockGear.cs` |
| Pallet | Euro pallet, 1.2 m × 1.0 m | `Game/CargoModels.cs` |
| Rack slots | generated from the simulation layout, so a slot's position is the simulation's by construction | `Game/WorldInterior.cs` from `Sim/Layout/SiteLayout.cs` |

## 3. Palette

The world palette is `Game/P.cs` (the original's `render/palette.ts`, sRGB hex, `P.Shade` to darken or lighten).
The HUD's tokens are `Game/Theme.cs` (light glass panels, ink-blue text, status colours, Barlow fonts).

| Family | Colours (P.cs names) |
| --- | --- |
| Ground and yard | `ground #d9ddcf`, `sitePaving #a7abae`, `apron #999ea3`, `road #8e9399`, `grass #9fc585`, `laneWhite #f4f4ef`, `laneYellow #f2c230` |
| Building | `clad #e2e5e6`, `cladBase #4a5059`, `roof #7b8592`, `wallBlue #2f5fd0` (brand stripe), `floor #c7c9c6`, `floorLine #f2c230` |
| Storage and conveyors | `rackUpright #1d6b62`, `rackBeam #2a8f80`, `rackDeck #b8bdc3`, `conveyor #24786d` (teal, Andrew's choice on 2026-10-18) |
| Vehicles | `forkliftBody #f08a1c`, `forkliftDark #2a2e35`, `truckWhite #f7f8fb`, `tractorOrange #f07f1d`, `tyre #262b35`, `taillight #e2483e`, `amber #ffb020` |
| Cargo | `palletWood #c99a63`, `carton #d6a96d`, `crate #2f60e6`, `wrap #a9cdf2`, `drum #8e98ab`, `frozen #eef4fb` |
| Interaction | `select #2f6bff`, `hover #8fb1ff`, `route #2f6bff`, pins blue `#2f6bff`, amber `#f0a020`, red `#e0483e` |

**Operations colour language (as built):** inbound is green (`#1f9d62`: INBOUND floor words, GOODS IN plates,
charger screens), outbound is blue (`#3864f0`). The brief suggests the reverse; keep the game's own mapping, which
players of 1.x already know. Any game-critical colour must also carry words or a shape (rule [9] of the brief): the
heat map adds stripes; dock status lamps (green/amber/red) and bollard signals are colour only in the world, but the
dock panel and labels say the same thing in words. Pairing the lamps with a shape is in the backlog (A11Y-WORLD).

## 4. How things are made

- **Geometry:** `GeoBuilder` builds boxes, rounded boxes, cylinders, cones, spheres and flats, bakes a colour into
  every vertex with a soft darkening towards the bottom of each part (fake ambient occlusion), and merges the parts
  into one unindexed mesh. Its first UV channel carries each part's surface kind and a seed (`Game/Surface.cs`; see
  Textures), not texture coordinates.
- **Materials:** one lit shader, `Shaders/VertexLit.shader` (URP physically based lighting on vertex colour ×
  `_BaseColor`, the original's PbrNeutral tone mapping in the fragment shader, an indoor night-light term, an optional
  world-space ground texture), and one unlit shader, `Shaders/Overlay.shader` (markers, light pools, decals, beams,
  world text). Shared materials per family; per-colour tint materials for pallets, pieces and cars.
- **Textures:** none imported. The ground's concrete, grain, wear, door tracks, wheel paths, puddles and tyre marks are
  drawn in code (`Game/WearTextures.cs`) and laid in world space. Surface detail (render-real pass, November 2026): each
  part has a kind (concrete, asphalt, cladding, roof, paint, rubber, wood, cardboard, plastic, glass, metal, grass,
  fabric, masonry, gravel, marking; from its palette colour unless the model code sets `GeoBuilder.surface` or
  `PartOpts.surface`), and VertexLit maps that kind's layer of a texture array drawn on the GPU at start
  (`Game/SurfaceTextures.cs`, `Shaders/SurfaceBake.shader`; albedo shade, gloss and normal) triplanar in the part's own
  space. The detail only shades the vertex colour, and each layer's mean is divided out, so the palette holds on average.
  Colours that must stay exact (status, markers, floor words) are kind None.
- **Animation:** transforms driven by simulation state (no rig, no Animator): wheels roll by distance and steer,
  carriages lift, masts tilt, shutters and dock doors roll, levellers and curtains move, beacons blink, staff take
  work poses (ready, check, scan, label, confirm) with scanner and tablet.
- **Lighting:** one sun/moon keyframed by the site clock (`Game/Daylight.cs`) with a clear day's balance of sun to
  sky (cloud hands the light to the sky), directional ambient as spherical harmonics, the hour's sky in a small
  cubemap for reflections, URP screen-space reflections on Ultra (always) and High (wet ground), linear fog and ground
  haze by weather, soft shadows fitted to the camera, SSAO, baked contact-shadow meshes, and night light: real
  shadowless spot lights for the yard lamps and dock floodlights (High) and the high-bay lamps (Ultra), pool decals on
  Balanced and Low, glow material and an indoor term. Post-processing: bloom on what glows at night, the anti-aliasing,
  dithering and FSR; tone mapping and the hour's grade stay in VertexLit.
- **Quality tiers:** Ultra, High, Balanced, Low (render scale, shadows, map size, distance, cascades, SSAO, MSAA or
  post anti-aliasing, ground textures and wear, surface detail 512/512/256/none, reflections always/wet/none/none,
  lamp lights all/outdoor/none/none) plus FSR 1 upscaling, render scale and a frame cap (`Game/GraphicsQuality.cs`).

## 5. Technical limits and budgets (provisional)

No Unity frame-time, draw-call or memory measurement exists yet (the only performance matrix in `docs/steam` is from
the Electron game). Until a benchmark exists (backlog PERF-BENCH), these are the working budgets:

| Item | Today (estimate) | Working budget | Why |
| --- | --- | --- | --- |
| Forklift | about 3k triangles, about 11 renderers | ≤ 6k triangles, ≤ 12 renderers | readable at tactical zoom; up to ~20 on a big site |
| Semi with trailer | about 5k triangles plus wheels, about 18 renderers | ≤ 10k, ≤ 18 | up to ~15 trucks in the yard |
| Person | about 1.5k triangles, up to 9 renderers | ≤ 3k | crowds of 40+ at shift change |
| Pallet with load | 0.3k–1.3k triangles, 3 renderers | keep; batch or instance | hundreds on a full site |
| Conveyor roller | 1 renderer each | merge or instance | hundreds on a long line |
| Frame target | not measured | 60 fps at 1080p on the RTX 5070 Ti at Ultra; 60 fps at 1080p on the Intel GPU at Balanced or Low | Andrew benches on both |

## 6. Asset register

Status words follow the brief: FINAL (meets a documented review), IN PROGRESS, PROXY (procedural or blockout),
EXTERNAL (waits on a DCC artist or licensed asset). Licence for every row: original code in this repository.

| Family (brief) | Asset | Built in | Parts and motion today | Status |
| --- | --- | --- | --- | --- |
| A | Counterbalance forklift | `VehicleModels.Forklift`, `WorldVehicles`, `WorldVehicleDetail` | body, counterweight, seat, steering wheel, overhead guard with slats, work lamps, tilt cylinders, extinguisher; single-stage mast with carriage and forks; wheels roll and steer (rear), mast tilts, carriage lifts, beacon blinks, lamps glow. At the top rack level the load backrest rides about 0.9 m above the uprights (single-stage mast). | PROXY |
| B | Racks (per rack face, merged) | `WorldInterior.BuildInterior` | uprights with footplates, ties, lacing, beams, decks, end protectors, blank location labels, load notice; cold-room racks | PROXY |
| C | Euro pallet and ten load styles, roll cages | `CargoModels` | cartons (3 looks), crates, wrapped, drums, frozen, helmets, machinery, fragile, mailbags and parcels in cages; partial loads; corner boards and straps | PROXY |
| D | Staff with PPE | `WorldPeople` | vest in role colour (colour-blind palette option), reflective bands, hard hat, scanner, tablet, labels; pivot limbs; seated drivers | PROXY |
| E | Van, box truck, semi tractor and trailer, yard tractor | `VehicleModels.Truck/Tractor` | cab glass, wipers, grille, mirrors, steps, fairing, plate, hollow box, tail lights, underrun bars, mudflaps, fifth wheel, landing legs; roller shutter follows `Truck.doors`; wheels roll and steer | PROXY |
| E | Dock: door, leveller, lip, shelter, bay lamp, bumpers, status lamp, bollard signal | `WorldBuilding`, `WorldDockGear`, `DockPose` | door rolls with `Dock.door`; leveller, lip, curtains and lamp arm from a pure mapping of state | PROXY |
| F | Roller conveyors, telescopic boom, scan arch, hub loop sorter, chute bank | `WorldConveyors`, `WorldHub` | rollers turn under moving loads, trays move at line speed, items at the simulation's belt positions, put-to-light lamps | PROXY |
| F | Chargers | `WorldInterior`, `WorldChargers` | live screen with a battery bar while charging, slate when free | PROXY |
| F | AGVs, AMRs, reach trucks, pallet jacks | none | the simulation has no such equipment | not in the game (needs a simulation decision) |
| G | Building shell with cutaway, office block, breakroom, cold room, gatehouse, yard, fence, car park, scenery | `WorldBuilding`, `WorldShellDetail`, `WorldOffice`, `WorldSite`, `WorldScenery`, `WorldSigns`, `WorldFloorPaint` | ribbed cladding, roof with skylights, HVAC, portal-frame columns, fire points, signs, floor paint; walls drop and roof lifts when the camera comes close | PROXY |

No model in the game is FINAL by the brief's gate (silhouette approval, UVs, PBR maps, LOD chain, rig, review), and
the brief itself says a procedural prototype stays PROXY until it meets that gate.

## 7. What final-quality hero art would need (EXTERNAL)

Checked on the PC on 2026-11-06 (VERIFIED): no Blender or other DCC tool is installed, and the repository holds no
.fbx, .blend, .obj or .gltf file. A final-quality forklift, rack, pallet and worker therefore need, outside this
repository's code:

1. A DCC tool (Blender is free) and an artist, or an approved licensed asset source, with the licence recorded in
   `docs/steam/asset-license-inventory.csv`.
2. A second shader path: UVs and texture maps (base colour, normal, roughness/metallic, AO) through the same
   tone-mapping and night-light terms as `VertexLit`, so imported models sit in the same light as the procedural ones.
3. An import convention: metres, the pivots in section 2, the forklift's carriage and mast as separate objects at the
   same pivots so the existing animation code drives them, LOD0/1/2 per the budgets above.
4. A benchmark scene and before/after numbers (backlog PERF-BENCH) before any hero asset replaces a proxy.

## 8. Improvements that keep the current style (no decision needed)

- Forklift: a two-stage (telescopic) mast so the carriage never rides above the uprights; pedals; chain detail.
- Racks: readable bay labels via world text at close zoom only; occupancy kept to the pallets themselves.
- Night: modelled high-bay fixture shapes above the existing light pools.
- Per-camera detail: thin out small props and labels when zoomed far out (labels already have Smart/All/Off).
- Performance: one mesh per conveyor run instead of a renderer per roller; instancing or batching for pallets.
- World accessibility: give dock status lamps a shape or symbol as well as a colour.

## 9. Realism round 3: the site's working life (10 November 2026)

What the world now does beyond the models (`briefs/realism-3/README.md` has the research behind it, pictures and the
bench): trucks show brake lights, indicators before turns and hazards while reversing, and their shells ride on springs
over the wheels (`WorldVehicleSignals`); drivers climb down at the door, chock the trailer's wheel from the door's stand
and wait in a painted DRIVERS zone (`WorldDrivers`); pigeons on the boundary fence, gulls overhead and a security
officer at the gatehouse (`WorldLife`); red zone lines beside working forklifts; people turn their heads to a forklift
nearby; speed limit, hi-vis and drivers' rules signs in the yard (`WorldYardSigns`). Sound: birdsong by day, a night
bed, the hall's room tone, reversing alarms for as long as a vehicle reverses (broadband or tonal), air brakes, the
parking brake, a forklift's horn, the dock leveller, cab doors and chocks (`GameAudioLife`, `LifeSynth`; recordings in
`Resources/Audio/CREDITS.md`). All drawn or heard from the simulation's own state; the simulation is unchanged.
