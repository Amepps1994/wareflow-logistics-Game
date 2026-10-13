# Graphics realism pass (October 2026)

Stage 3 of the local-first work: what was done to make the world look more real without touching gameplay,
UI clarity, the build or performance, and the roadmap for what comes after. Built on Three.js r186
(stage 2). The game's camera, HUD (plain HTML over the canvas) and simulation are untouched.

## A. Summary, ranked by value

1. **Physically based materials with an environment map** (done). Every lit surface was a
   `MeshLambertMaterial` with baked vertex colours; on a GPU it is now a `MeshStandardMaterial` with a
   roughness and metalness per kind of surface, and a neutral environment map so paint, metal and sealed
   floors catch the sky. This is what makes trucks, forklifts, racks and the warehouse floor read as
   materials rather than flat colour. PCs that draw WebGL in software keep the cheaper Lambert shading.
2. **Softer, sharper shadows by quality tier** (done). The PCF filter radius now scales with the setting,
   and a new Ultra tier draws a 4096² shadow map at up to 3× pixel ratio.
3. **Lighting kept, reflections follow the day** (done). The day/night rig (sun, hemisphere sky light,
   fog, lamps and lit interior) was already good; reflections dim with the sky after dark so night keeps
   its blue-hour look.
4. **Ambient occlusion and anti-aliasing passes** (next). Baked contact shadows already ground every
   object; a real screen-space AO (GTAO) and SMAA through an `EffectComposer` is the next visible step.
5. **Surface detail** (next): roughness variation and grime decals on the floor and apron, bevels on the
   biggest props, a touch of dirt low on the cladding.

## B. Visual direction

A clean, well-run distribution centre on a bright day: sealed concrete with a soft sheen, painted blue
cladding, matt cartons and wood, glossy truck paint, long soft shadows in the evening, warm lamps and a
lit interior at night. Readable first (it is a management game), real second: no film grain, bloom or
vignette that would fight the HUD.

## C. What the renderer actually is (verified in code)

`src/game/render/WorldRenderer.ts`: one `WebGLRenderer` (MSAA on, sRGB output, Neutral tone mapping,
exposure 1.0), an orthographic isometric camera (`CameraRig.ts`), a `DirectionalLight` sun with a
2048² PCF shadow map that follows the view, a `HemisphereLight`, linear fog, and the per-hour `daylight.ts`
keyframes. Geometry is procedural (`geo.ts` `GeoBuilder`: merged boxes with vertex colours and a baked
bottom-darkening), drawn with a few shared materials from `nightLights.ts` (`litMaterial`, which patches
in the warehouse's interior light). Contact shadows are baked meshes (`contactShadows.ts`). Quality
presets live in `graphics.ts`; the setting is in `saveSystem.ts` and `SettingsMenu.tsx`.

## D. Roadmap

| Phase | Goal | Impact | Difficulty | Cost | Risk |
| --- | --- | --- | --- | --- | --- |
| 1 (done) | PBR materials, environment map, shadow radius per tier, Ultra tier | High: materials and reflections | Low | GPU: a few % (one env lookup and GGX per pixel; software renderers excluded) | Low: no gameplay or UI change, old saves unaffected |
| 2 | GTAO + SMAA post pass on Ultra/High; floor/apron roughness variation and decals | Medium–high: grounding and crisp edges | Medium | Noticeable on integrated GPUs (keep it off Balanced/Low) | Medium: an EffectComposer changes how the frame is drawn; HUD unaffected (HTML) |
| 3 | Prop detail (bevels, bolts, rack feet), normal-mapped cladding ribs, subtle bloom on lamps at night | Medium | Medium–high (procedural geometry work) | Low–medium | Low |

## E–G. What changed, file by file

| File | Change |
| --- | --- |
| `src/game/render/nightLights.ts` | Material tiers (`setMaterialTier`, `'pbr'` on a GPU, `'flat'` in software). `litMaterial(params, surface)` returns `MeshStandardMaterial` with roughness/metalness or `MeshLambertMaterial`; the interior-light shader patch is shared (both shaders carry the same hook lines, checked by test). |
| `src/game/render/geo.ts` | Shared materials: `vertexColorMaterial()` (painted steel, cladding, racks, cartons, wood: roughness 0.82), new `vehicleMaterial()` (bodywork: 0.42, metalness 0.12), `groundMaterial()` (sealed concrete and asphalt: 0.7). |
| `src/game/render/layers/vehicles.ts` | Trucks, trailers, forklifts and the tractor use the vehicle material; carrier decals roughness 0.5. |
| `src/game/render/layers/warehouse.ts` | Roll-up doors roughness 0.55 / metalness 0.1; disposal handles both material classes. |
| `src/game/render/WorldRenderer.ts` | The renderer and the material tier are decided before any layer makes a material; a `RoomEnvironment` PMREM is generated once on the GPU tier and set as `scene.environment`, with `environmentIntensity` 0.5 by day fading to 0.12 at night and 0 on Low (no lookup at all); shadow radius per preset. |
| `src/game/render/graphics.ts` | Presets gain `shadowRadius` and `environment`; new `ultra` (pixel ratio ≤ 3, 4096² shadows, radius 5, anisotropy 16). |
| `src/game/save/saveSystem.ts`, `SettingsMenu.tsx` | `'ultra'` in the Graphics setting (old saves keep their value). |
| `tests/materials.test.ts`, `tests/graphics.test.ts` | Tier behaviour, surfaces, the shader patch against both shaders, preset ordering. |

Renderer settings kept: Neutral tone mapping (ACES was tried in thought and rejected: it shifts the
brand blues and darkens the HUD-adjacent whites), sRGB output, MSAA, fog.

A note from r186: `PCFSoftShadowMap` is removed in this release (the renderer logs a warning and falls back
to PCF), so softness comes from `shadow.radius`, which PCF honours (`shadowmap_pars_fragment`).

## H. Risks and how they were checked

- Visual regression: before/after screenshots in the in-app browser at the default view, zoomed to the
  docks, by day and at 22:00 (`__wf.renderer.debugHour`). The look is the same scene, with sheen on
  vehicles and floors and the sky in the paint; nothing washed out, labels and HUD unchanged.
- Readability: HUD and world labels are HTML; the canvas changes cannot touch them.
- FPS: draw calls (122) and triangles (147k) are unchanged; the pane throttles animation frames so an FPS
  number could not be read there. Settings → Show FPS on Andrew's PC is the real check; the Low setting
  (Lambert-equivalent cost: no environment lookup) is the fallback.
- Shadow artefacts: bias/normalBias unchanged; radius 2–5 texels.
- Colour space: textures stay sRGB, the environment is generated linear by PMREM.
- Save games: the only new setting value is `'ultra'`; everything else is runtime.
- Electron packaging: `vite build` and the desktop smoke test (WebGL, fonts, audio, bridge, no console
  errors) pass; nothing new to package.

## I. Testing plan

1. `npm.cmd run check` (typecheck, lint, 222 unit tests incl. materials, acceptance).
2. `npx.cmd vite build` and `npm.cmd run desktop:smoke`.
3. On the PC: Settings → Graphics Ultra / High / Balanced / Low with Show FPS on, in a busy yard, by day
   and at night; a laptop with integrated graphics on Balanced.
4. Load an old save (stage 1 or earlier): it opens on High as before.
5. Packaged build: `npm.cmd run desktop:win`, then run the portable exe (done in stage 2; redo before a
   release).

## J. Best first implementation pass

This is what was implemented: PBR materials with per-surface roughness, a neutral environment map that
dims at night, shadow radius per tier, an Ultra tier, and the software-renderer fallback. One commit,
no gameplay or UI change.

### Minimum realism upgrade set
- PBR materials with sensible roughness per surface (done)
- An environment map for specular (done)
- Shadow filter radius per tier (done)

### Premium realism upgrade set
- GTAO + SMAA post pass on Ultra/High
- Roughness variation and decals on floors; normal-mapped cladding
- Bevelled props and bloom on lamps at night

### Steam release visual-readiness checklist
- Four quality tiers tested on a discrete GPU, an integrated GPU and a software renderer
- No console errors or shader warnings in the packaged build
- Day and night screenshots for the store page at Ultra
- Old saves open with their graphics setting intact
