# Graphics round 2: sky and air (9 November 2026)

Andrew asked for the game to look as real as Unity's URP allows. The first rendering pass (`briefs/render-real`) gave
every surface its material, the clear day its light balance and the night its real lamps. This round works on what lies
between the surfaces: the sky's light as it changes over the site, the air the light passes through, and the land the
site stands in. Branch `claude/project-thread-w0owl9`, off the first pass's tip `63fb998` (main `1f3457f` merged in).
Everything is the game's own shaders and code on URP 17.6; nothing was downloaded.

## What changed

### Clouds passing over (the biggest change)
Clouds now cast soft shadows that drift across the ground, the roofs, the yard and the vehicles with the wind, as they
do over any real site seen from above. A fine day has a few small fair-weather clouds (about a seventh of the ground
in shade at any time); cloud and rain cover more of the sky (but the sun is weak under them already, so their shadows
show less, and an overcast day now has bright spells and dull ones instead of one flat grey); a heatwave's sky is
clear, and fog has none. A cloud takes the sun's light but not the sky's, so the ground under it reads cooler and
softer, as it does. The shadows are cast from a cloud base about 900 m up along the sun's direction, so they lie where
the sun really is blocked and slide as it moves. They drift in real time and stand still while the game is paused or
Reduced motion is on.

How: a cloud texture made in code at start (256 texels, tiling, about 1.4 km of sky per repeat), sampled twice by the
game's shader (the large shapes and finer detail drifting a little faster, so the clouds change shape as they go). Off
on Low, which draws no shadows at all.

### Fields round the site
The open land round the site was a pale, paper-like cream. It is now rough grass and meadow: a field's mid green,
lusher in the hollows and drier and sun-bleached on the rises, duller and darker than the mown verges and lawns, with
the photo-scanned grass of the first pass laid over it. The site now sits in a landscape rather than on a page.

### The golden hour keeps its blue shade
The evening's warmth used to tint the whole picture, shade and all, which turned the golden hour sepia. Now the warm
balance goes to what the sun lights, while the shade, lit only by the blue sky, keeps a cooler one, as a camera sees a
low sun: warm walls and roofs, blue-grey shadows across the yard. The split follows how much of each point's light
comes straight from the sun, so a dark object in the sun stays warm and a pale one in shade stays cool. Midday is all
but unchanged (it has almost no warmth to split), and the blue hour and the night still lean cool everywhere.

### The far haze brightens towards the sun
The far fog and the low ground haze are now brighter and warmer on the side of the sun, where the air scatters its
light towards you, most at a low sun and in fog. It shows when the camera is turned to face the sun, especially at the
golden hour and on misty mornings.

### Lamps in rain, fog and snow
After dark every yard lamp and dock floodlight wears a soft halo in rain, fog or snow, and its cone of light shows as a
pale shaft from the lamp down to its pool, as the drops and the mist scatter it. In clear air there is only a faint
glow round the lamp head. The brightest middle passes the bloom's threshold, so the night's bloom softens it. The hall's
lamps have none, since no weather comes indoors. Each lamp is a few triangles, rebuilt each frame only after dark.

### Pictures now show the shadows players see
The screenshot tool (`HudShot`) drew every picture with the editor's fixed shadow reach (the opening view's, 178 m), so
its close-ups showed shadows several times softer than the game draws them: the game fits its shadows to the camera's
distance every frame. The tool now fits them the same way for its run and puts the editor's settings back before it
quits. Picture 10 shows the difference; every other pair here was taken with the fixed tool on both sides.

## Pictures
Labelled pairs, the first pass on the left and this one on the right, taken with the same steps (`HudShot`, the hub,
day 1, the HUD left out, High):

| Picture | What it shows |
| --- | --- |
| `01-opening` | The opening view at 15:00: green fields at the edges, a cloud's shadow on the field at the top left |
| `02-site` | The whole site: the land round it, cloud shadows on the fields |
| `03-broken-cloud` | Overcast: bright spells and duller patches over the roof and yard |
| `04-golden-hour` | 18:30: warm sunlit walls and roofs, blue-grey shade |
| `05-blue-hour` | 20:06, after sunset |
| `06-night-rain`, `11-night-rain-close` | 22:30 in rain: halos round the floodlights and yard lamps, shafts of light down to their pools |
| `07-night-fog` | 22:30 in fog: wider, softer halos |
| `08-fog` | Fog by day |
| `10-picture-shadows` | The screenshot tool before and after its fix (the same build: only how the picture is taken differs) |

## Frame rate
The player's own bench (`-wareflowBench`: the hub from a fixed seed, 1920×1080 window, the camera going round four
views, 10 s a preset), the first pass's player (`63fb998` rendering) against this round's, in a slot agreed with the
other threads. The bench's 22:00 is in rain, so the halos and the clouds both run there. Frames a second; 0 errors
logged in every run.

| GPU and hour | Ultra | High (default) | Balanced | Low |
| --- | --- | --- | --- | --- |
| Intel, 15:00 (three runs each, alternating) | 57.3 → 55.4 (−3 %) | 82.3 → 79.0 (−4 %) | 106.5 → 102.2 (−4 %) | 182.7 → 177.4 (−3 %) |
| Intel, 22:00 in rain (one run each) | 44.9 → 48.2 | 69.7 → 73.2 | 92.2 → 94.2 | 174.9 → 174.2 |
| RTX 5070 Ti, 15:00 | 685 → 722 | 951 → 1048 | 1084 → 841 | 1036 → 926 |
| RTX 5070 Ti, 22:00 in rain | 555 → 545 | 630 → 610 | 736 → 690 | 874 → 878 |

On the Intel GPU this round costs about half a millisecond a frame by day (3 to 4 %); at night in rain it measured
no slower (the single runs there differ by less than their noise). The first interleaved day run had shown −12 % on
High, but it always ran this round's player second, on a warmer chip; run in alternating order three times, the cost
is the 3 to 4 % above. A trim that works out the golden hour's split and the fog's sun side only where they show did
not move it, and Low (which draws no clouds) pays almost as much as High, so it is most likely the larger shader
itself rather than any one effect. Every preset on the Intel GPU stays
over 55 fps by day, and High, Balanced and Low over 70 fps at night in rain. The RTX card's frames take about 1 ms, where
its numbers swing by a fifth from run to run; every preset stays over 540 fps.

## Tests
Run on `a5f6149` (this round changes no simulation code: rendering and the screenshot tool only; the shader trim after
it, `507b7d7`, compiles with 0 shader messages and draws the same pictures):
- **Simulation suite** (`unity/Sim/test.ps1`): **1116 passed, 0 failed**, 25 skipped (the fixture recorders), of 1141.
- **`wareflow-sim acceptance`**: 19/19.
- **`wareflow-sim peaks`** against `tests/fixtures/peaks/baseline-hub.json`: gates pass.
- The game code compiles with 0 errors and VertexLit with 0 shader messages; the Windows player builds (177 MB, as
  before: the clouds' texture is made in code).

## Still open
1. **A filmic tone curve** (from the first pass): still left out; the split golden-hour grade gave most of the
   photographic feel without moving the palette's colours.
2. **More photo-scanned sets** (galvanised steel, cardboard; from the first pass): these need a download (CC0, about
   10-20 MB), so they wait for Andrew's word.
3. **Clouds in reflections**: the sky that wet ground and glass reflect is still clear; at the game's steep camera the
   reflections show little of the sky overhead, so it was left out.
