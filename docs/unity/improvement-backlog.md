# WareFlow (Unity) improvement backlog

From the Phase 0 audit of 2026-11-06 ([project audit](project-audit.md)). The brief's roadmap is adapted to the real
game: items that already exist are not repeated, and items that would change what the game is are held for Andrew's
decision. Priorities: **P0** broken or foundational, **P1** primary player value, **P2** depth and production visuals,
**P3** advanced, **P4** stretch. Effort: XS, S, M, L, XL. Flags: **SIM** changes simulation behaviour (breaks the
TypeScript parity fixtures unless gated, see D-PARITY), **ID** changes the game's identity (needs Andrew's call).
Risk categories follow the brief: player-facing correctness, gameplay depth, visual consistency, scalability,
production readiness.

## 1. Decisions for Andrew

| ID | Question | Options | Recommendation |
| --- | --- | --- | --- |
| D-PARITY | May the Unity simulation now behave differently from the 1.x TypeScript game? | (a) strict parity: every simulation change behind a switch that the parity tests keep off; (b) the Unity game becomes the reference from 2.x: a deliberate change re-records the affected fixtures from C# in a reviewed commit, and the TypeScript fixtures stay as the baseline for everything unchanged; (c) mirror every change in the TypeScript game too | (b), applied one change at a time. Stage 1 needed only one simulation fix, and it changes no recorded fixture |
| D-ART | Keep the procedural, vertex-coloured look and strengthen it, or move to textured hero models made in a DCC tool? | (a) procedural, improved in place (art bible section 8); (b) commission or buy hero models (forklift, rack, pallet, worker), which needs Blender or an artist, a textured shader path and licence records | (a) for 2.x; if (b) appeals, a single hero-forklift pilot first, measured against the benchmark |
| D-SCOPE | Which of the brief's identity-changing systems, if any, should the game gain? | unit-level SKU orders; a packing/QA stage; free building placement; a research tree; a chapter campaign or sandbox; pallet jacks, reach trucks or AGVs; music; a way back from bankruptcy | keep the pallet-level 3PL loop. The two that strengthen it without changing it are a guided pick in the first shift (P2, SIM) and an opt-in rescue loan before the credit line ends a career (P2, SIM, off by default) |
| D-1X | How 1.x careers carry over before 2.x becomes the "latest" release | export in 1.x then import (today), or an automatic import | already open from the 2.0.0 release; unchanged by this pass |

**Andrew's decisions (2026-11-06, 17:52 UTC, "Fix all bugs and carry out recommended works, then push"):** the
recommendations stand. D-PARITY (b): the Unity simulation may differ from 1.x, one reviewed change at a time, and only
the fixtures a change moves are re-recorded from C#. D-ART (a): the procedural, vertex-coloured look stays and is
strengthened. D-SCOPE: the pallet-level 3PL loop stays and none of the
identity-changing systems is added; the two additions the recommendation named, a guided pick in the first shift
(TUT-PICK) and an opt-in rescue loan, off by default (RESCUE), stay in the backlog for a later stage. D-1X is
unchanged. Stage 2 (section 3) is the work that followed.

## 2. Stage 1

Seven packages, each in its own commit series and merged on `claude/project-thread-5sd3tn`; results and evidence are
in the [implementation log](implementation-log.md).

| ID | Package | Pri | Effort | Flags | Fixes | Result |
| --- | --- | --- | --- | --- | --- | --- |
| A1 | The guided first shift and the door choices match the parcel hub | P0 | S | — | BUG-06, BUG-07 | done; seen in the after-pictures |
| A2 | The first order's payment is shown; the order panel shows each line's allocation and what holds it | P1 | S | — | brief 1.3, 1.4 | done; seen in the after-pictures (Reorder button not clicked in a running game) |
| B | Save safety: no per-frame autosave retries and a visible notice, unreadable slots kept, atomic writes everywhere, correct latest-career choice, a smoke check that can fail, no piled-up handlers | P0 | S | — | BUG-02, 03, 08, 09, 12, 19, 20 | done; smoke exit codes run; the failure card not yet seen on screen |
| C | The controls the game describes are the controls it has; rebinding works over the game | P0 | XS–S | — | BUG-05, 10, 18 | done; help seen; rebinding over a game not yet tried by hand |
| D | The world stops leaking meshes on rebuild, keeps the cutaway, and stops per-frame allocations | P0 | S–M | — | BUG-04, 14, 15, 23 (part), 24 | done; mesh counter seen; rebuild counts and the profiler not yet measured |
| E | HUD truthfulness: down forklifts, interior floats, "Since your upgrade", welfare refresh, sound credit labels, no hidden rebuilds | P1 | S | — | BUG-11, 16, 17, 21, 22, 23 (part) | done; pure parts tested |
| F | The breakdown orphan fix with regression tests, the brief's scenario tests mapped to this game, the acceptance check fixed | P0 | S | SIM (bug fix only) | BUG-01, 13 | manual pick-up half of BUG-01 fixed; the re-slot half held back (RESLOT-1, done in stage 2 by G); BUG-13 fixed |

## 3. Stage 2 (the remaining bugs and the recommended next work)

Seven packages (G to M) built in parallel from the stage 1 tip `4f9cb76`, merged with `--no-ff`, then fixes found by
running the player and by an independent review. Evidence is in the [implementation log](implementation-log.md),
section 7.

| ID | Package | Backlog items | Fixes | Result |
| --- | --- | --- | --- | --- |
| G | A re-slot or repack-bench move cut short by a breakdown, or handed back, keeps the slot it was booked for | RESLOT-1 | BUG-01 (rest) | done (SIM, D-PARITY b): `classic-demand` storage case re-recorded from C# (`storage-cs.json`), every other fixture and peaks unchanged |
| H | The Stock page at a hub; the Reorder chip's refusals; keys on any keyboard layout; the fitting door's truck | HUB-STOCK, REORDER-CHIP, KEYS-LAYOUT | — | done; hub page seen in pictures; non-US layouts not tried (UNTESTED) |
| I | Licences and notices beside the exe; a fixed installer list; CI for the C# side | LIC-1, INST-1, CI-1 | BUG-25, BUG-26 | done; the licence rows marked REQUIRES HUMAN CHECK still need a person (LIC-2); the workflow has not yet run on GitHub |
| J | Slot files in SlotStore with tests; Restore the backup; newer-version saves named; Export of any slot | SAVE-2, SAVE-3 | — | done; slot cards seen in pictures; the Restore click not made in a running game |
| K | `-wareflowBench` and `-wareflowLeakCheck` in the player | PERF-BENCH | — | done; both run on the player (numbers provisional: nobody at the PC) |
| L | HudShot steps for a failed save, a rebound key, a breakdown on a pick-up order and the report after an upgrade | SAVE-NOTICE-SHOT | — | done; all four pictures taken |
| M | Settings → Accessibility: high contrast, camera speed, pause while reading, interface size to 150 %, sound levels; more reduced motion | A11Y-1 | — | done; settings, high contrast and the 1280 × 720 layout seen in pictures; camera speed, sound levels and the reading pause not tried by hand |

## 3a. Play-through pass (2026-11-07)

Andrew asked for 2.1.0 to be installed, played, its fixes and improvements carried out and its graphics made as good as
they can be. Six packages on branches `play22/*` from the groundwork commit `4b71661`, merged into
`claude/project-thread-nwjxgo`. Findings, pictures, bench and tests are in
[briefs/play-2.1.0/README.md](../../briefs/play-2.1.0/README.md); evidence in the [implementation log](implementation-log.md), section 8.

| ID | Package | Flags | Result |
| --- | --- | --- | --- |
| P1 | Render tiers: post on (FSR and Sharpness work), AA, SSAO and cascades per preset, shadows fitted to the camera, honest Settings hint | — | done; benched on both GPUs |
| P2 | Lighting: sun path, directional ambient, sky reflections by the hour, grade, weather on surfaces, glow and night bloom, haze | — | done; side-by-side pictures |
| P3a | Vehicle and people art: lamps lit while moving, gloss tags, grime, chamfers, two-stage mast (ART-1 part) | — | done |
| P3b | Site art: roof, walls, trees, ground, kerbs and drains, town, high-bay lamps, status-lamp shapes (A11Y-WORLD) | — | done |
| P4 | HUD: the orders menu closes, refused reasons wrap, Overview lists line up, the day report itemises penalties, the left column scrolls (LEFT-COLUMN), running costs (UPG-1), title wording | — | done; HUD pictures |
| P5 | The guided shift hands the yard over after 30 game minutes waiting, keeps its own trucks and their orders' clocks, and ends by itself | SIM (D-PARITY b) | done; only the guided career's C# recordings moved |

## 3b. After 2.2.0, phase 1: Clear and safe (2026-11-09)

The [post-2.2.0 build plan](../../briefs/next-2.3/plan.md)'s first phase, on branch `claude/project-thread-bn7eyw` in
`.worktrees\next-2.3` (off main `80ca2c3`). No simulation or save change. Report and pictures in
[briefs/next-2.3/README.md](../../briefs/next-2.3/README.md); evidence in the [implementation log](implementation-log.md),
section 9.

| ID | Item | Result |
| --- | --- | --- |
| WAIT-1 | Honest wait text for a docked truck whose jobs have no forklift | done; the recorded 1.x views did not move |
| FIN-1 | Finances that add up: purchases, rewards, cash change, margin, penalties at risk, the ledger's cap | done |
| CONFIRM | Turn away, Dispatch part-loaded and Send away unfinished ask first (panel and orders menu) | done |
| REPORT-AGAIN | The last day report opens again (Performance tab, Y, a row of Previous days) | done |
| GUIDE-WORDS | The guided shift names pause and speed, Needs attention and the day report; the help names all eight tabs | done |
| GUIDE-EDGES | The two guided-shift edges left open in 2.2.0 (the hold's advice, the camera on a staged delivery) | done |
| PAUSE-MORE | Pause while reading also covers Goals, the day report and the guided shift's reading cards | done |
| TAB-KEYS | A key for every tab (M J K T U P, with G and B) | done |

## 3c. After 2.2.0, phase 3: Steam-ready build (2026-11-09)

The plan's third phase, on the same branch. No Steamworks code, nothing uploaded or published, no simulation or save
change. Report and pictures in [briefs/next-2.3/phase-3-steam-ready.md](../../briefs/next-2.3/phase-3-steam-ready.md);
evidence in the [implementation log](implementation-log.md), section 10.

| ID | Item | Result |
| --- | --- | --- |
| STEAM-CHANNEL | A Steam copy (BuildTools.Steam) with no GitHub update check; a build stamp in every player | done |
| DATA-PIN | The data folder pinned to LocalLow\WareFlow\WareFlow whatever the company name becomes | done; the folder did not move |
| STEAM-DEPOT | Depot staging, 16 checks, a manifest, SteamPipe scripts with the upload gate (pwsh 7) | done; nothing uploaded |
| PROBLEM-REPORT | Settings → Advanced → Save a report, and a notice after a crash; local only, paths and user name taken out | done |
| HIDE-HUD | X hides the HUD for screenshots | done |
| SAVE-CHECK | `-wareflowSaveCheck`: save, reload and compare at five points in the real player | done; 5/5 |
| INV-WATCH | The invariants in one file, run in the game with developer tools on, shown in the debug panel | done |
| SOAK-GATE | `soak --gate` with a memory reading and `--max-growth-mb` | done |
| STEAM-DOCS | docs/steam rewritten for the Unity game; the store draft corrected | done; store text waits for Andrew |

## 3d. After 2.3: further enhancements (2026-11-09)

Quality of life, HUD and controls, on branch `claude/project-thread-p5qxib` in `.worktrees\enhance-2` (off main
`1f3457f`). No simulation or save change. Report and pictures in
[briefs/enhance-2/README.md](../../briefs/enhance-2/README.md); evidence in the [implementation log](implementation-log.md),
section 11.

| ID | Item | Result |
| --- | --- | --- |
| ORDERS-1 | An Orders list on the Overview: every open order by urgency, its time left, pallets, door and what holds it | done (as a fourth option of the Overview's list, not a ninth tab; no sorting by column) |
| WORK-1 | Forklift panel: what is left of the current job (metres to drive, about how long) | done for forklifts; utilisation today and the person panel left (no per-day busy time is kept) |
| ROW-POINT | The pointer on a list row marks that dock, forklift or truck in the world | done |
| SITE-VIEW | Each site keeps its camera view when switching sites | done |
| QUICK-SAVE | F5 saves now, with a note | done |
| ESC-MENU | Escape with nothing left to close opens the menu under the profile badge | done |
| CLICKS | A click for speed changes (keys and buttons) and pages | done |
| HUD-COST | Measure the panel draw (HudShot `drawcost`); the Goals page drawn every 1.5 s | partly done (measured; only the Goals page's cadence changed) |
| FIX | "1 trucks on site"; the hub-only inbound door shown as built in at a distribution centre | done |

## 3e. Gameplay pass 2 (2026-11-09)

After the 2.3 work merged (main 1f3457f), on branch `claude/project-thread-4n4uey` in `.worktrees\gameplay-2`: the
two gameplay items the depth round left open, and its review's Sell back confirm. Report and pictures in
[briefs/gameplay-2/README.md](../../briefs/gameplay-2/README.md); evidence in the
[implementation log](implementation-log.md), section 12.

| ID | Item | Result |
| --- | --- | --- |
| SELL-CONFIRM | Sell back asks first (ConfirmGate in the forklift panel) | done |
| WARN-1 | Incidents you can see coming: a sick call before a shift, works at a dock door, a power limit (WarningSystem; SIM, from day 4) | done |
| MORALE-1 | Experts who may leave, the gentle version: strain from poor welfare or an accident, a day's notice, a rest day or a raise keeps them (MoraleSystem; SIM, Experts only) | done |
| WARN-HUD | Needs attention names what is coming; the person panel's Morale section; developer tools and HudShot steps for both | done |


## 3f. Round 3: new game elements (2026-11-10)

On branch `claude/project-thread-c4w1h2` in `.worktrees\elements-3`, off main bb5b5c8: new systems chosen by research.
Report and pictures in [briefs/elements-3/README.md](../../briefs/elements-3/README.md); evidence in the
[implementation log](implementation-log.md), section 13.

| ID | Item | Result |
| --- | --- | --- |
| RESEARCH-1 | Research programme: 15 projects in four tiers, one company focus with its follow-on, effects as single figures on existing systems | done |
| LEAGUE-1 | Trade league: four rivals per division, a monthly table with prizes and trophies, quarterly trade awards, promotion at a month's end | done |
| CHALLENGE-1 | Six challenges with three stars each, in their own save, unlocked by stars; targets from `wareflow-sim challenge` | done |
| COMPANY-TAB | The Company tab, the title screen's Challenges, the Overview's challenge card, HudShot steps | done |
| CHALLENGE-PLAY | A person plays the six challenges and says whether the stars feel fair (the targets come from bots) | open, needs a person |
| LEAGUE-ACH | Steam achievements for the league, the awards and the challenges, once there is a Steam App ID | open |

## 3g. Round 5: new features (2026-11-10)

On branch `claude/project-thread-hblbs0` in `.worktrees\features-5`, off main 6a746dc (2.5.0): features that grow the
game, chosen by research. Report and pictures in [briefs/features-5/README.md](../../briefs/features-5/README.md);
evidence in the [implementation log](implementation-log.md), section 14.

| ID | Item | Result |
| --- | --- | --- |
| ACCRED-1 | Accreditations and audits: ISO 9001, BRCGS, TAPA, GDP and ADR earned site by site in a graded audit (announced or unannounced), certificates that renew and lapse, a Company tab card each | done |
| SPECIALIST-1 | Five specialist clients and goods, offered only at accredited sites at specialist rates; trades' premiums at certified sites | done |
| ACH-COMPANY | Thirteen company achievements (research, league, trophies, accreditations, specialist clients, key accounts, courses) | done |
| HANDBOOK-1 | The Handbook in the help dialog: thirteen pages, figures from the game's configuration | done |
| ADVISOR-1 | First-time advisor tips for the newer systems, once each on the computer, switchable | done |
| CHALLENGE-2 | Three more challenges: Audit day (scored on the grade), The pharma contract, Dangerous goods | done |
| ACCRED-PLAY | A person books audits in a running career and says whether the fees, the findings and the grades feel fair | open, needs a person |
| ACCRED-ACH | The 13 new achievement ids in Steamworks (with LEAGUE-ACH) | open |
| SITE-5 | A fifth site type (a port, airport or e-commerce fulfilment site) and new equipment (reach trucks, a pallet wrapper): left out, as they need world models from the rendering and models threads | open |


## 3h. Round 7: levels and progression (2026-11-11)

On branch `claude/project-thread-3tv72q` in `.worktrees\progression-7`, off main 76fd3ce (2.6.1): more levels, more
to unlock and more to work towards. Report and pictures in [briefs/progression-7/README.md](../../briefs/progression-7/README.md);
evidence in the [implementation log](implementation-log.md), section 15.

| ID | Item | Result |
| --- | --- | --- |
| LEVELS-10 | Network levels 5 to 10 (the national stage), levels 1 to 4 unchanged; several levels reached at once come up in one check | done |
| TIER-5-6 | National (level 5) and Flagship (level 8) contracts at a distribution centre | done |
| LEAGUE-PREMIER | The Premier Logistics League from level 6 | done |
| FOCUS-2 | A second company focus in the research programme from level 7 | done |
| OFFERS-4 | Four contract offers open at a time from level 9 | done |
| PERKS-1 | Perks: a point with each level from 2, a board of fifteen in three rows | done |
| CAREER-ROAD | The Goals tab's Career section (level card with pace, perk board, the road of all ten levels); level-up card and network menu read the same road | done |
| CHALLENGE-3 | Two challenges for the national stage: National account and The flagship | done |
| ACH-LEVELS | Five achievements: levels 6, 8 and 10, five perks, the Premier league | done |
| PERKS-PLAY | A person plays a career past level 5 and says whether the perks and the national contracts feel right | open, needs a person |
| ACH-LEVELS-STEAM | The five new achievement ids in Steamworks (with ACCRED-ACH) | open |


## 3i. Round 7: gameplay feature enhancements (2026-11-11)

On branch `claude/project-thread-wfyrp5` in `.worktrees\gameplay-7`, off main 76fd3ce (2.6.1): the play systems the
game has, extended with the answers real sites have for late and short orders, hot loads and stock-outs. Each is the
player's choice and off as built. Report and pictures in [briefs/gameplay-7/README.md](../../briefs/gameplay-7/README.md);
evidence in the [implementation log](implementation-log.md), section 16.

| ID | Item | Result |
| --- | --- | --- |
| PROMISE-1 | Ask an order's customer for a later time (30 min for 5 %, an hour for 10 %; no bonus, half the reputation; rush, an unhappy client and a third ask a day refused) | done |
| BACKORDER-1 | Back orders, a client's choice: what a short order leaves without follows on a second truck ($250) once the stock is in | done |
| EXPRESS-DOOR | An express door (sites with three or more doors that load orders): express, rush and prioritised trucks first; others last, kept off while one is due within 40 min unless three trucks queue | done |
| FL-ROLE | Forklift work roles: any work, goods in, goods out; Needs attention when a side has no forklift | done |
| REORDER-LEVEL | Reorder levels on the Stock tab (goods only): a standard delivery ($200, about an hour, 06:00-18:00, eight a day at most, none while the yard backs up) below the level | done |
| CHALLENGE-3 | Two challenges: The express lane (on time), Empty shelves (reputation); targets from `wareflow-sim challenge --player=all` | done |
| HANDBOOK-7 | Handbook page "When work runs tight" and an advisor tip | done |
| R7-PLAY | A person plays the five features and the two challenges and says whether the costs and stars feel fair | open, needs a person |

## 3j. Round 8: levels and progression (2026-11-13)

On branch `claude/project-thread-dv02j1` in `.worktrees\progression-8`, off main 8f8144c (2.7.0): something to aim for
at every stretch of a career, and through the national stage to its end. Report and pictures in
[briefs/progression-8/README.md](../../briefs/progression-8/README.md); evidence in the
[implementation log](implementation-log.md), section 18.

| ID | Item | Result |
| --- | --- | --- |
| BOARD-1 | The board's monthly targets: from the second month (day 8), three a month of the site calendar (volume, service, growth), sized from the month before, paid in cash and XP when met, a bonus for all three, a verdict kept for every month | done |
| NATION-1 | Lead the nation: a fourth goals chapter of eight for levels 5 to 10, opened at level 5; a save from before past level 5 has what it met counted unpaid | done |
| STARS-1 | Hall of fame stars past level 10: one every 60,000 XP, $25,000 each and a perk point for the first six (enough for every perk) | done |
| ACH-8 | Five achievements: a good month, the board's favourite, Leader of the nation, Living legend, The complete company | done |
| BOARD-PLAY | A person plays a career past day 8 and says whether the board's targets ask the right amount and pay the right amount | open, needs a person |
| ACH-8-STEAM | The five new achievement ids in Steamworks (with ACH-LEVELS-STEAM) | open |

## 3k. Round 8: gameplay feature enhancements (2026-11-14)

On branch `claude/project-thread-7pkhfv` in `.worktrees\gameplay-8`, off main 8f8144c (2.7.0): one-off work to take
or leave, and somewhere to put stock when the racks are full. Each is the player's choice and off as built. Report and
pictures in [briefs/gameplay-8/README.md](../../briefs/gameplay-8/README.md); evidence in the
[implementation log](implementation-log.md), section 19.

| ID | Item | Result |
| --- | --- | --- |
| SPOT-1 | Spot work (Contracts tab): urgent orders, more on an order, through loads, storage; offers hashed from the seed, at most three open; night work pays 25 % more | done |
| OVERFLOW-1 | The overflow store (Stock tab): send 4/8/16 free pallets ($120 a trip and $6 a pallet, $9 a pallet a night), call back by hand or automatically for short orders | done |
| CHALLENGE-4 | Two challenges: Spot market (profit), Full house (on time); targets from `wareflow-sim challenge --player=all` with grow8 | done |
| HANDBOOK-8 | Handbook page "Spot work and the overflow store" and two advisor tips | done |
| SUBSTITUTE | Offer a short order's customer a similar product in stock | dropped: too few similar products in the catalogue |
| R8-PLAY | A person plays spot work, the store and the two challenges and says whether the pay, the fees and the stars feel fair | open, needs a person |

## 3l. Audit 2.10: engineering, gameplay, graphics and performance (2026-12-09/11)

On branch `claude/project-thread-l3xnce` in `.worktrees\audit-2.10`, off main 0daa96a (2.9.0). The audit measured
baselines first: challenge play-outs, careers, the player bench with a busy saved site, and pictures. It then built the
fixes the evidence supported, and prepared a 2.10.0 release candidate for review. Round 2 (Andrew, 2026-12-10: carry
out the recommended tasks, then push and publish) built the four roadmap decisions as recommended. The report, pictures
and the prioritised roadmap are in [briefs/audit-2.10/README.md](../../briefs/audit-2.10/README.md); the evidence is in
the [implementation log](implementation-log.md), section 22.

| ID | Item | Result |
| --- | --- | --- |
| ULTRA-PRIME | Ultra with DLSS (any Ultra without MSAA) drew a broken world in the player: URP's depth priming with its screen-space reflections. Priming is off while the reflections can run | done (found by the RC's picture check; in 2.9.0 too) |
| INTEL-ULTRA | Ultra on integrated graphics: SMAA instead of 4x MSAA | done: +9.5 to +10.4 % on the Intel GPU (quiet bench, interleaved) |
| HUB-SPECIAL | The parcel hub's special-room chute stall (2.9.0's follow-up) and the full-rows door hold | done |
| CARD-PRICE | The paid answers on incident cards about 40 % of their price; prices grow to 1.5x at most | done |
| SAVE-NEWER | A newer version's save is kept as newer, not called damaged; why a save will not load is logged | done (SAVE-FWD on the roadmap does the rest) |
| SIM-FAULT | A tick that throws pauses the career and keeps the last save; the HUD says so | done |
| RELOAD-ORDER | Reorder levels and the overflow store in ordinal order, so a reloaded career plays on as it would have | done |
| SETTINGS-WRITE | settings.json written once a drag ends | done |
| PALLET-DRAW | Stored pallets placed only when they change | done |
| TOWNSFOLK-MESH | 36 fixed outfits, meshes built once | done |
| YARD-FREEZE | A truck held within 0.3 m of the end of its path was never counted as blocked, so it never reached its dock and the trucks round it froze; it now creeps through after the deadlock breaker's 9 s | done (found by the RC's after-scan; in 2.9.0 too) |
| TRAFFIC-LORRY | A braking lorry no longer builds a second, identical mesh; traffic meshes drop their CPU copy | done (TRAFFIC-MESH on the roadmap does the rest) |
| BENCH-SAVE, BENCH-SECTIONS | `-wareflowBenchSave`, `-wareflowBenchSections` | done |
| STAGED-DOOR | The basic yard autopilot docks an outbound truck at the door its load is staged at | done in round 2: grow revenue +3.4 %, late loads -31 % (24 seeds) |
| YARD-TRACTOR | YT-1 no longer stands off against a truck stopped for it, and waits by the staged door | done in round 2 (found with the staged door) |
| YARD-LOCK3 | Three trucks each in the way of both others lock the yard for good (found by round 2's scan: one game over in 360 play-outs) | open, P1: two fixes freed the saved run (3ee8f01, 8b909a4) but left more low-reputation play-outs, so both were reverted (a15db95); the saved run and its test are in 3ee8f01 |
| STORE-ORDER | A store order for a forklift that has already set its pallet down is refused | done in round 2 |
| CHAL-AUDIT | The eve-of-audit notice; the scripted players prepare and hold off | done in round 2: growing players' Audit day stars 0-0.33 -> 1.17-1.33 |
| OVERFLOW-SPOT, OVERFLOW-REORDER, OVERFLOW-TRIP | Spot work turns down work it would make late; the store keeps what the orders need, calls back before buying, and moves a truckload the racks can take | done in round 2: round 8 player reputation 73.2 -> 76.6, store fees -45 % |
| ECON-RUNAWAY, ECON-XP, ECON-L9 | Renewals +1 %, bigger buildings and a distribution centre's forklifts cost more, star prize 1.5 % of revenue, a longer national stage, flagship at level 9 | done in round 2: cash on day 50 -25 to -30 %, levels 1-4 as before, no game over |
| Roadmap | SAVE-FWD, ECON-RUNAWAY-2 (Andrew), ECON-REAL, REP-SCALE, CHAL-SPOT, CHAL-PAY, TRAFFIC-MESH, HUD-REDRAW (HUD-COST), CHARGE-BREAK, CHARGER-BUMP, CHECKERS, HUB-SORTERS, HUB-DOOR-HOLD, UNITY-LTS, TOOLS-UAC | open, ranked in the brief's section 6 |

## 4. Next stages (recommended order, after stage 2)

| ID | Item | Pri | Effort | Flags | Risk | Depends on |
| --- | --- | --- | --- | --- | --- | --- |
| TEST-PLAY | Unity Test Framework: a play-mode test that boots the scene with a temporary save folder, runs ~3000 ticks, asserts no logged errors and a slot round trip | P1 | M | adds a package | production readiness | B |
| WAIT-1 | **Done in next-2.3 (section 3b).** Honest wait text when a docked truck's job cannot start (names the job and the fix); the recorded 1.x sentences kept where true, so no parity view moved | P1 | S | — | player-facing correctness | F |
| A11Y-WORLD | **Done in the play-through pass (section 3a).** Give dock status lamps and bollard signals a shape or symbol as well as a colour | P2 | S | — | visual consistency | — |
| HUD-COST | **Measured after 2.3 (section 3d): 1-5 ms a draw in the editor, the Goals page drawn every 1.5 s.** Skip unchanged panel pages by signature; patch heavy sections (rack map) in place; cut per-frame label strings | P2 | M | — | scalability | PERF-BENCH |
| ORDERS-1 | **Done after 2.3 (section 3d), as the Overview's Orders list, most urgent first, not sortable by column.** An Orders page: every active shipment with its lines, deadline, lateness risk and blocker, sortable | P2 | M | — | gameplay depth | A2 |
| FIN-1 | **Done in next-2.3 (section 3b).** Finances: today's purchases and rewards, margin %, penalties at risk on late-running shipments; the ledger's 80-line limit stated | P2 | S | — | player-facing correctness | — |
| UPG-1 | **Done in the play-through pass (section 3a), without the payback estimate** (the forecast gives load, not revenue). Upgrade cards state the running cost they add and a payback estimate | P2 | S | — | gameplay depth | — |
| WORK-1 | **Partly done after 2.3 (section 3d): the forklift's route left and a rough time to finish.** Forklift and person panels: job ETA, remaining route and utilisation today | P2 | S | — | gameplay depth | — |
| INV-WATCH | **Done in next-2.3 (section 3c).** Run the invariants check in the game when developer tools are on, and show violations in the debug panel | P1 | S | — | production readiness | — |
| SOAK-GATE | **Done in next-2.3 (section 3c).** `wareflow-sim soak 30 --gate` exits 1 on stuck work, invariant violations, game over or memory growth | P2 | S | — | production readiness | — |
| REND-1 | **Partly done in the play-through pass (section 3a): SSAO and cascades per preset.** Instancing or batching for pallets, loads, rollers and trays; SSAO and cascades per quality preset | P2 | M | — | scalability | PERF-BENCH |
| ART-1 | **Partly done in the play-through pass (section 3a): the two-stage mast and the high-bay lamps; prop thinning left.** Two-stage forklift mast; modelled high-bay fixtures; per-zoom prop thinning (art bible section 8) | P2 | S–M | — | visual consistency | — |
| TUT-PICK | The guided shift shows one pick from the holding rows to the staging lane (the express order starts pre-picked today) | P2 | M | SIM | gameplay depth | — (D-PARITY b decided) |
| RESCUE | An opt-in rescue loan the first time cash crosses the credit line (setting off by default) | P2 | M | SIM, ID | gameplay depth | — (D-SCOPE decided: opt-in, off by default) |
| PLAYTEST | A person plays the first 15 minutes of the Unity build on a clean profile and notes every confusion; with it, the stage 2 items only a person can try: rebinding over a game by hand, Restore the backup, camera speed, the sound levels, pause while reading | P1 | M | — | player-facing correctness | A1, A2 |
| LIC-2 | Settle the licence inventory rows marked REQUIRES HUMAN CHECK (five audio rows; the Unity runtime, Mono and Microsoft runtime rows; the AI-disclosure question for the game code and icon) and add the licence texts THIRD-PARTY-NOTICES.txt only names | P1 | S | needs a person | production readiness | I |
| CI-RUN | Watch the first runs of `unity-sim.yml` on GitHub (quick job on a PR, one manual whole-suite run) and set the nightly's cadence against the Actions minutes (a private repository's Windows minutes count double) | P1 | XS | — | production readiness | I |
| BENCH-PC | Run the bench with someone at the PC on both GPUs, full screen, and record the numbers in the test plan as the baseline for HUD-COST and REND-1 | P1 | XS | needs Andrew at the PC | scalability | K |
| KEYS-TRY | Try the positional keys and [ ] on AZERTY, QWERTZ and Dvorak (a Windows input language switch) | P2 | XS | needs a person | player-facing correctness | H |
| HC-LIVE | High contrast switches live instead of at the next start (a safe whole-HUD rebuild) | P3 | M | — | player-facing correctness | M |
| LEFT-COLUMN | **Done in the play-through pass (section 3a).** Give the HUD's left column (decisions, milestone, tutorial, report, notices) a maximum height and a scroll, which 150 % makes likelier to overflow | P2 | S | — | player-facing correctness | M |
| INTEL-ULTRA | Ultra on the Intel GPU is 5 % (day) to 13 % (night) slower than 2.1.0: try two cascades or half-resolution SSAO on Ultra when the GPU is integrated | P2 | XS | — | scalability | BENCH-PC (2.10 audit: SMAA for its 4x MSAA gave +10 %, section 3l; the cascades and SSAO not tried) |
| TUT-ADVICE | **Done in the play-through pass (section 3a).** Day 1's advice for the wait for a door names the guided shift's own trucks, for handed-over and slow readers alike, instead of Operations software | P3 | XS | — | player-facing correctness | P5 |
| TUT-DOOR | Keep the staging door free for the shift's express truck while the shift keeps it (a returning player can queue 33-58 game minutes behind a client's truck; the order stays on time) | P3 | S | SIM | gameplay depth | P5 |
| HUB-BAL | The known hub balance issues from 1.x: evening jam at the loading doors, the Regional 10 collapse, reputation swings | P2 | L | SIM | gameplay depth | — (D-PARITY b decided) |

## 5. Deferred on purpose (identity changes; only with D-SCOPE)

Unit-level SKU order lines with partial fulfilment (XL); a packing/QA stage before dispatch (XL); free placement of
racks, benches and docks with ghosts, collision and undo (XL); a research tree (L); a chapter campaign with
pass/fail scenarios, or a sandbox mode (XL); pallet jacks, reach trucks, AGVs or AMRs (XL); worker-owned tasks
(XL); volume and weight capacity (L); textured hero models, rigged workers and PBR maps (XL, D-ART); a music bed (M);
a bottom tool bar and left objectives panel as the brief draws them (L); drag/box multi-selection (L).

## 6. Every gap the audit readers recorded

The raw list (119 rows) behind the sections above, sorted by priority; wording is the readers', trimmed.

| Pri | Effort | Area | Gap | Brief ref | Risk | Changes Sim behaviour | Changes identity | Depends on / notes |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| P0 | S | Simulation systems (tasks, fleet, traff… | Release or cancel orphaned manual and move jobs on breakdown, keeping a move job's destination | 2.1 failures; 2.8 'disabled vehicle does not perm… | player-facing correctness | yes | no | None. Parity: the change only acts when a broken-down forklift held a manual or move task. Re-run SimTests, ViewTests, the trace and the peaks baseline; the traffic suite's staged breakdowns may hit re-slot moves, so gate it behind a test switch (as with Task… |
| P0 | XS | Saves, settings and robustness | Back off and report autosave failures (retry on the 30 s cadence, persistent HUD notice with the reason, warn on quit i… | Roadmap 6 Saves; section 7 robustness; contract E | production readiness | no | no | GameRunner.Save/Update; a small HUD notice (HudProfile account menu already has 'Storage unavailable' wording). Reset sinceSave on failure too, or keep a separate retry timer. |
| P0 | XS | Saves, settings and robustness | Isolate editor play sessions from the player's saves and never replace an unreadable slot without asking | Roadmap 6 Saves: never silently overwrite existin… | production readiness | no | no | GameRunner.SaveDir (for example saves-editor when Application.isEditor and no -wareflowSaveDir), Awake 124-126. WindowState.StatePath works out the folder independently and must match. |
| P0 | S | 3D world, models and rendering | Destroy owned meshes and materials when world roots are rebuilt | Roadmap 7 robustness and memory; 3.7 | production readiness | no | no | None. Register meshes built under staticRoot, lineRoot, hubRoot and siteRoot, then Destroy them in Rebuild, ClearConveyors, SyncHub and SyncSiteBuildings; prune beamRenderers. Check memory after repeated SwitchSite calls with the Memory Profiler. |
| P0 | XS | HUD, controls, camera and accessibility | Make the controls help and README match the real camera, mouse, touch and key bindings | 1.4 contextual help; 3.10 contextual controls | player-facing correctness | no | no | None; port src/components/hud/Overlays.tsx MOUSE/TOUCH/keyList, using Keybinds.Cap and Keyboard key displayName. Check with HudShot `help:on` |
| P0 | S | Audio, tests, tools and build | CI job for the C# simulation: dotnet test plus wareflow-sim acceptance (and optionally peaks against baseline-hub.json) | Roadmap 8 stage 1; Phase 0.3; release gate | production readiness | no | no | .NET 9 SDK on the runner; the fixtures are already in the repo (Fixtures/*.json.gz, tests/fixtures/saves). Today all 751 C# cases and the tool gates run only by hand. Add a path filter on unity/** and src/game/** so TS changes also re-run parity |
| P0 | S | Core loop and first 15 minutes | Guided shift text, truck-panel note and door hints match the parcel hub (the door it accepts, conveyor and sorters) | 1.4 contextual help; 3.10 onboarding; first 15 mi… | player-facing correctness | no | no | None. TutorialCopy is UiModel text with no TS fixture (views-dump has no tutorial copy). Diverges from src/ tutorialCopy.ts and LeftStack.tsx, which have the same bug; record the divergence |
| P1 | S | Simulation state model | Runtime invariant watchdog (dev tools / editor only) | B: order/stock invariants; Phase 1.2 harden autho… | player-facing correctness | no | no | Move or duplicate unity/Sim/WareFlow.Sim.Tests/Ported/Invariants.cs into the WareFlow.Sim assembly (e.g. a Diagnostics namespace) and keep the test class delegating, so InvariantsTests' word-for-word message comparisons still pass. Hook into HudDebug.. Read-o… |
| P1 | S | Simulation state model | Regression tests for the brief's invariants (double payout, cancel releases, save/load totals) | B; Phase 1.5 exit gate items 2, 3 and 5 | player-facing correctness | no | no | Tests only (unity/Sim/WareFlow.Sim.Tests).. Cover these: DeliverOutbound/DeliverInbound called twice pay once. DepartTruck on a never-loaded order clears every pallet.shipmentId and pending task. Save, load, save gives identical JSON and equal ComputeInventor… |
| P1 | S | Simulation state model | Per-line allocation and shortage view for orders (needed / allocated / picked / short / why) | A: OrderLine; Phase 1.4 selected order panel | player-facing correctness | no | no | New UiModel projection (Sim/UiModel/Views.cs) derived from sh.lines and sh.palletIds, pallet locations and the open tasks; rendered in Game/HudSelectionTrucks.cs ShipmentPanel (685-708). Needs ViewTests of its own (the TS has no equivalent fixture).. All of i… |
| P1 | S | Simulation systems (tasks, fleet, traff… | A human-visible reason for every task that cannot start (no empty blockedReason), and an honest dock wait text | 2.1 visible BLOCKED reason; contract E | player-facing correctness | yes | no | blockedReason is saved state and part of the trace fingerprint, so writing new reasons in TaskSystem changes the state. The parity-safe route computes the reason in UiModel (Waiting.DockWait), though ViewTests compares views with TS and would need its fixture… |
| P1 | S | Simulation systems (tasks, fleet, traff… | Dedicated scenario tests for the brief's 2.8 list | 2.8 | production readiness | no | no | Ported/Harness.cs and Invariants.cs already provide the harness and checks.. Add: a double claim attempted through the commands; an order short of stock that completes once a delivery is put away; a breakdown during a manual pick-up (fails until the P0 fix);… |
| P1 | XS | Economy, contracts and progression | Connect the upgrade decision notes to the day report (single store, one session counter) | Design contract F; 2.7 visible result | player-facing correctness | no | no | None. Unity-only: have BuyUpgrade call Hud.NoteDecision, or have the report read runner.Decisions.All with runner.Session. Check with a HudShot run that buys an upgrade and runs past midnight. |
| P1 | S | Saves, settings and robustness | One atomic write helper (tmp, Flush(true), File.Replace with .bak) for import, settings, profile and window state, with… | Roadmap 6 Saves: atomic temporary-write/replace | production readiness | no | no | GameRunner.ImportFile/DeleteSlot, GameSettings.Set, ProfileStore.Save/Skip, WindowState.Write. Keep a .bak (or .replaced) when an import or new game replaces a career. Fall back to File.Copy/Move where File.Replace is unsupported (non-NTFS -wareflowSaveDir). |
| P1 | S | Saves, settings and robustness | Recover from backups: offer 'Restore backup' on an unreadable slot when slotN.json.bak or .deleted loads; keep rotating… | Roadmap 6 Saves: autosave/rotating backup, corrup… | production readiness | no | no | GameRunner.Summary/ReadSlot, HudTitle slot rows. Today the .bak exists but no code reads it, and it is overwritten every 30 s. |
| P1 | XS | Saves, settings and robustness | Fix date handling in slot summaries and profile parsing (DateParseHandling.None) and compare savedAt as a DateTime | Roadmap 6 Saves | player-facing correctness | no | no | GameRunner.Summary 243/257, HudTitle 205, PlayerProfile.Parse 143. The same pattern the Sim already uses (SaveSystem.cs:612). |
| P1 | M | Saves, settings and robustness | Testable storage layer: move slot I/O (write/replace/.bak, import, delete, summary, latest) into a UnityEngine-free cla… | Phase 5.1 tests; Roadmap 6 'testable roundtrips';… | production readiness | no | no | GameRunner, GameSettings, ProfileStore; unity/Sim test csproj include. SaveSafetyTests.cs:10-18 records that the storage half of the TS saveSafety tests was never ported. |
| P1 | M | Saves, settings and robustness | Decide and implement the carry-over of 1.x (Electron) careers before latest.yml is published | Section 9 'Persistence: stable across save/load a… | production readiness | no | no | Release plan (README 119-130), installer message (unity/Installer/WareFlow.nsi). 1.x careers live in %APPDATA%\WareFlow localStorage and reach 2.0 only by manual Export then Import. README warns that a 2.x latest.yml would let 1.x auto-update and replace itse… |
| P1 | M | 3D world, models and rendering | Incremental rebuild: dock mode or conveyor changes should not rebuild the whole world or reset the cutaway | 3.4, roadmap 7 | player-facing correctness | no | no | Mesh lifecycle fix first. Rebuild only the floor words, plates and paint affected, or keep roofCut and wall cut across a rebuild. |
| P1 | M | 3D world, models and rendering | Unity frame-time benchmark harness and recorded measurements | 3.7 FPS comparison; roadmap 7 desktop baseline | production readiness | no | no | A fixed busy state (port of scripts/bench-save.ts or a peaks save); player build, because GraphicsQuality applies only in players. Record fps, p50/p95/p99, batches, SetPass calls, triangles and GC alloc per preset on the RTX 5070 Ti and Intel Xe, as the Elect… |
| P1 | M | 3D world, models and rendering | Remove per-frame allocations from WorldView sync and weather | Roadmap 7 garbage collection | scalability | no | no | Benchmark harness to measure before and after. Cache colour and key per PalletView from sku, units, damaged and variant; use cheap version checks in place of StaticKey and SiteKey strings; reuse collections; preallocate weather buffers. |
| P1 | S | HUD, controls, camera and accessibility | Fix in-game key rebinding, the hard-coded hint letters, Caps Lock N and the numpad 8 conflict | 3.10 rebinding where practical | player-facing correctness | no | no | HudControls.BindKeys condition (allow settingsOverGame); Keybinds.Cap in the listed hints; reserve '8' (and probably '0','5'-'9').  |
| P1 | S | HUD, controls, camera and accessibility | Shipment panel: per-line allocation and a 'why held / what helps' line; truck panel shows its dock's wait reason | 1.4 selected order panel (needed/allocated, why b… | gameplay depth | no | no | Compose in Game/ from existing read-only views (Waiting.DockWait, Describe.Clock, sh.short); adding new UiModel functions is fine, but changing existing ones breaks ViewTests.  |
| P1 | M | HUD, controls, camera and accessibility | High-contrast mode, larger UI scale steps (125/150 %) and high-contrast selection outlines | [9]; 3.5 accessibility; 3.10 scalable text, high-… | production readiness | no | no | Theme token swap; GameSettings keys (settings travel inside saves via GameSettings.All, so keep keys tolerant); WorldMarkers bracket width/colour.  |
| P1 | M | Audio, tests, tools and build | Unity Test Framework assemblies (EditMode + PlayMode) for the Game side: scene boots, N ticks with no logged exceptions… | Phase 5.1 play mode; roadmap 6 | production readiness | no | no | Add com.unity.test-framework to Packages/manifest.json explicitly; a WareFlow.Game.Tests asmdef; batchmode -runTests on the PC (no CI Unity licence assumed). There are currently zero tests of Game/ (GameRunner.Save tmp/File.Replace/.bak, HudTitle slots, GameA… |
| P1 | XS | Audio, tests, tools and build | Harden the player smoke check: fail on logged errors, catch write failures, hard timeout, non-zero exit codes | Phase 1.5 exit gate; roadmap stage 1 'clean build… | production readiness | no | no | none. Game/SmokeShot.cs only |
| P1 | S | Audio, tests, tools and build | Licence pass for the Unity player: ship OFL.txt and a THIRD-PARTY-NOTICES (Barlow, Newtonsoft.Json, anything URP requir… | Phase 3.3, 3.6, release gate 'Asset licenses/prov… | production readiness | no | no | Owner decision on the audio options (docs/steam/licensing-findings.md). Credits.cs is pure data in Sim, but AudioTests.EverySampleCreditsItsRecordingsWithLicencesAndLinks checks it, and the TS credits.ts should change together |
| P1 | M | Audio, tests, tools and build | Unity performance capture: a -wareflowBench mode (fixed seed/save, fixed camera path) logging main-thread and render-th… | Phase 5 performance profile; roadmap 7 | scalability | no | no | Andrew at the PC for real runs (the bench needs a human); standalone build. No Unity-side measurements exist; performance-matrix.md is Electron |
| P1 | S | Core loop and first 15 minutes | Door choices offered only where AssignDock would accept them (hub sides, conveyor doors) | Design E: explain why and how to fix | player-facing correctness | no | no | Extract AssignDock's direction checks into a pure predicate with unchanged messages.  |
| P1 | S | Core loop and first 15 minutes | First order's outcome is surfaced (payment, on-time bonus, XP, reputation) | 1.3 cash/reputation/metrics update -> UI shows th… | player-facing correctness | no | no | HUD watches existing Shipment fields. HudShot needs an assign step to drive the guided shift. Today an on-time delivery is Helpers.Record (read, no toast, no chime: Helpers.cs:501-505; ShipmentSystem.cs:322-326), with the float at the road edge (306-307), abo… |
| P1 | S | Core loop and first 15 minutes | Order panel shows per-line allocated/picked/loaded and the current blocker | 1.4 selected order panel; 3.1 visible blocker | player-facing correctness | no | no | Pure UiModel view built from Pallet.shipmentId/loc, Truck.note, Helpers.InboundFor, DelayViews.  |
| P1 | M | Core loop and first 15 minutes | A person plays the Unity build's first 15 minutes | 1.5 exit gate; release gate 'First-shift objectiv… | production readiness | no | no | Owner. docs/steam/playtest-plan.md tasks exist for 1.x. Every 1.x report lists human playtests as NOT RUN |
| P2 | M | Simulation state model | Authoritative money journal with IDs and source IDs, and consistent reward booking | A: LedgerEvent; Phase 1.2 idempotent payout | production readiness | yes | no | A passive hook (like Network.onAchievement) raised from Helpers.AddLedger, from EconomySystem's in-place merge of running-cost rows, and from the Network reward writes. The journal lives outside GameState or as [JsonIgnore]. Booking rewards into revenueToday… |
| P2 | M | Simulation systems (tasks, fleet, traff… | Retry bookkeeping and backoff for tasks that cannot start, plus a recent-failures log per forklift | 2.1 bounded retries/backoff; 2.2 inspect recent f… | gameplay depth | yes | no | New save fields need NullValueHandling.Ignore. Any backoff changes dispatch order and breaks parity unless gated; a log held only on the Unity side does not.. Today tasks are deleted when they finish and failures are re-evaluated every 6 ticks for ever. |
| P2 | S | Simulation systems (tasks, fleet, traff… | Worker inspect: job ETA, expected duration and utilization per person | 2.2 inspect worker | gameplay depth | no | no | UiModel and HUD only. Remaining route length can be computed from f.steps; utilization from busyTime/totalTime (already kept on the forklift).. ForkliftPanel already shows efficiency, moves and distance. |
| P2 | S | Simulation systems (tasks, fleet, traff… | Aging for jobs not tied to a docked truck (put-aways from staging, recounts) and tunable dispatch weights | 2.1 prevent starvation, adjustable weights | gameplay depth | yes | no | Changes dispatch order, so it breaks parity: it needs a gate and new baselines.. DOCKED_AGING applies only to docked trucks (TaskSystem.cs:89-90). |
| P2 | XS | Simulation systems (tasks, fleet, traff… | Measure memory in the soak and peaks tools | 2.8 runaway memory | production readiness | no | no | Tools only (unity/Sim/WareFlow.Sim.Tools/Commands/Soak.cs)..  |
| P2 | S | Economy, contracts and progression | **Done in next-2.3 (FIN-1).** Finances: today's capex and rewards, margin %, and late-running shipments' penalties at risk | 2.6 financial UI separates cash, gross revenue, o… | player-facing correctness | no | no | A new read-only UiModel helper. The ledger keeps only 80 lines, so a busy day's purchases can scroll out: exact daily totals need new Sim fields (parity-gated).. Today cash moves by rewards and purchases that 'Net today' leaves out. Showing them explains the… |
| P2 | S | Economy, contracts and progression | Upgrade cards state the running cost they add (per hour/day) and a rough payback | 3.7 previews of capex, upkeep, power draw, expect… | gameplay depth | no | no | Config values (ECONOMY.forkliftPerHour, Warehouse SizeDef.facilityPerHour, operator wage) are already readable. Only buyForklift's effect text names a running cost today. Payback would come from the forecast and DailyValue, and must be labelled an estimate. |
| P2 | M | Economy, contracts and progression | A way back from bankruptcy (an emergency loan or restructuring before the credit line ends the career) | 2.6 preserve recovery from a bad decision; 3.6 fa… | gameplay depth | yes | no | Must be gated off in SimTests/peaks (the gates count collapses), or the baseline re-recorded. Warnings already exist (Network.CheckCash/CheckCredit). Game over is final. |
| P2 | S | Saves, settings and robustness | Better messages for unreadable slots: 'from a newer version' vs 'damaged', log the refusal reason, allow Export or Open… | Roadmap 6 Saves: corruption handling; contract E | player-facing correctness | no | no | GameRunner.Summary/ReadSlot (read raw version before RestoreSave); HudTitle slot rows. Can be done Game-side without touching SaveSystem, so parity tests are unaffected. |
| P2 | S | Saves, settings and robustness | Lifecycle hygiene for statics with domain reload disabled: unsubscribe in OnDestroy or reset static events and caches i… | Contract G; release gate 'no leaked event subscri… | scalability | no | no | GameSettings, ProfileStore, UpdateCheck, Keybinds statics; GameRunner/Hud/HudTitle/HudDebug/WorldWear subscriptions. Editor-only today. |
| P2 | XS | Saves, settings and robustness | Check Unity engine hardware statistics (ProjectSettings submitAnalytics: 1) against the no-telemetry contract | Contract G: no telemetry export | production readiness | no | no | Editor/BuildTools.cs could set it before each build. Not verified what this flag sends in Unity 6. |
| P2 | M | 3D world, models and rendering | GPU instancing or batching for repeated dynamic props | 3.2 B/C, 3.7 instancing strategy, roadmap 7 visua… | scalability | no | no | VertexLit shader needs multi_compile_instancing with an instanced _BaseColor, or DOTS instancing for the GPU Resident Drawer. Targets are pallets and loads, wheels, rollers, sorter trays and cages. SRP Batcher already helps; instancing cuts CPU and shadow cos… |
| P2 | M | 3D world, models and rendering | LOD and zoom-based detail reduction | 3.4 per-camera scaling, D LOD0/1/2, 5.3 | scalability | no | no | Benchmark harness. Procedural low-LOD variants (pallet load as one box, person as a capsule, wheels merged into the body) when camera distance is above a threshold. There is no LOD today. |
| P2 | S | 3D world, models and rendering | Complete quality tiers: SSAO, cascade count, soft-shadow quality per preset | 5.1 tiers, roadmap 7 | scalability | no | no | None. SSAO is always on even at Low. The editor never applies presets, so add a way to preview them there. |
| P2 | S | 3D world, models and rendering | Art bible and Art_Asset_Register marking every family as procedural PROXY | 3.1, 3.3, output heading 7, 5.3 asset gate | production readiness | no | no | An optional editor script to count triangles and materials per builder. An honest register: origin is in-repo C# ported from src/render/models; textures none, apart from code-made ground textures; collision none (analytic picking); LOD none; animation by tran… |
| P2 | S | 3D world, models and rendering | Procedural forklift fidelity within the current style (telescoping inner mast, pedals, chains, decals in vertex colour) | 3.2 A | visual consistency | no | no | None, view only. At the top rack level the carriage backrest rides about 0.9 m above the single-stage uprights (estimate). Inner rails could slide by a share of the fork height. |
| P2 | M | HUD, controls, camera and accessibility | Orders page: every active shipment with lines, deadline, lateness risk and blocker, sortable | 1.4; 3.5 dashboards (active order priority, laten… | gameplay depth | no | no | New HudTab plus Views.ActiveShipments/ShipmentList; keep it read-only.  |
| P2 | XS | HUD, controls, camera and accessibility | Throughput (pallets/h) in the header or status line | 1.4 throughput and cash header; 4 top bar | visual consistency | no | no | Views.Perf(s).throughput already exists.  |
| P2 | S | HUD, controls, camera and accessibility | Make Reduced motion cover the selection pulse, pin bob, animated numbers and toast bars | [9]; 3.5; 3.10 reduced motion | production readiness | no | no | GameSettings.Calm in WorldMarkers.cs:529-586 and HudPages3.cs AnimatedNumber.  |
| P2 | S | HUD, controls, camera and accessibility | Separate volume sliders (effects, ambience, alerts) and camera pan/rotate/zoom speed settings | 3.5 volume controls; 3.10 audio sliders, camera s… | production readiness | no | no | GameAudio mixing; CameraRig PAN_SPEED and zoom factor become settings.  |
| P2 | XS | HUD, controls, camera and accessibility | **Done in next-2.3 (section 3b).** Optional pause while reading (help, Settings, Goals, day report) | 3.10 pause-while-reading | player-facing correctness | no | no | Reuse WatchDecisionPauses resume logic (HudTopBar.cs:1235).  |
| P2 | M | HUD, controls, camera and accessibility | Lower the HUD rebuild cost: skip while collapsed, skip unchanged pages by signature, patch heavy sections in place, del… | 3.5 aggregation/caching; Phase 5 performance | scalability | no | no | Measure GC alloc/s with the Unity Profiler before and after on Overview and Stock tabs; HudShot pixel comparisons.  |
| P2 | L | HUD, controls, camera and accessibility | Toggleable world overlays for dock occupancy, order status, inventory location and worker assignments | 3.9 essential overlays | gameplay depth | no | no | WorldView overlay layers like WorldHeatmap (stripes and labels, not colour only).  |
| P2 | M | HUD, controls, camera and accessibility | Refusal messages that also say how to fix | Design contract E | player-facing correctness | yes | no | The strings live in Sim/Commands, so editing them diverges from the TS game and may break Ported tests; prefer a Game-side mapping from refusal to fix hint.  |
| P2 | M | HUD, controls, camera and accessibility | Play-mode/edit-mode tests for camera input, selection lifecycle, keybinds and help contents | Phase 5 tests (play-mode tests for camera interac… | production readiness | no | no | Unity Test Framework assembly for Game/; today only HudShot screenshots exist.  |
| P2 | S | Audio, tests, tools and build | Fixture freshness check: regenerate the TS dumps (unity/Sim/Dump) in CI and diff against Fixtures/*.json.gz | Roadmap 6 tests and observability | production readiness | no | no | CI job above; node_modules. Otherwise a TS change silently invalidates the parity baseline, or a C# Sim change is mistaken for a TS one |
| P2 | S | Audio, tests, tools and build | Make soak/traffic gate: exit 1 on STUCK reports, invariant violations or game over behind a --gate flag, and add memory… | Phase 2.8 '10-30 minute accelerated simulation',… | scalability | no | no | none. Keep default output identical, since the tools are compared line for line with scripts/*.ts |
| P2 | S | Audio, tests, tools and build | Port tests/ledger.test.ts (two-site cash conservation) into the xUnit suite using the tools' PeakMeter logic | Phase 2.8 'never double count'; roadmap 6 ledger | player-facing correctness | no | no | Share PeakMeter between Tools and Tests (link the file or move it into a shared project). Today the check only runs inside wareflow-sim peaks |
| P2 | S | Audio, tests, tools and build | Explicit scenario tests still missing: two orders competing for the same pallets; a short order filled by a later deliv… | Phase 5.1 edit mode; Phase 2.8 | player-facing correctness | no | no | Harness.Create helpers in Ported/. Tests only; if one exposes a Sim defect, the fix is a Sim behaviour change that breaks parity fixtures unless the TS game is fixed too |
| P2 | M | Audio, tests, tools and build | Audio mix classes in GameAudio: AudioMixer or code buses for UI/alerts, world one-shots and ambience with separate slid… | Phase 3.6 'classify critical alerts vs ambient';… | production readiness | no | no | New GameSettings keys (settings.json is the original's format, so check that importing a save's settings tolerates them). Do it Unity-side only; changing Sim/Audio/Soundscape.cs breaks SoundscapeTests parity |
| P2 | M | Core loop and first 15 minutes | Guided shift demonstrates a pick from storage (the express order is pre-picked today) | 1.3 picking is scheduled -> goods are picked; 2.7… | gameplay depth | yes | no | After the HUD packages. Gate to unit+tutorial openings; re-check the Ported TutorialTests timings; confirm no sim/view fixture records a unit+tutorial opening. CreateInitialState.cs:473-516 creates SHP-78450 already picked and staged |
| P2 | XS | Core loop and first 15 minutes | Hub sorters' role explained (Staff step and Staff tab advice) | 2.2 clear states; 3.10 | player-facing correctness | no | no | None. Open item in docs/parcel-hub-2026-10.md ("the Staff tab's advice does not yet say that a hub's sorters push as well as scan"). TutorialCopy staff points name only operators, checkers and the clerk |
| P2 | S | Core loop and first 15 minutes | Storage strategy at the hub: put-away by sorters ignores it, while the stock step and the 'Store by demand' goal promis… | 3.2 put-away rules | gameplay depth | no | no | Copy fix is UiModel only. Making sorter pushes follow the strategy would be a Sim change and break parity. StaffSystem.NearestRowSlot 1210-1230. SlottingSystem.Reslot still runs at the hub (415-423), so how much the player feels this is unverified |
| P2 | L | Core loop and first 15 minutes | Known open hub balance issues: evening jam at the loading doors, Regional 10 collapse, reputation swings and cash pilin… | 2.6 recovery from bad decisions; 2.8 no stuck work | gameplay depth | yes | no | Decide whether the C# sim may diverge from the TS game. Peaks suite against tests/fixtures/peaks/baseline-hub.json. docs/hub-sweep-2026-10-24.md and docs/parcel-hub-2026-10.md: grow seed 99 collapses at the day-5 evening peak; regional10 collapses in all 6 ru… |
| P3 | M | Simulation state model | Inventory transaction ledger (receive, reserve, release, consume, damage, transfer, ship) | Phase 1.2 inventory ledger | production readiness | no | no | A passive observer that diffs pallet loc, shipmentId and damaged per tick (or hooks in Factories/ForkliftSystem drop and pick with no state writes). Stored off-state.. Inventory is already consistent because it is derived from locations. The value is an audit… |
| P3 | M | Simulation state model | Central shipment status transition table / setter | Phase 1.2 explicit statuses with validated transi… | player-facing correctness | yes | no | A refactor of about 16 write sites in ShipmentSystem, DockSystem, TruckSystem, ContractSystem, ForkliftSystem, TruckCommands, DebugCommands and SaveSystem. It must be behaviour-identical, with SimTests/HarnessTests as the guard. Illegal transitions could only… |
| P3 | S | Simulation state model | Single order-cancellation helper (release allocations, pending tasks, palletIds) | B: cancelled tasks release locks/reservations; Ph… | player-facing correctness | yes | no | TruckCommands.DepartTruck:198-205, ContractSystem.CallOffCollection:661-669, DebugCommands.ClearTruckQueue:72-79, SaveSystem.DropStaleReferences:338-344. The paths differ in whether sh.palletIds is trimmed, so a uniform helper changes the state JSON and needs… |
| P3 | M | Simulation state model | State-change notifications for UI/VFX/SFX (entity added/removed/status changed) | Phase 1.2 event/callback layer; A rules: subscrib… | visual consistency | no | no | Game side: a per-frame diff of IDs and statuses, much as WorldVehicles already prunes by ID, or a [JsonIgnore] Sim hook. PulseEffect could finally be consumed (e.g. a dock-door highlight).. Today everything polls state; this would be an optimisation and a fee… |
| P3 | M | Simulation state model | Per-tick allocation and work trimming | C: cap work per tick; Phase 4 performance | scalability | no | no | SimContext.Make/ComputeModifiers scan every rack slot on every site-tick (Simulation/Context.cs:57-101). OrderedMap.Values copies a list (Core/OrderedMap.cs:72-80) on every tick, e.g. in ShipmentSystem.Run (ShipmentSystem.cs:23). OrderedMap.Remove is O(n). Th… |
| P3 | M | Simulation systems (tasks, fleet, traff… | Dispatch scoring by path cost and operator skill | 2.1 travel cost, agent ability | gameplay depth | yes | no | Breaks parity; needs a gate. NavGraph.PathLength exists.. Today the score is Manhattan distance plus battery (smart only). |
| P3 | M | Simulation systems (tasks, fleet, traff… | Scheduled staff breaks within shifts | 2.2 breaks | gameplay depth | yes | no | Shift handover and forklift crewing (StaffSystem.ReleaseOutgoing, AssignPosts), and welfare.. The break area and seats already exist. |
| P3 | XS | Simulation systems (tasks, fleet, traff… | Invalidate the welfare cache on welfare-changing commands | 2.2; contract A 'UI subscribes to authoritative s… | visual consistency | no | no | None; parity-safe because only the cache is touched.. Call StaffSystem.WelfareChanged in PurchaseUpgrade (breakroom, carPark, siteOffice) and SetOfficeCount. |
| P3 | M | Economy, contracts and progression | One money boundary with a full, ided ledger (source id, tick, kind) kept for the day | Design contract A LedgerEvent; 3.6 'recorded once… | scalability | yes | no | Parity: the ledger is saved state compared with TypeScript fixtures. Needs a matching TS change and re-recorded fixtures, or a Unity-only mirror.. Today 6 places change cash directly, and the ledger merges lines and keeps 80. |
| P3 | M | Economy, contracts and progression | Advance warning for equipment faults (e.g. a forklift due for service shows a rising fault risk before it breaks) | 4.3 advance warning; 3.8 warning periods | gameplay depth | yes | no | A display-only version can use ServiceAdvice (Unity/UiModel). Changing when faults happen breaks parity unless gated.. ServiceAdvice already estimates faults; a HUD warning could use it with no Sim change. |
| P3 | L | Economy, contracts and progression | New event kinds: staff absence (call-in), energy restriction (charger cap), dock obstruction | 4.3 staff absence, dock obstruction, energy restr… | gameplay depth | yes | no | Each new kind changes the weighted pick and the random stream: gate behind a setting that is off in parity tests and in the peaks suite. Use the existing card/option/default pattern; keep one decision open at a time. |
| P3 | M | Economy, contracts and progression | Move event definitions to a data model (scenario table) without changing behaviour | 3.8 scenario designer data model; 4.6 custom scen… | scalability | no | no | A refactor kept value for value; the trace and SimTests prove no behaviour change. Prerequisite for any scenario builder or mod support. |
| P3 | S | Economy, contracts and progression | Explicit offer risk and varied service levels (stricter SLA, higher pay) | 2.6 offers vary by risk; 4.5 contracts that trade… | gameplay depth | yes | no | Changes BuildTerms random draws: parity break unless gated. Every tier's SLA is 0.8 today. Off-peak agreements are the only margin-for-reliability trade. |
| P3 | S | Economy, contracts and progression | Guided pick step in the first shift (the order is pre-picked today) | 2.7 tutorial introduces receipt, storage, pick, p… | player-facing correctness | yes | no | The tutorial opening is checked by the acceptance tool and fixtures (CreateInitialState stages TRK-2489's pallets). A packing step would be an identity change: the game has no packing stage. |
| P3 | M | Economy, contracts and progression | Equipment ageing (forklift hours, rising fault rate, replacement) | 4.5 equipment lifecycle | gameplay depth | yes | no | Changes breakdown odds: gate in parity tests. Preventive service exists. Nothing ages. |
| P3 | M | Saves, settings and robustness | Measure and if needed reduce the autosave hitch (serialisation on the main thread every 30 s; the title screen runs a f… | Section 7 performance targets; Phase 5 performanc… | scalability | no | no | GameRunner.Save/Summary. Not measured. Summary could read only the header fields as the TS saveSummary did. |
| P3 | XS | Saves, settings and robustness | Import size cap and confirm-before-replace wording that names the career being replaced | Roadmap 6 Saves: never silently overwrite | player-facing correctness | no | no | GameRunner.ImportFile, HudTitle Replace. The TS game refused files over 20 MB. |
| P3 | XL | 3D world, models and rendering | Hero forklift (and truck) at final quality: DCC model, UVs, PBR maps, LOD chain, rig | 3.2 A/E, 3.3, 3.7, D | visual consistency | no | YES | DCC or an approved asset source, a UV-capable lit shader, an import pipeline, licences. This replaces the code-built vertex-colour art approach that keeps parity with the original. Without a DCC the brief says to stop at a specification plus a labelled proxy. |
| P3 | L | 3D world, models and rendering | UVs and material detail (normal, roughness, edge wear, trim sheets, label and barcode atlas) | 3.4 material detail, 3.2 C, 5.3 | visual consistency | no | YES | GeoBuilder UV generation, shader texture sampling. GeoBuilder writes no UVs, so no model can carry textures today. Pallet tint relies on near-white vertex colour × _BaseColor. |
| P3 | M | 3D world, models and rendering | Interior lighting realism: high-bay fixtures modelled, warm dock daylight, floor reflection or probe | 3.4 lighting, 3.2 G, 5.1 | visual consistency | no | no | Quality tiers; benchmark for any real lights. Night light is faked by additive pools and an indoor term. There are no lamp meshes under the roof. |
| P3 | M | 3D world, models and rendering | Post-processing decision (exposure, restrained bloom, grading) without double tone mapping | 3.4, 5.1 | visual consistency | no | no | Would need PbrNeutral moved out of VertexLit if URP Tonemapping is used; Overlay is not tone-mapped. The camera currently runs with no post-processing at all, on purpose. |
| P3 | L | 3D world, models and rendering | Workers: skinned rig with locomotion, carry, scan and lift animations, hand grip | 3.2 D, 5.3 | visual consistency | no | YES | DCC, rig, Animator. Today: low-poly pivot limbs with work poses driven by sim state. |
| P3 | M | 3D world, models and rendering | Conveyor modules: curves, Y-junctions, diverters with animated diversion | 3.2 F, 5.3 | visual consistency | no | no | Rendering only if the sim's ConveyorNet stays the same. Corners are joint plates today. |
| P3 | S | 3D world, models and rendering | VFX polish: dust motes, pickup and placement cue, brake lights, wrap glints | 3.4 VFX, 5.4 | visual consistency | no | no | Reduced-motion setting (GameSettings.Calm) must hold them still. Avoid particle spam in the bird's-eye view. |
| P3 | S | HUD, controls, camera and accessibility | Cursor affordance (pointer over pickable things, order cursor when a unit is selected) | 3.5 intuitive cursor affordance | visual consistency | no | no | Hud.Hovered result plus WorldMarkers PreviewTarget.  |
| P3 | M | HUD, controls, camera and accessibility | Keyboard focus navigation of the panel survives the 0.4 s rebuild | [9] accessibility | production readiness | no | no | Incremental panel updates (see the rebuild-cost gap).  |
| P3 | M | Audio, tests, tools and build | Extra cues: dock leveller/ramp, wheels or tyre squeal on turns, indoor ventilation/office hum bed, staff radios | Phase 3.6, roadmap 4 sound | gameplay depth | yes | no | Licensed CC0 or original recordings with provenance rows; new SoundIds. Emitting new SoundEffects from Sim systems changes Sim code. Derive them in GameAudio from state where possible, or gate them so the parity tests stay valid |
| P3 | XS | Audio, tests, tools and build | Clean the build folder before BuildPlayer, or pack an explicit file list | Phase 5 release gate | production readiness | no | no | none. BuildTools.cs / build-installer.ps1 |
| P3 | XS | Audio, tests, tools and build | Fix the vacuous acceptance check H/I in both scripts/acceptance.ts and Commands/Acceptance.cs | Phase 5.1; roadmap 6 | player-facing correctness | no | no | none. Tool only |
| P3 | XS | Core loop and first 15 minutes | Floating interior labels respect the roof; status line separates forklifts that are down | 3.4 per-camera scaling; 1.4 header | visual consistency | no | no | None.  |
| P3 | M | Core loop and first 15 minutes | Hub forklift parking row along the chute bank (forks reach cages, sorters walk through it) | 2.3 routing; 3.2 G structure | visual consistency | yes | no | Layout and walkway nodes (Sim/Layout), parity. Found and not changed in docs/hub-sweep-2026-10-24.md |
| P3 | L | Core loop and first 15 minutes | Separate inventory transaction ledger (receive/reserve/release/consume) | 1.2 inventory ledger; Design contract B | production readiness | yes | no | Save schema change and parity. Not recommended: inventory is derived from pallet locations, and Invariants.cs already checks locks, pallets, tasks and numbers |
| P4 | S | Simulation state model | Site-qualified entity references in the HUD (siteId with EntityRef) | A rules: stable serialization identifiers | scalability | no | no | Game side only (keep a (siteId, EntityRef) pair in the HUD selection, camera follow and toasts). Adding siteId to the Sim's EntityRef would change the notification and event JSON and break parity.. Safe today because the HUD clears its selection on a site swi… |
| P4 | L | Simulation state model | Volume, weight capacity and multiple storage/handling tags | A: ItemDefinition volume/storageTags/handlingTags… | gameplay depth | yes | YES | The product catalogue, SlotAccepts, FindStorageSlot and layout. Every parity fixture would change.. The game is a pallet-position warehouse (one pallet or cage per slot). Volume and weight packing would change how storage plays. |
| P4 | XL | Simulation state model | Unit-quantity order lines with a partial-fulfilment policy | A: OrderLine quantityRequested/Reserved/Picked/Sh… | gameplay depth | yes | YES | Shipment, Allocate, picking, loading and pay are all pallet-based.. Orders ship whole pallets or cages; part loads are paid pro rata by pallets (ShipmentSystem.cs:296). Breaking pallets into units would change the core loop. |
| P4 | XL | Simulation state model | Worker-owned tasks (staff as pickers with currentTaskId) | A: Worker currentTaskId; Task agentId | gameplay depth | yes | YES | TaskSystem, ForkliftSystem and StaffSystem.. In WareFlow forklifts own tasks and staff crew them. Changing that would change what the player manages. |
| P4 | XL | Simulation systems (tasks, fleet, traff… | Fleet variety: pallet jacks or reach trucks with payload limits, AGV/AMR | 2.4 forklifts and pallet jacks, AGV/AMR | gameplay depth | yes | no | Needs a new equipment model, step compiler variants, lane rules and art; diverges from the TS game, so new fixtures or a C#-only mode.. Forklift.capacity is always 1 and unused; pallets have no weight. |
| P4 | XL | Economy, contracts and progression | Chapter campaign with pass/fail scenarios and score modifiers | 4.4 campaign; 3.7 chapters 1-7 | gameplay depth | yes | YES | Scenario data model; new initial states; parity unaffected only if the career path is untouched. The game is one continuous career with goal chapters, levels and sites. Splitting it into separate scenarios would change that structure. A non-identity alternati… |
| P4 | L | Economy, contracts and progression | Research tree | 2.7 data-driven upgrades and research | gameplay depth | yes | no | New saved state and an unlock layer between levels and upgrades. Progression today is XP levels + reputation + cash gates; research would add a currency. |
| P4 | L | Economy, contracts and progression | Transfers between sites | 4.6 inter-facility transfer | gameplay depth | yes | no | The network already shares cash/progress, but stock is per site. Stretch. |
| P4 | M | Economy, contracts and progression | Sandbox / difficulty modifiers | 2.7 optional modes; 3.7 customizable difficulty m… | production readiness | yes | no | Modifiers through SimContext.Modifiers (Sim/Simulation/Context.cs); default 1.0 keeps parity. The brief itself says to avoid empty modes. |
| P4 | XL | 3D world, models and rendering | AGVs/AMRs, reach trucks, pallet jacks as equipment | 3.2 F, 5.3, Phase 4.1 | gameplay depth | yes | no | New sim entities and tasks; parity fixtures must gate them off. Not just art: the sim has none of this equipment. |
| P4 | XS | 3D world, models and rendering | Dead rendering code cleanup (WorldView.Box/Slab, Palette.Mat, Palette constants that duplicate P) | 3.4 prevent pink shaders | production readiness | no | no | None. Palette.Mat falls back to Shader.Find("Standard"), which is magenta under URP; it is unused today. |
| P4 | M | HUD, controls, camera and accessibility | Cinematic arrival/departure camera shots | 4 camera | visual consistency | no | no | CameraRig GoTo/follow; must respect Reduced motion.  |
| P4 | S | HUD, controls, camera and accessibility | Camera tilt control | 3.5 sensible rotate; 4 camera | visual consistency | no | no | OperationsView.Frame, labels and picking assume pitch 50; the fixed pitch reproduces the original's orthographic framing.  |
| P4 | L | HUD, controls, camera and accessibility | Bottom tool bar and left objectives panel as the brief lays them out | 4 HUD zones | visual consistency | no | YES | Would replace the established top tabs and right panel carried over from the original HUD.  |
| P4 | L | HUD, controls, camera and accessibility | Drag/box multi-selection | 4 interaction feedback (drag selection if the gam… | gameplay depth | no | no | Orders are per unit (WorldOrders, FloorOrders); multi-unit orders would need new command semantics.  |
| P4 | M | Audio, tests, tools and build | Music bed (restrained industrial score rising with peak load) | Phase 3.6 'dynamic music layers only after baseli… | production readiness | no | no | Licensed or original tracks; the mix classes above. Does not exist at all today |
| P4 | XL | Audio, tests, tools and build | Free placement of racks/benches/docks with collision rejection (needed by the brief's placement test) | Phase 5.1 play mode 'Place a rack/bench/dock ...… | gameplay depth | yes | YES | Layout generation in Sim/Layout, saves and every parity fixture. The game's layout comes from purchased upgrades in fixed positions; free placement would change the build loop and break LayoutTests, SimTests and the save format parity |
| P4 | XS | Audio, tests, tools and build | Label the five unlabelled samples in Sound credits (both SettingsMenu.tsx and SoundCredits.cs) | Phase 3.6 licences; release gate | visual consistency | no | no | none.  |
| P4 | XL | Core loop and first 15 minutes | Outbound packing/QA stage | 1.3 packed/QA'd; 3.1; 3.3 pack benches | gameplay depth | yes | YES | New task types, statuses, layout and staff role. The hub's inbound scan/label and repack bench already fill this role |
| P4 | XL | Core loop and first 15 minutes | Unit-level SKU order lines and unit picking | 3.1; Design contract A | gameplay depth | yes | YES | Model, save format, every system. The game is pallet/cage-level by design |
| P4 | XL | Core loop and first 15 minutes | Free building placement, zoning, ghosts and undo | 2.5; 3.3 | gameplay depth | yes | YES | Fixed SiteLayout, nav graph, lane locks. Growth happens through Warehouse sizes and upgrades |
