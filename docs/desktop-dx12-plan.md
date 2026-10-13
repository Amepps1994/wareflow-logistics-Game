# Desktop only, on DirectX 12: findings and staged plan (October 2026)

WareFlow becomes a desktop game only (Windows now, Mac later, no browser version) and moves its 3D view
onto DirectX 12. This is the findings-and-plan step: what the game draws with today, what DirectX 12 would
change, measured on a real PC, and the stages to get there. Nothing here changes the game yet.

## The direction

Keep the Electron, React and Three.js game and reach DirectX 12 through **WebGPU**. Electron's Chromium
runs WebGPU on Dawn, which talks to **Direct3D 12 on Windows and Metal on macOS**, so one codebase covers
"PC now, Mac later". Three.js r186 (already in the project) has a WebGPU renderer that draws the same
scene, materials, lights and shadows. The current WebGL renderer stays as the fallback for PCs where
DirectX 12 can't be used.

Not in scope unless asked for: a native DirectX 12 rewrite in C++ or a move to another engine (Unity,
Unreal, Godot). Either is a new game client, Windows-only in the C++ case, and months of work before it
matches what the game already does.

## What the game draws with today

- `src/game/render/WorldRenderer.ts` makes one `THREE.WebGLRenderer` (MSAA, sRGB output, Neutral tone
  mapping, PCF shadows, fog, a sky environment map on the PBR tier).
- In Electron on Windows, Chromium's ANGLE turns WebGL into **Direct3D 11** calls
  (`ANGLE (NVIDIA, NVIDIA GeForce RTX 5070 Ti ... Direct3D11 vs_5_0 ps_5_0, D3D11)`). So the game is
  already a DirectX game; the step is 11 to 12.
- Where no GPU can be used (missing driver, blocklisted driver, a virtual machine) it draws in software
  (SwiftShader, enabled by `desktop/main.mjs`) with cheaper flat shading and a plain ground.
- One custom shader: `indoorPatch` in `src/game/render/nightLights.ts` (GLSL patched in with
  `onBeforeCompile`) lights the warehouse interior at night. Everything else is stock Three.js materials,
  sprites, instanced meshes and canvas textures, which the WebGPU renderer converts by itself.

## Feasibility on Andrew's PC

Electron 44.7.0 (Chromium 152), Windows 11, Intel Core Ultra 7 270K Plus, NVIDIA GeForce RTX 5070 Ti
(driver 32.0.16.1742, D3D 12.2) driving a 3840×2160 60 Hz display at 150 % scaling, and the CPU's Intel
Xe-LPG graphics (driver 32.0.101.5869).

- `chrome://gpu` in Electron: **WebGPU: Hardware accelerated**, Dawn adapters
  `D3D12 backend - NVIDIA GeForce RTX 5070 Ti` and `D3D12 backend - Intel(R) Graphics`.
- From the game's own `wareflow://` origin (a secure context, which WebGPU needs) `navigator.gpu` gives a
  core (not compatibility) adapter, so Direct3D 12 rather than Dawn's D3D11 compatibility path.
- With no GPU (`--disable-gpu`) there is no WebGPU adapter at all, so the fallback matters.
- A first test render with `WebGPURenderer` (a throwaway spike, not committed) looks the same as today:
  PBR materials, sky reflections, shadows, fog, sprites and labels all came across. The night interior
  light did not (the GLSL patch has to be rewritten in TSL, Three's shader language, which compiles to
  WGSL for Direct3D 12 and Metal).

## Measurements

`scripts/desktop-bench.mjs` (new) loads a busy saved game (day 2, five docks, four forklifts, the yard
tractor, 179 pallets) in the desktop app at the size of a maximized window (canvas 3819×1993 on High and
Ultra), plays it for 8 s, then counts frames for 10 s with vsync off so a fast GPU shows its headroom.

| GPU | Graphics | Today: WebGL on D3D11 | Test: WebGPU on D3D12 |
| --- | --- | ---: | ---: |
| RTX 5070 Ti | Ultra | 990 fps | 681 fps |
| | High | 1010 fps | 724 fps |
| | Balanced | 992 fps | 756 fps |
| | Low | 1146 fps | 919 fps |
| Intel Xe-LPG | Ultra | 64 fps | 50 fps |
| | High | 68 fps | 51 fps (54 with an 8-bit output buffer) |
| | Balanced | 90 fps | 71 fps |
| | Low | 239 fps | 204 fps |
| No GPU (software) | Balanced | 6.2 fps | 2.5 fps (Three's WebGL2 fallback) |
| | Low | 15.8 fps | 5.9 fps |

What the numbers say:

1. **DirectX 12 does not make today's scene faster by itself.** On the RTX the frame is limited by the CPU
   side of the renderer (0.8 ms a frame today, 1.1 ms with WebGPU); either way it is far past any display's
   refresh rate. On the Intel GPU the WebGPU path is 20–25 % slower, mostly because it always draws into an
   off-screen buffer and tone-maps in an extra full-screen pass, and its generated shaders are heavier.
2. That extra pass is also where the new effects plug in (ambient occlusion, better anti-aliasing, bloom),
   so on DirectX 12 they cost little more than the pass already does.
3. **Three's own WebGL2 fallback is 2.5× slower in software than the current renderer**, so the fallback
   should stay the current `WebGLRenderer`, not Three's built-in one.

## What DirectX 12 (WebGPU) brings to WareFlow

- **Compute shaders**: effects simulated on the GPU, such as exhaust and dust particles, rain and snow,
  sparks, and a live traffic heat map of where forklifts and trucks spend their time.
- **The modern Three.js post-processing stack** (TSL nodes): GTAO ambient occlusion, SMAA/TRAA
  anti-aliasing, bloom on lamps at night, reflections on the sealed floor. In r186 these are built for
  the WebGPU renderer.
- **Storage buffers and GPU timing**: many more animated people and vehicles on screen, larger sites, and
  real GPU frame times (timestamp queries) in the Show FPS overlay.
- **Metal on Mac** from the same code.
- What it does not change: the simulation (trucks, forklifts, orders, money) runs on the CPU in
  TypeScript and plays the same. The gameplay gain is showing more at once and new visual information
  (heat maps, weather), not different rules.

## Risks

- Speed on integrated graphics (measured above); handled by optimising before DirectX 12 becomes the
  default, and by the fallback.
- Two renderers to keep working: the scene and materials are shared; only the night interior light exists
  twice (GLSL and TSL), and new effects are DirectX 12 only (the fallback keeps today's look).
- Driver problems on players' PCs: Auto picks DirectX 12 only on a core WebGPU adapter, falls back to
  DirectX 11 on any failure (adapter, device lost), and a Settings switch lets a player force DirectX 11.
- Shader compile hitches the first time a material is drawn (WebGPU compiles pipelines lazily): warmed up
  with `compileAsync` behind the title screen.
- Saves: unaffected. The renderer choice is a per-computer setting like Graphics. The desktop app keeps the
  `wareflow://game` origin and the `%APPDATA%\WareFlow` folder, so saves carry over between versions, and
  a future Steam build can keep the same folder.

## Stages

Each stage is one local commit on this branch with typecheck, lint, unit tests, the acceptance scenario,
the build and the desktop smoke test passing, benchmark numbers on both GPUs and screenshots, and a note
of what to look at on the PC. Nothing is pushed until Andrew says so.

| Stage | What changes | What to look at |
| --- | --- | --- |
| 0 (this) | Benchmark tools (`scripts/desktop-bench.mjs`, `scripts/bench-save.ts`) and this plan | Nothing in the game |
| 1. Desktop only | `npm run dev` opens the game in its own window (with hot reload) instead of a browser tab; browser preview, the web build artifact in CI and browser wording go; Mac build prepared (dmg for Apple Silicon and Intel, icon, macOS menu) but not signed or built yet | `npm.cmd run dev` opens a WareFlow window; game plays as before |
| 2. DirectX 12 renderer | `WebGPURenderer` on Direct3D 12 when the GPU supports it, today's renderer as the fallback; night interior light in TSL; Settings → Display gains a Graphics API choice (Auto, DirectX 12, DirectX 11); Show FPS says which is in use; shaders warmed up behind the title screen; optimised until the Intel GPU is within about 5 % of today on High (Auto stays on DirectX 11 until then) | FPS on High and Ultra on both APIs, day and night, the cutaway at night |
| 3. Post-processing | Ambient occlusion (GTAO) and better anti-aliasing on High and Ultra, bloom on lamps at night on Ultra, DirectX 12 only | Corners and racks look grounded, edges crisp, lamps glow; FPS per tier |
| 4. Compute effects | GPU particles (exhaust, dust, weather), a traffic heat-map overlay, room for more vehicles and people | The new effects and overlay; FPS in a busy yard |

Signing and notarising a Mac build needs an Apple Developer account (a paid service), so the Mac build
waits for Andrew's decision on that; everything else needs no new service, account or telemetry.

## Progress

### Stage 1: desktop only (done)

- `npm run dev` runs `scripts/dev.mjs`: Vite's dev server plus the desktop app pointed at it
  (`WAREFLOW_DEV_SERVER`), with hot reload; closing the window stops both. Arguments after `--` go to
  Electron (`--disable-gpu`, `--use-adapter-luid=...`). Checked: the bridge, the Quit button and WebGPU
  work in the dev window, and a CSS edit hot-updates.
- Run from source, the app keeps its data in `%APPDATA%\WareFlow Dev`, so dev builds never touch the
  installed game's saves in `%APPDATA%\WareFlow`. Saves move between them with Export and Import save.
- `IN_DESKTOP_APP` now means "the desktop bridge is there", which holds in the dev window too.
- Gone: `npm run preview`, the browser preview launch config, the `wareflow-dist` web artifact in CI,
  the hosted-page live-update hook in `src/main.tsx`, `theme-color`, browser wording in the README.
  Vite builds for Electron's Chromium (`chrome140`) instead of generic ES2020.
- Mac prepared: `npm run desktop:mac` (dmg for arm64 and x64, run on a Mac), the Mac menu bar, Cmd for
  the interface-size keys, self-updates off on a Mac until it is signed. Not built (needs a Mac).
- Left for after the polish thread's UI changes land, to avoid conflicts: the title screen's "in this
  browser" note (only shown without the desktop bridge), touch and narrow-screen CSS (touch stays: Windows
  touch laptops use it), the F11 hint on a Mac, and turning the GitHub updater off in a future Steam build.

### Stage 2: DirectX 12 renderer (done)

- `src/game/render/backend.ts` picks the renderer before the world is built: `WebGPURenderer` on a core
  WebGPU adapter (Direct3D 12 on Windows, Metal on a Mac), else the `WebGLRenderer` (Direct3D 11, or
  software). Any failure on the way (no adapter, a fallback adapter, `requestDevice` or `init` throwing)
  lands on WebGL. `src/game/render/webgpu.ts` holds the WebGPU-only code and is loaded only when used
  (a separate 690 KB chunk), so the WebGL path costs nothing extra.
- The interior light at night exists twice: the GLSL patch for WebGL and a TSL `emissiveNode` for WebGPU
  (`addIndoorLightNode`), both driven by the same `Color` that `setNight()` writes every frame.
- WebGPU draws straight to the screen: tone mapping and sRGB are done in each material's shader (a
  `getOutput` context) rather than in WebGPURenderer's default extra pass through a half-float buffer,
  which cost Intel Xe graphics 7–15 % at 4K. The sky is the clear colour, tone-mapped on the CPU with the
  same Khronos Neutral curve (`neutralToneMap`). Stage 3's post-processing brings the buffer back on purpose.
- `WorldRenderer.create()` is async (`GameViewport` awaits it); shaders are compiled with `compileAsync`
  behind the title screen so the first frames don't hitch; a lost WebGPU device (a driver reset) rebuilds
  the view and tells the player.
- Settings → Display → **Graphics API**: Auto (WebGPU where it can), DirectX 12, DirectX 11 (WebGPU and
  WebGL on a Mac); a per-computer setting (`renderer` in `UiSettings`), applied at the next start. Show FPS
  says which API is drawing. The slow-game toast suggests DirectX 11 on integrated graphics.
- Run from source or in a self-check, `WAREFLOW_RENDERER=webgpu|webgl` forces one. The desktop smoke test
  now launches four times: twice on Auto, then once per API; it also passes with `--disable-gpu`, where
  all four draw with WebGL in software.
- Benchmark (`npm run desktop:bench -- high --renderer=webgpu`, also `--size=1920x1080`,
  `--minutes=940` for a night scene, `--settings='{"cutaway":"on"}'`):

| GPU, resolution | Graphics | DirectX 11 (WebGL) | DirectX 12 (WebGPU) |
| --- | --- | ---: | ---: |
| RTX 5070 Ti, 3819×1993 | High | 1023 fps | 738 fps |
| | Low | 1195 fps | 968 fps |
| Intel Xe-LPG, 3819×1993 | High | 68 fps | 55 fps |
| | Low | 237 fps | 229 fps |
| Intel Xe-LPG, 1920×1080 | Ultra | 146 fps | 137 fps |
| | High | 165 fps | 153 fps |
| | Balanced | 172 fps | 159 fps |
| | Low | 271 fps | 305 fps |

  Where the remaining gap comes from, measured by switching things off in the dev window on the Intel
  GPU at 4K on High: shadows cost 10 fps on both APIs; the environment map costs 18 fps on WebGPU and 27 on
  WebGL (reflections are cheaper on D3D12); MSAA costs 8 fps on WebGPU and 12 on WebGL; what is left is the
  per-draw cost, which is higher in Dawn's D3D12 path for this many small draws. At 1080p, where an
  integrated-graphics laptop actually plays, the two are within 7 % and both far above 60 fps, so Auto
  picks WebGPU; the Low tier is faster on WebGPU.

### Stage 3: post-processing on DirectX 12 (done)

- `src/game/render/postprocess.ts` builds a `RenderPipeline` from Three's TSL display nodes: one scene
  pass (no MSAA, so its depth is readable) with the view-space normals and the emissive light as extra
  targets (MRT), then GTAO from that depth and those normals, denoised, multiplied into the colour; bloom
  of the emissive target added on top; tone mapping and sRGB (`renderOutput`); SMAA last, on what the
  screen will show. `pipeline.outputColorTransform = false` so the order is ours.
- The renderer swaps between its two output modes (`setOutputMode` in `webgpu.ts`): straight to the screen
  with per-material tone mapping and MSAA, or linear into the pass's buffer with tone mapping at the end.
  The sky follows: the clear colour in one, `scene.background` in the other. The renderer's context is part
  of the shader cache key, so a switch rebuilds the shaders rather than drawing stale ones.
- Tuning from the dev window on the RTX (`npm run dev -- --remote-debugging-port=9333`, driving the page
  over CDP): GTAO at half resolution without denoising speckles under the trucks; denoised it is clean, and
  half resolution denoised is indistinguishable from full at a glance. Radius 1.4 m (a pallet's height)
  darkens corners without greying the yard. Bloom reads the emissive target with a 0.7 threshold, so lamp
  heads and lit windows (1.1) glow and the lit interior (≤ 0.6) does not; by day nothing is emissive enough.
- Tiers: **Ultra** = GTAO (16 samples, half resolution, denoised) + bloom + SMAA; High, Balanced and Low
  stay on the plain MSAA path, as does DirectX 11 at every setting. High with GTAO + SMAA was tried and ran
  at 73 fps on the Intel GPU at 1080p against 153 plain, too big a cut for the default setting on an
  integrated-graphics laptop. Ultra is the strong-GPU tier already (4096² shadows, up to 3× pixel ratio).
- Benchmark, WebGPU, busy save, vsync off:

| GPU, resolution | Ultra plain (stage 2) | Ultra with the pass |
| --- | ---: | ---: |
| RTX 5070 Ti, 3819×1993 | 681 fps | 297 fps (188 with full-resolution GTAO) |
| Intel Xe-LPG, 1920×1080 | 137 fps | 61 fps (43 with full-resolution GTAO) |

- What to look at on the PC, on DirectX 12 and Ultra: the soft shading under trucks and along the dock
  shelters and the building's base, racks and pallets inside the cutaway, smooth edges on the rack bars and
  lane lines, and after dark the glow on lamp heads and the lit office windows. Then High for the plain
  look at full speed; the two should differ only in those things.

### Stage 4: GPU particles and a traffic heat map (done)

- `src/game/render/particles.ts` (WebGPU only, High and Ultra): exhaust from the trucks' stacks and the
  tractor, and dust off the trucks' rear wheels while they roll forwards, as 1,920 sprites whose positions,
  velocities and ages live in GPU storage buffers. A compute kernel (TSL `Fn` + `compute`) ages and moves
  every particle each frame and respawns the dead ones at their emitter; the sprites read the same buffers
  through `toAttribute()`, so nothing comes back to the CPU. Each emitting vehicle keeps a slot (40
  particles) while it is on site (`VehicleLayer.emitters`), with its position, direction of travel and
  whether it is moving; an inactive slot lets its puffs drift off and fade, and births are staggered so a
  slot that starts moving does not puff all at once. Forklifts are electric and emit nothing.
- `src/game/render/heatmap.ts` (both APIs; Settings → View → Traffic heat map): one cell per metre over the
  site, on the CPU (eleven thousand cells, a few dozen splats and one decay a frame are nothing, so no
  compute pass is warranted and DirectX 11 gets it too). Each frame the distance each moving truck, forklift
  and tractor drove goes into its cell (so a pass through a cell counts about one, whatever the speed, and
  a truck waiting at a dock counts nothing); heat halves every 30 game minutes. A colour ramp (clear → blue
  → yellow → red, six passes for red) paints a texture that two planes show: one on the yard, one on the
  raised floor inside the building, under the roof until the cutaway opens. Cleared with the session.
- Tuning from the dev window: counting time rather than distance made the map depend on speed and left
  lanes invisible; the first colour scale (red at 90) showed nothing at all. Exhaust at opacity 0.42 was
  too faint on the light yard; 0.55 reads as a plume behind a moving cab without smearing the scene.
- Touch points outside `src/game/render`: `trafficMap: boolean` in `UiSettings` (next to `renderer`,
  default off, not a device setting), one Field at the end of the View section of `SettingsMenu.tsx`,
  the `particles` flag on the graphics presets, README.
- Cost (benchmark, WebGPU, busy save, vsync off): the particles take about 5 % on High (RTX 5070 Ti at
  3819×1993: 738 → 702 fps; Intel Xe-LPG at 1920×1080: 153 → 146 fps); Ultra is unchanged at 300 and 60.
  The heat map's CPU work is below the benchmark's noise.
