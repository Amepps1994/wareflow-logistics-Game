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
- **Build pads, preventive maintenance and inter-site transfers.** These are designs with exact owner questions (K).
  None is built, as the brief says for deep changes.
- **Post-processing (GTAO, SMAA), wet-yard shading, new night lighting and the Operations first-press hitch.** These
  are deferred (I). I made no claim of a gain on them.

## B. Repository, environment, provenance

| | |
| --- | --- |
| Start | main `f13e7d1` (1.14.0), clean; this branch `claude/project-thread-6vi8t7` in `.worktrees\master-1.14` (upstream unset) |
| End | `c290bc3` plus this report's commit (L); nothing pushed |
| Other worktrees | untouched; a temporary detached `.worktrees\master-1.14-base` (1.14.0) was used for baseline builds, shots and benchmarks |
| Machine | Windows 11 Pro 26300, Intel Core Ultra 7 270K Plus, 63 GB, NVIDIA RTX 5070 Ti (32.0.16.1742) and Intel Graphics (32.0.101.5869) |
| Tools | Node 26.11.1, Electron 44.7.0, three 0.186.1, PowerShell 7.6.7; npm.cmd/npx.cmd; no install |
| Owner assets | the reference picture (project files briefs/v1.13-master), as a style target only |

## C. Feature matrix

| Milestone | Status | Where |
| --- | --- | --- |
| M0 baseline | TESTED, MEASURED: 686 tests, 19/19, typecheck, lint; 36-run suite gates pass; 14 views × 2 saves photographed | `.cache/review-v114/baseline-*`, `shots-before/` |
| M1 Dock appointments | IMPLEMENTED, TESTED (14 tests), MEASURED (suite with and without the spread player; timeline audit) | `config/appointments.ts`, `systems/appointments.ts`, `systems/doorTimeline.ts`, `commands/appointments.ts`, `ui-model/schedule.ts`, `SchedulePanel`, links in Contracts / DockPanel / FleetSection / Needs attention, B key |
| M1 contract delivery windows (book a client outside the rush) | REQUIRES OWNER APPROVAL | design in K |
| M2 hero pass | IMPLEMENTED, MEASURED (shots, frame times, renderer resources) | `models/vehicles.ts`, `palette.ts`, `data/carriers.ts`, `layers/people.ts` |
| M3 heat map | IMPLEMENTED, TESTED (6 tests), MEASURED (suite identical, UI QA) | `systems/trafficMeter.ts`, `ui-model/traffic.ts`, `layers/heatmap.ts`, `TrafficSection`, camera bar |
| M3 traffic rule | EXPERIMENT REVERTED (Andrew: heat map only; failed gates anyway) | patch kept: `.cache/review-v114/experiment-hot-aisle.patch` |
| M4 rollout | IMPLEMENTED by construction: every site and save uses the shared cab, forklift and people models | — |
| M4 materials, weather, night, AO, hitch | DEFERRED | I |
| M5 build pads | REQUIRES OWNER APPROVAL | K |
| M6 maintenance, transfers | REQUIRES OWNER APPROVAL | K |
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
| `npm.cmd run check` (typecheck, lint, tests, acceptance) | PASS: 706 tests (686 + 14 appointments + 6 heat map), 19/19 |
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

## K. Owner approvals and release options

1. **Contract delivery windows (the next step for appointments).** Let the player agree a window with a client ("book
   my deliveries outside 09:00–11:30"). New bookings would then fall in the shoulders. The deadline would count from
   the agreed slot, because the client books into it. That is a change to bookings and their deadlines, so it needs
   your rule: a fee per contract, a pay cut, or a share of the client's patience. Without it the tool stays a
   short-notice one: bookings come 20–38 minutes ahead and the deadline is fixed.
2. **Build pads (M5): proposed first slice, a second sorting lane.** The heat map and the 1.13 audit agree that the
   one-forklift sorting lane is Regional's limit. A pad in the east hall would add a second locked lane with its own
   spur and sort positions: a real service resource that two forklifts can work at once. This needs a layout change
   (new nodes and slots), slot-id migration for old saves, routing in `findSortSlot`, the renderer and a full suite
   run. The alternative is to convert a parking spot into a charger, which is smaller but helps less. Your call: build
   the second sort lane next, or not.
3. **Preventive maintenance (M6).** Breakdowns come from the event stream (`eventSystem`, `pick` among eligible
   forklifts). There are two ways in, with different risk:
   - *Which forklift breaks.* Serviced forklifts get a lower weight in the same single draw, so no extra random number
     and no change unless a service is bought. It changes only which forklift breaks, not how often.
   - *How often.* A separate random stream for the risk. That is real fewer breakdowns, and the suite needs a new
     baseline only for runs that use it.

   Either would cost a forklift off shift for the service plus a fee. Your pick, if any.
4. **Inter-site transfers (M6).** Stock is per site; a transfer needs a shared network shipment with a real truck
   leaving one site and arriving at the other, at a cost and lead time, and no client billing. This is a larger design
   that should wait for 1–3.
5. **The white WareFlow Fleet cab.** This is an art call I made from the brief's brand list ("white truck cabs") and
   the reference. Say if you want the blue cab back; it is one line in `data/carriers.ts`.
6. **Publishing.** Nothing is pushed. When you want it: "Push" (a PR with these commits), then the usual release.

## L. Files, commits, how to try

Commits on `claude/project-thread-6vi8t7`: `6744e3f` M1, `9355cb2` M2, `098c689` M3, `c290bc3` UI polish, and a last
commit with this report, the playtest tasks and the design record's update. Each milestone reverts on its own (M1 and
M3 touch the state type, the initial state and the save, in separate hunks).

How to try it in the game:

- **B**, or Contracts → door waits → Dock schedule. Move a booked truck with ±15; undo it; press "Spread arrivals"
  when trucks bunch.
- The **flame on the camera bar**, or Performance → Forklift traffic → Show heat map. Click a zone's row to frame it.
- Watch a dock checker while a truck unloads and when it leaves.

Evidence is in `.cache/review-v114/` in the worktree (not committed): `baseline-*.log`, `m1-*.json`, `m1-audit.json`,
`m3-*.json/log`, `bench-*.json`, `shots-before/`, `shots-after/`, `contact-sheet-m2.jpg`, `uiqa*/`. Reproduce with
the commands in H.

## M. Next three iterations

1. **Contract delivery windows (K1)**, if you set the deadline rule. It is the only form of appointments that can move
   the rush itself rather than a few trucks by a quarter-hour. Measure with the spread player's harness on grow and
   grown.
2. **Second sorting lane pad (K2).** It attacks the measured Regional bottleneck with a real resource, and the heat map
   shows its effect directly.
3. **Graphics 2.0, part two.** Dock levelers and seals that move with the docked truck, wet asphalt after rain and
   interior light pools, measured on the Intel low-latency path before any composer.
