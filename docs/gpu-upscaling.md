# AMD and NVIDIA upscaling (October 2026)

What the two graphics-card makers' features can and cannot do for WareFlow,
and what was built: AMD FidelityFX Super Resolution 1 and NVIDIA Image
Scaling as WebGL shaders, chosen in Settings → Display.

## What the engine can reach

WareFlow is a Three.js game in Electron. Chromium's ANGLE turns its WebGL into
Direct3D 11 on Windows, and WebGPU (tried on the `desktop-dx12` branch) into
Direct3D 12. Neither exposes a vendor SDK, so the vendor features split in two:

| Feature | Reachable | Why |
| --- | --- | --- |
| AMD FSR 1 (EASU + RCAS) | **Yes, built** | A spatial upscaler published as shader source (MIT); runs on any card |
| NVIDIA Image Scaling (NVScaler + NVSharpen) | **Yes, built** | The same kind of thing from NVIDIA (MIT); runs on any card |
| Naming the card, picking the vendor's own upscaler | **Yes, built** | `WEBGL_debug_renderer_info` gives the driver's name |
| DLSS (2, 3, frame generation) | No | Needs the NGX SDK inside a native D3D11/12 or Vulkan game |
| NVIDIA Reflex | No | Needs the Reflex SDK in a native swap chain |
| RTX ray tracing | No | No ray-tracing API in WebGL or WebGPU |
| FSR 2 and 3, AMD frame generation | No | Temporal passes need motion vectors and the FSR 2/3 SDK in a native renderer |
| AMD Anti-Lag, Radeon Boost | No | Driver features for native games |

The unreachable ones would need a native game client (C++, Unity or Unreal),
which is a rewrite, not a feature.

## What was built

`src/game/render/upscale/`:

- `fsr.ts`: EASU and RCAS as GLSL ES 3.00 fragment shaders following AMD's
  `ffx_fsr1.h` (WebGL 2 has no `textureGather`, so EASU reads its twelve
  taps with `texelFetch`; the two reciprocals AMD leaves to hardware are
  guarded against zero). RCAS keeps AMD's noise detection.
- `nis.ts`: NVScaler and NVSharpen ported from NVIDIA's compute kernels
  (`NIS_Scaler.h`) to fragment shaders, each pixel reading its own 6×6 or
  5×5 luma window; the filter banks from `NIS_Config.h` as a 4×64 float
  texture and `NVScalerUpdateConfig`'s SDR constants in TypeScript. Both
  shaders run in NVIDIA's y-down frame so the port is line for line.
- `pipeline.ts`: both vendors want a display-referred picture (tone-mapped
  and sRGB-encoded), which three's materials only produce when drawing to the
  canvas or to a WebXR layer's target. The scene target therefore carries
  three's `isXRRenderTarget` flag with an sRGB colour space and a pinned
  `RGBA8` internal format: the materials tone-map and encode into it exactly
  as they do for the canvas, into a plain 8-bit multisampled target, with no
  extra pass and no half-float buffer (a first version with those cost the
  Intel GPU more than the smaller world saved: 45 fps at 67% against 70 fps
  plain). FSR at a render scale under 100%: EASU to a full-size target, then
  RCAS to the canvas; NIS: NVScaler straight to the canvas. At 100%: RCAS or
  NVSharpen alone. The flag is a three internal, so a three upgrade should be
  checked against the picture: with it ignored the world would come out dark
  and flat.
- `WorldRenderer.ts`: the canvas's own multisampling is the world's
  anti-aliasing when it is drawn plainly and dead weight under an upscaler
  (the scene target multisamples instead), and it cost the Intel GPU a sixth
  of the frame at 4K with spikes to 80 ms. A WebGL context's multisampling is
  fixed at creation, so the renderer is made without it when an upscaler is
  chosen and rebuilt (`rebuildRenderer`: a new context, canvas, pointer input,
  environment and shadow maps) when the Upscaling setting crosses between Off
  and the rest. Materials and textures upload themselves to the new context.
- `graphics.ts`: `describeGpu` names the card from the renderer string
  (`ANGLE (NVIDIA, NVIDIA GeForce RTX 5070 Ti (0x00002C05) Direct3D11 …)` →
  "NVIDIA GeForce RTX 5070 Ti") and finds its vendor; `upscaleSetup` turns the
  settings into a pipeline setup, Auto taking NIS on NVIDIA and FSR elsewhere,
  and none on a software renderer.

Settings → Display gains **Graphics card** (a readout), **Upscaling** (Auto,
AMD FSR, NVIDIA NIS, Off), **Render scale** (100, 77, 67, 59, 50%: AMD's
Ultra Quality to Performance presets) and **Sharpness** (0–100%, 50% the
vendors' tuning point). They belong to the computer, like Graphics. The
default is Auto at 100% with 50% sharpness: the picture is sharpened and
nothing is drawn smaller until the player lowers the scale. With an upscaler
on, the canvas stays at the display's resolution (Low's cap of 0.85 becomes 1)
and the world is drawn at the render scale of it, so the output is as sharp as
the screen. The FPS counter shows "NIS 67%", "FSR sharpen" and so on, and
`window.__wfBench()` reports the GPU, the upscaler and the sizes for the
benchmark.

Licences: both are MIT; the notices ship in the build's
`THIRD-PARTY-NOTICES.md` (`vite.config.ts`) and the files sit beside the
shaders. The inventory in `docs/steam/asset-license-inventory.csv` lists them.

## Measurements

`npm run desktop:bench -- high 10 --settings=…` on the development PC
(2026-10-17): Windows 11, Electron 44.7.0, a 3840×2160 display at 150%, the
window maximized (canvas 3819×1993), the busy day-2 save, Graphics High,
vsync off so the headroom shows. The RTX 5070 Ti is limited by the CPU side
of the renderer at this scene (about 0.8 ms a frame), so a smaller world
cannot make it faster; what its numbers show is that the passes cost little.
The Intel graphics is where the world's size counts.

| GPU | Upscaling | World drawn at | fps | p50 | p95 | p99 |
| --- | --- | --- | ---: | ---: | ---: | ---: |
| RTX 5070 Ti | Off | 3819×1993 | 1188 | 0.8 ms | 1.4 ms | 2.3 ms |
| | FSR, 100% (RCAS only) | 3819×1993 | 1100 | 0.8 ms | 1.5 ms | 2.3 ms |
| | NIS, 100% (NVSharpen only) | 3819×1993 | 1052 | 0.8 ms | 1.6 ms | 2.4 ms |
| | FSR, 67% | 2559×1335 | 1216 | 0.8 ms | 1.0 ms | 1.6 ms |
| | NIS, 67% | 2559×1335 | 1194 | 0.8 ms | 1.1 ms | 1.6 ms |
| | FSR, 50% | 1910×997 | 1194 | 0.8 ms | 1.1 ms | 1.3 ms |
| | NIS, 50% | 1910×997 | 1187 | 0.8 ms | 1.1 ms | 1.4 ms |
| Intel Xe-LPG (integrated) | Off | 3819×1993 | 70 | 13.9 ms | 17.1 ms | 30.8 ms |
| | FSR, 100% (RCAS only) | 3819×1993 | 67 | 14.7 ms | 30.0 ms | 32.6 ms |
| | NIS, 100% (NVSharpen only) | 3819×1993 | 55 | 18.4 ms | 34.6 ms | 35.3 ms |
| | FSR, 67% | 2559×1335 | **81** | 12.0 ms | 23.7 ms | 29.3 ms |
| | NIS, 67% | 2559×1335 | 54 | 18.7 ms | 34.4 ms | 35.6 ms |
| | FSR, 50% | 1910×997 | **100** | 9.7 ms | 15.7 ms | 22.1 ms |
| | NIS, 50% | 1910×997 | 61 | 16.1 ms | 33.1 ms | 34.2 ms |

What the numbers say:

1. **FSR is the one that pays on an integrated GPU**: at 4K, 67% gives 16%
   more frames and 50% gives 42% more, with the picture still at the
   display's resolution. Its passes cost that GPU 3.3 ms (EASU) and 1.0 ms
   (RCAS) at 4K, so the gain grows as the output shrinks (a 1080p laptop
   pays about a quarter of that) and as the GPU gets slower relative to the
   scene; on this GPU the scene at 100% costs 12.6 ms, so there is room.
2. **NIS costs more than it saves here.** NVIDIA wrote it as a compute
   kernel that stages a luma tile in group memory; as a fragment shader every
   pixel reads its own 6×6 window and runs four directional filters, 10.6 ms
   at 4K on this GPU. It is fine on a dedicated card (the RTX column), which
   is where Auto picks it; anyone on a slower NVIDIA laptop can choose FSR.
3. **Sharpening alone (the default) is nearly free on a dedicated card and
   costs an integrated one 5% (FSR) at 4K**, a fair price for a crisper
   picture; Off remains a click away.
4. **Two rebuilds came out of the measurements.** A first pipeline rendered
   into a half-float target and tone-mapped in a pass of its own: 45 fps at
   67% on the Intel GPU against 70 plain. Drawing display-referred into an
   8-bit target removed that, and dropping the canvas's own multisampling
   under an upscaler (see `WorldRenderer.ts` above) removed another 2.4 ms a
   frame and the 80 ms spikes it caused.

## Checks

- `npm run check` (typecheck, lint, 548 unit tests including
  `tests/upscale.test.ts`: GPU naming, the Auto choice, NVIDIA's filter banks
  summing to one and mirroring, its constants against the SDK's defaults, the
  scene target, the pipeline's sizing, the settings; 19/19 acceptance checks),
  `npx vite build`, `npm run desktop:smoke`.
- The running game: every setting drawn in Electron on the Vite dev server at
  1920×1080 by day and at night, with no shader errors, the picture the right
  way up and the colours unchanged against plain drawing; the Upscaling
  setting switched between Off and the rest while playing, which rebuilds the
  context (one canvas, multisampling on and off as expected, picking and
  keyboard focus kept, the environment and shadows back, no errors).
- GPU time per stage with `EXT_disjoint_timer_query_webgl2` on the Intel GPU
  at 3818×2000: plain scene 12.6 ms; scene into the target 14.3 ms at 100%,
  7.6 ms at 67%, 5.2 ms at 50%; EASU 3.3 ms; RCAS 1.0 ms; NVScaler 10.6 ms;
  NVSharpen 4.3 ms. (`gl.finish()` does not wait for the GPU in Chromium, so
  CPU timers say nothing.)
- `npm run desktop:bench -- high 10 --settings={"upscaler":"fsr","renderScale":67}`
  for the numbers above.
