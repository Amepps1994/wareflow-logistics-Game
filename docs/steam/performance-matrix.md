# Performance matrix

> **Electron-era record (1.x).** Every number here is the 1.x Electron game (Chromium, WebGL, its GPU process) and is
> kept as measured; none applies to the Unity game. For 2.x see the player's bench in
> [test-and-performance-plan.md](../unity/test-and-performance-plan.md), section 4; the store's system requirements
> stay TBD until a busy-site bench.

Measured on **one PC** (2026-10-15): Windows 11 Pro 26300, Intel Core Ultra 7 270K Plus (24 cores), 64 GB,
NVIDIA GeForce RTX 5070 Ti (driver 32.0.16.1742) and the CPU's Intel Graphics (Xe-LPG, driver
32.0.101.5869), a 3840×2160 60 Hz display at 150 % scaling. Electron 44.7.0 (Chromium 152), WebGL 2 through
ANGLE on Direct3D 11. Game build: this branch (1.4.0 + fixes). Software rendering is Chromium's SwiftShader
(`--disable-gpu`). These numbers say nothing certain about other PCs; the minimum specification stays
**PROVISIONAL** until it is measured on real low-end machines.

The renderer stays Three.js WebGL. No graphics API change is proposed.

## Frame rate by Graphics setting (busy save, maximized window)

`npm.cmd run desktop:bench -- ultra,high,balanced,low 10` (vsync off, so a fast GPU shows its headroom):
`scripts/bench-save.ts` builds a day-2 Southfield site with five docks, four forklifts, the yard tractor
and about 180 pallets; the game plays it at 1× for 8 s, then frames are counted for 10 s. The window is
maximized on the 4K display (canvas 3819×1993 on Ultra/High, the device pixel ratio capped per setting).

| GPU | Graphics | Canvas | fps | p50 | p95 | p99 | worst |
| --- | --- | --- | ---: | ---: | ---: | ---: | ---: |
| RTX 5070 Ti | Ultra | 3819×1993 | 1027 | 0.7 ms | 2.5 ms | 3.6 ms | 8.4 ms |
| | High | 3819×1993 | 1098 | 0.7 ms | 2.4 ms | 3.2 ms | 10.2 ms |
| | Balanced | 3182×1661 | 1134 | 0.7 ms | 2.4 ms | 3.0 ms | 8.7 ms |
| | Low | 2164×1129 | 1342 | 0.6 ms | 2.2 ms | 2.7 ms | 8.3 ms |
| Intel Xe-LPG (integrated) | Ultra | 3819×1993 | 65 | 14.6 ms | 29.8 ms | 33.3 ms | 53.2 ms |
| | High | 3819×1993 | 69 | 13.9 ms | 27.0 ms | 34.2 ms | 58.9 ms |
| | Balanced | 3182×1661 | 92 | 10.1 ms | 18.4 ms | 31.2 ms | 62.6 ms |
| | Low | 2164×1129 | 251 | 3.5 ms | 8.0 ms | 11.1 ms | 63.8 ms |
| Software (no GPU) | Balanced | 3182×1661 | 6.5 | 157 ms | 172 ms | 173 ms | 173 ms |
| | Low | 2164×1129 | 16.8 | 60 ms | 63 ms | 65 ms | 65 ms |
| RTX 5070 Ti, **vsync on** (what a 60 Hz player sees) | High | 3819×1993 | 57 | 17.5 ms | 18.1 ms | 18.4 ms | 18.7 ms |

The same benchmark on 13 October (before the review fixes, on the `desktop-dx12` branch's notes) gave
990–1146 fps on the RTX, 64–239 on Intel and 6.2/15.8 in software: no regression.

## 2026-10-18: 1.8.0 against the next-phase branch (same saves, same PC)

`node scripts/desktop-bench.mjs <qualities> 12 --save=<file>` on each build's `vite build`, vsync off, the window
maximized on the 4K display (canvas as below). Both builds played the very same saved games: the busy bench
save (no conveyors) and a conveyor save (`scripts/bench-save.ts <file> 150 20481 conveyor`: the sorting area
and two conveyor docks with loads on the lines, so the new rollers and the conveyor sound have work). Game
version 1.8.0 in both; the branch is `claude/project-thread-101b5i` (docs/next-phase-2026-10.md).

| GPU | Scene | Graphics | Canvas | 1.8.0 fps (p99) | branch fps (p99) |
| --- | --- | --- | --- | ---: | ---: |
| RTX 5070 Ti | bench save | Ultra | 3819×1993 | 855 (3.1 ms) | 859 (3.0 ms) |
| | | High | 3819×1993 | 921 (2.9 ms) | 923 (2.8 ms) |
| | | Balanced | 3182×1661 | 1,101 (1.7 ms) | 1,078 (1.6 ms) |
| | | Low | 2546×1329 | 1,472 (1.4 ms) | 1,488 (1.2 ms) |
| | conveyors | High | 3819×1993 | 889 (2.6 ms) | 875 (2.4 ms) |
| | | Low | 2546×1329 | 1,244 (1.5 ms) | 1,179 (1.6 ms) |
| Intel Graphics (iGPU, `--use-adapter-luid=0,84087`) | bench save | High | 3819×1993 | 60.9 (34.2 ms) | 61.0 (34.4 ms) |
| | | Balanced | 3182×1661 | 81.2 (17.1 ms) | 80.9 (27.0 ms) |
| | | Low | 2546×1329 | 170.9 (10.3 ms) | 171.8 (10.3 ms) |
| | conveyors | High | 3819×1993 | 59.3 (34.9 ms) | 59.3 (35.0 ms) |
| | | Low | 2546×1329 | 166.1 (10.6 ms) | 163.8 (11.2 ms) |

Within 2% everywhere but the RTX on Low with the conveyors running (5% fewer frames at about 1,200 fps: 0.04 ms
a frame, the rollers being placed where loads move). The Intel Balanced p99 of 27 ms is one run's spike: p95
moved 15.1 → 15.4 ms. The Intel LUID changes between boots: chrome://gpu lists the current one.

## What a player sees (vsync on, the busy save)

`node scripts/desktop-session.mjs <minutes> <quality> <speed key> [--size=WxH]`, sampling every 15–30 s.
The display is 60 Hz; the game's frames come out at 56.5–57 fps with vsync on in a window that doesn't have
focus (the same on every GPU, so it's the compositor's pacing, not the game). Memory is the working set of
all the game's processes.

| GPU | Window | Graphics | Speed | Length | fps | worst frame | JS heap | all processes |
| --- | --- | --- | --- | --- | ---: | ---: | --- | --- |
| RTX 5070 Ti | 3819×1993 (4K, 150 %) | High | 8× | 10 min | 56.6–57.0 | 19 ms | 27–53 MB, no trend | 750 → 793 MB |
| Intel Xe-LPG | 1920×1080 at 100 % | Balanced | 1× | 2 min | 56.5–56.9 | 19 ms | 26–35 MB | 1237 → 1345 MB |
| Intel Xe-LPG | 1920×1080 at 100 % | High | 1× | 2 min | 56.5–56.9 | 19 ms | 25–35 MB | 1262 → 1363 MB |
| Software | 1920×1080 at 100 % (canvas 1632×918) | Low | 1× | 2 min | 22.3–22.9 | 50 ms | 25–41 MB | 828 → 830 MB |
| Software | 1280×720 at 100 % (canvas 1088×612) | Low | 1× | 2 min | 30.4–31.4 | 50 ms | 28–43 MB | 726 → 741 MB |

No WebGL context was lost, no console errors, and the DOM stayed at about 960–1010 elements in every run.
The game clock in the 1× runs advanced 10 game minutes per real minute, as designed.

## Memory on Intel integrated graphics (open, P2)

On the Intel GPU the GPU process's memory climbs while the game plays and is handed back later, in a
sawtooth. In a 20-minute run (Balanced, 1920×1080, 1×) its private bytes rose steadily from 0.98 GB to
**4.44 GB** at 18 minutes (about 3.3 MB/s; all processes' working set 1.25 → 2.19 GB), then fell to 0.69 GB in
one step (one 89 ms frame, no lost WebGL context, no error) and began climbing again. Frame rate held at the
display rate throughout.

What was ruled out, each by a measured run on this PC:

| Test | GPU process private bytes |
| --- | --- |
| The same game on the RTX 5070 Ti | flat: dedicated video memory 245–258 MB, working set ~195 MB over 3 min (Windows' GPU Process Memory counters) |
| Software rendering (Low) | flat |
| Three.js's own objects (dev build, `renderer.info`) | flat: 115–117 geometries, 32–36 textures, 17–24 shader programs |
| Frame rate capped at 30 instead of 60 | same climb (5.0 vs 4.4 MB/s): not per frame drawn |
| Paused, camera turning (full-rate drawing of a still scene) | 0.35 MB/s: drawing alone doesn't do it |
| Paused | falls: 1454 → 629 MB within 30 s |
| Day/night off; world labels off | no change |
| HUD hidden (V) and labels off | halved: 2.5 MB/s |
| Uploading only the pallets in use (tried, reverted) | no change |
| A bare WebGL page uploading 0.7 MB a frame on the same GPU | 0.07 MB/s |

Re-checked on 2026-10-18 (Balanced, 1920×1080, 1×, 20 min, each build's fresh bench save): 1.8.0 820 → 2,878 MB
(1.7 MB/s), the next-phase branch 887 → 3,053 MB (1.8 MB/s); no trim within 20 minutes in either, JS heap flat
(35–64 MB), no lost context, no console errors, 56.3–56.9 fps. Half the earlier rate, the same on both builds:
still open (docs/next-phase-2026-10.md, section 4).

So it follows the simulation running and the page changing (HUD text, moving objects), not how fast the 3D
view draws, and it is memory the Intel driver path (Chromium's GPU process on ANGLE/Direct3D 11) gives back.
It looks like deferred freeing below WareFlow's code rather than a leak in the game's own objects, but the
peak matters on a laptop with 8 GB shared between the system and its integrated GPU. **REQUIRES HUMAN
CHECK** on such a laptop: `node scripts/desktop-session.mjs 30 balanced 1 --size=1920x1080` and watch
whether it trims earlier, stutters or runs out. Until then the minimum memory is stated as 8 GB, and the
next investigation is which HUD updates drive half of it.

Re-checked on 2026-10-18/19 on the post-1.9 branch, one condition at a time against a 30-minute reference (Balanced,
1080p, 1×, busy save; `desktop-session.mjs` with `--save`, `--keys`, `--settings`, `--orbit`; details and the full table
in docs/master-pass-2026-10.md, section 4): the climb (2.3–3.0 MB/s) **tops out at about 3.5 GB and is handed back in
one step** (3.50 → 0.64 GB at 20.5 minutes; at 8×, 3.46 → 0.94 GB at 10 minutes), then starts again. Paused it is flat;
a management page open makes it about 1.7 times as fast (2.5 → 4.2 MB/s); labels, camera movement, Low/High, the upscaler and a small site make no
difference; the RTX and software rendering are flat; the JS heap stays at 34–74 MB. Uploading 60% less buffer data
changed nothing. The open question is the 8 GB laptop (does it trim sooner, page or stutter); the cheap next experiment
is a slower HUD refresh with a page open.

Re-checked on 2026-10-19 on the post-1.10 branch (10-minute runs, the same set-up; full table in
docs/post-v1.10-improvement-report.md, section D): the slower HUD refresh (250 ms against 120 ms) changes the page 27%
less but the climb is 9–24% *faster* in four interleaved pairs, so it was not adopted. With the HUD hidden while the
game runs (the page still updating underneath) the climb stops (−0.05 to −0.02 MB/s), as when paused; without the
panels' backdrop blur it is unchanged (4.35 MB/s, page open); with Chromium's DirectComposition turned off it stops
(0.04 MB/s) but the frame rate halves (31 fps). Every test so far points at Chromium compositing the visible page over
the WebGL canvas through DirectComposition on this Intel driver, growing with how much of the page is on screen rather
than with the game's objects or how often the HUD changes (a reading, not proven). Still open: the 8 GB laptop.

Re-checked on 2026-10-19 on the post-1.11 branch (10-minute runs, the same set-up and save, interleaved; full table in
docs/post-v1.11-report.md, section C.4): drawing the 3D view as a **low-latency (`desynchronized`) WebGL canvas**,
which Windows presents as its own layer instead of Chromium compositing it with the page, keeps the GPU process flat
with the HUD shown and with a management page open, at the same frame rate and frame times. Turning off Chromium's
DelegatedCompositing does not help. The game now does this on Intel graphics by default (Settings → Display →
Low-latency 3D view: Auto; On and Off for any card). Still open: the 8 GB laptop, now with this on
([human-test-kit.md](human-test-kit.md), section 2).

## What it means (provisional)

- A mainstream dedicated GPU has far more headroom than a 60 Hz display needs at every setting, even at 4K.
- Recent integrated graphics (Intel Xe-LPG class) keep up with a 60 Hz display at 1080p on Balanced and
  High; at 4K they average 65–92 fps on Ultra to Balanced with frame-time spikes to 30–60 ms, and Low runs
  at 250 fps. Older integrated chips (Intel UHD 620 class) are the unknown that decides the minimum spec.
- Software rendering, which a PC without a usable driver falls back to, gives about 23 fps on Low at 1080p
  and 31 fps at 720p: playable for a management game, not smooth. The game already suggests a lower setting
  when it runs under 24 fps for a while.
- Simulation speed (1× to 8×) doesn't change the frame rate on the RTX (10 minutes at 8× held the display rate).

## Not measured (REQUIRES HUMAN CHECK on real hardware)

| Case | Why it matters | How |
| --- | --- | --- |
| A 4–6-year-old laptop with Intel UHD 620 / Iris Xe (first generation) or Radeon Vega | sets the minimum spec | `node scripts/desktop-session.mjs 5 low 1 --size=1920x1080` and `... balanced ...` on that laptop |
| 2 and 4 open sites | other sites simulate while only one draws: CPU cost | play a late career, Show FPS on |
| 1440p, 144 Hz displays | frame pacing above 60 Hz | Show FPS, Frame rate limit off |
| Alt-tab, minimize, resize, fullscreen toggles, multiple save/load loops | stability | manual, during the playtest |
| WebGL context loss (driver reset) | recovery | the session script counts losses; a driver reset can be forced with `dxcap -forcetdr` on a test PC only |
| Steam overlay (Shift+Tab) | Electron games often don't show it | Steam client checklist |

## Proposed requirements (PROVISIONAL)

The 1.x figures that stood in the store draft are in Git (`git show 80ca2c3:docs/steam/store-page-draft.md`); the 2.x
draft's are [TBD](store-page-draft.md#system-requirements-tbd) until a busy-site bench.

## Repeating these runs

```powershell
npx.cmd vite build
npm.cmd run desktop:bench -- ultra,high,balanced,low 10                     # the GPU Windows picks (high performance)
npm.cmd run desktop:bench -- ultra,high,balanced,low 10 -- --use-adapter-luid=0,<low part>   # another GPU; chrome://gpu lists each LUID
npm.cmd run desktop:bench -- balanced,low 10 -- --disable-gpu               # software
node scripts/desktop-session.mjs 10 high 4                                  # 10 minutes at 8×: fps and memory every 30 s
node scripts/desktop-session.mjs 2 balanced 1 --size=1920x1080              # a 1080p screen at 100 %
```

The windows open without taking focus; leave the PC alone while they run.
