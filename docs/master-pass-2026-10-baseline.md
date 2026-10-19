# Baseline for the post-1.9.0 master pass (18 October 2026)

What the game did on 1.9.0 before any change of this pass, measured on Andrew's PC. The report on what changed is
[master-pass-2026-10.md](master-pass-2026-10.md).

## Head, branch and environment

| | |
| --- | --- |
| Starting point | GitHub main `b43eedd` (merge of PR #29, the 1.9.0 release), package version 1.9.0; fetched and checked before work began |
| Work branch | `claude/project-thread-o70rsc`, in a new worktree `.worktrees\master-1.9`, off `b43eedd` |
| Untouched | the main checkout (on `release-fixes-1.4.0`, clean), every other worktree, the installed game in `C:\Games\WareFlow` |
| Before-measurements | a pristine copy of `b43eedd` made with `git archive` in the session's scratch folder (not a worktree), sharing this worktree's `node_modules` |
| PC | Intel Core Ultra 7 270K Plus (24 cores), 63.4 GB RAM, Windows 11 Pro 10.0.26300 |
| GPUs | NVIDIA GeForce RTX 5070 Ti (driver 32.0.16.1742), Intel Graphics 0x7D67 (driver 32.0.101.5869, LUID {0,84087}, memory shared with system RAM) |
| Display | 3840×2160 at 60 Hz |
| Runtime | Node 26.11.1, npm 11.20.0, Electron 44.7.0 (Chromium 152.0.7977.130, ANGLE on Direct3D 11), PowerShell 7.6.7 |
| Dependencies | `npm.cmd ci` from the lockfile; Electron's binary copied from the next-phase worktree's identical 44.7.0 install (npm 11 skips its install script) |

## Automated checks on 1.9.0

| Command | Result |
| --- | --- |
| `npm.cmd run check` (typecheck, lint, unit tests, acceptance) | PASS: 608 tests, 19/19 acceptance checks |
| `npm.cmd run sim:soak -- 240 buyForklift,extraDock` | PASS: 0 stuck reports in 240 sim minutes |
| `npm.cmd run sim:career -- 120 <seed> 0.85 24 unit defaults`, seeds 20481, 7, 99 | level 2 at 31.1, 30.0, 30.4 game h; level 3 at 85.8, 85.9, 94.4 h; $30,000 for the second site in hand at 31.1, 35.5, 52.5 h (as the 1.9 report) |

## Forklift traffic on 1.9.0

`npm.cmd run sim:traffic -- =<scenario> 6 60 --json=…`: 6 seeds (1000 + k·7919) × 10 game hours each. "Through"
is the drive-throughs' seconds; "deep" the seconds with one body more than 0.3 m inside another; waits are
seconds held up or queueing; "1-blocks-many" the seconds in which one stopped forklift held up two or more;
"unserved" the jobs still waiting 10+ game minutes at the end; "dock wait" the share of docked-truck time spent
waiting.

| Scenario | moves/h | shipments/h | drive-throughs | s through | s overlapping | s deep | wait p95 / p99 | longest stall s | 1-blocks-many s | job wait p95 s | unserved | dock wait % | invariant violations |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| southfield | 19.4 | 3.45 | 2 | 4 | 58 | 14 | 10.3 / 13.1 | 99 | 0 | 288 | 42 | 32 | 0 |
| southfield-4fl | 21.8 | 3.52 | 54 | 158 | 336 | 99 | 11.6 / 15.8 | 76 | 20 | 142 | 16 | 7 | 0 |
| southfield-cold | 24.3 | 3.60 | 14 | 45 | 240 | 63 | 11.0 / 14.4 | 76 | 17 | 374 | 97 | 25 | 0 |
| southfield-max (8 forklifts) | 29.4 | 3.53 | 748 | 2,118 | 2,389 | 1,035 | 13.0 / 21.2 | 46 | 270 | 257 | 56 | 5 | 0 |
| eastport | 25.3 | 2.55 | 12 | 38 | 220 | 73 | 11.8 / 15.3 | 31 | 4 | 463 | 50 | 43 | 0 |
| regional (4 forklifts) | 29.5 | 2.73 | 162 | 422 | 1,046 | 538 | 15.0 / 26.0 | 66 | 107 | 469 | 54 | 44 | 0 |
| regional-10fl | 30.6 | 2.80 | 2,712 | 8,518 | 9,715 | 5,525 | 18.4 / 33.3 | 112 | 529 | 400 | 111 | 16 | 0 |
| staged-breakdowns | 21.6 | 3.57 | 115 | 324 | 556 | 209 | 12.2 / 17.7 | 48 | 131 | 170 | 22 | 8 | 0 |
| staged-held-by-mouth | 21.5 | 3.62 | 79 | 202 | 463 | 223 | 11.6 / 15.4 | 94 | 27 | 154 | 22 | 7 | 0 |
| staged-reload | 21.8 | 3.52 | 54 | 158 | 336 | 99 | 11.6 / 15.8 | 76 | 20 | 142 | 16 | 7 | 0 |
| staged-chargers (new) | 21.1 | 3.55 | 59 | 162 | 411 | 221 | 12.2 / 16.0 | 71 | 53 | 142 | 17 | 6 | 0 |
| staged-crew (new) | 19.3 | 3.50 | 6 | 13 | 111 | 68 | 9.9 / 12.2 | 23 | 0 | 249 | 37 | 26 | 0 |

The 18-seed runs of the key scenarios are in the report's before/after table. These numbers match the 1.9 report
where both measured the same thing (southfield-4fl: 54 drive-throughs, 99 s deep; regional-10fl: 2,712 and 5,525 s).

## Verified failures, with where they happen

All reproduced with `npm.cmd run sim:traffic -- =regional-10fl 6 60 diag verbose` (the `diag` breakdown added in
this pass) and `.cache\v19-review\census.ts` (a scratch census of what every forklift is doing each second):

1. **Too many forklifts sent to one lane.** Dispatch admitted every job whose pick-up lane did not already have one
   forklift inside *and* one queueing; forklifts on their way there did not count. At Regional with 10 forklifts the
   sorting area (one lane, which every delivery visits twice: in from the truck and out to the racks) had three or
   more forklifts in it or heading for it 63% of the time, up to eight at once. They queued on the cross aisle,
   where the junctions are 1–6 m apart (only three stretches have room for a body clear of the mouths), turned
   round into each other and shut in the forklift they waited for. Source: `src/game/systems/taskSystem.ts`
   (`taskSystem`, `laneBusy`).
2. **Rings between junctions.** 504 of the 2,712 drive-throughs were two forklifts each held up "behind" the other
   (a U-turn or lane change between junctions, a forklift backing out of a parking bay into a queue), the rest
   mostly longer chains through junction boxes and lanes. The stretch east of the sorting area's junction
   (x −13.2…−7.2, the parking bays and the sort queue) had 625 of them, the next stretches 351 and 278.
3. **Two forklifts in one charger bay.** A forklift left standing in a charger's bay without a booking (its job let
   the charger go before it backed out, then its driver went home) did not stop the next one being sent there; that
   one drove into the bay on top of it (872 s of the remaining deep overlap at 10 forklifts after fix 1).
   Source: `src/game/systems/forkliftSystem.ts` (`freeCharger`, `sendToCharger`).
4. **Waiting out a breakdown in line.** A forklift queueing for a lane with a broken-down forklift inside it waited
   out the repair (up to 90 s), however much other work there was; the longest stalls in several scenarios.
5. **Two idle forklifts on one spot at the end of the aisle.** With every bay and charger taken (10 forklifts, 8
   places), a forklift ending its job at the east end found an idle one on its spot, could not pull up beyond it,
   waited, and drove through it to stand inside it (438 s deep at 10 forklifts after fixes 1–3).

## Known unknowns at the start

- No human playtest, listening test or 8 GB laptop run had happened (the 1.9 report says so); none happened in this
  pass either.
- The Intel GPU-process memory climb (887 → 3,053 MB in 20 minutes on 1.9) had no identified cause.
- The career bot never opened a second site, so whether expanding at level 2 pays was unmeasured.
