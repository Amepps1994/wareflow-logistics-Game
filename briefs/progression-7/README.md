# WareFlow round 7: levels and progression

Built on branch `claude/project-thread-3tv72q` off main `76fd3ce` (2.6.1), on Andrew's PC in
`.worktrees\progression-7`. Nothing is pushed. Four sibling threads run beside it this round (graphics and animation,
gameplay features, the office and staff, world realism); this one is the levels-and-progression part of Andrew's ask:
what can be added to make the game more playable, with more to unlock and work towards.

Everything new waits on the network level or the player's own choice, and nothing new draws from the game's random
stream, so a career below level 5 that never takes a perk plays exactly as on 2.6.1: every test scenario, the
acceptance run and the peaks suite play as before, and old careers load with all their levels and their perk points
to spend. No fixture and no peaks baseline was re-recorded.

## What was missing

| What a long management career usually has | WareFlow 2.6.1 | Built here |
| --- | --- | --- |
| A long ladder of ranks, each with something new behind it | Four network levels. A good player reaches level 4 around day 7 or 8 of a career (the headless players: 147 to 153 game hours), and after that the XP bar just says "Top level" for the rest of the career | **Six more network levels**, 5 to 10, each opening something real |
| A reward to choose at each rank, so players shape their company | Levels open things, but there is nothing to pick | **Perks**: a point with every level from 2, spent on a board of 15 |
| A road the player can see ahead | Only the next level, in the network menu | **The road** on the Goals tab: every level, its XP and what it opens |
| Harder, bigger work as the company grows | Contract sizes stop at Major | **National and Flagship contracts** |
| Late-game scenarios | Nine challenges, the last at level 4 | **Two challenges for the national stage** |

## Network levels 5 to 10: the national stage

Levels 1 to 4 keep their XP exactly (0, 3,000, 10,800 and 31,100), so no saved career's bar moves. After them the
steps grow by about a quarter each, not the curve's 2.6 times (which would put level 10 past thirty million XP):

| Level | Name | XP | What it opens |
| --- | --- | --- | --- |
| 5 | National Network | 70,000 | **National contract offers** at a distribution centre: 10 to 15 deliveries and orders a day each way in fuller artics (9 to 16 pallets a truck), pay 1.55 times the standard (Major is 1.4). The second row of perks |
| 6 | Premier Operator | 120,000 | **The Premier Logistics League** from the next month: Atlas, Continental Freight, Kestrel and Meridian at their best, $20,000 for a month won (the National league pays $12,000), $20,000 trade awards |
| 7 | Logistics Group | 185,000 | **A second company focus** in the research programme, and its follow-on (never a third) |
| 8 | Market Leader | 265,000 | **Flagship contract offers** at a distribution centre: 10 to 16 full artics a day each way (12 to 18 pallets), pay 1.72 times, and the client expects nine loads in ten on time. The top row of perks |
| 9 | Industry Champion | 360,000 | **Four contract offers** open at a time at every site instead of three |
| 10 | Hall of Fame | 480,000 | A place in the trade's hall of fame, and the last perk point |

National and flagship clients send about as many trucks a day as a major client, in fuller artics, on major's
windows: the first numbers tried (12 to 20 trucks a day each way, tighter windows) jammed the Regional Distribution
Center's yard in calibration play (see "Found on the way").

Every level from 2 also brings a perk point. The headless players earn 5,000 to 13,000 XP a day once at level 4 (one
or two sites), so level 5 comes about a week or two after level 4. Level 10 is a long-career goal: at 10,000 XP a day
it is about 45 game days after level 4, at 20,000 (a busy four-site network) about 22.

A career whose XP is already past several levels (one saved at the old top level with a lot of XP) comes up to its
level in one check, the network announces the last one, and the HUD shows a single card for all of them.

## Perks

One point with each network level from 2 (nine by level 10), and a board of fifteen perks in three rows of five; the
second row opens at level 5 and the top one at level 8. A perk is taken for good (two presses on Take) and works at
every site. With nine points and fifteen perks, the picks say what kind of company it is.

| Row (opens at) | Perk | Effect |
| --- | --- | --- |
| Foundations (2) | Sales team | Contract offers come 15% more often |
| | Fleet care | Forklift breakdowns come 25% less often |
| | Gate drill | Trucks check in at the gate 15% quicker |
| | Good name | A late shipment costs 20% less reputation |
| | Charging routine | Forklifts charge 25% faster |
| Know-how (5) | Hard bargainer | New contract offers pay 4% more |
| | Slick handling | Picks, drops and fork moves are 4% quicker |
| | Banksman on every door | Trucks reverse onto the docks 15% quicker |
| | Safety first | Accidents are 30% rarer |
| | Word of mouth | On-time shipments build reputation 20% faster |
| Mastery (8) | Premium service | Rush and express orders pay 10% more |
| | Client care | The on-time bonus is a quarter bigger |
| | Paperless floor | Scans and paperwork are 20% quicker |
| | Carrier partnership | Detention charges are 40% lower |
| | Careful hands | Damaged pallets turn up 40% less often |

Each effect is one figure on something the simulation already does, applied beside the research programme's (where
both touch the same figure, they multiply). None is free money. A challenge career has no perks: its stars were set
without them.

## The Goals tab: Career

The Goals tab opens with three new sections above the goals:

- **Network level**: the level, its bar, the XP to the next and what it brings, and the pace (the company's XP a day
  over its last three closed days, and when the next level comes at that pace).
- **Perks**: the points to spend and the board; a taken perk folds to one green line, a row not open yet to one line.
- **The road**: all ten levels, each with its XP and every opening, the level the company is at marked.

The tab's count turns into a green "N perks" while points wait. The level-up card in the left column now lists what
the level opens from the same road and its button says **Pick a perk** when there is one to pick. The network menu's
line on the next level reads from the same place ("level 6 brings the Premier Logistics League and a perk point").
The Handbook's Growth page explains the national stage and the perks.

## Challenges

Two more after the nine, at the Regional Distribution Center, opened by more stars:

| Challenge | Start | Days | Measure | Stars at | Opens at | Idle (4 seeds) | Grow (4 seeds) |
| --- | --- | --- | --- | --- | --- | --- | --- |
| National account | Regional DC, level 5, $50,000, reputation 84 | 3 | operating profit | $20,000 / $60,000 / $100,000 | 14 ★ | $21,918-31,470 | $73,069-94,380 |
| The flagship | Regional DC, level 8, $80,000, reputation 88, two more forklifts | 3 | shipments on time | 90 / 170 / 210 | 17 ★ | 92-99 | 151-203 |

Targets set as in rounds 3 and 5 from `wareflow-sim challenge` play-outs on seeds 20481, 7, 99 and 1: one star for
the autopilot left to itself ("idle"), two for the career check's player ("grow", which signs clients, buys and answers
cards), three for more than that player's best. For comparison, The big one (level 4, major contracts, same site) gives
the grow player 210-271 shipments on time. The flagship's lowest grow run (151, seed 99) is the yard jam below.

## Found on the way: the Regional DC's yard can jam for good

Calibrating The flagship, the career check's player went under in two of four runs with the first tier numbers, and
one run in four still stalls with the numbers above (seed 99: from 17:20 on day 3 no shipment completes again). Traced
with a debug player (session scratchpad `chaldbg`), the stall is the yard, not the work: at 04:00 on day 4 the racks
held 8 pallets of 128, all five outbound doors were free, the four inbound conveyor doors (N1-N4) each held an inbound
truck marked waiting, eight outbound trucks were "approaching" doors they never reached, seven inbound trucks queued,
and every forklift stood idle. Reputation then drains on trucks queuing on the road until the career fails. The first
numbers' run on the same seed jammed the same way on day 2.

This is the parcel hub yard's gridlock that the 2.6.1 fixes thread recorded as left open ("yard truck ring gridlocks
at busy hubs"); bigger contracts reach it sooner because they bring more trucks to one site. It is not new code here,
and fixing it is yard and traffic work outside this lane, so it is left as it is and recommended as its own task. The
national and flagship tiers were reshaped (fuller artics, as many trucks as a major client) to keep them from walking
players into it.

## Achievements

Five more, after the 43 (whose ids and order are unchanged): Premier operator (level 6), Market leader (level 8), Hall
of fame (level 10), Shaped by experience (five perks), Top flight (a month in the Premier league). The "big league"
achievement still counts the National league or above. The five ids need adding in Steamworks when the App ID exists;
the Steam docs now say 48.

## Checks

| Check | Result |
| --- | --- |
| Full test suite (sim and perks, before the challenges and the tier reshaping) | 1,356 passed, 0 failed, 25 skipped of 1,381 (main 76fd3ce: 1,334 / 0 / 25 of 1,359); no recording moved, none re-recorded |
| Full test suite on 6f9ee76 (the three code commits) | 1,361 passed, 0 failed, 25 skipped of 1,386 (51 min); after the last commit's test edit, `Progression7` and the challenge tests again: 48 of 48 |
| New tests | `Progression7/`: LevelsTests 13, PerkTests 9, ChallengeLevelsTests 3 (with the theory cases); the ported curve test and the achievement and challenge counts updated |
| `wareflow-sim acceptance` | 19 of 19 |
| `wareflow-sim peaks` against `tests/fixtures/peaks/baseline-hub.json` | gates pass; 134 of 134 summary values and 216 of 216 run values (36 runs) equal to the baseline: classic play has not moved |
| `wareflow-sim challenge` for the two new challenges | the table above (4 seeds, both players) |
| `wareflow-sim career`, 480 game hours, three players | level 4 at 147-153 game hours; 5,000-13,000 XP a day after it (the pacing of levels 5 to 10) |
| Windows player (6f9ee76) | built, 183.8 MB; smoke run 0 errors; save check 5 of 5; Steam self-test 111 of 111 |
| Game code against Unity 6000.6.8f1 | compiles, 0 errors; four HudShot runs, the pictures below |

Not run: a frame-rate bench (nothing new is drawn in the world: the new parts are HUD pages), and a person playing a
career past level 5.

## Pictures

HudShot batch pictures (Editor/HudShot with the new `p7:` steps) in `pictures/`, of a classic career set up at each
moment:

1. `01-level-2-and-the-first-perk-point.jpg`: level 2's card with Pick a perk, the Goals tab's level card and the board.
2. `02-three-levels-at-once-and-take-confirm.jpg`: three levels at once make one card; Take pressed once (Confirm).
3. `03-level-5-national-network.jpg`: level 5's card; the pace line on the level card.
4. `04-perk-board-at-level-8.jpg`: taken perks folded to green lines, three points to spend, the mastery row open.
5. `05-perk-board-all-points-spent.jpg`: every point spent, the board folded to one line a perk, then the road.
6. `06-the-road.jpg`: all ten levels with their XP and openings, "You are here" at level 5.
7. `07-network-menu-next-level.jpg`: the top bar's network menu, "level 6 brings the Premier Logistics League and a perk point".
8. `08-premier-league-promotion.jpg`: the Company tab's league after reaching level 8: promoted to the Premier.
9. `09-challenges-for-the-national-stage.jpg`: the challenge list with National account open and The flagship locked.
10. `10-handbook-growth-page.jpg`: the Handbook's Growth page.

## Where it is in the code

- `Sim/Config/Levels.cs`: levels 5 to 10 and `NATIONAL_XP`; `Sim/Systems/EconomySystem.cs` (ProgressionSystem) raises
  every level the XP has reached in one check.
- `Sim/Config/Contracts.cs`: tiers 5 and 6, `TopTier(level)`, `MaxOpenOffers(level)`; `Sim/Config/Warehouse.cs`
  `SiteTier` reads `TopTier` (a distribution centre's cap is now 6); `ContractSystem` keeps the level's open offers.
- `Sim/Config/League.cs`: the Premier division; `CompanyFacts.DivisionPlayed`.
- `Sim/Config/Research.cs` `SECOND_FOCUS_LEVEL`; `ResearchSystem.Focuses/FocusOpen`; `ElementsViews` names both.
- `Sim/Config/Perks.cs`, `Sim/Model/Progression7.cs` (`Progress.perks`, missing until the first), `Sim/Systems/PerkSystem.cs`,
  `Sim/Commands/PerkCommands.cs` (`TakePerk`); hooks in `ResearchSystem`'s helpers, `SimContext.Make`, and
  `ContractSystem.OfferPace`/`BuildTerms`.
- `Sim/UiModel/CareerViews.cs`: the level card, the pace, the road (`Unlocks`, `Brings`) and the perk board.
- `Game/HudCareer.cs`: the Goals tab's Career sections and the `p7:` picture steps; `HudOverlays` (level-up card,
  Goals page), `HudPanel` (tab count), `HudTopBar` (network menu), `HudShotHooks`.
- Tests: `unity/Sim/WareFlow.Sim.Tests/Progression7/` (levels, perks, challenges), and the ported tests' new counts.

## For Andrew

- **Nothing needs a decision to merge.** The numbers that shape the late game are set as recommended: XP for levels 5 to
  10 (70,000 to 480,000), one perk point a level, the perk figures, the tiers' pay (1.55 and 1.72 times), and the new
  challenges' stars. Any of them is a one-line change in `Sim/Config` if play says otherwise.
- **The yard jam** (above) is the biggest risk a long career meets, and it predates this work: worth its own task.
- **Steam**: five more achievement ids (level-6, level-8, level-10, perks-5, premier) to add in Steamworks with the 13
  from round 5.
- **Merging with the other round 7 threads**: expect small conflicts at list ends (Achievements, Challenges, the
  HudShotHooks step switch, the Handbook pages, the docs' section numbers and the Steam docs' achievement count, which
  must end as the game's own total). This branch touches `ResearchSystem`'s effect helpers, `SimContext.Make`,
  `ContractSystem.OfferPace`/`BuildTerms`/the offer cadence, `EconomySystem`'s level check, `ElementsViews`,
  `HudOverlays` (Goals page, level-up card), `HudPanel` (tab count) and `HudTopBar` (network menu). The gameplay
  thread adds two challenges too (unlocks 13 and 15): the merged list must stay in unlock order (express-lane 13,
  national-account 14, empty-shelves 15, flagship 17, as `ChallengeTests` checks), with the count test at 13.
