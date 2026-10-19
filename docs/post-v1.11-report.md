# Post-1.11.0 engineering and release-readiness pass (19 October 2026)

The pass after WareFlow 1.11.0, done to the post-1.11 master brief of 19 October 2026: a long-horizon regression
suite first, then dispatch and backlog experiments, the Intel GPU memory climb, strategy and economy, clarity, and the
human and Steam gates. Labels: IMPLEMENTED, MEASURED, TESTED, EXPERIMENT REVERTED, APPROVED (by Andrew), NOT RUN,
REQUIRES HUMAN, REQUIRES HARDWARE.

**Result: an engineering pass with the public-release gates still open.** In short:

- **A multi-day regression suite** (`npm run sim:peaks`) plays grown careers and busy sites for three to five game days
  and gates reputation collapses, starved own-door work, dock dwell, throughput, invariants, orphaned jobs, cash
  conservation and save/reload determinism against a committed 1.11.0 baseline. With 1.10's admission rule put back
  (a test switch) it fails, as it should. Fast parts run in `npm test`.
- **A bug since 1.0, fixed at Andrew's chosen strength:** the reputation penalty for trucks queued on the public road
  ran 30 times its configured rate and was the biggest reputation loss in grown careers. It now runs at 0.3 a truck a
  game minute (a quarter of its real 1.11 strength, Andrew: "Quarter"). Grow careers collapsing: 4 of 12 → 1.
- **The Intel memory climb stops** on this PC with the 3D view drawn as a low-latency canvas, at the same frame rate
  and frame times (four of four 10-minute runs flat, page closed and open, against 2.3–4.1 MB/s without it). The game
  now does this on Intel graphics by default (Settings → Display → Low-latency 3D view: Auto), checked on the Intel GPU
  with the branch's own build. The 8 GB laptop is still not tested.
- **The hybrid strategy's negative cash** (all 12 runs in the 1.10 and 1.11 reports) was the model player's own bug:
  it judged a second site's purchase against cash already spent at the first. Fixed: 12 → 0.
- No dispatch change: the new data shows own-door work never starved (0 jobs waited 30 game minutes while they could
  have started) and the reputation losses come from the road queue and dock capacity. One gate experiment was
  rejected.

## A. Current head and work status

- Base: GitHub main `2cec1d2` (the 1.11.0 release), package 1.11.0 (no version change). Fetched and checked first; the
  main checkout (on `release-fixes-1.4.0`, clean) and every other worktree were left alone, as was the installed game
  in `C:\Games\WareFlow`.
- Work branch `claude/project-thread-ac42rc` in a new worktree, `.worktrees\master-1.11`, off `2cec1d2`, ten
  commits: `f170c6b` memory-check hooks, `13ca371` the multi-day suite, `4cbfbbc` the model player's cash fix, `5c24c20` cash conservation, `e7bee4a` frame capture for memory runs, `32f74e9` licence inventory,
  `ce87393` the low-latency 3D view, `f02fca2` the road penalty, `6280bcf` test kit and release gates, and this report.
  Nothing pushed; no pull request, tag, release or upload.
- Baselines: on a pristine copy of `2cec1d2` (`git archive`, node_modules linked) for the check, traffic, soak and
  career runs, which reproduced the 1.11 report's numbers exactly; and on the branch before any game change for the new
  suite (its only game-code change then was the test switch, defaulting to 1.11.0's rule; the career check's output
  was byte-for-byte 1.11.0's on five argument sets).
- PC: Core Ultra 7 270K Plus, 63.4 GB RAM (commit limit 67.4 GB), Windows 11 Pro 10.0.26300, NVIDIA RTX 5070 Ti
  (driver 32.0.16.1742, driving the 3840×2160 60 Hz display at 150 % scaling) and Intel Graphics (driver 32.0.101.5869,
  LUID 0,84087 since the boot of 14 October); Node 26.11.1, npm 11.20.0, Electron 44.7.0 (Chrome 152.0.7977.130),
  PowerShell 7.6.7. Everything ran on this PC. Headless simulations often ran while the Intel memory runs did (as in
  the 1.11 pass); the memory runs were interleaved so both sides shared the load.

## B. What I changed

| Change | Why | Paths | Tests | Status |
| --- | --- | --- | --- | --- |
| Multi-day regression suite: scenarios grow (12 seeds, 120 h), grow-reload, grown, regional4, regional10; gates against a baseline; `replay` (worst six hours, every ten minutes, with what moved reputation) and `save` | the 10-hour traffic check missed 1.10's evening collapse | `scripts/peaks.ts`, `scripts/lib/peakMeter.ts`, `tests/fixtures/peaks/baseline-1.11.0.json` and `baseline-post-1.11.json`, `package.json` (`sim:peaks`) | `tests/peaks.test.ts` (a grown site's evening peak from a saved career; a save and load mid-peak runs on identically) | IMPLEMENTED, TESTED |
| Test switch `ADMISSION.ownDoorRule` (default on, never changed by the game) | to prove the suite catches 1.10's rule | `src/game/systems/taskSystem.ts` | suite with `--reintroduce=v1.10-admission` fails | IMPLEMENTED |
| The career check's player moved to a shared module, used by the suite | one set of player rules | `scripts/lib/careerPlayer.ts`, `scripts/career.ts` | output identical to 1.11.0 on five sets | IMPLEMENTED |
| The model player shares the company cash after each command, as the game's UI does | hybrid runs went below $0 because of it | `scripts/lib/careerPlayer.ts` | matrix: hybrid runs below $0 12 → 0 | IMPLEMENTED (tooling) |
| Cash conservation: every dollar of the company's cash is in some site's books, checked every sim second | economy invariant (M4) | `scripts/lib/peakMeter.ts` | `tests/ledger.test.ts` (two sites, a purchase, and a negative control) | IMPLEMENTED, TESTED |
| Road-queue reputation penalty: the unit fixed, the rate 0.3 a truck a game minute | ran 30× its configured rate since 1.0 | `src/game/systems/economySystem.ts`, `src/game/config/balance.ts` | `tests/economy.test.ts` (the rate over ten minutes) | APPROVED by Andrew ("Quarter"), IMPLEMENTED, TESTED |
| Low-latency 3D view (`desynchronized` WebGL canvas), Auto on Intel graphics, On/Off for any card | stops the Intel GPU-process climb at the same frame rate | `src/game/render/WorldRenderer.ts`, `render/graphics.ts`, `save/saveSystem.ts`, `components/ui/SettingsMenu.tsx` | `tests/upscale.test.ts` (the choice; older settings get Auto) | IMPLEMENTED, TESTED; 8 GB laptop REQUIRES HARDWARE |
| Memory-check tooling: `--gl-attrs`, `--css`, `--shots`, and `--disable-features` merged with the bench's own | one compositing change at a time, frames checked by eye | `scripts/desktop-session.mjs`, `scripts/bench/session.mjs`, `WorldRenderer.ts` (bench hook only) | — | IMPLEMENTED |
| Licence inventory: the five 1.8.0 sounds listed; breakdown.mp3 found to be a fourth AltSFX-derived file | the inventory had gaps | `docs/steam/asset-license-inventory.csv`, `licensing-findings.md` | — | DOCUMENTED; sign-off REQUIRES OWNER |
| Human and hardware test kit, release gates rechecked, AI-disclosure draft, playtest rows | M6 | `docs/steam/human-test-kit.md`, `release-checklist.md`, `licensing-findings.md`, `playtest-observer-notes.md`, `performance-matrix.md` | — | DOCUMENTED |

Deferred: a workload estimate that counts lane and sorting-area capacity (C.3); a camera preset closer to the reference
image's framing (C.7); marshalling bays (still Andrew's "Defer B").

## C. Before and after evidence

### C.1 The multi-day suite, and what it catches

`npm run sim:peaks -- all` (12 seeds for grow, the career check's first 6 for the rest; 120/96/72 game hours).
1.11.0 baseline (committed as `tests/fixtures/peaks/baseline-1.11.0.json`):

| Scenario | Runs | Collapsed | Median reputation (lowest) | Worst 6 h fall, median | On time | Revenue | Shipments | Door occupied | Dwell p95 (gm) | Own-door wait p95 (gm) | Starved 30 min (own door) | Invariants / orphans / economy | Reputation lost a run, by cause |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | --- |
| grow (Southfield from the van unit, 120 h) | 12 | 4 | 83.6 (38.6) | 29.0 | 92.9 % | $127,694 | 526.5 | 19.3 % | 24.9 | 17.5 | 0 (0) | 0 / 0 / 0 | road 159, late 97, damaged 54 |
| grow-reload (saved and loaded mid-peak) | 6 | 1 | 79.6 (38.6) | 28.9 | 92.9 % | $128,937 | 526.5 | 19.3 % | 25.6 | 19.1 | 0 (0) | 0 / 0 / 0 (identical after the load: 6 of 6) | road 159, late 102, declined 53 |
| grown (classic, 4 forklifts, 95 %, 96 h) | 6 | 4 | 48.1 (1.3) | 40.7 | 85.7 % | $151,715 | 357 | 34.9 % | 44.3 | 32.9 | 0 (0) | 0 / 0 / 0 | late 125, road 82, declined 43 |
| regional4 (fixed fleet, 85 %, 72 h) | 6 | 2 | 72.0 (9.6) | 12.1 | 87.5 % | $89,088 | 109.5 | 9.0 % | 47.5 | 32.1 | 0 (0) | 0 / 0 / 0 | declined 34, damaged 31, late 30 |
| regional10 (stress: chargers from 60 %, 7 night operators, breakdowns, 90 %, 72 h) | 6 | 6 | 2.7 (0) | 35.8 | 59.8 % | $143,332 | 192.5 | 24.0 % | 80.1 | 55.3 | 0 (0) | 0 / 0 / 0 | late 122, declined 29, road 24 |

The branch's final code against that baseline is the Quarter column of C.2 (the run and the experiment agree run for
run); it fails two gates, both the approved road-penalty trade-off on 6-seed Regional runs (Regional 4 median revenue
−6.4 %, Regional 10 dwell p95 +13 %). Its results are kept as the next baseline,
`tests/fixtures/peaks/baseline-post-1.11.json`.

- **Collapse definition, set before any change was measured:** the run ends below 50 or some day's lowest is under 40.
  A first draft also counted any fall of 25 points within six game hours; 8 of 12 grow runs on 1.11.0 had one and
  recovered (mostly road-queue penalties, C.2), so that figure is reported, not gated. Gates: zero invariant
  violations, orphans, economy faults and reload differences; collapsed runs and starved own-door jobs not above the
  baseline; median reputation and on-time within 3 points; revenue, shipments and dock dwell within 5 %.
- **With 1.10's admission put back** (`--reintroduce=v1.10-admission`): grow median reputation 83.6 → 74.3, lowest
  38.6 → 26.4, collapsed runs 4 → 5; Regional 4 median 72 → 58.8. The gates fail, as they should. One honest caveat:
  from a saved state, a single evening under 1.10's rule is not reliably worse (four day-4/5 evenings: 1.10's rule
  ended higher in two); the damage builds over days through the player's decisions, which is why the gate is the
  12-career suite, not a one-evening test.
- **Save and load in an evening peak** (first moment from day 3, 17:00–23:00, with a job held by a lane, a pallet
  aboard and a truck unloading): the loaded copy runs on identically in all 6 careers, compared hourly. Found on the
  way: a running game keeps the pallet ids of orders already delivered (their pallets gone with the truck); a load
  drops them. Harmless, so the comparison reads both runs through the save's normalisation.
- **Own-door work:** no job for a docked truck waited 30 game minutes while it could have started, in any scenario,
  before or after. The 1.11 own-door fix holds.
- **A staging bug in the first draft, not in the game:** breaking down a forklift that carries a pallet broke the
  pallet invariants; the game's own breakdown event never picks one (it skips forklifts carrying or charging), so the
  staged breakdowns now do the same.

### C.2 The road-queue penalty (APPROVED change)

`economySystem.ts` checked the road once a sim second and multiplied by `30 / SIM_SECONDS_PER_GAME_MINUTE` (5 game
minutes) instead of a sixth of one, so the configured 0.04 a truck a game minute cost 1.2. Traced in grow seed 123 at
12:20 on day 4: a checked-in truck waits at the barrier for the autopilot's decision window (7 sim seconds) while docks
stand free, the two behind it stop on the road, and reputation falls 17.4 points in ten game minutes with no late
shipment. Reputation lost per grow run on 1.11.0: road 159, late 97, damaged goods 54.

| Same 12 grow careers | Keep (1.2) | Quarter (0.3, chosen) | Configured (0.04) |
| --- | ---: | ---: | ---: |
| Careers collapsing | 4 | 1 | 0 |
| Median end reputation (lowest) | 83.6 (38.6) | 88.4 (55.8) | 91.7 (86.9) |
| Median on time | 92.9 % | 92.0 % | 92.9 % |
| Median shipments / revenue | 526.5 / $127,694 | 547.5 / $130,248 | 519 / $127,292 |
| Dock dwell p95 (game min) | 24.9 | 25.9 | 26.8 |
| Grown classic Southfield (6): collapsing, median reputation | 4, 48.1 | 2, 77.0 | 1, 79.1 |
| Regional 4 (6): median revenue | $89,088 | $83,391 (−6.4 %) | $86,321 |
| Regional 10 stress (6): dock dwell p95 | 80.1 | 90.4 (+13 %) | 79.6 |

Andrew chose Quarter knowing the Regional costs (which may be seed-to-seed variation on 6 seeds: with less reputation
lost the player signs other contracts and every run takes a different path; not proved either way).

### C.3 Dispatch and backlog (M2)

| Hypothesis | What the data said | Verdict |
| --- | --- | --- |
| H1 deadline awareness | already exists behind the planning upgrade (`effectivePriority`); giving it to everyone would empty the upgrade | not tried: an owner decision about the upgrade, no evidence of need |
| H2 bounded fairness | the 1.11 pass's list-age priority made Regional 4 worse; in the suite no job that could start waited 30 minutes | not tried again |
| H3 claim accuracy | lane claims and held jobs survive a save and load mid-peak exactly (C.1); the 1.11 tests cover a truck sent away | covered by tests |
| H4 drop-lane holds | left out by Andrew's decision | not revived |
| H5 parking / marshalling | stand-by already removed idle co-location; no new data | deferred (Andrew: "Defer B") |
| H6 deadlock rings | 0 invariant violations, 0 orphans, 0 stuck yards in every run | nothing to fix found |
| H7 (new) no gate decision window while trucks wait on the road | road losses halve (159 → 81) but late ones rise (97 → 124); collapses 4 → 3, lowest reputation 38.6 → 22.1, on time −2.7 points, dwell +8 %; Regional 4 on time −3.6 | EXPERIMENT REVERTED (never on the branch) |

Workload estimate at Regional (a clarity finding, not changed): Regional with its 4 forklifts, the player signing up to
85 % of the rush-hour workload the Contracts tab shows, collapses in 2 of 6 runs over three days; Regional 10 with a
short night crew and charging from 60 % reaches 0 reputation even at a 75 % limit. The estimate counts forklifts and
doors, not the sorting area and lanes that are the real limit there (1.11 report C.1).

### C.4 Intel GPU memory (M3)

`node scripts/desktop-session.mjs 10 balanced 1 --size=1920x1080 --save=<the 1.10 pass's busy Southfield save>
[--keys=v] [--gl-attrs=…] -- --use-adapter-luid=0,84087 [switch]`, interleaved (baseline, low-latency canvas,
DelegatedCompositing off; page closed, then open; twice). Same build tree for every run (`2cec1d2` plus the hooks).

| Run | Condition | GPU private first → last (MB) | Slope from 1 min (MB/s) | fps | p95 / p99 (ms) | Worst (ms) | JS heap (MB) | Lost, errors |
| --- | --- | --- | ---: | ---: | --- | ---: | --- | --- |
| b-c1 / b-c2 | baseline, page closed | 1007 → 2278 / 1046 → 2250 | 2.41 / 2.25 | 56.3 / 56.1 | 18.2 / 18.5 | 19 / 19 | 38–65 | 0, 0 |
| ds-c1 / ds-c2 | low-latency canvas, page closed | 599 → 574 / 603 → 588 | −0.01 / −0.01 | 56.1 / 56.2 | 18.2 / 18.5–18.6 | 19 / 84 (one frame) | 39–63 | 0, 0 |
| dc-c1 / dc-c2 | DelegatedCompositing off, page closed | 1049 → 2271 / 1043 → 2287 | 2.26 / 2.33 | 56.0 / 56.9 | 18.1–18.2 / 18.5 | 19 / 19 | 38–67 | 0, 0 |
| b-o1 / b-o2 | baseline, management page open | 1129 → 3274 / 1153 → 3487 | 3.83 / 4.09 | 56.1 / 56.8 | 18.1–18.2 / 18.5–18.6 | 36 / 19 | 37–63 | 0, 0 |
| ds-o1 / ds-o2 | low-latency canvas, page open | 634 → 617 / 635 → 618 | 0.01 / 0.00 | 56.7 / 56.7 | 18.1 / 18.5 | 19 / 19 | 38–65 | 0, 0 |
| dc-o1 / dc-o2 | DelegatedCompositing off, page open | 1151 → 3466 / 1157 → 3506 | 4.16 / 4.15 | 56.8 / 56.9 | 18.1 / 18.5 | 19 / 20 | 38–63 | 0, 0 |
| auto-o | the branch's own build, setting Auto (not forced), page open | 614 → 599 | 0.00 | 56.7 | 18.1 / 18.5 | 19 | 41–65 | 0, 0 |
| off-o (5 min) | the branch's build, setting Off, page open | 1033 → 1795 | 3.91 | 56.8 | 18.1 / 18.6 | 19 | 36–65 | 0, 0 |

The last two rows check what ships: on the Intel GPU the setting's Auto chose the low-latency canvas by itself (the
context reports `desynchronized: true`) and the memory stayed flat; Off climbs as 1.11 did. The window as Windows showed
it at the end of the Auto run has the HUD, the page and the 3D view drawn as without it
(`.cache\review-v111\after\memory\intel-auto-vs-off.jpg`).

- **The low-latency canvas stops the climb**, in all four of its runs (page closed or open), against 2.25–4.09 MB/s for
  the same build without it, at the same frame rate (56 fps under vsync) and the same p95/p99 (18.1–18.2 / 18.5–18.6
  ms); one single 84 ms frame in one run (the baselines had one of 36 ms). It also starts about 400–500 MB lower. This
  meets the brief's gate (a 30 %+ cut in growth, ≤ 5 % fps, no p99 change) with a margin, repeated.
- **DelegatedCompositing off changes nothing** (the bench script now merges a `--disable-features` given on the command
  line with its own; before, a second switch replaced the first, so such a run would have tested nothing).
- **Why, as far as the evidence goes:** a `desynchronized` canvas is handed to Windows as its own layer, so Chromium no
  longer composites the changing WebGL picture together with the page's HTML every frame on this Intel driver's
  DirectComposition path. That fits every earlier result (no climb when paused, with the HUD hidden, or with
  DirectComposition off) without proving the mechanism.
- **Frames:** on the RTX, with the setting forced on, the window as Windows shows it (desktopCapturer) and as Chromium
  composites it (capturePage) were the same picture as without it, HUD and page over the 3D view, no tearing seen in
  the stills (`.cache\review-v111\experiments\visual`). A still cannot prove the absence of tearing in motion: the
  laptop check includes looking at it.
- **Shipped as:** Settings → Display → Low-latency 3D view, Auto (on for Intel graphics, where it was measured), On, Off.
  NVIDIA and AMD keep 1.11's canvas unless the player turns it on. On a laptop with 8 GB shared memory: NOT RUN.

### C.5 Traffic (18 seeds × 10 game hours, and all twelve scenarios at 6)

`npm.cmd run sim:traffic -- =<scenario> 18 60` (seeds 1000 + k·7919, 10 game hours) and `everything 6 60`. Before =
1.11.0 (pristine copy, reproducing the 1.11 report exactly), after = the branch's final code. No dispatch or traffic
code changed; the differences come from the road penalty (reputation steers the offers and events each run gets, so
every run takes a different path).

| scenario | moves/h | ship/h | on time % | drive-throughs | s deep | wait p95/p99 | stall | unserved | dock wait % | viol |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| Regional 10 (18) | 32.7 → 33.1 | 2.99 | 71.6 → 69.9 | 3,934 → 3,908 | 8,531 → 8,588 | 13.7/21.9 → 13.6/21.7 | 55 → 54 | 301 → 275 | 20.4 → 18.5 | 0 |
| Regional 4 (18) | 29.8 → 29.7 | 2.74 → 2.68 | 73.1 → 72.9 | 305 → 320 | 1,035 → 1,054 | 12.6/17.7 → 12.6/17.8 | 89 → 62 | 196 → 175 | 42.3 → 44.5 | 0 |
| Southfield 4 (18) | 21.5 → 21.6 | 3.53 → 3.56 | 97.5 → 97.3 | 134 → 128 | 364 → 381 | 10.7/14.1 → 10.8/14.1 | 76 | 46 → 35 | 8.1 → 8.0 | 0 |
| Southfield 10 (18) | 28.7 → 28.6 | 3.73 | 93.1 → 93.4 | 1,573 → 1,545 | 2,593 → 2,505 | 12.3/19.3 → 12.3/19.1 | 112 | 129 | 3.7 → 4.1 | 0 |
| Eastport (18) | 25.3 | 2.72 → 2.73 | 88.1 → 87.0 | 59 → 64 | 256 → 291 | 12.0/15.7 → 12.1/15.7 | 63 → 33 | 171 → 188 | 41.2 → 41.4 | 0 |

At 6 seeds across all twelve scenarios the same picture: 0 invariant violations in every run; the largest moves are
Regional 4 shipments −3.6 % and on time −1.7 points, Eastport on time −2.7 points, Regional 10 shipments +3.4 % and
dock wait 22.0 → 18.2 %, the cold store's drive-throughs 10 → 18. Full tables: `.cache\review-v111\after\traffic` and `baseline\traffic` (`compare.mjs`).
`sim:soak -- 240 buyForklift,extraDock`: 0 stuck reports before and after; on time 98.2 → 91.1 %, cash $135k → $132k,
reputation 90.4 → 88.3 (one seed whose path changed with the reputation; the multi-day suite's 12 grow careers are the
better measure: on time 92.9 → 92.0 %).

### C.6 Career strategies (M4)

`career.ts 120 <seed> 0.85 24 unit defaults <policy>`, the 1.11 report's 12 seeds × 3 policies.

| Policy | 1.11.0 median net (min–max) | Branch | Lowest cash, median | Runs below $0 | Median reputation | Median on time |
| --- | --- | --- | --- | --- | --- | --- |
| grow network | $58,243 ($49,765–69,443) | $63,428 ($52,991–69,555) | $3,962 → $3,893 | 0 → 0 | 84.9 → 88.5 (below 50: 1 → 0) | 92.9 → 92.9 % |
| expand | $100,139 ($88,890–107,934) | $103,449 ($83,537–114,263) | $3,572 → $3,720 | 0 → 0 | 84.8 → 92.6 | 92.9 → 94.6 % |
| hybrid | $88,129 ($57,250–97,813) | $89,607 ($69,311–95,684) | −$5,744 → $3,816 | 12 → 0 | 89.0 → 92.6 | 92.9 → 94.6 % |

- **Hybrid's negative cash was the model player's bug** (B): with the cash shared after each command, as the game's
  own UI does, no hybrid run goes below $0 (median lowest cash −$5,744 → +$3,911 before the road change).
- **Expanding at level 2 still nets the most:** +63 % over growing first on the final code ($103,449 against $63,428;
  +74 % with the player fixed but before the road change), never short of cash. A design value for the playtest to
  judge, not changed.
- Goal and day-target rewards go into cash without counting as revenue (by design: they stay out of the day's
  profit); the conservation check counts them from the ledger.

### C.7 Screenshots and the reference image (M5)

`node scripts/world-shots.mjs` at 1920×1080, High, RTX 5070 Ti, on saves the career check's player earned (`npm run
sim:peaks -- save grow 1 1 9` and `… 4 19`, and a 200-hour career) and two staged ones (Regional 4 and 10 from the
suite, labelled staged): `.cache\review-v111\shots` (not committed; contact sheets `sheet-1.jpg`, `sheet-2.jpg`).

| Against the reference | What the real frames show |
| --- | --- |
| Silhouettes, palette | teal racks and conveyors, orange forklifts, white cabs, navy/blue branding, slate roof, yellow bollards: the reference's language, as decided in 1.8–1.9 |
| Perspective and density | the reference is a close isometric crop with every square metre busy; the game's default view is the whole site at zoom 1.12, so the warehouse fills a third of the frame. The close views (`c-dock-close`, `l-forklifts-live`) read much like it |
| Cutaway | the roof lifts when zoomed in or with C (the 1.11 tutorial says so) |
| Material richness, safety equipment | ribbed cladding, dock seals, bollards, hi-vis vests, floor markings, pedestrian crossings |
| Real staff and vehicle motion | forklifts, trucks, the yard tractor, checkers and sorters move with the simulation; no workers added for show (fewer than the reference) |
| Stock density | the racks of an earned career are a third to half full: the game's state, not the art; not faked |
| Readability of pallet traffic, frame cost | readable at the close views; the frame rate is unchanged by this pass on the RTX path (Auto keeps the old canvas there) |

No art changed. A camera preset framing the warehouse floor like the reference is a possible next step (a playtest
question first: do players find the close view?).

The amber blocker marker views (`q-*`, `r-*`, staged as in 1.11) are unchanged: the corners show through the racks
with the roof lifted and nothing is drawn over a closed roof. UI audit (`node scripts/ui-qa.mjs`): 66 screens, 0 low
contrast, 0 past the edge, 0 tiny controls; Compact's 10.8 px text, 2 clipped list labels and 4 controls scrolled out of
long lists, as in 1.11.

## D. Experiments rejected or needing approval

- **H7, no gate decision window while trucks wait on the road** (C.3): helped the road losses, hurt late deliveries and
  the lowest reputations. Reverted (an experiment tree only).
- **Road penalty at the configured 0.04** (C.2): the most reputation, but road queues would barely matter any more;
  Andrew chose 0.3.
- **Chromium DelegatedCompositing off** (C.4): no effect on the climb.
- From the 1.11 pass and not repeated: 250 ms HUD refresh, no backdrop blur, DirectComposition off (half the frame
  rate), list-age priority, a 3-forklift sorting area, drop-lane holds.

## E. Automated test results

All on this PC on 19 October 2026 (Windows 11 Pro 10.0.26300; RTX 5070 Ti unless the Intel GPU is named).

| Command | 1.11.0 | Branch (final) |
| --- | --- | --- |
| `npm.cmd ci` (Electron's 44.7.0 binary copied from the 1.11 worktree) | PASS | — |
| `npm.cmd run check` (typecheck, lint, unit tests, acceptance) | PASS: 635 tests, 19/19 | PASS: 640 tests (5 new: evening peak, reload mid-peak, cash conservation, low-latency choice, road-penalty rate), 19/19 |
| `npm.cmd run build` | PASS | PASS (Vite's usual chunk-size notice) |
| `npm.cmd run desktop:smoke` | PASS: four launches, WebGL, fonts, sounds, a killed launch's save kept, no network requests | PASS, the same |
| Steam folder: `electron-builder --config electron-builder.steam.yml` (output to the scratch folder), `steam-validate.mjs <win-unpacked>`, `desktop-smoke.mjs --channel steam` | (1.11 report: 19 checks, 1 warning) | PASS: 19 checks, 1 warning (exe not code-signed); Steam-channel smoke passed, no update notice. Nothing uploaded |
| `npm.cmd run sim:soak -- 240 buyForklift,extraDock` | 0 stuck, on time 98.2 % | 0 stuck, on time 91.1 % (C.5) |
| `npm.cmd run sim:traffic` 5 × 18 seeds and 12 × 6 | 0 violations | 0 violations (C.5) |
| `npm.cmd run sim:peaks -- all` (36 runs, 3–5 game days each) | baseline: all safety gates pass | all safety gates pass; 2 Regional gates fail (approved trade-off, C.2) |
| `sim:peaks` with `--reintroduce=v1.10-admission` | — | FAILS as intended (C.1) |
| Experiments: road penalty at 0.04 and 0.3, no gate window | — | C.2, C.3 |
| `sim:career` 12 seeds × 3 policies × 120 h | reproduces the 1.11 report | C.6; none stuck, no game over |
| `career.ts` before/after the player refactor, 5 argument sets | — | byte-for-byte identical |
| `desktop-session.mjs` on the Intel GPU, 10-minute runs | C.4 | C.4 |
| `node scripts/world-shots.mjs`, earned and staged saves | — | 40 frames (C.7) |
| `node scripts/ui-qa.mjs` | (1.11: 66 screens) | 66 screens, 0 low contrast, 0 past the edge, 0 tiny controls (C.7) |
| `desktop:win` installer | — | SKIPPED: nothing is released |

## F. Human, hardware and Steam gates not run

| Gate | State | Who, and where it's written down |
| --- | --- | --- |
| 8 GB integrated-GPU laptop, 30+ minutes | NOT RUN — REQUIRES HARDWARE (now with the low-latency view to A/B) | owner or a tester: `docs/steam/human-test-kit.md` §2 |
| Headphones listening | NOT RUN — REQUIRES HUMAN | owner: §1 (script and record sheet) |
| Independent playtest, 10–20 people | NOT RUN — REQUIRES HUMAN | owner: §4, playtest plan, observer sheet (now 15 tasks) |
| Manual Windows checks | NOT RUN by hand (automated parts pass) | owner: §3 |
| Steam client install, offline, overlay, update | NOT RUN (no App ID) | owner: steamworks-setup.md |
| Sound provenance and codecs | NEEDS OWNER SIGN-OFF (options A/B/C; now four AltSFX-derived files) | licensing-findings.md |
| AI-content disclosure | NEEDS OWNER DECISION (draft wording written, not submitted) | licensing-findings.md |
| Store assets, price, date, Valve review | NOT SIGNED OFF | marketing-assets-checklist.md |

## G. Saves, accessibility and security

- **Saves:** no new save field. One new *setting* (`lowLatency`), sanitised: older settings get Auto, a wrong value
  gets Auto, and it is a device setting (loading a save keeps this PC's choice). The 1.4.0, 1.9.0 and 1.10.0 fixtures
  still load and play on; a save and load in the middle of an evening peak runs on identically (6 careers, and the unit
  test). Same-seed 1×/8× determinism test passes; every rerun of the same code on the same seeds gave identical numbers
  (the Quarter experiment tree and the committed code agree run for run).
- **Accessibility:** no change to controls, reduced motion, vest palettes, UI sizes or text. The new Settings row has a
  label and a hint like its neighbours.
- **Offline and security:** no network code, telemetry or dependency added; the desktop smoke test still sees no
  network request. The low-latency canvas is a standard WebGL context attribute; nothing in Electron's window,
  preload or CSP changed.
- **Sound credits:** unchanged files; the inventory now lists every shipped sound.

## H. Top three next actions

1. **The 8 GB laptop run with the low-latency view on and off** (release gate; owner or a tester; about 2 hours;
   `human-test-kit.md` §2). If it holds there, the minimum specification can be stated from evidence.
2. **A workload estimate that counts lanes and the sorting area** (Claude engineering; medium effort; changes which
   contracts players and the model player sign, so measured with the suite and approved first): Regional sites lose
   their reputation at an estimated 75–85 %.
3. **Playtest with the observer sheet** (owner; grow-or-expand, the road warning's fairness, the workload bar, finding
   the roof and the blocker marker).

## I. Owner decisions requested

- **Publish or not, and the version number:** nothing is pushed. Say "Push" (or "Push and publish") when you want it.
- **Low-latency 3D view on Intel by default:** it is on in this branch for Intel graphics only; say if you would rather
  ship it as off-by-default until the laptop run.
- **Sounds (A, B or C), codecs, AI disclosure:** unchanged decisions, with the draft wording ready.
- Already decided in this pass: road penalty at 0.3 ("Quarter"). Standing: the own-door rule kept, the drop-lane hold
  left out, marshalling bays deferred.
