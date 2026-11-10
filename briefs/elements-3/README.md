# WareFlow round 3: new game elements

Built on branch `claude/project-thread-c4w1h2` off main bb5b5c8 (WareFlow 2.3.0), on Andrew's PC in
`.worktrees\elements-3`. Nothing is pushed: the four round-3 threads (graphics, realism, gameplay depth and this one)
are merged and released together.

Andrew asked for "other gaming elements to improve on game depth and gameplay", chosen by research. This thread adds
new systems; the depth thread deepens the existing ones (pay, crews, training, forklift hire, client volume, energy,
slow stock, loans), so none of those are touched here.

## What was researched

The most common complaint about tycoon games is a repetitive mid and late game: money stops mattering, the best
strategy is solved and there is no goal past growth. WareFlow already had goals, career milestones, achievements, a
graded peak season, daily targets, warned incidents and difficulty. What it lacked, and other management games use:

| Pattern | Seen in | Built here |
| --- | --- | --- |
| Research with tiers and an exclusive branch: a money sink with a choice that shapes the late game | The Settlers: New Allies (one of three advanced trees), Two Point Hospital (research room); Positech's notes on keeping late research meaningful | Research programme |
| Rivals and a table to climb; yearly awards with trophies | Theme Hospital (judged each year: trophies, reputation, cash), Two Point Hospital (awards ceremony), Railway Empire and Industry Tycoon (rivals) | Trade league and quarterly awards |
| Scenarios with stars, a clock and unlocks | RollerCoaster Tycoon (completing one unlocks the next), Jurassic World Evolution (challenge mode), Two Point Hospital (one star unlocks the next hospital) | Six challenges |

No specific game is copied: the names, numbers and rules are WareFlow's own. Sources are listed in the report doc.

## What was built

| Commit | What | Moves the game? |
| --- | --- | --- |
| 4b016f3 | The three systems in the simulation, with 36 tests | No, until used |
| fd12929 | Fixes from the first pictures: a rival's month so far keeps its on-time share; challenge texts; a briefing notice | No |
| 2750ad2 | Company tab, Challenges on the title screen, `wareflow-sim challenge` | No |
| 60ec690 | The league counts volume and promotes at a month's end; a challenge's profit is its operating profit | No |
| e078eec | Company tab: the league first, finished research folded; HudShot steps documented | No |
| 449f97e | Challenge star targets from the headless play-outs | No |
| f180bdb | A career's first month is played in the local league | No |

"No" means a career that never starts a project, never reaches the end of a league month (day 8) and is not a
challenge plays and saves exactly as before: every parity recording and the peaks baseline are unchanged.

### Research programme

Fifteen projects in four tiers, one at a time for the whole company, paid when started (a purchase: "Research: …")
and finished after their game hours. A finished project works at every site for good. Tier 3 is the company focus:
only one of three, each with its own follow-on at tier 4. A company can finish 10 of the 15.

| Tier (level) | Project | Cost | Hours | Effect |
| --- | --- | --- | --- | --- |
| 1 | Stretch-wrap standards | $4,000 | 5 | Damaged-pallet cards half as often |
| 1 | Planned maintenance | $5,000 | 6 | Breakdown cards 40% less often |
| 1 | Gate number-plate cameras | $5,000 | 6 | Check-in 25% quicker |
| 2 | Handheld scanners | $9,000 | 8 | Scans and paperwork 20% quicker |
| 2 | Dock guidance lights | $10,000 | 8 | Reversing onto docks 15% quicker |
| 2 | Carrier booking portal | $11,000 | 10 | Detention 30% lower |
| 2 | Customer ETA alerts | $12,000 | 10 | Late shipments cost 25% less reputation |
| 2 | Near-miss reporting | $12,000 | 10 | Accidents 30% rarer |
| 3 (focus) | Express desk | $20,000 | 12 | Express and rush orders pay 15% more |
| 3 (focus) | Quality assurance | $20,000 | 12 | On-time bonus 18% instead of 12% |
| 3 (focus) | Lean handling | $20,000 | 12 | Picks, drops and fork moves 6% quicker |
| 4 (after Express desk) | Same-day network | $32,000 | 16 | Rush cards 50% more often |
| 4 (after Quality assurance) | Service guarantee | $32,000 | 16 | On-time shipments build reputation 25% faster |
| 4 (after Lean handling) | Yard planning system | $32,000 | 16 | Check-in 25% and docking 15% quicker |
| 4 | All-weather yard | $38,000 | 16 | Weather slows the yard, docks and people outdoors half as much |

Where the effects go: the random cards' weights (`EventSystem`), the accident chance at a near miss
(`SafetySystem`, one multiplier at the end of the calculation), the reputation rule and the on-time bonus
(`ShipmentSystem`), express and rush pricing (`ScheduleSystem`), and the site's modifiers through one call in
`SimContext.Make` (`ResearchSystem.Perked`). With nothing finished every figure is exactly 1.

### Trade league

Every calendar month (seven game days) the company is ranked against four rival firms of its division; 1st to 3rd
pay a prize, a win is a trophy, and after every third month the four trade awards are given (Operator of the
quarter, On-time award, Safety award, Most improved). Score out of 100: 50 on-time share, 25 reputation, 10 safety,
15 volume (shipments against the division's month; the pace while it runs). The division is fixed when the month
before closes, so a level-up is a promotion for the next month; a career's first month is the local league's.

| Division | Levels | Rivals | Prizes | Award |
| --- | --- | --- | --- | --- |
| Southfield & District League | 1 | Hollins Haulage, Quickstep Couriers, Meadow Lane Storage, Brightline 3PL | $2,500 / $1,200 / $600 | $3,000 |
| Regional Logistics League | 2-3 | Northgate Freight, Kestrel Logistics, Brightline 3PL, Union Haulage | $6,000 / $3,000 / $1,500 | $6,000 |
| National Logistics League | 4 | Atlas Distribution, Kestrel Logistics, Meridian Supply Chain, Brightline 3PL | $12,000 / $6,000 / $3,000 | $12,000 |

The rivals' months come from a hash of the career's seed (never the game's random numbers). Prizes are booked as
rewards ("Prize: …", `FinanceViews.IsReward`). Nothing is written until the first month closes.

### Challenges

Six set starts with three stars on one measure, played in a save of their own (slot 4, never with the careers); the
best is kept on the computer (`challenges.json` beside the saves) and stars open the harder ones. A challenge career
earns no goals, daily targets, achievements or league places. Targets set from `wareflow-sim challenge` (seeds 20481,
7, 99; [the run](challenge-calibration-2026-11-10.txt) was made with the first targets):

| Challenge | Start | Days | Measure | Stars at | Opens at | Autopilot | Bot player |
| --- | --- | --- | --- | --- | --- | --- | --- |
| The turnaround | Southfield, $6,000, rep 45 | 3 | Reputation | 85 / 91 / 95 | 0 | 86-87 | 96-98 |
| Make it pay | Southfield, $12,000 | 3 | Operating profit | $2,000 / $4,500 / $7,500 | 0 | $1.6k-3.0k | $0.2k-7.5k |
| Peak rush | Riverside, level 2, day 12 | 4 | Shipments on time | 150 / 280 / 390 | 2 | 153-161 | 320-392 |
| Cold start | Eastport, level 3, $25,000 | 4 | Operating profit | $20k / $50k / $80k | 4 | $22.7k-25.6k | $75.7k-78.4k |
| On a shoestring | Southfield, demanding, $2,500 | 4 | Operating profit | $2,000 / $6,000 / $11,000 | 6 | $1.7k-2.7k | $5.6k-10.8k |
| The big one | Regional, level 4, $40,000 | 3 | Shipments on time | 90 / 200 / 260 | 9 | 96-98 | 220-246 |

### In the game

- A ninth tab, **Company** (trophy icon): a challenge's stars and clock, the league's table for the month so far,
  the research programme (Start asks for a second press), and the trophy cabinet. Its count is the number of
  projects the company can start while none runs. Notices about the new elements open it.
- The title screen's **Challenges** entry, the list with best stars, Play and Continue.
- The Overview's challenge card in a challenge career (the goals card is hidden there).

Pictures in [pictures/](pictures/): 01 the Company tab on day 1, 02 a project in progress, 03 the programme later on
(finished projects folded, a focus in progress), 04 the league after October with a trophy, 05 the title screen's
Challenges, 06 a challenge on the Overview, 07 a challenge on the Company tab.

## Checks

- Full suite at 2750ad2: 1189 passed, 0 failed, 25 skipped of 1214 (39 min); no parity recording moved.
  `Elements/` tests at the tip: 38 passed.
- Acceptance 19/19. Peaks against `tests/fixtures/peaks/baseline-hub.json`: gates pass, all 36 runs identical to the
  baseline (reputation, on time, net and shipments, 144 of 144 values).
- Windows player at e078eec: build 177 MB, smoke 0 errors, save check 5/5, Steam self-test 111/111.
- The Game code compiles against Unity 6000.6.8f1; HudShot pictures at 1920 × 1080 and 1600 × 900 (the nine tabs fit).
- On the finished branch (8c9b9dc): full suite 1191 passed, 0 failed, 25 skipped of 1216 (31 min); acceptance
  19/19; peaks gates pass with all 36 runs identical to the baseline; Windows player 177 MB, smoke 0 errors, save
  check 5/5, Steam self-test 111/111.

Not run: a person playing the challenges (the targets come from bots); a frame-rate bench (nothing new is drawn in
the world, only HUD pages).

## Merge notes (for the combined release)

- Shared files touched, all small: `Sim/Model/Company.cs` (Progress `partial`; NotificationLink `company` appended
  last), `Sim/Simulation/Network.cs` (`partial`; one `CheckElements(t)` line in Tick on slots 7, 13, 19; one guard
  line each in CheckGoals, CheckDaily, CheckAchievements), `Sim/Simulation/Context.cs` (SimContext.Make wraps the
  modifiers), one multiplier each in `EventSystem.cs` (draw weights), `SafetySystem.cs` (end of the accident chance),
  `ShipmentSystem.cs` (reputation line and the two on-time bonus lines), `ScheduleSystem.cs` (prioMult),
  `UiModel/FinanceViews.cs` (IsReward knows "Prize: "). HUD: `HudPanel.cs` (enum value `company` last, its TABS row,
  icon, badge, a null-safe tab key), `HudPages.cs` (one case, one Overview line), `HudOverlays.cs` and `HudTopBar.cs`
  (one link case each, a toast label), `HudSelectionFloor.cs` (trophy and flask glyphs after calendar),
  `HudTitle.cs` (three lines), `GameRunner.cs` (CHALLENGE_SLOT, StartChallenge), `HudShotHooks.cs` (default case).
- No EventKind, LedgerKind or SaveSystem change, no fixture re-record.
- Docs: implementation log section 13 and backlog 3f here; renumber if another thread took those numbers.

## Rollback

Revert newest first. A save made with the branch carries the new optional `progress.research`, `league` and
`challenge` records, which 2.3 ignores; a notice linked to the Company tab (`"link": "company"`) is the one thing 2.3
could not read, so clear the bell (or start from a save made before) when going back. A challenge's own save
(`slot4.json`) and `challenges.json` are not read by 2.3 at all.
