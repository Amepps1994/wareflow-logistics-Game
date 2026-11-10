# WareFlow realistic operations, round 4: the routines a real site runs

Built on branch `claude/project-thread-rmekxj` off main `2a6b520` (2.4.0), on Andrew's PC in `.worktrees\operations-4`.
Nothing is pushed. Three sibling threads run beside it (rendering, models and sound, business); this one changes how
the floor and the doors work in the simulation (`unity/WareFlow/Assets/WareFlow/Sim`), so the game runs the way a UK
distribution centre does rather than a site where trucks, forklifts and people never stop.

Every routine is on by default, because it is how real sites run. Every new save field is optional and missing until
used, so 2.4.0 careers, 2.x saves and 1.x exports load and play (a truck that was already at its door when the save was
made counts as locked on). The guided first shift keeps its doors and its crew as they were while it runs, so a new
player learns the yard before the routines start.

## The research behind it

- **Loading bays.** HSE's guidance on loading and unloading: a vehicle must not be able to move while it is worked, so
  the keys are taken or the trailer is chocked or restrained, and the dock leveller goes down only then; drive-aways and
  trailer creep are the dangers. Most UK sites have the driver pull a few metres off the bay to shut and seal the trailer
  doors, and the gatehouse checks the seal on the way out.
- **Forklift pre-use checks.** HSE L117 and PUWER (and OSHA 1910.178(q)(7) in the US): the operator checks a lift truck
  before use, every shift (forks, chains, tyres, hydraulics, brakes, horn, lights, battery); a defect takes it out of use
  until it is fixed. A walk-round takes about five minutes.
- **Rest breaks.** The Working Time Regulations 1998: anyone working more than six hours gets an uninterrupted break of
  at least 20 minutes, during the day, not at its start or end. Supervisors stagger breaks so the floor never stops.
- **Night work.** Shift-work research puts the lowest alertness and work rate between about 02:00 and 05:00.
- **Cold chain.** Frozen goods are kept at -18 °C; industry dock guidance keeps them out of the freezer no more than 15
  to 30 minutes (AFGC's 20 minutes for chilled), checks them at the door and takes them straight into the freezer, moves
  them first, and picks a frozen order to the door when there is no freezer marshalling area.
- **Booked slots.** A carrier's slot is booked for the whole visit, not only the handling, so the dock routine is inside it.
- Also read and left for later: SEMA racking inspections (red: offload and isolate; amber: repair within four weeks),
  EU drivers' hours (waiting at a bay is a period of availability, not a break), payload limits (the game's heaviest
  pallet is under 0.5 t, so weight never binds before space), WERC's dock-to-stock benchmark (best in class under 3.5 h;
  the game already measures dock-to-stock).

## What was built

| Routine | Where it lives | What the player sees | Numbers |
| --- | --- | --- | --- |
| Dock lock-in and let-go | `Sim/Systems/DockLock.cs`, `Config/Operations.cs` DOCK_LOCK | A truck that backs on waits while the wheel is chocked and the leveller lowered ("Wheel chocked, the checker lowering the dock leveller"), then work starts; once the last pallet is on or off it stays on the door while it is let go ("Load strapped and the delivery note signed; leveller up, chock out") | In 1.5 min with a dock checker, 2.5 without; out 1.5 / 2 min loaded, 1 min emptied |
| Booked slots allow for it | `ScheduleSystem` deadlines, the rush card | Orders and deliveries booked from now on have the routine inside their window; the rush card's "leave within" says so | +3 min a delivery, +5 min an order |
| Forklift pre-use check | `Sim/Systems/PreUseCheck.cs` | The first operator aboard in a shift walks round the forklift ("Pre-use check: forks, tyres, brakes, horn, lights"); a worn one may show its worn part, replaced there and then instead of failing mid-job | 5 min; up to 60 % of the shift's wear risk caught; 15 min and $180 when it finds one |
| Staggered rest breaks | `Sim/Systems/StaffBreaks.cs` | Operators park (or leave the forklift charging) and go to the break area; checkers, clerks and sorters take theirs between jobs; a spare operator may take a parked forklift over; panels say who is on a break and until when | 20 min each, one a shift; from 3 h into the shift in a quiet moment, from 5 h as soon as free; at most a quarter of a role (one at least) away at once |
| The small hours | `StaffSystem.SmallHours` | The floor works a little slower from 02:00 to 05:00; a night owl does not | 6 % |
| Frozen goods' cold chain | `Sim/Systems/ColdChain.cs` | At a site with a cold room: frozen deliveries skip the ambient sort lanes, frozen work goes first, frozen orders are picked once their truck is on its way in, and a pallet out of the freezer too long costs a claim; its panel shows its clock | 30 min limit; $300 claim and 1 reputation |
| The day report | `DayRecord.floor`, `DayReport.floor`, `Game/HudOverlays.cs` | An "On the floor" line: breaks taken, pre-use checks and the worn parts they found, frozen pallets out too long | |

## Balance

The routines take real time, so the first version made the game harder: on time 4 to 7 points down and two Regional 4
careers collapsing in the peaks suite. Three realistic changes brought it back: carriers' booked slots include the dock
routine; the trailer doors are sealed off the bay, so a loaded truck frees its door sooner; and breaks are the statutory
20 minutes, staggered and timed into quiet moments.

The peaks suite (36 runs over several game days each, the career bot playing) on the finished branch against the 2.4.0
baseline, medians:

| Scenario | Runs | Collapsed | Reputation (lowest) | On time % | Revenue $ | Shipments | Door occupied % | Dock dwell p95 (game min) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| grow | 12 | 0 → 0 | 90.4 (87.3) → 92.1 (90.2) | 94.6 → 93.8 | 188,413 → 193,107 | 662 → 669 | 16.9 → 23.5 | 29.8 → 33.9 |
| grow-reload | 6 | 0 → 0 | 89.7 (88.0) → 92.3 (90.2) | 95.5 → 94.7 | 190,594 → 193,389 | 678 → 668 | 17.2 → 23.5 | 31.3 → 33.9 |
| grown | 6 | 0 → 0 | 91.3 (59.0) → 89.8 (73.7) | 92.0 → 92.0 | 155,760 → 162,511 | 354 → 382 | 34.3 → 40.3 | 42.2 → 48.8 |
| regional10 | 6 | 6 → 5 | 31.7 (11.4) → 24.5 (0) | 66.1 → 64.3 | 190,627 → 192,278 | 240 → 244 | 15.7 → 18.9 | 81.2 → 80.9 |
| regional4 | 6 | 0 → 0 | 82.4 (75.5) → 76.6 (57.4) | 83.9 → 79.4 | 129,351 → 133,874 | 165 → 171 | 7.3 → 9.2 | 49.0 → 49.6 |

What moves on purpose: each truck holds its door about 4 game minutes longer (the routine itself), so door occupancy is
up about 6 points and the 95th-percentile dock dwell 3 to 7 minutes. Nothing collapses that did not before. Revenue and
shipments are up a little. Reputation and on time move both ways, by no more than the suite moves on its own: with all
five routines switched off (a test build), grown's on-time median alone went from 92 to 83 from a one-tick change in a
truck's departure, so six-seed medians swing by several points from timing alone. Regional 4's median reputation is the
largest fall (82.4 to 76.6, one run down to 57.4, none collapsing); Regional 10 collapses in five runs of six, as it did
in all six. `tests/fixtures/peaks/baseline-hub.json` is re-recorded from this branch (its `made` says so) and the gates
pass against it.

Two things were tried and left out. Counting the dock routine in the capacity forecasts (WORKLOAD.dockBase 6 → 9.5)
made the career bot turn down about 7 % of its work, revenue and shipments falling past the gates, so the forecasts keep
their measured 6 minutes of manoeuvres and are a little optimistic about door time. And the first cold-chain rule ran
the clock at the parcel hub, which has no freezer; it now applies only where there is a cold room.

## Checks

- Unit tests at the tip: 1,250 passed, 0 failed, 25 skipped (1,275). Main 2a6b520 was 1,233 passed, 0 failed, 25 skipped (1,258); 16 tests are new
  (`unity/Sim/WareFlow.Sim.Tests/Operations4/`) and one more checks the "In profit, but N late" headline on a day made
  for it.
- The C# game's own recordings (D-PARITY (b)) are made afresh in one reviewed change: sim-cs, views-cs, storage-cs,
  traffic-cs, trafficCause-cs, dayReport-cs, offPeakAdvice-cs, serviceAdvice-cs, saves-cs, soundscape-cs (now classic,
  unit and unit-5 too), harness-cs (now every run, the decisions' openings and the spread) and invariants-cs (every
  game, and the four bases of the broken states). The guided cases still match the original game until their hand-over,
  since the routines wait for the guided shift to end. 16 ported tests that the routines move are updated, each with a
  comment saying why (commit 7cce8a6).
- Acceptance: 19 of 19.
- Peaks: the gates pass against the re-recorded baseline; against 2.4.0's they fail only where the table above says
  (dock dwell, as intended; Regional 4's and Regional 10's medians, within the suite's noise; no extra collapse).
- Old saves: every new field is optional and missing until used; the 1.4.0 to 1.11.0 test saves load and play through
  the save tests, and the player's save check loaded back 5 of 5 points.
- Player: the Windows player built (182.8 MB), its smoke run wrote its picture with 0 errors logged, the save check
  passed 5 of 5, and the Steam scripts' self-test 111 of 111.
- HUD pictures taken in the editor's batch mode (below). Not checked: a person playing it; a frame-rate bench (nothing
  new is drawn in the world, only panel text).

## What the release thread needs to know

- This branch re-records the C# fixtures listed above and `tests/fixtures/peaks/baseline-hub.json`. The business
  thread (claude/project-thread-br73b8) re-records none, so merge this branch's binary fixtures as they are. If the
  merged tree's tests then differ from them (business's "Real business" is opt-in, so classic careers should play as
  here), re-run the recorders on the merged tree (`dotnet test --filter "FullyQualifiedName~RecordTheCSharp"` with the
  Skips taken off, as Fixture.RECORD says) and the peaks baseline (`wareflow-sim peaks --baseline-out=...`).
- Files both this branch and business touch, likely to need a hand merge: `StaffSystem.cs` (here: the class made
  partial, posts, the boarding beat, break hooks, pace; there: SyncRoster, Hire, PayWages, CrewAtPosts' SyncRoster call),
  `EconomySystem.cs` (here: the day rollover's DayRecord.floor and counter resets; there: a CloseDay hook at the start of
  the rollover), `Model/People.cs` (both add optional StaffMember fields; business makes the class partial),
  `Model/Company.cs` (here: Metrics counters, DayRecord.floor, FloorDay; there: Economy partial fields),
  `Maintenance.cs` (here: Draw and LogFound helpers; there: CreditBlocker call sites).
- No SAVE.version change, no Invariants change, no new tick system (the routines run inside DockSystem, StaffSystem,
  InventorySystem and TaskSystem).

## Pictures

Taken with the editor's batch pictures (`-shotSelect "ops:securing,ops:release,ops:break,ops:parked,ops:check,report:next"`
on a new classic career). The frozen pallet is set up for its picture: a stored pallet made frozen goods, out of the
freezer 18 minutes, to show the panel; its clock is the game's.

1. ![A truck being locked onto Dock 2](pictures/01-truck-locked-on.jpg) A truck that has just backed on: "Driver chocking
   the wheel, then the dock leveller down", 0 of 5 pallets.
2. ![A loaded truck being let go](pictures/02-truck-let-go.jpg) Loaded and being let go before it pulls away.
3. ![A gate clerk on a rest break](pictures/03-clerk-on-break.jpg) The gate clerk on their break, "On break" until 09:20.
4. ![A forklift parked for its operator's break](pictures/04-forklift-parked-for-break.jpg) Parked on charge while its
   operator has their break; it is back at 09:47.
5. ![A pre-use check at the shift change](pictures/05-pre-use-check.jpg) 14:06: the evening operator walks round FL-02.
6. ![The day report's On the floor line](pictures/06-day-report-on-the-floor.jpg) Day 1's report: breaks taken and
   pre-use checks made.
7. ![A frozen pallet's clock](pictures/07-frozen-pallet-clock.jpg) A frozen pallet out of the freezer, its time left.
