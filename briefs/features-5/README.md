# WareFlow round 5: new features that grow the game

Built on branch `claude/project-thread-hblbs0` off main `6a746dc` (2.5.0), on Andrew's PC in `.worktrees\features-5`.
Nothing is pushed. Three sibling threads run beside it (rendering, the world's models and sound, real operations and
business); this one is the "add extra things" half of Andrew's round 5 ask: new features and content that make the
game bigger, while fitting a realistic logistics game.

Everything new is opt-in or reads what a career already keeps, and nothing new draws from the game's random stream,
so a classic career, every test scenario, the acceptance run and the peaks suite play exactly as on 2.5.0, and old
saves load with nothing new in them. No fixture and no peaks baseline was re-recorded.

## What players of comparable games miss, and what WareFlow lacked

The research (sources at the end) and the earlier rounds' reports pointed at the same gaps:

| What comparable games offer | Seen in | WareFlow 2.5.0 | Built here |
| --- | --- | --- | --- |
| Certificates and inspections that gate better work (food safety, medicines, security, dangerous goods) | Real 3PL practice; Two Point Hospital's and Theme Hospital's inspections and ratings | Not modelled: every client takes any site | **Accreditations and audits**: five schemes earned site by site in a day's audit, graded AA to D |
| New client industries and goods as the game goes on | Tycoon games' unlockable content | 16 clients, 12 goods, fixed since 1.x | **Five specialist clients and their goods** (car parts, confectionery, smartphones, frozen vaccines, lithium batteries), only at accredited sites, at specialist rates |
| Achievements for every system, not just the first ones | Steam-era management games | 30 achievements, none for research, the league, the real business or anything newer | **13 company achievements** |
| In-game help for complex systems | Two Point's advisors; Frostpunk's and Cities' guides | The controls help and the guided first shift; nothing on the systems added since | **The Handbook** (13 pages) and **the advisor** (11 first-time tips) |
| More scenarios with stars | Two Point, Jurassic World Evolution, RollerCoaster Tycoon | Six challenges | **Three new challenges** built on the new content |

## Accreditations and audits

Real contract-logistics sites hold certificates to win work in particular trades, and each is earned site by site in
an audit. BRCGS Storage & Distribution grades its audits AA to D on the count and class of non-conformities, with a
"+" when the audit was unannounced, and certifies for a year (six months after a D). ISO 9001 is the general quality
standard most 3PL clients ask for and the food and medicines standards build on; TAPA FSR certifies sites that hold
high-value goods (cameras, controlled doors, no unexplained losses); GDP is the regulator's Good Distribution Practice
for medicines (mapped and monitored temperature-controlled storage); ADR covers dangerous goods (a safety adviser,
trained crews, segregated storage).

| Scheme | Opens at | Needs first | Fee | The auditor looks hardest at | Specialist client (goods) | Trades that pay more |
| --- | --- | --- | --- | --- | --- | --- |
| ISO 9001 quality management | level 1 | nothing | $4,000 | on time and in full, stock records, housekeeping | Castlegate Motors (car parts) | retail, hardware, industrial, construction, packaging: +4% |
| BRCGS Storage & Distribution | level 2 | ISO 9001 at the site | $6,500 | the cold chain, damaged stock, housekeeping | Crestwood Confectionery (confectionery) | grocery, frozen food, food service: +6% |
| TAPA FSR facility security | level 2 | the Gate number-plate cameras research | $7,500 | stock losses, the gate, damaged loads | Apex Mobile (smartphones) | electronics: +6% |
| GDP for medicines | level 3 | ISO 9001 at the site, a cold room | $9,000 | the cold chain above all | Meridian Pharma (frozen vaccines) | healthcare: +8% |
| ADR dangerous goods approval | level 4 | a hazard cage, safety training | $8,000 | accidents and near misses | Voltcell Energy (lithium batteries) | chemicals: +8% |

How it plays (Company tab → Accreditations, a card per scheme for the site on screen):

- **Book** an audit and pay the fee (a fee of the day). Announced, the auditor comes at 08:00 the next morning (the
  same morning if booked before 06:00) for eight game hours. **Unannounced**, they arrive on one of the next three
  days between 07:00 and 10:00, without warning; a pass then shows as "AA+" and earns one more point of reputation.
  One audit at a time a site.
- **The auditor's day.** Once a sim second they look round and write down what the site's own counters show since
  they arrived: an accident is always a major finding; a frozen pallet out of the cold chain past its limit is major
  under BRCGS and GDP; stock written off at a recount is major under TAPA; near misses are a minor finding for every
  two (every one under ADR); over-full racks (97 % of the general positions) are a minor one, once. When they leave,
  the service is judged: on time 95 % or better is clean, 90-95 % a minor finding, 80-90 % two, below 80 % a major
  one, on the shipments in the window (with the day before's records read too when the window saw fewer than six);
  orders that went out on time but short or damaged are a minor finding for every two.
- **The grade.** A major finding counts as four minor ones: AA up to 1 point, A up to 3, B up to 5, C up to 8, D up
  to 11; three majors or more points fail the audit. Reputation +2 for AA, +1 for A and B.
- **The certificate** runs 42 game days (six months of the site calendar; 21 after a D). The renewal can be booked in
  its last seven days and runs on from the old end. A reminder comes three days before the end; then it lapses. A
  failed audit withdraws a running certificate, and the scheme takes a new booking two days later.
- **What it does.** A certified site is offered its scheme's specialist client, who works only with certified sites
  and pays 30 % over the usual rates, and its trades' offers there pay 4-8 % more (the offer card says so on a
  "Certified" line). A specialist client will not renew where the certificate has lapsed.

Everything is in new files (`Sim/Config/Accreditation.cs`, `Sim/Model/Features5.cs`, `Sim/Systems/AccreditationSystem.cs`,
`Sim/Simulation/NetworkFeatures.cs` on tick slot 21, `Sim/Commands/AccreditationCommands.cs`,
`Sim/UiModel/AccreditationViews.cs`, `Game/HudAccreditation.cs`). Timings are hashes of the site's seed and the
audit's number; the record (`Progress.accreditation`) is missing until the first booking.

## Specialist clients and goods

Five clients and five goods, appended to the lists, offered only at a site holding their scheme (they are filtered
out of the offer pool before the draw, so no other site's draw moves) and never in a site's opening stock:

| Client | Line of business | Style | Goods (new in bold) | Storage |
| --- | --- | --- | --- | --- |
| Castlegate Motors | Automotive | express (just in time) | **Car parts**, plastic containers | general |
| Crestwood Confectionery | Confectionery | steady | **Confectionery**, cardboard boxes | general |
| Apex Mobile | High-value electronics | express | **Smartphones**, electronics | fragile |
| Meridian Pharma | Pharmaceuticals | express | **Frozen vaccines**, nitrile gloves | cold room |
| Voltcell Energy | Dangerous goods | bulk | **Lithium batteries**, plastic containers | general racks (class 9 dangerous goods; the 4-position hazard cage would choke a bulk client) |

Each new good has its own colour and an existing load style (crates, cartons, the fragile boxes, the frozen cartons),
so nothing new is drawn in the world; their suppliers (the clients' own plants and import depots) bring them in.

## Achievements

A fourth group, "The company", follows the original thirty (whose ids and order Steam relies on are unchanged):
Research and development, A company with a focus, Fully researched (ten projects), Top of the table, The big league
(a month in the National league), Award winner, Trophy cabinet (ten trophies), Certified, AA+ (unannounced), Fully
accredited (all five at once), Specialist (sign a specialist client), Key account, Learning culture (five people back
from a course). Each reads records the career already keeps, so a career from before earns its own quietly at the
first check, as the other groups do. The 13 new ids need adding in Steamworks when the App ID exists.

## The Handbook and the advisor

The help dialog (the controls) gains a second page, **Handbook**: thirteen pages, from getting started to clients and
contracts, the yard, stock, people and shifts, forklifts and energy, money (classic and real books), growth,
research, the league, accreditations, challenges, and incidents, weather and seasons. Every figure on them is read
from the game's own configuration (Sim/UiModel/Handbook), so they stay true when a number is tuned.

**The advisor** is a card in the left column that explains a part of the game the first time it matters at the site
on screen: the Company tab (day 2), certificates (day 3 with a good name), an audit booked, the first league month, a
client asking for more, a warned incident, frozen goods on the clock, the real books, peak season coming, a
certificate to renew, rest breaks. Each shows once on this computer (kept with the settings, never in a save): Read
more opens its Handbook page, the tab link opens its tab, No more tips turns the advisor off (the Handbook turns it
back on or shows every tip again). Quiet for the first 45 seconds of a session and 90 seconds between tips, never
during the guided shift, never by itself in a batch run.

## Challenges

Three more, placed in the list by the stars that open them (nine in all, 27 stars). Targets set as in round 3 from
`wareflow-sim challenge` play-outs on seeds 20481, 7, 99 and 1: one star, as a rule, for the autopilot left to itself
("idle"), two for the career check's player ("grow", which signs clients, buys and answers cards), three for more than
that player's best. The tool now prints an audit's grade and findings.

| Challenge | Start | Days | Measure | Stars at | Opens at | Idle (4 seeds) | Grow (4 seeds) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| Audit day | Riverside Hub, level 2, day 12 (the first day of peak season), ISO 9001 held, the BRCGS auditor booked for 08:00 on day 13 | 2 | the audit's grade | D / B / AA | 3 ★ | A, fail, D, C | fail, D, fail, fail |
| The pharma contract | Eastport Cold Chain, level 3, ISO 9001 and GDP held, Meridian Pharma signed | 4 | operating profit | $25k / $50k / $85k | 7 ★ | $33k-45k | $53k-81k |
| Dangerous goods | Regional DC, level 4, ADR held, safety training, Voltcell Energy signed | 3 | shipments on time | 90 / 200 / 275 | 12 ★ | 124-148 | 227-261 (one bot run overcommitted and went under) |

Audit day was first tried on day 1 of a quiet Riverside: the autopilot passed at B to AA with 91 shipments in two
days, while the busy "grow" player failed (busy floors make near misses and accidents). Moved into peak season, the autopilot's grades spread from a fail to an A, and the stars ask for a prepared floor: pedestrian barriers
and safety training before the auditor comes, racks kept below full, the work kept on time. What the auditor finds is
the game's own near misses and accidents: on a busy day the floor sees eight or more near misses and one or more
accidents in eight hours, which is why an audit is a real test.

## Checks

| Check | Result |
| --- | --- |
| Full test suite (6d71bb7) | 1,304 passed, 0 failed, 25 skipped of 1,329 (main 6a746dc: 1,276 / 0 / 25 of 1,301); 28 new tests in `Features5/` (accreditations 13, achievements 5, Handbook and advisor 3, challenges 4, plus the ported tests' new counts); no recording moved, none re-recorded |
| An earlier full run (da7227e) | 1,302 passed, 2 failed (the Steam docs still said 30 achievements; fixed to 43) |
| `wareflow-sim acceptance` | 19 of 19 |
| `wareflow-sim peaks` against `tests/fixtures/peaks/baseline-hub.json` | gates pass; 130 of 130 summary values and all 36 runs' figures (180 of 180) equal to the baseline: classic play has not moved |
| `wareflow-sim challenge` for the three new challenges | the tables above |
| Windows player (93146c5) | built, 183.4 MB; smoke run 0 errors; save check 5 of 5; Steam self-test 111 of 111 |
| Game code in Unity 6000.6.8f1 | compiles, 0 errors; HudShot pictures above |

Not run: a frame-rate bench (nothing new is drawn in the world: the new goods use the existing load models with their
own colours, and everything else is HUD); a person playing an audit or the new challenges end to end.

## Pictures

HUD pictures from the editor's batch mode (HudShot, 1920 × 1080 scaled to 1600 wide), in `pictures/`. The
certificates in 01 and 02 are set up for the picture with the `f5:` steps (a certificate granted, an audit three
hours into the auditor's day); everything after that is the game's own.

1. `01-accreditations.jpg`: the Company tab's Accreditations at Southfield: ISO 9001 held at AA+ (unannounced,
   no findings), the BRCGS auditor on the floor with one minor finding so far and the day's progress, TAPA held at A
   with its last audit's two minor findings, GDP greyed with what it needs.
2. `02-specialist-offer.jpg`: five game hours later the Contracts tab has two offers the ISO 9001 certificate
   brought by itself: Castlegate Motors (car parts), a specialist client at 30 % over the usual rates, and Kingsport
   Packaging with the certified site's 4 % premium, each on its "Certified" line.
3. `03-handbook.jpg`: the help dialog's Handbook page on accreditations and audits, with the thirteen pages listed.
4. `04-advisor.jpg`: the advisor's card in the left column ("Certificates win work"), with Read more, the Company
   tab link and No more tips.
5. `05-company-achievements.jpg`: the Goals page's new "The company" group, two earned (a research project and a
   company focus), with their notices on the left (5 and 6 of 43).
6. `06-challenges.jpg`: the title screen's Challenges, nine of them and 27 stars, the three new ones in their places.
7. `07-audit-day.jpg`: Audit day starting at Riverside Hub on day 12, peak season begun, the challenge card with
   its three grades on the Company tab.
8. `08-pharma-contract.jpg`: The pharma contract at Eastport: Meridian Pharma signed (frozen vaccines and nitrile
   gloves, $8,623 a day).
9. `09-dangerous-goods-stock.jpg`: Dangerous goods at the Regional DC an hour and a half in: 240 lithium batteries
   in stock beside the other clients' goods.

## Merge notes for the release thread

- **No fixture and no peaks baseline re-recorded here.** Thread 3 (sim-5) expects to re-record the C# fixtures and
  the peaks baseline; take its recordings as they are, and if the merged tree's tests then differ, re-run the recorders
  on the merged tree (nothing in this branch runs in a fixture scenario: no audit is ever booked in one).
- **Shared files, each a line or a few** (all additive): `Sim/Systems/ContractSystem.cs` (MakeOffer: pool filter and
  `AccreditationSystem.Price`; the renewal condition gains `AccreditationSystem.Renews`), `Sim/Data/Clients.cs`,
  `Products.cs`, `Carriers.cs` (entries appended), `Sim/Config/Achievements.cs` (enum value, two facts fields, 13
  entries appended), `Sim/Config/Challenges.cs` (enum value, three fields, three entries, the grade's words),
  `Sim/Systems/ChallengeSystem.cs` (two hooks), `Sim/Simulation/NetworkElements.cs` (slot 21),
  `Game/HudCompany.cs` (one call), `Game/HudPages2.cs` (one call), `Game/HudOverlays.cs` (the help's page switch at
  the top of BuildHelp and in HelpSig's tail, the advisor's build and update calls, the level-up goods filter; thread
  3 adds a day-report line elsewhere in the file), `Game/HudShotHooks.cs` (an `f5` case at the top of the switch;
  thread 3 adds `sim5` cases), `Sim/Tools/Commands/Challenge.cs` (prints findings), the ported achievements tests.
- **Docs:** implementation log section 14 and backlog 3g; renumber if thread 3 takes either.
- **Rollback:** revert newest first. 2.5 ignores the new optional records in a save; but a save holding a specialist
  client's goods (AUT-P, CNF-S, PHN-X, VAC-F, BAT-L) cannot be loaded by 2.5, which does not know the products: end
  those contracts and let the stock go back before going back to 2.5. The Handbook and advisor keep only
  `advisorTips` and `advisorSeen` in settings.json, which 2.5 ignores.
- **Steam:** the 13 new achievement ids follow the original 30 (unchanged) and need adding in Steamworks with the
  round 3 ones (LEAGUE-ACH).

## Sources

Read on 2026-11-10; vendor and certification-body pages, so treat the figures as indicative.

- BRCGS grading AA to D and "+" for unannounced audits; unannounced audits under Storage & Distribution Issue 4:
  BRCGS white paper on unannounced audits (brcgs.com), DQS on unannounced audits for IFS and BRCGS (dqsglobal.com),
  QIMA's BRCGS certification page (qima.com), Reed Boardall and Antalis AA+ notices (coldchainfederation.org.uk,
  thepackagingportal.com).
- GDP for medicines (temperature mapping, excursions, the wholesale dealer's licence): ECA GDP update Q&A and MHRA
  explanatory notes summaries (gmp-compliance.org), Racklify's UK GDP certificate entry.
- TAPA FSR levels A, B and C, self-certification only at C: DQS and DNV explainers (dqsglobal.com, dnv.com).
- ISO 9001, ADR and bonded storage in 3PL warehousing: Advisera on ISO 9001 for warehouses, WDP on ADR warehouses,
  Cleverence on bonded warehouses.
- Sandbox and scenario modes in tycoon games: Two Point Hospital's Sandbox Freeplay update coverage (thegamer.com,
  gamingonlinux.com); late-game content complaints in warehouse and cargo game reviews (Steam pages and review
  summaries).
