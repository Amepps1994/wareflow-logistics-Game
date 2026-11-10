# Graphics round 4: a hall lit like a building, turf, bounce light, air (10 November 2026)

Andrew asked to make the game as real as possible by all means, across four threads, then merge them in order and
publish. This is the visuals lane (rendering, lighting, weather, materials, post-processing). Branch
`claude/project-thread-ngsqc7`, off main `2a6b520` (2.4.0). Unity 6000.6.8f1, URP 17.6, as before.

## What the research found

Looking at 2.4.0's own pictures next to drone and inside photographs of real distribution sheds, the thing that gave the
game away most was the hall: with the cutaway open the roof was simply gone, so the sun and the whole sky lit the floor
and the racks as if they stood in the yard, with hard rack shadows across the aisles. A real shed is lit by rows of LED
high-bays all day (UK and Australian guidance: about 200-300 lux for picking, 4000-5000 K neutral white) and by daylight
through rooflights over 10-20 % of the roof (NARM: 10 % is the Part L minimum, 12-20 % usual), with the sun reaching the
floor only as patches under the rooflights. The 2.4.0 rooflights already cover about 19 % of the roof, so the building
itself was right; only the light was not.

Smaller things, each a known real-time technique:

| What | Source | Done? |
| --- | --- | --- |
| Light bouncing more than once in corners (occlusion lighter and coloured on pale or coloured surfaces) | Jimenez et al., *Practical Real-Time Strategies for Accurate Indirect Occlusion* (Activision, 2016): their multi-bounce fit | yes |
| Shimmer on glossy surfaces far off (fine detail, rain rings, ribs) | Kaplanyan 2016, Tokuyoshi and Kaplanyan 2019/2021: geometric specular anti-aliasing, as HDRP's NormalFiltering | yes |
| Aerial perspective: distant things paler | standard extinction over distance; a visual range of about 13 km is a fair English day | yes |
| A film response (AgX) in place of the neutral tone map | Sobotka's AgX, the polynomial three.js and Blender use; reviews call PBR Neutral accurate but "CG", AgX more photographic | tried, **not adopted**: see below |
| Unity 6.6 features since round 3 | Unity's own forums and roadmap: GTAO ships in 6.7, Surface Cache GI in 6.7 LTS; nothing new usable in 6.6 | no |

## What changed

### The hall lit as a building (the biggest change)
The hall is now lit as it would be under its roof, whether the cutaway shows the roof or not:

- **The sun comes in only through the rooflights.** The shader follows the line from each point towards the sun up to
  the roof: where it meets a rooflight, the sun gets in; anywhere else on the roof, it is in the roof's shade; where it
  leaves the building below the roof, a wall's. So on a sunny day bright patches the shape of the rooflights lie slanted
  across the floor, the racks and the stock, and move with the sun through the day. It is a texture read, not a shadow,
  so it works on every preset, Low included (which has no shadow map), and costs nothing when the roof lifts.
- **The LED high-bays light the hall day and night**, in a neutral white, from above (tops lit most, sides less,
  undersides by the floor's bounce), brightest under the lamps as the inverse-square law and the cosine have it and less
  between the rows, less again deep in the aisles and under the shelves (the sky-occlusion volume from round 3).
- **Daylight through the rooflights**: the sky's light reaches the floor only through them, a little stronger under
  each, so an overcast day is evenly bright inside and a cloud passing over still tells.
- **The sealed floor reflects the roof's underside**: a dark deck with the lamps as soft bright blots and the rooflights
  as pale strips, blurred as rough as each surface is (a ceiling map whose mips are the blur), as a power-floated floor
  shows the lamps overhead. Paint, wrap and the racks reflect it too (Ultra and High).

At night the hall looks much as it did in 2.4.0 (the lamps were already on after dark), but without the moonlit sky
washing blue over the floor.

### Turf
Grass on the ground is no longer one green: drier, yellower patches and lusher, bluer ones over tens of metres and over a
few, mown stripes on the site's lawns and the landscaped belt round it (light or dark as the
blades lie towards the camera or away), and a heatwave yellows it over a minute or so of watching, greening again after.

### Light in corners, less shimmer, air
These, the turf, and the hall's lamp pools and roof reflections are the **finer shading**: Balanced and up on a
dedicated card. Integrated graphics (and Low) draw a lean variant of the shader without them, so they run as fast as in
2.4.0 (see the frame rate below); there the hall keeps the sun through the rooflights, the daylight and an even lamp light,
and its floor reflects the roof's average (`12-hall-dedicated-vs-integrated`).

- Multi-bounce occlusion on the screen-space ambient occlusion: the corner of a white wall or the floor under a yellow
  pallet is no longer the flat grey one bounce gives.
- Geometric specular anti-aliasing: where the normal turns within a pixel, the highlight widens instead
  of glinting on and off as the camera moves.
- Aerial perspective: a few per cent of the horizon's light over the 200 m to the far edge of the site in fine weather,
  more under cloud, in rain and snow and in a heatwave's haze.
- Rain rings only where a pixel is small enough to hold one: from further off they aliased into a lattice of dots.

### Tried and left out: the film curve, and sunbeams
AgX (with and without a "punchy" look, and blended half and half with the current curve) was tried on the same views.
Plain AgX washed the whole picture out (it is built for a much wider range of light than the game's tuned scene); the
punchy look mostly turned the greens yellow and flattened the shadows without making anything look more real. The
neutral curve stays. `00-film-curve-trial.jpg` shows the four.

Sunbeams through the rooflights (the dust in the hall's air catching the sun, a six-step march per hall pixel) looked
right and were built for dedicated cards only, but their code alone slowed the Intel GPU (see below), and they were the
subtlest part, so they are out.

## Pictures
Labelled pairs, 2.4.0 on the left and this pass on the right, the same steps (`HudShot`, the classic building, the HUD
left out, High as the editor draws it on the RTX card, so with the finer shading):

| Picture | What it shows |
| --- | --- |
| `01-hall-1500` | The hall at 15:00 with the roof lifted: lit by its lamps, the sun only in patches under the rooflights |
| `02-hall-wide-1500` | The whole hall: the rooflights' patches slant across the floor and the stock; the yard outside as before |
| `03-forklifts-aisle` | Close in at the aisles: lamp-lit forklifts and racking, a sun patch across an upright |
| `04-hall-overcast` | Overcast: even daylight through the rooflights, soft lamp reflections in the sealed floor |
| `05-hall-golden-hour` | 18:30: the low sun no longer reaches in; the lamps carry the hall |
| `06-hall-night` | 22:00: much as 2.4.0, without the moonlit sky washing the floor blue |
| `07-site-1500` | The site at 15:00: mottled turf, a little air over the far fields |
| `08-site-overcast` | Overcast: the same, greyer |
| `09-yard-rain` | Rain at 15:00: the rings only close in, more haze over the distance |
| `10-site-golden-hour` | 18:30 over the site |
| `11-yard-night-rain` | 22:00 in rain at the docks |
| `12-hall-dedicated-vs-integrated` | The same hall with the finer shading (dedicated cards) and the lean variant integrated graphics draw: the rooflight sun and lamp light are the same; the lamp pools and reflections in the floor are the finer variant's |
| `13-turf-heatwave` | Turf and a mown verge close in; the fields yellowed by a heatwave |
| `14-hub-hall-1500` | The parcel hub's hall at 15:00 |
| `00-film-curve-trial` | The film curve trial: the neutral curve kept (0), plain AgX (1), punchy AgX (2), a milder look (3) |

## Frame rate
The player's own bench (`-wareflowBench`: the hub, 1920×1080 full screen, 10 s a preset), frames a second. The PC was busy
with the other three threads' editors and simulations throughout (CPU at 80-97 %), so each player ran interleaved
(2.4.0, this, this, 2.4.0) and only differences within a batch mean much.

**The first build was too slow on the Intel GPU** (4-7 % at every preset, Low too). Switching the new effects off at run
time won back only a third of it, and a bisect showed why: 2.4.0's shader with this branch's C# ran level with 2.4.0, the
hall's code cost about 0.2-0.3 ms and the smaller touches about 0.15-0.2 ms even when switched off, their code alone
taking the Intel GPU's registers. So the finer touches (the turf, the bounce, the anti-shimmer, the air, the hall's lamp
field and roof reflections) are now a shader variant of their own, which Balanced and up on a dedicated card load and
integrated graphics never do; the hall's sunbeams (a six-step march through the hall's air) were dropped. The final
build, 17:22-17:38Z:

| Intel GPU | 2.4.0 | This pass |
| --- | --- | --- |
| 15:00 Ultra | 46.0 | 46.2 (+0.3 %) |
| 15:00 High | 84.1 | 83.8 (-0.2 %) |
| 15:00 Balanced | 103.0 | 102.4 (-0.5 %) |
| 15:00 Low | 152.6 | 148.0 (-3.0 %) |
| 22:00 rain Ultra | 42.4 | 41.6 (-1.9 %) |
| 22:00 rain High | 82.3 | 82.4 (+0.2 %) |
| 22:00 rain Balanced | 99.8 | 98.6 (-1.2 %) |
| 22:00 rain Low | 149.9 | 145.5 (-2.9 %) |

Low's 3 % (about 0.2 ms) is the hall's rooflight lookup, which keeps the sun patches on Low too; Low on the Intel GPU
still runs near 150 fps. An earlier batch of the same variant (16:56Z, two A B B A rounds) had 15:00 Ultra -0.4 %, High
+1.9 %, Balanced +1.2 %, Low -1.7 %. The RTX runs (450-600 fps) were too noisy to read: the other threads' editors were
drawing on that card.

Checks on the final build (4f99c5b): player 183 MB, smoke clean (0 errors), save check 5/5, Steam self-test 111/111.

## Merge notes
- `VertexLit.shader`: `WfLit` gained a `bool hall` parameter; a `multi_compile_fragment _ _WF_FINE` in the lit pass; new functions `WfHallUV`, `WfHallSun`,
  `WfHallReflection`, `WfMultiBounce`; the indoor block after the sky occlusion in `frag`; the old flat indoor light is
  kept only for before the hall's maps exist. The define line `ENABLE_UPSCALER_FRAMEWORK;URP_SCREEN_SPACE_REFLECTION`,
  the MotionVectors pass and BuildTools are untouched.
- `WorldNight.cs`: `_WfIndoor` (the lamps' light) is now the same day and night (`HallLed`), not scaled by the night.
- `WorldInterior.cs` hands the high-bay lamps to the hall's light; `WorldBuilding.cs` the rooflights.
- New `WorldHallLight.cs`; hooks in `WorldView.Rebuild`/`Update` and `WorldWear.OnDestroy`.
- `GraphicsQuality.Fine` and the `_WF_FINE` keyword (`-wareflowFine 1|0` forces it); `BenchPasses` knows `hall` and `air`.
- Any new shader feature integrated graphics should skip goes inside `#if defined(_WF_FINE)`: a uniform branch alone still
  costs the Intel GPU its registers.
- Any thread that moves the rooflights or the high-bay lamps needs nothing more: the hall's maps are made from the lists
  the shell and the interior build.
