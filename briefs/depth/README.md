# WareFlow 2.3: gameplay depth (Late-career depth and deeper management)

Built on branch `claude/project-thread-80g8yw` off main 80ca2c3 (2.2.0), on Andrew's PC, from the proposal doc
https://claude.ai/artifact/Uc7JTWheqZ4Vbn2oSBiKQy and `briefs/next-2.3/plan.md` (phase 2). The Clear and safe thread
(`claude/project-thread-bn7eyw`) builds phases 1 and 3 beside it. The report, with the decisions left for Andrew, is
the Claude Doc https://claude.ai/artifact/VaiN6r97KdLygu8K2CCF5M. Nothing here is pushed.

Every change is its own commit with its own tests (`unity/Sim/WareFlow.Sim.Tests/Depth/`). Every new save field is
optional and missing until used, so 2.2.0 careers and 1.x exports load and play as before.

## What was built

| Commit | Feature | What the player gets | Moves the game? |
| --- | --- | --- | --- |
| 780a816 | Reputation that survives a bad evening (plan 2.1) | A late shipment costs -1 just late to -3 an hour late (Balance.LateReputation); one site loses at most 4 a game hour to late and short loads and road queues (Helpers.CapLoss) | Yes: every whole-game fixture |
| 224d796 | The C# recordings for it | 65 comparisons moved to the C# game's own recordings, peaks baseline re-recorded | |
| 1ce11ce | Career milestones (plan 2.2) | Six rising ladders on the goals card once the 18 goals are done (Goals.LADDERS) | No |
| 2c982b7 | Graded peak season (plan 2.3) | Heavier each year from the second, graded A to E, bonus, best score to beat (PeakNotices.history) | No (first peak on day 12) |
| b92a7c2, 80e5612 | Incident cards that scale (plan 2.4) | Rush orders, surges and the prices of repairs, reroutes, recounts and repacks grow with the work booked (EventSystem.IncidentScale) | Only the 1.11.0 save's card prices (re-recorded in 80e5612); peaks unchanged, the bot takes free defaults |
| 6bc2f3d | Opt-in rescue loan (plan 2.5) | Settings switch, off by default; once a career; repaid from a quarter of each day's takings (Progress.loan) | No (off) |
| f98efd7 | Clients remember | Loyal clients pay up to 10% more and renew a day longer; a lost client stays away and pays less (Progress.clients) | Yes (renewals) |
| 65e3bca | Offer terms and a counter-offer | Sign as offered, strict (90% for more pay) or relaxed (70% for less); ask for more once (ContractOffer.counter) | No |
| 5e4a652, d7368c2 | Two more daily targets | Clean day and takings day on days 4 and 5 of the rotation | Yes: days 4 and 5, and the 1.4.0 save's target (re-recorded in d7368c2) |
| 69e60e0 | Difficulty and seed at New game | Relaxed, Standard (the game as it was), Demanding (Progress.difficulty); type a seed to replay a start | No (Standard) |
| 533988d | Forklift wear | Past 80 busy hours since a service, or past 20 days old, a worn part may fail; a service resets it (Forklift.serviceBusy) | No (in five days) |
| 211fed8 | Sell a forklift back | The newest bought forklift, when free, for 60% of its price less age and hours | No |
| 7fe9d2b | Peaks baseline at the tip | | |

## Checks

- Unit tests on main 80ca2c3: 925 passed, 0 failed, 23 skipped (948). At the branch tip: 986 passed, 0 failed,
  25 skipped (1,011, with 61 new tests in `Depth/` and two new recorders).
- Acceptance 19/19 at the reputation rule and at the tip.
- Peaks, the reputation rule against the 2.2.0 hub baseline: grow collapses 1 to 0, median reputation 87.1 (min 13.1)
  to 90.4 (min 81.5), worst 6 h fall 19.6 to 10.9; grown 86 to 90.3, on time 88.4% to 92%, shipments 389 to 355;
  regional10 still collapses 6 of 6 (median 3.3 to 32.5); regional4 76.4 to 82.4.
- Peaks at every later commit against the one before: only client memory and the two daily targets move it (a point
  or two of reputation, under 2% of shipments); every gate passes at every commit.

## Pictures

`pictures/` holds before (main) and after (this branch) HUD pictures from the same late-career save: the title screen
(difficulty and seed), the Contracts tab (sign-on terms and the client's record), the Overview (the graded peak card and
the milestone notices), a worn forklift bought for the site (its wear and Sell back) and the Goals tab.

## Merging with Clear and safe

A trial merge of this branch with `claude/project-thread-bn7eyw` at 3adb4cb conflicts in two files only, both small:
`Game/HudPages.cs` and `Game/HudTitle.cs`. Its finances lines should then show `LedgerKind.loan` and a forklift sold
back (a purchase line with a plus).
