# WareFlow round 4: the real business

Built on branch `claude/project-thread-br73b8` off main `2a6b520` (2.4.0), on Andrew's PC in `.worktrees\business-4`.
Nothing is pushed. Three sibling threads run beside it (rendering, models and sound, warehouse operations); this one is
the money side: what a warehouse firm earns, what it spends, when the cash moves, its clients and its people.

Everything here belongs to a **career-level choice, "Real business"** (`Progress.business`): offered at New game (and
picked there by default), or switched on once for a running career from the Company tab. A classic career, every test
scenario, the acceptance run, the peaks gate and every save from before play exactly as in 2.4.0: nothing new is in their
state, nothing new runs, nothing draws from the game's random stream. Every roll the real business makes is a hash of the
career's seed (`Business.Roll`).

## The research behind it

How a real contract-logistics (3PL) warehouse makes and spends its money, against what the game did:

| | A real 3PL warehouse | WareFlow 2.4 (classic) | WareFlow real business |
| --- | --- | --- | --- |
| How work is priced | Fixed charge for space, systems and management plus variable rates for the labour (GXO's 10-K: "the fixed component is typically designed to cover warehouse, technology and equipment costs, the variable component ... volumes and associated labor costs"); open-book (cost plus ~6% fee) or closed-book contracts | A rate per pallet in and out | A fixed daily charge (a quarter of the expected value) plus per-pallet rates; strict/relaxed terms and counter-offers scale both |
| Price level | Won in tenders on price; annual increases of 2-5% (3.6% in a 2025 survey) | Generous (a well-run site makes ~45% of revenue) | Market rates a fifth below classic; indexed every April with the costs |
| When the cash comes | Invoices on Net 30-60; the gap between work done and cash received is the 3PL's main cash-flow problem; banks advance against invoices (invoice finance) | Paid in cash the moment the truck is delivered | Invoiced each midnight, due 1-3 game days later by client (a game week is a month); the bank advances 80% of invoices not yet overdue on top of the $15,000 overdraft, 12% a year on the overdrawn balance |
| Clients' credit | Credit checks; tiered terms; late payers; clients go into administration; a warehouse lien lets the warehouse hold and sell the goods for what it is owed | Not modelled | Clients rated A/B/C (half, a third, the rest): B sometimes late, C often late and may fail; a failing client stops paying two days before it goes under; the lien recovers 45% a day later; **Stop work** ends a non-payer's contracts with no fee or reputation |
| SLA penalties | Service credits off the monthly fees, capped (5-25% of fees; a sample clause: 2% a point below target, capped at 20%) | 45% of the shipment's revenue, uncapped, out of the cash | The same credits come off the client's invoice, capped at a quarter of it; damage claims uncapped |
| Labour cost | The largest cost; employers' burden (payroll taxes, pension, holiday pay) 18-35% on top of wages | Wages only, ~20-28% of revenue | Employer's on-costs 22% on own staff; labour comes to ~45-60% of revenue |
| Agency labour | Temps billed at pay plus a 25-40% markup | Peak crews and sick cover at +25% | The same rate covers every post being recruited for (or switch it off and run short) |
| Turnover | Warehouse turnover 35-49% a year (BLS-based figure); replacing a worker costs $3,000-10,000 and 4-12 weeks to full speed | Only strained Experts leave | Everyone may resign (40% a year base; ×1.8 below market pay, ×0.6 above, ×1.4 poor welfare, ×1.25 nights, rookies ×1.25, Experts ×0.6), working to the end of their next shift; the post is recruited for: 16 game hours and $600 (office: 24 h, $1,500), an operations manager cuts a quarter off |
| Property | Rent ~$9-10/sq ft/yr plus $1-3 NNN; leased warehouses pay rent quarterly or monthly in advance | One "Facility, equipment & energy" line, ~2% of revenue | Rent and rates (58%), insurance (7%), utilities (18%, dearer in winter), upkeep (9%) and systems (8%) of four times the classic figure; rent, rates and insurance a month ahead, the rest daily; insurance priced on the last fortnight's accidents (+25% each), 10% off for barriers and for safety training |
| Equipment | Forklift full-service leases $400-1,200 a month | $14 an hour per forklift | The same as a daily lease |
| Wages over time | Warehouse pay rises 3.5-5.5% a year | Fixed | April pay review: market pay +3.5-5.5%, price list 6 parts wages to 4 parts inflation (2-4%); running contracts keep their rates until they renew |
| Margin | GXO 2024: adjusted EBITDA 7%, operating margin ~2% | ~45% of revenue for a well-run site | ~25-30% EBITDA for a well-run site (the default-choice bot), ~0% for one that pays for every incident (the decide bot) |
| The books | Monthly P&L by line, EBITDA, depreciation, debtors, cash forecast, contract profitability | Today's figures only | The Company tab's accounts (below) |

Why not real margins outright: the game deals an incident card every half hour or so (repairs, reroutes, injury
claims); a real firm's 2-7% would make every career end in the first bad evening. The real business moves the
proportions most of the way (labour now dominates, the building is a real fixed cost, cash lags profit) and the
Finance view compares the player's EBITDA with a big firm's 7%. Going further is a decision for Andrew (see the end).

Sources (2025-2026, vendor surveys and filings; treat as indicative):
- Storage and handling rates: Red Stag Fulfillment, "3PL pricing explained" (redstagfulfillment.com), the 2025 Fulfillment Advisor survey cited there; warehousingandfulfillment.com rate survey (2025 average increase 3.57%, minimum monthly charges).
- GXO Logistics 10-K FY2024 (sec.gov) and FY2024 results coverage (ttnews.com, ti-insight.com): fixed and variable components, open and closed book, 7% adjusted EBITDA, ~2% operating margin.
- Open vs closed book and gainshare: Lewis Silkin (2024), warehousenews.co.uk, Benesch Law.
- Payment terms, invoice factoring, warehouse liens: Cleverence 3PL articles, Racklify encyclopedia, Hopstack glossary.
- SLA service credits and caps: Racklify (sample clauses), Tacto, Contracko.
- Labour: BLS-based turnover 49% (as cited by Opensend, Fountain), forklift operator median ~$20-21/h (BLS via staffing sites, Salary.com 2025), labour burden 18-35% (Patriot Software, Rippling, Payoneer), agency markup 25-40% (Instawork, Upwork), cost and time to replace a warehouse worker (PrideStaff, KPI Solutions, Zebra).
- Rent: Red Stag (Cushman & Wakefield Q2 2025 $9.12/sq ft), TenantBase (2026 $10.18), NNN $1-3/sq ft.
- Forklift leases: Conger, eLiftTruck, ClimbtheLadder guides.

## What was built

| Piece | Where | What it does |
| --- | --- | --- |
| The choice | New game → Business: Real business (default) / Classic; Company tab → Real business → Keep real books (a classic career, once, two presses) | `NewGameOptions.business`; `Network.StartRealBusiness` |
| Invoices and terms | `Systems/BusinessSystem.cs` | Revenue goes on the client's daily draft (Helpers.Earn); issued at midnight with its due date and its payment day (a hash: lateness by rating, accountants chase it down); paid into the cash on the day |
| Service credits | Helpers.Penalize | A client's late penalties and damage claims come off its invoice; credits capped at 25% of it when issued; a carrier's detention is still paid in cash |
| The bank | Helpers.CreditLimit | The account freezes at −$15,000 less 80% of the invoices not yet overdue; interest at 12% a year on the overdrawn balance, booked daily; every credit check, the top bar and the low-credit notices read the live limit |
| Clients' troubles | BusinessSystem.Troubles/Fail/Failures, Network.StopWork | A hashed chance a day by rating (B 0.15%, C 0.9%; not in the first five days, nor an opening client in its first term); two days without paying, then administration: what it owes is written off less 45% the lien brings back the next day, its contracts end at every site with no reputation lost, it stays away 21 days |
| Real costs | BusinessSystem.Run, PayMonthAhead | Rent, rates, insurance (accident-priced), utilities (seasonal), upkeep, systems, forklift leases accrue each tick into the day's costs; the daily ones are paid at midnight, rent/rates/insurance a month ahead; the chargers' electricity as before |
| Payroll | StaffSystem.PayWages | The wage bill accrues as before but is paid at midnight with the employer's on-costs (22% on own staff and the office) |
| Pricing | BusinessSystem.PriceTerms/RenewTerms | New offers, opening clients and renewals: market rate (0.8), price index, C-rated pays 5% more; a quarter of the value as a fixed daily charge; renewals indexed |
| Pay review | BusinessSystem.PayReview | Each April: market pay and the price list rise; Pay.Wage follows |
| People | `Systems/BusinessStaff.cs` | Resignations at midnight (at most two a site a day, none in the first three days); the roster recruits for a post with a lead time and a fee on hire; agency temps cover floor posts meanwhile (Staff tab switch); office desks wait |
| The accounts | `UiModel/BusinessViews.cs`, `Game/HudFinance.cs` | Company tab, first: the month's P&L (revenue by kind, credits, direct costs, gross margin, overheads, EBITDA, depreciation of a year's investment, interest, operating profit; last month too), cash and the bank with a seven-day forecast, debtors with Stop work, client margins (direct costs by pallets, overheads by billing), key figures (revenue and cost a pallet, labour share, EBITDA margin vs a big firm's 7%, debtor days, overdue share). Performance → Finances adds "Cash timing: invoices, payroll & rent" so the cash change still adds up to the dollar |
| Offers | ContractViews, HudPages2 | Pay shows "$300 a day fixed + $36 in · $54 out per pallet"; a Credit line gives the rating, what it means and the terms |
| Staff tab | HudFinance.RecruitmentSection | Posts being recruited for and when they start, who has resigned and when they leave, the agency cover switch |
| Daily target | Config/Daily | A profit target asks for 18% of the booked value on the real books (45% on the classic) |
| Tools | `wareflow-sim career ... --business` | The career run on the real books: debtors, limit, vacancies at each report; every month's P&L, client troubles and margins, key figures and fees by kind at the end |

## Calibration

Career runs (unit start, grow, network, 7 game days), real books:

| Run | Revenue (Oct) | EBITDA | Labour share | Lowest cash | End |
| --- | --- | --- | --- | --- | --- |
| seed 20481, cards left to default | $157k | 29% | 47% | about −$19k (limit −$49k) | fine |
| seed 777, cards left to default | $131k | 24% | 62% (Nov day 1) | about −$7k | fine |
| seed 20481, every incident paid | $150k | 0% | 58% | about −$7k | fine |

Classic careers are unchanged: the same career run before and after is identical line for line.

## Open questions for Andrew

1. **Real margins.** The real business lands a well-run site at ~25-30% EBITDA and a careless one at break-even. A real
   firm makes ~7%. Going there means fewer or cheaper incident cards on the real books as well; recommended to leave as is.
2. **Default at New game.** Real business is picked by default; Classic is one click away. Recommended to keep.
