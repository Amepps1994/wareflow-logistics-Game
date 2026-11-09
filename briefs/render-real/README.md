# Rendering realism pass (9 November 2026)

Andrew asked for the most realistic graphics the Unity engine can give WareFlow. This pass owns the rendering
(light, materials, reflections, post-processing, weather and time of day, quality presets); a sibling pass owns the
models. It stays on URP (Andrew's decision) and pushes it: everything here is URP 17.6 as it ships with Unity
6000.6.8f1, plus the game's own shaders. Branch `claude/project-thread-b2i43x`, off main `80ca2c3` (2.2.0).

## What changed

### Surface materials (the biggest change)
Model parts now say what they are made of: concrete, asphalt, wall cladding, roof sheet, paint, rubber, wood,
cardboard, plastic, glass, bare metal, grass, fabric, block, gravel or line paint (`Game/Surface.cs`). The kind comes
from the part's palette colour, so most of the world is covered without touching the model code (shaded variants and
one-off colours stay flat until the model code names their kind with `GeoBuilder.surface` or `PartOpts.surface`, as
the models pass does for its new parts).

At start the game draws a texture for each kind on the GPU (`Shaders/SurfaceBake.shader`, `Game/SurfaceTextures.cs`;
nothing downloaded, nothing stored in the repository): a seamless tile of a few metres holding a shade, a gloss and
a bump map, made from noise to be what the kind looks like up close:

| Kind | Detail |
| --- | --- |
| Concrete | cloudy tone from the pour, sand and aggregate speckle, pores, stains, short broken hairline cracks |
| Asphalt | its stones and the darker binder between them, patches where the tar bleeds, worn areas |
| Wall cladding | the sheets' small stiffening ribs, rain streaks running down, the paint's orange peel |
| Roof sheet | the pans' ribs, a chalky weathered coil finish, streaks down the slope, the odd lichen spot |
| Paint (racks, forklifts, cabs, doors) | orange peel, fine scratches, the odd chip |
| Rubber, wood, cardboard, plastic, glass, metal, grass, fabric, block, gravel | grain, fibre, wrinkles, smudges, galvanised spangle, blades, weave, block bond, stones |
| Line paint | worn through in patches and scuffed by wheels, its colour kept so the lanes still read |

The game's shader (`Shaders/VertexLit.shader`) lays each kind's texture over the part in the part's own space (so it
rides with a moving truck) and uses it to shade the colour, tip the surface for the light, and vary the gloss. It
divides out each texture's average, so on average every part keeps exactly its palette colour. On top: tone that
wanders over metres so a big yard or roof never shows its repeat, grime at the foot of walls and upright things,
puddles that form in rain on the ground (mirror-smooth, seen mostly by what they reflect), and snow that hides the
detail where it lies. The hall's sealed floor has a soft sheen.

### Light
- **A clear day's balance.** 2.2.0 lit open ground more from the sky than from the sun, which flattened midday and
  made shadows faint. Now the sun gives about two to two and a half times the sky's light on open ground, the
  sky is a little bluer, so shadows read darker and cooler, and the day is exposed about a tenth lower so pale
  concrete and white cladding no longer wash out. Cloud gives the sun's light to the sky (overcast is soft and even,
  as it is). The golden hour and the blue hour keep their colour.
- **Ambient occlusion** is stronger and reaches further (1.0 at 0.8 m), so trucks, racks and pallets sit on the
  ground.

### Reflections
URP 17.6's screen-space reflections are switched on (they ship behind the scripting define
`URP_SCREEN_SPACE_REFLECTION`). Wet ground and puddles, the hall's floor, glass and glossy paint reflect what stands
on and around them, not only the sky. Ultra runs them always (half resolution, depth-pyramid march, soft blur for
rough surfaces); High runs a cheaper version only while the ground is wet, when they matter most, so a dry day costs
the Intel GPU nothing. Note that at the game's fixed 50° camera, reflections on the ground are faint by physics
(water reflects little when seen from above), so they show most on wet ground at night and on glossy paint.

### Night
On High the yard lamps and the dock floodlights are real lights (shadowless spots through URP's Forward+ light
loop), and on Ultra the hall's high-bay lamps too: a lorry, a forklift or a person under a lamp is lit by it, the
light falls off over its pool and, on wet ground, shines in the rain rings. Balanced and Low keep 2.2.0's painted
pools of light, which cost almost nothing.

### Presets
| | Ultra | High (default) | Balanced | Low |
| --- | --- | --- | --- | --- |
| Surface detail | 512 px | 512 px | 256 px, no large tone variation | off (frees the video memory) |
| Reflections | always | when wet | off | off |
| Real lamp lights | all | yard and docks | off (painted pools) | off (painted pools) |
| Everything else | as 2.2.0 | as 2.2.0 | as 2.2.0 | as 2.2.0 |

The surface textures take about 24 MB of video memory on Ultra and High, 6 MB on Balanced.

## Pictures
Labelled pairs, 2.2.0 on the left and this pass on the right, taken with the same steps (`HudShot`, the hub at 15:00
on day 1 unless stated, the HUD left out with the new `hud:off` step; High unless stated):

| Picture | What it shows |
| --- | --- |
| `01-opening-1500` | The opening view: the roof's sheets and ribs, the apron's concrete, the cladding's streaks, firmer shadows |
| `02-docks-close` | The docks close up: concrete tone and cracks, the cladding's stiffeners, grime at the wall's foot |
| `03-hall-cutaway` | The hall opened: the floor's tone and sheen, worn line paint |
| `04-site` | The whole site |
| `05-rain`, `06-rain-close` | Rain: darker, glossier ground, puddles, the rain rings |
| `07-snow`, `08-fog` | Snow and fog |
| `09-golden-hour` | 18:30: warm low light, long shadows, every surface's texture in the raking light |
| `10-night`, `11-night-hall`, `12-night-rain` | 22:30: the dock floodlights as real lights; in rain their light shines in the rings |
| `13-forklifts`, `14-truck` | Close ups: paint, rubber, the floor |
| `15-car-park-night-rain-ultra`, `16-gate-night-rain-ultra` | Ultra at night in rain: cars lit by the lamp, its light glinting on the wet ground |

## Frame rate
The player's own bench (`-wareflowBench`: the hub from a fixed seed at 15:00 and at 22:00, 1920×1080 window, the
camera going round four views, 10 s a preset), the released 2.2.0 player and this pass's player run back to back on
an otherwise quiet PC (02:18-02:30 UTC; the Intel figures were run again at 02:35 with the final trims, within 1 %).
Frames a second; 0 errors logged in every run.

| GPU and hour | Ultra | High (default) | Balanced | Low |
| --- | --- | --- | --- | --- |
| Intel, 15:00 | 76.6 → 62.3 (−19 %) | 104.0 → 83.9 (−19 %) | 125.4 → 108.3 (−14 %) | 198.3 → 184.4 (−7 %) |
| Intel, 22:00 | 70.5 → 53.5 (−24 %) | 98.0 → 66.0 (−33 %) | 123.3 → 100.7 (−18 %) | 195.4 → 182.5 (−7 %) |
| RTX 5070 Ti, 15:00 | 1156 → 869 | 1278 → 1183 | 1268 → 1245 | 1437 → 1445 |
| RTX 5070 Ti, 22:00 | 1028 → 744 | 1155 → 848 | 1116 → 1086 | 1303 → 1265 |

Where the time goes on the Intel GPU (its GPU time per frame): the surface detail costs about 2.3 ms by day on High
and 1.3 ms on Balanced, and Ultra about 3 ms with its reflections; the real lamp lights add about 2.6 ms at night on
High (more on Ultra, which lights the hall too). Low, with no detail, still pays about 0.4 ms (7 %) for the larger
shader. Every preset on both GPUs stays over
60 fps except Intel Ultra at night (53.5); the art bible's target (60 fps at 1080p on the Intel GPU at Balanced or
Low) holds with a wide margin, and Balanced now runs about as fast as 2.2.0's High did. On the RTX card every
preset stays over 740 fps.

One reading I have not explained: the bench's draw-call and triangle counters read about 400 draws lower on Ultra
(day and night) and on High at night in this build, the cases that run reflections or lamp lights. That is about
one whole pass over the scene. The pictures from the player and the editor show the whole scene, its shadows and its
ambient occlusion, so I believe URP merges a pass there (its depth prepass with the normals one) rather than that
anything is missing, but I have not proven it.

## Tests
Run on `0924073`; the commits after it change no simulation code:
- **Simulation suite** (`unity/Sim/test.ps1`): **925 passed, 0 failed**, 23 skipped (the fixture recorders), of 948.
- **`wareflow-sim acceptance`**: 19/19.
- **`wareflow-sim peaks`** against `tests/fixtures/peaks/baseline-hub.json`: gates pass. (This pass changes no
  simulation code.)
- **Game code** compiles with 0 errors; VertexLit, SurfaceBake and URP's reflection shaders compile with 0 messages; the
  Windows player builds (104 MB) and its smoke test (a new game, 10 s, a picture) passes with 0 errors at Ultra and at
  Low; every bench run logged 0 errors.

## Left for Andrew to decide
1. **The Intel cost of High.** High (the default) is about a fifth slower by day and a third slower at night on the
   Intel GPU than 2.2.0, though still 84 and 66 fps. Options: keep it (recommended: it is the realistic look, and
   Balanced is there for anyone who wants 2.2.0's speed); or make High lighter (the lamp lights on Ultra only, which
   gives back most of the night's cost); or start integrated graphics on Balanced the first time the game runs. The
   upscalers the DLSS pass is adding (FSR 2 and STP) will also give the Intel GPU its frames back at a small cost in
   sharpness.
2. **Photo-scanned textures.** The surface detail is generated in the game, so nothing is downloaded or stored. CC0
   photo-scanned sets (ambientCG, Poly Haven: concrete, asphalt, corrugated steel, plywood) would look better still in
   close-ups. They are free to use (CC0) but add about 30-80 MB and need your OK to download; the shader already takes
   a texture per kind, so they would drop into the same slots.
3. **A filmic tone curve.** The game keeps its neutral tone map (the palette shows as chosen; the markers and status
   colours stay exact). A filmic curve (URP's ACES) gives more photographic contrast and rolls off highlights the way
   a camera does, but shifts colours: oranges and greens grow more saturated, pale surfaces greyer. I can add it as an
   option if you want to see it.
4. **HDRP.** URP is your decision and stays. For the record, HDRP would add volumetric fog and light shafts, ray-traced
   or screen-space global illumination and better reflections, but it would need the game's shader rewritten for it, it
   would cost the Intel GPU far more than this pass did, and URP's experimental real-time GI (Surface Cache GI, also in
   17.6) cannot read the game's vertex colours, so I left it out.
5. **Left out on purpose:** motion blur and depth of field. The camera pans across a planner's view, where blur makes
   things harder to read; a top-down depth of field also makes a real site look like a model.
