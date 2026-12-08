# WareFlow round 8: gameplay feature enhancements (spot work, the overflow store, two challenges)

Built on branch `claude/project-thread-7pkhfv` off main `8f8144c` (2.7.0), on Andrew's PC in `.worktrees\gameplay-8`.
Four sibling threads run beside it (graphics and animation with the tools, levels and progression, the office and
staff, the world's realism); this one adds play systems, in the simulation (`unity/WareFlow/Assets/WareFlow/Sim`) and
the panels that show it. A separate release thread merges and publishes the five.

Every feature is the player's choice and off as built: a career that never switches spot work on and never sends a
pallet to the overflow store plays and saves exactly as 2.7.0 does, and every new save field is optional and missing
until used, so 2.x careers and 1.x exports load as before. Nothing new draws from the game's random stream: offers are
hashed from the site's seed and the time, and the trucks and pallets the features book have their details hashed too.

## What was missing

Round 7 gave the player answers for orders that run late or short. Two other moments had no answer:

| The moment | What a real 3PL does | In 2.7.0 | Built here |
| --- | --- | --- | --- |
| Doors and racks stand idle in the quiet hours, and the early game has little to do between trucks | Takes one-off work at short notice: a client's urgent extra order, a few more pallets on an order, a load to take in and send on, stock to keep for a day or two, paid over contract rates | Only the contracts, plus the odd rush card the game deals out | **Spot work**, a board of jobs to take or leave |
| The racks are full: deliveries cannot unload and the yard backs up behind them | Sends slow stock to a third-party store up the road and calls it back when it is wanted | Expand the racks (an upgrade), or ask a client to take slow stock back for good | **The overflow store** |

The two new challenges are built on them. (A third idea, offering a short order's customer a substitute product, was
dropped: the catalogue has too few similar products for it to come up; only packaging and PPE have more than one.)

## What was built

| Commit | Feature | Where the player finds it | Moves the game? |
| --- | --- | --- | --- |
| 9a07004, 2a92815, 79592ef | Spot work and the overflow store in the simulation, their commands, a day's play-out test | — | No, until used |
| 2f9358f | The Contracts tab's Spot work, the Stock tab's Overflow store, the shipment panel's line, the Contracts tab's count | Contracts tab, Stock tab | No |
| 7eb0913 | Two challenges, a Handbook page, two advisor tips, `grow8` in the challenge tool, the tests | Title screen → Challenges; help (H) → Handbook | No |
| 3e3272c | HudShot `g8:` steps and the pictures; open offers keep their goods apart; storage loads of a van's size at a small unit | — | No |

### Spot work (Config.SPOT, Systems/SpotWork)

- **The choice.** The Contracts tab has a Spot work section with a switch (off as built). On, a job may be offered every
  100 game minutes (two in three slots bring one), open for a while, at most three at a time; each says what it is,
  when its trucks come, what it pays and when it closes, with Take it and Turn down. The tab's count includes them.
- **Four kinds.**
  - *Urgent order*: a running client's extra express order of 2 to 5 pallets of a product in stock here, its truck due
    in about an hour; pays 1.35 times the client's express rate.
  - *More on an order*: 1 to 3 pallets more on one of a client's orders that has nothing aboard yet and time to spare
    (35 minutes or more before it must leave); its pay is 1.3 times the order's rate for them, added to the order.
  - *Through load*: an outside firm's 4 to 10 pallets in from its supplier in about two hours, out again to its
    customer 90 to 150 minutes later; pays 1.25 times the spot rates in and out.
  - *Storage*: an outside firm's 6 to 14 pallets kept one or two days and collected in the day shift; pays 1.1 times
    the spot rates in and out and $20 a pallet a day.
- **Night work.** Work whose truck comes between 22:00 and 06:00 pays 25 % more.
- **What it does.** A job taken books its trucks at their times (a through load's or storage's going truck 40 minutes
  before it is due, when its picks start) and its shipments are paid, and cost when late or short, as any other work
  is. An outside firm's goods are a product no client here keeps, never one an open offer or a running job names, so
  no other order takes them, and the leftover collections leave them alone while the job runs. A job is offered only
  while the racks have room for it (two positions over), and refused once that room or the stock has gone.
- **What it shows.** The section lists the jobs taken, running or finished (Done, or Missed when late or short, with
  what it earned of what it could have), and today's count; a spot job's shipment panel says which job it carries.

### The overflow store (Config.OVERFLOW, Systems/OverflowStore)

- **The choice.** The Stock tab has an Overflow store section: how full the general racks are, a line per product of
  goods kept here (free pallets in the racks, in the store, on the way, coming back, and what orders are short of),
  Send 4 / 8 / 16 (as many as are free) and Call back, and a switch for the automatic call-back.
- **A send.** A trip of the site's own to Hillside Storage, 25 minutes up the road: picked after every client's work,
  no deadline, no on-time record, no detention; $120 and $6 a pallet, paid when booked. The pallets count as in the
  store once its truck gets there. Up to 60 pallets a site; general, fragile and oversize goods only (not cold or
  dangerous goods).
- **Rent.** $9 a pallet a night, charged at midnight.
- **A call-back.** A delivery from the store about 75 minutes on, for the same fees; it pays nothing and goes on no
  record. With the automatic call-back on, a product an order is short of comes back by itself when nothing else is
  bringing it (at least four pallets, or all there are).
- **A client gone.** A product no client here keeps any more goes back to its owner from the store.

### Challenges, the Handbook and the advisor

| Challenge | Where and when | The situation | Measure | Stars | Opens at |
| --- | --- | --- | --- | --- | --- |
| **Spot market** | Southfield, day 2, $8,000, reputation 70, level 1, three days | Two clients and spare room; spot work on from the start | Operating profit | $2,000, $5,000, $10,000 | 19 stars |
| **Full house** | Riverside Hub, day 3, $25,000, reputation 76, level 2, three days | The general racks 95 % full with the clients' stock (which positions and products is hashed from the seed) | Shipments on time | 120, 300, 350 | 21 stars |

The targets come from `wareflow-sim challenge --player=all` on seeds 20481, 7, 99 and 1, with a fourth headless player:
**grow8** is the career check's player with round 8's choices made as well (`Tools/Lib/Round8Player.cs`: spot work on,
every offer taken while the yard is not backed up and, for an outside firm's load, while the general racks are under
85 % full; the overflow store's automatic call-back on, and eight free pallets of the product with the most sent to
the store whenever the racks are 88 % full). One star is about what the autopilot gets by itself, two asks for more
than the career check's player, three for what grow8 reaches.

| Challenge | idle (best) | grow (best) | grow7 (best) | grow8 (best) |
| --- | --- | --- | --- | --- |
| Spot market | $2,531-2,777 | $1,331-2,692 | $0-10,172 (seed 99 went bust) | $1,664-11,527 (median $10,212; 21-27 jobs, $7,700-14,900 earned from them) |
| Full house | 121-129 | 306-347 | 80-377 (seed 99 went bust) | 329-361 with spot work; 309-352 with the store alone |

The career check's player buys upgrades, so its profit in Spot market falls below the autopilot's; the spot work is
what lifts grow8. In Full house the store moved 80-128 pallets a run and lifted the on-time count a little over the
same player without it; a player who also expands the racks does as well.

The Handbook has a new page, **Spot work and the overflow store**, with its figures read from the configuration. The
advisor has two new first-time tips: "Room to spare" (from day 2, at a quiet site with spot work off: racks under half
full and nothing queueing for a door) and "The racks are nearly full" (the general racks nine tenths full), both
pointing at that page.

## Checks

- **Unit tests.** `unity/Sim/WareFlow.Sim.Tests/Gameplay8/`: 24 cases in 21 tests (spot work 9, overflow store 8,
  challenges and Handbook 3, and a day's play-out on four careers with every offer taken and stock in the store,
  invariants checked every sim second). With the challenge, Handbook and advisor tests, 53 of 53 pass; on the tip, with the save tests as well,
  163 passed and 1 skipped of 164. Full suite (7eb0913, every feature in): 1,444 passed, 0 failed, 25 skipped of 1,469.
  No recording of the 1.x game or of the C# game moved, and none was re-recorded.
- **Acceptance:** 19 of 19.
- **Peaks** against `tests/fixtures/peaks/baseline-hub.json`: gates pass, and every one of the 36 runs is equal to the
  baseline on reputation, worst six hours, collapse, on time and net (tools built from 3e3272c).
- **Old careers.** The seventeen careers the earlier rounds use (saved by 2.1.0, 2.3.0, 2.4.0 and 2.5.0, classic and
  real books, one and two sites, and Andrew's own 2.1.0 save and its backup), each loaded and run on for 24 game hours
  with every view the HUD reads built every game hour, the invariants checked every sim second and the career saved
  and read back every six hours: no exception, no broken invariant, no save that failed to load. Run again with round 8
  used at every site (spot work on and every offer taken while the yard was not backed up; the automatic call-back on;
  four pallets sent to the store every three hours and four called back every five): the same, ALL OK (150 jobs taken
  across them, 584 pallets sent and 292 called back).
- **The game code** compiles against Unity 6000.6.8f1's assemblies (compile-only check after every change), and the
  HudShot batch runs below ran in the editor with no error of the game's.
- **Not run:** a person playing the features and the challenges (the stars come from headless players), a player build
  and a frame-rate bench (nothing new is drawn in the world: the features are panels and trucks the world already draws).

## Pictures

HUD pictures from the editor's batch mode (HudShot, 1920 × 1080 scaled to 1600 wide), in `pictures/`. A new career at
Southfield (the small unit) at 10:29 on day 1; the state each picture needs is set up with the `g8:` steps (an offer of
a kind put on the board at once, the racks filled, a send arrived), everything after that is the game's own. 12 and 13
are the challenges started as Play starts them (seed 20481).

1. `01-spot-work-off.jpg`: the Contracts tab's Spot work, off, with what it would bring.
2. `02-spot-offers.jpg`: three offers: a through load of Electronics ($325 in, $488 out), an urgent order of Spring
   Water for Northgate Retail ($394), storage of Machine Parts for a day ($286 in, $529 out with the day's rent).
3. `03-spot-job-taken.jpg`: the storage job taken: its delivery's panel, with the Spot work line.
4. `04-spot-jobs.jpg`: Jobs taken: the storage job running, kept until day 2, 11:45.
5. `05-racks-full.jpg`: the Stock tab's Overflow store with the general racks 96 % full.
6. `06-overflow-send.jpg`: eight pallets of Nitrile Gloves on their way to the store.
7. `07-overflow-trip.jpg`: the trip's panel: to the overflow store, no deadline, nothing to pay.
8. `08-overflow-held.jpg`: eight pallets in the store, Call back 8, the automatic call-back on.
9. `09-advisor-overflow.jpg`: the advisor's card "The racks are nearly full".
10. `10-handbook.jpg`: the Handbook's new page.
11. `11-advisor-spot.jpg`: the advisor's card "Room to spare".
12. `12-spot-market.jpg`: Spot market at 08:00 on day 2: spot work on, an urgent order of Cardboard Box M offered.
13. `13-full-house.jpg`: Full house at 08:00 on day 3 at Riverside Hub: the racks 96 % full, the store empty, the
    storage warning and the slow stock lines.
14. `14-challenges.jpg`: the title screen's Challenges, now 45 stars in all (the two new ones are further down).

## Merge notes for the release thread

- **Nothing re-recorded.** No C# recording, TypeScript fixture or peaks baseline moved or was re-recorded here: both
  features do nothing until used, and the hooks in shared code are new branches for shipments that only they make.
- **New files** (no other thread should touch them): `Sim/Config/Gameplay8.cs`, `Sim/Model/Gameplay8.cs`,
  `Sim/Commands/Gameplay8Commands.cs`, `Sim/Systems/{SpotWork,OverflowStore,ChallengeFeatures8}.cs`,
  `Sim/UiModel/Gameplay8Views.cs`, `Game/HudGameplay8.cs`, `Game/HudGameplay8Shot.cs` (with their `.meta`),
  `unity/Sim/WareFlow.Sim.Tests/Gameplay8/`, `unity/Sim/WareFlow.Sim.Tools/Lib/Round8Player.cs`. The system class is
  `OverflowStore`, not `Overflow`: Game code that imports `WareFlow.Sim.Systems` also uses UIElements' `Overflow`.
- **Shared files, each a line or a few** (all additive):
  - `Sim/Simulation/Simulation.cs`: `SpotWork.Run` and `OverflowStore.Run` after `ReorderLevels.Run`.
  - `Sim/Systems/ShipmentSystem.cs`: `DeliverInbound` (a call-back from the store: no pay, no record) and
    `DeliverCollection` (a send got there) each a branch at the top for `sh.overflow != null`.
  - `Sim/Systems/ContractSystem.cs` `CollectLeftovers`: a running spot job's product counts as kept; a trip to the store
    is no client's collection.
  - `Sim/Config/Challenges.cs` (two `ChallengeDef` fields, `spot` and `fill`; two challenges appended after the flagship,
    unlock 19 and 21), `Sim/Systems/ChallengeSystem.cs` (one call). The levels and progression thread adds no
    challenges this round, so the list stays in unlock order.
  - **No achievements added** (the levels and progression thread appends its own after the 48).
  - `Sim/UiModel/Handbook.cs` (one page after "When work runs tight", and a helper), `Sim/UiModel/Advisor.cs` (two ids
    after "tight" and two cases before "breaks").
  - `Game/HudPages.cs` (Stock tab, one call after the reorder levels), `Game/HudPages2.cs` (Contracts tab, one call
    before the clients), `Game/HudPanel.cs` (the Contracts tab's count), `Game/HudSelectionTrucks.cs` (the shipment
    panel's heading for an overflow trip and its line), `Game/HudShotHooks.cs` (`g8`).
  - Tools: `Commands/Challenge.cs` (`--player=grow8`, also in `all`; the default output is as before).
- **Save format.** New optional fields only: `GameState.spot`, `.overflow`; `Shipment.spot`, `.overflow`. 2.7.0 ignores
  them when it reads a save made with them (rolling back drops the jobs and the store's pallets and nothing else).
