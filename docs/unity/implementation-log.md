# WareFlow (Unity) implementation log

Stages 1 and 2 of the 2026-11-06 master brief, on branch `claude/project-thread-5sd3tn` in `.worktrees/brief-2.1`
(from main `9c16f93`). Sections 1 to 6 are stage 1; section 7 is stage 2. Andrew approved pushing the branch on
2026-11-06; it was pushed on 2026-11-07 with these docs, with no pull request, tag or release. Evidence labels: **VERIFIED** (run and observed), **CODE REVIEWED** (read, and
compiled where stated), **UNTESTED**, **BLOCKED**. Defect IDs are the [audit](project-audit.md)'s; package IDs are the
[backlog](improvement-backlog.md)'s.

## 1. How the work was done

1. Phase 0 audit (eight area readers and a critic) and a baseline: tests, player build, screenshots.
2. Seven packages built in parallel, each in its own git worktree from `9c16f93`, each told to change no simulation
   behaviour (F alone excepted, as a bug fix gated by every parity fixture), to keep every TypeScript parity fixture
   passing, and not to run Unity (one Library cannot be shared). Each compiled the Game code against Unity's assemblies
   with a scratch project (Game, Game/Editor and the Sim, 0 warnings) and ran its own tests; A1, A2, E and F also ran
   the whole suite on their branch.
3. The seven branches merged with `--no-ff` (one conflict, section 3), then the whole suite, the acceptance check, the
   peaks suite, a player build, a smoke run and HudShot pictures on the merged code.
4. An independent review: five reviewers, one per area, and for each a skeptic who tried to refute every finding.
   Confirmed findings were fixed, and the fix commits were checked again by a separate reviewer.

## 2. The packages

### A1. The guided first shift and the door choices match the parcel hub (BUG-06, BUG-07)

- `GameCommands.DockRefusal(s, truck, dock)` (new, `Sim/Commands/TruckCommands.cs`): the refusal checks `AssignDock`
  made, moved out unchanged so the HUD can ask before it offers. `AssignDock` calls it. VERIFIED: a theory compares it
  with `AssignDock` for every truck and door at six openings (classic, hub, classic unit, both guided shifts, a classic
  site with an offline door and one being fitted).
- `Sim/UiModel/TutorialContext.cs` (new): what the tutorial card reads off the game, including the door the delivery
  unloads at (`InboundDoor`: its assigned door, or else the best door `DockRefusal` accepts). The hub has its own
  welcome, dock, unload, staff and (after the review) stock texts; the classic building's texts are pinned word for
  word against literals captured before the change. VERIFIED (`FirstShiftDoorTests`, 10 cases, and the classic pins).
- HUD: the tutorial card, the truck panel note and the yard pin name the same door; the truck panel's dock grid greys
  a refused door with its reason and takes no click; the orders menu and (after the review) the dock panel's actions
  list only the trucks a door takes. HudShot gained an `assign:<truck>:<door>` step. VERIFIED in pictures (section 5).

### A2. The first order's payday and the order panel's lines (brief 1.3, 1.4)

- `Sim/UiModel/OrderViews.cs` (new): an order's lines (needed, allocated, staged, loaded, short; received for a
  delivery) counted the way the shipment system counts them, and what holds the order up: stock (which delivery
  brings it and when, or a $450 reorder where the command would take one), the truck at its door, or a door. And the
  guided shift's express order once it has left: on its way (arriving about hh:mm), then paid (+$, on time or how
  late, penalties, XP). VERIFIED (`OrderViewTests`, 9 cases, including reading every view leaves the state's
  fingerprint unchanged).
- HUD: each product row of the order panel gets "N allocated · N staged · N loaded" (and "· N short" in amber and
  words); the old "could not be allocated" note became the hold with a link and, when it applies, a Reorder button. A
  first-order card sits under the tutorial card, once per career. VERIFIED in pictures; the Reorder button was not
  clicked in a running game (UNTESTED there; the command is tested).
- Not done: the payday shows no reputation change, because reputation is not recorded per shipment.

### B. Save safety (BUG-02, 03, 08, 09, 12, 19, 20)

- `Game/SafeFile.cs` (new): write to `path.tmp`, flush to disk, then `File.Replace` (keeping `slotN.json.bak` for
  slots) or `File.Move`. Used by saves, import, settings, profile and window state. After the review, a replace that
  fails part way (the old file moved aside, the new one not in place) puts the new text in place or the old text back.
  VERIFIED (`SafeFileTests`, 13 cases: rotation, no BOM, folder made, a directory in the way, a read-only file, a held
  file, a folder that denies new files, and the part-way states).
- A failed save resets the 30 s autosave timer (no per-frame retry), sets `GameRunner.SaveError`, and shows a
  persistent "Saving failed" card with Try again (and a line on the title screen); quitting with a failed save logs an
  error naming the file that keeps the last good save. CODE REVIEWED and compiled; the card has not been seen on screen
  (UNTESTED; backlog SAVE-NOTICE-SHOT).
- Without the title screen, an existing slot 1 that was not loaded is never autosaved over (the game runs unsaved and
  says so). CODE REVIEWED.
- `savedAt` and the profile's `createdAt` are read as text, as written; Continue takes the latest career by time
  (`Game/SlotOrder.cs`). VERIFIED by tests for the ordering and the profile.
- The smoke check always quits: exit 0 with the picture written and no error logged, 1 otherwise. VERIFIED on the
  built player (section 5).
- Settings listeners are kept and removed in `OnDestroy`. CODE REVIEWED; two editor play sessions in a row not tried.

### C. The controls the game describes (BUG-05, 10, 18)

- The controls help (H) lists what the code reads: left click selects, right click gives orders, left drag pans,
  middle drag turns, wheel zooms to the pointer, double click focuses, edge pan; the touch gestures; right-click
  orders by selection; every keyboard key with the player's bindings, the layout's names for positional keys, the
  debug key only with developer tools on and F11 only where there is a window to manage. The README says the same.
  VERIFIED in the picture of the help; CODE REVIEWED against the input code by the review.
- Settings → Controls takes a new key over a running game, and Esc gives up without closing Settings. CODE REVIEWED
  (not tried by hand).
- 8 is reserved for the speed keys; Shift+N reads the Shift keys, so Caps Lock no longer reverses N; every key hint
  in the HUD names the key as bound; after the review the help offers "Shift+key back" only for a letter. CODE REVIEWED.

### D. World memory (BUG-04, 14, 15, 23 part, 24)

- `Game/OwnedMesh.cs` (new): a mesh built for one world object is destroyed with it; 51 call sites switched, shared
  and cached meshes untouched (every one traced by the review). A debug-panel row counts world meshes and all meshes.
  VERIFIED that the counter shows ("96 world · 252 in all" at 09:53 in a guided shift); the count across repeated
  rebuilds has not been measured (UNTESTED).
- A rebuild keeps the cutaway (walls, roof and office) as it stands. CODE REVIEWED.
- Rain and snow reuse buffers made once; the world sync compares its keys in place and caches pallet colours, with
  the same rebuild decisions as before (each input of the old keys checked by the review). CODE REVIEWED; no profiler
  run (UNTESTED).

### E. HUD truth (BUG-11, 16, 17, 21, 22, 23 part)

- Status line: broken and in-service forklifts count as down, not busy (`Sim/UiModel/StatusLine.cs`). VERIFIED
  (`StatusLineTests`).
- Floats inside the building show only with the roof lifted. CODE REVIEWED.
- The day report reads the upgrade notes the Upgrades tab writes ("Since your upgrade"). VERIFIED for the store and
  report path (`DecisionNotesTests`); not seen in play.
- Buying an upgrade or staffing the office clears the welfare cache, so the Staff tab updates while paused. VERIFIED
  (`StaffWelfareViewTests`, which fail without the fix). No fixture or peaks scenario buys the breakroom or staffs the
  office, and the peaks run reproduced the baseline exactly.
- Sound credits name the five newer sounds; the collapsed operations panel is not rebuilt; the unused legacy decision
  card and its per-frame work are gone. CODE REVIEWED.

### F. The breakdown orphan, scenario tests, the acceptance check (BUG-01, BUG-13)

- A breakdown during the player's pick-up order (pallet not yet lifted) now cancels that order; the pallet is freed,
  the truck is unloaded and leaves, and the forklift goes back to automatic work after repair; the breakdown card says
  so. VERIFIED (`BreakdownRecoveryTests`: failed before the fix, pass after).
- Not fixed: the re-slot half. Either fix makes the `classic-demand` storage fixture count 6 re-slots where the
  TypeScript game recorded 5, so it waits on D-PARITY (backlog RESLOT-1); its test is written and skipped with the reason.
- `BriefScenarioTests` (7): one job per forklift over five minutes with four forklifts; a short order filled by a
  later delivery; full storage; save and load mid-delivery books money once; delivering twice pays once; a 30-minute
  autopilot run with invariants every second. VERIFIED (they cannot pass vacuously: each asserts its premise).
- The acceptance tool's check H/I can fail again. VERIFIED by fault injection (the old check passed a fault, the new
  one fails it).

## 3. Merging and integration

| Step | Result |
| --- | --- |
| Merge order F, A1, A2, B, C, D, E | one conflict: `Game/HudTutorial.cs` (A1 moved the card onto `TutorialContext`, C made its key hints follow the bindings); resolved by hand to keep both |
| Game compile check after merging | 2 errors: A2's first-order card used the HUD's `careerSession`, which E removed. Fixed in `b34c9ae` (the card keys on the career on screen); then 0 warnings, 0 errors |
| After-pictures | the in-transit card said "due at 09:27" beside the order panel's "Due at customer 09:57" (the deadline). Fixed in `385af30` ("arriving about") |

## 4. Independent review

Five reviewers (first shift and orders; saves; controls and HUD; world memory; the simulation fix and the merges) and
five skeptics. World memory and the simulation fix and merges: no defects. Confirmed and fixed:

| Finding | Package | Fix |
| --- | --- | --- |
| The dock panel's Actions still offered inbound deliveries at a hub's loading doors (A1 fixed the orders menu but not this copy) | A1 | `f9836fd` |
| A short order's hint promised the delivery to this order; short orders take stock oldest first | A2 | `dc7057a` |
| Reorder was offered past the credit line, where the command refuses it | A2 | `dc7057a` (+ test) |
| A settings/profile/window file could be lost if Windows' replace failed part way with no backup name (PLAUSIBLE) | B | `b8c66d2` (+ tests) |
| The help said "Shift+5 back" when next-issue is bound to a digit, which cannot work | C | `647312f` |
| (not a review finding) the hub's stock step spoke of racks and a storage strategy | A1 | `86f133d` (+ test) |

A second reviewer then checked those fix commits and found two more, both fixed:

| Finding | Fix |
| --- | --- |
| The new hint "the oldest order first" is untrue at a hub: sorted cages go to the short order that must leave soonest (`InventorySystem.CrossDock`) | `dda710f`: "Short orders share its pallets as they come in, so this one may wait for a later delivery." |
| With next-issue bound to a symbol typed with Shift (such as %), every press went back while the help said next | `3a3b481`: Shift goes back only on a letter with a capital, in the handler and the help |

Refuted: the help leaving out the orders menu's own arrow keys (the original's behaviour, and not a global key).
Confirmed but older than stage 1, put in the backlog: positional keys on non-US layouts (KEYS-LAYOUT), the Stock
page's Reorder chip past the credit line (REORDER-CHIP).

## 5. Validation

| Check | Result | Status |
| --- | --- | --- |
| Game code compiles against Unity 6000.6.8f1's assemblies (scratch project: Game, Game/Editor, Sim) | 0 warnings, 0 errors, after the merges and after the review fixes | VERIFIED |
| Full test suite after merging (`dotnet test`, .NET 9) | **783 passed, 14 skipped, 0 failed of 797**, 25 min (baseline 738/13/0 of 751; +46 new tests; the new skip is the re-slot test) | VERIFIED |
| Full test suite after the review fixes | **786 passed, 14 skipped, 0 failed of 800**, 24 min (+3 tests from the fixes) | VERIFIED |
| Final run on the last code commit `84284b4` | suite **786 passed, 14 skipped, 0 failed of 800** (24 min); acceptance 19/19; peaks identical to the baseline; player build succeeds (0 errors, 0 warnings); smoke exit 0 | VERIFIED |
| Tests touched by the review fixes (`OrderViewTests`, `SafeFileTests`, `FirstShiftDoorTests`, `TutorialTests`) | 50 passed, 0 failed | VERIFIED |
| Parity classes (SimTests, ViewTests, SaveTests, HarnessTests, InvariantsTests, StorageViewsTests) | pass (inside the full suite) | VERIFIED |
| `wareflow-sim acceptance` on the merged code | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; the output equals the baseline member for member (only `made` differs) | VERIFIED |
| Windows player build (`BuildTools.Windows`, batch) | Build Finished, Result: Success, 0 errors, 0 warnings, after the merges and again after the fixes | VERIFIED |
| Player smoke (`-wareflowSmoke -wareflowShot`, own save folder) | exit 0, picture written, 0 errors logged (twice); with a picture path in a missing folder: exit 1 and the reason logged | VERIFIED |
| HudShot pictures, guided shift at the hub | dock step names Inbound door 1; truck panel greys Dock 1 and Dock 2 with "Dock N loads orders: deliveries come in at the inbound doors in the north wall." and recommends Inbound door 1; Dock 2's panel offers only TRK-2489; the unload step tells of the conveyor, chutes and holding rows; the stock step speaks of holding rows; the order panel shows "2 allocated · 2 staged · 0 loaded" and "TRK-2489 is waiting in staging for you to give it a door."; the first-order card on its way and paid ("+$436 for SHP-78450, on time … +48 XP."); the controls help; the mesh counter | VERIFIED |
| Unity log during the runs | only the known `UnityEditor.Search` indexer exception at start-up | VERIFIED |

Not run, and why:

- A person playing the first 15 minutes (backlog PLAYTEST); rebinding over a game, the save-failure card, the
  "Since your upgrade" line, floats under the roof and the breakdown card in play: UNTESTED (no interactive session in
  this pass; HudShot has no step that makes a save fail or a breakdown land on a manual order).
- Two editor play sessions in a row (domain reload off): UNTESTED.
- Frame time, GC allocations and mesh counts across rebuilds: UNTESTED (no benchmark yet, backlog PERF-BENCH); the
  Intel GPU was not used.
- Installed game (`C:\Games\WareFlow`, `D:\Games\WareFlow`) and the player's own saves: not touched; every run used its
  own save folder.

## 6. Rollback

Each package is one merge commit on the first-parent line (`git revert -m 1 <merge>` takes one out): F `888b8f8`,
A1 `1e08dce`, A2 `2ddaaf9`, B `3224d7b`, C `1837d79`, D `be3f1f1`, E `05bcb9c`. The follow-up fixes are single
commits (`b34c9ae`, `385af30`, `f9836fd`, `86f133d`, `dc7057a`, `b8c66d2`, `647312f`, `dda710f`, `3a3b481`,
`84284b4`); reverting A2 needs `b34c9ae`, `385af30`, `dc7057a` and `dda710f` reverted first, A1 needs `f9836fd` and
`86f133d` first, B needs `b8c66d2` and `84284b4` first, and C needs `647312f` and `3a3b481` first. No save format, no recorded fixture and no peaks baseline changed. Settings, profile and
window files may now leave a `*.old` beside them for a moment during a write (removed after a good write). The one
simulation change (F) is reverted with its merge, which also drops its tests.

## 7. Stage 2 (2026-11-06)

Andrew's decisions ("Fix all bugs and carry out recommended works, then push"): D-PARITY (b), D-ART (a), the
pallet-level loop kept (backlog section 1). Stage 2 took the remaining bugs and the recommended next work: RESLOT-1,
HUB-STOCK, REORDER-CHIP, KEYS-LAYOUT, the fitting-door guard, LIC-1, INST-1, CI-1, SAVE-2, SAVE-3, PERF-BENCH (with a
leak check), SAVE-NOTICE-SHOT and A11Y-1. This is every known defect and the next work package the stage 1 handoff
named. Not in this pass (backlog section 4): PLAYTEST, LIC-2 and KEYS-TRY (need a person); BENCH-PC (needs someone at
the PC), and HUD-COST and REND-1, which wait on its numbers; TEST-PLAY, WAIT-1, INV-WATCH, SOAK-GATE, A11Y-WORLD and
ART-1 (the next production and polish work); ORDERS-1, FIN-1, UPG-1, WORK-1, TUT-PICK, HUB-BAL and RESCUE (feature and
balance work for a later stage).

### 7.1 How it was done

1. Seven packages (G to M) built in parallel, each in a fresh worktree reset to the stage 1 tip `4f9cb76`, none
   running Unity. Each compiled the Game code against Unity's assemblies (0 warnings, 0 errors) and ran its own tests;
   G, I, K, L and M also ran the whole suite on their branch (789 to 798 passed, 0 failed).
2. Merged with `--no-ff` in the order G, L, H, J, K, I, M: one conflict (`unity/README.md`, K's Benchmark section
   beside L's HudShot recipes, both kept).
3. Then, on the merged code: the whole suite, acceptance, peaks, a player build, a smoke run, the installer, the leak
   check and the bench on the player, and HudShot pictures of the states stage 1 could not show (the save failure,
   rebinding, a breakdown on a pick-up order, "Since your upgrade"; floats under the roof are still not pictured).
   Running the merged code (the suite, the player and the pictures) found five faults, fixed in their own commits
   (section 7.3).
4. An independent review (five reviewers, each followed by a skeptic) found eight defects, all fixed. A second check
   (two skeptics per fix: does it fix the finding, does it break anything) found every fix holds and raised smaller
   points, fixed in the same way (section 7.4).

### 7.2 The packages

- **G, re-slot (BUG-01 rest, RESLOT-1).** A move whose `to` is the slot it booked (a re-slot, a repack-bench move)
  keeps that slot when a breakdown or a hand-back (the player's drive or pick-up order, a lane shut, a charge) puts it
  back in the list: `ForkliftSystem.KeepsDestination`, used by `CancelTaskBack` and `EventSystem.BreakDown`. The
  re-slot follow-up and `CancelTask` already handle that state. VERIFIED (`BreakdownRecoveryTests`: 5 cases fail
  without the fix). The `classic-demand` storage case now reads a C# recording (`Fixtures/storage-cs.json.gz`): its
  first difference is at tick 30000 (one more re-slot, 5 to 6), after a re-slot is handed back at tick 21350. Every
  other storage case stays on the TypeScript fixture, and peaks reproduced its baseline exactly.
- **H, the HUD's truth.** `Sim/UiModel/StockViews.cs` gives the Stock page its words: at a hub the holding rows and
  cages, what the strategy steers there (the forklifts' put-backs and idle tidying; the sorters push to the nearest
  free place whatever is chosen), rows H1, H2 and so on. The Reorder chip is off, with the reason, where `ReorderSku`
  would refuse (cold room, no client, a delivery booked, the credit line). Keys that go by position do only that on any
  layout, and `[` `]` go by the character typed; a binding that clashes on the layout is refused. A door being fitted
  with a conveyor offers the truck of the order staged there. The Stock words, the chip's check and the door rule
  are VERIFIED by `StockViewsTests` and `FittingDoorTests`, and the hub page was seen in pictures. The keys are CODE
  REVIEWED (compiled; `[` `]` and a layout clash not tried on any layout; other layouts need a system setting
  changed), and the off Reorder chip's look is CODE REVIEWED (not pictured).
- **I, licences, installer, CI (BUG-25, BUG-26, LIC-1, INST-1, CI-1).** BuildTools copies `OFL.txt`,
  `THIRD-PARTY-NOTICES.txt` and `SOUND-CREDITS.md` beside the exe and fails the build without them; the notices are
  taken from each package's own licence files, and `ShippedNoticesTests` checks them against `packages-lock.json`.
  The installer packs a fixed list, warns about anything else and deletes nothing. `.github/workflows/unity-sim.yml`
  runs the tests (all but eight slow comparison classes) and acceptance on pushes and PRs touching `unity/`, and the
  whole suite and peaks at night when main has changed for the C# side, or on request. Eleven rows were added to
  `docs/steam/asset-license-inventory.csv`; those a person must judge say REQUIRES HUMAN CHECK (backlog LIC-2).
  VERIFIED: the player build has the three files; the installer built from it packs 11 entries, leaves out the
  don't-ship folder and leaves the player folder as it was. The workflow has not run on GitHub yet (UNTESTED).
- **J, saves (SAVE-2, SAVE-3).** `Game/SlotStore.cs` holds the slot files with no Unity in it (`SlotStoreTests`). An
  unreadable slot whose `.bak` loads offers Restore the backup, which keeps the unreadable file as
  `slotN.json.unreadable` (never deleted); a save from a newer version says so; Export works for any slot; Import gives
  the original game's two messages. VERIFIED by tests and in a picture of the title screen with a cut-down slot 1 and
  a version-12 slot 2; the Restore click was not made in a running game.
- **K, bench and leak check (PERF-BENCH).** `-wareflowBench` times the four Graphics presets on a seeded game at 15:00
  on day 1 with a fixed camera path; `-wareflowLeakCheck` rebuilds the world 45 times and holds each mesh count to the
  first rebuild of its kind; `Game/CheckReport.cs` (no Unity) has the arithmetic, tested by `CheckReportTests`. Results
  are in the [test plan](test-and-performance-plan.md), section 4.
- **L, HudShot steps (SAVE-NOTICE-SHOT).** `savefail:on|off`, `rebind:<id>[:<key>]`, `pickup:<forklift>:<pallet>`,
  `breakdown:<forklift>` (a new debug command, `BreakDownForklift`, through the breakdown event's own code; the random
  path's draws unchanged), `buy:<upgrade>` and `report:next`, with README recipes.
- **M, accessibility (A11Y-1).** Settings → Accessibility: high contrast (from the next start; the Theme tokens are
  properties with a stronger set, and a focus ring), camera speed, pause while reading (help or Settings open), an
  interface size up to 150 % (stepping down where the window cannot keep 1280 × 720 of HUD), and levels for world
  sounds, alerts and ambience; reduced motion now also holds the selection, the pins, the counting figures and the
  notice timers still. `Game/Accessibility.cs` (no Unity) and `AccessibilityTests`. The defaults are unchanged (CODE REVIEWED: the
  standard values were read, not compared picture for picture).

### 7.3 Faults found by running the merged code

| Fault | Fix |
| --- | --- |
| The suite could throw from the conveyor-line cache when two hub games built a line at once (seen once by H) | `a4fcc0d`: the cache is locked like the layout cache |
| The leak check stopped: "Riverside could not be opened: Opens at network level 2" (the level-up lands when the progression next looks, every 30 ticks) | `8a168fe`: waits 30 ticks; each count also names the meshes that grew |
| The leak check failed on new games: 5 to 9 more meshes a game, people's torsos (and an arm), cached across games on purpose by vest, skin, hair and the desk flag (bounded) | `0b703b4`: the five new games start from one seed, so the first warms the cache |
| Classic Stock page: "1 pallets reserved for orders" (as in 1.x) | `1ba1ffe` |
| Bench on the RTX: GPU times such as -768102267 ms on some frames (a missed reading) | `aef8264`: negative or over-10 s readings left out and counted |

### 7.4 Independent review

| Finding | Sev | Fix |
| --- | --- | --- |
| The nightly's "anything new?" check missed a branch merged more than 25 h after its last commit (the commits API hides such a merge), so the whole suite and peaks were skipped | medium | `3fee147`, then `2121023`: compare with the last nightly that passed (the two trees), not a time window |
| A good save another program held open was cached as unreadable, and Restore the backup then moved it aside for the older backup | low | `f76f3b9`, then `1fa7683`: Restore reads the slot afresh; only a sharing or lock violation counts as "held open, try again", any other read failure as damage |
| At a hub the Nearest line promised nearest put-backs, but cages the sort benches scanned go back by demand under Nearest too | low | `274abb3`, then `b8af2b0` (below) |
| The bench's saves-folder guard passed `-wareflowSaveDir` with no folder, so it would set Graphics to Low in the player's own settings | low | `f453a9e`: the same rule as `SaveDir` (VERIFIED: the player refuses, exit 1, and no saves folder was made) |
| The interface size modelled uGUI's match in powers of two; UI Toolkit mixes in a straight line, so non-16:9 windows got less room than promised | low | `225d3e5` (+ test pins) |
| High contrast lowered the B class badge to 3.8 : 1; six colour copies kept the last editor session's set | low | `480af9d` |
| The breakdown event's `caught` flag was shared by every game in the process (tests run games on parallel threads) | low | `8192bbb`: one per thread |

Refuted: the leak check still starting new games from new seeds (fixed already in `0b703b4`). Raised by the second
check and fixed in `b8af2b0`: a picked-up cage left on the forks was stored without counting its scan (as 1.x does),
so under Nearest it went to the nearest place; it now counts it like every other put-back (SIM, D-PARITY b,
`PickUpStoreTests`). The classic building's Nearest line says the same once a sorting area is built. The staging-lane
test resolves the real put-away again and checks it lands where By demand would, not where Nearest puts stock never
scanned. A stale comment on the conveyor cache.

### 7.5 Validation

| Check | Result | Status |
| --- | --- | --- |
| Game code compiles against Unity 6000.6.8f1's assemblies | the scratch project (Game, Game/Editor, Sim): 0 warnings, 0 errors after the merges and after the fix rounds; and every player build | VERIFIED |
| Full suite after merging (`a4fcc0d`) | **846 passed, 14 skipped, 0 failed of 860** (25 min; stage 1 ended at 786/14/0 of 800) | VERIFIED |
| Final run on `2121023` | suite **850 passed, 14 skipped, 0 failed of 864** (24 min of test time; 58 min on the clock, the PC being busy) | VERIFIED |
| `wareflow-sim acceptance` | 19/19 after merging; 19/19 on the final code | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass and 426 of 426 leaves equal the baseline after merging; gates pass and 426 of 426 leaves equal the baseline on the final code | VERIFIED |
| Mutation checks | `PickUpStoreTests` and the classic put-back test both fail with the scan taken out of both put-backs at once (one run, on the working tree that became `b8af2b0`); in the packages' own runs, the re-slot tests fail without G's fix (5 cases) and `ShippedNoticesTests` catch a wrong package version and a missing notice. That the held-file save test fails on the code before `f76f3b9` is CODE REVIEWED only | VERIFIED |
| Windows player build (`BuildTools.Windows`, batch) | Succeeded, 0 errors, 0 warnings, 103 MB, with `OFL.txt`, `THIRD-PARTY-NOTICES.txt` and `SOUND-CREDITS.md` beside the exe (five builds, the last on the final commit `2121023`) | VERIFIED |
| Player smoke (own save folder) | exit 0, picture written, 0 errors logged (1280 × 720 and 1920 × 1080), the last on the final build | VERIFIED |
| Installer from that player (`build-installer.ps1`, output to a scratch folder) | 11 entries, the don't-ship folder left out, 27.2 MB, the player folder unchanged (210 entries before and after); not installed | VERIFIED |
| Leak check on the player | 45 rebuilds, every mesh count back exactly, exit 0 (test plan section 4) | VERIFIED |
| Bench on the player, RTX and Intel (`-force-device-index 1`) | four presets each, exit 0; numbers in the test plan, PROVISIONAL (nobody at the PC, windowed) | VERIFIED (that it runs); numbers provisional |
| The bench with `-wareflowSaveDir` and no folder | refused, exit 1; no saves folder made in the player's own place | VERIFIED |
| HudShot pictures | the Saving failed card with the system's reason and Try again, then gone after a good save; Settings over the game scrolled to Controls, a row waiting, Focus moved to K, W refused with its note, the help naming K; a pick-up order then the breakdown card ("Its order for PAL-1034 is cancelled …") with FL-01's panel; the Day 3 report with "Since your upgrade"; the hub Stock page (holding rows, H1 to H3, the Nearest line) and the classic one; high contrast (focus ring on the search box, darker B badges); the 1280 × 720 layout (whole top bar on screen); Settings' new Sound rows (the Accessibility group, lower down the card, was not pictured); the title screen with an unreadable slot offering Restore the backup and a newer-version slot | VERIFIED |
| Unity logs during the runs | no exception but the known `UnityEditor.Search` indexer one at start-up; two player logs say once "D3D12PipelineLibrary must be recreated due to invalid disk cache" (Unity rebuilding its shader cache); one HudShot run and one build lost to the Package Manager not starting in 30 s (the PC was busy), both passing when run again | VERIFIED |

Not run, and why:

- A person playing (PLAYTEST), and with it the things only a person can try: the Restore the backup click, camera
  speed, the sound levels by ear, pause while reading, rebinding by hand, non-US keyboard layouts (KEYS-TRY).
- The bench with someone at the PC and full screen (BENCH-PC); a development build to fill the GC column.
- The workflow on GitHub (it runs after the push; CI-RUN).
- Installing the installer: not done (it writes to the system); built only.
- Two editor play sessions in a row (domain reload off): UNTESTED, as in stage 1.
- The installed games (`C:\Games\WareFlow`, `D:\Games\WareFlow`) and the player's own saves were not touched; every
  run used its own folder.

### 7.6 Rollback

Each package is one merge on the first-parent line (`git revert -m 1 <merge>`): G `05cdb41`, L `b9877d1`,
H `e034277`, J `78bab5c`, K `fc5e71a`, I `22f6381`, M `865c323`. The follow-ups are single commits: `a4fcc0d`,
`8a168fe`, `0b703b4`, `1ba1ffe`, `aef8264`, `8192bbb`, `274abb3`, `f76f3b9`, `3fee147`, `f453a9e`, `225d3e5`,
`480af9d`, `b8af2b0`, `1fa7683`, `2121023`. Revert the follow-ups that touch a package before its merge: K needs
`8a168fe`, `0b703b4` and `aef8264` first (its README section sits beside L's: revert K before L, or keep
K's section by hand); H needs `1ba1ffe`, `274abb3` and `b8af2b0`; J needs `f76f3b9`, `1fa7683` and `f453a9e`; I needs
`3fee147` and `2121023`; M needs `225d3e5` and `480af9d`; L needs `8192bbb` if its `EventSystem` hunk conflicts.
Simulation changes: G (re-slots and bench moves keep their slot) with its C# storage fixture, and `b8af2b0` (a held
pallet stored by its scan); the save format, the TypeScript fixtures and the peaks baseline are unchanged. New
settings keys (`highContrast`, `cameraSpeed`, `pauseWhileReading`, `worldVolume`, `alertVolume`, `ambienceVolume`,
`uiScale` `larger`/`largest`) are ignored by older builds, which fall back to Standard size.

## 8. Play-through pass (2026-11-07)

Andrew: install 2.1.0 from the release, play it, note fixes and improvements and carry them out, and make the graphics
as good as they can be. The findings, the before/after pictures and the bench are in
[briefs/play-2.1.0/README.md](../../briefs/play-2.1.0/README.md); this section keeps the evidence.

### 8.1 How it was done

1. 2.1.0 installed from the release (checksums matched `latest.yml`) over 1.16.2 at `D:\Games\WareFlow`, after the
   1.16.2 careers were backed up and exported. Control of the game window was declined, so the game was played through
   HudShot (a guided career step by step, including right-click orders through the new `menu:`/`menurun:` steps), the
   headless career player (saves imported for late-game pictures) and the player bench on both GPUs.
2. Groundwork commit `4b71661`: the HudShot menu steps, gloss/glow/tone in GeoBuilder's vertex alpha, chamfered and
   lumpy shapes, a world-detail level.
3. Six packages from `4b71661`, each on its own branch, each reviewed by an independent reviewer and fixed:
   P1 `play22/render-tiers`, P2 `play22/lighting`, P3a `play22/art-vehicles`, P3b `play22/art-site`,
   P4 `play22/hud-fixes`, P5 `play22/guided-shift`.
4. P1 to P4 merged with `--no-ff` (`29d1925`, `7f86602`, `80e2962`, `294567a`, `66ebbbd`), their review fixes in
   `26d47ab` and `18aa0fe`; side-by-side pictures against 2.1.0 found pale day shadows and indoor night pools erased by
   the new screen blend, tuned back in `469ed31`; a second review of the merged code, fixed in `253c36d`; snow coverage
   `1d0f78f`; the URP prefilter values the build writes `0038713`.
5. P5 (the only simulation change, under D-PARITY b) had two further review rounds on its branch (`32d2e42` to
   `d619e29`): its orders' clocks wait while the shift keeps their trucks, also queued at a busy door; it ends by
   itself after a hand-over without cutting off a reader; the advice names only the trucks still waiting. Merged as
   `51040d5`. Only the C# recordings of the untouched guided career moved, each first at the hold's deadline change;
   every TypeScript fixture still matches up to the hand-over.
6. A final read-only review of the merged branch and a fact-check of the brief, each finding put to a skeptic. Its
   three points were fixed in `b6bd08f` to `2ee3987`: day 1's advice after a handed-over shift (a new optional
   `TutorialState.ownAssignWait`, the shift's own trucks' wait for a door), the Settings autopilot line built from the
   Sim's constants, and no camera move or forced cutaway when the autopilot moved the card on. A second review found two
   slips, fixed in `4c79019` (the line follows the toggle) and `79b6b21` (an unload the player's own click brought
   still moves the camera), and an older gap: a player who reads each card slowly never hands over and was still told to
   buy Operations software. Fixed in `e7ea5d2` to `c4a8078` (the shift's wait noted from its first check, the advice
   keyed on the shift's day); a third review found nothing. Each round moved only the classic-tutorial case and the two
   guided harness runs of the C# recordings, proved leaf by leaf.

### 8.2 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite on `c4a8078` (the tip) | **925 passed, 23 skipped, 0 failed of 948** (27 min); 905 of 928 on `51040d5`, 917 of 940 on `79b6b21` | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 426 of 426 values equal the baseline | VERIFIED |
| Prompt-player parity (P5) | state hash every 30 ticks for 129,600 ticks identical to `4b71661`, hub and classic, seeds 20481, 4, 5 (and 11, 1, 2, 77 in the last rounds), ignoring the tutorial's own bookkeeping | VERIFIED (scratch probe) |
| Day-1 advice (last review) | 344 guided games, hub and classic, four seeds, to day 2 14:00: the advice every half hour and in day 1's report matches an independent count of each order's wait for a door; 136 games hash-identical to the commit before apart from the tutorial's bookkeeping | VERIFIED (scratch probe) |
| Guided-shift sweep (P5) | 41 seeds × 2 buildings × 26 player patterns, 8 game hours: no shift order late from the hold, no detention after a hand-over, no view exceptions | VERIFIED (scratch probe) |
| Game code compiles against Unity 6000.6.8f1 | 0 warnings, 0 errors | VERIFIED |
| Windows player build | succeeded, 103 MB | VERIFIED |
| Bench on the player, RTX and Intel, 15:00 and 22:00 | 4 of 4 presets each, 0 errors; numbers in the brief | VERIFIED (that it runs); numbers provisional (nobody at the PC, windowed) |
| HudShot pictures | 10 graphics pairs and 8 HUD pictures in `briefs/play-2.1.0/after` | VERIFIED |

Not run: a person playing; the bench full screen with someone at the PC (BENCH-PC); the installer (built in stage 2,
not rebuilt here).

### 8.3 Rollback

Each package is one merge on the first-parent line: revert P5 with `git revert -m 1 51040d5` (it takes its fixtures and
tests with it), P4 `66ebbbd`, P3b `294567a`, P3a `80e2962`, P2 `7f86602`, P1 `29d1925`. Revert the follow-ups that touch a
package first (`0038713`, `1d0f78f`, `253c36d`, `469ed31`, `18aa0fe`, `26d47ab`, newest first). New saved fields
(`TutorialState.stepAt`, `handoverAt`, `ownAssignWait`) are optional and ignored by older builds; the save format is
otherwise unchanged. The review-round fixes after the merge (`b6bd08f` to `c4a8078`) are plain commits on top: revert
them newest first, before P5.

## 9. After 2.2.0, phase 1: Clear and safe (2026-11-09)

The first phase of the [post-2.2.0 build plan](../../briefs/next-2.3/plan.md), on branch `claude/project-thread-bn7eyw`
in `.worktrees\next-2.3` (off main `80ca2c3`), built on Andrew's PC. Report and pictures:
[briefs/next-2.3/README.md](../../briefs/next-2.3/README.md). Nothing pushed.

### 9.1 How the work was done

1. Before pictures with HudShot on 2.2.0's code (a `scroll:Heading` step added first, `81f0c6d`).
2. Eight read-only researchers, one per item, each returning a plan checked against the code (dispatcher, ledger,
   tutorial timers, keybinds); the items were then built one after another in the one worktree, each in its own commit
   (the three guided-shift items share one), with the Unity project compiled after each.
3. An independent review: one reviewer per item and a skeptic per finding (11 confirmed, 1 refuted), the fixes, then a
   second review of the fixes (6 confirmed), fixed in `b60b317` with tests.
4. The whole suite, acceptance and peaks on the tip, a player build with `-wareflowSmoke`, after pictures.

### 9.2 What changed (by item)

| Item | Where | Status |
| --- | --- | --- |
| WAIT-1 wait text | `Sim/UiModel/Waiting.cs` (NotTaken, NextRound, BusyRelays), `Game/WorldMarkers.cs` (cause read once a tick); `DockWaitTests` | VERIFIED (tests; ViewTests' recordings unchanged) |
| FIN-1 finances | `Sim/UiModel/FinanceViews.cs` (Today, PenaltiesAtRisk, MoneyTally), `Game/HudPages3.cs`, `Game/HudOverlays.cs`; `FinanceViewsTests` | VERIFIED (tests, picture) |
| Confirm | `Sim/UiModel/ConfirmGate.cs`, `DepartOrders.cs`, `Game/HudSelectionTrucks.cs`, `HudContextMenu.cs`, `StyleRp.cs`, `HudKeys.cs`; `DepartConfirmTests` | VERIFIED (tests, pictures); not tried by hand |
| Day report again | `Sim/UiModel/DayReport.cs` (LastReportLink; YourChoices for an older day), `Game/HudOverlays.cs`, `HudPages.cs`, `HudPages3.cs`, `HudTitle.cs`; `DayReportLinkTests` | VERIFIED (tests, pictures) |
| Guided shift wording | `Sim/UiModel/TutorialCopy.cs`, `TutorialContext.cs`, `Game/HudTutorial.cs`, `HudOverlays.cs` (help paragraph); `FirstShiftDoorTests` | VERIFIED (tests, pictures) |
| Guided shift edges | `Sim/UiModel/TutorialContext.cs` (ShiftHoldsTheYard, AutopilotHeldByTheShift, WatchTheDelivery), `DelayViews.cs`, `Game/HudTutorial.cs`, `HudPanel.cs`, `HudContextMenu.cs`, `HudTopBar.cs`; `FirstShiftDoorTests` | VERIFIED (tests) |
| Pause while reading | `Game/Accessibility.cs` (ReadingPages, Step), `Game/HudAccess.cs`, `TutorialCopy.ReadingStep`, `TutorialContext.ReadingCard`; `AccessibilityTests`, `FirstShiftDoorTests` | VERIFIED (tests); not tried by hand |
| Tab keys | `Game/HudControls.cs` (SHORTCUTS, Fires, CapIfFires, FreeLetters), `HudKeys.cs`, `HudPanel.cs`, `HudOverlays.cs` | CODE REVIEWED and compiled; pictures; not tried by hand |

### 9.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite on the tip (`b60b317`) | **974 passed, 23 skipped, 0 failed of 997** (27 min); 2.2.0 had 925 | VERIFIED |
| Full suite before the review fixes (`9860952`) | 965 passed, 23 skipped, 0 failed of 988 (30 min) | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 426 of 426 values equal the baseline | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 warnings, 0 errors | VERIFIED |
| Windows player build and `-wareflowSmoke` | 103 MB; picture written, 0 errors logged | VERIFIED |
| HudShot pictures | 8 in `briefs/next-2.3/pictures` | VERIFIED |

Not run: a person playing; a bench (no rendering change).

### 9.4 Rollback

Every commit is a plain commit on the branch; revert newest first (`b60b317` the review fixes, then `9860952`,
`8e5687b`, `b6be146`, `c0ee8c1`, `bd3354c`, `81f0c6d`, `1d1dbe4`). No save field, setting default or simulation
behaviour changed, so nothing else needs undoing.

## 10. After 2.2.0, phase 3: Steam-ready build (2026-11-09)

The plan's third phase, on branch `claude/project-thread-bn7eyw` in `.worktrees\next-2.3`, built on Andrew's PC.
Report and pictures: [briefs/next-2.3/phase-3-steam-ready.md](../../briefs/next-2.3/phase-3-steam-ready.md). No
Steamworks code; nothing uploaded, published or pushed.

### 10.1 How the work was done

1. Read-only research per item against the code (Player Settings and the data folder, the 1.x Steam scripts, Unity's
   logs, the two Invariants copies, Soak.cs), then the items built in one worktree and committed together (`ab6ab63`),
   with the Unity project compiled and both players built.
2. An independent review of the whole phase: one reviewer per item and a skeptic per finding; 8 confirmed, fixed in
   `1481f4a` (code, with a test) and `c0fc573` (docs). Checking the fixes on a real staged depot found the manifest's
   build time written in the invariant culture's date form, fixed in `e715a5d`.
3. The suite, acceptance and peaks on the tip; the Steam player rebuilt from `c0fc573`, smoked, save-checked, staged,
   and the SteamPipe scripts run as a preview and as an upload with made-up IDs, the upload gate tried with the wrong
   build stamps.

### 10.2 What changed (by item)

| Item | Where | Status |
| --- | --- | --- |
| Steam channel | `Game/BuildChannel.cs`, `Game/UpdateCheck.cs` (Offered), `Editor/BuildTools.cs` (Steam, WriteStamp), `Hud.cs`, `HudTitle.cs`; `SteamBuildTests` | VERIFIED (tests, both players, picture) |
| Data folder | `Game/DataFolder.cs`, `GameRunner.cs` (DataDir, SaveDir), `WindowState.cs`, `Installer/WareFlow.nsi` (comments); `SteamBuildTests` | VERIFIED (tests); the folder is 2.2.0's |
| Depot and SteamPipe | `unity/Steam/SteamDepot.psm1`, `steam-depot.ps1`, `steam-validate.ps1`, `steampipe-scripts.ps1`, `steam-selftest.ps1`; `steam/steamworks-templates`; `SteamDepotScriptTests` | VERIFIED (self-test 111/111, real depot, upload gate) |
| Problem report | `Game/ProblemReport.cs`, `ProblemReporter.cs`, `HudProblemReport.cs`, `WinFileDialog.cs` (SaveZip), `HudTitle.cs`, `HudProfile.cs`; `ProblemReportTests` | VERIFIED (tests, HudShot zip, pictures); not tried after a real crash |
| Hide HUD | `Game/HudHide.cs`, `HudKeys.cs`, `HudControls.cs` (hideHud, X), `HudTooltip.cs`, `HudLabels.cs`; `HudHideTests` | VERIFIED (tests, pictures); not tried by hand |
| Save check | `Game/SaveCheck.cs`, `SaveCompare.cs`, `GameRunner.cs` (ReloadSlot, PutOnScreen); `SaveCompareTests` | VERIFIED (5/5 in the Steam player) |
| Bookkeeping checks | `Sim/Simulation/Invariants.cs` (one copy; the tools' and tests' copies deleted), `Sim/UiModel/InvariantWatch.cs`, `Game/HudDebug.cs`; `InvariantWatchTests`, `InvariantsTests` | VERIFIED (tests, pictures) |
| Soak gate | `Tools/Commands/Soak.cs`, `Tools/Lib/SoakGate.cs`; `SoakGateTests` | VERIFIED (tests, runs, refusals) |
| Docs | `docs/steam/*` (README new), `unity/README.md`, `docs/unity/architecture-map.md`; `SteamDocsTests` | VERIFIED (tests) |

### 10.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite on the review fixes (`c0fc573`) | **1051 passed, 23 skipped, 0 failed of 1074** (28 min); phase 1 ended at 974 | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 426 of 426 values equal the baseline | VERIFIED |
| `unity/Steam/steam-selftest.ps1` | 111 of 111 cases | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 warnings, 0 errors | VERIFIED |
| Windows and Steam players, `-wareflowSmoke` | 103 MB each; picture written, 0 errors logged | VERIFIED |
| `-wareflowSaveCheck` in the Steam player | 5 of 5 points identical, 0 errors logged | VERIFIED |
| Steam depot from the final player | 191 files, 103.2 MB; 15 of 16 checks pass, the 16th (code signing) a warning | VERIFIED |
| Upload gate | passes the player built at `c0fc573`; refuses no stamp, a dirty build, an unknown commit, a commit off the branch, changed code | VERIFIED |
| Problem report zip | the Windows user name 0 times (4 before the fix) | VERIFIED |
| HudShot pictures | 4 in `briefs/next-2.3/pictures` (09 to 12) | VERIFIED |

Not run: a real upload (needs the App ID and Andrew), the game installed by Steam, a person playing.

### 10.4 Rollback

Revert newest first: the report, `e715a5d`, `c0fc573`, `1481f4a`, `ab6ab63`. No save field, setting default or
simulation behaviour changed. The data folder is the one 2.2.0 used, so reverting moves nothing.
## 11. After 2.3: further enhancements (2026-11-09)

Quality of life, HUD and controls after the 2.3 work, on branch `claude/project-thread-p5qxib` in `.worktrees\enhance-2`
(off main `1f3457f`), built on Andrew's PC as one of several parallel threads (the others own simulation rules, models
and rendering). Report and pictures: [briefs/enhance-2/README.md](../../briefs/enhance-2/README.md). Nothing pushed.

### 11.1 How the work was done

1. Every tab and the main panels pictured on 2.3 with HudShot (classic site and hub, 1920 × 1080 and 1280 × 720) and
   read as a player would; the backlog's open HUD items weighed against them.
2. Two measurements before changing anything for speed: the panel draw per page (HudShot `drawcost:N`, added for it) and
   the autosave (a scratch .NET 9 console over 3-day careers: making the text about 4.4 ms, the write with its flush
   about 5 ms, 110 KB). Only the Goals page's cadence changed; the autosave was left on the main thread.
3. The items built one at a time in the one worktree, each commit compiled against Unity's assemblies (a scratch
   `GameCheck.csproj`) and the new view models tested; HudShot pictures after each group. No multi-agent review (the
   coordinator asked for one session); the whole diff was read again before the final checks.

### 11.2 What changed (by item)

| Item | Where | Status |
| --- | --- | --- |
| Status line plurals | `Sim/UiModel/StatusLine.cs`; `StatusLineTests` | VERIFIED (tests, picture) |
| Hub-only door card, full buildings | `Game/HudPages2.cs` (UpgradeCard) | VERIFIED (pictures) |
| Orders list | `Sim/UiModel/OrderViews.cs` (Board, Group, ChipStatus), `Game/HudPages.cs` (Fleet, OrdersList), `Editor/HudShot.cs` (shipment:first); `OrderBoardTests` | VERIFIED (tests, pictures at both sizes and the hub) |
| Left to do | `Sim/UiModel/JobViews.cs`, `Game/HudSelectionFloor.cs` (ForkliftPanel); `JobLeftTests` | VERIFIED (tests, pictures) |
| Row marks its thing | `Game/HudPages.cs` (ListRow returns its row, PointsAt, RowPointedAt), `HudPanel.cs` | VERIFIED (picture through `rowpoint:N`); the pointer itself not tried by hand |
| Site views | `Game/HudTopBar.cs` (RememberSiteView, RestoreSiteView), `HudOverlays.cs` (ToastAction); HudShot `site:` steps | VERIFIED (pictures and the camera's place in the log, both ways) |
| F5 save | `Game/HudKeys.cs`, `HudSaveNotice.cs` (QuickSave), `HudOverlays.cs` (help row); HudShot `quicksave:now` | VERIFIED (picture); the key not pressed by hand |
| Escape menu | `Game/HudKeys.cs` (EscapeChain), `HudOverlays.cs` (help row) | CODE REVIEWED and compiled; not tried by hand |
| Clicks | `Game/GameRunner.cs` (ChooseSpeed, ChoosePause), `HudTopBar.cs`, `HudPanel.cs` (OpenTab) | CODE REVIEWED and compiled; not heard |
| Goals page cadence, draw cost | `Game/HudPanel.cs` (PanelEvery, DrawPanel), `HudShotHooks.cs` (drawcost, fleet, rowpoint, scroll by a heading's start) | VERIFIED (log numbers) |

### 11.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite on the tip (`7d67e79`) | **1127 passed, 25 skipped, 0 failed of 1152** (37 min); main `1f3457f` had 1114 | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; a fresh `--baseline-out` matches the baseline in all 427 numbers (only its free-text `made` note differs) | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 errors | VERIFIED |
| Windows player build, `-wareflowSmoke` | 167.5 MB; picture written, 0 errors logged | VERIFIED |
| `-wareflowSaveCheck` | 5 of 5 points identical, 0 errors logged | VERIFIED |
| HudShot pictures | 10 in `briefs/enhance-2/pictures` | VERIFIED |

Not run: a person playing (the clicks, F5, Escape's menu and the pointer on a row were not tried by hand); a bench (no
rendering change).

### 11.4 Rollback

Every commit is a plain commit on the branch; revert newest first (the docs, `f542493`, `ffd25c2`, `92dd207`,
`de1fe59`, `08c2049`, `e513054`, `5f53730`, `80e3316`, `9ecaa64`). No save field, setting default or simulation
behaviour changed, so nothing else needs undoing.

## 12. Gameplay pass 2 (2026-11-09)

On branch `claude/project-thread-4n4uey` in `.worktrees\gameplay-2`, off main 1f3457f, built on Andrew's PC in one
session. Report and pictures: [briefs/gameplay-2/README.md](../../briefs/gameplay-2/README.md). Nothing pushed.

### 12.1 How the work was done

1. Read the depth report's open items and the proposal's gameplay table against the code (EventSystem, Maintenance's
   own random stream, StaffSystem's roster and shift timeline, welfare, the dock and charger code, the HUD's decision
   cards and person panel), then built each feature in its own commit with its tests, the simulation first.
2. Every new draw is a hash of the site's seed and the day (WarningSystem) or no draw at all (MoraleSystem), and every
   new save field is missing until used, so a game that never meets one plays and saves exactly as before.
3. Tests, acceptance and peaks after each simulation change; a 14-day bot career for the Experts (no suite run lasts
   long enough to make one); the Game code compiled against Unity's assemblies; HudShot pictures, two fixes from them.

### 12.2 What changed (by item)

| Item | Where | Status |
| --- | --- | --- |
| Sell back asks first | `Game/HudSelectionFloor.cs` (FloorOrders.Order confirm fields, floorConfirm, WatchFloorConfirm), `HudPanel.cs` | VERIFIED (picture 07) |
| Warned incidents | `Sim/Config/Warnings.cs`, `Sim/Systems/WarningSystem.cs`; hooks in `EventSystem.cs` (RaiseCard, Option, resolve/overtaken), `Simulation.cs`, `StaffSystem.cs` (Due, Wanted, SyncRoster), `Context.cs` (charge rate), `ForkliftSystem.cs`/`TaskSystem.cs`/`Waiting.cs`/`ForkliftCommands.cs` (charge threshold), `DockSystem.cs` (keep clear, works over), `OperationsCommands.cs` (no repair for works); model fields in `Company.cs`, `GameState.cs`, `People.cs`, `Vehicles.cs`; `Gameplay2/WarningsTests` | VERIFIED (tests, peaks, pictures 01-04) |
| Experts who may leave | `Sim/Config/Morale.cs`, `Sim/Systems/MoraleSystem.cs`, `Sim/UiModel/MoraleViews.cs`; `Staff.cs` (MemberWage with a raise), `StaffSystem.cs` (activity), `StaffViews.cs` (issues), `OperationsCommands.cs` (KeepStaff); `Gameplay2/MoraleTests` | VERIFIED (tests, 14-day career, pictures 05-06) |
| HUD and tools | `Sim/UiModel/Views.cs` (Needs attention lines), `Game/HudSelectionFloor.cs` (Morale section), `HudDebug.cs`, `HudShotHooks.cs`, `Sim/Commands/DebugCommands.cs` (WarnNow, StrainExpert), `WarningSystem.Now` | VERIFIED (tests, pictures) |

### 12.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite with the warned incidents (41346ac) | 1128 passed, 25 skipped, 0 failed of 1153 (35 min); no recording moved | VERIFIED |
| Full suite at the tip (34634a7) | 1140 passed, 2 failed, 25 skipped of 1167 (36 min): two old saves the Expert strain moves; re-recorded from C# (15cce41, only `strain` differs), SaveTests 6 passed | VERIFIED |
| `Gameplay2/` tests | 26 passed | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; grow, grow-reload and grown move (from day 4), the Regional runs do not; the tip equals the warned-incidents run (427 of 427 values) and is the new baseline | VERIFIED |
| 14-day career, seed 20481, grow | no stuck or quiet spell, no game over; 36 Experts, 35 strained, one notice standing | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 errors | VERIFIED |
| Windows player at 34634a7, `-wareflowSmoke`, `-wareflowSaveCheck` | 167.6 MB; picture written, 0 errors logged; 5 of 5 points identical | VERIFIED |
| HudShot pictures | 7 in `briefs/gameplay-2/pictures` | VERIFIED |

Not run: a person playing the new cards; a frame-rate bench (nothing new is drawn in the world).

### 12.4 Rollback

Revert newest first. Saves made with the branch carry the new optional fields; 2.3 ignores fields it does not know
when it loads them, except the four new card kinds (`sickCall`, `dockWorks`, `powerLimit`, `staffNotice`), which it
could not read in an open card: settle open cards before going back.

## 13. Round 3: new game elements (2026-11-10)

On branch `claude/project-thread-c4w1h2` in `.worktrees\elements-3`, off main bb5b5c8 (2.3.0), built on Andrew's PC
in one session beside three sibling threads (graphics, realism, gameplay depth). Report and pictures:
[briefs/elements-3/README.md](../../briefs/elements-3/README.md). Nothing pushed.

### 13.1 How the work was done

1. Researched what other management and tycoon games use for long-term depth (research trees with exclusive branches,
   rivals and yearly awards, scenarios with stars), and checked WareFlow's progression code for what it already had
   (goals, milestones, achievements, the graded peak, daily targets, warned incidents, difficulty).
2. Agreed the lane with the depth thread through the coordinator: new systems here, no pay, crews, training,
   forklift hire, client volume, energy, slow stock or loans; one multiplier at the end of the accident chance.
3. Every new record is missing until used and every new check returns before writing anything until it has something
   to keep, so no parity recording moved; the rivals come from a hash of the seed, never the game's random numbers.
4. Set the challenges' star targets from headless play-outs (`wareflow-sim challenge`); fixed what the pictures of a
   week-long run showed (volume in the league score, promotion at a month's end, the first month local).

### 13.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| Research programme | `Sim/Config/Research.cs`, `Sim/Systems/ResearchSystem.cs`; hooks in `Context.cs` (Make), `EventSystem.cs`, `SafetySystem.cs`, `ShipmentSystem.cs`, `ScheduleSystem.cs`; `Sim/Commands/ElementsCommands.cs`; `Elements/ResearchTests` | VERIFIED (tests, pictures) |
| Trade league and awards | `Sim/Config/League.cs`, `Sim/Systems/LeagueSystem.cs`, `FinanceViews.IsReward`; `Elements/LeagueTests` | VERIFIED (tests, a week-long picture run) |
| Challenges | `Sim/Config/Challenges.cs`, `Sim/Systems/ChallengeSystem.cs`, guards in `Network.cs`; `Game/ChallengeStore.cs`, `GameRunner.StartChallenge` (slot 4); `Elements/ChallengeTests`; `wareflow-sim challenge` | VERIFIED (tests, play-outs, pictures) |
| Model and checks | `Sim/Model/Elements.cs` (Progress `partial`: research, league, challenge), `Sim/Simulation/NetworkElements.cs` (Network `partial`: slots 7, 13, 19), `NotificationLink.company` | VERIFIED (SaveCompatTests, SaveTests) |
| HUD | `Game/HudCompany.cs` (Company tab), `Game/HudChallenges.cs` (title list, Overview card), `Game/HudElementsShot.cs` (HudShot steps); `HudPanel.cs`, `HudPages.cs`, `HudOverlays.cs`, `HudTopBar.cs`, `HudTitle.cs`, `HudSelectionFloor.cs` (glyphs) | VERIFIED (pictures) |

### 13.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite (2750ad2) | 1189 passed, 25 skipped, 0 failed of 1214 (39 min); no recording moved | VERIFIED |
| Full suite on the finished branch (8c9b9dc) | 1191 passed, 25 skipped, 0 failed of 1216 (31 min); acceptance 19/19; peaks 36 of 36 identical; player, smoke, save check and Steam self-test pass | VERIFIED |
| `Elements/` tests at the tip | 38 passed | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 36 of 36 runs identical to the baseline | VERIFIED |
| `wareflow-sim challenge all --seeds=3` | turnaround, profit and volume targets set from it (brief) | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 errors | VERIFIED |
| Windows player (e078eec), smoke, save check, Steam self-test | 177 MB; 0 errors; 5 of 5; 111 of 111 | VERIFIED |
| HudShot pictures | 7 in `briefs/elements-3/pictures` | VERIFIED |

Not run: a person playing the challenges; a frame-rate bench (only HUD pages are new).

### 13.4 Rollback

Revert newest first. 2.3 ignores the new optional records; a notice linked to the Company tab is the one thing it
could not read (clear the bell first). The challenge save (`slot4.json`) and `challenges.json` are not read by 2.3.

## 14. Round 5: new features (2026-11-10)

On branch `claude/project-thread-hblbs0` in `.worktrees\features-5`, off main `6a746dc` (2.5.0): the "add extra
things" half of round 5. Report, research and pictures in [briefs/features-5/README.md](../../briefs/features-5/README.md).

### 14.1 How the work was done

1. Read the round 3 and round 4 reports (new elements, gameplay depth, operations, business) and the backlog so the
   features add to what is there; researched the real accreditation schemes (BRCGS grades and unannounced audits,
   GDP, TAPA FSR levels, ISO 9001, ADR) and what players of tycoon games ask for (sandbox, scenarios, advisors,
   content late in the game).
2. Agreed the lane through the coordinator with the operations and business thread (sim-5): no shared tick slot,
   no change to staff, economy, business, shipment or helper code here; shared files touched by a line or a few.
3. Every new record is missing until used and every new draw is a hash, never the game's random stream; the
   specialist clients are filtered out of the offer pool before the draw, so a classic career's draws do not move.
4. Built each feature with its tests, the Game code compiled in the editor, HudShot pictures, then the gates; the
   challenge targets from `wareflow-sim challenge` play-outs.

### 14.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| Accreditations and audits | `Sim/Config/Accreditation.cs`, `Sim/Model/Features5.cs` (Progress and ContractOffer `partial`), `Sim/Systems/AccreditationSystem.cs`, `Sim/Simulation/NetworkFeatures.cs` (tick slot 21, called from `NetworkElements.CheckElements`), `Sim/Commands/AccreditationCommands.cs`, `Sim/UiModel/AccreditationViews.cs`, `Game/HudAccreditation.cs`; `Features5/AccreditationTests` | VERIFIED (tests, pictures) |
| Specialist clients and goods | appended to `Sim/Data/Clients.cs`, `Products.cs` (goods, colours), `Carriers.cs` (suppliers); `ContractSystem.MakeOffer` (pool filter, `AccreditationSystem.Price` after pricing), the renewal check (`AccreditationSystem.Renews`); `HudPages2` offer card row; `HudOverlays` level-up goods list | VERIFIED (tests, pictures) |
| Company achievements | `Sim/Config/Achievements.cs` (group `company`, 13 appended, facts carry the progress and sites), `Sim/Config/CompanyFacts.cs`; `Ported/AchievementsTests` (counts the original thirty, pins the new ids), `Features5/CompanyAchievementTests` | VERIFIED (tests) |
| Handbook and advisor | `Sim/UiModel/Handbook.cs`, `Sim/UiModel/Advisor.cs`, `Game/HudHandbook.cs`; `HudOverlays` (help page switch, advisor card in the left column); `Features5/HandbookTests` | VERIFIED (tests, pictures) |
| Challenges | `Sim/Config/Challenges.cs` (measure `grade`; `certs`, `audit`, `sign`; three new), `Sim/Systems/ChallengeFeatures.cs`, `ChallengeSystem` (two hooks); `wareflow-sim challenge` prints an audit's findings; `Features5/ChallengeFeatureTests` | VERIFIED (tests, play-outs) |
| Pictures | `Game/HudFeaturesShot.cs` (HudShot `f5:` steps), `HudShotHooks.cs` | VERIFIED |

### 14.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite (6d71bb7) | 1304 passed, 25 skipped, 0 failed of 1329 (43 min); no recording moved, none re-recorded | VERIFIED |
| Earlier full suite (da7227e) | 1302 passed, 2 failed (SteamDocsTests: the Steam docs counted 30 achievements; now 43) | VERIFIED |
| `Features5/` tests | 25 passed | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 130 of 130 summary values and 36 of 36 runs equal to the baseline | VERIFIED |
| `wareflow-sim challenge audit-day|pharma|dangerous-goods --seeds=4` | targets set from it (brief) | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 errors | VERIFIED |
| Windows player (93146c5), smoke, save check, Steam self-test | 183.4 MB; 0 errors; 5 of 5; 111 of 111 | VERIFIED |
| HudShot pictures | 9 in `briefs/features-5/pictures` | VERIFIED |

Not run: a person booking audits or playing the new challenges; a frame-rate bench (nothing new is drawn in the world).

### 14.4 Rollback

Revert newest first. 2.5 ignores the new optional records (`Progress.accreditation`, `ContractOffer.scheme`); a save
holding a specialist client's goods (AUT-P, CNF-S, PHN-X, VAC-F, BAT-L) cannot be read by 2.5, which does not know
those products, so end those contracts and let the stock go back first. `advisorTips` and `advisorSeen` in
settings.json are ignored by 2.5.

## 15. Round 7: levels and progression (2026-11-11)

On branch `claude/project-thread-3tv72q` in `.worktrees\progression-7`, off main `76fd3ce` (2.6.1): the levels and
progression part of round 7 (four sibling threads: graphics and animation, gameplay features, the office and staff,
world realism). Report and pictures in [briefs/progression-7/README.md](../../briefs/progression-7/README.md).

### 15.1 How the work was done

1. Read the career systems as they stand (levels, goals and milestones, research tiers, league divisions, challenges,
   achievements) and measured the pace with `wareflow-sim career` (480 game hours, three players): level 4 at 147 to
   153 game hours, then 5,000 to 13,000 XP a day with nothing left on the level bar.
2. Chose what to add from the gaps: more levels with something real behind each, a reward to choose with every level,
   a road the player can see ahead, harder work late on and late-game scenarios. Kept out of the other lanes (no world
   models, no staff or office rules, no tool upgrades).
3. Every new effect waits on the network level or the player's choice and draws nothing from the game's random stream,
   so a career below level 5 that takes no perk plays exactly as on 2.6.1.
4. Built and tested each part, compiled the Game code against Unity's assemblies, HudShot pictures, then calibrated
   the two challenges with `wareflow-sim challenge` and traced the runs that went wrong (a debug player in the session
   scratchpad).

### 15.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| Levels 5 to 10 | `Sim/Config/Levels.cs` (`NATIONAL_XP`, `CURVE_LEVELS`), `ProgressionSystem` in `Sim/Systems/EconomySystem.cs` (every level the XP has reached in one check) | VERIFIED (tests) |
| National and flagship contracts | `Sim/Config/Contracts.cs` (tiers 5 and 6, `TopTier`, `MaxOpenOffers`), `Warehouse.SiteTier`, `ContractSystem` (open offers), `ContractViews` | VERIFIED (tests, play-outs) |
| Premier division | `Sim/Config/League.cs`, `CompanyFacts.DivisionPlayed` | VERIFIED (tests) |
| Second company focus | `Research.SECOND_FOCUS_LEVEL`, `ResearchSystem.Focuses/FocusOpen`, `ElementsViews` | VERIFIED (tests) |
| Perks | `Sim/Config/Perks.cs`, `Sim/Model/Progression7.cs`, `Sim/Systems/PerkSystem.cs`, `Sim/Commands/PerkCommands.cs`; hooks in `ResearchSystem` helpers, `SimContext.Make`, `ContractSystem.OfferPace`/`BuildTerms` | VERIFIED (tests) |
| Career views | `Sim/UiModel/CareerViews.cs` (level card, pace, road, perk board), `Handbook.cs` | VERIFIED (tests) |
| Goals tab | `Game/HudCareer.cs`, `HudOverlays` (Goals page, level-up card), `HudPanel` (tab count), `HudTopBar` (network menu), `HudShotHooks` (`p7:` steps), `HudChallenges` | VERIFIED (pictures) |
| Challenges | `Sim/Config/Challenges.cs` (National account, The flagship) | VERIFIED (tests, play-outs) |
| Achievements | `Sim/Config/Achievements.cs` (five appended), the Steam docs' counts | VERIFIED (tests) |

### 15.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite (6f9ee76) | 1361 passed, 25 skipped, 0 failed of 1386 (51 min); no recording moved, none re-recorded | VERIFIED |
| Earlier full suite (levels and perks only) | 1356 passed, 25 skipped, 0 failed of 1381 | VERIFIED |
| `Progression7/` tests | 25 passed | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 134 of 134 summary values and 216 of 216 run values equal to the baseline | VERIFIED |
| `wareflow-sim challenge national-account|flagship --seeds=4` | stars set from it (brief) | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 errors | VERIFIED |
| Windows player (6f9ee76), smoke, save check, Steam self-test | 183.8 MB; 0 errors; 5 of 5; 111 of 111 | VERIFIED |
| HudShot pictures | 10 in `briefs/progression-7/pictures` | VERIFIED |

Not run: a person playing a career past level 5; a frame-rate bench (only HUD pages are new). Found: the parcel hub
yard's gridlock (pre-existing) stalls one flagship play-out in four; recommended as its own task (brief).

### 15.4 Rollback

Revert newest first. 2.6 ignores `Progress.perks`; a career saved at level 5 or above loads in 2.6 at its level with
level 4's name and offers, and an offer or contract of tier 5 or 6 reads as a major one there. A career whose league
record holds a Premier month (division 3) should not be taken back to 2.6, which has three divisions and indexes them
directly (`LeagueSystem`).

## 16. Round 7: gameplay feature enhancements (2026-11-11)

On branch `claude/project-thread-wfyrp5` in `.worktrees\gameplay-7`, off main `76fd3ce` (2.6.1): the play systems
(orders, clients, docks, forklifts, stock, challenges) extended with what real sites do when work runs tight. Report
and pictures in [briefs/gameplay-7/README.md](../../briefs/gameplay-7/README.md).

### 16.1 How the work was done

1. Read the backlog, the 2.3 plan and every round's report since 2.2 so nothing already built was built again (terms
   choices, key accounts, slow stock, the dock schedule, the task policy and the expedited reorder exist), and kept to
   this thread's lane: no staff, office, progression, world or rendering code.
2. Each feature is the player's choice and off as built; its save fields are optional (missing until used); the
   trucks and deliveries it books leave the game's random stream as it was (saved and restored around the booking,
   or hashed from the seed), so a career that never uses them, the recordings and the peaks suite play as before.
3. Each feature with its own tests (`unity/Sim/WareFlow.Sim.Tests/Gameplay7/`), the Game code compiled against Unity
   6000.6.8f1 with the compile-only check after every change, then HudShot pictures, then the gates.
4. The two challenges' targets from `wareflow-sim challenge --player=all` (idle, grow, and grow with round 7's choices).

### 16.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| Ask the customer for a later time | `Sim/Config/Gameplay7.cs` PROMISE, `Sim/Model/Gameplay7.cs` (Shipment.agreed, GameState.promises), `Sim/Systems/Promises.cs`; `ShipmentSystem` (no bonus, half the on-time reputation, no perfect order); `Sim/UiModel/Gameplay7Views.cs`; `Game/HudGameplay7.cs` (order and truck panels; Round7Orders in YardOrders.TruckActions); `Gameplay7/PromiseTests` | VERIFIED (tests, pictures) |
| Back orders | BACK_ORDER, Contract.backOrders, Shipment.backOrder/backOrderOf, `Sim/Systems/BackOrders.cs`; `TruckSystem.LeaveSite` (one line), `ShipmentSystem.RecordOutcome` (half the short reputation, judged on time); client card switch (`HudPages2`), order panel link (`HudSelectionTrucks`); `Gameplay7/BackOrderTests` | VERIFIED (tests, pictures) |
| An express door | EXPRESS_DOOR, Dock.express, `Sim/Systems/ExpressDoor.cs` (three order doors needed; open to a queue of three); `DockSystem.YardAutopilot` (two lines), `ShipmentSystem.ChoosePlannedDock` (one term); dock panel (`HudSelectionFloor`); `Gameplay7/ExpressDoorTests` | VERIFIED (tests, pictures) |
| Forklift work roles | FORKLIFT_ROLE, Forklift.role, `Sim/Systems/ForkliftRoles.cs`; `TaskSystem.Run` (both dispatch loops); `Views.Bottlenecks` (one line); forklift panel; `Gameplay7/ForkliftRoleTests` | VERIFIED (tests, pictures) |
| Reorder levels | REORDER_LEVEL, GameState.reorders, `Sim/Systems/ReorderLevels.cs` (day-shift arrivals, eight a day, held while the yard backs up: from the challenge play-outs); `Simulation.Tick` (after the inventory); Stock tab section (`HudPages`); `Gameplay7/ReorderLevelTests` | VERIFIED (tests, pictures) |
| Challenges | `Sim/Config/Challenges.cs` (ChallengeDef express, stock; two appended), `Sim/Systems/ChallengeFeatures7.cs`, `ChallengeSystem.Create` (one line); `Tools/Lib/Round7Player.cs`, `Tools/Commands/Challenge.cs` (`--player=grow7|all`); `Gameplay7/Challenge7Tests`; `Features5/ChallengeFeatureTests` pins the first nine | VERIFIED (tests, play-outs) |
| Handbook and advisor | `Sim/UiModel/Handbook.cs` (page "tight"), `Sim/UiModel/Advisor.cs` (tip "tight"); `Features5/HandbookTests` counts thirteen pages or more | VERIFIED (tests, pictures) |
| Pictures | `Game/HudGameplay7Shot.cs` (HudShot `g7:` steps), `HudShotHooks.cs` | VERIFIED |
| Model classes made `partial` | `Contract` (Site.cs), `Dock` and `Forklift` (Vehicles.cs) | VERIFIED |

### 16.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite (d058e18, every feature in) | 1371 passed, 25 skipped, 0 failed of 1396 (55 min on a busy PC); no recording moved, none re-recorded | VERIFIED |
| Full suite (7cdaedc) | 1373 passed, 25 skipped, 0 failed of 1398 (41 min) | VERIFIED |
| `Gameplay7/` tests on the tip (b244ddc) | 37 passed; with Features5, Elements and the save tests 111 of 112 (1 skipped) | VERIFIED |
| `wareflow-sim acceptance` (tools built from the tip) | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 129 of 129 summary values and 216 of 216 run values (36 runs) equal to the baseline | VERIFIED |
| `wareflow-sim challenge express-lane|empty-shelves --player=all --seeds=4` | targets set from it (brief) | VERIFIED |
| Old careers (16 saves made by 2.1-2.5 and Andrew's 2.1.0 copy), 24 game hours each with every view built hourly, invariants every second, save and reload every 6 h | plain and with every round 7 choice on at every site: no exception, no invariant broken, no reload failed | VERIFIED |
| Game code compiles against Unity 6000.6.8f1 | 0 errors (compile-only check after every change; the player build too) | VERIFIED |
| Windows player (1486477; later commits change only round 7 code that is off as built), smoke, save check, Steam self-test | 183.8 MB; 0 errors; 5 of 5; 111 of 111 | VERIFIED |
| HudShot pictures | 13 in `briefs/gameplay-7/pictures` | VERIFIED |

Not run: a person playing the features and the two challenges; a frame-rate bench (nothing new is drawn in the world, and
the bench slot was closed for the PC's tool installs).

### 16.4 Rollback

Revert newest first. 2.6.1 reads a save made with any of the features and ignores their fields (`Shipment.agreed`,
`.backOrder`, `.backOrderOf`; `Contract.backOrders`; `Dock.express`; `Forklift.role`; `GameState.promises`, `.reorders`):
the choices are dropped, a back order already booked stays an ordinary order, and a moved deadline stays moved.

## 17. Round 7: the office and the staff (2026-11-11)

On branch `claude/project-thread-80mleu` in `.worktrees\office-7`, off main `76fd3ce` (2.6.1): the "works for the office
and staff" thread of round 7. Report and pictures in [briefs/office-7/README.md](../../briefs/office-7/README.md).

### 17.1 How the work was done

1. Read the office (`Config/Office`, `OfficeEffects`, `OfficeDesks`, `WorldOffice`) and the staff systems (morale,
   breaks, pay, courses, recruitment, safety) to add to what is there without moving a recording.
2. New roles appended to their enums, kept out of the empty office's keys; every new effect is a multiplier that is
   exactly 1 (or an addition that is 0) without the role or a lead, so classic play, the scenarios and the peaks suite
   do not move. The office's day is drawn only, from a hash and the sim clock.
3. Each part with its tests, the Game code compiled against Unity's assemblies, HudShot pictures (before on a 2.6.1
   copy), then the gates and an old-save run with the new things switched on.

### 17.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| HR and health and safety advisors | `Model/People` (enums), `Config/Office` (defs, `OFFICE` constants, nine desks with both floors), `Config/Staff`, `Config/Courses`, `OfficeEffects` (fields), hooks in `WarningSystem`, `BusinessStaff`, `MoraleSystem`, `PolicySystem`, `SafetySystem`; `UiModel/StaffViews`; `Office7/OfficeRolesTests` | VERIFIED (tests) |
| The people office | `Layout/OfficeDesks` (`DeskRoom.people`, desks 7 and 8, the route), `Game/WorldOffice` | VERIFIED (tests, pictures) |
| Shift leads | `Model/People` (`lead`), `Config/Leads`, `Systems/LeadSystem`, `StaffBreaks.ShiftPace`, `Config/Staff.MemberWage`, `Commands/LeadCommands`, `UiModel/LeadViews`, `Game/HudOffice7`, `HudPages2`, `HudSelectionFloor`, `WorldPeople` (navy hat); `Office7/LeadTests` | VERIFIED (tests, pictures) |
| The office's day | `Systems/OfficeDay` (plan, routes, places, cache), `StaffSystem.StaffActivity`, `Game/WorldPeople`, `Picking`, `Footprints`; `Office7/OfficeDayTests` | VERIFIED (tests, pictures) |
| Office fit-out | `Game/WorldOffice` (kitchenette from level 1, filing, noticeboard, fire point, exit sign, certificates and trophies keyed into the site key) | VERIFIED (pictures) |
| Handbook and advisor | `UiModel/Handbook` (people page), `UiModel/Advisor` (two tips), `Game/HudHandbook`; `Office7/AdvisorTipsTests` | VERIFIED (tests) |
| Pictures | `Game/HudOffice7.ShotOffice7` (HudShot `o7:` steps), `HudShotHooks` | VERIFIED |

### 17.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite (c1a43e5, the final code) | 1352 passed, 25 skipped, 0 failed of 1377 (50 min); no recording moved, none re-recorded | VERIFIED |
| Full suite (2295148, before the people-office gating) | 1345 passed, 25 skipped, 7 failed of 1377: the C# views recording lists the office's roles, and the two new rows broke it in all seven scenarios; fixed by listing HR and safety only with both floors, after which ViewTests and the office tests pass (60 passed, 1 skipped) | VERIFIED |
| `Office7/` tests | 18 passed: roles, desks, effects, rollback-safe saves, leads, the office's day through a whole day (inside the block, never faster than walking, back at the desk between errands), the meeting, advisor tips | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 36 of 36 runs and all 138 gate and summary values equal to the baseline | VERIFIED |
| Old careers (8 saves made by 2.1.0 to 2.5.0, Andrew's 2.1.0 slot among them) | each loaded, the office rented if not yet, HR and safety hired where desks allowed, a lead made on every shift; 30 game hours with every view built each hour, invariants every sim second and 5 saves and reloads: 0 findings | VERIFIED |
| Save and reload with the new things on (3 careers, 18 game hours, a reload every 3) | the reloaded run identical to the straight one at all 18 points | VERIFIED |
| Game code against Unity 6000.6.8f1 | compiles, 0 errors; HudShot runs log no game errors | VERIFIED |
| Windows player (2295148), smoke, save check, Steam self-test | 183.8 MB; 0 errors; 5 of 5; 111 of 111 | VERIFIED |
| Frame-rate bench | not run: the bench scene has no office rented, so nothing new is drawn or computed there; with an office the new furniture is a few hundred boxes in the office's two meshes and the office's day is a cached plan per person | NOT RUN |

Not done: a person playing a career with leads and the new roles by hand.

### 17.4 Rollback

Revert newest first. 2.6.1 cannot read a save holding an HR or a health and safety advisor (it does not know the
roles): set both to none and let a day pass so they are struck off before going back. `StaffMember.lead` is ignored
by 2.6.1. Nothing else new is kept in a save.

## 18. Round 8: levels and progression (2026-11-13)

On branch `claude/project-thread-dv02j1` in `.worktrees\progression-8`, off main `8f8144c` (2.7.0): the levels and
progression part of round 8 (four sibling threads: graphics and animation, gameplay features, the office and staff,
making the game feel more real). Report and pictures in [briefs/progression-8/README.md](../../briefs/progression-8/README.md).

### 18.1 How the work was done

1. Read the career as round 7 left it: daily targets, the league's months (the site calendar: seven game days a month),
   peak seasons, 18 goals ending at level 4, the milestone ladders, ten levels and fifteen perks with nine points.
2. Chose from the gaps: nothing asked for something new month by month; the national stage (levels 5 to 10) had no
   goals; nothing came after level 10. Kept out of the other lanes (no challenges, which gameplay-8 owns this round; no
   advisor tip; no world, staff or office rules; no tool or package changes).
3. Everything waits for day 8, level 5 or level 10 and draws nothing from the game's random stream, so the recordings and
   the peaks suite (whose runs end before day 6) play as on 2.7.0.
4. Built the simulation and its views with tests, then the HUD (compiled against Unity's assemblies), three HudShot runs,
   the full suite, acceptance, peaks, headless careers and the Windows player.

### 18.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| The board's monthly targets | `Sim/Config/Board.cs`, `Sim/Systems/BoardSystem.cs`, `Sim/Simulation/NetworkProgression8.cs` (`CheckBoard`, slot 25), `Network.CheckDaily` (daily targets counted), `Sim/UiModel/BoardViews.cs`, `FinanceViews.IsReward` | VERIFIED (tests, pictures, careers) |
| Lead the nation | `Sim/Config/Goals.cs` (`NATION`, `NationFacts`, the fourth chapter, `TOTAL`), `Network` (`OpenNation` on the tick level 5 is reached and as a carry on load, `PayNation` from `CheckGoals`), `GoalViews`, `ContractSystem.AcceptOffer` (`Contract.tier` for tiers 5 and 6) | VERIFIED (tests, pictures) |
| Hall of fame stars | `Sim/Config/Levels.cs` (`STAR_XP`, `STAR_PRIZE`, `HallStars`, `StarXp`), `Perks.STAR_POINTS`, `PerkSystem.Points`, `CheckHallStars` (slot 9), `CareerViews` (level card, road, board headline), `HudTopBar` | VERIFIED (tests, pictures) |
| Saved state | `Sim/Model/Progression8.cs`: `Progress.board`, `Progress.nation`, `Progress.hallStars`, `Contract.tier`, each missing until first used | VERIFIED (tests) |
| Achievements | five appended to `Sim/Config/Achievements.cs`; Steam docs: 53 achievements, 106 icons, 26 goals in four chapters | VERIFIED (tests) |
| Handbook | the Growth page: the stars, the board, the chapter | VERIFIED (picture) |
| HUD | `Game/HudProgression8.cs` (Goals tab board section, Overview card, the chapter's line before level 5, `p8:` steps); `HudCareer`, `HudOverlays`, `HudPages`, `HudShotHooks` | VERIFIED (pictures) |
| Tools | `wareflow-sim career` prints the board's months | VERIFIED |

### 18.3 Checks

| Check | Result | Status |
| --- | --- | --- |
| Full suite (f942a95, the final code; also 0d91012) | 1435 passed, 25 skipped, 0 failed of 1460 (24 min 47 s); no recording moved, none re-recorded | VERIFIED |
| `Progression8/` tests | 17 passed (board 10, chapter and stars 7) | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; 36 of 36 runs and 138 gate and summary values equal to the baseline | VERIFIED |
| `wareflow-sim career 552`, six careers, before and after the retune, and three on 2.7.0 | see the brief, "How the board plays": judged targets met 9 of 36 at first, 16 of 36 as built | VERIFIED |
| Game code against Unity 6000.6.8f1 | compiles, 0 errors; HudShot runs log no game errors | VERIFIED |
| Windows player (21c72a9), smoke, save check, Steam self-test | 184 MB; 0 errors; 5 of 5; 111 of 111 | VERIFIED |

Not run: a person playing past day 8; a frame-rate bench (only HUD sections are new).

### 18.4 Rollback

Revert newest first. 2.7 ignores `Progress.board`, `Progress.nation`, `Progress.hallStars` and `Contract.tier`; the
chapter's goal ids (`nation-*`) and the five new achievement ids stay in the save's lists and 2.7 skips them. A career
saved again by 2.7 loses what 2.7 does not know: back on 2.8 the board starts its record afresh with the month in hand,
the chapter reopens with what it met counted (its paid goals stay paid), and past level 10 the stars are paid again,
so a career past level 10 should not make the round trip.

## 19. Round 8: gameplay feature enhancements (2026-11-14)

On branch `claude/project-thread-7pkhfv` in `.worktrees\gameplay-8`, off main `8f8144c` (2.7.0): spot work and the
overflow store. Report and pictures in [briefs/gameplay-8/README.md](../../briefs/gameplay-8/README.md).

### 19.1 How the work was done

1. Read the backlog and the earlier rounds' reports so nothing already built was built again (rush cards, slow stock,
   collections, off-peak deliveries, dock appointments, reorder levels and back orders exist), and kept to this lane:
   no staff, office, progression, world or rendering code.
2. Each feature is the player's choice and off as built; its save fields are optional; offers are hashed from the
   site's seed and the slot, and the trucks and pallets the features book leave the game's random stream as it was
   (saved and restored around the booking, their details hashed), so a career that never uses them, the recordings and
   the peaks suite play as before.
3. Tests in `unity/Sim/WareFlow.Sim.Tests/Gameplay8/`, the Game code compiled against Unity 6000.6.8f1 with the
   compile-only check after every change, HudShot pictures (`g8:` steps), then the gates and seventeen old careers.
4. The two challenges' targets from `wareflow-sim challenge --player=all` (idle, grow, grow7 and grow8).

### 19.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| Spot work | `Sim/Config/Gameplay8.cs` SPOT, `Sim/Model/Gameplay8.cs` (GameState.spot, Shipment.spot), `Sim/Systems/SpotWork.cs`; `ContractSystem.CollectLeftovers` (a running job's product is kept); `Sim/UiModel/Gameplay8Views.cs`; `Game/HudGameplay8.cs` (Contracts tab, shipment panel line), `HudPanel` (the tab's count); `Gameplay8/SpotWorkTests`, `SpotPlayTests` | VERIFIED (tests, play-outs, pictures) |
| The overflow store | OVERFLOW, GameState.overflow, Shipment.overflow, `Sim/Systems/OverflowStore.cs`; `ShipmentSystem.DeliverInbound`/`DeliverCollection` (one branch each), `ContractSystem.CollectLeftovers` (no client's collection); Stock tab section; `Gameplay8/OverflowStoreTests` | VERIFIED (tests, pictures) |
| Challenges | `Sim/Config/Challenges.cs` (ChallengeDef spot, fill; two appended, unlock 19 and 21), `Sim/Systems/ChallengeFeatures8.cs`, `ChallengeSystem.Create` (one line); `Tools/Lib/Round8Player.cs`, `Tools/Commands/Challenge.cs` (`--player=grow8`); `Gameplay8/Challenge8Tests` | VERIFIED (tests, play-outs) |
| Handbook and advisor | `Sim/UiModel/Handbook.cs` (page "spot"), `Sim/UiModel/Advisor.cs` (tips "spot", "overflow") | VERIFIED (tests, pictures) |
| Pictures | `Game/HudGameplay8Shot.cs` (HudShot `g8:` steps), `HudShotHooks.cs` | VERIFIED |

### 19.3 Validation

See the brief's Checks: the round 8 tests and the challenge, Handbook and advisor tests 53/53; acceptance 19/19;
seventeen old careers 24 game hours plain and with round 8 used, ALL OK; full suite 1,444 passed, 0 failed, 25 skipped of 1,469 (nothing re-recorded); peaks gates pass with all 36 runs equal to `baseline-hub.json`.

## 20. Round 8: the office and the staff (2026-11-13)

On branch `claude/project-thread-7xqhlx` in `.worktrees\office-8`, off main `8f8144c` (2.7.0): the "works for the office
and staff" thread of round 8. Report and pictures in [briefs/office-8/README.md](../../briefs/office-8/README.md).

### 20.1 How the work was done

1. Read round 7's office and staff code (leads, the office's day, morale, breaks, recruitment, audits) and chose work
   that builds on it: something for the leads to run, a way to look after the crews before they leave, and people from
   outside coming into the office.
2. Every new thing is opt-in (the briefings switch, the early rest day) or drawn only (the visitors), with multipliers
   exactly 1 without it, so no recording or baseline moves.
3. Each part with its tests, the Game code compiled against Unity's assemblies, HudShot pictures, then the gates, an
   old-career run with everything switched on, and the player gates.

### 20.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| Start-of-shift briefings | `Config/Briefings`, `Model/Office8` (`Staffing.briefings`), `Systems/BriefingSystem`, hooks in `StaffSystem` (`Due`, `BreakSlot`, `StaffActivity`), `StaffBreaks.ShiftPace`, `PolicySystem.NearMissCooldown`; `Commands/Office8Commands`; `UiModel/Office8Views.Briefing`; `Game/HudOffice8.BriefingSwitch` (from `HudOffice7.LeadsSection`); `Game/WorldOffice8` (the board, the crew turned to the lead) and `WorldPeople`; `Office8/BriefingTests` | VERIFIED (tests, pictures) |
| Absence and wellbeing board, early rest day | `UiModel/Office8Views.Board`, `BriefingSystem.GiveRestDay`/`RestBlock`, `Game/HudOffice8.AbsenceSection` (from `HudPages2.StaffPage`); `Office8/AbsenceBoardTests` | VERIFIED (tests, pictures) |
| Office visitors | `Systems/OfficeVisitors` (plan, routes, cache), `Game/WorldOffice8` (people in their own clothes), `WorldSiteField.GatherFieldBlobs`; `Office8/VisitorTests` | VERIFIED (tests, pictures) |
| Handbook and advisor | `UiModel/Handbook` (people page), `UiModel/Advisor` (tip `briefings`) | VERIFIED (tests) |
| Pictures | `Game/HudOffice8.ShotOffice8` (HudShot `o8:` steps), `HudShotHooks` | VERIFIED |

### 20.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite (a3bd850) | 1429 passed, 25 skipped, 0 failed of 1454 (25 min); no recording moved, none re-recorded | VERIFIED |
| `Office8/`, `Office7/`, view and Handbook tests (c1c51f2, the final code) | 59 passed, 1 skipped | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | gates pass; all 144 run values of the 36 runs, the 4 gates and the 134 summary values equal to the baseline | VERIFIED |
| Old careers (8 saves made by 2.1.0 to 2.5.0, Andrew's 2.1.0 slot among them) | the office rented up to both floors where the building allowed, HR and safety hired, a lead on every shift, briefings on, an early rest day every 8 hours where one could be given; 30 game hours with every view built each hour, the visitors and the briefing read every 5 game minutes, invariants every sim second, 5 saves and reloads: 0 findings | VERIFIED |
| Game code against Unity 6000.6.8f1 | compiles, 0 errors; HudShot runs log no game errors | VERIFIED |
| Windows player (c1c51f2), smoke, save check, Steam self-test | 184 MB; 0 errors; 5 of 5; 111 of 111 | VERIFIED |
| Frame-rate bench | not run: the bench scene has no lead, no briefings and no office | NOT RUN |

Not done: a person playing a career with briefings and the board by hand.

### 20.4 Rollback

Revert newest first. 2.7.0 ignores `Staffing.briefings`; a save made during a briefing loads in 2.7.0 with the crew in
the break area as before. Nothing else new is kept in a save.

## 21. The parcel hub's yard gate deadlock (2026-12-08, for 2.9)

On branch `claude/project-thread-gon6ay` in `.worktrees\gate-9`, off main `298d02c` (2.8.0). Andrew said yes to the fix on
2026-12-08 for a later release (2.9). Found in round 7 (section 15.3): the Regional DC's yard stalled about one flagship
play-out in four.

### 21.1 How the work was done

1. Replayed flagship seed 99 with a scratch tool that prints the yard, the gate, the belt and the sorting area, and scanned
   every Regional DC challenge (12 seeds; the career player alone and with the round 7 and round 8 players) on 2.8.0 for a
   cage standing 10 sim minutes on the belt (a belt jam) and a checked-in truck standing 200 game minutes at the gate (a
   gate jam).
2. The stall had two causes that fed each other, each fixed with a test that fails on 2.8.0; the peaks suite then found a
   third lock (in a starter-site career, which is a parcel hub too), fixed the same way.
3. Each fix tried on its own and together over the scans, then the whole suite, acceptance, the peaks suite, and the
   recordings and the peaks baseline re-recorded.

### 21.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| The loop sorter never fills: it is a ring (the run from where the return leg comes on, and the leg, 30 places at the belt's gap), and the line from the doors counted only cages going round, so it could fill bumper to bumper and never move again. Now the line from the doors holds its next cage back while all but two places are taken (`RING_SPARE`), and a cage from the doors with no chute and no room waits a hair short of where the leg comes on instead of at the turn, inside the leg's gap, where it kept the loop from moving and took the next free chute from one going round | `Systems/ConveyorSystem.Move` (loop sorters only; the classic building's belt unchanged); `Fixes9/LoopSorterTests` | VERIFIED (tests, scans) |
| The truck stop: a delivery due while every staging bay and every door it could take is taken or spoken for (by a delivery already on the road in or at the gate, or a collection with no outbound door free) waits off the map "At the truck stop: the yard is full", and comes in once there is a place. Before, it came to the gate, stood there "Staging is full", and the single-file gate line kept the collections behind it, whose loading frees the holding rows, on the public road. Its wait is booked as a dock shortage; the trucks list shows "Truck stop", "yard full" | `Systems/TruckSystem` (`YardFullForDelivery`, `AtTruckStop`, `TRUCK_STOP_NOTE`), `DelaySystem` (an inbound shipment in transit is on the clock), `UiModel/Describe.TruckActivity`, `UiModel/Views.TruckRows`; `Fixes9/TruckStopTests` | VERIFIED (tests, scans) |
| A truck pays no heed to a vehicle it already stands well inside (centre lines closer than half the two widths together). After the deadlock breaker let two trucks pass into each other, a third across the way of both locked all three for good: each time one passed through the third its ghost ran out with the other still inside it | `Systems/TruckSystem.ObstacleAhead`, `BodiesInside`; `Fixes9/DockLaneJamTests` | VERIFIED (tests, peaks) |
| Recordings | 10 of the C# game's own recordings re-recorded (`dayReport`, `invariants`, `offPeakAdvice`, `serviceAdvice`, `sim`, `soundscape`, `storage`, `traffic`, `trafficCause`, `views`); `harness` and `saves` came out identical and were left as they were | VERIFIED |
| Peaks baseline | `tests/fixtures/peaks/baseline-hub.json` re-recorded: 34 of the 36 runs move | VERIFIED |

### 21.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| `Fixes9/` (4 tests) | pass; all 4 fail on 2.8.0 | VERIFIED |
| Full suite (before the re-record) | the only failures were the 26 comparisons with the C# game's own recordings (unit, riverside, regional, network cases) | VERIFIED |
| Full suite (final code, recordings re-recorded) | 1476 passed, 25 skipped, 0 failed of 1501 (28 min) | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks` against the 2.8.0 baseline | gates pass; regional10 collapses 4 of 6 -> 1 of 6, median reputation 43.9 -> 70.6, penalties 40,224 -> 31,992; grow, grown and regional4 within their gates (grow on time 94.6 -> 93.8 %, revenue 192,044 -> 197,428). The one regional10 run that now collapses (seed 1) keeps its yard moving: reputation falls with the staged breakdowns | VERIFIED |
| `wareflow-sim peaks` against the new baseline | gates pass, every value equal | VERIFIED |
| The Big One, Dangerous goods, National account (12 seeds x the career player, round 7 and round 8 players: 108 runs each) | 2.8.0: 30 game overs, 30 gate jams; now: 1 game over, 0 gate jams | VERIFIED |
| The flagship (12 seeds x idle and the three players: 48 runs) | 2.8.0: 11 game overs (grow 2, round 7 player 8, round 8 player 1), gate jams with the round 7 and 8 players 11; now: 1 game over (round 7 player, seed 11), 0 gate jams; with the career player alone every run 2 stars, median best 183 | VERIFIED |

Found, not fixed (a separate task): at the parcel hub, cages whose goods only a special room takes (hazard, cold) stay in
the chutes once that room is full. In The Big One, seed 123 with the round 7 player, eleven of the sixteen chutes held
scanned SLV-H cages for the rest of the run with 104 rack positions free elsewhere, and the run went bankrupt; the
flagship game over left (seed 11 with the round 7 player) had seven such cages in the chutes, its racks nearly full too.

Not run: a frame-rate bench (no rendering changed); a person playing a hub career by hand.

### 21.4 Rollback

Revert the commit. A save made with a delivery at the truck stop loads in 2.8.0 with that delivery due at once (its note
is replaced when it comes onto the map); nothing else new is kept in a save. Revert the recordings and the peaks baseline
with the code.

## 22. Audit 2.10: engineering, gameplay, graphics and performance (2026-12-09/11)

On branch `claude/project-thread-l3xnce` in `.worktrees\audit-2.10`, off main `0daa96a` (2.9.0). Andrew asked for a
full audit with measured baselines, independent lanes, isolated branches and a release candidate for review, not
published. On 2026-12-10 he asked for the roadmap's recommended tasks to be carried out and then for 2.10.0 to be pushed
and published (round 2 below). The report, the pictures and the prioritised roadmap are in
[briefs/audit-2.10/README.md](../../briefs/audit-2.10/README.md).

### 22.1 How the work was done

1. **Baselines on 2.9.0:**
   - 360 challenge play-outs (15 challenges x 6 seeds x 4 scripted players) with `tools\chaldbg`, counting belt jams,
     gate jams, game overs and stars;
   - careers of 10-100 game days for the economy;
   - the player bench on the RTX and the Intel GPU, with two new switches: `-wareflowBenchSave` measures a saved busy
     site and `-wareflowBenchSections` times the main thread's parts;
   - before pictures by HudShot.
2. **Four read-and-measure lanes,** each a subagent with its own scratch copy: economy, operations, production
   readiness, and gridlock. The gridlock lane built its fixes on its own branch (`audit210-gridlock`), and so did the
   economy's card prices (`audit210-econ`).
3. **Integration on the audit branch, one reviewed change at a time:**
   - the performance and readiness fixes;
   - the card prices with the recordings they move;
   - the gridlock lane as a merge;
   - then the full suite, acceptance, the peaks suite (baseline re-recorded), the soak gate, the after-scan, a built
     player with smoke and save check, after pictures, and the interleaved bench.
4. **The picture check of the built release candidate** found that Ultra without MSAA draws a broken world. It was
   traced with test players to depth priming with the screen-space reflections, fixed, and checked again in a
   player.
5. **Round 2 (Andrew's word, 2026-12-10): the four roadmap decisions as recommended.**
   - The staged door and audit day were built on the audit branch.
   - The overflow store and spot work rules, and the economy, were each built by a lane on its own branch
     (`audit210-overflow`, `audit210-econ2`), measured there and merged.
   - The staged door showed the yard tractor's stand-off and a store order taken after the pallet was down; both were
     fixed.
   - The recordings the changes move were re-recorded, each set in its own commit, and the peaks baseline once for the
     staged door and once for the economy.

### 22.2 What changed

See the brief's section 3 for the full table with evidence. In short:

| Item | Where | Status |
| --- | --- | --- |
| Depth priming off while the screen-space reflections can run. Ultra with DLSS, or Ultra forced to SMAA, drew a pale ground with outlines in the 2.9.0 player | `Game/GraphicsQuality.PrimeDepth` | VERIFIED (built players, RTX and Intel) |
| Ultra on integrated graphics: SMAA instead of 4x MSAA | `Game/GraphicsQuality.ForThisGpu` | VERIFIED: Intel Ultra +9.5 to +10.4 % (quiet bench, interleaved; 46.5 → 50.9 fps at 15:00). The earlier 44 → 83 was measured on the broken frame and is withdrawn |
| The special-room chute stall and the full-rows door hold at the parcel hub | `ConveyorSystem`, `StaffSystem`, `InventorySystem`, `ScheduleSystem`, `ReorderLevels`, `OperationsCommands`, `DockSystem`; `Audit10/SpecialRoomTests`, `StrandedCageTests` | VERIFIED |
| Card prices about 40 % of what they were, growing to 1.5x at most | `Config/Balance.cs`, `EventSystem.Scaled` | VERIFIED |
| A newer version's save is newer, not damaged; load errors logged | `Sim/Core/Json.cs`, `SaveSystem`, `Game/SlotStore.cs`; `Audit10/NewerSaveTests` | VERIFIED |
| A tick that throws pauses the career and keeps the last save | `GameRunner`, `HudSaveNotice`, `ProblemReporter` | VERIFIED (built player, `-wareflowFaultTest`) |
| Reorder levels and the overflow store in ordinal order | `ReorderLevels`, `OverflowStore`; `Audit10/ReloadOrderTests` | VERIFIED |
| Settings written 0.5 s after the last change and on quit | `GameSettings` | VERIFIED |
| Stored pallets placed only when they change; townsfolk from 36 fixed outfits | `WorldPallets`, `WorldTownsfolk` | VERIFIED (bench sections) |
| A truck held within 0.3 m of the end of its path by another vehicle is counted as waiting and creeps through after the deadlock breaker's 9 s (it never reached its dock, and the yard round it froze: Spot market, round 8 player, seed 2) | `Systems/TruckSystem.Drive`; `Audit10/YardFreezeTests` with `Fixtures/saves/v2.10.0-yard-freeze.json.gz` (fails on 2.9.0's simulation) | VERIFIED |
| A braking lorry keeps its one traffic mesh (the brake bit left out of a lorry's key); traffic meshes drop their CPU copy | `Game/TrafficModels.Get` | CODE-READ (smoke and save check pass) |
| Recordings: sim-cs (6 cases), views-cs (5), serviceAdvice-cs (7), saves-cs (3), harness-cs (1) re-recorded for the card prices; the peaks baseline's six "grown" runs; the guided career's service advice compared with the original without the two readings the call-out price moves | `Fixtures`, `tests/fixtures/peaks/baseline-hub.json`, `Fixture.SameBeforeHandover` | VERIFIED |
| Version 2.10.0 | `GameVersion.cs`, `ProjectSettings.asset` | VERIFIED |
| Round 2: the basic yard autopilot docks an outbound truck at the door its load is staged at (STAGED-DOOR) | `Systems/DockSystem.YardAutopilot`; `Audit10/StagedDoorTests` | VERIFIED: 24 extra seeds, grow revenue +3.4 %, late loads -31 % |
| Round 2: YT-1 no longer waits on a truck that stopped for it, is named by a truck it holds at its path's end, and waits by the staged door; a store order after the pallet is down is refused | `Systems/YardSystem`, `TruckSystem.Drive`, `Commands/ForkliftCommands` | VERIFIED: busy-yard test 4 -> 8 trucks helped |
| Round 2, taken out: a truck the deadlock breaker lets through again right after its pass goes through every vehicle in its way (3ee8f01), then the same but keeping its place in its queue (8b909a4); three trucks each in the way of both others locked the yard for good (Make it pay, seed 3) | `Systems/TruckSystem.PassThrough`; `Audit10/YardFreezeTests`; reverted in a15db95 | NOT SHIPPED: both freed the saved run, but over 360 play-outs left 12 and 13 runs with reputation under 50 against 6 without them |
| Round 2: the eve-of-audit notice; the scripted players prepare and hold off (CHAL-AUDIT) | `Accreditation.EVE_HOURS`, `AccreditationSystem.Watched`, `NetworkFeatures`, `Advisor`, the tools' players; `Audit10/AuditEveTests` | VERIFIED: growing players' Audit day stars 0-0.33 -> 1.17-1.33 |
| Round 2: spot work turns down what it would make late; the overflow store keeps the orders' stock, calls back before buying, and moves a truckload the racks can take (OVERFLOW-SPOT, -REORDER, -TRIP) | `Systems/SpotWork`, `DoorTimeline`, `OverflowStore`, `ReorderLevels`, `Gameplay8Views`, `HudGameplay8`; `Audit10/SpotInTimeTests`, `OverflowStoreRulesTests` | VERIFIED: round 8 player reputation 73.2 -> 76.6, store fees -45 % |
| Round 2: renewals +1 %, a warehouse $60/h and a distribution centre $140/h to run, a distribution centre's forklift $30/h, a hall of fame star 1.5 % of last month's revenue; a building from before sizes and the real books keep their costs (ECON-RUNAWAY) | `Config/Contracts`, `Warehouse`, `Balance`, `Business`, `Levels.StarPrize`, `BoardSystem`, `UpgradeCosts` | VERIFIED: cash on day 50 -25 to -30 % (4 seeds), levels 1-4 as before |
| Round 2: national levels 75k-780k XP with the old table kept for the carry (XP_CURVE 3); flagship contracts at level 9, the fourth offer at level 8 (ECON-XP, ECON-L9) | `Config/Levels`, `Contracts`, `Challenges`, `Goals`, `Handbook`; `LevelsTests` | VERIFIED |
| Round 2: the original game's recordings are read with its XP curve version (2) | `Fixture.Walk`, `HarnessTests.PrintWithoutShiftWait` | VERIFIED |
| Round 2 recordings: 78 comparisons for the staged door (928a69a); 23 for the economy (66965e0); the peaks baseline twice (b18d60f, ab6d778; the yard fix's b7d8c93 went out with it) | `Fixtures`, `tests/fixtures/peaks/baseline-hub.json` | VERIFIED |

### 22.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| Full suite | 1484 passed, 1 failed, 25 skipped; the failure (the guided career's service advice against the original) adjusted, its checks then 22 passed. With the yard fix: 1485 passed, 0 failed, 25 skipped; Audit10 10 passed | VERIFIED |
| `wareflow-sim acceptance` | 19/19 | VERIFIED |
| `wareflow-sim peaks` | gates pass; 30 of 36 runs identical, the six "grown" runs moved by the card prices (median reputation 89.7 → 89.9, net $83,131 → $82,965); re-recorded. The yard fix moves none of the 36 | VERIFIED |
| `wareflow-sim soak 30 --gate` | passed | VERIFIED |
| Challenge play-outs (360) | final RC against 2.9.0: game overs 2 → 0, belt jams 21 → 14, gate jams 0 → 0, reputation below 20 in 9 → 6 runs, stars 1.72 → 2.07; Audit day reputation 66.9 → 50.6 with stars level (the card prices; CHAL-AUDIT). The scan before the yard fix found the gate jam it removes; the fix changed 4 of 360 runs | VERIFIED |
| Built player 2.10.0 (c7879fe) | smoke 0 errors, save check 5 of 5; Ultra + DLSS whole on the RTX | VERIFIED |
| Bench, 2.9.0 against the RC | quiet PC, interleaved A B B A, 28 runs: Intel Low/Balanced/High within ±0.7 %, Ultra +9.5 to +10.4 %; RTX every preset +0.8 to +2.8 % | VERIFIED |
| Round 2: full suite | merged economy (4fc29c5): 36 comparisons failed, all recordings or the XP curve version; after 782bd07 and 66965e0 (the code that ships): 1497 passed, 0 failed, 25 skipped; with the yard fix (b7d8c93, 8b909a4): 1498 passed, 0 failed | VERIFIED |
| Round 2: acceptance, soak | 19/19; soak 30 gate passed (heap +0.1 MB, peak working set 67.6 MB) | VERIFIED |
| Round 2: peaks | staged door: gates failed (grow revenue −6.8 %, grown reputation 89.9 → 86.3), traced to different offers drawn; 24 unused seeds better on every median; re-recorded (b18d60f). Economy: gates passed, re-recorded (ab6d778). Yard fix: gates passed, 33 of 36 identical, re-recorded (b7d8c93), put back with the fix taken out | VERIFIED |
| Round 2: challenge play-outs (360) | the code that ships against the first RC: game overs 0 → 1, gate jams 0 → 1 (one run: the three-truck lock), belt jams 14 → 18, reputation below 50 in 37 → 6 runs, below 20 in 6 → 1, stars 2.07 → 2.23, reputation 77.9 → 85.5; Audit day 0.54 → 1.38 stars. With the yard fix: no game over from a lock, but reputation below 50 in 12 (first) and 13 (reworked) runs | VERIFIED |
| Round 2: bench | not run: no rendering code changed | NOT RUN |

Not run: a person playing; AMD GPUs; High with a temporal upscaler in rain (no picture: the smoke run has no rain).

### 22.4 Rollback

Revert the branch. No save field was added, so a save made by 2.10.0 opens in 2.9.0. A career at the national levels
opened in 2.9.0 may go up a level there (2.9.0 asks less XP and does not know XP curve 3); opened in 2.10.0 again, its XP
is carried once more from 2.9.0's table. Revert the recordings and the peaks baseline with the changes that moved them.

## 23. The yard's right of way, YARD-LOCK3 (2026-12-11/12, for 3.0)

On branch `claude/project-thread-4s97md` in `.worktrees\yard-3.0`, off main `0bb4e10` (2.10.0), local only. Asked for by
Andrew on 2026-12-11: fix YARD-LOCK3 at its cause, not by changing the deadlock breaker's timers, compare against 2.10.0
and both reverted fixes (section 22), and write a ranked roadmap for 3.0. The full report is
`briefs/yard-3.0/README.md`; the roadmap page is `briefs/yard-3.0/roadmap-3.0.html`.

### 23.1 How the work was done

1. Traced 585 passes (a truck driving through another under the deadlock breaker) in four play-outs on 2.10.0: the yard
   has no right of way, and the breaker is how it settles most conflicts, mostly at the gate and the staging bays.
2. Weighed the approaches (wider passes, booking stretches of lane ahead, routing round, right of way) and built right of
   way: local rules over the existing routes, every one reading only the saved state.
3. Measured with a scratch tool built against each code tree (2.10.0, `3ee8f01`+`8bd1eb1`, `8b909a4`, 3.0): the 360
   challenge play-outs (fifteen challenges, four scripted players, six seeds), 198 runs on unseen seeds, four 50-day
   careers per build, the peaks suite, and a timing control (2.10.0 with the scripted player's decisions 7 ticks later)
   wherever a result looked bad.
4. Re-recorded the C# game's own recordings, then the full suite, acceptance, soak and a headless Unity compile.

### 23.2 What changed

| Item | Where | Status |
| --- | --- | --- |
| Give way: a truck pulling out (door, staging bay, barrier, start of a reverse) holds short for one under way; one standing in the other's way goes first; otherwise first come, first served. Nobody gives way to a truck waiting on them | `Systems/YardRightOfWay.cs` (new), `Systems/TruckSystem.Drive`; `Yard30/YardRightOfWayTests` | VERIFIED |
| A lock is a ring of trucks each held by the next (`blockedBy`); the truck with the shortest clear way back reverses along its own route (at most 12 m), once for a given truck, and only if it can | `YardRightOfWay.BackUpNeeded`, `Back`, `StartBack` | VERIFIED |
| Never drive into another truck: each move checked against every body as rectangles square at the bumpers (2.10.0's round ends reached 1.3 m past a bumper); the straightening pull held back the same way | `YardRightOfWay.NewTouch`, `Clearance`; `TruckSystem.AdvanceChain` | VERIFIED |
| The gate's corner: the next truck waits on the road while the one at the barrier has nowhere to go; a leaving truck turns west while one stands in the entry mouth | `YardRightOfWay.GateHold`, `EastTurnBlocked`; `Layout/TruckRoutes.cs` | VERIFIED |
| Bounded last resorts: a lock nobody can back out of passes after 45 s, a parked truck in the way after 60 s, a line that never moves after 90 s | `YardRightOfWay` | VERIFIED |
| Saves: four optional truck fields (`yielding`, `backTo`, `backFor`, `backSince`), left out when empty | `Model/Vehicles.cs` | VERIFIED |
| The game view: a truck backing up shows as reversing (lamps, alarm, the driver's mirrors, springs, exhaust, road traffic's reading of it) | `Helpers.IsReversing`; `Game/GameAudioLife`, `WorldCabs`, `WorldEffects`, `WorldTraffic`, `WorldVehicleSignals`, `WorldVehicles` | compiles; not watched |
| Recordings | 11 of the 12 C# recordings re-recorded (`harness` came out identical) | VERIFIED |
| Peaks baseline | `tests/fixtures/peaks/baseline-hub.json` replaced, on Andrew's yes (2026-12-12), by the baseline recorded on this branch (also kept as `briefs/yard-3.0/peaks-baseline-3.0.json`); all 36 runs move, and it reproduces exactly at the branch tip | VERIFIED |

### 23.3 Validation

| Check | Result | Status |
| --- | --- | --- |
| 360 play-outs, all four builds | passes 33,103 / 31,653 / 32,151 / 441 (2.10.0, fix A, fix B, 3.0); deep overlap 110.0 / 107.5 / 103.2 / 4.3 game hours; runs under reputation 50: 6 / 12 / 13 / 10; 3.0 against 2.10.0: reputation -0.31 +/- 1.62, shipments -0.1 % (+/- 1.0 %), stars -0.01 +/- 0.04; every per-challenge interval includes zero | VERIFIED |
| 198 unseen runs | passes 26,102 -> 358; overlap as boxes 125.8 -> 5.8 game hours; runs under reputation 50: 8 -> 3; game overs 1 -> 0; reputation +1.43 +/- 2.34; shipments -0.7 % | VERIFIED |
| A second lock on an unseen seed | Peak rush, round 7 player, seed 9001: 2.10.0 jams its gate, 2,749 passes, game over at reputation 46.8; 3.0 three stars, reputation 81.6, 4 passes | VERIFIED |
| 50-day careers, 4 seeds each | no stuck yard in either build; each build lost one career (2.10.0 seed 99, 3.0 seed 7, the latter a hub stall with a clear yard) | VERIFIED |
| Peaks suite against the 2.10.0 baseline | 7 gates fail (grown, regional10, regional4, grow-reload); 2.10.0 with only its player's timing moved fails the same gates; on 24 seeds 3.0 is level (regional10 -1.5 +/- 7.4, grown -2.3 +/- 2.4, regional4 -0.8 +/- 2.6); reloads identical | VERIFIED |
| Full suite (`2d31f32`) | 1501 passed, 25 skipped, 0 failed of 1526 (31 min); `Yard30` again on the final code | VERIFIED |
| `ALockNoBackUpUndoesStillEnds` | fails on `6ffa8cb`, passes after | VERIFIED |
| `TheUnseenDockLaneLockClears` (the seed-9001 run from 2.10.0's save at day 15 00:00) | in 3.0 both leaving trucks are off the site within the game hour, no pass, no overlap; the 2.10.0 build played on from the same save still has them in each other's way at 02:00 | VERIFIED |
| Acceptance, `soak 30 --gate` | 19/19; passed | VERIFIED |
| Cost, Peak rush save with 15 trucks | whole tick 55.8-56.3 us against 53.4-55.4 (noise); garbage 74.8 -> 65.4 KB a tick | VERIFIED |
| Unity 6000.6.12f1 headless import and compile | `WareFlow.Game.dll` built, no errors; the four settings files it rewrote were reverted | VERIFIED |

Found, not fixed: a hub can stall late in a career with every sort lane full and its forklifts idle (the 3.0 seed-7
career, saved at day 32 in `briefs/yard-3.0/`); the peaks gates, at six seeds and 3 points, cannot tell a change from a
timing nudge. Both are in the 3.0 roadmap (HUB-STALL, PEAKS-GATE).

Not run: a truck backing up watched in the game; a player build or a frame-rate bench of this branch; play by hand.

### 23.4 Rollback

Revert the commits (`git revert` of the branch's commits on top of `0bb4e10`). A 3.0 save opened in 2.10.0 drops the four
truck fields and plays on; the trucks decide again. Revert the recordings with the code.
