# WareFlow round 8: levels and progression

Built on branch `claude/project-thread-dv02j1` off main `8f8144c` (2.7.0), on Andrew's PC in `.worktrees\progression-8`.
Four sibling threads run beside it this round (graphics and animation, gameplay features, the office and staff, making
the game feel more real); this one is the levels-and-progression part of Andrew's ask: what can be added to make the
game more playable, with more to work towards.

Nothing new happens before the career's second month (day 8) or below network level 5 unless the player reaches it,
and nothing new draws from the game's random stream. Every test scenario, the acceptance run and the peaks suite (whose
runs end before day 6) play exactly as on 2.7.0: no fixture and no peaks baseline was re-recorded. Old careers load as
they were.

## What was missing

| What a long management career usually has | WareFlow 2.7.0 | Built here |
| --- | --- | --- |
| Aims at every time scale: today, this month, this year, the whole career | A target each day, the league each month, peak season each year, goals for the whole career, but nothing that asks for something new each month | **The board's monthly targets**: three aims a month, sized from the month before, with a verdict on each month |
| A guide through the late game | The 18 goals end at network level 4; levels 5 to 10 had only the milestone ladders (and those only once all 18 were done) | **Lead the nation**: a fourth goals chapter of eight for the national stage |
| Something after the last rank | Level 10 at 480,000 XP, then the bar says "Top level" for good; 9 perk points for 15 perks | **Hall of fame stars**: one every 60,000 XP after level 10, each paid, the first six with a perk point |
| Records of the new things | 48 achievements | **Five more** (53) |

## The board's monthly targets

The game's site calendar runs a month every seven game days (the trade league already keeps it). From the career's
second month (day 8) the company's board meets as each month begins and sets three targets, one of each sort:

| Sort | Targets (one a month) | How it is sized |
| --- | --- | --- |
| Volume, in turn | Complete N shipments · Make $N net · Earn N XP | 5% more than last month (at least 40 shipments or 1,500 XP; after a month without profit, back in profit by $2,500) |
| Service | Keep N% of shipments on time · Raise reputation to N · Keep penalties under N% of revenue · No more than N accidents | On time: last month's share plus 2 points, between 80% and 97%, over at least 60% of last month's shipments. Reputation: 3 above where the month starts (never past 99; left out at 97 or more). Penalties: last month's share cut by a fifth, to the nearest half per cent, between 2% and 15%. Accidents: three quarters of last month's, rounded down (a month without one after a month with one or none) |
| Growth | Sign a new client (two from level 4) · Meet 5 daily targets · Finish a research project · Buy 2 upgrades | Research only while a project can be taken; investment only with the cash for two of the cheapest upgrades |

- Each target pays **1.5% of last month's revenue** (at least $1,000) and **3% of last month's XP** (at least 150) the
  moment it is met; on time, clean books and safety are judged once the month is over. **All three** bring the board's
  bonus of as much again.
- The sorts rotate with the month and the career's seed, so two careers get different months and the same career always
  gets the same ones.
- One notice as each month begins says last month's verdict (Delighted, Pleased, Concerned, Disappointed) and the new
  targets; each target met has its own notice; the money goes to the ledger as "Board: …" and counts as a reward in the
  finances.
- The **Goals tab** shows the month's three targets with their progress and pay, the bonus, and the board's verdicts on
  the months gone (the last six, with the run of good months). The **Overview** shows the month as a card under the
  day's target. Before day 8 the Goals tab says when the board first meets.
- A career saved before the board and loaded part-way through a month gets that month's targets cut to the days left.
- No board in a challenge or during the guided shift.

## Lead the nation

A fourth chapter of goals, opened at **network level 5** (a notice says so; until then the Goals tab names what opens
it). The first eighteen goals stay as they are, and the career milestones still open once those eighteen are done; with
the chapter open, its goals lead the Overview's goals card and the milestones fill what room is left.

| Goal | Reward | Opens |
| --- | --- | --- |
| Sign a national contract | $15,000 | 5 |
| Take a know-how perk | $10,000 | 5 |
| Delight the board (all three targets in one month) | $12,000 | any |
| Hold three accreditations at once | $15,000 | any |
| Play a month in the Premier league | $20,000 | 6 |
| Finish a second company focus | $20,000 | 7 |
| Sign a flagship contract | $25,000 | 8 |
| Reach the hall of fame (level 10) | $50,000 | 10 |

A national or flagship contract now keeps its size class when signed (the goals need to know), and only those do. A
career saved before this chapter that is already past level 5 has the goals it has met counted as done without a reward,
as goals were when they first came.

## Hall of fame stars

Past level 10 every 60,000 XP is a hall of fame star: $25,000 to the company and, for the first six, a perk point,
enough to take every perk on the board (9 from the levels and 6 from the stars). The level card fills towards the next
star and names its pace, the top bar counts the stars, and the road says what level 10 leads to.

## Achievements

Five more after the 48, whose ids and order are unchanged: **A good month** (all three of the board's targets in a
month), **The board's favourite** (four good months in a row), **Leader of the nation** (every goal of the chapter),
**Living legend** (a hall of fame star) and **The complete company** (all fifteen perks). The Steam docs now say 53
achievements (106 icons) and 26 goals in four chapters; the five ids need adding in Steamworks with the earlier ones.

## How the board plays

Set from `wareflow-sim career` runs of 552 game hours, long enough for two board months to be judged (November, days 8
to 14, and December, days 15 to 21): six careers, the career check's player growing a network (seeds 20481 and 7), the
hybrid player (7 and 99) and the expanding player (99 and 20481). These players never look at the board: they sign, buy
and expand by their own rules and never research, so they show what the targets ask of a company going about its
business. A person who plays to the month's targets should do better.

| Tuning | Judged targets met | Months with all three |
| --- | --- | --- |
| First try: 10% more each month, on time from 90%, penalties under 3%, no accident | 9 of 36 (25%) | 0 of 12 |
| As built: 5% more, on time from 80%, penalties and accidents cut from last month, back in profit by $2,500 after a loss | 16 of 36 (44%); 16 of 32 leaving out research, which these players never do | 0 of 12 |

What the first try showed: a busy site had 8 to 45 accidents a month and penalties of 4% to 18% of revenue, so a month
without an accident or under 3% penalties was never met; two XP targets were missed by under 2%. As built, the volume
targets were met 8 times of 12, service 3 of 12 and growth 5 of 12 (research 0 of 4; investment, new clients and daily
targets 5 of 8). All three in one month is the stretch the board's bonus, "Delight the board" and the achievements are for.

Two of the six careers went under late on day 22 or 23 (the hybrid player on seed 7 and the expanding player on seed 99).
The same two careers on 2.7.0 ended at reputation 96.8 and 27.8. The board's money let the hybrid player buy sooner
(capital spent $321,750 against $231,250) and grow into a distribution centre on day 22, which it then could not run;
these players spend down to their last dollars, so a little more cash moves them to the edge sooner. The board takes no
money away: it only pays.

## Checks

| Check | Result |
| --- | --- |
| Full test suite (f942a95, the final code; also on 0d91012 before the retune) | 1,435 passed, 0 failed, 25 skipped of 1,460 (24 min 47 s); main 8f8144c had 1,418 / 0 / 25 of 1,443. No recording moved, none re-recorded |
| New tests | `Progression8/`: BoardTests 10, NationTests 7; the ported achievement and Steam docs tests and round 7's career card test updated for the new counts and the stars |
| `wareflow-sim acceptance` (f942a95) | 19 of 19 |
| `wareflow-sim peaks` against `tests/fixtures/peaks/baseline-hub.json` (0d91012 and f942a95) | gates pass; 36 of 36 runs and the 138 gate and summary values equal to the baseline |
| `wareflow-sim career`, 552 game hours, six careers (and the same three on 2.7.0) | the section above |
| Game code against Unity 6000.6.8f1 | compiles, 0 errors; four HudShot runs (the pictures from the last, on f942a95), 0 game errors (an editor search-index exception at start-up, from Unity's own Search package) |
| Windows player (21c72a9) | built, 184 MB; smoke run 0 errors; save check 5 of 5; Steam self-test 111 of 111 |

Not run: a frame-rate bench (nothing new is drawn in the world: the new parts are HUD sections and a card), and a person
playing a career past day 8.

## Pictures

HudShot batch pictures (`Editor/HudShot` with the new `p8:` steps, which set a career's clock, day records, level, XP
and reputation directly) in `pictures/`:

1. `01-the-board-first-meets-on-day-8.jpg`: day 5, the Goals tab: the board first meets on day 8.
2. `02-lead-the-nation-before-level-5.jpg`: the fourth chapter's line before level 5.
3. `03-the-boards-three-targets-for-the-month.jpg`: the start of the second month: earn XP, raise reputation, finish a research project.
4. `04-a-target-met-mid-month.jpg`: day 11: the reputation target met, its notice, the others' progress.
5. `05-the-board-on-the-overview.jpg`: the Overview's card under the day's target.
6. `06-the-month-judged-and-the-next-set.jpg`: day 15: the XP target met at the month's end and the next month's notice with the verdict.
7. `07-the-next-month-and-the-boards-verdicts.jpg`: the new month's targets (shipments, clean books, investment) and the board's verdicts.
8. `08-lead-the-nation-open-a-goal-paid.jpg`: level 5: the chapter open, a know-how perk taken and its goal done.
9. `09-hall-of-fame-stars.jpg`: two stars past level 10: the level card towards the third, the top bar, ten perk points to spend.
10. `10-handbook-growth-page.jpg`: the Handbook's Growing the company page with the stars, the board and the chapter.

## Where it is in the code

- `Sim/Config/Board.cs` (kinds, sizing, rewards, titles), `Sim/Systems/BoardSystem.cs` (figures, setting a month,
  measuring, judging), `Sim/Simulation/NetworkProgression8.cs` (`CheckBoard` on tick slot 25, `CheckHallStars` on slot 9,
  `OpenNation`, `PayNation`; one line in `Network.Tick`, one in `CheckDaily`, the carry in the constructor, and
  `CheckGoals` split into `PayGoals` and `PayNation`).
- `Sim/Model/Progression8.cs`: `Progress.board`, `Progress.nation`, `Progress.hallStars`, `Contract.tier`, all missing
  until first used.
- `Sim/Config/Goals.cs` (`NATION`, `NationFacts`, `TOTAL`, the fourth chapter), `Sim/Config/Levels.cs` (stars),
  `Sim/Config/Perks.cs` (`STAR_POINTS`), `Sim/Systems/PerkSystem.cs` (`Points`), `ContractSystem.AcceptOffer` (tier),
  `Sim/Config/Achievements.cs` (five appended), `FinanceViews.IsReward`, `Handbook` (Growth page).
- `Sim/UiModel/BoardViews.cs`, `GoalViews` (the chapter's rows), `CareerViews` (stars, road).
- `Game/HudProgression8.cs` (the Goals tab's board section, the Overview card, the chapter's line, `p8:` picture steps);
  hooks in `HudCareer`, `HudOverlays` (Goals page), `HudPages` (Overview), `HudTopBar` (stars), `HudShotHooks`.
- `wareflow-sim career` prints the board's months.

## For Andrew

- **Nothing needs a decision to merge.** The numbers are set as recommended: targets 5% above last month, 1.5% of
  revenue and 3% of XP a target, the bonus as much again, the chapter's rewards ($167,000 together), a star every 60,000
  XP for $25,000. Each is one line in `Sim/Config`.
- **Steam**: five more achievement ids (board-month, board-run, nation, hall-star, all-perks) to add with the earlier ones
  once there is an App ID.
- **Rollback**: 2.7 loads a 2.8 career: it ignores the board, the chapter's marker, the stars and contract tiers, and skips
  the chapter's goal ids and the five achievements in the save's lists. Saved again by 2.7 and brought back, the board
  starts its record afresh and the chapter reopens with its paid goals kept; a career past level 10 would be paid its
  stars again, so it should not make that round trip.
- **Merging with the other round 8 threads**: expect small conflicts at list ends (`Achievements`, `HudShotHooks`'s step
  switch, the Handbook, the docs' section numbers: implementation log section 18, backlog 3j). This branch adds no
  challenge (gameplay-8 owns `Challenges.ALL` this round) and no advisor tip. The Steam docs' achievement count must end
  as the game's own total (53 unless another thread adds some). It touches `Network.Tick`, `Network.CheckDaily`,
  `Network.CheckGoals` and the `Network` constructor, `ContractSystem.AcceptOffer`, `PerkSystem.Points`,
  `FinanceViews.IsReward`, `HudPages` (Overview, under the day's target), `HudOverlays` (Goals page), `HudCareer` and
  `HudTopBar`.
