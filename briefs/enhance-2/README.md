# Further enhancements after 2.3 (9 November 2026)

Andrew asked for several threads to improve the game further; this one is the "further enhancements" share: what makes
the Unity game feel better to play outside new game rules, models and rendering (quality of life, HUD and menus, sound
feedback, camera and controls, onboarding, performance, and bugs found by looking at the game). Built on Andrew's PC in
`.worktrees\enhance-2`, branch `claude/project-thread-p5qxib`, off main `1f3457f`. Nothing is pushed.

No simulation rule changed: nothing under `Sim/Systems`, `Sim/Commands` or `Sim/Simulation` moved, the save format is
the same, and no setting changed its default. The new reading helpers live in `Sim/UiModel` (read only, with tests).

## How it was chosen

Every tab and the forklift, truck, staff, shipment and dock panels were pictured on 2.3 (HudShot, the classic site at
11:29 and the hub at 13:00 and 19:00, 1920 × 1080 and 1280 × 720) and read as a player would. The backlog's open HUD
items (ORDERS-1, WORK-1, HUD-COST) were weighed against what the pictures showed. Two measurements decided what not to
change (below).

## What changed

1. **An Orders list on the Overview** (`03`, `04`). The list under the tiles has a fourth option, **Orders**, next to
   Docks, Forklifts and Trucks, and the Active shipments tile opens it. Every open order, one row each: id and
   direction, pallets moved, client and door (or, behind a dot in its tone, what holds it up, the same sentence as the
   order's own panel), a short status, a progress bar and the time left on its clock. The most urgent come first: late
   ones still at the site, then held-up ones, then the rest by time left (a load at the site counts to its leave-by
   time), then loads already on the road, which nothing at the site can change. A heading counts late, held up and open.
   The 12 most urgent show, with a link for the rest, so a busy hub's list does not push the sections below out of
   reach. A row opens the order's panel. Until now the Overview tracked one shipment at a time behind arrows.
2. **The forklift panel says what is left of the job** (`01`). Under Current job, **Left to do: 37 m to drive · about
   3 min**, read from the route and the lifts, scans and paperwork still to come at the standard pace (a hint says
   turns, traffic and lane waits add to it; a charge or a hold ends the count with "then it waits").
3. **The pointer on a list row marks its thing in the world** (`06`). On the Overview's docks, forklifts, trucks or
   orders list, the row under the pointer puts the world's hover brackets and label on that dock, forklift or truck, as
   the pointer on it would, so a row is easy to find on the site.
4. **Each site keeps its camera view** (`07`). Switching sites (the site menu, `[` and `]`, search, a notice from
   another site) used to leave the camera where it was, which showed the wrong place of a differently laid-out site.
   Now each site comes back as the player left it (put there at once, not glided to), or at its opening view the first
   time.
5. **F5 saves now**, with a passing note: "Saved: slot 1, day 1 at 12:59" (`05`); a practice run, a career that is over
   or a game with no slot says why it was not saved. The controls help lists F5.
6. **Escape opens the game menu** when there is nothing left to close (the menu under the profile badge: Save now, Main
   menu, Save and quit, Settings, Controls & help); Escape again closes it. The help says so.
7. **Clicks for speed and pages.** Space, the speed keys and the top bar's speed buttons click when the speed changes,
   and a page clicks as it opens or closes, at the Alerts and clicks level. The game's own pauses (a decision, reading,
   a minimised window) stay silent.
8. **Fixes found in the pictures** (`01`, `02`): the line under the tabs said "1 trucks on site" and "1 shipments done";
   the Upgrades tab of a distribution centre showed the parcel hub's "Additional inbound door" with a green tick as
   "Built into this site" (it is now left out where it does not apply, and a building with no room for another dock or
   rack face says so with the padlock note instead of "built in").
9. **The Goals page is drawn every 1.5 s** instead of every 0.4 s: it is the dearest page to draw (below) and its figures
   move slowly; anything the player does still draws it at once.

## Measured and left alone

| What | Numbers | Decision |
| --- | --- | --- |
| Drawing the right panel (HudShot `drawcost`, editor, 1920 × 1080 and 1280 × 720) | Overview 1.6-2.4 ms a draw (Orders 1.6), Contracts 2.0-2.4, Stock 2.4-3.0, Staff 1.9-3.9, Upgrades 2.0-2.7, Performance 1.4-1.5, Schedule 1.1-1.2, Goals 3.8-5.2 (slowest 12.7-14.6) | only the Goals page's cadence changed; skipping draws while paused was weighed and left out (a stale panel after a command is the risk, and the saving is small) |
| The autosave every 30 s (a 3-day classic and a 3-day hub career, .NET 9) | save 110 KB; making the text about 4.4 ms, writing it to disk with its flush about 5 ms | left on the main thread: under 10 ms every 30 s does not pay for writing from a second thread (a save and a quit racing) |

## Pictures

In `pictures/`, 1920 × 1080 unless named: `01-before/after-status-line-and-forklift` (the status line and Left to do),
`02-before/after-upgrades` (the inbound door card gone at a distribution centre), `03-orders-list-720p`,
`04-orders-list-hub`, `05-quick-save`, `06-row-marks-dock` (the pointer on Dock 2's row marks Dock 2),
`07-site-view-left-southfield` and `07-site-view-back-from-riverside` (the same view after a trip to Riverside and back).

## Checks

On the tip `7d67e79`:

| Check | Result |
| --- | --- |
| Full C# suite (`unity/Sim/test.ps1`) | **1127 passed, 25 skipped, 0 failed of 1152** (37 min, with sibling threads' suites running beside it) |
| `wareflow-sim acceptance` | 19/19 |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; a fresh `--baseline-out` matches the baseline in all 427 numbers (only its free-text `made` note differs) |
| Game code against Unity 6000.6.8f1's assemblies | 0 errors |
| Windows player build | 167.5 MB (the DLSS files included), built from `7d67e79` |
| `-wareflowSmoke` | picture written, 0 errors logged, frame time 16.7 ms |
| `-wareflowSaveCheck` (a new folder in the scratchpad) | 5 of 5 points saved and read back the same, 0 errors |

New tests: `OrderBoardTests` (5 cases), `JobLeftTests` (5), one more in `StatusLineTests`. No bench was run: nothing
here changes what the GPU draws.

## Left open

- A person playing: the clicks, F5, Escape's menu and the row marking were checked in code and pictures, not by hand.
- A pointer that changes over things that can be picked (backlog: cursor affordance): left out, because whether UI
  Toolkit keeps a cursor set from code cannot be seen in a batch picture.
