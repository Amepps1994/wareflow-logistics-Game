# WareFlow round 7: gameplay feature enhancements (orders, clients, docks, forklifts, stock, challenges)

Built on branch `claude/project-thread-wfyrp5` off main `76fd3ce` (2.6.1), on Andrew's PC in `.worktrees\gameplay-7`.
Nothing is pushed. Four sibling threads run beside it (graphics and animation, levels and progression, the office and
staff, the world's realism); this one improves and extends the play systems the game already has, in the simulation
(`unity/WareFlow/Assets/WareFlow/Sim`) and the panels that show it. A separate release thread merges and publishes the
five.

Every feature is the player's choice and off as built: a career that never uses one plays and saves exactly as 2.6.1
does, and every new save field is optional and missing until used, so 2.x careers and 1.x exports load as before.
Nothing new draws from the game's random stream (the trucks and deliveries the features book leave it as it was).

## What was missing

Late and short orders are where a site loses the most: the late penalty is 45 % of an order's value, a late order
costs up to 3 points of reputation and counts against its client's service level, and a short one costs up to 4
more. In 2.6.1 the player could see an order going wrong (the order panel's "what holds it up", the Orders list, the
penalties at risk) but had few ways to act on it beyond the expedited reorder and dispatching part-loaded. Real
warehouses have standard answers for each of these moments, and none of them was in the game:

| The moment | What a real site does | In 2.6.1 | Built here |
| --- | --- | --- | --- |
| An order will miss its collection or delivery time | Rings the customer before the truck leaves and agrees a new time, usually for a discount: a customer told in time plans round it | Nothing to do but watch it go late | **Ask the customer for a later time** |
| An order must leave short of stock | The client's policy decides: drop the shortfall, or ship what is there and send the rest as a back order once the stock is in | The shortfall was always dropped | **Back orders**, a client's choice |
| Hot loads queue behind slow ones at the doors | The yard keeps a door for express and same-day trucks | The autopilot ranks trucks by urgency, but any door goes to any truck | **An express door** |
| Put-away and loading fight over the same forklifts in the evening | Drivers are given a side: goods in (receiving, put-away, replenishment) or goods out (picking, loading) | One site-wide task policy | **Forklift work roles** |
| A product runs out before anyone notices | The warehouse system raises a replenishment at a reorder point | A Reorder button on a product already short | **Reorder levels** |

The two new challenges are built on them.

## What was built

| Commit | Feature | Where the player finds it | Moves the game? |
| --- | --- | --- | --- |
| 72520fe | Ask the customer for a later time | The order panel and the truck panel (and its actions and right-click menu), once the order is at risk | No, until asked |
| 7bb9ed7 | Back orders | A client's card on the Contracts tab: Back orders switch | No, until switched on |
| 23b9944 | An express door | A dock's panel: Express door switch | No, until switched on |
| 8b7d248 | Forklift work roles | A forklift's panel: Work (Any work, Goods in, Goods out) | No, until set |
| abfa88d | Reorder levels | Stock tab: Reorder levels | No, until set |
| d058e18 | Two challenges, a Handbook page, an advisor tip, the call in the truck's actions, HudShot steps | Title screen's Challenges; help (H) → Handbook | No |
| 1486477 | Reorder levels held while the yard backs up; the challenges' star targets | Stock tab | No |
| 7cdaedc | Express door opens to a queue of three; needs three doors that load orders | A dock's panel | No |
| b244ddc | Reorder levels arrive in the day shift, at most eight a day; The express lane's third star | Stock tab | No |

### Ask the customer for a later time (Config.PROMISE, Systems/Promises)

- **When it is offered.** An outbound order still at the site (not a collection, not yet on its way) whose leave-by
  time is 30 minutes away or less with its load unfinished, an hour away with something holding it up (short of
  stock, its truck waiting at a door or for one), or already past. The order panel shows a note and two buttons; the
  truck panel shows the same for its order, and the truck's actions (and its right-click menu) offer the longer one.
- **What it costs.** 30 minutes more for 5 % off the order, or an hour more for 10 % (twice as much on an express
  order: it is paid for its speed). The discount comes off the order's value there and then.
- **What it does.** The order's deadline and its truck's move on. Made, the order is on time for its client's service
  level, but earns no on-time bonus (12 %), half the reputation an on-time order does, and no perfect order. Missed,
  it is late against the new time as any other order, and the discount stands.
- **When the customer says no.** A rush order ("wanted now"), a client with an open service warning ("already
  unhappy"), and a client's third ask at the site in a game day. One ask per order.
- **The numbers.** Against a late order (45 % penalty, up to 3 reputation, the service level), ringing ahead for an
  hour costs 10 % and the 12 % bonus: worth it when the order will be late, a waste when it would have made it.

### Back orders (Config.BACK_ORDER, Systems/BackOrders)

- **The choice.** Each client card on the Contracts tab has a Back orders switch (off: the shortfall is dropped, as
  always).
- **What happens.** With it on, an order that has to leave short still leaves at its time with what is ready. As its
  truck leaves the site, the pallets it went without (each line less what is aboard) become a new order of their own
  for the same customer and destination, paid the same per pallet, on a second truck of the same carrier for $250. The
  truck is booked 90 minutes on, or 45 minutes after the delivery that brings the missing stock (six hours at the
  latest). A back order is never followed by another: if it is short again, the rest is dropped.
- **What it changes.** The short order costs half the reputation a short order does, and its client's service level
  judges it on its time alone, since the rest is on its way. The two orders' panels link each other. Past the credit
  line no back order is booked, and the player is told.

### An express door (Config.EXPRESS_DOOR, Systems/ExpressDoor)

- **The choice.** A door that loads orders (not a delivery-only door, a conveyor door or a hub's north door) has an
  Express door switch on its panel, at a site with three or more such doors.
- **What the yard does.** The autopilot gives an express door to an express or rush order's truck, or one the player
  prioritised, before any other door. Any other truck takes it last, and not at all while one of those is in the yard
  or due at the gate within 40 minutes, unless three or more trucks are already waiting for a door (a yard manager does
  not keep a door empty while the queue grows; the hot loads would wait at the gate too). Express and rush orders are
  staged at it, other orders elsewhere. The player's own door orders are not held to it; a door turned to receiving is
  no longer kept.
- **Why three doors.** Old careers run with every round 7 choice on showed a two-door hub losing a third of its
  reputation to late orders with one of its two loading doors kept clear; with three or more doors the door pays where
  express work is plentiful (The express lane's play-outs).

### Forklift work roles (Config.FORKLIFT_ROLE, Systems/ForkliftRoles)

- **The choice.** A forklift's panel has a Work choice: Any work (as built), Goods in (unloading, put-away, stock moves
  and counts) or Goods out (picking and loading).
- **What dispatch does.** A forklift on a side takes only that side's jobs; a job the player gives it by hand it does
  whatever its role. With jobs of a side waiting and no forklift on it, the panel and Needs attention say so.

### Reorder levels (Config.REORDER_LEVEL, Systems/ReorderLevels)

- **The choice.** The Stock tab has a Reorder levels section: each product of goods a running client keeps here, its
  free pallets in storage (less those reserved for orders) and a level to choose: off, 2, 4 or 8 pallets. Mail and
  parcels flow through a hub to their vans and have no stock to reorder, so they have no level.
- **What happens.** Whenever a product's free pallets fall below its level and no delivery of it is booked, the site
  books a standard delivery from the client's supplier in about an hour for $200, bringing it four pallets over its
  level (within the client's usual load). The delivery's pallets are paid as any delivery's. The expedited Reorder (12
  minutes, $450) stays the quick and dear way. Past the credit line nothing is booked, and the player is told once.
- **Not into a jam.** Suppliers deliver in the day shift: a delivery that would come between 18:00 and 06:00 is booked
  for 06:00. A site books at most eight a day. And none is booked while two or more trucks wait for a door, or a
  delivery at a door cannot unload for the sorting area or the racks. The Stock tab says which of these holds a level
  back. All three came from the challenge play-outs: with a level of 4 on every product, a growing hub booked two dozen
  level deliveries a day, many in the evening and at night when fewer sorters are on, its sort hall fell behind, the
  yard locked up and careers went bust (two of four at Eastport, one of four at Riverside, where leaving the levels out
  made the difference). With the rules those careers finish.

### Challenges, the Handbook and the advisor

Two challenges come after the first nine, in unlock order:

| Challenge | Where and when | The situation | Measure | Stars | Opens at |
| --- | --- | --- | --- | --- | --- |
| **The express lane** | Riverside Hub, day 3, $25,000, reputation 76, level 2, three days | Every client sends nearly half its orders express (45 %): tighter windows, better pay | Shipments on time | 120, 300, 380 | 13 stars |
| **Empty shelves** | Eastport, day 2, $25,000, reputation 70, level 3, three days | A stock count gone wrong: about two thirds of the free stock in storage is gone (which pallets is hashed from the seed) | Reputation at its best | 80, 92, 97 | 15 stars |

The targets come from `wareflow-sim challenge --player=all` on seeds 20481, 7, 99 and 1, with a third headless player
next to the autopilot (idle) and the career check's player (grow): **grow7** is the grow player with round 7's choices
made as well (`Tools/Lib/Round7Player.cs`: an express door on the last door that loads orders where three or more do,
back orders for every client, a reorder level of 4 on every product of goods, an hour more for any order late or
short within half an hour of its leave-by time). As before, one star is about what the autopilot gets by itself, two
what the grow player gets, and three asks for more than the grow player's best, which grow7 reaches.

| Challenge | idle (best) | grow (best) | grow7 (best) |
| --- | --- | --- | --- |
| The express lane | 124-131 | 314-379 (median 347) | 352-384 (median 383), every run finished |
| Empty shelves | 79-85 | 93-96 (seed 99 went bust on day 4, after its best) | 94-97 (median 96; seed 7 went bust on day 4, after its best) |

The grow player expands hard at Eastport (six to seven clients, eight forklifts by day 4), and one career in four of
either player tips into a jam there on the last day. Leaving out the back orders, the calls or the express door each
let grow7's seed 7 finish, and leaving out the levels did not: the run turns on small differences, as grow's own seed
99 does. The measure is the reputation's best, which both reached before.

The Handbook has a new page, **When work runs tight**, with a section for each feature and its figures read from the
configuration. The advisor has a new first-time tip, "An order that will miss its time", when an order first runs
late at a site (from day 2), pointing at that page.

## Checks

- **Unit tests.** Full suite with every feature in (d058e18): 1,371 passed, 0 failed, 25 skipped of 1,396 (2.6.1 had
  1,334 of 1,359; 37 new). Again on 7cdaedc (the express door's last rules): 1,373 passed, 0 failed, 25 skipped of 1,398. The round 7 tests are in `unity/Sim/WareFlow.Sim.Tests/Gameplay7/` (37 of them; on the tip b244ddc they pass, as do the Features5, Elements and save tests: 111 of 112, 1 skipped).
  No recording of the 1.x game or of the C# game moved, and none was re-recorded.
- **Acceptance:** 19 of 19.
- **Peaks** against `tests/fixtures/peaks/baseline-hub.json`: gates pass, and every value is equal: 129 of 129 summary
  values and 216 of 216 run values (36 runs: reputation, on time, net, shipments, worst six hours, collapsed), on
  d058e18 and again with the tools built from the tip.
- **Old careers.** Sixteen careers saved by 2.1.0, 2.3.0, 2.4.0 and 2.5.0 (classic and real books, one and two sites)
  and a copy of Andrew's own 2.1.0 save, each loaded and run on for 24 game hours with every view the HUD reads built
  every game hour, the invariants checked every second and the career saved and read back every six hours: no exception,
  no broken invariant, no save that failed to load. Run again with every round 7 choice switched on at every site (back
  orders for every client, an express door, two forklifts given a side, a level of 4 on every product, an hour more for
  every late order), on the final code: the same, with the reputation at 87-97 at the end (90-98 without them). That second run is what
  showed the two-door hub losing a third of its reputation to an express door, before the three-door rule.
- **The player.** Windows player built (183.8 MB), smoke 0 errors, save check 5 of 5, Steam self-test 111 of 111.
- **Pictures** below, from the editor's batch mode.
- **Not run:** a person playing the features and the challenges (the stars come from headless players), and a
  frame-rate bench: nothing new is drawn in the world, and the bench slot was closed while the PC's tools were updated.

## Pictures

HUD pictures from the editor's batch mode (HudShot, 1920 × 1080 scaled to 1600 wide), in `pictures/`. A new career
at Southfield at 10:29 on day 1; the state each picture needs is set up with the `g7:` steps (an order moved to twenty
minutes before its leave-by time, an order leaving short), everything after that is the game's own. 11-13 are the
challenges started as Play starts them (seed 20481).

1. `01-order-at-risk.jpg`: SHP-78481 for Northgate Retail, twenty minutes from its leave-by time: the amber note and
   the two calls, "+30 min · −$18" and "+1 h · −$36", against a late penalty of $162.
2. `02-later-time-agreed.jpg`: after the hour was agreed: due 12:50 instead of 11:50 for $36 off, leave by 11:49,
   the order's value $324 instead of $360.
3. `03-back-order.jpg`: SHP-78486, the back order of SHP-78484, booked 90 minutes on: four of its five pallets of
   Packing Tape are not in stock and nothing is booked to bring them, so its panel offers the expedited reorder.
4. `04-back-orders-switch.jpg`: the Contracts tab's client card with its Back orders switch on, under Key accounts.
5. `05-express-door.jpg`: Dock 3 kept for express: open to any truck until an express or rush one is due.
6. `06-forklift-work.jpg`: FL-01's Work set to Goods out, with what that leaves to the others and the fleet's count.
7. `07-reorder-levels.jpg`: the Stock tab's Reorder levels: three products with levels (4, 8, 2), the rest off.
8. `08-needs-attention-roles.jpg`: every forklift on goods in with orders to pick: Needs attention says no forklift
   takes goods-out work and five picks and loads wait.
9. `09-handbook.jpg`: the Handbook's new page, When work runs tight.
10. `10-advisor.jpg`: the advisor's new card, "An order that will miss its time".
11. `11-challenges.jpg`: the title screen's Challenges, now 33 stars in all (the two new ones are further down).
12. `12-express-lane.jpg`: The express lane an hour in at Riverside Hub, its card on the Company tab.
13. `13-empty-shelves.jpg`: Empty shelves fifty minutes in at Eastport: reorder levels set, two deliveries booked,
    Spring Water and Plastic Container down to no free pallets.

## Merge notes for the release thread

- **Nothing re-recorded.** No C# recording, TypeScript fixture or peaks baseline moved or was re-recorded here: every
  feature is off as built, and the hooks in shared code multiply by 1, add 0 or return the list they were given when
  nothing is set.
- **New files** (no other thread should touch them): `Sim/Config/Gameplay7.cs`, `Sim/Model/Gameplay7.cs`,
  `Sim/Commands/Gameplay7Commands.cs`, `Sim/Systems/{Promises,BackOrders,ExpressDoor,ForkliftRoles,ReorderLevels,ChallengeFeatures7}.cs`,
  `Sim/UiModel/Gameplay7Views.cs`, `Game/HudGameplay7.cs`, `Game/HudGameplay7Shot.cs` (with their `.meta`),
  `unity/Sim/WareFlow.Sim.Tests/Gameplay7/`, `unity/Sim/WareFlow.Sim.Tools/Lib/Round7Player.cs`.
- **Shared files, each a line or a few** (all additive):
  - `Sim/Model/Site.cs` (`Contract` made `partial`), `Sim/Model/Vehicles.cs` (`Dock`, `Forklift` made `partial`).
    If another thread also makes one of them partial, keep one `partial`.
  - `Sim/Systems/ShipmentSystem.cs`: `RecordOutcome` (perfect order, on-time reputation share, partial share, the
    client's outcome), `DeliverOutbound` (the on-time bonus), `ChoosePlannedDock` (one score term).
  - `Sim/Systems/TruckSystem.cs` `LeaveSite` (one call), `Sim/Systems/DockSystem.cs` `YardAutopilot` (two lines),
    `Sim/Systems/TaskSystem.cs` `Run` (one check in each dispatch loop), `Sim/Simulation/Simulation.cs` (one system
    after `InventorySystem.Run`), `Sim/UiModel/Views.cs` `Bottlenecks` (one `AddRange`).
  - `Sim/Config/Challenges.cs` (two `ChallengeDef` fields; two challenges appended at the end, unlock 13 and 15),
    `Sim/Systems/ChallengeSystem.cs` (one call). If the levels and progression thread changes unlocks or adds
    challenges, keep the list in unlock order (`Elements/ChallengeTests` checks it). The progression thread
    (claude/project-thread-3tv72q) adds national-account (unlock 14) and flagship (17): interleaved with these the
    order is express-lane 13, national-account 14, empty-shelves 15, flagship 17. `Gameplay7/Challenge7Tests` only asks
    that express-lane and empty-shelves come after dangerous-goods and in that order, so it holds either way; this branch
    already loosened `Features5/ChallengeFeatureTests` to pin the first nine, so the count of 13 needs no change there.
  - **No achievements added** here (the progression thread's five after the thirteen company ones are untouched).
  - `Sim/UiModel/Handbook.cs` (one page inserted before Money), `Sim/UiModel/Advisor.cs` (one id appended to `IDS`
    and one `case "tight"` before `case "breaks"`). The office and staff thread edits `Advisor.cs` too: keep both
    threads' ids and cases; neither depends on the other.
  - `Game/HudSelectionTrucks.cs` (order panel, truck panel, truck actions), `Game/HudSelectionFloor.cs` (dock and
    forklift panels), `Game/HudPages.cs` (Stock tab), `Game/HudPages2.cs` (client card), `Game/HudShotHooks.cs`.
  - Tests loosened so later rounds can add theirs: `Features5/ChallengeFeatureTests` pins the first nine challenges,
    `Features5/HandbookTests` counts thirteen pages or more.
  - Tools: `Commands/Challenge.cs` (`--player=grow7|all`; the default output is as before).
  - Docs: `docs/unity/improvement-backlog.md` section 3h, `docs/unity/implementation-log.md` section 15.
- **Save format.** New optional fields only: `Shipment.agreed`, `.backOrder`, `.backOrderOf`; `Contract.backOrders`;
  `Dock.express`; `Forklift.role`; `GameState.promises`, `.reorders`. 2.6.1 ignores them when it reads a save made with
  them (rolling back drops the choices and nothing else).
