# WareFlow after 2.2.0: build plan (Clear and safe, Late-career depth, Steam-ready build)

Andrew chose "All three, in that order" on 2026-11-08 (14:51 UTC), paused it (14:52) and wrote "continue" (21:19 UTC).
Built on Andrew's PC in `.worktrees\next-2.3`, branch `claude/project-thread-bn7eyw` off main 80ca2c3 (2.2.0).
A report goes to the thread after each phase. Nothing is pushed, no PR, tag or release until Andrew types the word.

Every item below was checked against main 80ca2c3 (2.2.0). Line numbers are from that commit.

## Ground rules (Andrew's standing rules)

- Work in a NEW worktree off origin/main (80ca2c3), e.g. `.worktrees\next-2.3`, on its own new branch. Leave the main
  checkout folder and every other worktree alone.
- Never touch `C:\Games\WareFlow`. Don't install over the copy at `D:\Games\WareFlow` without Andrew's yes.
- Shell: PowerShell 7.6.9 (`pwsh`). If `$PSVersionTable.PSVersion` is anything else, say so in the thread instead of
  carrying on. Use `npm.cmd` / `npx.cmd`; never change the execution policy.
- No push, PR, tag or release without Andrew's own typed word in the thread. Andrew clicks every merge.
- Keep the version at 2.2.0; the bump comes with a publish, on his word.
- Saves: same JSON format; any new field is optional, so 2.2.0 careers and 1.x exports still load.
- Simulation changes (D-PARITY b): one change at a time, each in its own commit, re-recording only the fixtures it
  moves from C#, in a separate reviewed commit. Re-record the peaks baseline per change and report before/after.
- Art stays procedural and built in code (D-ART a). Scope stays the pallet-level 3PL / parcel-hub loop (D-SCOPE).
- Don't permanently delete any data; give Andrew the command instead.
- Checks at the end of each phase: `dotnet test` for unity/Sim, acceptance 19/19, peaks (baseline unchanged for
  phase 1), a Windows player build (Unity 6000.6.8f1) plus `-wareflowSmoke` (and from phase 3 on `-wareflowSaveCheck
  -wareflowSaveDir <new folder>`, phase 3 item 6), and HudShot before/after pictures of every HUD change.
- Steam work (phase 3) may run beside phases 1 and 2 on the same branch in its own commits.

## Phase 1: Clear and safe (no change to how the game plays)

1. Honest wait text for a stuck docked truck (WAIT-1). `Sim/UiModel/Waiting.cs` DockWait (216-268) falls through to
   "Waiting for a forklift: {free} forklifts are free and on the way" (252-265) when no pending job has `heldBy` or
   `blockedReason`. Work out in UiModel why the job cannot start and name the job and the fix. Do not add new
   `blockedReason` values in TaskSystem. Pinned by ViewTests.cs:75, Ported/WaitingTests.cs:256-280, LaneWaitsTests,
   BriefScenarioTests: re-record only the changed cases, in their own commit.
2. Finances that add up (FIN-1). `Game/HudPages3.cs` FinancesSection (1362-1390) computes net from revenue, costs and
   penalties. `Helpers.Spend` (Sim/Simulation/Helpers.cs:455-470) counts only cost and fee kinds, so
   `LedgerKind.purchase` (OperationsCommands.cs:93, :426, :523; CreateInitialState.cs:688) and daily-target and goal
   rewards (Network.cs:387-388, 496-497) bypass today's totals. Show purchases and rewards as their own lines, a
   margin %, and penalties at risk on late-running shipments; state the ledger's 80-line cap (Helpers.cs:413). Use new
   HUD-side helpers; leave the views compared with the 1.x outputs as they are.
3. Confirm before Turn away, Dispatch part-loaded and Send away unfinished. Truck panel (HudSelectionTrucks.cs:165-188,
   RunYardOrder 451-455) and right-click menu (HudContextMenu.cs:640-664) run `DepartTruck` at once. Copy the two-step
   pattern of confirmCancel (HudPages2.cs:321-334); the confirm state must survive the 0.4 s panel rebuild.
4. Open the last day report again. WatchDayReport/CloseReport (HudOverlays.cs:936-957) drop it for good; it is built
   from saved data (`DayReports.DayReportOf(states, day)`, :974). Add a way back (Performance or Overview, plus a
   rebindable key).
5. Guided shift and help wording. TutorialCopy.cs never mentions pause and speed (Space, 1-4), Needs attention, or the
   day report at midnight. Add points at the END of cards (FirstShiftDoorTests.cs:164 pins points[1];
   Ported/TutorialTests.cs:407-415 pins the roof wording); use bound keys through the copy view as roofKey/opsKey do.
   The help paragraph (HudOverlays.cs:568) should name all eight tabs (Goals and Dock schedule are missing).
6. The two guided-shift edges left open in 2.2.0. `DelayViews.CauseAdvice` (DelayViews.cs:197) returns
   TutorialAssignAdvice ("the guided shift holds the yard autopilot") whenever the shift is active and not handed
   over, even from the load step on, where DockSystem.YardAutopilot (:449) and AutopilotHint (TutorialContext.cs:171-188)
   have stopped holding it. `TutorialContext.MovedOnByTheAutopilot` (198-204) tests only `!t.manual`, so the camera
   jumps for a truck the player staged themselves.
7. Pause while reading covers more. HudAccess.cs:25 counts only help and Settings. Add the Goals tab, the day report and
   the guided shift's reading cards (the hand-over fires after 30 game minutes, EconomySystem.cs:326, :718, which is 3
   real minutes at 1x).
8. A key for every tab. Keybinds.SHORTCUTS (HudControls.cs:38-52) has page keys only for Goals (G), page toggle (V) and
   Dock schedule (B); dispatch in HudKeys.cs:206-213. Free keys: j k m p t u x y z 5 6 7 9 0 (RESERVED at
   HudControls.cs:62). The help lists SHORTCUTS automatically.

## Phase 2: Late-career depth (simulation changes, one reviewed change at a time)

1. Reputation that survives a bad evening. REPUTATION in Sim/Config/Balance.cs (130-143): late = -3 flat, onTime 1.1
   with headroom 25; lateness is yes/no (ShipmentSystem.cs:207); clamp only at 0-100 (Helpers.AdjustReputation,
   Helpers.cs:511); one reputation for every site (Network.cs). Rule Andrew took (the recommended one): grade lateness
   by how late (a little late costs less, long lateness the full -3) and cap the loss per site per game hour. Tune on
   the peaks suite: grow seed 99 went 85.7 to 13.1 in one evening; regional10 collapses 6/6 with reputation median
   3.3. Note the peaks bot runs decide=false, so every rush card defaults to decline (-1.5 each). Report before/after.
2. Goals after the top level. 18 goals in 3 chapters (Sim/Config/Goals.cs:104, 141-158); then Network.cs:498 says
   "Every goal is done" and HudTopBar.cs:711 "Top level". Add late-career goals on the same card (not a chapter
   campaign); don't duplicate achievements ship-5000, golden-week, safe-site, perfect-day (Achievements.cs:162-193).
3. A bigger, graded peak season each year. Peak.cs:38-49 constants (1.6 parcels, 1.2 goods, 1.15 pay); 84-day year;
   Progress.peak holds only reportedYear (Company.cs:251); the report is a notice (Network.cs:346-354). Each year a
   little heavier, with a grade and a best to beat, in optional save fields.
4. Incident cards that scale with the site. Rush order 2-4 pallets (EventSystem.cs:181), surge 2-3 loads (:307),
   reroute a fixed $400 (:228, :419), fixed repair/recount/repack costs (Balance.cs:125-126, 171-185). Scale with the
   site's size or booked volume so paying is not always right late in a career.
5. Opt-in rescue loan, off by default (already approved). Game over once cash < CREDIT_LIMIT -15000
   (EconomySystem.cs:177-181, Balance.cs:22). Terms Andrew took (the recommended ones): a Settings switch, off by
   default; offered once per career the first time cash crosses the credit line; enough to get back above zero; repaid
   from each day's takings. Optional save field; careers without it play as before.

## Phase 3: Steam-ready build (no Steamworks code, nothing uploaded or published)

1. A Steam build channel. A separate build (e.g. WareFlow > Build Steam player) with the GitHub update check off and
   hidden (Hud.cs:109; GameSettings.cs:77 default true; Game/UpdateCheck.cs). The GitHub build stays as it is.
2. Pin the save folder. Saves and window state live under `Application.persistentDataPath`
   (LocalLow\<company>\<product>), and company = GameVersion.Company "WareFlow" (BuildTools.cs:75, GameRunner.cs:82,
   WindowState.cs:74, WareFlow.nsi:16 and :42). Pin the folder to today's path whatever the publisher name becomes,
   with a test.
3. A checked Steam depot folder and upload scripts. Port the checks of scripts/steam-validate.mjs and
   scripts/steampipe-scripts.mjs (1.x/Electron only) to pwsh for the Unity Steam build; reuse the
   steam/steamworks-templates VDFs; refuse placeholders, App 480 and the default branch. Nothing is uploaded.
4. "Save a problem report" in Settings, and a notice after a crash. Zip Player.log (and Player-prev.log), the version,
   the commit, SystemInfo, settings and, only if the player ticks it, the current save, into a file the player picks.
   Local only; nothing is sent.
5. A hide-HUD key for screenshots (new SHORTCUTS entry).
6. A save-and-reload check in the real player. Extend `-wareflowSmoke` or LeakCheck: save to a slot under
   `-wareflowSaveDir`, reload, compare the state, exit 1 on a difference or a logged error.
7. Bookkeeping checks in the game. Merge the two drifted copies (Tools/Lib/Invariants.cs and Tests/Ported/Invariants.cs)
   into WareFlow.Sim, keep InvariantsTests' messages, run them in the game when developer tools are on and show
   violations in the debug panel.
8. Soak gate. Tools/Commands/Soak.cs:114 always returns 0: add `--gate` (exit 1 on stuck work, invariant violations,
   game over) and a managed-memory reading.
9. Docs. Rewrite docs/steam for the Unity game (mark what is Electron-era), and correct the store draft (18 goals, 2.x,
   about 103 MB). Leave system requirements TBD until a busy-site bench. Andrew approves store text later.
10. Leave alone and list in the report for Andrew: the old 1.x windows.yml (runs on every merge, fails on every 2.x
    tag; changing it needs his OK), store art, achievement icons, Steamworks and Cloud (need the App ID).

## Report

At the end of each phase post a short report: what changed, tests and checks with numbers, peaks before/after for
each simulation change, pictures (saved under briefs/next-2.3/ and described), anything left open. Update
docs/unity/improvement-backlog.md and implementation-log.md as earlier passes did. After all three, ask Andrew whether
to push.
