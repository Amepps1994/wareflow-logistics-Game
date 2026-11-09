# After 2.2.0, phase 1: Clear and safe (9 November 2026)

The first of the three phases in the [build plan](plan.md) Andrew chose ("All three, in that order"). Eight HUD fixes
with no change to how the game plays: nothing under `Sim/Systems`, `Sim/Commands` or `Sim/Simulation` changed, the
save format is the same, and no setting changed its default. Built on Andrew's PC in `.worktrees\next-2.3`, branch
`claude/project-thread-bn7eyw`, off main `80ca2c3` (2.2.0). Nothing is pushed.

Phase 3 (Steam-ready build) has its own report: [phase-3-steam-ready.md](phase-3-steam-ready.md).

## What changed

1. **The dock panel says truly why a docked truck's jobs have no forklift** (WAIT-1). 2.2.0 said "N forklifts are free
   and on the way" whenever the jobs had no reason of their own, even when none was coming. The panel now replays the
   dispatcher's own checks without changing anything and names the job and the fix: free forklifts the next round gives
   it; the door already at its Forklifts per door, or another truck's job taking a one-forklift door first; a job
   ordered for one forklift; each forklift's reason when none is free (busy, broken down, in service, held for your
   orders, nobody aboard, charging, low battery) with the fix (the repair card, Resume, the Staff tab, Prioritize);
   forklifts that go back to loading another truck first (which no priority changes); jobs that rank higher. The two
   sentences 2.2.0 had are kept word for word where they are true, so the views recorded from 1.x did not move.
2. **Finances that add up** (FIN-1, `01-finances.jpg`). Net today stays the day's revenue less its costs and penalties
   (the figure the day record, the profit target and the top bar use), now with its margin. Purchases (upgrades,
   growth, conveyors, a new site) and rewards (goals, the day target, the first shift), which move the cash outside
   it, get their own rows on a day that has them, with **Cash change today**: what the day did to the cash, to the
   dollar. **Penalties at risk**: the late penalties the shipments running late now would be charged. Recent
   transactions says the ledger keeps only its last 80 lines. In the picture, 2.2.0 showed Net today +$5,579 while the
   cash had fallen; this pass shows the $7,500 forklift and a cash change of −$1,921 (the note under it appears because
   the picture tool jumps eight game hours in one frame; in play the HUD counts every line as it comes).
3. **Turn away, Dispatch part-loaded and Send away unfinished ask first** (`02`, `03`). The first press turns the button
   or the orders menu's row into "Confirm dispatch (4/5)" (or "Confirm turn away", "Confirm send away") in red with what
   the second press costs; a second press within four seconds sends the truck. A double-click does not confirm, Escape
   takes it back, and it goes when the selection or page changes. A plain "Depart site" still leaves at once.
4. **The last day report opens again** (`05`). Its card used to close for good. Now: the **Day N report** button at the
   top of the Performance tab, the **Y** key (again to close), or a row of Previous days for that day. It is rebuilt from
   the day records the save keeps (14 days a site), so it works after a load and with Settings' Day report off; before
   the first midnight the button is off and says when the first comes.
5. **Guided shift and help wording** (`06`, `07`). The welcome card names Space and keys 1 to 4 (and the buttons by the
   clock), the loading card the Needs attention list and N, the last card the day report at midnight and the key that
   opens it again. The help paragraph names all eight tabs (Goals and Dock schedule were missing).
6. **The two guided-shift edges left open in 2.2.0.** The advice for a wait for a door says the shift holds the yard
   autopilot only while it really does (it said so from the loading step on, after the hold ended). A delivery you
   moved to staging and the autopilot docked later no longer swings the camera to its door.
7. **Pause while reading covers more** (Settings → Accessibility, still off by default): the Goals tab, the day report and
   the guided shift's cards with nothing to do in the yard (the welcome, the tab steps, growing) now stop the clock too.
   A page opening over another pauses for that page; closing it lets the game run on as you had it; a speed you pick
   with a page open stands. The shift's 30-minute hand-over is game time, so it waits too.
8. **A key for every tab** (`04`, `08`): M Overview, J Contracts, K Stock, T Staff, U Upgrades, P Performance (with G Goals
   and B Dock schedule), each again to close, all movable in Settings → Controls. A player who had already moved another
   shortcut onto one of these letters keeps it; the help and Settings say which tab has no key then.

## How it was checked

- **Simulation suite** (`unity/Sim/test.ps1`): **974 passed, 0 failed**, 23 skipped (10 fixture recorders, and 13 tests from the 1.x game whose subject is its old React screens or 3D renderer), of 997, in 27 minutes, on the tip `b60b317`. 2.2.0 had 925; the 49 new tests cover the
  wait text, finances, the confirm, the report link, the guided shift's words and edges, and Pause while reading.
- **`wareflow-sim acceptance`**: 19/19.
- **`wareflow-sim peaks`** against `tests/fixtures/peaks/baseline-hub.json`: gates pass, and all 426 values (gates,
  summaries, 36 runs) equal the baseline.
- **Unity 6000.6.8f1**: the game code compiles with 0 warnings and 0 errors; the Windows player builds (103 MB) and
  `-wareflowSmoke` writes its picture with 0 errors logged.
- **Two independent review rounds**: eight reviewers (one per item), a skeptic per finding, then a second round on the
  fixes. 11 findings were confirmed in the first round and 6 in the second (wait-text edge cases, a slow double-click,
  an older day's report reading today's terms, keys an old binding shadows, three Pause while reading edges, the
  camera latch); all were fixed in `b60b317` with tests.
- **HudShot pictures** before (2.2.0's code) and after, in `pictures/`.

## Pictures

| Picture | What it shows |
| --- | --- |
| `01-finances.jpg` | Performance → Finances at 19:39 with a forklift bought: 2.2.0 left, this pass right |
| `02-truck-panel-confirm.jpg` | A part-loaded truck's panel; after one press, "Confirm dispatch (4/5)" |
| `03-orders-menu-confirm.jpg` | The same in the right-click menu |
| `04-help-keys.jpg` | The controls help: the tab keys, Y, Escape's new step |
| `05-day-report-again.jpg` | 23:44 on day 1, the button off with its reason; after midnight, the report closed and opened again |
| `06-guided-welcome.jpg`, `07-guided-last-card.jpg` | The guided shift's welcome and last cards with their new last points |
| `08-controls-settings.jpg` | Settings → Controls with the new rows (this pass only) |

## Commits

`1d1dbe4` tab keys, `81f0c6d` HudShot scroll step, `bd3354c` day report again, `c0ee8c1` wait text, `b6be146` confirm,
`8e5687b` finances, `9860952` guided shift wording, edges and Pause while reading, `b60b317` review fixes, then the docs.

## Left open

- Not tried by a person: the confirm's feel, the keys on a non-US layout, the wait text in a long busy game.
- The truck's own activity line still says "Waiting for a free forklift" (saved state; changing it moves the sim).
- Phases 2 (Late-career depth, now in its own thread) and 3 (Steam-ready build) are next.
