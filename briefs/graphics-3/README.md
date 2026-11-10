# Graphics round 3: light from the sky, a faster High, scanned materials (10 November 2026)

Andrew asked to get the most out of Unity's graphics and make the game as real as possible, researching first. This
round is the rendering lane of four parallel threads (the others: realism of models and world, gameplay depth, new game
elements). Branch `claude/project-thread-tf9g77`, off main `bb5b5c8` (2.3.0). URP 17.6 on Unity 6000.6.8f1, as before.

## What the research found

**In Unity 6.6 / URP 17.6 itself** (read from the package's own source, then checked against Unity's preview threads):

| Feature | State in 6.6 | Used here? |
| --- | --- | --- |
| Screen-space reflections | hidden behind the `URP_SCREEN_SPACE_REFLECTION` define; 6.7 makes it public | already on (2.3.0) |
| GTAO ("ground truth" ambient occlusion), compute path with temporal filtering | hidden behind `MODERN_SSAO`; preview for 6.7 LTS, "costs a little more than SSAO" | not yet: see below |
| Surface Cache GI (real-time bounce light, compute ray tracing) | hidden behind `SURFACE_CACHE`; preview for 6.7 LTS; needs static batching off; reads each material's albedo from its Meta pass, so a vertex-coloured world like ours would bounce one grey; users report noise and device-removed crashes | no: revisit on 6.7 LTS |
| Depth priming (the opaque pass shades each pixel once, after a depth pass) | available, but URP turns it off whenever MSAA is on | yes |
| Temporal anti-aliasing, STP, DLSS, FSR 2 | available (the upscalers since #54) | tried for integrated High; too costly on the Intel GPU (SMAA instead) |
| Variable-rate shading | the render-graph API exists, but URP's own passes do not use it | no |

**In comparable games**: the realistic management and transport games (Cities: Skylines II on HDRP, Farming Simulator 25,
Transport Fever 2, the Planet Coaster / Jurassic World Evolution engine) all lean on the same few things: large-scale
ambient light that is shaded where the sky is hidden (global illumination or, in most open-world games, a world-space
occlusion worked out from a height map of the world, as Far Cry and Assassin's Creed did), temporal anti-aliasing,
scanned (photogrammetry) materials, and weather and atmosphere. WareFlow already had the scanned ground and walls, the
weather, the clouds and the screen-space effects; what it lacked most was the large-scale shading: a rack aisle, the
floor under a shelf or the yard beside a 7.5 m wall were lit by the whole sky as if they stood in an open field.

**Where 2.3.0's time goes on the Intel GPU** (the bench's own player, High at 15:00, 14.1 ms a frame; each effect
switched off in turn with the new `-wareflowBenchOff`, plus the GPU time of the passes that have a GPU sampler):

| Effect | Cost on High | on Ultra |
| --- | --- | --- |
| Sun shadows (map 1.76 ms, sampling the rest) | 2.4 ms | 3.5 ms |
| Ambient occlusion with the depth-and-normals pass it needs | 2.3 ms | 1.5 ms (SSR needs that pass anyway) |
| Surface detail (the scanned layers) | 2.0 ms | 2.3 ms |
| Multisampling (2x, 4x) | 1.0 ms | 2.4 ms |
| Screen-space reflections | none by day (High runs them only in the wet) | 2.3 ms |
| Cloud shadows | 0.2 ms | 0.2 ms |
| Fog's sun side, golden-hour shade, ground haze | nothing measurable | nothing |
| **Overdraw**: shading surfaces later hidden behind others | about 3 ms (MSAA off and depth priming on: 13.1 to 9.7 ms) | |

## What changed

### Sky occlusion: shade wherever the sky is hidden (the biggest change)
Every point of the site now takes as much of the sky's light as it can actually see. An aisle between tall racks, the
floor and the pallets under the shelves, the inside of a trailer at a door, the yard at the foot of the warehouse wall
and between parked trailers, and the ground under a canopy or a tree are darker than open ground, softly, over metres,
as they are in life; the sky's reflection on glossy floors and paint drops there too. It shows most on overcast days,
when the sky is most of the light, and it grounds the whole picture. The ambient occlusion the game already had only
reaches some tens of centimetres on screen; this reaches across aisles and yards and holds still as the camera moves.

How: every two seconds (and at once when the site changes) the world's solid parts are drawn from straight above into a
height map, with the stock on the racks but without the roofs (the cutaway lifts them), vehicles or people; a 3D texture
over the site (one-metre slices up to 11 m) then holds how much of the sky each point loses towards each side, so a wall
or a pallet's side counts only the side it faces. Thin things (hanging lamps, lamp posts, rack uprights) are passed over,
and a tree's crown or a canopy with room beneath it hides a third as much as a solid wall would. It costs under 0.1 ms a
frame on the Intel GPU and about 9 MB of video memory. On Ultra, High and Balanced; Low draws none.

### High and Balanced faster: each pixel shaded once
On the Intel GPU about 3 ms of High's 14 went on shading surfaces that something nearer then covered. URP can skip that
work (depth priming: the depth pass the ambient occlusion already draws stands as the depth, and the lit pass shades each
pixel once), but only without multisampling. Balanced never multisampled, so it gains at once; High on integrated
graphics now smooths its edges with SMAA instead of 2x multisampling. On the Intel GPU that made High about 28 % faster
than 2.3.0 at 15:00 and 40 % at 22:00 in rain, and Balanced about 20 % faster, back level with 2.2.0. Ultra keeps 4x
multisampling, High on dedicated cards keeps 2x, and any preset primes the depth under DLSS, FSR 2 or STP (which turn
multisampling off). Temporal anti-aliasing was tried for integrated High too: it smoothed fine lines best (door slats,
roof ribs, rack decks) but cost about 3.5 ms on the Intel GPU, as much as the multisampling, so SMAA it is; picture 10
shows the edges.
### Scanned materials for cartons, plastic and steel
Four more kinds of surface take CC0 scans (ambientCG): cartons (Cardboard 004), moulded plastic crates and barriers
(Plastic 018 B), painted steel (powder-coated Metal 028: the racking, forklift bodies, cabs, doors, bollards) and bare or
galvanised steel (Metal 038: forks, rails, rims, posts, rack decks). They shade the parts' own colours, as the concrete,
asphalt, sheeting and timber scans do, so the palette still reads as chosen. Credits in TEXTURE-CREDITS.md beside the
exe, THIRD-PARTY-NOTICES and the Steam asset inventory.

### Smaller
- The large tone variation over floors and walls and the rain's puddles read one texel of a small noise lattice each
  instead of working out eight hashes a pixel (the same look; High about 0.2 ms faster on the Intel GPU).
- The bench measures more: `-wareflowBenchPasses` (GPU time per render pass, in a development player built with
  BuildTools' `-buildDevelopment`), `-wareflowBenchOff` (effects off for a run), `-wareflowBenchRenderer`, and
  `-wareflowAntialiasing taa|smaa|fxaa|none|msaa2|msaa4` for pictures and the bench.

## Pictures
Labelled pairs, 2.3.0 on the left and this pass on the right, the same steps (`HudShot`, the classic building unless
named, the HUD left out, High as the editor draws it):

| Picture | What it shows |
| --- | --- |
| `01-overcast-hall` | Overcast: the aisles between racks, the floor beside the walls and the dock wall now shaded |
| `02-clear-hall` | 15:00 clear: the same, gentler under a strong sun |
| `03-racks-close` | Pallets on the lower levels and the floor under the shelves darker; powder-coated racking |
| `04-docks-yard` | The yard beside the dock wall, shaded towards its foot |
| `05-night-hall` | 22:00: the hall's light a little less under the shelves and by the walls |
| `06-trailer` | Into a trailer at a door: its load in the trailer's shade |
| `07-pallets-materials` | Scanned cartons, plastic crates, racking and decks |
| `08-forklift` | A forklift by the racks |
| `09-site-opening` | The opening view: the yard by the walls, the ground under trees |
| `10-intel-edges` | The players themselves on the Intel GPU, High: 2.3.0's 2x multisampling and this pass's SMAA with depth priming (the dotted door panels are the Intel GPU's, in 2.3.0 too) |
| `11-trees` | Under trees: soft shade, not a stain |

## Frame rate
The player's own bench (`-wareflowBench`: the hub, 1920×1080 full screen, 10 s a preset), frames a second. The machine was
busy with the other three threads' editors and tests for both batches, so each player ran twice, interleaved, and only
the differences within a batch mean much; the numbers are lower than on a quiet machine. RTX runs are left out: the
other threads' editors were drawing on that card at the same time.

Batch 1 (09:34-09:54Z): 2.2.0, 2.3.0 and this pass (with temporal anti-aliasing on integrated High, since replaced):

| Intel GPU | 2.2.0 | 2.3.0 | This pass |
| --- | --- | --- | --- |
| 15:00 Ultra | 66.2 | 44.8 | 46.4 |
| 15:00 High | 87.6 | 65.8 | (68.1 with temporal AA) |
| 15:00 Balanced | 104.8 | 87.5 | 103.8 |
| 15:00 Low | 164.1 | 155.6 | 150.2 |
| 22:00 rain Ultra | 59.8 | 40.9 | 41.6 |
| 22:00 rain High | 81.2 | 61.6 | (66.1 with temporal AA) |
| 22:00 rain Balanced | 97.8 | 80.0 | 96.0 |
| 22:00 rain Low | 160.1 | 148.6 | 142.2 |

Batch 2 (09:58-10:04Z), the final build (SMAA on integrated High) against 2.3.0:

| Intel GPU | 2.3.0 | This pass |
| --- | --- | --- |
| 15:00 Ultra | 40.6 | 44.6 (+10 %) |
| 15:00 High | 61.5 | 79.0 (+28 %) |
| 15:00 Balanced | 79.9 | 97.9 (+23 %) |
| 22:00 rain High | 53.0 | 74.4 (+40 %) |

Earlier, on a quiet machine (08:45-09:16Z), the trial build drew High at 102 fps with depth priming and no
anti-aliasing against 2.3.0's 71; SMAA costs about 1 ms of that. Low came out 3-4 % slower than 2.3.0 in batch 1 (it
draws no sky occlusion, so most likely the bigger shader, or the load); worth checking on a quiet machine before release.

## Not done, and why
- **GTAO** would give better contact shading on Ultra and High with dedicated cards, but in 6.6 it is a hidden preview
  that changes how URP's ambient occlusion is configured; worth trying when 6.7 LTS makes it public.
- **Surface Cache GI** (real bounce light) is the biggest step left towards realism, but it is a 6.7 preview, reads
  albedo per material (our world is coloured per vertex, so the bounce would be one grey), and testers report noise
  and crashes. Revisit on 6.7 LTS.
- **Contact-hardening sun shadows**: at these sizes the sun's penumbra is a few centimetres, so the change would be
  slight for its cost.

## Merge notes
`VertexLit.shader` (WfLit gained a `skyOcc` parameter; the DepthOnly and DepthNormals passes transform exactly as the
lit pass does, which depth priming needs), `GraphicsQuality.cs` (`ForThisGpu`, `Now`, the sky occlusion flag),
`HudTitle.cs` (the Graphics line), `WorldView.cs` (two hooks), `WorldWear.cs` (its `OnDestroy` also lets the sky
occlusion go), and the renderer assets' `m_DepthPrimingMode`. Any new opaque shader needs DepthOnly and DepthNormals
passes, or depth priming will draw nothing of it.
