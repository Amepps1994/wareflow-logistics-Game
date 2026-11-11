# WareFlow round 5, thread 3: the simulation made more real (stock, racking, the books)

Built on branch `claude/project-thread-m0inpy` off main `6a746dc` (2.5.0), on Andrew's PC in `.worktrees\sim-5`.
Nothing is pushed. Three sibling threads run beside it (rendering, the world, new features and content); this one takes
round 4's operations and business further, in the simulation (`unity/WareFlow/Assets/WareFlow/Sim`) and the HUD pieces
that show it.

The floor's pieces run in every career, classic books or real, as round 4's routines do. The money pieces run only on
the real books (`Progress.business`). Nothing runs while the guided first shift does. Every roll is a hash of the seed
and what it is about, never the game's random stream. Every new save field is optional and missing until it is used, so
2.5.0 careers, 2.x saves and 1.x exports load and play.

## The research behind it

What a real warehouse does that the game did not, and the numbers used (sources at the end):

- **Goods in against the advice note.** Every delivery comes with a despatch note or shipping notice saying what each
  pallet holds. A goods-in checker counts the pallet and notes any shortfall, overage or damage (the OS&D report) on the
  carrier's paperwork before signing; a clean signature accepts the delivery as stated, and a shortfall found later is the
  warehouse's to explain. Inventory accuracy problems mostly start at the receiving dock.
- **Stock record accuracy and cycle counts.** WERC's DC Measures track "inventory count accuracy by location": the
  median about 98.4%, best in class 99.5% or better. Most sites count continuously instead of shutting for a yearly stock
  take: fast movers (the A class) often, slow ones rarely.
- **Shipping short.** A pallet whose records say more than it holds goes out as the records say; the customer finds it
  short and charges back the units and an administration fee (retail chargebacks run $25 to $100). WERC's order picking
  accuracy: median about 99.3%, best in class 99.9%.
- **Customer returns.** A fulfilment warehouse holding a retailer's stock takes its customers' returns back, inspects
  and grades every item, restocks the good ones, sends the rest for disposal and charges the client a few dollars an
  item. Online retail sees a fifth or more of its sales come back; high street far less.
- **Racking (HSG76, SEMA's code of practice).** Forklift impacts cause most racking damage, and most go unreported.
  Damage is graded green (within limits: record and watch), amber (repair within four weeks; do not refill the bay) or
  red (offload at once and isolate until repaired). A competent person inspects weekly and an expert yearly. Repairs
  cost $1,500 to $4,000 an upright; an unreported impact that ends in a collapse costs far more.
- **The shrinkage allowance.** The goods a warehouse holds belong to its clients. A contract lets a small share of what
  it handles go missing (0.5 to 2% of the inventory's value is the usual range) before the warehouse pays for the loss.
- **Corporation tax (UK).** 25% main rate on the taxable profit; plant and machinery is deducted in full the year it is
  bought (full expensing, permanent since 2023); a loss is carried forward against later profits; large companies pay
  by quarterly instalments.
- **Insurance.** Employer's liability pays an injured worker's claim and goods-in-custody cover pays for goods damaged
  in the warehouse's care, above the policy's excess; claims load the next premium.
- Read and left out: audits and accreditations (thread 4 builds them), carrier scorecards (the player chooses no
  carriers, so a scorecard would only be a table), a seasonal demand curve beyond the existing peak season (it would move
  every classic opening's volumes), VAT (a pass-through that adds a quarterly payment and nothing to decide).

## Where it applies

Every new career and every site opened now is a parcel hub (`Warehouse.NewHubBuilding`): its "racks" are holding rows on
the floor, and everything that comes in goes through the sort hall, where a sorter scans it. The pieces below were built
for both kinds of building, and say where each one bites:

- at a **hub** (every career a player starts): goods-in counts at the sort scan, cycle counts of the goods in the holding
  rows, shipping short, customer returns graded at the sort, and the real books' pieces;
- at a **rack building** (the classic three-dock building: 1.x careers imported, the editor's classic opening, the tests):
  all of that plus the racking, the dock checker's count at the door, and goods-in shorts slipping through unchecked.

## What was built

| Piece | Where it lives | What the player sees | Numbers (all in `Config/StockControl.cs`) |
| --- | --- | --- | --- |
| Goods in against the advice note | `StockSystem.Advise`, `.Received`, `.Sorted`; hooks in `ScheduleSystem.ScheduleInbound`, `ForkliftSystem.DoPick`, `ConveyorSystem.Load`, `StaffSystem.FinishSort` | Now and then a goods pallet comes in a few units short (or one or two over). A dock checker at the door (or the sorter at the sort scan, at a site that sorts) counts it and notes it on the delivery note: the records are right and the supplier makes it good ("Goods in: PAL-1234 short" in the bell). With nobody counting, it is signed for unchecked and the records keep the advice note's count; its pallet panel says so | 6% of goods pallets short by 3-10% of their units, 2% over by 1-3 units |
| Stock record accuracy | `StockSystem.Accuracy`, `UiModel/StockControlViews` | Stock tab → Stock control: the share of rack (or holding-row) pallets of goods whose records match, against WERC's median and best in class; the real books' key figures too | Median 98.4%, best in class 99.5% |
| Cycle counts | `StockSystem.BookCount`, `.Counted`; hook in `ForkliftSystem.DoScan` | In a quiet moment (a forklift free that no waiting job would take) the system books a count of the pallet longest uncounted for its demand class; a forklift drives to it and scans it, and its records are put right ("Cycle count: PAL-1234 6 short" in the bell). A switch in the Stock tab turns them off | At most 3 an hour, one at a time; due after 6, 12 and 24 game hours (A, B, C) |
| Shipping short | `StockSystem.Loaded`, `.ShortClaims`; hooks in `ForkliftSystem.DoDrop`, `ShipmentSystem` | A pallet whose records say more than it holds goes out as the records say: the delivery notice says "6 units short of the records", the customer claims the units at their value and a fee, and it is no perfect order. This is what an ignored "Inventory mismatch" card now leads to, unless a count gets there first | $40 a pallet plus the units' value (the career's difficulty applies), reputation −0.25 a pallet |
| Customer returns | `StockSystem.Advise`, `.ScanFactor`, `.Sorted`; hooks in `StaffSystem.SortBeat`/`FinishSort` | At a site that sorts, now and then a retail client's delivery is a load of its customers' returns ("Northgate Retail's customers (returns)"). The sorter grades each pallet at the scan, which takes twice as long; the unsellable units go to the client's disposal and the client pays for the grading | Retail 8% of deliveries, electronics 6%, hardware 4%, healthcare 2%; 5-30% of the units unsellable; $60 a pallet graded |
| Racking damage | `Systems/Racking.cs`; hooks in `ForkliftSystem.DoPick`/`DoDrop`, `Helpers.SlotFree`/`StorageCounts`, `EventSystem`, `ForkliftCommands.ForkliftStoreAt` | Rack buildings only. A forklift setting down or lifting a pallet now and then knocks an upright: green is recorded; amber keeps the bay from being refilled until the racking contractor's next visit repairs it; red has the bay unloaded at once and a card asks "Call out the contractor" or "Wait for the routine visit". A driver may report a knock at once; otherwise the morning rack walk at 06:30 finds it. A red bay nobody knows about, still loaded, may come down (its pallets damaged, on the accident record). The Stock tab lists the bays out of use; a rack position's panel says why it is out | 0.3% a rack handling (×1.5 rookie, ×0.6 expert, ×1.3 lead foot, ×0.8 eco driver, ×1.4 on the pallet bonus, ×1.25 in the small hours, ×0.6 with safety training); 55% green, 33% amber, 12% red; reported at once 40% (70% with training); routine repair after 20 h for $350, call-out within 2 h for $900 (both at the site's scale); collapse 1% an hour, $2,500 and 8 h to rebuild, reputation −4 |
| The shrinkage allowance | `BusinessSystem5.SettleShrinkage`; hook in `BusinessSystem.CloseDay` | Real books only. Each client's goods found missing at counts (net of what turns up) are kept against half a percent of the value of the goods received for it in the month; past it, the difference comes off its invoice at the month's end ("Stock losses: Northgate Retail"), a P&L line "Stock losses over the allowance" | 1.5% of the goods received |
| Corporation tax | `BusinessSystem5.Taxes`, `TaxableProfit`; hook in `BusinessSystem.CompanyClose`; `UiModel/BusinessViews5` | Real books only. Each career month is assessed as it closes: 25% of the taxable profit (the operating result before depreciation, less interest and less what was invested, deducted in full), after losses carried forward. The tax is set aside and paid on the first days of January, April, July and October ("Corporation tax paid"). The accounts show "Corporation tax" and "Profit after tax" under the operating profit (an estimate while the month runs), the cash forecast the quarter's payment, the key figures what is set aside, carried forward and paid | 25% |
| Insurance excess | `BusinessSystem5.InjuryClaim`; hook in `SafetySystem.Accident`; `Racking.Collapse` | Real books only. An injured worker's claim costs the company the excess, the employer's liability insurer pays the rest; a racking collapse the same with goods-in-custody cover; both go on the accident record that prices next month's premium (round 4) | $500 excess (a classic career pays the $1,500 claim as before) |
| The day report | `StockDay`, `DayRecord.stock`, `DayReport.stock`; `HudOverlays` | A "Stock and racking" line: goods in and how many were counted, returns graded, cycle counts and what they put right, pallets shipped short, knocks and bays found damaged | |

## Balance and gates

The floor's pieces run in every career, so they move the classic careers and the peaks suite. The first version cost
more than it should: a pallet the "Inventory mismatch" card had flagged and the player left as it was (the card's default
when it lapses) went out short and its customer claimed for it, so the peaks bot's penalties doubled and two gates failed
(Grow-reload's on time and revenue). Real warehouse systems lock a location with a variance until it is recounted, so now
the system recounts a flagged pallet at once (just behind a put-away) and keeps it from orders meanwhile; a short shipment
is left for what truly slips through (a pallet signed for unchecked, or one already picked for an order when its card
came up). Grading returns at three times a scan held the sort lanes too long at the hubs, so it is twice a scan.

The peaks suite (36 runs over several game days each, the career bot playing) on the finished branch against the 2.5.0
baseline, medians:

| Scenario | Runs | Collapsed | Reputation (lowest) | On time % | Revenue $ | Penalties $ | Shipments | Dock dwell p95 (game min) |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| grow | 12 | 0 → 0 | 92.1 (90.2) → 91.0 (88.1) | 93.8 → 92.9 | 193,107 → 191,990 | 11,797 → 11,982 | 669 → 668 | 33.9 → 35.4 |
| grow-reload | 6 | 0 → 0 | 92.3 (90.2) → 91.0 (88.1) | 94.7 → 92.0 | 193,389 → 192,649 | 11,689 → 13,300 | 668 → 677 | 33.9 → 35.7 |
| grown | 6 | 0 → 0 | 89.8 (73.7) → 87.4 (55.6) | 92.0 → 89.3 | 162,511 → 162,078 | 16,820 → 22,171 | 382 → 394 | 48.8 → 49.8 |
| regional10 | 6 | 5 → 4 | 24.5 (0) → 30.4 (4.6) | 64.3 → 69.6 | 192,278 → 188,128 | 39,199 → 39,957 | 244 → 250 | 80.9 → 81.8 |
| regional4 | 6 | 0 → 0 | 76.6 (57.4) → 82.4 (78.7) | 79.4 → 86.6 | 133,874 → 132,880 | 13,460 → 11,679 | 171 → 168 | 49.6 → 50.5 |

Every gate passes against 2.5.0's baseline except Grow-reload's dock dwell (35.7 against 33.9 game minutes, just past the
5% the gate allows): the hubs' sorters spend longer on a returns delivery, so its truck stands a little longer. Nothing
collapses that did not before (Regional 10 5 to 4). Revenue and shipments move within 3%, on time and reputation within
the suite's run-to-run noise (the medians swing several points from a one-tick difference). Turning each piece off in
turn (an experiment switch, taken out again) showed returns as the dwell's cause and the recount as the claims' cure.
Two quieter count rules were tried and left out: no counts at a shift's handover, and none while a truck is at a
door. Each moved the suite by chance more than it helped (one run had Grown's reputation 5 points down, the other a
collapse in Grow and in Grown), so counts keep the plain rule: a forklift free that no waiting job would take.
`tests/fixtures/peaks/baseline-hub.json` is re-recorded from this branch (its `made` says so) and the gates pass against it.

The real books, the career bot over 25 game days from the small unit (`wareflow-sim career 600 <seed> 0.85 24 unit
<cards> grow network --business`):

| Run | Revenue | EBITDA by month | Stock losses over the allowance a month | Corporation tax |
| --- | ---: | --- | --- | --- |
| 20481, cards left to lapse | $982k | Oct 33%, Nov 32%, Dec 27%, Jan 47% | $3.3k to $5.3k | $10.1k paid (Nov, Dec), $24.5k set aside for January |
| 777, cards left to lapse | $907k | Oct 39%, Nov −1%, Dec 36%, Jan 37% | $0.5k to $2.3k | $2.3k paid; November's loss carried forward |
| 20481, every card's paid option taken | $524k | Oct 2%, Nov −24%, Dec −31%, Jan 14% | $3.3k to $4.9k | none: $90k of losses carried forward |

What it shows: the stock losses come mostly from the inventory mismatch cards (the game loses stock far more often than
a real warehouse), so the allowance is at the generous end of real contracts' range; a growing company pays little tax
while it invests (full expensing) and more once it stops; the bot that pays for every incident loses money, as it did in
round 4. The same seed on main ended its career on day 18 while this branch's ran all 25 days, which says more about how
far one changed tick carries over 25 days than about either.

## Checks

- Unit tests at the tip: 1,300 passed, 0 failed, 25 skipped (1,325). Main 6a746dc: 1,276 passed, 0 failed, 25 skipped (1,301).
  The 24 new tests are this round's.
- New tests: `unity/Sim/WareFlow.Sim.Tests/Sim5/StockControlTests.cs` (24): goods in against the advice note, counted
  at the door or left for the sort scan, returns loads and their grading, cycle counts (booked in quiet moments, at most
  three an hour, one at a time, off with the switch), the immediate recount of a flagged variance, record accuracy,
  shipping short and its claim, amber and red racking damage, the call-out, the rack walk, a collapse, no racking at a
  hub, the strike chance, the day's record and report, nothing in the guided shift, saves with and without it, taxable
  profit, the monthly assessment and quarterly payment, books from before tax, the shrinkage allowance and the excess.
- The C# game's own recordings, made afresh in one change (ea9863e): sim-cs, views-cs, storage-cs, traffic-cs,
  trafficCause-cs, dayReport-cs, offPeakAdvice-cs, serviceAdvice-cs, saves-cs, soundscape-cs, harness-cs and
  invariants-cs.
- Acceptance: 19 of 19.
- Peaks: the gates pass against the re-recorded baseline; against 2.5.0's they fail only on Grow-reload's dock dwell
  (35.7 against 33.9 game min), as the table above says.
- Soak (`soak 30 --gate`): passed (no stuck work, no stuck yard, no invariant violations, no game over).
- Old saves: every new field is optional and missing until used; the save tests' 1.4.0 to 1.11.0 saves load and play, and a
  fresh game's save holds none of it until something happens (StockControlTests.Saves).
- Player: the Windows player built (183 MB, 0 errors, 0 warnings, commit ea9863e, the sim as it is now), its smoke run
  wrote its picture with 0 errors logged, and the save check passed 5 of 5.
- Not checked: a person playing it; a frame-rate bench (nothing new is drawn in the world, only panel text and a card).
- Six existing tests switch the cycle counts off in their set-up (039f3b5 and the commit after it): the pre-use check
  test, three ported staff tests and two ported forklift tests (the idle fleet, a holding forklift at the shift change)
  expect the forklifts idle or the walkway clear at a moment a quiet site now spends counting. The ported
  "mismatch left as it was" test now checks the system's free recount instead of a paid one.

## Open questions for Andrew

1. **Corporation tax at 25%** (the UK main rate) on the real books. A growing company pays little while it invests (full
   expensing); the 25-day careers paid $2k to $10k and set aside up to $24k for the quarter. Recommended: keep.
2. **The shrinkage allowance at 1.5%** of the goods received. The inventory mismatch cards lose stock far more often than
   a real warehouse does, so at the 0.5% real contracts often use, careers paid about 5% of revenue for it; at 1.5% it is
   $0.5k to $5k a month. Recommended: keep; `ALLOWANCE.share` is the lever.
3. **The mismatch card's Ignore** now has the system recount the pallet for free (and hold it from orders), so the paid
   Recount only makes it quicker. Recommended: keep; the alternative is a short shipment and its claim whenever the
   card lapses.

## Pictures

Taken with the editor's batch pictures (HudShot, `-shotSelect` with this round's `sim5:` steps; the red knock and the
short pallet are made by the debug tools for the picture, everything else is the game's own):

1. ![The hub's Stock control](pictures/01-hub-stock-control.jpg) The parcel hub at 16:59 on day 1: Stock tab → Stock
   control. Every pallet of goods in the holding rows matches its records; 23 pallets in today, 5 short or over noted at
   the sort; the cycle counts switch, and 13 counts made today.
2. ![A cycle count](pictures/02-cycle-count.jpg) FL-02 on its way to count PAL-1046 in Holding row 3 at 18:16 ("Current
   job: Cycle count").
3. ![The racking card](pictures/03-racking-card.jpg) The classic building: FL-01's driver reported knocking Rack 1 · bay 1,
   red. The card offers the call-out ($900) or the routine visit; the position's panel says it is out of use.
4. ![A pallet signed for unchecked](pictures/04-signed-for-unchecked.jpg) PAL-1001: 57 units counted, 60 on record,
   signed for unchecked at Dock 1; "Recount · $120" under Put it right.
5. ![The racking section](pictures/05-racking-section.jpg) The classic building's Stock tab: record accuracy 96.7% (29 of
   30 pallets), and the Racking section listing the red bay out of use until the contractor's visit.
6. ![The accounts with tax](pictures/06-accounts-tax.jpg) A hub switched to the real books, 09:16 on day 2: the Company
   tab's accounts with "Corporation tax (to set aside)" and "Profit after tax" under the operating profit, and "Other
   (collections, returns grading)" in the revenue.
7. ![The day report](pictures/07-day-report.jpg) Day 2's report: "Stock and racking: 45 pallets of goods in (6 noted
   short or over); 2 pallets of customer returns graded; 31 cycle counts, 7 put right."

## Sources

- WERC DC Measures (inventory count accuracy by location, order picking accuracy), as summarised by Yale Materials
  Handling (2025 report: best in class 99.5%) and Honeywell (2018: median 98.4%, order picking median 99.3%).
- Racklify encyclopedia (shrinkage allowance, OS&D procedures, 3PL contracts), Red Stag Fulfillment (3PL shrinkage),
  Cleverence and Package X (receiving errors and inventory accuracy).
- Logistics Matters, Bureau Veritas and SEMA guidance summaries (racking inspections, red/amber/green, the four-week
  rule, HSG76's Person Responsible for Racking Safety); Dexory and repair vendors (impact and repair costs).
- GOV.UK guidance as summarised by PwC tax summaries and accountancy firms (25% main rate, full expensing, marginal
  relief); employer's liability and warehouse legal liability policy summaries (QBE, JMG).
