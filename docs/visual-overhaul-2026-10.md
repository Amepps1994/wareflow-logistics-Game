# Visual overhaul (October 2026)

What was done to bring the real, playable world closer to the reference rendering of a logistics centre
(a bright isometric cutaway: a pale clad shed with a slate roof part lifted away, navy racking packed with
cartons, a conveyor snaking across a grey concrete floor, orange forklifts, white trailers on dark dock
doors, a glass-fronted office, a car park, hedges and lawns round an asphalt yard), on top of the 1.7.0
renderer (PBR materials, environment map, day and night, weather, contact shadows, four quality tiers,
FSR 1 and NIS upscaling). The simulation, the layout, the routes, picking, the cutaway and the HUD are
untouched. Nothing here changes a save: every change is in how the world is drawn and heard.

The reference image is a style guide, not a plan: its site is not WareFlow's, so docks, lanes and the
building keep their footprints and the image's logo is not used.

## What changed, by milestone

### Milestone 1: the first visible art pass (five commits)

- **Palette** (`render/palette.ts`, `daylight.ts`, `textures.ts`, `contactShadows.ts`, `styles/tokens.css`):
  pale profiled cladding over a charcoal base band, a slate roof, grey asphalt with a concrete apron, lawns
  and hedges, navy-blue racks and conveyors, safety-orange forklifts, green-grey glazing. WareFlow's blue
  stays for the brand (signs, the fascia stripe, the office band, the roof roundel). Daylight, the sky and
  the ground bounce lose their blue cast; the generated concrete and grain textures and the contact shadows
  go neutral; the window background colour follows.
- **Yard and grounds** (`layers/staticWorld.ts`, `layers/apron.ts`): asphalt with darker driving lanes, a
  concrete apron in front of the doors, pale footpaths with white edges, a kerb and a clipped hedge round
  the inside of the verges (clear of every lane, path and bay), lawns with hedges either side of the office
  door, and tyre tracks and grime in each dock bay under its paint (`tyreMarksTexture`).
- **Warehouse shell** (`layers/warehouse.ts`): ribbed cladding between the base band and the blue fascia
  stripe under the white coping; the dock doors in charcoal portals with grey roll-up doors and a yellow
  bollard either side on the apron; the roof as slate sheet with ribs running down to the eaves, a white
  roundel round the blue logo and quieter skylights; rack frames with footplates and zig-zag bracing; the
  floor paint recoloured for the grey floor.
- **Conveyors, office, cars** (`layers/conveyors.ts`, `layers/site.ts`): navy conveyor frames and rails
  over a dark bed; the office block glazed in continuous ribbons per floor between dark mullions; staff cars
  in everyday greys, blacks, whites and dark blues.

### Milestone 2: animation tied to state (two commits)

- **Wheels** (`models/vehicles.ts`, `layers/vehicles.ts`, `render/wheelMotion.ts`): the wheels leave the
  merged vehicle bodies for one instanced mesh per wheel size, placed every frame from the body's position
  and heading. They roll by the ground the vehicle covers (backwards in reverse, still at a standstill) and
  the steered axle points where the vehicle is going: a truck's and the tractor's front axle by its
  direction of travel, folded for reversing; a forklift's rear pair by how fast it turns for the ground it
  covers, with the sign of rear steering. A tread block makes the roll show. Moving trucks ride on a few
  millimetres of suspension bounce. The motion is pure and tested (`tests/wheels.test.ts`); the coplanar
  check sits each wheel on its axle against its body.
- **Staff on a break** (`layout/walkways.ts` `BREAK_SEATS`, `layers/people.ts` `restSeat`): someone idle at
  a break slot that is a seat (the benches by the table, the welfare sofa) sits facing it, arms resting,
  still clickable; standing spots stay standing (`tests/people.test.ts`).
- Doors, fork height, headlights, reversing lights and beacons already followed the simulation and are
  unchanged.

### Milestone 3: rendering polish (one commit)

- **Surfaces by kind** (`render/geo.ts`): `steelMaterial()` (satin, half metal) for the racking and the
  conveyor lines, `claddingMaterial()` (semi-gloss, faintly metallic) for the warehouse walls and roof and
  the office block, beside the matt default for cartons and wood, the bodywork and the sealed floors. The
  meshes already drew on their own, so no draw call is added (`tests/materials.test.ts` ranks them).
- Lighting: the daylight keyframes were neutralised with the palette; the day and night tests still hold
  (bright days, a readable blue-hour night, smooth through midnight).

### Milestone 4: sound (one commit)

- **Positional voices** (`audio/soundscape.ts`, `audio/audioService.ts`): the three loops stay as the bed
  for the distant mass; the loudest few trucks and forklifts near the look-at point each get a loop source
  of their own, panned to where they sit across the screen (a `StereoPannerNode`, from the camera's yaw) and
  pitched by their speed (a low idle at a door or the gate, rising with road speed; a forklift's motor
  rising as it drives, steady for a lift). A vehicle with a voice counts for less in the bed. Placed
  one-shots, the reversing beeper among them, are panned the same way. Voices keep their slot while heard
  and fade out when gone; Settings → Ambience silences them with the loops. Pure and tested
  (`tests/audio.test.ts`).
- **Foley on live events** (`scripts/build-audio.py`, `public/audio`, the systems): five new samples, all
  from CC0 recordings fetched by the existing build at pinned commits, each played only on a real event
  and panned to where it happens. A dock's roll-up door as it starts to open for a docked truck and to
  close after one (Adafruit's drawer rollers slowed to door size); a forklift's hydraulics while its mast
  rises (Adafruit's lift motor, band-limited); a sorter's scanner reading a label and the printer running
  off the new one (a Kenney blip twice, then Adafruit's label printer); a pallet landing on a rack's wire
  deck, distinct from one set down on the floor or in a trailer (Adafruit's warehouse wire deck); and a
  forklift's motor failing when a breakdown event picks it (m1a2t3z4's "Car breaks down", slowed). Credits
  are regenerated by the build (`public/audio/CREDITS.md`, `src/game/audio/credits.ts`); a missing file
  falls back to the WebAudio synth stand-in like every other one-shot.

### Tooling

- `node scripts/world-shots.mjs <folder> --save=<save.json> [--only=a,b] [--quality=high] [--hud]`
  photographs one saved game from fixed cameras at fixed hours and weather with the HUD hidden, against a
  Vite dev server on port 5199, so two runs on different code compare the art alone. Shots: the default view
  by day with the roof on and off, the docks close up, the yard, night, the overview, rain, the racks, the
  office and car park, dusk from the west, the break area (with people staged on the benches) and a live
  shot after six seconds of play. The bench save (`scripts/bench-save.ts`, 200 sim minutes) is the subject.

## Measured

On Andrew's PC (NVIDIA GeForce RTX 5070 Ti, Windows 11, a 4K display at 150 %), `node scripts/desktop-bench.mjs
ultra,high,balanced,low 12` on the busy bench save, vsync off, canvas 3819×1993 at Ultra and High,
3182×1661 at Balanced, 2546×1329 at Low:

| Quality | 1.7.0 fps | branch fps | 1.7.0 p50 / p95 / p99 ms | branch p50 / p95 / p99 ms |
| --- | --- | --- | --- | --- |
| Ultra | 925 | 860 | 0.9 / 1.9 / 2.9 | 1.0 / 2.2 / 3.1 |
| High | 999 | 921 | 0.9 / 1.8 / 2.7 | 0.9 / 1.9 / 2.9 |
| Balanced | 1,244 | 1,119 | 0.8 / 1.0 / 1.4 | 0.9 / 1.1 / 1.4 |
| Low | 1,601 | 1,509 | 0.6 / 0.8 / 1.1 | 0.6 / 0.8 / 1.1 |

About a tenth of a millisecond a frame more (7–10 % fewer frames at these uncapped rates): the hedges, the
roof ribs, the rack bracing, the bollards, the bay wear decals and the instanced wheels. No console errors
in either run (the one warning, a shader precision note from ANGLE, is in 1.7.0 too). The 1.7.0 figures
come from the `recheck` worktree's build of the 1.7.0 code. Not measured: an integrated GPU or a software
renderer (the Low tier draws the same geometry without shadows, ground texture or environment lookup, as
before); the draw-call count (the wheels add at most seven instanced draws for the whole fleet).

Checks: 584 unit tests (new: wheels, people, materials, audio voices and pan, the
coplanar check with wheels), 19/19 acceptance checks, lint, typecheck, `vite build` and the desktop smoke
test pass.

## Deferred, in the prompt's terms

- **GTAO / SSAO and SMAA at High and Ultra (C3).** The frame is drawn either straight to the multisampled
  canvas or into the upscaler's multisampled 8-bit scene target that three tone-maps and sRGB-encodes as it
  does the canvas (`render/upscale/pipeline.ts`); an `EffectComposer` would have to sit between the scene
  pass and FSR/NIS, take a depth texture the MSAA target does not resolve, and re-do the colour handling
  the upscalers depend on. That is the rewrite the prompt says not to chase; the baked contact shadows and
  the per-part bottom darkening remain the ambient occlusion at every tier.
- **Conveyor rollers turning (A4).** The rollers are merged into the line; the loads already travel it, so
  the line reads as working. Turning rollers would want an instanced roller mesh (about 190 instances).
- **Rain on the roof as a foley variant, conveyor rolling as a loop (D).** The generated rain loop and
  the moving loads already carry these; a recorded roof-rain layer and a roller loop would be the next
  two samples through the same build.
- **Music, UI and SFX as separate volume controls (D).** There is no music; Sound, Volume and Ambience
  stay as they are.
- **Truck rear doors opening at the dock (B1).** The rear sits against the door, so nothing would show.
- **Normal-mapped cladding, bevelled props, bloom on lamps (the 1.7.0 roadmap's phase 3).** Not started.
- **Congestion explanations and HUD rearrangement (E2, E4).** Out of this visual pass; the forklift
  traffic audit (`docs/forklift-traffic-audit.md`) stands.

## Next three

1. Instanced conveyor rollers that turn while the line carries loads, with a roller loop beside them.
2. Roughness variation and grime decals on the warehouse floor and the apron beyond the bays.
3. A recorded roof-rain layer over the generated rain, heard when the camera is inside the building.
