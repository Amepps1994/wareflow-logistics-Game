# WareFlow (Unity) implementation log

Stage 1 of the 2026-11-06 master brief, on branch `claude/project-thread-5sd3tn` in `.worktrees/brief-2.1` (from main
`9c16f93`). Nothing has been pushed. Evidence labels: **VERIFIED** (run and observed), **CODE REVIEWED** (read, and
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
