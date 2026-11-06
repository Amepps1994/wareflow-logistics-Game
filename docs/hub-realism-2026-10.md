# The parcel hub, graphics and operations (23 October 2026)

Andrew's ask: graphic model enhancements and graphics updates, and the game more realistic in its operations. The
work is on the parcel hub (the game's layout for every new career and site since 23 October), on branch
`claude/project-thread-qdplfs` in `.worktrees\hub-realism`, branched from the parcel hub's tip 68351b3. Nothing has
been pushed; the parcel hub's own worktree, the bug-sweep branch and the installed game are untouched.

## What changed on screen

All of this is drawing only: the simulation, its saves and the peaks numbers are not changed by it.

- **The overhead line stands on legs.** Andrew's Amazon photograph has the overhead runs on legs across the floor; the
  hub's runs hung from hangers to a roof that the cutaway lifts away, so they showed as spikes. They now stand on
  goalpost frames (two square legs on foot plates, a beam under the bed, knee braces), about every three metres. A
  frame is only placed where the floor under it is clear of every forklift route, walkway and sort stand
  (`render/floorClear.ts`), so nothing stands where a forklift drives or someone walks. The classic building keeps
  its hangers (its line crosses the forklifts' cross aisle).
- **The chute bank is a loop sorter.** The run over the chutes and its return leg round the bank's north side are an
  oval of centre track on legs, with a chain of grey tilt trays (about ninety) that goes round at the line's speed
  while the game runs and stands still when it is paused, as a real sorter's trays never stop. The line from the
  inbound doors comes down onto the loop over its west end, and the consignments ride the trays over the chutes.
- **A cage under every chute.** An empty roll cage stands under every chute with nothing in it, so the bank always
  has its row of cages, as in the Royal Mail photograph; when a sorter takes a full cage away, an empty one stands in
  its place.
- **Parcels slide down the chutes.** When a consignment drops off the sorter, the parcels, sacks or cartons it is
  made of slide down its chute one after another into the cage, and the cage is drawn full once they are in.
- **Put-to-light displays.** Each chute has a black board with its number over its mouth and a lamp on top: amber
  while the cage there waits to be scanned, green once it is scanned and waits for the sorter's train, red for a
  damaged one going to the repack bench, dark while the cage is empty.
- **The empty cage park.** Lines of nested empty cages stand in a painted bay ("EMPTY CAGES") east of the repack
  bench, where the fresh ones come from.
- **The dispatch office moved.** It stood under chutes 14 to 16 (the chutes went through its roof, and its pallet
  stack stood on a sort stand). It now stands in the empty floor east of the loading doors, overlooking them, as a
  transport office does.
- **The hall's steel.** The portal frames' columns stand on the inside of every wall, each with a yellow-and-black
  guard at its foot, a fire extinguisher on every other one, and a green fire exit sign over the staff door. Hub
  only: in the classic building its east hall, cold room and office stand against the walls.
- **The roof.** The hub's east half has a solar array (rows of panels tilted to the south, either side of the
  skylights) and more HVAC units and vents.
- **Forklifts' blue spots.** A driving forklift throws the blue warning spot on the floor a few metres ahead of it
  (behind it when it reverses), as forklifts in British warehouses carry. One instanced mesh for all of them.
- **Cage trains follow the walkway.** A sorter's train of cages followed the sorter in a straight line, so at a
  corner it stuck out across the floor; it now follows the way the sorter is walking, round the corner.
- **Night lighting** over the whole chute bank, the far end of the holding rows, the corridor behind the inbound
  doors, the cage park and the dispatch office.
- **A waste corner** by the east wall: a cardboard baler with its strapped bales, a recycling cage of shrink wrap and
  two wheelie bins in a painted bay.

## Operations

- **The loop sorter goes round for real** (`layout/conveyors.ts` LOOP, `conveyorSystem` goRound). Before, a
  consignment that found every chute taken stopped at the turn onto the bank and the whole line backed up to the
  inbound doors, though the hall showed a loop sorter (and the README said what is not sorted goes round again). Now
  it does what a loop sorter's trays do: it rides on past the chutes, round the return leg and onto the run again, and
  drops into the first chute that frees as it comes past (it can only take a chute still ahead of it). One coming
  round has the right of way where the return leg joins the run, and the line from the doors only puts more onto the
  loop while the loop has room (70 % of what it holds at the belt's gap, about twenty consignments), so it never jams
  full: past that, the line backs up to the doors as before. The doors therefore keep unloading through a short
  spell with the bank full. Measured (36-run peaks suite against `baseline-hub.json`): grow 2 of 12 collapse as
  before, median reputation 85.0 (84.6), on time 90.2 % (89.3), the worst six-hour fall smaller (18.3 against 23);
  grow-reload 87.5 (87.3), every reload identical; the classic `grown` scenario identical; regional4 no collapse,
  median 77.3 (79.7); the regional10 stress test collapses in every run as it always has, on time 68.8 % (72.3 %),
  which is the one gate it misses. Run over twelve seeds instead of six, the Regional pair moves by about as much as
  the baseline's own spread between seed sets (regional10 on time 66.1 % with the loop, 68.8 % without; regional4
  median 77.4 and 78.8): a small cost at Regional with its four or ten forklifts, a small gain in the careers. A
  smaller loop (40 % of its room) did no better at Regional (on time 64.3 %). Kept (Andrew, 23 October: "keep").
- **The chute bank as it works** (drawing, from the simulation's own state): the cage swap, the parcels sliding into
  the cages, the put-to-light lamps and the trays going round, above.
- **Tried and left out: cages marshalled by their van's door.** A sorter pushed a train with a cage already on an
  order's books to the holding row in line with that order's loading door (the forklift's way to the van short and
  straight across the cross aisle), as a hub marshals cages by route. Two versions were measured against the hub's
  baseline: every booked cage, and only while the order's van is on site. Both helped the grow career (one or two
  collapses of twelve, median reputation 86.7 and 88.9 against 84.6) and both hurt Regional with its four forklifts
  (a collapse, median 79.1 and 73.1 against 79.7, door dwell p95 up) and failed the gates, so neither is in: the
  longer walks to the far rows cost the sorters more than the shorter trips saved the forklifts.

## Checks

- 752 tests (`npm test`), typecheck and lint pass. New tests: the hub's loop sorter is a closed oval over every chute;
  no leg stands on a forklift route, walkway or sort stand; a cage under every free chute, a drop slides before it
  shows, the lamps by state (`tests/hubDressing.test.ts`); what finds no chute goes round and takes the chute that
  frees (`tests/conveyor.test.ts`); the coplanar test now builds the hub too (its first run found the repack bench's
  floor and outline in one plane with the sort lane's, fixed).
- Peaks: above. `tests/fixtures/peaks/baseline-hub.json` is rewritten from the loop sorter's run
  (`.cache/hub/peaks-loop-1.json`) on Andrew's "keep": the hub's baseline from here; the classic `grown` scenario in
  it is still identical to `baseline-post-1.12.json`.
- Draw calls at the default view: 283 on the parcel hub, about 300 here, with the same 30 shader programs. The frame
  time bench on the Intel and the RTX is not run (it needs Andrew at the PC).

## Screenshots

On the PC, not in git: `briefs/hub-realism/before/` (the parcel hub as it was, the busy second morning of the grow
career, `bank2-day2-11.json`), `briefs/hub-realism/after/` (the same moment on this branch, with five new views:
`hub-chutes-close`, `hub-loop-east`, `hub-cage-park`, `hub-legs`, `hub-blue-spots`) and
`briefs/hub-realism/after-evening/` (the busy day-5 evening, `grow2-d5-18.json`). Side by side:
`before-after-sort-hall.jpg`, `before-after-repack.jpg` (the office that stood under the chutes),
`before-after-roof.jpg` (the solar array), `before-after-west-end.jpg` (the wall columns). A clip of the chute bank at
twice the game's speed: `hub-chute-bank-2x.mp4` and `.gif`. Taken with
`node scripts/world-shots.mjs <out> --save=.cache/hub/bank2-day2-11.json --set=hub`.

## Not done, worth doing next

- **Forklift parking by the sort benches.** The hub's idle forklifts park in a row right in front of the chute bank,
  where the sorters work (the evening shots show four of them there). A real hub keeps forklifts out of the sort
  area; moving the parking row to the free floor east of the loading doors means changing the forklifts' and the
  sorters' paths, so it is a separate, measured change.
- **Pallets down the chutes.** Clients' palletised goods ride the sorter and drop into the chutes like cages; a real
  hub handles pallets apart. Also a flow change of its own.
- **Cages marshalled by door**: measured and left out (above).

## Commits

a4fb70d (legs, loop sorter look, chute bank dressing, office, columns, solar, blue spots, cage trains on the
walkway), 352f07d (blue spots in one draw, waste corner, night lighting), 9bbc804 (the loop sorter simulated),
249e916 (the dressing in fewer meshes), 3690945 (the screenshot harness waits for frames), 0d4fe4b (this report),
then the baseline. Branch `claude/project-thread-qdplfs`, local only: pushing, the pull request and the Intel/RTX
bench wait on Andrew.
