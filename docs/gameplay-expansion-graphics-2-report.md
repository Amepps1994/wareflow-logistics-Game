# Gameplay expansion and Graphics 2.0: report (post-1.14.0 pass)

Brief: "WareFlow v1.14 Gameplay Expansion + Graphics Overhaul 2.0" (21 October 2026). Design record:
`docs/gameplay-expansion-graphics-2-2026-10.md`. Status words as the brief asks: IMPLEMENTED, TESTED, MEASURED,
DOCUMENTED, EXPERIMENT REVERTED, NOT RUN, REQUIRES OWNER APPROVAL.

## A. Executive player outcomes

**What the player can do now that 1.14.0 could not**

- **Move a booked truck.** The Dock schedule (B, or from the Contracts tab's door waits, any dock, the trucks list, or
  Needs attention while the yard backs up) lists the next hour by quarter-hour: every truck on site, on the road and
  booked, with the wait the game expects for it. A booked truck moves 15 minutes earlier or up to 45 later, before its
  driver sets off. Its deadline, load, client and pay stay as they were, so a later truck has less time once it is
  here. Two changes a day are free (two more per logistics coordinator), then a carrier charges $60. A move can be
  undone. Express and rush loads, collections and delayed trucks keep their slots, and no quarter-hour takes more
  bookings of a direction than the doors that take them. "Spread arrivals" proposes the moves for you and says what
  they are likely to save. Below it, the rest of the day by the hour: the trucks your contracts should bring and the
  forecast's door wait, with the rush hours marked. IMPLEMENTED, TESTED.
- **See where the forklifts jam.** A traffic heat map on the warehouse floor (the flame on the camera bar, or
  Performance → Forklift traffic) bands every lane and stretch of cross aisle from quiet to jammed, by how long
  forklifts queued for it and jobs waited for room in it. Congested and jammed are striped and named on the floor, so
  colour alone carries nothing. The list gives the real figures (minutes held up, share of the time in use, forklifts
  in) against the two hours before. It is off by default. IMPLEMENTED, TESTED.
- **Agree off-peak deliveries with a client** (Contracts → a client's card → "Ask for off-peak"). From the next
  midnight, its deliveries avoid 09:00–11:30 and 14:00–16:30 and come at the other hours instead, for 5 % less a
  pallet delivered. A change starts at midnight and holds for the day, so it cannot be switched on only for the rush.
  IMPLEMENTED, TESTED (added on Andrew's "do what is recommended", section K).
- **Service a forklift** (its panel: "Service now · $400" if it is free, or "Service tonight · $250" from 22:00 once
  it is free). It is off the floor for 40 minutes. For two game days after, a breakdown that falls on it is caught
  half the time. Whether a fault is caught comes from a random stream of its own, so a game without services is
  unchanged. IMPLEMENTED, TESTED (section K).

**What looks or moves more credibly**

- **Truck cabs.** They have the big windscreen of a cab-over in a black surround, with wipers, a sun visor and tinted
  green-grey glass, plus mirrors on arms, a charcoal grille and skirt, a dark wheel well and a black bumper with
  headlamp clusters. The WareFlow Fleet's cab is now white with its blue on the box, as the reference and the brief's
  brand list have it. Before, a blue box cab read as a toy at the dock. IMPLEMENTED; MEASURED in matched captures (F).
- **Forklifts.** Tilt cylinders, mast hoses and a sheave, battery vents and a grab handle. IMPLEMENTED.
- **People.** A dock checker raises the scanner only while a truck is loaded or unloaded at their door, and a sorter
  only while a pallet is on the bench. Otherwise it is held low at their side. Before, both held it up the whole time
  they were at their post. IMPLEMENTED, TESTED (state to pose).

**What did not ship, and why**

- **A forklift traffic rule.** Andrew chose "Heat map only" (21 Oct). I still tried the rule ("put-away avoids a busy
  aisle") as an experiment. At 20 m it helped the staged Regional 10 stress and failed the gates at normal sites, so
  it is EXPERIMENT REVERTED (D).
- **Proof that spreading arrivals helps.** In the model careers, trucks rarely wait long in the yard: 1.7 % wait
  15+ minutes. The spread mostly keeps trucks off the public road; it does not raise throughput (D).
- **The second sorting lane (the first build pad).** I built it: a lane of its own where the dispatch office stands,
  with a spur from the cross aisle's east end and the conveyor running on over it. It relieved the sorting lane, but
  the jam moved to the cross aisle, and the 36-run suite failed at Regional, so it is EXPERIMENT REVERTED (D). The work
  is kept as a patch.
- **Inter-site transfers.** These wait, as section K recommended.
- **Post-processing (GTAO, SMAA), wet-yard shading, new night lighting and the Operations first-press hitch.** These
  are deferred (I). I made no claim of a gain on them.

## B. Repository, environment, provenance

| | |
| --- | --- |
| Start | main `f13e7d1` (1.14.0), clean; this branch `claude/project-thread-6vi8t7` in `.worktrees\master-1.14` |
| End | the commits in L; pushed on Andrew's "push and publish" (21 Oct) for the 1.15.0 release |
| Other worktrees | untouched; a temporary detached `.worktrees\master-1.14-base` (1.14.0) was used for baseline builds, shots and benchmarks |
| Machine | Windows 11 Pro 26300, Intel Core Ultra 7 270K Plus, 63 GB, NVIDIA RTX 5070 Ti (32.0.16.1742) and Intel Graphics (32.0.101.5869) |
| Tools | Node 26.11.1, Electron 44.7.0, three 0.186.1, PowerShell 7.6.7; npm.cmd/npx.cmd; no install |
| Owner assets | the reference picture (project files briefs/v1.13-master), as a style target only |

## C. Feature matrix

| Milestone | Status | Where |
| --- | --- | --- |
| M0 baseline | TESTED, MEASURED: 686 tests, 19/19, typecheck, lint; 36-run suite gates pass; 14 views × 2 saves photographed | `.cache/review-v114/baseline-*`, `shots-before/` |
| M1 Dock appointments | IMPLEMENTED, TESTED (14 tests), MEASURED (suite with and without the spread player; timeline audit) | `config/appointments.ts`, `systems/appointments.ts`, `systems/doorTimeline.ts`, `commands/appointments.ts`, `ui-model/schedule.ts`, `SchedulePanel`, links in Contracts / DockPanel / FleetSection / Needs attention, B key |
| K1 off-peak deliveries per client (Andrew: do what is recommended) | IMPLEMENTED, TESTED (5 tests), MEASURED (suite with every client off-peak) | `systems/offPeak.ts`, `scheduleSystem` (booking deferral, open-hours rate, discount), `contractSystem.dailyValue`, `capacityForecast` (Demand.inRushShare), the Dock schedule's bands, the client card |
| M2 hero pass | IMPLEMENTED, MEASURED (shots, frame times, renderer resources) | `models/vehicles.ts`, `palette.ts`, `data/carriers.ts`, `layers/people.ts` |
| M3 heat map | IMPLEMENTED, TESTED (6 tests), MEASURED (suite identical, UI QA) | `systems/trafficMeter.ts`, `ui-model/traffic.ts`, `layers/heatmap.ts`, `TrafficSection`, camera bar |
| M3 traffic rule | EXPERIMENT REVERTED (Andrew: heat map only; failed gates anyway) | patch kept: `.cache/review-v114/experiment-hot-aisle.patch` |
| M4 rollout | IMPLEMENTED by construction: every site and save uses the shared cab, forklift and people models | — |
| M4 materials, weather, night, AO, hitch | DEFERRED | I |
| K2 / M5 second sorting lane (first build pad) | EXPERIMENT REVERTED: built and measured, failed the gates at Regional | patch: `.cache/review-v114/experiment-second-sort-lane.patch` |
| K3 / M6 preventive forklift service | IMPLEMENTED, TESTED (6 tests), MEASURED (suite with every forklift serviced nightly) | `systems/maintenance.ts`, `config/maintenance.ts`, `eventSystem` (a caught fault), the forklift panel |
| M6 inter-site transfers | DEFERRED (as K recommended) | K |
| M7 human, 8 GB laptop, Steam | NOT RUN; playtest tasks 24–28 added to `docs/steam/playtest-plan.md` | J |

## D. Gameplay analysis

**Dock appointments.** All figures are MEASURED on this branch and this PC.

- **No move asked for, the game is unchanged.** The 36-run suite reproduces 1.14.0 line for line, and a test plays six
  game hours with the schedule read and planned every ten sim seconds, getting the same state byte for byte.
- **What can move.** At first sight of each booking (two seeds, 48 game hours each):

  | site | movable later | earlier only | express (fixed) | no legal move |
  | --- | --- | --- | --- | --- |
  | grow | 62 % | 24 % | 9 % | 5 % |
  | grown | 57 % | 32 % | 11 % | 0 % |
  | Regional 4 | 47 % | 33 % | 18 % | 1 % |

  Orders' windows are short: an order can seldom move later and keep time for its door.
- **How good the estimate is.** `scripts/appointment-audit.ts` paired 1,921 trucks (grow, grown and Regional 4, three
  seeds each, 72 game hours): the estimate as written, its correlation with the real yard wait, and how often a
  predicted 15+ minute wait was real.

  | timeline | mean predicted / real (min) | correlation | predicted 15+ that were real |
  | --- | --- | --- | --- |
  | as first written | 0.6 / 1.4 | 0.48 | 2 of 6 |
  | with the clients' next bookings | 0.7 / 1.4 | 0.49 | 3 of 15 |
  | next bookings, doors ×1.3 (shipped) | 1.7 / 1.4 | 0.57 | 10 of 54 |

  Yard waits are rare: 33 of the 1,921 trucks (1.7 %) waited 15+ minutes. The planner therefore moves a truck later
  only on an expected wait 10 minutes longer than the move, with 10 minutes to spare, and moves one earlier only into
  a door it expects to be free.
- **The spread player** (`sim:peaks -- all --player=appointments`, which presses Spread every 5 game minutes with free
  changes only) against the plain suite, same seeds. Figures are medians of paired runs.

  | | grow (12) | grow-reload (6) | grown (6) | Regional 4 / 10 |
  | --- | --- | --- | --- | --- |
  | moves a run | 10 (2 a day) | 9 | 3 | 0 / 0 |
  | reputation lost to trucks on the public road | −38.1 → −31.3 (8 of 12 seeds better) | −41.2 → −30.4 (5 of 6) | −24.6 → −23.7 | unchanged |
  | on time | 92.0 → 91.1 % | 90.2 → 90.2 % | 89.3 → 89.3 % | unchanged |
  | reputation | 88.4 → 89.5 | 89.3 → 90.0 | 77.0 → 87.3 | unchanged |
  | net | −$5,176 (3 of 12 better) | −$5,176 (1 of 6) | −$8,420 (2 of 6) | ≈ |
  | shipments | −12.5 (3 of 11) | −21.5 | +1.5 | unchanged |

  It helps at the van unit, where a few bunched trucks back onto the public road, and it costs nothing in fees. It
  does not help at Regional: there, trucks wait at the door for stock and the sorting lane, not in the yard. That is
  the case the brief asked to show, where it legitimately does not help. Net and shipments lean lower, but the paired
  differences swing ±10 % either way as ten small moves send the careers down other paths, so twelve seeds do not
  settle it. A first, looser planner was worse ("late at the dock" up 18 % at grow); the shipped one is the careful
  second.
- **No free slack.** The deadline never moves, so on time is judged as before; a test unloads a truck moved 45 minutes
  later and finds its first deadline.

**Heat map.** The meter is passive: the suite is identical, and a test wipes its record every second without changing
the game. In the staged Regional 10 run I watched, the sorting area was jammed (about 672 forklift- and job-minutes
held up in two hours), as were aisles 3 and 4, dock lanes 1 and 5 and the middle of the cross aisle, with its ends congested. This matches
the 1.13 diagnosis that the lanes are the limit, not the forklifts.

**The traffic rule experiment** (`--experiment=hot-aisle=20`: put-away pays 20 m of detour per forklift or job waiting
on average for an aisle over the last half hour). EXPERIMENT REVERTED.

| | grow | grown | Regional 4 | Regional 10 (stress) |
| --- | --- | --- | --- | --- |
| reputation (median) | 88.4 → 86.6 | 77.0 → 63.4 | 71.7 → 62.9 | 1.1 → 3.5 |
| on time | 92.0 → 93.8 % | 89.3 → 83.1 % | 85.7 → 84.8 % | 67.9 → 71.4 % |
| dwell p95 | 25.9 → 26.7 | 44.5 → 48.1 | 47.3 → 48.7 | 88.6 → 77.0 |
| collapsed runs | 1 → 1 | 2 → 3 | 2 → 0 | 6 → 6 |

Gates failed: grow shipments, grow-reload (a collapse, reputation, dwell), grown (a collapse, reputation, on time,
dwell) and Regional 4 reputation. It helps the overloaded Regional 10 and hurts every normal site. At 60 m it
failed differently: dock dwell p95 rose at grow (25.9 → 27.2), grow-reload (24.8 → 27.5) and grown (44.5 → 47.4), and
Regional 10's on time fell 67.9 → 63.4 %, though collapses dropped (grow 1 → 0, grown 2 → 1, Regional 4 2 → 0). Neither
strength passes the gates, so the rule stays out, as Andrew chose.

**Section K, built on Andrew's "do what is recommended" (21 Oct).** Each figure is MEASURED: the plain suite against the
same suite with a player who uses the option everywhere, as paired medians of runs. A plain run, with nobody using
the options, is still 1.14.0's line for line.

- **Forklift service** (`--player=maintenance`: every forklift booked for the night before its cover runs out).
  Breakdowns per run fell 30 → 17.5 at grow, with fewer on every one of the 12 seeds, and the service caught 14.5
  faults a run. Elsewhere: grown 23.5 → 17, Regional 10 20.5 → 14, Regional 4 19 → 11. Fees were about $4,250 a run
  at grow. Reputation was level (+0.8) and on time a little lower (−0.9 points). Net fell $3,452 at grow (2 of 12
  seeds better), so servicing every forklift every two days costs more than the breakdowns it saves. A player who
  services the busiest forklifts before a rush should do better; that is not measured.
- **Off-peak deliveries** (`--player=offpeak`: every client off-peak from the first midnight). On time rose +2.6
  points at grow (8 seeds better, 3 worse) and +0.9 at grown and Regional 4. Reputation rose +5.4 at grown (5 of 6)
  and +2.4 at Regional 4. Net fell about $6,500 a run at grow and $11,800 at grown, the 5 % discount included.
  Deliveries bunch just after the rush: the 95th-percentile gate-to-door wait for deliveries rose 14.3 → 17.0 min at
  grow. Regional 10's on time fell 3.6 points. It is a trade of money for a calmer rush, not a free win.
- **Second sorting lane** (`--experiment=lane2`: bought for real wherever a site has a sorting area and $25,000
  to spare). Grow improved: collapses 1 → 0, reputation 88.4 → 89.5, grow-reload on time 90.2 → 94.6 %. Regional failed
  the gates: Regional 10 on time 67.9 → 62.5 % and dock dwell p95 88.6 → 97.9; Regional 4 reputation 71.7 → 63.9.
  A 40-hour Regional 10 trace (seed 20481) shows why. Job-minutes held back by the sorting lane fell 1,712 → 713 and
  its occupancy 87 → 62 %. But forklift queueing in the middle of the cross aisle rose 153 → 252 minutes: the far-east
  lane sends every sorting trip along the whole aisle. EXPERIMENT REVERTED. A second lane would need a site where it
  sits near the docks it serves, or a second cross aisle.

## E. Economy and strategy

No rule, rate or price changed outside the new optional actions: the suite's BASE runs are 1.14.0's. The only new
money flow is the carrier fee ($60 a change beyond the free ones, booked as a fee). The spread player paid none in 196
moves, because it stays within the free changes. I re-ran no grow / expand / hybrid career matrix (nothing in it
changed); the 1.13 figures stand as DOCUMENTED.

## F. Visual comparison

Contact sheet `.cache/review-v114/contact-sheet-m2.jpg`; the heat map over the Regional 10 save (STAGED, two game
hours played on, HUD on) in `shots-heatmap/x-heatmap.png` (`node scripts/world-shots.mjs <out> --save=<save> --only=x-heatmap --hud`).
Each pair is BEFORE (1.14.0) and AFTER (this branch), same
save, camera, hour and weather, HUD hidden, RTX at High, 1920×1080. All 14 views of both saves are in `shots-before/`
and `shots-after/`.

- The dock close-up (grow save, EARNED by the career player) shows the clearest change. Two white-cab WareFlow lorries
  now read as real cab-overs: the windscreen covers the cab's upper front, the mirrors stand out from the A-pillars,
  and the bumper and grille are black. The Regional 4 save (STAGED) had no truck at a door at 11:00, so its dock pair
  shows only the shelters, which are unchanged.
- In the Operations view, rain and night (grow), the trucks are the visible difference, and at overview zoom it is
  small. The floors, racks, conveyors and lighting are as in 1.14.0.
- I gave no self-awarded score. The visual checklist: silhouette (better: cab), materials (unchanged), contact
  (unchanged), motion (scanner poses now follow work; not visible in a still), clutter (no props added), object
  selection (pick boxes unchanged, heat patches never pickable).
- **Honest shortcoming.** This is a targeted pass on the most visible vehicle, not the full Graphics 2.0 the brief
  imagines. Cargo, floors, dock levelers and lighting are as before.

## G. Graphics performance

All figures are MEASURED on the bench save (`scripts/bench-save.ts`, the same file for both builds), uncapped, 15 s per
tier, 2546–3819 px canvases at device scale 1.5. The heat map is off.

| GPU | tier | 1.14.0 fps / p95 ms | this branch fps / p95 ms |
| --- | --- | --- | --- |
| RTX 5070 Ti | Ultra | 929 / 1.8 | 935 / 1.8 |
| | High | 998 / 1.5 | 1,001 / 1.5 |
| | Balanced | 1,087 / 1.2 | 1,059 / 1.2 |
| | Low | 1,453 / 0.9 | 1,518 / 0.8 |
| Intel Graphics (LUID 0,99038; low-latency Auto) | High | 50.2 / 22.1 | 50.4 / 21.4 |
| | Balanced | 70.2 / 15.3 | 70.2 / 15.2 |
| | Low | 146.9 / 7.7 | 146.5 / 7.9 |

- **Renderer resources** (world-shots `--toggles=2`, Regional 10 save): 217 geometries, 49→50 textures and 26→27
  programs over two Operations presses, the same on both builds. The new geometry lives inside existing cached meshes:
  about 30 parts more per cab geometry and 12 per forklift body. There is no new material, texture, light or pass.
- **The heat map when on**: one plane per zone (at most 20), five shared basic materials and one 64×64 stripe texture,
  re-read every 5 sim seconds. I did not benchmark it on (NOT RUN). On the Intel, at the brief's Low/Balanced
  defaults, it adds transparent quads only.
- **Not run**: VSync-on runs, GPU-process memory over time, 8 GB laptops.

## H. Test results

| Command | Result |
| --- | --- |
| `npm.cmd run check` (typecheck, lint, tests, acceptance) | PASS: 717 tests (686 + 14 appointments + 6 heat map + 6 service + 5 off-peak), 19/19 |
| `npm.cmd run sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.12.json` | PASS: gates passed; all 36 run lines identical to 1.14.0's; grow-reload 6/6 identical after reload |
| `sim:peaks -- all --player=appointments` (×2 planners) | EXPERIMENT: results in D; 0 invariants, orphans or economy faults |
| `sim:peaks -- all --experiment=hot-aisle=20` and `=60` | GATES FAILED at both (as an experiment; the switch is reverted, the patch kept): D |
| `npx tsx scripts/appointment-audit.ts grow,grown,regional4 --seeds=3 --hours=72` | MEASURED: D |
| `node scripts/desktop-bench.mjs` (both builds, RTX and Intel) | MEASURED: G |
| `node scripts/world-shots.mjs` (both builds, two saves, 14 views) | done: F |
| `node scripts/ui-qa.mjs` (1280×720 full, 1920×1080 full, 1920×1080 at 125 %) | 0 low-contrast texts, 0 panels past the edge; the Dock schedule's client names take an ellipsis (with the full name on hover); its eyebrow is 11 px like every page's |
| tests on saves, determinism, 1×/8× | PASS: a moved booking survives save/load and can be undone after; a save from before has an empty book and record; a damaged appointment or bucket is dropped; the same move at 1× and 8× gives the same state; 1.4.0–1.11.0 save fixtures load (`saveSafety`) |
| `npm.cmd run desktop:smoke` | PASS: four launches, WebGL, fonts, sounds, a killed launch's save kept, no network requests, no errors |
| Steam folder check (`steam:validate`) | NOT RUN this pass (no packaging change) |

## I. Reverted experiments, open issues

- **Traffic rule (hot aisle).** EXPERIMENT REVERTED (D). Patch: `.cache/review-v114/experiment-hot-aisle.patch`.
- **Second sorting lane.** EXPERIMENT REVERTED (D, section K results). Patch: `.cache/review-v114/experiment-second-sort-lane.patch`.
  It covered the layout (zone `sort2`, SRT-9 to SRT-12, the last parking spot dropped), the stands and walk graph,
  the conveyor root run on over it with balanced chutes, the renderer (in place of the dispatch office), the forecast
  (two lanes' capacity), the upgrade and the purchase's parking fix-up.
- **The first spread planner** (a move whenever the estimate saved 5+ minutes). It was replaced by the careful one.
  "Late at the dock" rose 200 → 237 at grow and 69 → 93 at grown.
- **Open: the timeline's precision.** Only 10 of 54 predicted long waits were real. It cannot see an order holding
  its door for stock, the sorting lane, breakdowns or traffic. The page says so under "What the estimates leave out",
  rounds to five minutes and uses "likely".
- **Open: the heat map lists zones but cannot be clicked on the floor.** A row in the list frames the zone instead.
- **Deferred art.** Wet asphalt after rain, interior light pools, GTAO/SMAA (a composer collides with the MSAA scene
  target, FSR/NIS and the Intel low-latency canvas; see `docs/visual-overhaul-2026-10.md`), the Operations
  first-press hitch (not profiled this pass), cargo and floor detail.

## J. Human, hardware and store gates

| Gate | Status |
| --- | --- |
| Independent playtest (10–20 people) | NOT RUN: tasks 24–28 added (Dock schedule, Spread, heat map, scanner poses, blind before/after) |
| 8 GB Intel/AMD laptop | NOT RUN |
| Headphones, Steam client, store assets, AI-content disclosure, code signing | NOT RUN / NEEDS OWNER, as after 1.13 |
| Audio licences | unchanged (no new audio) |

## K. Owner decisions taken

On 21 October Andrew asked for the options this section recommended, then push and publish. Each was built only on
the condition that it pass the 36-run suite:

1. **Contract delivery windows → off-peak deliveries.** A client agrees, from the next midnight, to deliver outside the
   rush for 5 % less a pallet delivered; its deliveries' deadlines come from their (agreed) arrivals. IMPLEMENTED (D).
2. **A second sorting lane, the first build pad.** Built and measured, then EXPERIMENT REVERTED: it helped the van-unit
   careers but failed the gates at Regional, where the cross aisle became the jam (D). The patch is kept; a better site
   for it needs a layout choice of yours.
3. **Preventive maintenance → "how often", on a separate random stream.** A service ($400 now, or $250 tonight) makes
   that forklift's breakdowns about half as likely for two days. IMPLEMENTED (D).
4. **Inter-site transfers** wait.
5. **The white WareFlow Fleet cab** stays.
6. **Publishing:** pushed as one work PR, then the version bump to 1.15.0 and the release, as for 1.5.0 to 1.14.0.

## L. Files, commits, how to try

Commits on `claude/project-thread-6vi8t7`: `6744e3f` M1, `9355cb2` M2, `098c689` M3, `c290bc3` UI polish, `5dedb0c`
report, `6dc1f0f` forklift service, `c27b072` off-peak deliveries, and a last commit with this report's update. Each
reverts on its own (the state type, the initial state and the save take each in separate hunks).

How to try it in the game:

- **B**, or Contracts → door waits → Dock schedule. Move a booked truck with ±15; undo it; press "Spread arrivals"
  when trucks bunch.
- The **flame on the camera bar**, or Performance → Forklift traffic → Show heat map. Click a zone's row to frame it.
- **Contracts → a client's card → "Ask for off-peak"**: from midnight, the Dock schedule's hourly bands show its
  deliveries out of the rush.
- **A forklift's panel → "Service tonight"**: it goes in from 22:00 once free; the next day a caught fault shows as a
  notice.
- Watch a dock checker while a truck unloads and when it leaves.

Evidence is in `.cache/review-v114/` in the worktree (not committed): `baseline-*.log`, `m1-*.json`, `m1-audit.json`,
`m3-*.json/log`, `k-*.json/log` (section K), `bench-*.json`, `shots-before/`, `shots-after/`, `contact-sheet-m2.jpg`,
`uiqa*/`, and the two reverted experiments' patches. Reproduce with the commands in H and
`npm.cmd run sim:peaks -- all --player=maintenance|offpeak` or `--experiment=lane2` (the last needs the patch).
## M. Next three iterations

1. **Smarter service and off-peak advice.** Point the player at the forklift whose breakdown would hurt most before a
   rush, and at the client whose deliveries crowd the rush. The options are built; the gain is in using them
   selectively, which the always-on test players did not.
2. **A second cross aisle or a sorting lane nearer the docks.** The second sorting lane relieved the sort lock but
   jammed the cross aisle. The Regional limit is the one cross aisle, and a pad that splits it is the next layout
   question for Andrew.
3. **Graphics 2.0, part two.** Dock levelers and seals that move with the docked truck, wet asphalt after rain and
   interior light pools, measured on the Intel low-latency path before any composer.
