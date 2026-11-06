# The parcel hub (October 2026)

What was done to turn the warehouse into a parcel carrier's hub, the way Royal Mail, DHL, Evri or DPD run one:
parcels come in at one side, go onto conveyor belts, are sorted into cages by staff, repacked where a cage arrived
damaged, held for their order, and loaded onto vans at the opposite side for delivery. The building is bigger: one
half takes the deliveries, the opposite half loads the orders, and the sorting, repacking and holding stand in the
middle. Andrew chose which wall takes which traffic (2026-10-23): the vans load at the south wall, the near one,
where the yard, gate, truck park and tractor already were, and the deliveries arrive at a new north wall.

Everything here is on branch `claude/project-thread-lfy7wk` (worktree `.worktrees\parcel-hub`), off main 3478328
(1.16.3), local commits only; nothing has been pushed.

## The shape

- **The building** (`layout/siteLayout.ts` `HUB`): x -46..36, z -54..-14, a longer and deeper shed than the classic
  one (which stays as it was for every site saved before the hub). One forklift spine, the cross aisle, is kept at
  its height: every protected flow system (lane admission, the own-door rule, the junction boxes, hold and queue
  spots, the dead-end zone locks) works unchanged on it.
- **Inbound doors** in the north wall (`N1`..`N4`, "Inbound door n"), every one a conveyor door: a boom, a feeder
  that climbs to an overhead line behind the wall and runs west to the root over the sort hall. No forklift lane
  reaches them; the dock crew lifts the cages onto the boom. A north yard behind them (apron, a two-lane north dock
  lane, a fence) is reached by a ring road round the west end of the building: the connector lane extended north.
  Trucks approach eastbound along the lane nearer the building, reverse onto their door from a start east of it, and
  leave along the farther lane, back round the west end to the exit.
- **Loading doors** in the south wall (`D1`..`D5`, "Dock n") at the classic bays: the forklifts stage orders in the
  door lanes and load the vans and lorries; the yard, gate, stalls, tractor and office are where they were. A hub's
  doors keep to their wall: no door is opened to both directions, no conveyor fitted to a loading door or taken out
  of an inbound one (the commands refuse, the panels offer nothing).
- **The sort hall** in the middle: two sort lanes side by side (`sort` and `sort2`, SRT-1..16, each with its own
  entry from the cross aisle), the sort benches along their north edge, and the **repack bench** (RPK-1..2) at the
  east end of the second lane.
- **The holding strip** south of the cross aisle at its east end (HLD-1..16, zone `hold`).
- The west end keeps the chargers, the hazard cage and the rack aisles; the cold room moved to x 14..30; the break
  area and the staff door stand at the east wall; the office is set back a little.
- **Sizes**: the small unit opens with two loading doors and one inbound door, a warehouse with three and two, a
  distribution centre with four and three (`config/warehouse.ts` `SizeDef.hub`, `config/sites.ts` `hubStart`).
  **Additional loading dock** builds another door on the yard, the new **Additional inbound door** another conveyor
  door in the north wall, each up to what the size holds.

## The flow

- Deliveries ride the conveyor into the sort lanes; a sorter scans, checks and labels each cage. A cage that arrived
  damaged goes to the repack bench (`inventorySystem`, a `move` task) and a sorter repacks it there
  (`staffSystem.sortBeat`, `STAFF.repackSeconds` 7, a rookie's 70 game seconds) before it goes on, so no damage claim
  follows it to the customer; `metrics.repackedToday` counts them.
- Conveyed loads are balanced between the two sort lanes by what each is holding (`conveyorSystem.claimLane`).
- Cross-docking and put-away are unchanged. Picks for an order stage at its planned door's lane first; only when
  that lane is full and the order's truck is not on site yet do they go to the holding strip, and the load tasks
  come from there once the truck docks (`taskSystem`, `dockSystem`). A holding-first rule was tried first and
  collapsed reputation (every early pick went the long way round): it is not what was kept.
- **Queueing at the inbound doors** (`truckSystem.followerMayGo`): a hub's inbound doors are a ring road away, and a
  delivery held its door for the whole drive round, so the next one waited at the gate while the door stood idle and
  stock ran short at the evening peaks. Now the delivery next for the eastmost inbound door sets off once the truck
  before it has reached the north yard, drives round and waits on the north dock lane at the door's reverse start,
  and backs in the moment the door is handed on, as trucks queue at a real hub. Only the eastmost door takes such a
  follower (a truck waiting at a door's reverse start stands across the approach to every door east of it); a
  follower that somehow arrives first is given the door and the other backs in after it; one waiting there can be
  sent away, not held or re-assigned. The first version (set off only once the truck ahead was docked) still left
  the door idle for small loads; the second (set off at once) let a follower from a stall overtake the door's own
  truck to the reverse start, which then waited behind it for ever: the replay of grow seed 2 found that deadlock,
  and the "reached the north yard" rule is what remains.
- **Which door gives**: the workload and the capacity forecast now say which side's doors are the tighter
  (`Workload.docksIn/docksOut`, `CapacityDimension.side`), `doorRemedy()` names an inbound door or a loading dock,
  the Contracts tab offers that one, and the career player (the peaks suite's player) buys that kind. The grow message
  names a hub's new doors apart ("Dock 3, Inbound door 2 and 2 more rack lines built").
- **A hub's doors weighed by its own measurement** (Andrew: "do what's recommended", 2026-10-23): the 1.12 estimate
  and the forecast count an order's door time at a hub as 7.5 minutes and 4.4 a pallet (the classic building's 6
  and 3.5) and a delivery's as 9.5 minutes a truck plus the conveyor's 0.8 a pallet (6 at the classic), the figures
  the workload audit measured on the hub (`sim:workload grow,regional4`: a load under the sort hall's forklift
  traffic takes about 15 % longer a pallet; an inbound door is held for the drive round as well).
  `WORKLOAD.hubLoadBase/hubLoadPerPallet/hubUnloadBase`, `loadMinutes()`/`unloadMinutes()` in `config/contracts.ts`;
  the calibration record has the measurement (docs/workload-forecast-calibration.md, section 8). On the lighter
  classic figures the hub's player had signed about a fifth more work than the classic building's and its loading
  doors gave at the evening peaks.

## The world

- `render/layers/warehouse.ts`: the longer building, dock faces in both walls (pits, portals, roll-up doors,
  bollards, curtains, the deck gear turned for the north wall), the sort hall's two lanes with their benches and the
  repack bench, the holding strip's paint and words, the north corridor and the east-wall walkway, floor numbers
  on both aprons, the cold room from the layout.
- `layers/apron.ts`: bays on both aprons, the north ones labelled "IN n". `layers/yardWear.ts`: the north lane, the
  connector and puddles. `layers/staticWorld.ts`: the site box, the north lanes and apron, containers and pallets
  moved, trees filtered, poles, the river, harbour and interstate shifted with the site.
- `layers/conveyors.ts`: booms and arches per dock wall. `layers/picks.ts`, `picking.ts`: the building box and a
  proxy per dock wall. `operationsView.ts`: the north boxes, the sort lanes and the holding strip. Night lights,
  weather, footprints, labels and the tutorial pin follow the building.
- `scripts/world-shots.mjs --set=hub`: a camera set for the hub (north yard, inbound door, sort hall, repack bench,
  holding strip, break area, the Operations view).

## Words

- Dock panel: side and name, a hint on the inbound doors, the wall; mode and conveyor controls only on classic
  doors. Fleet, truck and misc panels, the top bar's search and the left stack name the doors by `dockName()`.
  Upgrades page: the inbound door card with its icon, the size card's door counts, the hub flag kept through the
  preview. Capacity (Contracts) tab: the door remedy and its words at a hub.
- README: a "The parcel hub" section before the sorting-area one.

## Checks

- 744 tests (`npm test`), lint and typecheck pass; the acceptance scenario (`sim:test`) passes. New tests: the hub's
  cross-dock, dock-to-stock and desks (`tests/hub.test.ts`), the north-lane queue, the door remedy by side
  (`tests/capacity.test.ts`); the tests of the older unit use `tests/harness.ts classicUnit()`.
- `sim:peaks` (36 runs, against `tests/fixtures/peaks/baseline-post-1.12.json`): the classic `grown` scenario is
  identical to the baseline (the classic building is untouched). The hub scenarios are a different building and read
  differently:

  | scenario | collapsed (classic → hub) | reputation median (min) | on time % | shipments | reputation lost, by cause |
  | --- | --- | --- | --- | --- | --- |
  | grow (12) | 1 → 0 | 88.4 (55.8) → 89.6 (85.8) | 92 → 93.8 | 547 → 619 | late, declined, damaged → late, declined, road |
  | grow-reload (6) | 0 → 0 | 89.3 (82.1) → 88.1 (85.8) | 90.2 → 92.9 | 549 → 614 | same |
  | grown (6, classic) | 2 → 2 | 77 (48), identical | identical | identical | identical |
  | regional4 (6) | 2 → 1 | 71.7 (46.4) → 65.6 (46.5) | 85.7 → 86.6 | 111 → 107 | declined, late, damaged |
  | regional10 (6) | 6 → 6 | 1.1 → 0.9 (a stress test that collapses in both) | 67.9 → 60.7 | 183 → 189 | late, declined, damaged |

  With the hub's door figures in the estimate, no grow or grow-reload run collapses (the classic baseline has one),
  the worst grow run ends at 85.8 (the classic's at 55.8), and the hub still ships about 13 % more than the classic
  building for 10 % less in penalties. Before the north-lane queue 6 of 12 grow runs collapsed (the inbound door
  idled for every drive round); with the queue but the classic door figures still 4 (the player signed about a fifth
  more work on the lighter forklift figure, and at the evening peaks six or seven orders' vans stood in the stalls
  with their cages staged while the three loading doors took 20 to 45 game minutes a load, the gate queue backing
  onto the public road). Reload fidelity, invariants, orphans and the economy hold in every run. Three gates still
  read against the classic baseline, all the hub's own shape rather than a fault: grow-reload's dock dwell p95 (26.9
  against 24.8 game minutes: a delivery's drive round to its door), regional4's median reputation (65.6 against
  71.7: a fixed fleet of four at the bigger hall, buying nothing) and regional10's on time (60.7 against 67.9: the
  stress test). `tests/fixtures/peaks/baseline-hub.json` is the hub's own baseline from this run (the classic
  `grown` scenario in it is identical to `baseline-post-1.12.json`); judge hub changes against it.

- `replay --trucks=1 --moves=1` (new) lists every truck waiting in the yard and the forklifts' day on each line, and
  `--classic=1` plays a new career in the classic building on the same code: the hub's A/B. In grow seed 2 the hub's
  forklifts had made 502 moves by day 3 19:50 (75 m a move) where the classic building's made 259 by day 4 12:50 (71
  m): the hub's player signed more work on the classic door figures, because every delivery rides the conveyor (one
  forklift move a pallet instead of two), and ran its loading doors past what they could take at the peaks; the
  hub's measured door figures (above) are what stopped that.
- Frame timing: not measured yet. The desktop bench (`scripts/desktop-bench.mjs`, Intel `--use-adapter-luid=0,99038`)
  is only reliable with Andrew at the PC (an idle PC gives bursts and multi-second stalls); the hub dist is built
  and `.cache/hub/bench-classic.json` (classic) and `.cache/hub/grow-day4-18b.json` (a busy hub evening) are the
  saves to time, against main's dist in `.worktrees\deps-update\dist`. The limits to hold: p95 cost no more than 5%
  on Low and Balanced, 10% on High and Ultra.

## Screenshots

`briefs\parcel-hub\shots-02\` on Andrew's PC (not in git: 15 PNGs of about 2 MB each), taken with
`node scripts/world-shots.mjs briefs/parcel-hub/shots-02 --save=.cache/hub/grow-day4-18b.json --set=hub` on a busy
day-4 evening of the grow career (seed 20481, the warehouse size: three loading doors, two inbound doors, eight
forklifts), on the RTX at High. The earlier set, `shots-01`, is the quiet first morning.

- `hub-overview-roof-off.png`: the whole site from the south-west with the roof lifted. The yard, the gate, the
  truck park and the office are where they were, at the bottom; two vans stand at the first two loading doors with
  forklifts at them; the racks fill the west end; the conveyor line comes in from the north wall at the top right
  (the "IN 1" and "IN 2" bays painted on the north apron) and feeds the two sort lanes in the middle; the holding
  strip's outline lies east of them, the cold room's pale box against the east wall, and the break area with its
  containers and welfare cabin stands outside the east wall. The north dock lane and its fence run behind the
  building.
- `hub-inbound-door.png`: a Pinecrest Carriers lorry backed onto Inbound door 1 from the north apron, its boom
  through the portal, the feeder climbing to the overhead line that runs south over the hall to the sort lanes (a
  blue cage riding it), "INBOUND" painted in each door's floor box, a dock checker at the second door, the racks
  beyond.
- `hub-sort-hall.png` and `hub-ops.png`: the two sort lanes ("SORTATION 1" and "2") under the line's end with
  cages in their lanes and a sorter at the bench, the repack bench and its kiosk at the east end, the holding
  strip south of the cross aisle, the loading doors on the left with two lorries loading and cages staged in the
  "OUTBOUND" lanes, and a line of six forklifts nose to tail along the cross aisle heading for the rack aisles: the
  evening peak's queue for the aisle locks, as the replays show it.
- `hub-docks-south.png`: the three loading doors in the south wall from above the yard, two lorries on 01 and 02,
  the bay numbers and the staging stalls S1..S6 painted, and an Atlas Freight lorry driving west along the dock
  lane towards the connector: a delivery on its way round to the north yard.
- `hub-north-yard.png`: the roof from the south-east, the north apron with its "IN 1" and "IN 2" bays, the two-lane
  north dock lane with its lamp posts, the ring road's corner, the fence and hedge, the welfare cabin and containers
  at the east end, and the site sign on the east wall.
- `hub-night.png`: the same site at night with the roof off: lamp pools over the yard and the north lane, the hall
  lit over the aisle, the sort lanes and the holding strip, the office windows of the neighbourhood lit.
- Also in the set: `hub-overview.png` (roof on), `hub-north-yard-from-north.png`, `hub-sort-hall-from-north.png`,
  `hub-holding.png`, `hub-repack.png`, `hub-cold-east.png`, `hub-break-east.png`, `hub-west-end.png`.

## The second pass (23 October, evening): the hub as the photographs have it

Andrew sent two photographs of real hubs (a Royal Mail style loop sorter with a long bank of slide chutes and a
roll cage at the foot of each; an Amazon style hall with overhead runs on legs across the floor) and the L-shaped
layout diagram as context, and asked for three things: the sort hall as in the photographs, the forklifts only
loading the outbound vans, and a forklift that starts loading a lorry to keep going until it is finished.

- **Keep loading** (`Forklift.loadingTruck`, `taskSystem`): the forklift that has just loaded a cage onto a truck
  takes that truck's next cage that is ready at the door ahead of everything else, until the truck is loaded or
  nothing more is ready for it (a lane shut by a breakdown still holds it); `tests/loading.test.ts`. At every site,
  not only the hub: in the peaks suite the classic grown scenario gains from it (reputation 77 → 86, no collapses).
- **The chute bank** (`HUB.sort`, one lane of sixteen chutes): the overhead line comes down to the loop sorter
  running east along the hall at `laneZ`, a slide chute drops from it to a roll cage at the foot of each chute in one
  row, the sorters stand on the walkway south of the cages, the repack bench stands on from the last chute, and the
  return leg of the loop runs back round the bank's north side (drawn, not simulated: a cage on the line still drops
  at its chute). No forklift enters the bank: its nodes have no entry from the cross aisle, so no mouth and no lane
  lock, and the floor paint has no spur.
- **The holding rows** (`HUB.rowBays`, `rackFacesOf`): the hub's storage in place of racks, roll cages on the floor
  either side of each aisle at the west end, sixteen positions a row, one level, built from the east (nearest the
  bank) so the pushes stay short; a white box painted for each position, a dashed line down each aisle, no frames.
  The slots keep the rack kind, so storage counts, picks, the Upgrades page (Expanded storage adds rows) and the
  forecast work unchanged; the first cut's holding strip is gone.
- **The sorters push the cages** (`staffSystem` `startPush`/`pushBeat`, `PalletLocation` `staff`): a scanned cage
  goes on an open order's books at the scan (cross-docked, `crossDock(…, false)`) and the sorter pushes it to the
  nearest free holding row position (a damaged one to the repack bench first), where the pick for the van is made;
  the delivery's books are kept as a forklift's put-away keeps them. The sorter gathers a **cage train** first
  (Andrew, 19:09: "do next step"): scanned cages wait at their chutes until the train is three (`STAFF.cageTrain`)
  or nothing more is waiting, then go in one trip to positions side by side (`gather`, `pushGathered`, `m.train`),
  as a porter pulls them; a damaged cage goes to the bench on its own. The errand runs first in a member's tick
  whatever else happened (a shift change, a break), a booking survives a save and load, a pusher sent elsewhere
  walks on to the position, and after the drop the sorter goes straight for the next cage from where they stand. The
  forklifts' inbound work at a hub is gone (`inboundMoves` 0 in the estimate and the forecast); the cold room's goods
  are the exception noted below. A hub rosters a sorter crew two more than its size (three at the unit, four from the
  warehouse size; five a shift at most now), since they push the cages as well as scan them.
  The first cut pushed to the put-away slot a forklift would have chosen, by the corridor, with the rows filling from
  the west wall: one sorter managed 6 cages a game hour and every peaks run collapsed; with the rows nearest the bank,
  the walk along the aisle mouths and no walk back to a stand, a push is about six seconds each way.
- **Measured** (`sim:workload grow,regional4 --seeds=2`, the calibration record's section 8): a hub's sorter manages
  8.4 cages a game hour in the grow career and 6.2 at Regional, against 18.8 at the classic sort benches, the walk
  to the row and back being the cost; over a busy unit morning the sorters stand idle half the time, over the
  warehouse's evening peak they are at it every second (half of it walking to the next cage, half pushing). So a hub
  rosters a sorter crew two more than its size, the forecast's sorter pace at a hub is 9 an hour
  (`CAPACITY.hubSorterPerHour`), and the 1.12 estimate the career player signs by gains a sorters' share at a hub
  (`Workload.sorters`: the day's cages against the thinnest shift's crew), so a hub is not signed up past what its
  sorters can push. The door holds are unchanged in kind (a load 10.4 + 3.3 a pallet in the grow career).
- **Peaks** (36 runs; first pass → second pass): grow 0 → 3 of 12 collapse, reputation median 89.6 (85.8) → 86.4
  (0), on time 93.8 → 92.9 %, revenue $145k → $187k, shipments 620 → 671; grow-reload 0 → 2 of 6, 88.1 → 70.1;
  grown (classic) 2 → 0 collapses, 77 → 86 (the keep-loading rule); regional4 1 → 0 collapses, 65.6 → 76.5;
  regional10 collapses in both (a stress test), on time 60.7 → 65.2 %. Reload fidelity, invariants, orphans and the
  economy hold in every run. What is left in the grow runs that collapse is the warehouse's evening peak: the bank
  full, the line backed up to the inbound doors (dock dwell p95 25 → 32 game minutes), stock arriving late for the
  evening's orders. A sorter crew of four pushes one cage at a time; the next step is the cage train real porters
  pull (two or three cages a trip), which would roughly halve the push walks, or a dedicated porter role.
  With the cage trains (the suite once more): grow 2 of 12 collapse (3 before the trains), the worst run ends at 36.5
  (none at 0), revenue $193k; grow-reload 0 of 6 collapse, median 70.1 → 87.3; regional4 79.7; regional10 on time
  65 → 72 %. The one gate still read against the second pass is grow's on time, 89.3 % against 92.9 %.
  `tests/fixtures/peaks/baseline-hub.json` is rewritten from this run (`.cache/hub/peaks-hub-14.json`): the hub's
  own baseline from here.
- **Screenshots**: `briefs\parcel-hub\shots-04\` on the PC (a busy second morning of the grow career):
  `hub-sort-hall.png` has the loop sorter coming down from the two inbound doors, its run along the bank with the
  return leg looping round the north side on legs, the sixteen slide chutes down to the cage positions with a scanner
  post at each stand, SORTATION on the floor, the repack bench's kiosk at the east end, and at the upper left the
  holding rows (cartons, totes and wire cages on the floor in rows marked AISLE 3 and 4, HOLDING painted across
  their mouths) with a forklift taking a cage from them; `hub-west-end.png` has the rows from the west with the
  chargers and the hazard cage behind them, a forklift carrying a cage from the rows to the two lorries loading at
  the doors, and the bank beyond. (`shots-03` on the PC was the same cut before the rows moved east: a menu overlay
  covers most of its frames, a quirk of the harness that the final run did not show.)

Exceptions and what is open:

- The cold room at Eastport and Regional is still a forklift zone: chilled and frozen cages are put away and picked
  by forklift, as before (the sorters push to the general rows and the cold room only).
- The forecast's sorter pace at a hub is the measured figure above; the Staff tab's advice does not yet say that a
  hub's sorters push as well as scan.
- The Intel and RTX bench: not run (Andrew, 23 October: another time). Pushing the branch: another time too.
- Pushing the branch and opening the pull request: on Andrew's word only. The bug-sweep branch (unpushed, on the PC)
  touches dock advice and the Upgrades page too: expect a small conflict pass when both land.
