# Post-1.10.0 improvement pass (19 October 2026)

The pass after WareFlow 1.10.0, done to the post-1.10 master brief of 19 October 2026: the job backlog and dock waits
first, then spare-forklift parking, the Intel GPU memory climb, the amber "what holds it up" marker, the career
strategies, one visual readability point, sound, the playtest kit and the release gates. Labels used throughout:
IMPLEMENTED, MEASURED, TESTED, EXPERIMENT REVERTED, NOT VERIFIED, REQUIRES HUMAN, REQUIRES HARDWARE, REQUIRES APPROVAL.

**Result: an engineering pass with the public-release gates still open.** No human playtest, headphones review,
8 GB laptop run or Steam-client install happened; each is marked below with what it needs.

In short: the career check found a 1.10.0 regression (a grown single site's reputation collapsing at evening peaks,
caused by 1.10's lane admission) and it is fixed, at some cost to 1.10's traffic gains (approved by Andrew, 19 October: "Keep"; C.2/C.4);
an older bug that left a finished job waiting in the list for ever after a breakdown is fixed; spare forklifts no
longer stand on one another or sit in a lane they hold; a pallet bound for a lane shut by a breakdown goes elsewhere;
the amber blocker marker shows through racks; key hints follow rebound keys; the guided shift says how to open the roof.
None of the backlog policies tried meets the brief's Regional-10 backlog gates without costs elsewhere (C.3; the closest,
the drop-lane hold, stays out by Andrew's choice). The Intel memory climb is not the HUD refresh rate: it stops when the HUD is not drawn and with
Chromium's DirectComposition off (at half the frame rate), so it lies in how Chromium composites the page (D).

## A. Provenance

- Project `wareflow-logistics-command`, package 1.10.0 (unchanged: no version bump in this pass).
- Base: GitHub main `5aea9f1` (the 1.10.0 release), fetched and checked first. The main checkout (on
  `release-fixes-1.4.0`) was clean and left alone, as were every other worktree and the installed game.
- Work branch `claude/project-thread-3tfiwj` in a new worktree, `.worktrees\master-1.10`, off `5aea9f1`. Nothing pushed,
  no pull request, tag, release or upload.
- Before-measurements ran on a pristine copy of `5aea9f1` (`git archive`, node_modules linked) with this branch's
  measuring scripts copied in, so both sides are measured the same way. The 18-seed baselines reproduce the 1.10
  report's numbers exactly (Regional 10 forklifts: 33.2 moves/h, 3,618 drive-throughs, 9,499 s deep, 293 unserved, 21%
  dock wait), which also confirms the simulation runs the same from run to run.
- PC: Core Ultra 7 270K Plus, 63.4 GB RAM, Windows 11 Pro 10.0.26300, NVIDIA RTX 5070 Ti (driver 32.0.16.1742) and
  Intel Graphics (driver 32.0.101.5869); Node 26.11.1, npm 11.20.0, Electron 44.7.0 (Chrome 152.0.7977.130), PowerShell
  7.6.7. Everything ran locally on this PC.

## B. Task coverage

| Item | Baseline verified? | Implemented? | Paths | Evidence | Status |
| --- | --- | --- | --- | --- | --- |
| Baseline tests and benchmarks | yes: 623 tests, 19/19, 18-seed traffic equal to the 1.10 report | — | — | section C | MEASURED |
| Backlog root cause (M1 4.1–4.2) | yes | measuring only | `scripts/traffic.ts` (`backlog` in the JSON) | C.1 | MEASURED |
| 1.10 regression: evening reputation collapse at a grown site | found by the career check, confirmed against 1.9.0 and with admission off | own-door rule | `taskSystem.ts` (`crowdedLane`, `ownDoorLane`, `laneHold`), `tests/admission.test.ts` | C.2, E | IMPLEMENTED, TESTED |
| Fairer admission for the backlog (M1 4.3) | yes | five policies tried; none kept (the drop-lane hold left out on Andrew's word, 19 October) | `taskSystem.ts` (reverted) | C.3, commits `529d47d`/`6607f64` | EXPERIMENT REVERTED |
| A finished job put back in the list by a breakdown (older bug) | found by the new longest-job diagnostic | yes | `taskSystem.ts` stale-job check, `tests/reroute.test.ts` | C.4 | IMPLEMENTED, TESTED |
| Store elsewhere past a breakdown (M1 4.1) | yes (a 394 s stall in an A/B run) | yes | `forkliftSystem.ts` `storeElsewhere`, `tests/reroute.test.ts` | C.4 | IMPLEMENTED, TESTED |
| Spare-forklift parking (M2) | yes: two idle on one spot, 438 s deep (6 seeds); an idle forklift holding a lane, 146 s stall | option A (no layout change) | `forkliftSystem.ts` `standBySteps`, `tests/standby.test.ts` | C.4, parking-options.md | IMPLEMENTED, TESTED; option B deferred by Andrew |
| Intel GPU memory, HUD refresh A/B (M3) | yes: 2.2–4.7 MB/s on this PC | measuring only (bench hook) | `WorldRenderer.ts` `HUD_REFRESH_MS`, `scripts/desktop-session.mjs` | D | MEASURED; 250 ms EXPERIMENT REVERTED; 8 GB laptop REQUIRES HARDWARE |
| Career strategies (M4) | yes, 12 seeds × 3 policies, before and after | `hybrid` policy, summary line | `scripts/career.ts` | E | MEASURED; no balance change |
| Blocker marker occlusion (M5) | yes: hidden in 2 of 4 angles | corners show through racks with the roof lifted | `layers/markers.ts`, `worldMarkers.ts`, `tests/causeMarker.test.ts` | F | IMPLEMENTED, TESTED |
| Cutaway discoverability (M6.1) | yes: no step of the guided shift says how to reopen the roof | one hint in the unload step | `components/hud/tutorialCopy.ts`, `tests/tutorial.test.ts` | F | IMPLEMENTED, TESTED; players NOT VERIFIED |
| Rebound keys in hints (M8 accessibility) | yes: toolbar and right-click hint named default keys | yes | `CameraToolbar.tsx`, `actions.ts`, `tests/views.test.ts` | F | IMPLEMENTED, TESTED |
| Truthful captures (M6.2) | — | earned mid- and late-career saves photographed | `scripts/career.ts --save`, `scripts/world-shots.mjs` | F | MEASURED |
| Audio (M7) | automated checks pass | no change | — | F | headphones REQUIRES HUMAN |
| Playtest kit (M8) | plan existed | tasks, questions, invitation, tester codes added | `docs/steam/playtest-plan.md` | — | playtest REQUIRES HUMAN |
| Release gates (M9) | rechecked | statuses refreshed | `docs/steam/release-checklist.md` | G | Steam, licensing, laptop open |
| Old saves (1.9, 1.10) | — | fixtures from those releases' own code | `tests/fixtures/saves/`, `tests/saveSafety.test.ts` | G | TESTED |

## C. Traffic and the job backlog

All traffic numbers: `npm.cmd run sim:traffic -- =<scenario> 18 60 --json=<file>` (18 seeds, 1000 + k·7919, 10 game hours
each) unless marked 6 seeds (`everything 6 60`). Before = 1.10.0 (pristine copy); after = this branch's final code. JSON
in `.cache\review-v110\before`, `...\final` and one folder per experiment (`exp*`), with `scripts/traffic.ts`'s new
`backlog` block in each.

### C.1 Why jobs wait (1.10.0)

| | Regional, 10 forklifts | Regional, 4 | Southfield, 10 | Eastport | Southfield, 4 |
| --- | ---: | ---: | ---: | ---: | ---: |
| Jobs in the list on average | 12.0 | 12.6 | 6.0 | 10.3 | 2.4 |
| … held for a full lane / the sorting area | 39% / 33% | 12% / 13% | 49% / 0 | 10% / 6% | 34% / 0 |
| … at a door that has its 2 forklifts | 23% | 17% | 41% | 13% | 34% |
| … waiting for a free forklift | 4% | 58% | 10% | 70% | 31% |
| Fleet time idle or parking | 28% | 9% | 33% | 7% | 38% |
| Jobs that waited 30+ game min with nothing in the way | 6 | 696 | 4 | 829 | 3 |
| Held time p50 / p95 / p99 / max (game min, jobs still held at the end included) | 16 / 45 / 84 / 162 | 7 / 20 / 28 / 39 | 7 / 25 / 39 / 59 | 5 / 14 / 22 / 33 | 4 / 12 / 21 / 35 |
| Oldest job at a door (game min) | 167 (outbound) | 106 | 99 (inbound) | 76 | 44 |
| Unserved at the end, by cause | lane 158, sort 81, door 47, forklift 6 | forklift 145, door 23, lane 12 | lane 80, door 43, forklift 13 | forklift 131, door 28 | forklift 21, door 20 |
| Docked-truck time waiting | 20.6% | 42.6% | 4.0% | 40.5% | 8.0% |
| Sort lanes occupied | 70% | 86% | — | 80% | — |

**Reading.** At Regional with 10 forklifts the backlog is backpressure, not starvation: 96% of the waiting is for a
lane that takes one forklift at a time (or a door with its two), while 28% of fleet time is idle; only 6 jobs in 18
runs waited half an hour with nothing in their way. Docked trucks there wait mostly (a 3-seed probe) for loads out of
another door's staging lane (without the planning upgrade a truck takes any free door, not the one its order was
staged at; that is the upgrade's purpose, so it was not changed) and for a conveyor door backing up when the sort
lanes are full (the sorting area takes one forklift at a time and is occupied 69% of the time). With 3–4 forklifts
(Regional 4, Eastport) it is the opposite: too few forklifts. v1.10's higher unserved count at Regional 10 is jobs that
used to queue on the cross aisle now waiting in the list, plus (C.2) work for docked trucks waiting behind other
errands to the same door.

### C.2 The 1.10 regression found: reputation collapse at a grown single site

The career check (section E) showed the grow player's reputation collapsing in 4 of 12 seeds on 1.10.0 (to 8–36 by
120 game hours). On 1.9.0 the same seeds end at 82–87, and on 1.10.0 with the lane admission turned off (LANE_ADMIT 99)
at 85–90, so 1.10's admission is the cause. Seed 555 at two-hour resolution: on days 4 and 5, from 16:00 to 24:00,
12–14 shipments an evening are late for want of a free door and reputation falls from about 80 to 40, then to 11,
although the contracts' rush-hour workload read 77–80%. The mechanism: admission counted every errand to a door's lane
(picks into its staging lane for later orders, put-aways out of it) against the two forklifts it admits, so the
docked truck's own loads waited; the truck stood at its door, and the next trucks found none free. The traffic
scenarios (10 game hours, no growth) did not show it.

**Fix (IMPLEMENTED, `4ba8acb`):** work for the truck standing at a door (its load or unload) is held at that door's
lane only while one forklift is inside and another queueing (1.9's rule, as a player's own order has); every other lane
and every other job for that lane keeps LANE_ADMIT. Other forms tried:

| Variant | Career seeds 1, 7, 42, 99, 555, 777: reputation at 120 h | Traffic cost against the stand-by/store-elsewhere commit (18 seeds) |
| --- | --- | --- |
| 1.10.0 | 8–92 (4 of 12 seeds below 40) | — |
| Docked-truck work eased in **every** lane | 73–91 | Regional 10 drive-throughs +25%, moves −3%; Southfield 10 drive-throughs +24% |
| **Every** dock lane eased (1.9 rule for dock lanes) | 83–92 | Regional 10 drive-throughs +15%; Southfield 10 +31%, deep +14% |
| **Own door only** (kept) | 84–91 | Regional 10 drive-throughs +7%; Southfield 4 +13%; Regional 4 +11%; Eastport −8%, deep −12% |
| Own door, capped at 3 forklifts in or heading for the lane | 83–91 | no measurable difference from the uncapped rule, so not kept |

The eased-everywhere variants also brought Regional 10's docked-truck waiting to 16.7–17.5% and unserved to 260–297
(the brief's targets) but at too high a traffic cost; they are in the results log only.

### C.3 Policies tried for the backlog itself (each against the same 18 seeds)

| Policy | Regional, 10 forklifts | Elsewhere | Verdict |
| --- | --- | --- | --- |
| A. Every job gains priority with time in the list (0.5 a game minute, up to +20) | unserved 293 → 275, drive-throughs +3%, moves −1.2% | Regional 4: unserved 186 → 233, drive-throughs +32% | EXPERIMENT REVERTED |
| C. The sorting area admits 3 instead of 2 | drive-throughs 3,618 → 5,777, deep 9,499 → 13,020 s, moves −3% | Regional 4: wait p99 18 → 27.5 s | EXPERIMENT REVERTED |
| D. Hold a job whose **drop** lane is full or shut (with stand-by and store-elsewhere) | deep 9,499 → 5,992 s (−37%), drive-throughs −19%, unserved 293 → 233, stall 85 → 42 s, moves −0.6%, shipments −1.4%, dock wait 20.6 → 20.2% | Regional 4: drive-throughs 284 → 351, one-blocks-many 209 → 369 s (6 seeds: deep 341 → 474 s); Southfield 10: moves −2.8% (6 seeds −4.9%, shipments −5.1%); Eastport: drive-throughs 63 → 86, stall 33 → 81 s | EXPERIMENT REVERTED, left out on Andrew's word (committed `529d47d`, reverted `6607f64`; measured before the own-door fix, so it would need measuring again with it) |
| D3. As D, only when a forklift already queues at the drop lane | deep −12%, unserved +5%, one-blocks-many +14% | small gains; Eastport one-blocks-many 40 → 62 s | EXPERIMENT REVERTED |
| D5. As D, only when two or more forklifts are free | deep −18%, unserved +1% | Regional 4 deep +11%; Southfield 10 moves −2.8% | EXPERIMENT REVERTED |

The brief's Regional-10 backlog gates (unserved toward 263, docked waiting toward 17–19%) are **not met** by the final
code; only D (unserved) and the eased-everywhere admission variants (both) reach them, at the costs above. The reason
no fairness or priority rule helps is in C.1: the scarce thing is lane capacity, not forklift attention.

A bug found on the way and fixed in D before it was measured: a re-slot move held at its drop lane would have lost its
fixed slot and never started again (it keeps it; `tests/destination.test.ts` in `529d47d`).

### C.4 The final code against 1.10.0

Kept: stand-by spots and store-elsewhere (`220a6cc`), the own-door rule (`4ba8acb`), an idle forklift holding a lane
drives out (`24806c7`) and the finished-job fix (`e46814d`, below). 18 seeds × 10 game h:

| scenario | moves/h | ship/h | on time % | drive-thr | s through | s deep | wait p95/p99 | stall | 1-blocks-many | unserved | held p95/max (gm) | list p95/max (gm) | starved | dock wait % | dwell p50/p95 | sort full % | viol |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| regional-10fl (r10) | 33.2 → 32.7 | 2.96 → 2.99 | 71.1 → 71.6 | 3618 → 3934 | 10484 → 11559 | 9499 → 8531 | 13.5/21.2 → 13.7/21.9 | 85 → 55 | 1669 → 1730 | 293 → 301 | 45.3/161.8 → 48.8/174.3 | 55.8/166.9 → 58.6/182.4 | 6 → 3 | 20.6 → 20.4 | 19/74.7 → 17/76.8 | 69.7 → 70 | 0 |
| regional (reg) | 29.8 | 2.72 → 2.74 | 74.4 → 73.1 | 284 → 305 | 763 → 798 | 1045 → 1035 | 12.5/18.0 → 12.6/17.7 | 96 → 89 | 209 → 179 | 186 → 196 | 19.8/38.8 → 19/64.8 | 72.1/207.8 → 72/170 | 696 → 722 | 42.6 → 42.3 | 23/83.8 → 23.5/82 | 85.7 → 85.5 | 0 |
| southfield-4fl (sf4) | 21.4 → 21.5 | 3.53 | 97.6 → 97.5 | 121 → 134 | 326 → 374 | 350 → 364 | 10.6/13.6 → 10.7/14.1 | 64 → 76 | 64 → 52 | 46 | 11.5/35 → 10.7/33.3 | 24.8/44.2 → 25.4/65.7 | 3 → 2 | 8.0 → 8.1 | 11.2/26.8 → 11.3/27.3 | 0 | 0 |
| southfield-max (sfmax) | 28.9 → 28.7 | 3.75 → 3.73 | 93.0 → 93.1 | 1504 → 1573 | 4093 → 4386 | 2490 → 2593 | 12.2/18.6 → 12.3/19.3 | 76 → 112 | 524 → 400 | 136 → 129 | 25.3/59 → 20.7/84.5 | 42.6/98.9 → 42.7/114.2 | 4 | 4.0 → 3.7 | 17.7/52.3 → 17.7/50.8 | 0 | 0 |
| eastport (east) | 25.4 → 25.3 | 2.73 → 2.72 | 87.8 → 88.1 | 63 → 59 | 178 → 171 | 271 → 256 | 12.1/15.8 → 12.0/15.7 | 33 → 63 | 40 → 32 | 177 → 171 | 14.3/33.2 → 13.3/37 | 70.9/185.1 | 829 → 836 | 40.5 → 41.2 | 12.8/51 → 12.8/52 | 80.4 → 80.3 | 0 |

The same at 6 seeds across all twelve scenarios:

| scenario | moves/h | ship/h | on time % | drive-thr | s through | s deep | wait p95/p99 | stall | 1-blocks-many | unserved | held p95/max (gm) | list p95/max (gm) | starved | dock wait % | dwell p50/p95 | sort full % | viol |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| southfield (all6) | 19.6 | 3.48 | 94.3 | 2 | 4 | 12 | 10.3/12.5 | 15 | 0 | 35 | 9.7/16.5 | 52.8/93.2 | 163 → 165 | 33.6 | 15.3/39.8 | 0 | 0 |
| southfield-4fl (all6) | 21.8 → 21.9 | 3.58 | 94.9 | 30 → 45 | 82 → 126 | 100 → 130 | 10.7/14.1 → 11.1/14.7 | 23 → 24 | 1 → 25 | 11 → 13 | 13.3/35 → 11.7/25.2 | 25.8/44.2 → 26.6/65.7 | 0 → 1 | 7.4 → 6.9 | 11/30.8 → 10.8/30.8 | 0 | 0 |
| southfield-cold (all6) | 24.0 → 24.2 | 3.43 | 90.8 → 88.3 | 15 → 10 | 46 → 31 | 47 → 55 | 10.3/13.0 → 10.3/13.2 | 19 | 17 → 0 | 97 → 102 | 13/24.2 → 11/24.2 | 70.8/107.1 → 75.1/108.2 | 263 → 281 | 27.1 → 26.2 | 21.3/51.8 → 21.8/49 | 0 | 0 |
| southfield-max (all6) | 30.4 → 29.9 | 3.72 → 3.63 | 92.8 → 91.7 | 529 → 582 | 1435 → 1648 | 886 → 978 | 11.9/18.2 → 12.5/19.7 | 76 → 112 | 200 → 167 | 59 → 64 | 24.8/42.5 → 20.5/42.8 | 41.1/77.3 → 40.2/91.6 | 4 → 0 | 5.3 → 3.9 | 18.7/51 → 20.2/50.3 | 0 | 0 |
| eastport (all6) | 25.3 | 2.63 | 90.5 | 14 | 33 | 68 | 11.7/15.6 → 11.6/15.6 | 30 | 8 | 50 → 49 | 15/29.2 → 13.3/29.2 | 77.5/165.2 → 76.9/165.2 | 281 | 41.8 | 13.8/54.3 | 81.3 | 0 |
| regional (all6) | 29.9 → 30.3 | 2.68 → 2.75 | 70.2 → 70.9 | 93 → 89 | 246 → 238 | 341 → 344 | 12.2/17.1 → 12.5/17.6 | 52 → 87 | 98 → 81 | 65 → 61 | 20.3/35.7 → 18.5/37.2 | 76.9/182.7 → 74.2/149.1 | 275 → 255 | 42.5 → 41.1 | 24/92.8 → 24/96.3 | 89 → 88.4 | 0 |
| regional-10fl (all6) | 32.8 → 32.3 | 2.95 | 70.6 → 71.8 | 1071 → 1361 | 3121 → 3957 | 3097 → 2754 | 13.4/20.9 → 13.7/21.9 | 50 → 54 | 453 → 469 | 98 → 116 | 51/161.8 → 54.3/174.3 | 58.8/166.9 → 63/182.4 | 4 → 3 | 19.9 → 22.0 | 16.8/81 → 13.5/89 | 68.8 → 69.4 | 0 |
| staged-breakdowns (all6) | 21.8 | 3.58 | 97.2 → 95.3 | 91 → 103 | 259 → 281 | 181 → 188 | 12.2/15.1 → 12.2/15.0 | 29 → 74 | 141 → 128 | 12 → 8 | 14/40.7 → 13.5/36 | 31.2/52.1 → 32.6/55.8 | 7 → 4 | 7.7 → 9.6 | 11.2/31.8 → 12/33.2 | 0 | 0 |
| staged-held-by-mouth (all6) | 21.9 | 3.58 → 3.55 | 96.3 → 95.8 | 52 → 67 | 144 → 194 | 117 → 189 | 11.1/15.1 → 11.4/15.9 | 33 | 24 → 36 | 16 → 17 | 13.2/29.5 → 12.5/30.2 | 26.8/56.2 → 27.2/57.4 | 5 → 0 | 6.1 → 6.0 | 11.8/27.8 → 12/30.7 | 0 | 0 |
| staged-reload (all6) | 21.8 → 21.9 | 3.58 | 94.9 | 30 → 45 | 82 → 126 | 100 → 130 | 10.7/14.1 → 11.1/14.7 | 23 → 24 | 1 → 25 | 11 → 13 | 13.3/35 → 11.7/25.2 | 25.8/44.2 → 26.6/65.7 | 0 → 1 | 7.4 → 6.9 | 11/30.8 → 10.8/30.8 | 0 | 0 |
| staged-chargers (all6) | 21.1 → 21.0 | 3.55 → 3.57 | 97.2 → 97.7 | 62 → 45 | 189 → 133 | 192 → 131 | 11.4/14.6 → 11.4/15.2 | 31 → 33 | 76 → 26 | 16 → 18 | 12/34.3 → 13.5/29.2 | 26.3/48.9 → 25.7/48 | 0 | 7.9 | 12.7/30.8 → 12.3/28 | 0 | 0 |
| staged-crew (all6) | 19.3 | 3.50 | 97.6 → 97.1 | 6 | 13 | 68 | 9.9/12.2 → 10.0/12.2 | 23 | 0 | 37 → 26 | 8.2/14.5 → 7/14.5 | 42.4/85.3 | 99 → 96 | 25.5 → 25.2 | 13.8/35.7 → 13.7/35 | 0 | 0 |

- Two idle forklifts on one spot (6-seed breakdown of deep overlap by how it happens): 438 s → 0.
- Deep overlap left at Regional 10, by how: forklifts held up inside each other between junctions, one driving into one
  queueing or held up between junctions, both standing held up/queueing: rings between junctions (the 1.10 report's
  backlog item 2), not touched here.
- **Costs against 1.10.0, all from the own-door rule** (it gives some of 1.10's traffic gains back, as the 1.9 rule
  had them): at 18 seeds Regional 10 drive-throughs +8.7% (3,618 → 3,934; the brief's line is 5%) while deep overlap
  falls 10% and the longest stall 85 → 55 s; Regional 4 +7% and Southfield 4 +11% drive-throughs; Southfield 10 +4.6%
  with its longest stall 76 → 112 s and pallet moves −0.7%. At 6 seeds Regional 10 drive-throughs +27% and docked-truck
  waiting 19.9 → 22.0%, Southfield 10 shipments −2.4%, the held-by-mouth case deep 117 → 189 s and the cold store on
  time −2.5 points; staged chargers improve (deep −32%). **Approved by Andrew** (19 October, "Keep") as a trade-off: the gain is a grown
  site no longer losing its reputation in an evening (E).
- **A bug found by the new longest-job diagnostic and fixed (`e46814d`):** a forklift that broke down after setting
  its pallet down, on its way out of the lane, put its finished job back in the list. In the staged-breakdowns
  scenario (seed 24757) an unload for a truck that had already left then waited 323 game minutes, to the end of the
  run; a put-away in the same position would have sent a forklift to fetch a pallet from a slot it had already left.
  The list now drops a waiting job whose pallet is no longer where the job picks it up and not aboard a forklift. The
  longest wait in that scenario is back to 56 game minutes (1.10.0: 52). It is older than this pass (the same path
  exists in 1.10.0; its seeds just did not hit it).
- `npm.cmd run sim:soak -- 240 buyForklift,extraDock` on the final code: 0 stuck reports, on time 98.2%, cash $135k.
- Invariant violations: 0 in every run of every scenario, before and after and in every experiment.

## D. Intel GPU memory and the HUD refresh

**Set-up (all runs):** `node scripts/desktop-session.mjs 10 balanced <speed> --size=1920x1080 --save=<busy save>
[--keys=v] [--hud-ms=250] [--hide-hud] [--no-blur] -- --use-adapter-luid=0,84087 [switch]` on 1.10.0's build plus the bench hook (a copy of
5aea9f1 with `HUD_REFRESH_MS` and the session flags; nothing else changed), on this PC's Intel Graphics (driver
32.0.101.5869, ANGLE on Direct3D 11, memory shared with 63 GB of RAM: **not** the 8 GB laptop the release gate asks
about). The same busy Southfield bench save (day 2, 4 forklifts, 85 pallets, 5 trucks), Balanced, 1× unless marked,
labels Smart, camera still, vsync at the display's 60 Hz, the window without focus. 10 minutes each, a sample every
30 s; "slope" is a least-squares fit from 60 s to the end. "Page open" is `--keys=v` (the management page). The
refresh A/B was interleaved (open 120, open 250, closed 120, closed 250, then again) so slow drift hits both sides;
the paused, HUD-hidden, no-blur, DirectComposition and 8× runs followed.
Some runs overlapped with headless traffic runs and the UI audit (on the RTX); the pairs ran under the same load.
JSON in the thread's scratch folder `memruns\` (not committed).

| Run | HUD refresh | Condition | GPU private first → peak → last (MB) | Slope from 1 min (MB/s) | Trim | JS heap (MB) | fps | p95 / p99 (ms) | Worst (ms) | DOM mutations/s | Lost, errors |
| --- | ---: | --- | --- | ---: | --- | --- | ---: | --- | ---: | ---: | --- |
| o120a | 120 ms | page open | 1122 → 3472 → 3472 | 4.12 | none | 36–60 | 56.0 | 18.1 / 18.6 | 36 | 31.8 | 0, 0 |
| o250a | 250 ms | page open | 1137 → 3788 → 3788 | 4.61 | none | 38–52 | 55.9 | 18.1 / 18.5 | 19 | 23.3 | 0, 0 |
| c120a | 120 ms | page closed | 1008 → 2242 → 2242 | 2.29 | none | 38–65 | 56.0 | 18.1 / 18.5 | 19 | 31.8 | 0, 0 |
| c250a | 250 ms | page closed | 1064 → 2652 → 2652 | 2.80 | none | 39–66 | 55.9 | 18.1 / 18.5 | 19 | 23.4 | 0, 0 |
| o120b | 120 ms | page open | 1170 → 3575 → 3575 | 4.28 | none | 37–63 | 56.1 | 18.2 / 18.6 | 24 | 31.8 | 0, 0 |
| o250b | 250 ms | page open | 1146 → 3798 → 3798 | 4.64 | none | 42–63 | 56.0 | 18.1 / 18.5 | 19 | 23.4 | 0, 0 |
| c120b | 120 ms | page closed | 1017 → 2275 → 2275 | 2.27 | none | 36–64 | 55.8 | 18.1 / 18.5 | 19 | 31.8 | 0, 0 |
| c250b | 250 ms | page closed | 1006 → 2664 → 2664 | 2.82 | none | 36–65 | 55.8 | 18.2 / 18.5 | 88 | 23.3 | 0, 0 |
| p120 | 120 ms | paused (control) | 558 → 605 → 605 | 0.05 | none | 34–58 | 56.3 | 18.2 / 18.5 | 19 | 0 | 0, 0 |
| h120a | 120 ms | HUD hidden, running | 595 → 645 → 636 | −0.02 | none | 38–64 | 56.0 | 18.1 / 18.5 | 20 | 31.8 | 0, 0 |
| h120b | 120 ms | HUD hidden, running | 590 → 641 → 610 | −0.05 | none | 39–66 | 56.6 | 18.1 / 18.4 | 19 | 31.9 | 0, 0 |
| nbO | 120 ms | page open, no backdrop blur | 1155 → 3358 → 811 | 4.35 | 3358 → 680 at 570 s | 40–63 | 56.7 | 18.1 / 18.3 | 108 | 31.9 | 0, 0 |
| dcO | 120 ms | page open, `--disable-direct-composition` | 656 → 669 → 669 | 0.04 | none | 38–64 | 30.8 | 33.4 / 50.0 | 67 | 28.0 | 0, 0 |
| o120x8 | 120 ms | page open, 8× | 1190 → 3714 → 3714 | 4.31 | none | 38–66 | 56.8 | 18.1 / 18.4 | 19 | 48.8 | 0, 0 |

What it shows:

- **It grows only while HTML is drawn over the running game.** Paused: flat (0.05 MB/s; the HUD does not change).
  Running at 1× with the HUD hidden (nothing of the page painted, while it keeps updating: 31.8 DOM mutation records a
  second, as with it shown): flat (−0.02 and −0.05 MB/s in two runs). Running with the HUD shown: 2.3 MB/s; with the management page open
  4.1–4.3 MB/s (1.8×). One page-open run reached 3.4 GB at 9.5 minutes and was handed back to 0.7 GB in one step, as
  in the 1.10 report.
- **The HUD's refresh interval is not what drives it.** At 250 ms the page changes 27% less (23.3 against 31.8 mutation
  records a second) and the climb is 9–24% *faster* in all four pairs (page open 4.61/4.64 against 4.12/4.28; closed
  2.80/2.82 against 2.29/2.27). EXPERIMENT REVERTED: `HUD_REFRESH_MS` stays 120 ms, so players see no change; the
  hook stays for the laptop check.
- **Not the frosted-glass blur either:** the HUD panels' `backdrop-filter` removed, page open: 4.35 MB/s.
- **Lead: Chromium's DirectComposition path.** Page open with `--disable-direct-composition`: flat (0.04 MB/s), but
  the frame rate halves on this GPU (30.8 fps, p95/p99 33/50 ms, against 56 fps and 18/19 ms). So the memory belongs to
  how Chromium composites the page's layers over the WebGL canvas through DirectComposition on this Intel driver, not to
  the game's own objects. That switch is not a fix (it costs half the frame rate); it narrows where to look.
- Everything else held still: 55.8–56.7 fps under vsync with p95/p99 18.1–18.2/18.3–18.6 ms in every run except the
  DirectComposition one; single worst frames up to 108 ms (the largest at that trim); JS heap 34–66 MB; 0 lost WebGL
  contexts, 0 console errors.
- 8× with the page open: 4.31 MB/s, the same as at 1× (the game's speed does not matter; how much page is on screen does).

**Reading (not proven):** memory the Chromium GPU process takes each frame to composite visible HTML layers over a WebGL
canvas that changes every frame, on the DirectComposition path of this Intel driver, released only at a high-water mark
(about 3.5 GB here). It scales with how much HTML is on screen (a page open doubles it), not with how often it changes.
No game code was changed for it. Next steps, in order: (1) the 8 GB laptop run (REQUIRES HARDWARE; the procedure is in
master-pass-2026-10.md section 9, and `--hide-hud`, `--hud-ms`, `--no-blur` and extra Chromium switches after `--`
let the same conditions be repeated there); (2) Chromium's narrower overlay and compositing switches, each A/B-tested
for memory *and* frame rate on the Intel path; (3) only then an Electron upgrade, with its own compatibility testing.

## E. Career strategies (M4)

`npm.cmd run sim:career -- 120 <seed> 0.85 24 unit defaults <policy>`, 12 seeds (20481, 7, 99, 1, 2, 3, 11, 42, 123, 555,
777, 2026) × 3 policies, all through the site network: `grow network` (grow the first site), `expand` (open Riverside at
level 2) and the new `hybrid` (grow out of the van unit first, then open Riverside). The same player rules, knowledge
and contract limit (85% rush-hour workload) for all three. Logs and `summary.json` in `.cache\review-v110\career-base`
(1.10.0) and `career-final` (this branch).

| Policy | Code | Median net $ (min–max) | Level 3 at (median h) | Level 4 in the run | Lowest cash (median) | Runs below $0 | Reputation below 50 at the end | Median reputation | Median on time |
| --- | --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| grow network | 1.10.0 | 59,308 (37,836–73,042) | 76.4 | 0 of 12 | 3,419 | 0 | 4 of 12 (8–36) | 78.7 | 87.5% |
| grow network | branch | 58,243 (49,765–69,443) | 76.6 | 0 of 12 | 3,962 | 0 | 1 of 12 (39) | 84.9 | 92.9% |
| expand | 1.10.0 | 100,036 (81,791–123,919) | 57.6 | 7 of 12 | 3,610 | 0 | 0 | 89.9 | 94.6% |
| expand | branch | 100,139 (88,890–107,934) | 57.5 | 7 of 12 | 3,572 | 0 | 0 | 84.8 | 92.9% |
| hybrid | 1.10.0 | 90,581 (62,672–98,339) | 78.0 | 0 of 12 | −5,359 | 11 | 0 | 88.5 | 92.9% |
| hybrid | branch | 88,129 (57,250–97,813) | 78.5 | 0 of 12 | −5,744 | 12 | 0 | 89.0 | 92.9% |

For reference, the grow player on 1.9.0 (same 12 seeds): 2 of 12 below 50 (43, 43), median reputation 81.5; on 1.10.0
with the lane admission off: none below 69. So evening dock peaks can hurt a grown single site on any version; 1.10's
admission made it twice as frequent and far deeper (C.2), and the branch brings it back to about 1.9's rate.

- **Expanding at level 2 still wins for the bot, on every seed** (+72% median net over growing on the branch, +69% on
  1.10.0). It never ran out of cash (lowest $1.7–4.0k), so the advantage is not paid for in liquidity. Growing Southfield to a size-2 warehouse alone costs
  $24,000; Riverside opens for $30,000 at that size with 4 docks, 6 rack lines and 3 forklifts, and in the expand runs
  it out-earns Southfield (seed 7 on 1.10.0: $134k against $92k). That is a design value, not a defect found in the
  code: a balance hypothesis for the playtest, not changed here.
- Spreading the same contracts over two sites also avoids the evening dock peaks that hurt the grown single site
  (the expand player never fell below 59 reputation on 1.10.0 or 61 on the branch).
- Hybrid (grow first, then open the second site) goes into the credit line in 11–12 of 12 runs (lowest cash median
  about −$5k), opens Riverside at 58–79 h and nets between grow and expand.
- Decision pacing (1.10 method): every run had something new to decide at least every 0.8 game hours.
- Exploit search (XP without cost, duplicated units, sites earning without staff, free upgrades): NOT DONE beyond
  reading these runs' logs, which showed nothing of the kind.

Human playtest questions for this: see `docs/steam/playtest-plan.md` (next business goal and how to afford a site; why
upgrade instead of opening one; whether the workload estimate matched what happened; when a delayed truck felt
controllable; when they felt proud; when they were only waiting).

## F. Player clarity, visuals and sound

**Blocker marker (M5).** `node scripts/world-shots.mjs <out> --save=<bench save> --hud --only=q-…,r-…`: the two
staged views from 4 yaws, further out and with the roof on, before and after (`.cache\review-v110\shots-before`,
`shots-after`). Before: in `q-held-selected` (default angle) and `q-yaw3` the forklift at the root of the wait stood in
aisle 2 behind the racks and its amber corners did not show at all; the panel's "Show FL-02" link was the only way to
find it. After: with the roof lifted the corners draw over the racks in front of them (steady, no glow or pulse, same
meshes), and the blocker is findable from the world in all six views; with the roof on nothing is drawn over the roof,
as before. The marker still follows `ui-model/waiting.ts` (the panel and the marker name the same forklift; tests for
a gone cause and an ended wait). Not changed: the FL-01 label can cover part of the blocker at the default angle (the
corners still show around it).

**Discoverability (M6.1).** The roof lifts by itself for the guided shift's unload step and closes again after it; no
step says how to get it back (the toolbar's roof button and the C key exist, and zooming in lifts it in Auto). The
unload step now ends with "The roof lifts while you watch. Press C, or the roof button with the camera controls, to
open it again any time." (the player's own key if moved). Tests: both unload variants name the key, a moved key is
named, other steps unchanged. Skipped tutorials, old saves and reduced motion are unaffected (text only). Whether
players find the roof is NOT VERIFIED (playtest task 12).

**Rebound keys.** With a shortcut moved in Settings → Controls, the camera toolbar's tooltips and accessible names
(reset, whole site, roof, labels, follow) and the right-click hint "Open the roof (C)…" still named the default keys;
they now name the bound key, as the controls help already did.

**Truthful captures (M6.2).** Two careers played by the career bot (`sim:career -- 60|200 20481 0.85 24 unit defaults
grow --save=<file>`; nothing staged or bought with test cash) photographed with `world-shots.mjs` at 1920×1080, High,
RTX 5070 Ti: `.cache\review-v110\shots-mid` (60 h) and `shots-late` (200 h, level 4). Against the reference image (my
reading of real frames, not a measurement): silhouettes of forklifts, trucks, conveyors and the sorter read clearly
at the default zoom with the roof lifted; no floating goods, clipping or scale errors seen; the racks of an earned
late-career site are mostly empty (stock is low against rack capacity), which is a property of the game state, not
of the art; fewer people than the image (no unearned workers added); at the default zoom the roof is on and hides the
floor (hence the hint above). No art, material or lighting was changed. The reference JPEG stays outside the build.

**Sound (M7).** No sound code or level changed. Automated: the existing audio tests pass (falloff, pan by camera yaw,
voices capped and cleaned up, pause keeps only ambience and sky, every sound has a file and credits, loop lengths,
rain under the roof, conveyor loop capped and silent when loads stand); the packaged build's 15 sound files match
`public/audio` (Steam folder check); Sound off and volume 0 give zero master gain, Ambience off mutes the loop bus, and
audio suspends while the window is hidden (`audioService.ts`). Headphones review: **NOT RUN (REQUIRES HUMAN)**, checklist in
`docs/master-pass-2026-10.md` section 6.

**UI audit.** `npx.cmd vite build`, then `node scripts/ui-qa.mjs .cache\review-v110\ui-qa`: 66 screens from 1280×720 to
2560×1440, Compact/Standard/Large, 125% and 150% scaling, decisions over a page, the tutorial: 0 low-contrast texts,
0 HUD overflow, 0 tiny controls. The rest are the kinds 1.10 already had: Compact's 10.8 px text, 2 clipped labels and
3 controls scrolled out of view in long lists. Reading the screenshots by eye at small sizes: NOT RUN.

## G. Tests and gates

| Command | Result |
| --- | --- |
| `npm.cmd ci --offline` (Electron's binary copied from the 1.10 worktree's identical 44.7.0) | PASS |
| `npm.cmd run check` on 1.10.0 | PASS: 623 tests, 19/19 acceptance |
| `npm.cmd run check` on the branch | PASS: 635 tests (12 new: stand-by 3, store-elsewhere 1, a finished job not requeued 1, own-door rule 1, a truck sent away while held 1, equal jobs oldest first 1, marker 1, tutorial 1, 1.9 and 1.10 saves 2), 19/19 |
| `npm.cmd run build` | PASS |
| `npm.cmd run desktop:smoke` | PASS: four launches, WebGL, fonts, every sound, a killed launch's save kept, no network requests |
| Steam folder: `electron-builder --config electron-builder.steam.yml` (output to the scratch folder), `steam-validate.mjs`, `desktop-smoke.mjs --channel steam` | PASS: 19 checks, 1 warning (exe unsigned); Steam-channel smoke passed. Nothing uploaded. |
| `sim:traffic` 5 scenarios × 18 seeds and 12 × 6, before and after, plus 13 experiments | 0 invariant violations anywhere |
| `sim:soak -- 240 buyForklift,extraDock` (final code) | PASS: 0 stuck reports, on time 98.2% |
| `sim:career` 72 runs × 120 game h (12 seeds × 3 policies, 1.10.0 and final), 36 for the admission variants, 4 on 1.9.0, 2 for saves | no stuck yard, no game over |
| `desktop-session.mjs`, Intel GPU | section D |
| `world-shots.mjs` (39 frames: 12 marker views before and after, 15 of the two earned careers) | section F |
| `ui-qa.mjs` | section F |
| `desktop:win` installer | SKIPPED: nothing is released |
| Human playtest, headphones, Steam client | NOT RUN — REQUIRES HUMAN |
| 8 GB integrated-GPU laptop | NOT RUN — REQUIRES HARDWARE |

**Saves.** No new save field. The 1.9.0 and 1.10.0 fixtures (made with those releases' own code) load with every
forklift where it was saved and play on with no broken invariant; the 1.4.0 fixture still loads; a 1.9-shaped save
without `Task.heldBy` still loads (existing test). Determinism: the existing 1x/8x tick-for-tick test passes, and every
re-run of the same code on the same seeds gave identical numbers.

## H. Trade-offs, limitations and what is next

**Experiments that failed (kept in history or in this log only):** list-age priority (A), a 3-forklift sorting area
(C) and the two gentler drop-lane holds (D3, D5), table C.3; easing docked-truck work in every lane or easing every dock
lane (C.2: they cured the reputation collapse too, at three times the traffic cost); capping the own-door rule at three
forklifts (no measurable difference, so not kept); the stand-by rule that also moved a lone forklift off the aisle's
dead end (deep −9% but one-blocks-many +33%, stall 85 → 114 s); and, for the Intel memory, the 250 ms HUD refresh,
removing the panels' backdrop blur and turning Chromium's DirectComposition off (the last stops the climb but halves the
frame rate) (section D).

**Known limitations:** the backlog targets at Regional 10 are not met (C.3); the own-door rule gives back part of
1.10's traffic gains at the smaller fleets (C.4); the drop-lane hold stays out (Andrew's choice) and would need measuring again with the
own-door rule if it came back; stand-by forklifts still wait on the cross aisle (legally, with room to pull forward) when
every bay and charger is taken; marshalling bays (option B) not built; the diagnostic categories in `traffic.ts` are
heuristics; the career bot is one simple player and its 85% workload limit is not a player's judgement.

**Source files touched:** `src/game/systems/taskSystem.ts`, `src/game/systems/forkliftSystem.ts`, `src/game/render/layers/markers.ts`,
`src/game/render/worldMarkers.ts`, `src/game/render/WorldRenderer.ts` (bench hook only), `src/components/hud/CameraToolbar.tsx`,
`actions.ts`, `LeftStack.tsx`, `tutorialCopy.ts` (new); scripts `traffic.ts`, `career.ts`, `world-shots.mjs`,
`desktop-session.mjs`, `bench/session.mjs`; tests and fixtures as listed. No new dependency, asset or licence; no network
traffic; Electron settings untouched.

**Release blockers (unchanged by this pass):** 8 GB laptop memory run, human playtest, headphones review, Steam-client
install, sound-provenance and AI-disclosure sign-off (docs/steam/release-checklist.md).

**Next three:**

1. **A long-horizon traffic scenario** (high impact, medium effort): the 10-hour traffic scenarios missed 1.10's
   evening collapse that only a grown site over several days shows. A multi-day grown-site scenario (or the career
   runs) belongs in the regression set for any future dispatch change. Evidence: C.2, E.
2. **8 GB laptop memory run, then the compositing lead** (release gate; low effort for whoever has the laptop;
   procedure in master-pass-2026-10.md section 9, with `--hide-hud`, `--hud-ms`, `--no-blur` and Chromium switches after
   `--` to repeat section D there). Then Chromium's narrower overlay and compositing switches on the Intel path, each
   checked for memory and frame rate together.
3. **Playtest with the observer sheet** (high impact, medium effort): the backlog explanations, the amber marker,
   finding the roof, and grow-versus-expand.

