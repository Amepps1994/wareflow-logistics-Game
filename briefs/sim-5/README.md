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

(filled in after the runs)

## Sources

- WERC DC Measures (inventory count accuracy by location, order picking accuracy), as summarised by Yale Materials
  Handling (2025 report: best in class 99.5%) and Honeywell (2018: median 98.4%, order picking median 99.3%).
- Racklify encyclopedia (shrinkage allowance, OS&D procedures, 3PL contracts), Red Stag Fulfillment (3PL shrinkage),
  Cleverence and Package X (receiving errors and inventory accuracy).
- Logistics Matters, Bureau Veritas and SEMA guidance summaries (racking inspections, red/amber/green, the four-week
  rule, HSG76's Person Responsible for Racking Safety); Dexory and repair vendors (impact and repair costs).
- GOV.UK guidance as summarised by PwC tax summaries and accountancy firms (25% main rate, full expensing, marginal
  relief); employer's liability and warehouse legal liability policy summaries (QBE, JMG).
