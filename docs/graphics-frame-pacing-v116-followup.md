# Intel frame pacing after 1.16.1: the heat map's slow frames (post-v1.16 M1)

Companion to `docs/post-v1.16-validation-and-graphics-report.md`. Everything here was run on Andrew's desktop on
22 October 2026 in two sittings: overnight (01:00–06:40 UTC) with the PC idle, and in the morning (08:00–11:00 UTC)
with Andrew at it. The overnight runs turned out noisy (below); the decisions rest on the morning's. Status words as in
the brief: MEASURED, TESTED, NOT RUN.

## What the 1.16.1 report said, and what was asked

After the 1.16.1 fix, with the heat map on, the Intel's 99th-percentile frame time was 34 % over 1.15.0's at High
(41.0 against 30.6 ms) and 9 % over at Low (14.3 against 13.1 ms), from three 10-second runs per build. The brief
asks for the cause, measured: the heat map's overlay, the interior it exposes, or live geometry updates.

## Environment

| | |
| --- | --- |
| GPU timed | Intel Graphics (Core Ultra 7 270K Plus), driver 32.0.101.5869, chosen with `--force_low_power_gpu`; every run's WebGL renderer string checked (`ANGLE (Intel, Intel(R) Graphics (0x00007D67) Direct3D11 …)`), runs drawn by another adapter left out |
| Display | 3840×2160 at 60 Hz on the RTX 5070 Ti (driver 32.0.16.2101), Windows scaling 150 %; the Intel's frames are copied across to it |
| PC | 64 GB, Windows build 26300, Electron 44.7.0; the low-latency (desynchronized) canvas on, as Auto sets it on Intel; FSR at 100 % (Auto) |
| Save | `bench-save.json` (Southfield, day 2, 09:00, 4 forklifts; the 1.16.1 pass's bench save) |
| Builds | 1.15.0 (`08100f5`, built in a detached worktree), 1.16.1 (`c909af1`), this branch; all timed by this branch's harness (`desktop-bench.mjs --dist=…`) |
| Runs | 10 s per tier after 8 s of warm-up, uncapped (`--disable-gpu-vsync`), every frame time kept; builds and views shuffled per repetition with a fixed seed (`tools/m1-bench.mjs`) |

## Method fixes before any number

1. **"Heat map on" was the Operations view.** The heat map's button opens the Operations view when the roof is on,
   so the 1.16 runs compared the default view against a closer camera over the opened interior, with the heat map's
   patches (faint on this save: light and busy bands only) on top. Measured here as five views:
   N the default view; R the roof opened with its button, same camera; RH the same with the heat map; O the
   Operations view; OH the heat map's button (the 1.16 "heat map on").
2. **The roof setting in the bench's settings never applied.** A continued game brings its own saved settings, the
   roof's among them, over the run's (`main.tsx` `withDeviceSettings`); the first R and RH runs were the default
   view again (seen on screenshots, `m1/viewcheck/`). They were discarded and rerun with the roof's button.
3. **p99 from one 10-second run rests on five frames.** Medians of three runs are given with their spread, and every
   run's frames are also pooled (30 s a cell).

## Results

### Overnight: 1.15.0 against 1.16.1 (three runs each, pooled frames, idle PC)

| view | tier | 1.15.0 fps / p95 / p99 ms / slow | 1.16.1 fps / p95 / p99 ms / slow | Δ fps | Δ p95 | Δ p99 |
| --- | --- | --- | --- | --- | --- | --- |
| N | Ultra | 46.6 / 27.1 / 48.9 / 2.7 % | 47.2 / 26.4 / 41.7 / 2.0 % | +1.2 % | −2.6 % | −14.7 % |
| N | High | 49.2 / 27.1 / 52.5 / 4.0 % | 49.8 / 26.5 / 58.7 / 3.6 % | +1.1 % | −2.2 % | +11.8 % |
| N | Balanced | 69.9 / 30.2 / 42.2 / 5.3 % | 69.4 / 30.1 / 37.5 / 5.5 % | −0.7 % | −0.3 % | −11.1 % |
| N | Low | 145.5 / 12.1 / 26.6 / 6.2 % | 147.9 / 10.8 / 21.9 / 5.1 % | +1.6 % | −10.7 % | −17.7 % |
| R | Ultra | 44.5 / 28.6 / 48.8 / 3.1 % | 42.1 / 29.6 / 47.8 / 3.1 % | −5.5 % | +3.5 % | −2.0 % |
| R | High | 46.4 / 27.6 / 50.3 / 2.9 % | 45.5 / 29.6 / 53.0 / 4.5 % | −1.9 % | +7.2 % | +5.4 % |
| R | Balanced | 64.6 / 31.1 / 35.4 / 5.9 % | 64.1 / 32.5 / 60.3 / 6.6 % | −0.8 % | +4.5 % | +70.3 % |
| R | Low | 140.8 / 12.2 / 22.2 / 5.7 % | 143.4 / 13.2 / 29.2 / 6.9 % | +1.9 % | +8.2 % | +31.5 % |
| RH | Ultra | 44.3 / 34.7 / 66.3 / 5.4 % | 44.0 / 29.0 / 45.9 / 3.4 % | −0.8 % | −16.4 % | −30.8 % |
| RH | High | 46.3 / 27.4 / 42.7 / 2.4 % | 46.0 / 31.7 / 46.9 / 4.6 % | −0.7 % | +15.7 % | +9.8 % |
| RH | Balanced | 64.6 / 32.0 / 60.0 / 6.3 % | 63.9 / 32.6 / 46.7 / 7.1 % | −1.0 % | +1.9 % | −22.2 % |
| RH | Low | 140.2 / 12.5 / 22.7 / 6.5 % | 143.0 / 10.2 / 22.5 / 5.0 % | +2.0 % | −18.4 % | −0.9 % |
| O | Ultra | 38.4 / 31.0 / 75.1 / 2.8 % | 37.5 / 32.0 / 61.1 / 3.8 % | −2.3 % | +3.2 % | −18.6 % |
| O | High | 40.5 / 29.8 / 48.3 / 1.3 % | 39.3 / 31.0 / 58.8 / 2.7 % | −2.9 % | +4.0 % | +21.7 % |
| O | Balanced | 57.2 / 34.5 / 40.8 / 24.4 % | 56.3 / 34.8 / 52.4 / 22.1 % | −1.6 % | +0.9 % | +28.4 % |
| O | Low | 132.9 / 10.8 / 16.8 / 5.0 % | 124.3 / 13.6 / 36.6 / 6.1 % | −6.5 % | +25.9 % | +117.9 % |
| OH | Ultra | 38.1 / 31.1 / 60.7 / 2.6 % | 38.7 / 33.7 / 63.2 / 4.2 % | +1.5 % | +8.4 % | +4.1 % |
| OH | High | 39.6 / 29.6 / 69.4 / 1.7 % | 40.7 / 31.2 / 53.3 / 3.3 % | +3.0 % | +5.4 % | −23.2 % |
| OH | Balanced | 57.1 / 34.7 / 51.5 / 24.6 % | 56.7 / 34.6 / 37.9 / 26.9 % | −0.6 % | −0.3 % | −26.4 % |
| OH | Low | 132.6 / 12.7 / 23.9 / 5.5 % | 133.2 / 13.6 / 26.6 / 6.4 % | +0.5 % | +7.1 % | +11.3 % |

- **Frame rate and p95 match.** 1.16.1 is within ±3 % of 1.15.0's frame rate in 18 of 20 cells (R Ultra −5.5 %, O Low
  −6.5 %, each from one slow run) and within a few per cent on p95 in most.
- **p99 does not tell the builds apart tonight.** The same build's three runs spread by up to 3× (1.15.0 OH High
  30.6–102.5 ms; 1.16.1 O Low 15.0–59.9 ms), and the signs flip from view to view. Both builds had 10–50 frames over
  50 ms a minute in every view; the 1.16.1 pass's runs earlier the same evening had far fewer (its 1.15.0 OH High p99
  was 30.6 ms, tonight 69.4 ms). The +34 % and +9 % of the 1.16.1 report fall inside tonight's run-to-run spread, so
  this pass can neither confirm nor rule them out.
- **The heat map's overlay costs nothing measurable:** RH against R and OH against O differ by −2 % to +4 % with no
  consistent sign in either build (the run-to-run noise of that night); in the morning's clean runs hiding just the
  heat map's patches changed the frame rate by −0.2 % (`m1/hide-high-OH`).

### Where the slow frames come from

- **Not from the game's code.** With the probe on (`WAREFLOW_BENCH_PROBE=1`, the game's phase marks), the frames that
  came late spent *less* time in the game's frame than normal frames (Low, roof open: 4.2–4.8 ms against 6.0 ms; the
  frame before them 3.4–3.8 ms), with the same uploads and draw calls; 4–6 of 120–125 late frames had more main-thread
  time than usual. Of a normal frame's 6 ms, 5.8 ms is inside the draw (the WebGL calls waiting on the GPU process);
  the simulation, the layers, the markers, heat map and labels, and the light together take about 0.2 ms. The same
  pattern in 1.15.0 (late 6.2–6.9 % against 1.16.1's 5.6–5.8 % in the same probe runs).
- **Not from one part of the scene.** Hiding one part at a time through the probe (Low, roof open, three runs each,
  `m1/hide-low-R`): the slow-frame share stayed 4.9–6.4 % whatever was hidden, the whole interior included (+4.3 %
  frame rate, slow 5.1 %), and p99 moved ±50 % at random. Not from JavaScript garbage collection either: the stalls
  did not line up with the heap's drops (`m1-probe.mjs`, heap per frame).
- **What they look like:** single frames at about twice the median (a frame that missed its turn), and bursts of
  60–190 ms frames lasting about half a second, one to three per 10 seconds, in both builds and in every view.
- **The bursts were the idle PC.** In the morning, with Andrew at the PC, the same harness, save and builds gave
  0 frames over 50 ms a minute (overnight 10–50), p99 spreads of a few per cent between runs (overnight up to 3×),
  and 1.16.1's default view at High had 0.2–0.6 % slow frames (overnight 3.6 %). Vsync runs and runs on the RTX that
  drives the display, which overnight stalled for seconds at a time, are the same effect. The +34 %/+9 % of the 1.16.1
  report were measured in the evening while Andrew was answering in the thread, so the idle PC does not explain them; the clean
  comparison below does not reproduce them either.

### Tried and reverted: buffers sent only when they change

The probe's upload counts showed three conveyor item buffers (sacks, parcels, cartons; matrices and colours, 360
instances each) re-sent whole every frame, at a site with no conveyor as well, plus the parked cars and the wheels:
the pattern 1.16.1 had removed for pallets, people and dock gear. Sent through `geo.uploadIfChanged`, the uploads a
frame fell at Low 28 → 15 calls (156 → 60 KB) and at High 18 → 5 (182 → 83 KB) (1.15.0: 57 calls, 621 KB), and the
overnight timing saw no change. The morning's clean runs did: 1.16.1 with only this change made **2.9–3.8 % of frames
late at Ultra and High in the default view by day, against 0.1–0.5 %**, and doubled Balanced's p95 (15.7 → 30.8 ms;
its slow share crossed 5 %), at the same frame rate. Each build three runs, spreads under a few per cent; the frame
probe alone changed nothing (`m9/intel-variants4`). **EXPERIMENT REVERTED** (`bd93850`). The likely reading: on ANGLE
over Direct3D 11 a buffer re-sent every frame stays a dynamic one, while one sent now and then is updated in place
when it does change, and that occasional update costs a frame; so the 1.16.1 rule (send only on change, and whole)
helps buffers that change every frame or never, not those that change now and then. Not proven beyond the timing.
Kept: a wheel mesh that grows keeps the wheels already placed that frame, and the helper's tests
(`tests/uploads.test.ts`: no stale instance in 4,000 random frames).

### Tried and backed out: the night-light shader (M3)

The interior's night light never reached the physically based materials (report, M3). In the same clean runs, moving
it in front of `totalDiffuse` alone cost 2.4–4.1 % of the frame rate at every setting, day and night, with no more late
frames; the full patch with the bay-lamp loop and its uniforms made 3–5 % of frames late even with the new code dead
(the old hook). Backed out to 1.16.1's shader (`566da16`); on the local branch `m3-night-light-experiment` for Andrew.

### Vsync (what a player sees at 60 Hz): NOT RUN

Runs with vsync on at 60 Hz overnight stalled for seconds at a time (frames of 2–26 s) in both builds, as did runs on
the RTX that drives the display: the idle PC's display path, not the game. Discarded; not repeated in the morning.

## This branch against 1.15.0 and 1.16.1

Morning, with Andrew at the PC (`m9/intel-final4`): 1.15.0, 1.16.1 and this branch's final build (`bd93850`), three
runs each, medians with the spread of p99 over the runs; slow = frames over 1.5 × the run's median.

| view | tier | 1.15.0 fps / p95 / p99 (spread) / slow | 1.16.1 fps / p95 / p99 (spread) / slow | this branch fps / p95 / p99 (spread) / slow |
| --- | --- | --- | --- | --- |
| default | Ultra | 48.3 / 22.3 / 27.6 (26.6–27.8) / 0.0 % | 47.9 / 23.0 / 28.0 (27.4–28.1) / 0.4 % | 48.0 / 22.8 / 28.0 (27.4–28.1) / 0.2 % |
| default | High | 50.2 / 21.7 / 26.5 (26.1–26.6) / 0.2 % | 49.9 / 21.8 / 26.9 (26.4–27.4) / 0.4 % | 49.9 / 22.0 / 27.1 (26.7–27.5) / 0.4 % |
| default | Balanced | 70.0 / 15.4 / 32.2 (32.1–32.4) / 4.0 % | 69.5 / 15.6 / 32.2 (32.0–32.2) / 4.2 % | 69.3 / 15.6 / 32.4 (32.4–32.4) / 4.5 % |
| default | Low | 146.6 / 7.7 / 12.4 (12.4–12.9) / 3.8 % | 148.4 / 7.6 / 12.6 (12.6–12.7) / 3.2 % | 148.9 / 7.5 / 12.6 (12.5–12.8) / 3.0 % |
| heat map on | Ultra | 40.5 / 26.5 / 31.0 (30.8–44.9) / 0.0 % | 40.4 / 27.2 / 32.6 (31.4–41.0) / 1.0 % | 40.4 / 26.9 / 35.6 (32.1–41.6) / 0.5 % |
| heat map on | High | 41.3 / 26.3 / 30.3 (30.1–30.5) / 0.0 % | 41.2 / 27.5 / 40.0 (36.3–41.5) / 1.5 % | 41.2 / 28.9 / 36.6 (35.8–41.2) / 1.2 % |
| heat map on | Balanced | 57.4 / 34.4 / 34.9 (34.8–35.0) / 20.7 % | 57.1 / 34.5 / 34.9 (34.8–35.0) / 24.7 % | 57.0 / 34.6 / 35.2 (35.2–35.3) / 22.8 % |
| heat map on | Low | 132.8 / 8.4 / 13.0 (13.0–13.1) / 3.8 % | 134.8 / 8.5 / 14.3 (14.3–14.3) / 3.8 % | 134.2 / 8.4 / 14.4 (14.3–14.5) / 3.7 % |

- **This branch is 1.16.1 on the Intel:** frame rate within ±0.5 % in every cell, p95 and p99 within run-to-run
  spread. Nothing in the final build changes what or how the game draws (the reverts above), so this is the expected
  result, and the check that the reverts are complete.
- **The 1.16.1 report's heat-map exception is real.** With clean runs, 1.16.1's heat-map-on p99 is 32 % over 1.15.0's
  at High (40.0 against 30.3 ms; spreads 36.3–41.5 against 30.1–30.5) and 10 % over at Low (14.3 against 13.0 ms), as
  the 1.16.1 report measured (+34 %, +9 %). The frame rate and p95 match; the difference is 1–1.5 % of frames at High
  taking about one display refresh longer (≈ 41 ms against a 24 ms median).
- **What those frames are** (probe, High, heat map on, two 15 s runs): the frame *before* each late interval spends
  40–48 ms inside the draw, the WebGL calls waiting on the GPU process, against 24 ms normally; its simulation, layers,
  markers, heat map, labels and light take the usual 0.3 ms; uploads (17–18 buffer calls, 158–187 KB), draw calls
  (193–200), texture uploads (0) and shader builds (0) are the same as in normal frames. So it is a wait in the driver
  or on the GPU, not main-thread work, a shader build or an upload burst. Hiding one part of the scene at a time
  (13 parts, three runs each, `m1/hide-high-OH`) moved the slow share between 0.5 % and 3.9 % and p99 between 31 and
  42 ms with no part's removal bringing it reliably back to 1.15.0's 0 %: like the 1.16.1 bisect, it follows the
  scene's added work as a whole, not one part.
- **Status: UNRESOLVED, explicitly gated.** Finding the driver wait would need a GPU trace (PIX or GPUView), which
  means installing a tool on Andrew's PC (not done without his yes).

## Gates (the brief, section 04)

| Gate | Status |
| --- | --- |
| Heat map off, each tier: fps within 5 %, p95/p99 within 10 % of 1.16.1 | PASS (this branch against 1.16.1: fps −0.3 to +0.3 %, p95 −1.3 to +0.9 %, p99 0 to +0.7 %) |
| Heat map on, Low p99 ≤ 1.05 × 1.15.0 | FAIL, unchanged from 1.16.1: 14.4 against 13.0 ms (+10.8 %; 1.16.1 +10.0 %) |
| Heat map on, High p95 ≤ 1.10 × 1.15.0; p99 aim ≤ 1.15 × | p95 PASS at the limit (+9.9 %; 1.16.1 +4.6 %, within run spread); p99 FAIL (+20.8 %; 1.16.1 +32.0 %) |
| No context loss, no GPU-process memory growth, no resource growth after 120 Operations presses | see the report, M2 and G |

## Reproduce

`node .cache/review-v116/tools/m1-bench.mjs <out> 3 base115,cur,final N,R,OH ultra,high,balanced,low 10 intel <seed>`;
tables `m1-table.mjs`, `m1-pooled.mjs`; probe runs `WAREFLOW_BENCH_PROBE=1 node scripts/desktop-bench.mjs low 15
--save=… --local={"wareflow.dev.probe":"1"} --click=button[aria-label^="Roof: automatic"] -- --force_low_power_gpu`,
read with `m1-probe.mjs`; layer hiding `m1-hide.mjs <out> low R 3`, read with `m1-hidetable.mjs`. Evidence in the
worktree's `.cache/review-v116/m1/` (not committed).
