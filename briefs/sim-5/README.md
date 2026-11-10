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

## What was built

(table filled in below)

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
