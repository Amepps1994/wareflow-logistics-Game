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

At start the game draws a texture for each kind on the GPU (`Shaders/SurfaceBake.shader`, `Game/SurfaceTextures.cs`):
a seamless tile of a few metres holding a shade, a gloss and a bump map, made from noise to be what the kind looks
like up close. For seven of the kinds (Andrew, 9 November: "do 2") photo-scanned sets from Poly Haven (CC0) now take
the place of the drawn ones: worn concrete floor, crack-free asphalt, box-profile metal sheet (the walls and the
roof), rough sawn timber, grass, concrete block wall and pebbles. They were packed by `Game/Editor/SurfacePhotos.cs`
into one 1024-pixel layer per set in `Resources/Surfaces` (brightness only, so the game's colours keep their hue;
high-passed so no tile shows its repeat; roughness as gloss; the normal map), compressed at high quality, and each is
laid at its real size in the world (2 to 4 m; the timber 0.5 m). The kinds without a photo keep the drawn layers:

| Kind | Detail |
| --- | --- |
| Concrete, asphalt, wall cladding, roof sheet, timber, grass, block, gravel | photo-scanned (Poly Haven, CC0): scuffs and scratches in the concrete, the asphalt's stones, the sheets' box profile and screw rows, timber grain and splits, grass blades and leaf litter, block bond, pebbles |
| Paint (racks, forklifts, cabs, doors) | drawn: orange peel, fine scratches, the odd chip |
| Rubber, cardboard, plastic, glass, metal, fabric | drawn: grain, fibre, wrinkles, smudges, galvanised spangle, weave |
| Line paint | drawn: worn through in patches and scuffed by wheels, its colour kept so the lanes still read |

The downloads (71.1 MB: the 2K maps, and Asphalt 04 at 1K to stay within the size agreed, every file checked against
Poly Haven's published checksum) stayed in a scratch folder; the repository holds the seven packed layers (21 MB of
PNG) and the player grows from 104 to 113 MB. Credits: `Resources/Surfaces/CREDITS.md`, shipped beside the exe as
`TEXTURE-CREDITS.md`, a section in the third-party notices, and rows in `docs/steam/asset-license-inventory.csv`.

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
rough surfaces); High runs a cheaper version only while the ground is wet, when they matter most, except on
integrated graphics, where High runs none (Andrew, 9 November: "do 1"; in rain they cost the Intel GPU about 2 ms). Note that at the game's fixed 50° camera, reflections on the ground are faint by physics
(water reflects little when seen from above), so they show most on wet ground at night and on glossy paint.

### Night
On High the yard lamps and the dock floodlights are real lights (shadowless spots through URP's Forward+ light
loop; on integrated graphics High paints their pools instead), and on Ultra the hall's high-bay lamps too: a lorry, a forklift or a person under a lamp is lit by it, the
light falls off over its pool and, on wet ground, shines in the rain rings. Balanced and Low keep 2.2.0's painted
pools of light, which cost almost nothing.

### Presets
| | Ultra | High (default) | Balanced | Low |
| --- | --- | --- | --- | --- |
| Surface detail | 1024 px | 512 px | 256 px, no large tone variation | off (frees the video memory) |
| Reflections | always | when wet (none on integrated graphics) | off | off |
| Real lamp lights | all | yard and docks (painted pools on integrated graphics) | off (painted pools) | off (painted pools) |
| Everything else | as 2.2.0 | as 2.2.0 | as 2.2.0 | as 2.2.0 |

The surface textures take about 95 MB of video memory on Ultra, 24 MB on High and 6 MB on Balanced. "Integrated
graphics" is Intel's own (not its Arc A and B cards) and AMD's built into its processors (`GraphicsQuality.Integrated`).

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
| `17-generated-vs-photo-docks`, `18-generated-vs-photo-opening` | This pass with its drawn surface layers (left) and with the photo-scanned ones (right) |

## Frame rate
The player's own bench (`-wareflowBench`: the hub from a fixed seed at 15:00 and at 22:00, 1920×1080 window, the
camera going round four views, 10 s a preset), the released 2.2.0 player and this pass's player run back to back in
slots agreed with the other threads. The bench's 22:00 is in rain. Frames a second; 0 errors logged in every run.

| GPU and hour | Ultra | High (default) | Balanced | Low |
| --- | --- | --- | --- | --- |
| Intel, 15:00 | 78.2 → 62.2 (−20 %) | 106.0 → 83.8 (−21 %) | 128.3 → 108.8 (−15 %) | 199.2 → 186.2 (−7 %) |
| Intel, 22:00 in rain | 70.4 → 53.8 (−24 %) | 97.7 → 77.9 (−20 %) | 122.7 → 100.8 (−18 %) | 194.3 → 182.9 (−6 %) |
| RTX 5070 Ti, 15:00 | 1141 → 853 | 1253 → 1175 | 1256 → 1193 | 1436 → 1414 |
| RTX 5070 Ti, 22:00 in rain (first build, before the photos) | 1028 → 744 | 1155 → 848 | 1116 → 1086 | 1303 → 1265 |

The Intel rows and the RTX day row are the final build (10:17-10:30 UTC); the photo layers cost nothing measurable
over the drawn ones (they are sampled the same way). Before "do 1", Intel High at 22:00 in rain ran 66.9 fps: the
screen-space reflections cost about 2 ms there, so integrated graphics now run High without them (77.9). The lamps as
real lights turned out to cost little; High on integrated graphics paints them anyway, as agreed.

Where the rest goes on the Intel GPU: the surface detail costs about 2.5 ms by day on High and 1.4 ms on Balanced;
Ultra about 3.3 ms with its reflections. Every preset on both GPUs stays over 60 fps except Intel Ultra at night in
rain (54; 62 by day); the art bible's target (60 fps at 1080p on the Intel GPU at Balanced or Low) holds with a wide
margin, and Balanced runs about as fast as 2.2.0's High did. On the RTX card every preset stays over 740 fps.

The bench's draw-call counter reads about 400 lower wherever the screen-space reflections run (Ultra, and High in the
rain before "do 1"), most likely URP's reflections path drawing the scene's depth and normals once for both its
own pass and the ambient occlusion. It goes back up when they are off (High on Intel in rain: 986 → 1371); nothing is
missing from the picture.

## Tests
Run on `0924073`; the commits after it change no simulation code (rendering, assets and tools only):
- **Simulation suite** (`unity/Sim/test.ps1`): **925 passed, 0 failed**, 23 skipped (the fixture recorders), of 948.
- **`wareflow-sim acceptance`**: 19/19.
- **`wareflow-sim peaks`** against `tests/fixtures/peaks/baseline-hub.json`: gates pass. (This pass changes no
  simulation code.)
- **Game code** compiles with 0 errors; VertexLit, SurfaceBake and URP's reflection shaders compile with 0 messages; the
  Windows player builds (113 MB with the photo layers) and its smoke test (a new game, 10 s, a picture) passes with 0
  errors at Ultra, High, Balanced and Low; every bench run logged 0 errors.

## Left for Andrew to decide
Decided on 9 November ("do 1 and 2"): High is lighter on integrated graphics, and the CC0 photo-scanned textures are
in. What is still open:

1. **A filmic tone curve.** The game keeps its neutral tone map (the palette shows as chosen; markers and status
   colours stay exact). A filmic curve (URP's ACES) gives more photographic contrast and rolls off highlights the way
   a camera does, but shifts colours: oranges and greens grow more saturated, pale surfaces greyer. It could be an
   option in Settings.
2. **More photo sets.** Paint, rubber, cardboard, plastic, glass, metal and fabric keep their drawn layers; good CC0
   scans of those are scarcer and smaller parts show them less. A further set or two (galvanised steel, cardboard)
   would be another 10-20 MB to download.
3. **HDRP.** URP is your decision and stays. HDRP would add volumetric fog and light shafts, ray-traced or screen-space
   global illumination and better reflections, but it would need the game's shader rewritten for it and would cost the
   Intel GPU far more than this pass did; URP's experimental real-time GI (Surface Cache GI, also in 17.6) cannot read
   the game's vertex colours, so I left it out.
4. **Left out on purpose:** motion blur and depth of field. The camera pans across a planner's view, where blur makes
   things harder to read; a top-down depth of field also makes a real site look like a model.
