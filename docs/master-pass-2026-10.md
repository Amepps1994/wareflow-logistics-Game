# Post-1.9.0 master pass (October 2026)

The pass after WareFlow 1.9.0, done to the master brief of 18 October 2026: busy-site forklift traffic first, then
whether the player can tell why things wait, progression, the Intel GPU memory climb, one visual refinement, sound,
and the plans for the checks only people can do. What 1.9.0 did before any change is in
[master-pass-2026-10-baseline.md](master-pass-2026-10-baseline.md).

**Result: an engineering pass with public release validation still open.** No human playtest, headphones review,
8 GB laptop run or Steam-client install happened; each is marked NOT RUN below with what it needs.

## 1. Baseline and branch

- Started from GitHub main `b43eedd` (the 1.9.0 release, package 1.9.0), fetched and checked first. The main checkout
  (on `release-fixes-1.4.0`) was clean and was left alone, as were every other worktree and the installed game.
- Work branch `claude/project-thread-o70rsc` in a new worktree, `.worktrees\master-1.9`, off `b43eedd`. Nothing is
  pushed; no pull request, tag, version bump or release. The version is still 1.9.0.
- Before-measurements ran on a pristine copy of `b43eedd` (`git archive`, in the session's scratch folder), with the
  measuring scripts copied in so both sides were measured the same way.
- PC: Core Ultra 7 270K Plus, 63.4 GB RAM, Windows 11 Pro 10.0.26300, RTX 5070 Ti and Intel Graphics (driver
  32.0.101.5869), 3840×2160 display; Electron 44.7.0 (Chromium 152), Node 26.11.1, PowerShell 7.6.7.

## 2. Implemented

Commits on the branch, oldest first (each themed, each reviewable alone):

1. **Traffic check instrumentation** (`d15e258`, `scripts/traffic.ts`): `diag` breaks deep overlaps down by how they
   happen and where, and drive-throughs by the waits in each ring and where they stood; exact scenario lists
   (`=a,b`); two new staged scenarios, charger queues and a crew shortage across a shift change.
2. **Dispatch admission, broken-down lanes, charger bays** (`69b2754`):
   - `src/game/systems/taskSystem.ts`: `LANE_ADMIT` (2), `laneClaims`, `plannedLanes`, `crowdedLane`, `holdBack`. A job
     does not start while its pick-up lane, or for a delivery bound for the sorting area the sorting area, already has
     two forklifts in it or with it ahead in their plans. It waits in the list with `Task.heldBy` and a reason, and
     the forklift takes other work. A lane with a forklift broken down in it (more than 6 s of repair left) counts as
     shut. A player's own order keeps the 1.9 rule (held only while one is inside and one queueing).
   - `src/game/systems/forkliftSystem.ts`: a forklift queueing for a shut lane with no pallet aboard hands its job back
     (`acquire` step); `bayTaken`, `chargerOpen`, `freeCharger(ctx, f)`: a charger bay with a forklift standing in it
     is not free, booked or not. `src/game/simulation/commands/forklifts.ts`: the player's charge order checks the bay
     before interrupting anything, and says why it refuses.
   - `src/types/game.ts`: `Task.heldBy?` (optional; saves without it load and are judged afresh within a fifth of a
     second).
   - `tests/admission.test.ts` (8 tests: claims, three jobs for one aisle, the player's order, a shut lane, save and
     reload while held, a 1.9-shaped save, Regional at 1x and 8x tick for tick, the charger bay).
3. **Clarity** (`87d2bce`):
   - `src/game/ui-model/waiting.ts`: the dock panel says which lane its truck's load waits for and why, links the
     forklift in it, and offers the repair while a breakdown card is open, or a conveyor at that door when the lane is
     the sorting area; "the sorting area" is named as such.
   - `src/game/ui-model/views.ts`: Needs attention counts jobs held for a lane apart from jobs waiting for a free
     forklift (it used to offer a forklift for both) and lists them from three on (`HELD_NOTICE`), with no upgrade
     button.
   - `src/game/config/delays.ts`, `src/types/game.ts`, `src/game/systems/dockSystem.ts`: a new delay cause, "Waiting
     for a lane", whose advice names no single upgrade and says another forklift would only wait too.
   - `src/game/ui-model/upgradeImpact.ts`: on a day lost mostly to full lanes the forklift upgrade card warns.
   - `tests/laneWaits.test.ts` (5 tests).
4. **Career check** (`2f12f72`, `scripts/career.ts`): first paid delivery, first contract, revenue/costs/penalties,
   stretches without a new choice (with and without contract offers); an `expand` player that opens the second site at
   level 2, and a `network` mode that runs any policy through the site network as the game does.
5. **Memory check tooling** (`fc7237a`, `scripts/desktop-session.mjs`, `scripts/bench/session.mjs`,
   `scripts/bench-save.ts`): `--save`, `--settings`, `--keys`, `--orbit`; p95/p99 frame times and WebGL uploads and
   object counts per sample; a small-site save.
6. **What holds a selection up, in the world** (`5d22a0b`): `src/game/render/worldMarkers.ts` `causeOf`,
   `src/game/render/layers/markers.ts` `cause`, `causeDots`: with a waiting forklift or a dock selected, steady amber
   brackets on the forklift at the root of the wait (the one its panel names) and an amber dotted line to it, drawn
   over the route where the two run together. No pulse or flash. `tests/causeMarker.test.ts`. Two staged views in
   `scripts/world-shots.mjs` (`q-held-selected`, `r-dock-waits`).
7. **Docs**: this report, the baseline, the traffic audit's section 8, `docs/steam/playtest-plan.md`,
   `docs/steam/playtest-observer-notes.md` (new), `docs/steam/performance-matrix.md`.

Tried, measured and taken out again (each A/B against the same seeds; details in section 4):

| Change | Why it went |
| --- | --- |
| Pull up short of an idle forklift at the end of the aisle | never applied: the one behind stops inside a junction box |
| A queueing forklift moves along for one backing out of a parking bay | mixed: fewer deep overlaps at 10 forklifts, more drive-throughs (+19%) and one-blocks-many (+45%) |
| An idle forklift at the end of the aisle turns round to make way | mixed: deep −16% at 10 forklifts, drive-throughs +15%, 8-forklift Southfield −3% moves, held-by-mouth worse |
| Pallets upload only the instances that changed | GPU process climb unchanged (2.3 → 2.4 MB/s, 10-minute Intel runs) while buffer uploads fell 36 → 14 MB/s |

## 3. Not implemented / requires human review

- **Human playtest: NOT RUN.** The protocol, tasks, checkpoints and an observer sheet are ready
  (`docs/steam/playtest-plan.md`, `docs/steam/playtest-observer-notes.md`); no player has seen this build.
- **Headphones listening review: NOT RUN.** Checklist in section 6. No gain was changed: nothing objective called for
  it.
- **8 GB laptop memory run: NOT RUN.** No such laptop here; the procedure is in section 9 and the minimum
  specification stays provisional.
- **Steam-client install, packaged installer: NOT RUN.** No Steam App ID or test branch exists; no installer was built.
- **Software-renderer re-benchmark:** the software renderer was measured for memory (flat) and frame rate in the series (10.8 fps on Balanced at 1080p, a 100 ms frame time); the 1.8 report's Low figures stand.
- **A holding area for spare forklifts** (Option B of the brief): not built. Regional has 8 off-aisle places (5 bays,
  3 chargers) for up to 10 forklifts; two idle ones can still stand on one spot at the east end of the aisle. It needs a
  layout change (new bays, picking, rendering, saves) and was left for a decision.
- **A second visual refinement:** not made. The candidates looked at (a dock light for "waiting" versus "being worked",
  roller and pallet animation) either duplicate the existing amber pin and dock lamp or were not supported by the
  screenshots; see section 6.
- **A new progression mechanic:** not built. The career runs show no long passive stretches (section 4); the
  expand-at-level-2 finding goes to the playtest instead of a rebalance.

## 4. Measurements

### Traffic (18 seeds × 10 game hours; seeds 1000 + k·7919)

`npm.cmd run sim:traffic -- =<scenario> 18 60 --json=…` on 1.9.0 and on the branch. Drive-throughs are counts; time
columns are seconds summed over the seeds; "unserved" is jobs waiting 10+ game minutes when a run ends; "dock wait"
the share of docked-truck time spent waiting.

| Scenario | moves/h | shipments/h | drive-throughs | s through | s overlapping | s deep | wait p95 | wait p99 | longest stall | 1-blocks-many | job wait p95 | unserved | dock wait % | violations |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| eastport | 25.4 → 25.4 | 2.73 → 2.73 | 62 → 63 | 186 → 178 | 837 → 729 | 369 → 271 | 12.2 → 12.1 | 16.4 → 15.8 | 90 → 33 | 59 → 40 | 431 → 393 | 163 → 177 | 40 → 41 | 0 → 0 |
| regional-10fl | 30.8 → 33.2 | 2.88 → 2.96 | 8,100 → 3,618 | 25,380 → 10,484 | 30,540 → 18,495 | 17,864 → 9,499 | 18.7 → 13.5 | 34.0 → 21.2 | 127 → 85 | 1,725 → 1,669 | 364 → 309 | 263 → 293 | 17 → 21 | 0 → 0 |
| regional | 29.1 → 29.8 | 2.65 → 2.72 | 504 → 284 | 1,369 → 763 | 3,058 → 2,276 | 1,514 → 1,045 | 14.8 → 12.5 | 24.8 → 18.0 | 100 → 96 | 319 → 209 | 458 → 412 | 139 → 186 | 46 → 43 | 0 → 0 |
| southfield | 18.9 → 19.0 | 3.46 → 3.48 | 4 → 10 | 9 → 30 | 205 → 210 | 66 → 72 | 9.7 → 9.7 | 13.0 → 12.2 | 102 → 15 | 0 → 0 | 281 → 279 | 137 → 126 | 32 → 32 | 0 → 0 |
| southfield-4fl | 21.0 → 21.5 | 3.51 → 3.53 | 167 → 121 | 455 → 326 | 1,002 → 934 | 383 → 350 | 11.5 → 10.6 | 15.2 → 13.6 | 89 → 64 | 70 → 64 | 122 → 123 | 38 → 46 | 8 → 8 | 0 → 0 |
| southfield-cold | 23.9 → 23.8 | 3.60 → 3.56 | 64 → 69 | 207 → 196 | 691 → 615 | 233 → 188 | 11.0 → 10.1 | 14.5 → 13.2 | 98 → 48 | 103 → 59 | 356 → 371 | 270 → 234 | 23 → 24 | 0 → 0 |
| southfield-max | 28.6 → 28.9 | 3.73 → 3.75 | 2,129 → 1,504 | 5,974 → 4,093 | 7,185 → 5,561 | 3,267 → 2,490 | 13.2 → 12.2 | 21.4 → 18.6 | 74 → 76 | 681 → 524 | 254 → 236 | 130 → 136 | 4 → 4 | 0 → 0 |
| staged-breakdowns | 21.1 → 21.1 | 3.53 → 3.54 | 339 → 259 | 957 → 766 | 1,441 → 1,321 | 657 → 626 | 12.2 → 12.2 | 17.1 → 15.0 | 90 → 77 | 427 → 406 | 149 → 131 | 42 → 50 | 9 → 8 | 0 → 0 |
| staged-chargers | 20.8 → 20.9 | 3.51 → 3.53 | 174 → 165 | 498 → 458 | 1,256 → 1,076 | 614 → 432 | 12.0 → 11.1 | 15.9 → 15.0 | 92 → 68 | 154 → 151 | 131 → 127 | 33 → 39 | 7 → 9 | 0 → 0 |
| staged-crew | 18.8 → 18.8 | 3.40 → 3.40 | 22 → 20 | 64 → 56 | 264 → 263 | 122 → 125 | 10.1 → 9.9 | 12.3 → 12.2 | 90 → 23 | 0 → 0 | 259 → 255 | 146 → 145 | 28 → 28 | 0 → 0 |
| staged-held-by-mouth | 21.0 → 21.4 | 3.48 → 3.49 | 236 → 152 | 617 → 415 | 1,106 → 977 | 422 → 366 | 11.5 → 10.9 | 16.2 → 14.2 | 105 → 73 | 111 → 51 | 131 → 121 | 54 → 33 | 8 → 8 | 0 → 0 |
| staged-reload | 21.0 → 21.5 | 3.51 → 3.53 | 167 → 121 | 455 → 326 | 1,002 → 934 | 383 → 350 | 11.5 → 10.6 | 15.2 → 13.6 | 89 → 64 | 70 → 64 | 122 → 123 | 38 → 46 | 8 → 8 | 0 → 0 |

Against the brief's gates for Regional:

| | Regional, 4 forklifts | Regional, 10 forklifts | Gate |
| --- | ---: | ---: | --- |
| Drive-throughs | 504 → 284 (−44%) | 8,100 → 3,618 (−55%) | −20%: met |
| Seconds deeper than 0.3 m | 1,514 → 1,045 (−31%) | 17,864 → 9,499 (−47%) | −30%: met |
| Pallet moves an hour | 29.1 → 29.8 (+2.4%) | 30.8 → 33.2 (+7.8%) | within 5%: met |
| Wait p95 / p99 (s) | 14.8 → 12.5 / 24.8 → 18.0 | 18.7 → 13.5 / 34.0 → 21.2 | not worse: met |
| Longest stall (s) | 100 → 96 | 127 → 85 | not worse: met |
| Jobs unserved at the end | 139 → 186 (+34%) | 263 → 293 (+11%) | **worse** |
| Docked-truck time waiting | 46% → 43% | 17% → 21% | **worse at 10** |

The two that got worse have one cause: jobs for a full lane now wait in the list instead of in a queue on the cross
aisle. More of them are still waiting when a run ends, and a truck whose unload waits for the sorting area stands at
its door while the forklift does other work; shipments an hour still rose (2.65 → 2.72 and 2.88 → 2.96). Elsewhere:
pallet moves an hour within 0.5% of 1.9.0 or better in all twelve scenarios (the cold room −0.4%, shipments −1.1%);
2-forklift Southfield had 4 → 10 drive-throughs and 66 → 72 s deep (small numbers, worse); invariant violations 0
everywhere. The same at 6 seeds (`everything 6 60`):

| Scenario | moves/h | shipments/h | drive-throughs | s through | s overlapping | s deep | wait p95 | wait p99 | longest stall | 1-blocks-many | job wait p95 | unserved | dock wait % | violations |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| eastport | 25.3 → 25.3 | 2.55 → 2.63 | 12 → 14 | 38 → 33 | 220 → 205 | 73 → 68 | 11.8 → 11.7 | 15.3 → 15.6 | 31 → 30 | 4 → 8 | 463 → 447 | 50 → 50 | 43 → 42 | 0 → 0 |
| regional-10fl | 30.7 → 32.8 | 2.80 → 2.95 | 2,712 → 1,071 | 8,518 → 3,121 | 9,715 → 5,872 | 5,525 → 3,097 | 18.4 → 13.4 | 33.3 → 20.9 | 112 → 50 | 529 → 453 | 400 → 334 | 111 → 98 | 16 → 20 | 0 → 0 |
| regional | 29.5 → 29.9 | 2.73 → 2.68 | 162 → 93 | 422 → 246 | 1,046 → 785 | 538 → 341 | 15.0 → 12.2 | 26.0 → 17.1 | 66 → 52 | 107 → 98 | 469 → 461 | 54 → 65 | 44 → 43 | 0 → 0 |
| southfield-4fl | 21.8 → 21.8 | 3.52 → 3.58 | 54 → 30 | 158 → 82 | 336 → 296 | 99 → 100 | 11.6 → 10.7 | 15.8 → 14.1 | 76 → 23 | 20 → 1 | 142 → 135 | 16 → 11 | 7 → 7 | 0 → 0 |
| southfield | 19.4 → 19.6 | 3.45 → 3.48 | 2 → 2 | 4 → 4 | 58 → 55 | 14 → 12 | 10.3 → 10.3 | 13.1 → 12.5 | 99 → 15 | 0 → 0 | 288 → 287 | 42 → 35 | 32 → 34 | 0 → 0 |
| southfield-cold | 24.3 → 24.0 | 3.60 → 3.43 | 14 → 15 | 45 → 46 | 240 → 179 | 63 → 47 | 11.0 → 10.3 | 14.4 → 13.0 | 76 → 19 | 17 → 17 | 374 → 405 | 97 → 97 | 25 → 27 | 0 → 0 |
| southfield-max | 29.4 → 30.4 | 3.53 → 3.72 | 748 → 529 | 2,118 → 1,435 | 2,389 → 1,939 | 1,035 → 886 | 13.0 → 11.9 | 21.2 → 18.2 | 46 → 76 | 270 → 200 | 257 → 226 | 56 → 59 | 5 → 5 | 0 → 0 |
| staged-breakdowns | 21.6 → 21.8 | 3.57 → 3.58 | 115 → 91 | 324 → 259 | 556 → 417 | 209 → 181 | 12.2 → 12.2 | 17.7 → 15.1 | 48 → 29 | 131 → 141 | 170 → 164 | 22 → 12 | 8 → 8 | 0 → 0 |
| staged-chargers | 21.1 → 21.1 | 3.55 → 3.55 | 59 → 62 | 162 → 189 | 411 → 439 | 221 → 192 | 12.2 → 11.4 | 16.0 → 14.6 | 71 → 31 | 53 → 76 | 142 → 139 | 17 → 16 | 6 → 8 | 0 → 0 |
| staged-crew | 19.3 → 19.3 | 3.50 → 3.50 | 6 → 6 | 13 → 13 | 111 → 111 | 68 → 68 | 9.9 → 9.9 | 12.2 → 12.2 | 23 → 23 | 0 → 0 | 249 → 249 | 37 → 37 | 26 → 26 | 0 → 0 |
| staged-held-by-mouth | 21.5 → 22.0 | 3.62 → 3.58 | 79 → 52 | 202 → 144 | 463 → 376 | 223 → 117 | 11.6 → 11.1 | 15.4 → 15.1 | 94 → 33 | 27 → 24 | 154 → 141 | 22 → 16 | 7 → 6 | 0 → 0 |
| staged-reload | 21.8 → 21.8 | 3.52 → 3.58 | 54 → 30 | 158 → 82 | 336 → 296 | 99 → 100 | 11.6 → 10.7 | 15.8 → 14.1 | 76 → 23 | 20 → 1 | 142 → 135 | 16 → 11 | 7 → 7 | 0 → 0 |

What the drive-throughs at Regional with 10 forklifts were, and where (`diag`, 6 seeds, 1.9.0 → branch): rings of two
forklifts each held up behind the other 504 → 217 (the commonest kind before and after); by place, the stretch by the parking bays and the sorting area's queue 625 → 254, the stretch west of aisle 3 351 → 174, the east end 278 → 59. Of the deep overlap left (3,097 s), the largest parts are two forklifts held up inside each other (583 s), one driving into one queueing or held up between junctions (959 s), and two idle forklifts on one spot at the east end (438 s, unchanged: priority 2).

### Career (120 game hours, small van unit, events on their defaults; seeds 20481, 7, 99)

`npm.cmd run sim:career -- 120 <seed> 0.85 24 unit defaults [grow network | expand]`. "Net" is revenue less costs
(wages included) and penalties over the whole run, all sites.

| Seed | Policy | Level 2 | Level 3 | Level 4 | Second site | Net $ | Cash at end | Reputation | On-time (first site) |
| --- | --- | ---: | ---: | ---: | --- | ---: | ---: | ---: | ---: |
| 20481 | grow (as 1.9, simulation alone) | 31.1 h | 83.9 h | — | affordable 31.1 h, not opened | 51,510 | 7,510 | 73.6 | 92.9% |
| 7 | grow | 29.9 h | 89.6 h | — | affordable 36.9 h | 51,842 | 7,842 | 86.6 | 94.6% |
| 99 | grow | 30.4 h | 88.8 h | — | affordable 46.6 h | 49,241 | 5,241 | 76.5 | 87.5% |
| 20481 | grow, network | 29.8 h | 81.4 h | — | affordable 29.8 h | 59,115 | 9,865 | 79.9 | 85.7% |
| 7 | grow, network | 29.8 h | 77.8 h | — | affordable 29.8 h | 59,598 | 13,398 | 54.5 | 87.5% |
| 99 | grow, network | 30.2 h | 75.7 h | — | affordable 30.2 h | 60,517 | 16,517 | 91.8 | 98.2% |
| 20481 | expand | 29.8 h | 57.8 h | 119.2 h | opened 29.8 h | 98,838 | 5,938 | 88.7 | 92.9% |
| 7 | expand | 29.8 h | 56.0 h | 115.1 h | opened 29.8 h | 107,472 | 4,372 | 90.4 | 91.1% |
| 99 | expand | 30.2 h | 56.4 h | 116.6 h | opened 30.2 h | 111,301 | 7,651 | 81.2 | 94.6% |

(The first three rows' "net" is the first site's revenue less costs and penalties.) Every run: first paid delivery at
0.2 game h, first contract signed at 1.7 h, first profitable day is day 1. A `save` player was identical to `grow`:
the cash for the second site arrives at or just after level 2 without saving. The traffic changes left 1.9's pacing
as it was (simulation-alone level 2 at 31.1, 29.9, 30.4 h against 1.9.0's 31.1, 30.0, 30.4 h).

**Is expanding at level 2 viable?** For this simple player, clearly: opening the second site as soon as it can (at
30 game hours, about 3 hours at 1x) almost doubles the run's net revenue by 120 hours, reaches level 3 some 20–30
hours sooner and level 4 inside the run. What it gives up: the first site grows later (day 4–5 instead of day 2–3) and
earns a third less (revenue $80–92k against $126–131k), and the cash on hand stays low. Whether players see this, and
whether it makes "grow or expand" a non-choice, is a playtest question, not a rebalance (the brief says not to
rebalance on a bot's choice).

**Passive stretches:** in every run something new to decide came up at least every 0.8 game hours (under 5 minutes
at 1x, under 40 seconds at 8x), counting contract offers or not; no stretch reached 2 game hours. That measures that
choices exist, not that they are interesting, so no new mechanic was built (section 3); the research plan is in
`docs/steam/playtest-plan.md`.

Soak (`npm.cmd run sim:soak -- 240 buyForklift,extraDock`): 0 stuck reports on 1.9.0 and on the branch.

### Intel GPU memory

`node scripts/desktop-session.mjs <min> <quality> <speed> --size=1920x1080 --save=<busy save> [--keys=space | --keys=v | --settings={...} | --orbit] -- --use-adapter-luid=0,84087`,
on this PC's Intel Graphics (driver 32.0.101.5869, ANGLE on Direct3D 11, memory shared with 63 GB of system RAM: not
the 8 GB laptop the release gate asks about), the branch's build, vsync on (the display's 60 Hz), one thing changed
at a time against the reference (Balanced, 1×, the busy Southfield bench save, no page open, labels Smart, camera
still, upscaler Auto, which is an FSR sharpening pass at 100%). "GPU private" is the Chromium GPU process's private
bytes (Windows commit charge for that process, from Electron's getAppMetrics), not video memory the scene
allocated; a sample every 30 s; the rate is a least-squares fit from 1 to 10 minutes. Every run: 0 lost WebGL
contexts, 0 console errors. Runs A and B are the pallet experiment (section 2).

| Run | quality, speed | renderer | GPU private 0.5 → 5 → 10 min (MB) | rate 1–10 min | trim | peak | JS heap | all processes | fps | p95 / p99 ms | worst ms | uploads MB/s (tex+buf) | lost, errors |
| --- | --- | --- | --- | ---: | --- | ---: | --- | --- | --- | --- | ---: | ---: | --- |
| R30-reference | balanced, 1x | Intel | 946 → 1622 → 2322 | 2.50 MB/s | 3497 → 643 at 1260 s  | 3497 | 37–65 MB | 1248 → 1363 MB | 56.7 | 18.1 / 18.5 | 89 | 0.00+36.0 | 0, 0 |
| P-paused | balanced, 1x | Intel | 563 → 602 → 612 | 0.05 MB/s | none | 612 | 34–49 MB | 1053 → 1043 MB | 56.6 | 18.3 / 18.6 | 20 | 0.00+19.0 | 0, 0 |
| H-page-open | balanced, 1x | Intel | 1174 → 2288 → 3553 | 4.22 MB/s | none | 3553 | 37–64 MB | 1481 → 2168 MB | 56.8 | 18.2 / 18.6 | 19 | 0.00+36.0 | 0, 0 |
| L-labels-off | balanced, 1x | Intel | 1050 → 1641 → 2305 | 2.31 MB/s | none | 2305 | 39–62 MB | 1352 → 1786 MB | 56.8 | 18.1 / 18.5 | 19 | 0.00+36.0 | 0, 0 |
| S8-speed-8x | balanced, 8x | Intel | 1087 → 2335 → 935 | 2.83 MB/s | 3459 → 935 at 600 s  | 3459 | 39–64 MB | 1354 → 1238 MB | 56.7 | 18.1 / 18.5 | 89 | 0.01+36.0 | 0, 0 |
| M-camera-moving | balanced, 1x | Intel | 1040 → 1686 → 2446 | 2.60 MB/s | none | 2446 | 37–66 MB | 1379 → 1827 MB | 56.7 | 18.1 / 18.5 | 19 | 0.00+35.9 | 0, 0 |
| QH-high | high, 1x | Intel | 1078 → 1674 → 2403 | 2.41 MB/s | none | 2403 | 39–65 MB | 1412 → 1860 MB | 56.7 | 18.1 / 18.5 | 19 | 0.00+35.9 | 0, 0 |
| QL-low | low, 1x | Intel | 997 → 1607 → 2315 | 2.40 MB/s | none | 2315 | 37–63 MB | 1339 → 1783 MB | 56.7 | 18.1 / 18.5 | 19 | 0.00+35.9 | 0, 0 |
| U-upscaler-off | balanced, 1x | Intel | 997 → 1606 → 2416 | 2.61 MB/s | none | 2416 | 39–66 MB | 1238 → 1749 MB | 56.7 | 18.1 / 18.3 | 19 | 0.00+35.9 | 0, 0 |
| Sm-small-site | balanced, 1x | Intel | 882 → 1536 → 2423 | 2.96 MB/s | none | 2423 | 35–61 MB | 1210 → 1731 MB | 56.7 | 18.1 / 18.3 | 19 | 0.01+35.8 | 0, 0 |
| G-rtx | balanced, 1x | RTX | 412 → 415 → 413 | 0.01 MB/s | none | 419 | 38–65 MB | 677 → 675 MB | 56.7 | 18.2 / 18.5 | 20 | 0.00+35.9 | 0, 0 |
| SW-software | balanced, 1x | software | 260 → 267 → 274 | 0.04 MB/s | none | 275 | 37–74 MB | 858 → 874 MB | 10.8 | 100.1 / 100.1 | 167 | 0.00+6.8 | 0, 0 |
| A-before | balanced, 1x | Intel | 1043 → 1592 → 2284 | 2.31 MB/s | none | 2284 | 38–62 MB | 1381 → 1802 MB | 56.7 | 18.1 / 18.3 | 19 | 0.00+35.9 | 0, 0 |
| B-after | balanced, 1x | Intel | 973 → 1576 → 2294 | 2.42 MB/s | none | 2294 | 38–61 MB | 1230 → 1687 MB | 56.7 | 18.1 / 18.5 | 19 | 0.00+13.7 | 0, 0 |

What it shows:

- **It grows only while the game runs.** Paused, at the same 57 fps and still uploading 19 MB/s of buffers, it is flat
  (0.05 MB/s). On the RTX and in software rendering it is flat whatever the game does. The JS heap stays at 34–74 MB in
  every run: not a JavaScript leak.
- **It is handed back at about 3.5 GB.** In the 30-minute reference it climbed from 0.95 to 3.50 GB in 20.5 minutes
  and fell to 0.64 GB in one step (one 89 ms frame, no lost context), then began climbing again; at 8× it reached
  3.46 GB at 10 minutes and fell the same way. The 20-minute runs of 1.8 and 1.9 ended just before this point, which is
  why they saw no trim. So on this PC it is a sawtooth with a 3.5 GB top, not unbounded; on an 8 GB laptop a 3.5 GB
  top would be most of the memory, which is why the laptop run matters.
- **A management page open makes it about 1.7 times as fast** (2.5 → 4.2 MB/s). With the page closed, the top bar and the notices still
  update about eight times a second while the game runs; a page adds many more changing numbers.
- **The 3D view does not drive it:** labels off, the camera turning, Low or High instead of Balanced, the upscaler
  off, a small new site instead of the busy one: all 2.3–3.0 MB/s, within run-to-run spread. Sending the graphics
  card 60% less buffer data (run B) changed nothing. The earlier finding (docs/steam/performance-matrix.md: a bare
  WebGL page uploading as much leaks nothing) agrees.

Reading (not proven): memory the Chromium GPU process takes for drawing the changing HUD (its raster and compositor
work, which on this driver path lives in that process) and releases only at a high-water mark. Frontend code cannot
promise to fix a driver-side allocator; what the game can do is change less of the page less often. **Not done:** the
next experiment is the HUD's refresh (WorldRenderer.ts bumps the HUD every 120 ms while the game runs): measure 250 ms
against 120 ms with a page open, check the clock, timers and countdowns still read right at 8×, and keep it only if it
halves the climb. Until the 8 GB laptop has been measured the minimum specification stays provisional.

### Frame rate

`node scripts/desktop-bench.mjs ultra,high,balanced,low 12 --save=<busy save>` (vsync off, maximized window on the
3840×2160 display at 150%), 1.9.0 and the branch, each built from its own tree, the same save, one after the other on
this PC (19 October):

| GPU | Setting | 1.9.0 fps (p95 / p99 ms) | Branch fps (p95 / p99 ms) |
| --- | --- | --- | --- |
| RTX 5070 Ti | Ultra | 887 (1.8 / 3.0) | 894 (1.8 / 2.7) |
| RTX 5070 Ti | High | 947 (1.4 / 2.0) | 955 (1.4 / 2.0) |
| RTX 5070 Ti | Balanced | 964 (1.3 / 1.8) | 964 (1.3 / 1.9) |
| RTX 5070 Ti | Low | 1,290 (1.0 / 1.3) | 1,341 (1.0 / 1.3) |
| Intel Graphics | Ultra | 56.6 (34.1 / 36.1) | 56.9 (34.4 / 36.2) |
| Intel Graphics | High | 59.9 (33.5 / 34.6) | 59.2 (33.8 / 34.5) |
| Intel Graphics | Balanced | 79.8 (17.0 / 29.7) | 79.9 (18.6 / 30.0) |
| Intel Graphics | Low | 170.9 (8.5 / 10.4) | 172.5 (8.5 / 10.4) |

No material change, as expected (the render change only draws while a waiting forklift or dock is selected). Both
Intel runs log Chromium's "GPU state invalid after WaitForGetOffsetInRange" once at start-up, on 1.9.0 too (the
adapter switch). At a player's 60 Hz with vsync (the memory runs above) the Intel GPU held 56.6–57.0 fps with a p99 of
18.2–18.6 ms on Low to High at 1080p; software rendering 10.8 fps on Balanced.

## 5. Tests run (all on this PC, 18 October 2026)

| Command | Result |
| --- | --- |
| `npm.cmd ci` (Electron's binary copied from the next-phase worktree's identical 44.7.0) | PASS |
| `npm.cmd run check` on 1.9.0 (typecheck, lint, unit tests, acceptance) | PASS: 608 tests, 19/19 |
| `npm.cmd run check` on the branch | PASS: 623 tests (15 new: `admission`, `laneWaits`, `causeMarker`), 19/19 acceptance |
| `npm.cmd run build` | PASS (typecheck and Vite build) |
| `npm.cmd run desktop:smoke` | PASS: four launches, WebGL, fonts, every sound, the bridge, a killed launch's save kept, no network requests |
| `npm.cmd run sim:traffic -- =<each of 12 scenarios> 6 60` and `… 18 60`, both trees | PASS: 0 invariant violations in every scenario and seed; tables in section 4 |
| `npm.cmd run sim:traffic -- =regional-10fl 6 60 diag verbose`, both trees | diagnostic only |
| Ablation: each traffic change switched off in turn, 10 scenarios × 6 seeds | evidence for keeping three changes and dropping three |
| `npm.cmd run sim:career -- 120 <20481, 7, 99> 0.85 24 unit defaults [save \| grow network \| expand]` (grow and save on both trees, the network runs on the branch) | PASS: no stuck yard, no game over; table in section 4 |
| `npm.cmd run sim:soak -- 240 buyForklift,extraDock`, both trees | PASS: 0 stuck reports |
| `node scripts/desktop-session.mjs …` (14 runs, 10–30 min each, Intel, RTX and software) | 0 lost contexts, 0 console errors; section 4 |
| `node scripts/desktop-bench.mjs ultra,high,balanced,low 12 --save=…`, RTX and Intel, both trees | section 4 |
| `node scripts/ui-qa.mjs` (branch build) | 66 screens; 0 low-contrast, 0 HUD overflow, 0 tiny controls |
| `node scripts/world-shots.mjs` (both trees, 19 views plus 3 with the HUD) | captures in section 6 |
| `npm.cmd run desktop:win` / Steam packaging | SKIPPED: nothing is released; no installer needed for this pass |
| Human playtest, headphones review, 8 GB laptop, Steam-client install | NOT RUN (section 3) |

## 6. Visual and audio review

**Captures (real game frames, `scripts/world-shots.mjs`, 1920×1080, High, RTX 5070 Ti, the game held still).** The
same busy save (and a conveyor save for the conveyor and floor views) photographed on 1.9.0 and on the branch: the
sixteen standard views, the conveyor `motion` difference, and two staged views, a forklift queueing for aisle 2 with
it selected (`q-held-selected`) and a dock whose truck's load waits for that aisle with the dock selected
(`r-dock-waits`), each also with the HUD on. The dock pair (1.9.0 left, branch right) is in the project files as`r
`dock-waits-before-after.jpg`; every PNG and pair is in `.cache\v19-review\shots` of the worktree (not committed).

- The sixteen standard views are the same on both builds, as expected: this pass changed no models, materials or
  lighting.
- `r-dock-waits` with the HUD: 1.9.0 says "This truck's load is held up" with the reason; the branch says "Waiting for
  aisle 2", the reason, and "Show FL-02", and draws the amber dotted line from Dock 1 to FL-02 in the aisle.
- `q-held-selected`: the panel names FL-02 as on 1.9.0 (that text came in 1.9); the amber brackets and line sit behind the racks and FL-01's label in this view, because the forklift in the way stands deep in the aisle. It shows when the cause is on the open floor (the dock view above); that is the marker's known limit, and the panel link always works.

Against the reference image (my reading of the captures, not a measurement):

| Item | Branch | Gap and cause |
| --- | --- | --- |
| Readable trucks, forklifts, racks, cargo at the default zoom | yes | at the default zoom the roof is on, so the floor's activity (forklifts, racks, conveyors) is hidden; the image is drawn with no roof. The roof lifts by zooming in or with C. |
| Active logistics, not decoration | forklifts, checkers with scanners, sorters, the yard tractor, trucks moving | fewer people than the image; its hand-carrying and pallet-jack staff have no task in the simulation (no fake workers added) |
| Racks "packed" with mixed stock | the bench save has 85 pallets, so the racks look sparse | a property of the save, not the art: a late career fills them |
| Palette | teal racks and conveyors, orange forklifts, slate roof, WareFlow blue on cabs and signs | as decided: mint roof and white cabs not adopted |
| Floating cargo, wheels, clipped docks, z-fighting, cutaway walls in the way | none seen in the 19 views | — |
| Traffic incidents visible without covering the work | amber pins over held-up forklifts (roof lifted), and now the amber cause marker for a selection | the marker can sit behind racks when the cause is deep in an aisle |

**Visual refinements made: one of the two allowed.** The amber "what holds it up" marker, chosen because the pass's
main change makes jobs and forklifts wait for lanes, and the panels already name the forklift at the root of a wait
while the world did not show it. Cost: two meshes (8 bracket bars and one fill sharing one material; up to 60
instanced dots) drawn only while a waiting forklift or dock is selected; nothing else is drawn or uploaded otherwise.
Considered and not made: a dock lamp for "being worked" against "waiting" (each door already has a lamp, green free,
amber reserved, red occupied, and a waiting truck gets an amber pin after 8 s, so a third meaning on the same lamp
would confuse more than it tells, and red against green is the pair colour-blind players miss); more visible rollers
and pallet transfers (the 1.9 report's motion views already show them; nothing in these captures pointed at a
specific failure).

**Audio, automated:** the existing tests pass (pan, falloff, zoom, pause keeps only the ambience and the sky, voices,
sample files and credits, loop lengths, rain under the roof, conveyor loop capped and silent when loads stand). Audio
suspends while the window is hidden (`visibilitychange` in `audioService.ts`), Sound off ramps the loops to 0, one-shots
are rate-limited per sound (`cooldown`), and the rain, roof and conveyor loops are made in the game (no file, listed in
`docs/steam/asset-license-inventory.csv`). No code changed.

**Audio, objective level check** (ffmpeg `volumedetect` and `ebur128` on every file in `public/audio`): integrated
loudness −19.7 to −26.2 LUFS across the event sounds and loops (the two shortest, click and load clunk, are too short
to gate), peaks no higher than −1.3 dBFS, under a master gain of volume × 0.6. No sample stands out by more than about
6 LU from the rest, so no gain was changed: what is left is for ears, below.

**Headphones listening checklist (NEEDS HUMAN REVIEW: not done).** Sound on, Ambience on, volume 70%, Southfield and
then Regional with 8+ forklifts. For each, note too loud / too quiet / harsh / missing / fine:

1. A truck idling at a door; pulling away (engine pitch rising); reversing onto a dock (beeper from the door's side).
2. Turn the camera (Q/E) with a truck in view: the engine moves across the stereo field without jumping.
3. A forklift lifting while standing (hydraulic whine); one driving left to right across the view; several at once.
4. Regional with 8–10 forklifts busy for 2 minutes at 1x: is the forklift bed tiring?
5. A conveyor with loads moving, then the line backed up (stalled), then empty: the hum follows and stops.
6. Rain outside, then lift the roof (C, or zoom in): the yard rain gives way to drumming on the roof; quick camera moves
   in and out.
7. Dock door rolling, scanner beep, a pallet set down on a rack (a different clunk from the floor), a breakdown.
8. Pause (only the ambience and the rain stay), 1x and 8x, the window in the background (silence), Ambience off,
   volume 0.
9. Rename one file in `public/audio` in a dev build: the game should fall back to its made-in-game sound, not go silent
   or error.

## 7. Save, accessibility and release safety

- **Saves:** one new optional field, `Task.heldBy`. A save from 1.9 loads; its jobs are judged afresh at the next
  dispatch round (tested with a save stripped of the field). A save made while jobs are held reloads and runs on
  tick for tick identically (tested); the staged mid-run reload scenario stays identical to the plain run at 6 and 18
  seeds. No migration needed; the save version is unchanged. The delay breakdown gains a cause key, `lanes`, which old
  saves simply don't have.
- **Player controls:** none removed or changed. A player's own order keeps the 1.9 lane rule; the player's charge
  order now refuses a charger whose bay another forklift stands in, before interrupting anything, and says why.
- **Accessibility:** the new marker is steady (no pulse, no flash), amber like the existing alert pins, and always
  paired with text (the forklift and dock panels name the same forklift); it adds no colour-only meaning. Reduced
  motion is unaffected (the marker does not move). The UI check (`node scripts/ui-qa.mjs`, 66 screens from 1280×720 to 2560×1440, Compact/Standard/Large, 125% and 150% scaling, a decision over a page, folded) finds 0 low-contrast text, 0 HUD overflow and 0 tiny controls, as on 1.9; its other findings (Compact's 10.8 px text, two clipped labels, three controls scrolled out of view in long lists) are the same as 1.9's.
- **Network and security:** nothing new reaches the network; no telemetry, no new dependency, no new asset or licence.
  Electron settings untouched.
- **Determinism:** dispatch admission is computed from the state each round, no randomness; the 1x/8x test and the
  reload tests pass.
- **Steam:** nothing uploaded or published; the Steam-client install check remains open (section 9).

## 8. Next three priorities

1. **Playtest with the observer sheet** (high impact, medium effort, low risk): whether players read "Waiting for a
   lane" and the amber marker, whether they find the second site and whether expanding at level 2 makes the choice
   one-sided; the career numbers above are the hypothesis to test.
2. **A holding area for spare forklifts at the biggest sites** (medium-high impact, high effort, medium risk): the
   remaining Regional overlaps are idle forklifts with no bay and rings between junctions; more off-aisle places (bays
   or a marshalling strip) would remove the first. Needs a layout and save decision.
3. **The Intel memory climb on an 8 GB laptop** (release gate, low effort for whoever has the laptop): on this PC it tops out at 3.5 GB and is handed back; whether an 8 GB laptop pages, stutters or trims sooner is unknown, and the HUD refresh experiment (section 4) is the cheap next step.

## 9. What you need to do

- Approve or decline the work: nothing is pushed; say "Push" (and later "publish") when you want it on GitHub.
- Run the 8 GB laptop check (procedure below) if you have such a laptop, or find a tester who has.
- Recruit 10–20 playtesters and run the plan; use the observer sheet; send back the sheets (no personal data).
- Listen with headphones through the checklist in section 6 and note anything harsh, missing or too loud.
- Decide whether spare-forklift parking at the biggest sites is worth a layout change (priority 2).
- When a Steam App ID and test branch exist: install from the Steam client, launch, relaunch offline, and note the
  result (release-readiness checklist).

### 8 GB laptop procedure

On a laptop with 8 GB of RAM shared with its integrated GPU (Windows 10 or 11), plugged in, other programs closed:

1. Note the model, CPU, GPU, RAM, Windows build, screen resolution and scaling, and the graphics driver version
   (Device Manager → Display adapters → Properties → Driver).
2. In the checkout: `npm.cmd ci`, then `npm.cmd run build`.
3. `node scripts/desktop-session.mjs 30 balanced 1 --size=1920x1080 --json=.cache\laptop-balanced.json` (on a smaller
   screen, its own size, e.g. `--size=1366x768`). The window opens without focus; leave the laptop alone.
4. Meanwhile, every 5 minutes, Task Manager → Performance → Memory: note "In use" and "Committed"; in Details add the
   "Commit size" column and note the `electron.exe` whose command line has `--type=gpu-process`.
5. Stop early, noting the minute, if Committed reaches 90% of its limit, the screen goes black or the 3D view
   disappears, or the session log shows worst frames over 100 ms for several samples in a row.
6. Repeat on Low: `node scripts/desktop-session.mjs 30 low 1 --size=1920x1080 --json=.cache\laptop-low.json`.
7. Then play by hand for 30 minutes at 1x to 8x with a management page open half the time; note any stutter, black
   screen, freeze or "running slowly" notice.
8. Send the two JSON files and the notes. Until this is done the minimum specification stays provisional.

## Appendix A. Manual QA checklist (what is automated, what needs a person)

| Check | Automated here | Needs a person | Status |
| --- | --- | --- | --- |
| Type check, lint, unit tests, acceptance | `npm.cmd run check` | — | PASS (section 5) |
| Forklift traffic, 12 scenarios × 6 and 18 seeds, invariants | `npm.cmd run sim:traffic` | — | PASS, 0 violations |
| Save and reload in heavy traffic; 1.9 saves | unit tests, `staged-reload` | load a real 1.9 career save and play 10 minutes | automated PASS; manual NOT RUN |
| Career pacing, soak | `sim:career`, `sim:soak` | — | PASS (no stuck yard, no game over) |
| Desktop launch, sounds load, saves survive a kill | `npm.cmd run desktop:smoke` | — | PASS: four launches, WebGL, fonts, every sound, the bridge, a killed launch's save kept, no network requests |
| UI at 1280×720 to 2560×1440, Compact/Standard/Large, 125/150% | `node scripts/ui-qa.mjs` | read the screenshots at small sizes | PASS: 66 screens, 0 contrast/overflow/tiny findings; reading them by eye at small sizes NOT RUN |
| Frame rate on this PC's RTX and Intel GPU | `desktop:bench` | — | PASS: no material change on either GPU (section 4) |
| Intel GPU memory over 30 minutes | `desktop-session.mjs` | 8 GB laptop run | this PC: section 4; laptop NOT RUN |
| A forklift waiting: panel says why, amber marker on the cause | unit tests, world shots | click a waiting forklift and a waiting dock at Regional at 1x and 8x; check the marker reads and the link selects the right forklift | screenshots taken; hands-on NOT RUN |
| "Waiting for a lane" in Needs attention and the delay breakdown | unit tests | play Regional with 8+ forklifts for a game day; read Needs attention and the day report | NOT RUN |
| Breakdown in a lane: queueing forklifts take other work | unit test, traffic scenarios | watch it once at Regional | NOT RUN |
| Reduced motion, colour-blind palettes with the new marker | unit tests only | Settings → Reduced motion on; each vest palette; the marker stays steady and readable | NOT RUN |
| Listening (section 6 checklist) | sample and loop tests | headphones | NOT RUN |
| Playtest (10–20 players) | — | the plan and observer sheet | NOT RUN |
| Packaged installer, Steam-client install, offline relaunch | — | when a Steam test branch exists | NOT RUN |

## Appendix B. Change log, risks and backlog

**Changes a player would notice:** at busy sites fewer forklifts drive through one another and more pallets move an
hour; a job whose lane is full or shut waits in the list and the forklift takes other work; a dock says "Waiting for
aisle 2" (or the sorting area, or a dock lane) and links the forklift in it; Needs attention lists "N jobs wait for a
lane" apart from "jobs waiting for a free forklift"; the day's delay breakdown can show "Waiting for a lane"; selecting
a waiting forklift or dock marks the forklift at the root of the wait in amber.

**Save format:** `Task.heldBy` (optional), delay cause key `lanes`. No migration, save version unchanged.
**Controls:** unchanged, bar the charge order refusing a charger bay another forklift stands in.

**Known risks:**

- Jobs held for a lane wait longer in the list; at Regional with 10 forklifts trucks spend a larger share of their dock
  time waiting (17% → 21%) though more shipments go out. A player watching a door may read it as slower.
- `LANE_ADMIT` = 2 is one number for every lane; the sorting area might take 3 better at some sites (not tried).
- The diagnostic categories in `scripts/traffic.ts diag` are heuristics (who moved in the last tenth of a second).
- The amber marker can be hidden behind racks when the cause stands deep in an aisle (it draws on the floor like the
  selection brackets); the panel link always works.

**Backlog (not addressed), most valuable first:**

1. Spare-forklift holding at sites with more forklifts than bays (Regional: 10 forklifts, 8 places).
2. Rings between junctions still end in a drive-through (fewer); a reserved U-turn or lane-change "box" between
   junctions is the next idea, not tried.
3. The Intel GPU-process memory climb (section 4): driver-side by every test so far; the 8 GB laptop decides how much
   it matters.
4. Default view keeps the roof on, so at default zoom the forklifts and racks are hidden; the reference image shows the
   floor. A default of "roof lifted at default zoom" is a design call, not made.
5. Expansion at level 2 out-earns growing by a wide margin for the bot; watch it in the playtest before any balance
   change.
6. Two idle forklifts on one spot at Regional's east end (follows from 1).
