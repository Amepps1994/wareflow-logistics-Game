# Graphics round 5: things stand on the ground, lamps light what they fall on, rain as it is (10 November 2026)

Andrew asked, after 2.5.0, to make the game as real as possible by all means, across four threads, then merge them in
order and publish. This is the graphics, lighting and rendering lane. Branch `claude/project-thread-m9jy1v`, off main
`6a746dc` (2.5.0). Unity 6000.6.8f1, URP 17.6, as before.

## What the research found

The camera always looks down at 50°, so the sky never shows: what reads as real or not is the ground, the hall's floor
and what stands on them. Going through 2.5.0's own pictures (the same steps as rounds 3 and 4, plus close views of a
forklift, a lorry and the docks) next to photographs of real sheds and yards, five things gave the game away:

| What looked unreal in 2.5.0 | Why | Done? |
| --- | --- | --- |
| Forklifts, lorries, people and pallets float, worst in the hall, on overcast days and at night | Their shade was a grey see-through decal on the ground (the three.js original's): it barely showed under a forklift on the bright floor, greyed sunlit ground beside a lorry as much as its shadow, and people had none | yes: the site's light and shade field |
| Rain rings dot every wet surface like bubbles | Drops ring on standing water; on wet concrete and asphalt they splash, and from a drone's height single rings are too small to see | yes |
| A shower's water dries evenly, all at once | Real yards dry in patches: high spots and worn tracks first, the dips last | yes (finer shading) |
| Rooflights dark at night, though the hall's lamps burn all night | Their glow was a faint sheen (0.05) | yes |
| Without real lamp lights (High on integrated graphics, Balanced, Low) a yard lamp's pool is an added glow, milky on dark wet asphalt, and nothing standing in it is lit; the hall's lamp pools need the finer shading | The pools were additive decals | yes: through the same field |

Also looked at and not taken further: the hall's floor reflecting the racks on High with a dedicated card (tried, see
below), sun glints blooming by day (with the sun kept at three-quarters behind the camera there are very few), and the
new Unity features (GTAO and Surface Cache GI are still hidden previews in 6.6).

## What changed

### The site's light and shade field (the biggest change)
One map over the site, seen from straight above (768 texels, about 18 cm each), that the world's shader reads once a
pixel. Its first channel holds how much of the light from above (the sky's, the hall's lamps', the yard's lamps') the
things standing over the ground there hide:

- every lorry, trailer, van, yard tractor, forklift, staff car and car on the road stands in a soft dark pool of its
  own, darkest under it and fading out over 0.8 to 1.1 m beyond it;
- every person (staff, drivers, the townsfolk walking past) has a soft shade at their feet;
- pallets on the floor and the yard sit on theirs (one on a rack's deck or in a trailer keeps its old decal);
- the foot of the hall's walls, the floor round and under the racks, the yard by walls and containers (the contact
  shadows the world is built with) shade the light from above the same way.

It is lighting, not a decal: it takes the sky's light, the lamps' light and the reflections, but never the sun where
there is a shadow map, so the ground beside a lorry in full sun stays sunlit and the ground under it goes dark, as in
life. It reaches 60 cm up from the ground or the hall's floor (a lorry's wheels and underside are in it), more on what
faces up than on sides. On Low, which has no shadow map, it also takes the sun, as the old decals did. Under the yard's
real lamps at night (Ultra, High) it stands in for the shadow each vehicle casts straight down.

The things that move are drawn into it whenever they have moved, at most 40 times a second (one instanced draw); the
rest is made once when the site is built.

The field carries three more things:
- **the yard's lamplight where the lamps are not real lights** (High on integrated graphics, Balanced, Low): the light
  each lamp would throw on the ground, worked out as the real spot lights on Ultra and High give it (the inverse
  square, the cosine, the cone), so a pool lights what it falls on: a lot on pale concrete, a little on dark asphalt,
  and a lorry or a person standing in it too;
- **the hall's lamp light and daylight** (round 4's light field), now on every preset: integrated graphics draw the
  hall's pools of lamp light too, where before they lit it evenly;
- the old decals it replaces are no longer drawn (vehicle and floor-pallet shades, the ground's contact shadows, the
  lamp pools), so the GPU blends less over the floor and yard than before.

The hall at night is now lit by its LEDs alone, as by day without the daylight: 2.5.0 laid warm pool decals over it
after dark, as if its lamps were sodium ones. On Ultra the hall's real high-bay lights also take the LEDs' neutral white.

### Rain
- The rain's rings show in full only on standing water (the puddles) and a fifth as much on wet ground and roofs,
  10-14 cm across as drops' rings are, and only close in, where a pixel can hold one. From the usual heights the wet
  yard now reads as wet, with its sheen and reflections, not as a field of bubbles.
- After a shower the yard dries in patches: the high spots first, the dips and their puddles last (the finer shading).

### Rooflights at night
The company's rooflights glow as lit strips across the dark roof after dark (0.05 to 0.2 of the night's glow), as a lit
shed's do from above, well under the bloom.

### Tried and left out
High reflecting at all times on a dedicated card (as Ultra does), for the hall's sealed floor: on the dry floor the
pictures could not tell it apart, so High still reflects only in the wet.

## Pictures

Labelled pairs, 2.5.0 on the left and this pass on the right, the same steps (`HudShot`, the classic building, the HUD
left out). 01-09 are High as the editor draws it on the RTX card (with the finer shading); 10-12 are the lean shading
integrated graphics draw (`-wareflowFine 0`), 11-12 on Balanced, whose lamps are not real lights, as on integrated
graphics.

| Picture | What it shows |
| --- | --- |
| `01-forklift-overcast` | A forklift, a person and a pallet in the hall on an overcast afternoon: each now stands in its own soft shade |
| `02-lorry-overcast` | A lorry at the docks under cloud: dark under it, a soft pool round it; the driver at the DRIVERS mark has a shade at their feet |
| `03-forklift-clear` | The same forklift at 15:00 in clear weather |
| `04-hall-clear` | The hall at 15:00: much as 2.5.0, with everything on the floor grounded |
| `05-yard-rain` | The yard in rain: the dots of rings all over the wet concrete are gone; the wet sheen and the reflections stay |
| `06-yard-drying` | After a shower (this pass only): the yard drying in patches, half dried and nearly dry |
| `07-docks-night-rain` | 22:00 in rain at the docks: no more rings like bubbles in the floodlights; the lorries sit in the dark under them |
| `08-hall-night-rain` | The hall at 22:00: lit by its LED high-bays alone, neutral and even as by day, without 2.5.0's warm pool decals |
| `09-site-night` | The site at 22:00: the rooflights glow as lit strips across the dark roof |
| `10-integrated-hall` | The hall at 15:00 as integrated graphics draw it: the lamp pools and the shades now show there too |
| `11-balanced-docks-night-rain` | Balanced at 22:00 in rain: 2.5.0's floodlight pools were glows drawn over the lorry; now the light falls on the lorry's roof and the wet yard, and the lorries stand in their shade |
| `12-balanced-site-night` | Balanced at 22:00: the yard lamps light the ground rather than adding a glow |

## Frame rate

The player's own bench (`-wareflowBench`: the hub, 1920×1080 full screen, 10 s a preset), frames a second, the 2.5.0
release player against this pass, interleaved (2.5.0, this, this, 2.5.0), 21:29-21:45Z. The PC was busy with another
thread's test run throughout (CPU about 87 %), so only differences within a batch mean much:

| Intel GPU | 2.5.0 | This pass |
| --- | --- | --- |
| 15:00 Ultra | 46.4 | 45.4 (-1.9 %) |
| 15:00 High | 85.6 | 85.3 (-0.3 %) |
| 15:00 Balanced | 102.4 | 101.8 (-0.5 %) |
| 15:00 Low | 144.0 | 143.9 (-0.1 %) |
| 22:00 rain Ultra | 40.6 | 41.0 (+1.1 %) |
| 22:00 rain High | 79.1 | 81.8 (+3.4 %) |
| 22:00 rain Balanced | 96.9 | 96.4 (-0.6 %) |
| 22:00 rain Low | 143.8 | 140.2 (-2.5 %) |

A second batch (21:46-21:53Z, Ultra and Low only, with the field switched off as well) put Ultra at 15:00 level with
2.5.0 (42.0/41.3 against 42.1/41.2, field off 41.3/40.9) and Low within its noise at both hours (one 2.5.0 run at
22:00 fell to 44 fps, another of this pass to 119), so the -1.9 % and -2.5 % above are within what the busy machine
moves. High at night in rain gains: the field lights the yard where 2.5.0 blended large decals over it. The draw calls
fell by 25-35 a frame (the decals the field replaces). RTX runs (340-500 fps) were too noisy to read. Worth a quiet
bench before release. Frame-time bench: NOT RUN (deferred).

Checks on the final build (1cf0972): player 183 MB, smoke clean (0 errors), save check 5/5 (the hub too), Steam
self-test 111/111; shaders 0 messages. The simulation is untouched, so its suite was not run here.

## Merge notes
- `VertexLit.shader`: `WfLit` gained a `half shade` parameter (after `skyOcc`); the lit pass reads `_WfFieldTex` once
  in `frag` (after the sky occlusion, before the hall block) and the hall block takes its field from it (`fld.ba`), on
  every variant; `_WfHallTex` is gone; additional lights are multiplied by `shade`; `WfSurfaceOut` gained `pool`;
  `WfRipples` scales 2.0 / 2.9 and tilt 0.013; the ripple strength takes `lerp(0.2, 1, s.pool)` and a 3 cm pixel limit;
  the patchy drying sits inside `#if defined(_WF_FINE)` in the puddle block. The define line
  `ENABLE_UPSCALER_FRAMEWORK;URP_SCREEN_SPACE_REFLECTION`, the MotionVectors pass and BuildTools are untouched.
- New `WorldSiteField.cs`, `Shaders/SiteField.shader`, `Resources/WareFlowSiteField.mat` (SceneTools.EnsureMaterials
  makes it). Hooks: `WorldView.Rebuild` (BeginSiteField after SetIndoorBuilding, SiteFieldDirty at the end),
  `WorldView.Update` (UpdateSiteField last), `WorldWear.OnDestroy` (ReleaseSiteField).
- `WorldHallLight.cs` keeps its light field as arrays (no `_WfHallTex` texture); `WorldNight.LightPools` sends the
  pools the field covers to it and skips their decals; `LampLights` takes `indoor`; `WorldVehicleDetail.GroundShade`
  leaves its decal undrawn with the field on; `WorldBuilding.SKYLIGHT_GLOW` 0.2.
- A thread that adds a vehicle or a person needs nothing more if it uses `GroundShade` or `PersonView`; anything else
  that stands on the ground and moves can be added in `GatherFieldBlobs`.
- `-wareflowField 0` switches the field off (the decals come back); `-wareflowFieldDump file.png` writes it out once.
  HudShot gained `wet:x` (the ground drawn that wet under the debug weather: a yard half dried).
