# WareFlow 2.10 audit: what was measured, what changed, and what comes next

An engineering, gameplay, graphics and performance audit of WareFlow: Logistics Command, done on Andrew's PC in
`.worktrees\audit-2.10`, branch `claude/project-thread-l3xnce`, off main `0daa96a`. Andrew's brief named 2.7.0; main was
already 2.9.0, so the audit started from 2.9.0, the version players have. The first release candidate was built on the
PC for review only. On 2026-12-10 Andrew asked for the roadmap's recommended tasks to be carried out, then for 2.10.0 to be
pushed and published: section 1's second part and the rows marked "round 2" in sections 3 and 6 are that work.

Every claim below carries one of these marks:

- **VERIFIED**: measured on this PC or held by a test that fails without the change;
- **CODE-READ**: found by reading the code, not reproduced;
- **HYPOTHESIS**: a likely explanation not yet tested;
- **NOT RUN**: a check that was not done, and why.

## 1. The outcome

The release candidate fixes five bugs that players can meet in 2.9.0:

1. **Ultra with DLSS draws a broken world.** Most of the world vanishes, leaving a pale ground with a few outlines. The
   picture check of this audit caught it. URP's screen-space reflections and its depth priming do not work together in
   a built player. (VERIFIED, picture 08)
2. **The parcel hub's special-room chute stall.** Once a hazard cage or cold room filled, cages for it blocked the
   sort hall's chutes until the doors stopped. This was 2.9.0's known follow-up. (VERIFIED)
3. **The "full rows" door hold.** A sorted cage could be booked to an order when no holding row could take it. The
   order then showed nothing short, so its truck held the door. (VERIFIED)
4. **A newer version's save read as damaged.** The title screen offered "Restore the backup", which hid the newest
   career. (VERIFIED)
5. **A yard that froze round one truck.** A truck held a hand's breadth short of its dock never reversed on. The trucks
   round it waited on it and on each other until the end of the game. It is rare: the RC's own after-scan met it once
   in 360 play-outs, and 2.9.0's scan not at all, but the code is the same in 2.9.0. (VERIFIED, `YardFreezeTests`)

It also makes these changes:

- **Card prices.** The paid answers on incident cards are rebalanced. Paying them no longer bankrupts a careful
  player; the player who lets them lapse is unchanged. (VERIFIED)
- **Faults pause the career.** A simulation error now stops play and protects the last save, where it used to freeze
  the game and then save the half-finished state. (VERIFIED in a built player)
- **Smaller fixes and measurements:**
  - a reloaded career plays on exactly as it would have;
  - settings are written once a slider drag ends, not on every tick;
  - stored pallets cost about half as much to draw;
  - the townsfolk no longer build new meshes for every passer-by;
  - a passing lorry's mesh is built once, not again when it brakes, and traffic meshes keep no copy in memory;
  - the bench can now time each part of a frame and measure a saved busy site.
- **Faster on Ultra with integrated graphics.** Ultra on the Intel GPU smooths edges with SMAA instead of 4x MSAA and runs about
  10 % faster; every preset on the RTX runs 1 to 3 % faster. (VERIFIED, quiet-PC bench)

**Round 2: the roadmap's recommended tasks (Andrew's word, 2026-12-10).** The four decisions the first candidate left
to Andrew are built as the roadmap recommended them:

1. **The staged door (STAGED-DOOR).** The basic yard autopilot now docks an outbound truck at the door its load is
   staged at, when that door is free. Before, only Operations software did. On 24 seeds the suite does not use, a growing
   career earned 3.4 % more with 31 % fewer late loads. (VERIFIED)
2. **Audit day (CHAL-AUDIT).** The evening before an announced audit, the site is told when the auditor comes, what they
   look at, and to hold off new clients, forklifts and building work. The scripted players now prepare and hold off. The
   growing players' stars there went from 0-0.33 to 1.17-1.33. The scoring stays on the audit grade. (VERIFIED)
3. **The overflow store and spot work (OVERFLOW-SPOT, OVERFLOW-REORDER, OVERFLOW-TRIP).**
   - Stock the orders want stays in the racks.
   - Sending stock no longer books a paid reorder: a product below its reorder level is called back from the store
     first.
   - A trip is one truckload that the racks have room for.
   - Spot work turns down an urgent order or add-on that would run late.
   - On Pharma, the round 8 player's reputation rose from 51.6 to 57.7 and the store fees halved. (VERIFIED)
4. **The late-game economy (ECON-RUNAWAY, ECON-XP, ECON-L9).**
   - Renewals add 1 % to the pay instead of 4 %.
   - A warehouse costs $60 an hour to run (was $27), a distribution centre $140 (was $38), and a distribution centre's
     forklifts $30 an hour each (was $14).
   - A hall of fame star pays 1.5 % of the last month's revenue instead of a flat $25,000.
   - National levels need more XP.
   - Flagship contracts come at level 9 and the fourth open offer at level 8 (they swapped).
   - Cash on day 50 is 25-30 % lower; levels 1 to 4 come as before; no career went bankrupt. (VERIFIED)
   - The money still runs away, though less: cash when level 8 comes is higher than before, because level 8 now comes
     later (section 6).

The staged door brought three older faults to light. Two are fixed:

- The yard tractor could stand off against a truck that had stopped for it, until the truck drove through it.
- A forklift that had already set its pallet down still took a "store it here" order, and held the slot for nothing.
- **Not fixed in 2.10.0:** three trucks each in the way of both others can lock the yard for good. The deadlock breaker
  lets one pass through one of them, which only puts it in the other's way. The round's scan met it once in 360
  play-outs (Make it pay, seed 3), and the site went bankrupt. Two fixes freed that run, but each left more of the 360
  play-outs with reputation under 50 (12 and 13, against 6 without them), so both were taken out (a15db95). It is the
  first follow-up (YARD-LOCK3, section 6). (VERIFIED)

The rest of the roadmap (section 6) stays open: save forward compatibility, the road traffic's mesh spikes, the HUD
redraw, and more.

## 2. Baselines (2.9.0, measured before any change)

### 2.1 Challenge play-outs (the gridlock and balance baseline)

Every challenge (15) was played to its end on 6 seeds (20481, 7, 99, 1, 2, 3) by four scripted players. `idle` makes no
decisions. `grow` is the career player. `grow7` and `grow8` add the round 7 and round 8 features. That is 360 runs on
the headless simulation (`tools\chaldbg scan all 6 idle,grow,grow7,grow8`).

**Measures:**

- a **belt jam** is a cage standing 10 sim minutes on the belt;
- a **gate jam** is a checked-in truck standing 200 game minutes at the gate;
- **stars** is the mean stars per run.

| | Runs | Game overs | Belt jams | Gate jams | Reputation below 20 | Stars | Mean reputation |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 2.9.0 | 360 | 2 | 21 | 0 | 9 | 1.72 | 77.3 |

The weakest challenges:

- **Audit day:** the growing players earned 0 to 0.17 stars. They keep signing clients and buying forklifts during the
  audit (CODE-READ).
- **Spot market:** 0.83 stars on average.
- **Make it pay:** 1.25 stars.

The gate deadlock fixed in 2.9.0 stayed fixed: 0 gate jams. (VERIFIED)

### 2.2 Money and levels

The economy lane played careers of 10 to 100 game days on 4 seeds, with two players:

- **pays every card:** picks the highlighted (paid) answer on every incident card;
- **lets cards lapse:** takes the free default.

| Level | XP | Pays every card: day reached | Lets cards lapse: day reached | Lets cards lapse: cash |
| --- | --- | --- | --- | --- |
| 2 | 3,000 | 1.7 | 2 | $32-39k |
| 4 | 31,100 | 7.8 | 4-5 | $12-25k |
| 6 | 120,000 | 19.3 | 11 | $210-255k |
| 8 | 265,000 | 30.6 | 18-19 | $1.11-1.36M |
| 10 | 480,000 | 46.3 | about 27-30 (estimated) | |

What the table shows (VERIFIED):

- **The paid answers were a trap.** The player who paid every card spent about 84 % of revenue on card fees in the
  small unit. On seed 7 over 10 days, fees were $27.3k a day against $32.3k revenue. Two of four such careers went
  bankrupt after level 10.
- **Money stops mattering from level 6** for the player who lets cards lapse.
- **National levels 5 to 8 come two to three times faster** than `Levels.cs` intends: every 3 to 5 days instead of a
  week or two.

### 2.3 Frame time

**The busy-site save.** The new `-wareflowBenchSave` switch measures a saved game. The save is the Regional DC on day 3
at 15:00 with ten forklifts and 111 pallets, written by the headless simulation.

**How it was run:**

- High, 1920x1080, full screen;
- `-wareflowBenchSections` for the main thread's parts;
- one run each before and after.

| GPU | fps | 99th-percentile frame | Stored pallets' share of a frame |
| --- | --- | --- | --- |
| RTX 5070 Ti, before | 500.1 | 5.76 ms | 0.099 ms |
| RTX 5070 Ti, after | 540.6 | 5.55 ms | 0.047 ms |
| Intel (integrated), before | 66.8 | 23.52 ms | 0.137 ms |
| Intel (integrated), after | 68.3 | 20.73 ms | 0.075 ms |

The sections also show the two largest frame-time spikes left (VERIFIED, both on the roadmap):

- **Road traffic building a lorry mesh.** A new articulated lorry costs 8 to 34 ms the frame it appears.
- **The HUD panel redrawing.** A redraw costs 6.7 to 7.5 ms every 0.4 s on the busy site.

The townsfolk were not one of them (0.2 ms worst frame).

### 2.4 Operations

The operations lane measured where forklifts spend their time. It used a scratch copy of the simulation with eight
experiment switches, over 9 scenarios x 3 seeds x 60 game hours.

**What works well (VERIFIED):**

- a forklift stands idle while a job waits only 0.5-0.8 % of fleet time;
- a door stands empty while a fitting truck waits at most 2.4 % of the time.

**What costs time (VERIFIED):**

- **Loads at the wrong door.** 52-68 % of outbound loads are staged at a door other than the one their truck takes.
- **Charging against work.** Forklifts charge while a free job waits for 8-14 % of fleet time.
- **Idle checkers.** Checkers stand idle about half their paid hours.

Section 6 has what to do about each.

## 3. What changed (2.9.0 → 2.10.0 RC)

| Change | Where | Evidence | Status |
| --- | --- | --- | --- |
| **Ultra with DLSS (and any Ultra without MSAA) drew a broken world in the player.** With URP's depth priming and its screen-space reflections together, the opaque pass drew almost nothing. Depth priming is now off while the preset's reflections can run, and back to the asset's own mode when they cannot. It acts in a player only (the editor drew it whole) and never changes an asset. Priming runs only without MSAA, so presets that multisample lose nothing | `Game/GraphicsQuality.PrimeDepth` (2445f60) | **2.9.0 player:** Ultra + DLSS on the RTX broken; Ultra forced to SMAA broken on RTX and Intel. **Test players:** without the reflections, or without the priming, whole. **Fixed player:** RTX Ultra SMAA, RTX Ultra DLSS, Intel Ultra and Intel High all whole (picture 08). High with a temporal upscaler in the rain on a dedicated card follows from the same cause; no picture of it was taken | VERIFIED (High in rain: CODE-READ) |
| **Ultra on integrated graphics smooths edges with SMAA instead of 4x MSAA**, as High on integrated graphics has since 2.4 | `Game/GraphicsQuality.ForThisGpu` (4b2d847) | Quiet-PC bench, 2.9.0 against the RC interleaved A B B A: 46.5 → 50.9 fps (+9.5 %) at 15:00, 41.2 → 45.5 (+10.4 %) at 22:00 in rain, 39.3 → 43.3 (+10.1 %) on the busy site; the 99th-percentile frame 24.4 → 22.2, 27.2 → 24.6 and 30.1 → 26.4 ms. Each run within 0.2 fps of the others of its build. Edges a touch softer (picture 09). An earlier "44 → 83 fps" was measured on the broken frame of the first item and is withdrawn | VERIFIED |
| **The special-room chute stall at the parcel hub.** A conveyor door unloads only pallets whose room has space ahead, and the truck says "The hazard cage is full: the rest of the load stays on the truck". The train is led by the first cage with a slot. Sorters skip cold and hazard cages whose room is full. Reorder levels and expedited reorders keep within the room | `ConveyorSystem` (NextOff, RoomAhead, HeldFor), `StaffSystem`, `ScheduleSystem.ZoneRoom`, `ReorderLevels`, `OperationsCommands.ReorderSku`, `DockSystem.WaitReason` (b95e2e8, 9280719) | `Audit10/SpecialRoomTests` (4), each failing on 2.9.0. 216 hub and special-room play-outs (flagship, The Big One, Dangerous goods, National account, Pharma, Cold start x 12 seeds x 3 players): game overs 3 → 1, belt jams 44 → 18, reputation below 20 16 → 8, stars 474 → 501, mean reputation 69.4 → 75.4. Before, 31 of 44 belt jams had special cages stuck; after, none | VERIFIED |
| **The full-rows door hold.** A sorted cage goes onto an order's books only while a holding-row position can take it; earlier bookings come off (`Unbook`) | `InventorySystem` (8d3ee6e, 9d8d7b5) | `Audit10/StrandedCageTests` fails on 2.9.0. Shoestring, 36 runs: 0 game overs, 0 gate jams; stars 58 → 55 (orders now leave short at their time instead of holding the door) | VERIFIED |
| **Card prices.** The paid answers cost about 40 % of what they did: recount $120 → $60, repack $350 → $150, dock repair $800 → $300, forklift repair $600 → $250, reroute $400 → $150. Their prices grow with the site to 1.5x at most (`INCIDENT.maxPriceScale`); how many incidents come still grows to 2.5x | `Config/Balance.cs`, `EventSystem.Scaled` (688bb07) | **Pays every card, 240 h, seed 7:** level 4 at 79.8 h instead of 165.3 h; net over 10 days +$258,038 instead of −$50,457. **Seed 20481:** level 4 at 83.2 h instead of 155.1 h; net +$423,390 instead of −$51,564. **Lets cards lapse, seed 7:** identical to 2.9.0 (level 4 at 101.6 h, +$455,541) | VERIFIED |
| **A newer version's save is kept, not called damaged.** An unknown role, kind or other value from a newer release makes the slot "from a newer version" (no Restore offered; its import refused as newer). Why a save will not load is now written to the log | `Sim/Core/Json.cs` (StrictEnumConverter, UnknownValueException), `SaveSystem.LastLoadError`, `Game/SlotStore.cs` (bcee17c) | `Audit10/NewerSaveTests` (3): an unknown role "drone pilot" and an unknown kind "drone bay" each give "newer", with the reason logged | VERIFIED |
| **A tick that throws pauses the career instead of saving it half-done.** Play stops at once and the error is logged once. The HUD shows "Paused to protect your save". Saving is refused from there (autosave, Esc, quit), so the slot keeps its last good save. The problem report names the fault | `GameRunner.AdvanceGuarded`, `HudSaveNotice`, `ProblemReporter` (bcee17c) | Built player with `-wareflowSmoke -wareflowFaultTest`: one exception and one error line logged, the card shown (picture 10) | VERIFIED |
| **Settings written once a drag ends.** Each slider tick wrote settings.json to disk (median 9 ms a write on this PC). Now the value changes at once and the file is written 0.5 s after the last change, and on quit | `GameSettings.WriteIfDue`, `WriteNow` (bcee17c) | readiness lane's measurement; the built player's smoke and save check | VERIFIED |
| **A reloaded career plays on as it would have.** Reorder levels and the overflow store were looked at in the dictionary's order, which a reload can change, so a different product's delivery could be booked. Both now go in the products' ordinal order | `ReorderLevels`, `OverflowStore.HeldInOrder` (7969773) | `Audit10/ReloadOrderTests` fails on 2.9.0 (a different SKU's delivery booked after reloading) and passes now | VERIFIED |
| **Stored pallets are not placed again while they stand still** | `Game/WorldPallets.cs` (b6e1f8a) | busy-site bench, section 2.3: 0.099 → 0.047 ms (RTX), 0.137 → 0.075 ms (Intel) | VERIFIED |
| **The townsfolk wear one of 36 fixed outfits.** Before, each passer-by built two new skinned meshes and kept them for the session | `Game/WorldTownsfolk.cs` (bbec6bc) | worst townsfolk frame on the busy-site bench 0.2 ms; mesh count now bounded by design | VERIFIED |
| **A truck held a hand's breadth short of its dock froze the yard.** A truck stopped by a vehicle within 0.3 m of the end of its path was never counted as blocked, so the deadlock breaker never let it through; it never started to reverse, and the trucks round it waited on it and on each other. It now creeps the last bit through after the same 9 s wait, without being named as anyone's blocker | `Systems/TruckSystem.Drive` (61e5a40) | Found by the RC's after-scan: Spot market, the round 8 player, seed 2 stood from day 4 19:10 to the end with 10 trucks in the yard, and reputation fell 85 → 36. With the fix the same run ends at reputation 97.9 with 509 shipments (460). `Audit10/YardFreezeTests` replays that run's save from 19:10: on 2.9.0's simulation the truck still stands after 60 s; now it reverses on after 9.6 s and the inbound truck it held reaches its door. Peaks: 36 of 36 runs identical; acceptance 19/19 | VERIFIED |
| **A passing lorry's mesh built once.** The traffic mesh cache kept the brake-lamp bit in a lorry's key though a lorry's mesh shows only its head and tail lamps, so a lorry that braked built a second, identical mesh (an articulated lorry is about 29k vertices: 8-34 ms the frame it is built) and kept both. Built traffic meshes also drop their CPU copy (about 1.4 MB for an articulated lorry); nothing reads them back | `Game/TrafficModels.Get` (70191db) | the lorry builds halve by construction (CODE-READ); the built player's smoke run and save check pass. The first build of each look still costs its frame (TRAFFIC-MESH) | CODE-READ |
| **Bench switches** (for this and later audits): `-wareflowBenchSave <file>` measures a saved game; `-wareflowBenchSections` times the simulation, the HUD's parts, each world step and the camera | `BenchRun`, `BenchSections` (714d467, 14c811a) | used for every number in 2.3 | VERIFIED |
| **Recordings and baseline.** 22 of the C# game's own recorded cases re-recorded (the card prices alone move them), and the six "grown" runs of the peaks baseline. The guided career's check against the original game leaves out the two service-advice readings the call-out price moves | `Fixtures/*-cs.json.gz`, `tests/fixtures/peaks/baseline-hub.json`, `ServiceAdviceTests` (dfe5306, ee47d41, c7879fe) | the gridlock lane and the reorder order move no recording and no peaks run | VERIFIED |
| **Round 2: the staged door.** The basic yard autopilot docks an outbound truck at the door its load is staged at when that door is free and fits (Operations software did this already). An express order's truck still takes the express door it was given | `Systems/DockSystem.YardAutopilot` (a587483) | `Audit10/StagedDoorTests` (2; the first fails on the first RC). On 24 seeds the peaks suite does not use (101-124), against the first RC: grow revenue median $186,044 → $192,302 (15 up, 9 down), shipments 622 → 631, late loads 30.5 → 21 (19 of 24 fewer), reputation 91.2 → 92.3; the classic site at 95 % load (grown) revenue $155,653 → $159,962, shipments level (12 up, 12 down), late 33.5 → 29.5. The suite's own runs: regional10's one collapse recovers (median reputation 70.6 → 80.6), penalties lower in every scenario | VERIFIED |
| **Round 2: the yard tractor and the staged door.** YT-1 no longer holds back for a truck that has stopped for it (each waited for the other until the truck drove through it), a truck held by YT-1 at the very end of its path names it, so YT-1 backs off, and YT-1 waits by the door an outbound truck's load is staged at | `Systems/YardSystem` (MustYield, WaitingGap), `Systems/TruckSystem.Drive` (e9d5212) | the busy-yard tractor test: trucks helped 4 → 8, nobody passing through anybody (it failed with the staged door alone) | VERIFIED |
| **Round 2: three trucks in each other's way (taken out).** Three trucks each in the way of both others passed into each other in turn, 4 s at a time, and stood to the end of the challenge (Make it pay, the growing player, seed 3, day 3 11:00: the gate and the road held, the site went bankrupt). The code is 2.9.0's; the staged door made the crossing. Tried: a truck held again within 11 s of its last pass passes through every vehicle in its way for 6 s (3ee8f01), then the same but keeping its place in the line to the gate or out of the site (8b909a4) | `Systems/TruckSystem.PassThrough`, `YardFreezeTests` (3ee8f01, 8b909a4), reverted (a15db95) | Both freed the saved run (3 stars, reputation 95.9, against a game over at 50.2), and `YardFreezeTests` failed without them. Over the 360 play-outs, though, each left more runs with reputation under 50 than the build without them (12 and 13, against 6), average reputation 84.8 and 84.6 against 85.5, and the reworked one had a game over of its own (Empty shelves, a site overrun with no lock). Taken out; the code is again 66965e0's | NOT SHIPPED |
| **Round 2: a store order once the pallet is down.** A forklift past its pick with empty forks is refused "has already put its pallet down"; before, the order was taken and the slot held while nothing came | `Commands/ForkliftCommands.ForkliftStoreAt` (e9d5212) | found by the save test, which now sends a forklift that is carrying a pallet | VERIFIED |
| **Round 2: audit day.** At 18:00 the evening before an announced audit the site is told when the auditor comes and leaves, what they look at hardest, to hold off new clients, forklifts and building work, and that barriers and safety training make accidents rarer (nothing kept in the save; no warning for an unannounced audit). The scripted players buy barriers and training when an announced audit is booked, and from the eve sign no new client and take no spot work | `Config/Accreditation.EVE_HOURS`, `AccreditationSystem.Watched`, `NetworkFeatures.CheckAccreditation`, `Advisor`; the players in `WareFlow.Sim.Tools` (77e8c21, 4b413c6) | `Audit10/AuditEveTests` (2). Audit day, 6 seeds: stars grow 0.33 → 1.33, grow7 0 → 1.17, grow8 0 → 1.17, idle 1.83 → 1.83; the growing players' reputation 38.8 → 90.6. The star grades (D, B, AA) are kept | VERIFIED |
| **Round 2: spot work in time.** An urgent order or add-on is turned down, with the reason on its card, while two client orders here already run late, while the Dock schedule's forecast has its truck not done by its leave-by, or while the forklift work due by then would end less than 10 game minutes before it | `Systems/SpotWork` (InTimeRefusal), `DoorTimeline.Play`, `Config/Gameplay8.SPOT` (028855a) | `Audit10/SpotInTimeTests` fails on the first RC. Of 29 offers the rule would have refused when they were taken, 23 ended late. Pharma, round 8 player, 6 seeds: reputation 51.6 → 59.2, spot jobs missed 107 → 91 | VERIFIED |
| **Round 2: the overflow store's rules.** Nothing an order here is short of goes to the store, and enough stays for the orders' cover and the reorder level; a trip is at most one load of the biggest truck the site takes, and a call-back no more than the racks have room for; a product below its reorder level is called back from the store before more is bought. The Stock tab says how much is kept for the orders; an advisor tip on the first call-back says what a pallet there and back costs | `Systems/OverflowStore`, `ReorderLevels`, `UiModel/Gameplay8Views`, `Advisor`, `Game/HudGameplay8` (0bcfc2a) | `Audit10/OverflowStoreRulesTests` (3; all fail on the first RC). Round 8 player, all 15 challenges x 6 seeds: reputation 73.2 → 76.6, stars 2.27 → 2.38, pallets sent 8,244 → 4,695, store fees $391,263 → $214,596, belt jams 7 → 3. Pharma: fees $27,390 → $12,948 | VERIFIED |
| **Round 2: the late-game economy.** Renewals pay 1 % more instead of 4 % (renewals chained: a client renewed four times paid 17 % more a pallet). A warehouse costs $60 an hour to run (was $27) and a distribution centre $140 (was $38); a distribution centre's forklifts $30 an hour each (was $14), a unit's and a warehouse's stay $14, and so do a building's from before warehouse sizes (a 1.x career's, which keeps its old running costs: baa50fb). A hall of fame star pays 1.5 % of the last month's revenue, at least $5,000 (was a flat $25,000). The upgrade cards and the Handbook give the new figures. The real business books keep their own costs | `Config/Contracts.RENEWAL`, `Config/Warehouse.SIZES`, `Config/Balance.ECONOMY`, `Config/Business.FACILITY`, `Config/Levels.StarPrize`, `BoardSystem.LastMonthRevenue`, `UiModel/UpgradeCosts` (cf4136d) | `wareflow-sim career`, 50 game days, 4 seeds: cash on day 20 $1.29-1.47M → $0.85-1.13M, day 50 $4.67-5.52M → $3.48-3.98M; costs in the last five days $59-67k → $72-77k a day; levels 1 to 4 within 0.3 days of before; no game over. A flat $30 forklift (the first proposal) put off growing into a distribution centre by 1-3 days and bankrupted an On a shoestring play-out, so a unit and a warehouse keep $14 | VERIFIED |
| **Round 2: the national levels.** Levels 5 to 10 need 75k / 160k / 270k / 410k / 580k / 780k XP (were 70k / 120k / 185k / 265k / 360k / 480k). A saved career keeps its level and its share of the way to the next (`XP_CURVE` version 3, the old table kept for the carry). Flagship contracts come at level 9 and the fourth open offer at level 8 (swapped); the flagship challenge plays at level 9 | `Config/Levels`, `Config/Contracts`, `Config/Challenges`, `Config/Goals`, `Handbook` (7894449, 4fc29c5) | 4 seeds: a national level every 5 to 12 days instead of 3 to 8; level 10 near day 50 instead of 32-36. `LevelsTests` checks the carry (a level 7 career half way, a level 10 career with stars, a level 4 career) | VERIFIED |
| **Round 2: recordings and baseline.** The staged door moves every whole-game case from the first outbound truck: 78 recorded comparisons re-recorded (928a69a). The economy moves 23 cases in six recordings (the XP curve's version, renewals and costs; 66965e0), and the original game's recordings are read with its XP curve version, 2 (782bd07). The peaks baseline is re-recorded twice (b18d60f for the staged door, ab6d778 for the economy, whose gates passed: grow revenue $183,934 → $186,083, on time 92.9 → 96.4 %, grown reputation 86.3 → 91.3, regional revenue within 0.2 %); the yard fix's re-recording (b7d8c93) went out with it | `Fixtures/*-cs.json.gz`, `tests/fixtures/peaks/baseline-hub.json` | the recorders rewrote exactly the cases the suite failed on | VERIFIED |

Nothing here adds a save field, so a 2.10.0 save opens in 2.9.0. A career at the national levels opened in 2.9.0 may go
up a level there, because 2.9.0 asks for less XP; nothing breaks. No shader pass, `BuildTools.cs`, `Challenges.ALL` order
or achievement count changed.

## 4. Validation of the release candidate

| Check | Result | Status |
| --- | --- | --- |
| Full test suite | Integrated branch: 1484 passed, 1 failed, 25 skipped (29 min). The failure was the guided career's parity check, which the card prices move; adjusted (c7879fe), and the handover checks pass (22 passed). With the yard fix (61e5a40): 1485 passed, 0 failed, 25 skipped (27 min); the Audit10 tests with `YardFreezeTests`: 10 passed | VERIFIED |
| `wareflow-sim acceptance` | 19/19, and again with the yard fix | VERIFIED |
| `wareflow-sim peaks` against the 2.9.0 baseline | gates pass. 30 of 36 runs identical; the six "grown" runs (whose player pays on incident cards) moved: median reputation 89.7 → 89.9 (worst run 82.6 → 87.8), on time 90.2 → 91.1 %, net $83,131 → $82,965, late penalties $16,985 → $16,201. Re-recorded. With the yard fix: 36 of 36 runs identical to the re-recorded baseline | VERIFIED |
| `wareflow-sim soak 30 --gate` | passed: no stuck work, no stuck yard, no invariant violations, no game over; managed heap +0.1 MB over 30 days, peak working set 67.7 MB | VERIFIED |
| Challenge play-outs, 360 runs (section 2.1's scan on the RC) | Final RC (61e5a40) against 2.9.0: game overs 2 → 0, belt jams 21 → 14, gate jams 0 → 0, reputation below 20 in 9 → 6 runs, stars 1.72 → 2.07, mean reputation 77.3 → 77.9, shipments a run 328 → 335. By player, stars: grow 1.92 → 2.38, grow7 2.21 → 2.63, grow8 1.73 → 2.27; idle unchanged. Up most: Spot market 0.83 → 2.46, Make it pay 1.25 → 2.50, On a shoestring 1.38 → 2.33, Cold start 1.79 → 2.38, National account 2.08 → 2.50, Pharma 2.04 → 2.50; Flagship belt jams 6 → 3. Down: Audit day reputation 66.9 → 50.6 with stars level (CHAL-AUDIT: the card prices), Express lane reputation 85.5 → 76.4 and stars 1.83 → 1.71, Full house reputation 86.8 → 78.2 with stars level, Empty shelves stars 1.71 → 1.58, Peak rush 2.38 → 2.29 (HYPOTHESIS: the same card-price effect as Audit day; not separated). The scan before the yard fix had found the one gate jam the fix removes; the fix changed 4 of the 360 runs (that run's reputation 35.7 → 97.9; three others by a hair) | VERIFIED |
| Player build (2.10.0) | At c7879fe, and at 61e5a40 (the yard fix) for the bench: build clean; smoke run 0 errors; save check 5 of 5 points, every save loaded back as saved. The release build (section 8) repeats both | VERIFIED |
| The 2.9.0 busy save in the RC player | imported and played in the after pictures (04-06) | VERIFIED |
| Frame rate, 2.9.0 against the RC, interleaved A B B A | Quiet PC (nothing else running), 1920x1080 full screen, all four presets in each run, 28 runs: Intel at 15:00 and on the busy site 4 runs a build, Intel at 22:00 in rain and the RTX 2 a build. **Intel:** Low, Balanced and High within ±0.7 % in every case (run-to-run spread up to 1.5 %); Ultra +9.5 to +10.4 % (the row above). **RTX 5070 Ti:** every preset faster, +0.8 to +2.8 % (busy site Low 731 → 752 fps, its 99th-percentile frame 2.59 → 1.95 ms; Ultra 532 → 540). The main thread's time a frame is lower or level in every case (Intel busy site High 2.95 → 2.88 ms). The RTX gain fits the stored pallets and the townsfolk (HYPOTHESIS: not separated) | VERIFIED |
| **Round 2:** full test suite | On the merged branch (4fc29c5): 1461 passed, 36 failed, 25 skipped, every failure a comparison with the C# game's own recordings or the original's XP curve version; re-recorded (66965e0) and read (782bd07). On 66965e0, the code that ships: **1497 passed, 0 failed, 25 skipped**. With the yard fix (b7d8c93, and reworked, 8b909a4): 1498 passed, 0 failed (its own test added); no recording moved | VERIFIED |
| **Round 2:** `wareflow-sim acceptance`, `soak 30 --gate` | acceptance 19/19; soak gate passed: no stuck work, no stuck yard, no invariant violations, no game over; managed heap +0.1 MB over 30 days, peak working set 67.6 MB (66965e0, the code that ships); both also passed with the yard fix | VERIFIED |
| **Round 2:** `wareflow-sim peaks` | Staged door against the first RC's baseline: gates failed on two medians (grow revenue −6.8 %, grown reputation 89.9 → 86.3). Traced with 24 seeds the suite does not use to the careers drawing different offers once a door changes; those seeds were better on every median (section 3), so the baseline was re-recorded (b18d60f). Economy against that: gates passed, re-recorded (ab6d778). The yard fix: gates passed, 33 of 36 runs identical (two grow careers draw differently once one truck passes earlier), re-recorded (b7d8c93), and put back when the fix was taken out: the baseline that ships is ab6d778's | VERIFIED |
| **Round 2:** challenge play-outs, 360 runs | The code that ships (scan at 4fc29c5; a15db95 replays it run for run on 12 of them) against the first RC: game overs 0 → 1 and gate jams 0 → 1 (the same run: three trucks in each other's way, above), belt jams 14 → 18, reputation below 50 in 37 → 6 runs and below 20 in 6 → 1, stars 2.07 → 2.23, mean reputation 77.9 → 85.5, shipments 335 a run as before. The growing players: stars 2.38-2.63 → 2.63-2.78, reputation 73-81 → 86-89. Audit day 0.54 → 1.38 stars (reputation 50.6 → 90.1); Pharma's reputation 70.5 → 86.1; Flagship's belt jams 3 → 8 (stars 1.96 → 2.38). The doing-nothing player's stars 1.00 → 0.82 (it now has the bigger building costs and no growth to pay them) | VERIFIED |
| **Round 2:** player build | At b7d8c93 (with the yard fix, since taken out): Unity 6000.6.12f1 build clean (0 errors, 0 warnings), smoke run 0 errors, save check 5 of 5 points, every save loaded back as saved. The release build repeats all three from the merge commit | VERIFIED |
| **Round 2:** frame rate | NOT RUN: round 2 changes the simulation, its texts and a tooltip, no rendering code; the first RC's bench stands | NOT RUN |

## 5. Pictures

Each picture is 2.9.0 on the left and the 2.10.0 RC on the right, taken by the same HudShot steps in the editor on the
RTX at Ultra, except where it says otherwise. Most of what the audit changed is not visible in a still. These pictures
show the world drew the same: no change was meant to alter the look, and none did.

| Picture | What it shows |
| --- | --- |
| `01-hub-15-00.jpg` | A new career's parcel hub at 15:00 on day 1. The same picture: the sort hall, the loop sorter and the yard |
| `02-hub-sort-hall.jpg` | Close to a sorter in the sort hall at 15:00. One cage holds a different pallet on top: the simulation's day differs a little (the card prices and the hub fixes) |
| `03-hub-22-00-rain.jpg` | The hub at 22:00 in rain: lamp pools, the truck's headlights, wet ground. The same |
| `04-busy-regional-dc.jpg` | The busy save (Regional DC, ten forklifts, day 3 at 15:00) imported and loaded. The same |
| `05-busy-cutaway.jpg` | The busy save from further out: the hall, the yard and the street. The same; the stored pallets (now placed only when they change) stand where they stood |
| `06-busy-truck.jpg` | Close to a truck at the busy save's dock |
| `07-classic.jpg` | The classic three-dock building at 15:00. The same |
| `08-ultra-dlss-fix.jpg` | **The bug fix that shows.** The built player on the RTX at Ultra with DLSS, 08:01 on day 1: 2.9.0 draws a pale ground with outlines; the RC draws the world |
| `09-intel-ultra.jpg` | The built player on the Intel GPU at Ultra: 2.9.0 with 4x MSAA against the RC with SMAA and no depth priming. Edges are a touch softer with SMAA |
| `10-fault-card.jpg` | The built RC player with `-wareflowFaultTest`: the simulation throws once, play stops, and the card says the game stopped on an error and is not saved from here |

## 6. Prioritised roadmap

**Priorities:**

- **P0:** a player can lose a career or see a broken game;
- **P1:** the primary player value;
- **P2:** depth and polish;
- **P3:** later.

**SIM** marks a change that moves recordings or the peaks baseline. "Andrew" marks a decision that is his.

| ID | Item | Pri | Evidence | Effort | Notes |
| --- | --- | --- | --- | --- | --- |
| SAVE-FWD | Save forward compatibility. Keep the fields a newer release wrote (`[JsonExtensionData]` on GameState, Progress and the main entities), stamp the game version into the save and compare it, and read unknown values tolerantly (unknown value → null, unknown list item or key dropped). Until tolerant reading has shipped once, the next release must not write new enum values or kinds | P0 | VERIFIED (readiness #1, #2): an older release drops a newer release's fields at its next save. 2.10 only stops the damage report | M | Matters most once Steam betas and rollbacks exist |
| STAGED-DOOR | **Done in 2.10.0 (round 2, section 3).** The basic autopilot sends an outbound truck to the door where its load is staged, when that door is free and fits | P1 | VERIFIED (ops #1). 52-68 % of loads were staged at another door. 6 seeds: those loads fell (Eastport 66 → 23 %, Regional 68 → 15 %); shipments an hour +0.6 to +6.4 %, never lower | S, SIM | **Andrew:** it gives basic players part of what Operations software sells |
| OVERFLOW-SPOT | **Done in 2.10.0 (round 2, section 3).** The round 8 player's reputation collapse. (a) Never send a product with open orders or forecast demand to the overflow store; prefer slow stock. (b) Spot work refuses urgent and add-on orders the capacity forecast says cannot be met. (c) An advisor line | P1 | VERIFIED attribution (ops #2): Pharma, 6 seeds, mean reputation 36.1 with both; 56.3 with the overflow store off; 43.9 with spot work off | M, SIM | |
| OVERFLOW-REORDER | **Done in 2.10.0 (round 2, section 3).** Sending stock to the overflow store triggers a paid reorder of the same product. Refuse or warn below the reorder level, count the stored stock, and prefer a recall | P1 | VERIFIED (readiness #5): 12 free, level 8, send 8 → a supplier delivery and a $200 fee within 300 ticks | S, SIM | |
| OVERFLOW-TRIP | **Done in 2.10.0 (round 2, section 3).** Overflow trips ignore truck size and free rack room (a 60-pallet recall came as one van of capacity 60). Cap the trip at the biggest truck or split it; refuse when the racks cannot take it | P2 | VERIFIED (readiness #8) | S, SIM | |
| ECON-RUNAWAY | **Done in 2.10.0 (round 2, section 3).** Money stops mattering from level 6. Proposed: contract renewal pay +1 % instead of +4 %; running costs that grow with the site (forklift $14 → $30 an hour, facilities); the monthly star prize as 1.5 % of revenue instead of a flat $25k | P1 | VERIFIED problem (section 2.2); the effect of the proposal NOT RUN | M, SIM | **Andrew:** a balance direction. Moves the peaks baseline |
| ECON-XP | **Done in 2.10.0 (round 2, section 3).** National levels 5-8 come 2-3x faster than intended. Proposed XP steps 75k / 160k / 270k / 410k / 580k / 780k, only together with ECON-RUNAWAY | P2 | VERIFIED pace | XS, SIM | **Andrew** |
| ECON-L9 | **Done in 2.10.0 (round 2, section 3).** Levels 9 and 10 are thin. Swap the flagship (level 8 → 9) and four-offers (9 → 8) unlocks, and move the flagship challenge to level 9 | P2 | CODE-READ | XS | **Andrew** |
| YARD-LOCK3 | Three trucks each in the way of both others lock the yard for good: the deadlock breaker lets one into the next one's way and no further (round 2's scan: Make it pay, the growing player, seed 3, a game over). The two fixes tried freed it but left more low-reputation play-outs (section 3), so the next one should change only a cycle of three or more, found by following who blocks whom, and be measured on the 360 play-outs before it ships | P1 | VERIFIED (the saved run and `YardFreezeTests` are in 3ee8f01) | S, SIM | the first follow-up |
| ECON-RUNAWAY-2 | Money still runs away after round 2, though less: cash when level 8 comes is $1.54-2.04M (was $1.16-1.47M), because level 8 now comes 8-10 days later. Holding it under $1M at level 8 would take about $30-50k a day more in costs, or less revenue, from level 5. The last two national levels now take 10 and 12 days | P2 | VERIFIED (`wareflow-sim career`, 4 seeds, 50 days) | S, SIM | **Andrew:** how hard the late game should squeeze |
| ECON-REAL | The real business books looked lean in one 8-day career (revenue $31k a day against $66-74k on the classic books; cash −$24k on day 8). Measure 4 seeds over 20+ days before tuning | P2 | one seed only | S | |
| REP-SCALE | Reputation crashes at scale after level 7 in careers that pay every card (80+ → 3-30 within 1-3 days). Several clients leaving at once each cost 6 points | P1 | VERIFIED in 2.9.0 careers; NOT RUN on the RC | M, SIM | seed 20481 with the new prices still ended day 10 at reputation 40.6 |
| CHAL-AUDIT | **Done in 2.10.0 (round 2, section 3).** Audit day: score only on time and clean work, or have the scripted players stop signing during the audit; then recalibrate the stars | P2 | VERIFIED stars (0-0.17 for growing players in 2.9.0, the same on the RC). On the RC the growing players' reputation there fell (mean 66.9 → 50.6) with no jam. The cheaper card answers cause it: the RC run with 2.9.0's prices matched 2.9.0 run for run for the round 8 player (VERIFIED). The scripted players pay a card's highlighted answer whenever it leaves them $4,000, so they now pay for more; why that costs reputation in this challenge was not traced (HYPOTHESIS: more work taken on in the peak) | S | **Andrew** (what the challenge rewards). The audit's grade, which gives the stars, did not move |
| CHAL-SPOT | Spot market: reset its star thresholds from the measured medians | P2 | VERIFIED (0.83 stars on average in 2.9.0; 2.46 on the RC, the card prices) | XS | measure again after CHAL-PAY; it may need nothing |
| CHAL-PAY | Make it pay: recalibrate its profit stars now that card fees are lower | P2 | VERIFIED: the growing players' stars 1.25 → 2.50 on the RC; 3 stars are now common | XS | |
| TRAFFIC-MESH | Road traffic builds a lorry's mesh the first time its look appears (8-34 ms that frame). Build the looks ahead, a few a frame, or while the title screen shows | P1 | VERIFIED (sections) | S | the largest frame spike left. The RC already stops the second build of a braking lorry (70191db) |
| HUD-REDRAW | The HUD panel redraws in full every 0.4 s on a busy site (6.7-7.5 ms). Skip unchanged sections by signature (backlog HUD-COST) | P1 | VERIFIED (sections) | M | |
| CHARGE-BREAK | Take staff breaks while the forklift charges | P2 | VERIFIED mechanism; throughput within noise over 3 seeds | S, SIM | run 12 seeds first |
| CHARGER-BUMP | A low forklift takes the charger of an idle one charged to 90 % | P3 | VERIFIED (3.5-4 % of fleet time on big fleets); throughput within noise | XS, SIM | cheap; moves only runs with more forklifts than chargers |
| CHECKERS | Checkers idle half their paid hours. Size the roster to the peak of docked trucks, or let an idle checker help as a clerk | P2 | VERIFIED hours | S | real business payroll |
| HUB-SORTERS | Sorter accidents take whole sort shifts off for about 24 h and the hub has no fallback | P2 | HYPOTHESIS: 16 of 18 belt jams left had 0-2 sorters on duty | M, SIM | |
| HUB-DOOR-HOLD | A conveyor door can stay held while its room stays full (the player can send the truck away); `DockSystem.StorageRoom` counts free chutes as room | P2 | CODE-READ | S, SIM | |
| UNITY-LTS | Move to the Unity 6.7 LTS line when it is out, as a branch with the bench | P2 | | M | Andrew asked for the latest tools |
| TOOLS-UAC | Tool updates that need an administrator (the installers that raise UAC) | P3 | | XS | **Andrew** at the PC |

Measured and best left alone (ops lane):

- **Dispatch by priority, not nearest.** Banding by distance cut the extra distance but lost throughput.
- **The door cap of 2 forklifts.** Raising it lengthened the lane queues.
- **Chaining loads at a door.** Throughput was mixed: +5 % on some sites, −4 % on others.

## 7. What was not verified

- **A person playing.** No one played by hand. Every gameplay number is from scripted players on the headless
  simulation.
- **High with a temporal upscaler in the rain on a dedicated card.** The bug follows from the same cause as Ultra with
  DLSS, but no picture of it was taken (the smoke run has no rain).
- **The economy in a long career played by hand.** Round 2's economy was measured with scripted careers of 50 game days
  on 4 seeds, and the real business books on 2 seeds only.
- **Real business mode.** Measured on one seed only.
- **Why the yard fixes left more low-reputation play-outs.** The runs they changed went the same for hours and then
  apart, with no lock in them (HYPOTHESIS: a busy site tips over differently once one truck gets through earlier). Not
  traced, so neither fix ships.
- **Why Express lane and Full house lost reputation on the RC.** Probably the same card-price effect as Audit day, but it was
  not separated.
- **AMD GPUs and other Intel generations.** Only the PC's RTX 5070 Ti and Intel integrated GPU were measured.

## 8. The release candidate

Built on the PC from this branch's tip (the commit that adds this report; nothing uncommitted) by the session's
`release-2.10.0-rc\make.ps1`: a Unity 6000.6.12f1 batch build, a smoke run, the save check, then the installer with its
`latest.yml` and a portable zip with the same files. Nothing is pushed, tagged or uploaded, and nothing was installed.
Round 2 rebuilt it the same way from the round's last commit; the release itself is built the same way from the merge
commit on main.

The files are copied to `C:\Users\andre\Documents\WareFlow 2.10.0 RC\` with `SHA256SUMS.txt` and the build log (`make.txt`):

| File | What it is |
| --- | --- |
| `WareFlow-Setup-2.10.0.exe` | the installer (per user, as 2.9.0's) |
| `WareFlow-2.10.0-portable.zip` | the same files in a `WareFlow-2.10.0` folder, to run without installing |
| `latest.yml` | the updater's manifest. Publishing it is what offers 2.10.0 to 2.9.0 players: keep it back until the release |

**To try it without touching the installed game:** unzip the portable build anywhere and start `WareFlow.exe` with
`-wareflowSaveDir <an empty folder>`, so it neither reads nor writes the careers in `LocalLow`.

**The release** (Andrew's word, 2026-12-10: "Carry out recommend tasks then push and publish"): the branch is pushed,
merged by pull request, and the installer, `latest.yml` and the zip are published on both release repositories as
2.9.0's were, built from the merge commit.

**Rollback:** revert the branch's commits. A save made by the RC opens in 2.9.0 (no new save fields). A 2.9.0 player
that opens such a save sees nothing new; one that meets a value 2.10 does not write would still call it damaged, which
is the bug 2.10 fixes for the future.
