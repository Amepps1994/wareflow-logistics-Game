# After 2.2.0, phase 3: Steam-ready build (9 November 2026)

The third of the three phases in the [build plan](plan.md) ("All three, in that order"; phase 1 is in
[README.md](README.md), phase 2 is in its own thread). A Steam copy of the game that can be built, checked and staged
for SteamPipe, and the tools to support it, with **no Steamworks code, nothing uploaded and nothing published**. No
file under `Sim/Systems` or `Sim/Commands` changed, the save format is the same, and the GitHub copy plays and updates
as 2.2.0 does. Built on Andrew's PC in `.worktrees\next-2.3`, branch `claude/project-thread-bn7eyw`. Nothing is
pushed.

## What changed

1. **A Steam copy of the game** (`09-steam-settings.jpg`). WareFlow → Build Steam player (`BuildTools.Steam`) builds
   into `unity/Build/WareFlow-Steam` with a compile-time switch (`Game/BuildChannel.cs`) that only that build gets. The
   Steam copy never asks GitHub for updates and Settings has no Check for updates line; Steam keeps it up to date. The
   GitHub copy (`BuildTools.Windows`) is as before. Every player now carries a build stamp,
   `WareFlow_Data/build-info.json`: the version, the commit it was built from, whether C# had uncommitted changes, the
   time and the Unity version.
2. **The save folder is pinned** (`Game/DataFolder.cs`). Saves, settings, the profile and the window's place stay in
   `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow` whatever company or product name the game is given later (a
   publisher's name for Steam would otherwise have moved the folder and every career would have seemed gone). Today
   it is the same folder to the character, so nothing moves. The GitHub and Steam copies share it, so a career carries
   over from one to the other.
3. **A checked Steam depot and the SteamPipe scripts** (`unity/Steam`, PowerShell 7). `steam-depot.ps1` copies the
   Steam player's own files into `unity/Build/Steam/depot` and writes a manifest beside it (every file's size and
   SHA-256, the version, the commit and the build stamp). `steam-validate.ps1` runs 16 checks: only the player's own
   files, the Steam build and not the GitHub one (read from the game's DLL), not a development build, the credits and
   licences, nothing that must never ship (keys, Steam login files, `steam_appid.txt`, saves, logs, debug symbols and
   more), the size, a 64-bit exe from the project's Unity version. `steampipe-scripts.ps1` fills the existing
   `steam/steamworks-templates` into SteamPipe scripts and prints the steamcmd command for you to run. It refuses
   placeholder IDs, Valve's example App 480, the default branch and a branch without `-Upload` before it reads or
   writes anything. A real upload (`-Upload`) also needs a clean Git tree, a depot staged from that commit and a player
   built from committed code that has not changed since; the build on Steam is named after the commit it was built
   from. The scripts never upload, never log in to Steam and never run steamcmd themselves.
4. **Save a problem report** (`11-problem-report.jpg`). Settings → Advanced → Save a report zips the game's logs (this
   run and the last), the version, the copy, the build's commit, Unity, the computer's system and graphics card, the
   settings, a list of the saves folder and Unity's recent crash log into a file you pick. The career's save goes in
   only if you turn on "Saved game in the report". Nothing is sent anywhere. In the logs, the lists and the report text,
   your user folder, the temp folder and your Windows user name are written as `%USERPROFILE%`, `%TEMP%` and
   `%USERNAME%`; a saved game, if you add one, goes in exactly as the game saved it (it holds no folders). When the last
   run never quit, the title screen says so (as a crash when its log ends in Unity's crash report) with Save a report
   and Not now.
5. **Hide the HUD for screenshots** (`10-hide-hud.jpg`). **X** (movable in Settings → Controls) hides the whole HUD
   while nothing needs it. A small note says "HUD hidden · X or Esc shows it" and fades after a few seconds. The HUD
   comes back on its own when something needs you: a new decision, or a dialog such as game over (the day report's card
   only when Pause while reading is on). The shortcuts that open something on the HUD bring it back before they act.
6. **A save-and-reload check of the real player.** `WareFlow.exe -wareflowSaveCheck -wareflowSaveDir <new folder>`
   plays a new career from a fixed seed to five points (09:00, Riverside opened, the afternoon rush, Riverside on
   screen, just past midnight). At each it saves, reloads as Continue does, saves again and compares, then exits 1 on
   any difference or logged error. It never touches your saves: it refuses a folder that already has save slots.
7. **One set of bookkeeping checks, also in the game** (`12-bookkeeping-checks.jpg`). The two copies of the invariant
   checks (the tools' and the tests') that had drifted apart are one file now, `Sim/Simulation/Invariants.cs`, with
   the tests' messages word for word. With developer tools on, the game runs them every 3 seconds and the debug panel
   shows a bookkeeping row: "all in order" in green, or in red the number of problems, up to five of them listed and
   the first one seen with its site, day and time; once they clear, the row turns amber and says "in order now".
8. **Soak gate.** `wareflow-sim soak <minutes> --gate` exits 1 on stuck work, a stuck yard, an invariant violation or
   game over, and prints a memory line (heap at start and end, peak, allocations, collections, working set);
   `--max-growth-mb=N` also fails a run whose heap grows more than N MB. Without `--gate` the tool prints exactly what
   the original did. A misspelt flag, too many arguments or a gated run with no minutes to run are refused.
9. **docs/steam rewritten for the Unity game.** A new [docs/steam/README.md](../../docs/steam/README.md) says what each
   page is for and marks the parts from the 1.x Electron game. The build and QA, Steamworks setup and release pages
   follow the Unity Steam player and the scripts above. The store draft now says 18 goals, 2.x and about 103 MB;
   system requirements stay TBD until a busy-site bench, and the store text waits for your approval.

## How it was checked

- **Simulation suite** (`unity/Sim/test.ps1`): **1051 passed, 0 failed**, 23 skipped (10 fixture recorders, and 13 tests from the 1.x game whose subject is its old React screens or 3D
  renderer), of 1074, in 28 minutes, on the review fixes (`c0fc573`; `e715a5d` after it changes only a script, re-checked by the self-test and the script tests). 974 at the end of phase 1; the new tests cover the
  Steam build switch and the pinned folder, the depot and SteamPipe scripts, problem reports (redaction included),
  hide-HUD, the save comparison, the in-game bookkeeping watch, the soak gate and the Steam docs.
- **`wareflow-sim acceptance`**: 19/19.
- **`wareflow-sim peaks`** against `tests/fixtures/peaks/baseline-hub.json`: gates pass, and all 426 values (gates, summaries, 36 runs) equal the baseline.
- **Steam scripts self-test** (`unity/Steam/steam-selftest.ps1`, on stand-in players): 111 of 111 cases pass.
- **Unity 6000.6.8f1**: the game code compiles with 0 warnings and 0 errors; both players build (103 MB each).
  `-wareflowSmoke` writes its picture with 0 errors logged in both.
- **The real Steam depot** staged from the final player: 191 files, 103.2 MB; 15 of the 16 checks pass and the 16th,
  code signing, gives only a warning (the exe is not code-signed, which Steam does not need). The SteamPipe scripts were written for made-up IDs as a preview
  and as an upload to a beta branch. The upload gate passed the player built at `c0fc573` and refused each wrong case
  tried: no build stamp, built with uncommitted C#, a commit this repository lacks, a commit off this branch, and a
  player whose game code has changed since (`ab6ab63`, `80ca2c3`).
- **Save check** in the Steam player: 5 of 5 points saved, reloaded and saved again identically, 0 errors logged.
- **Problem report**: the zip from the HudShot run has README, report, the log, settings, the saves list and the save
  when asked; the Windows user name appears 0 times in it (the earlier build's log named it 4 times).
- **Soak gate**: a gated 5-minute run passes with its memory line; `30min --gate`, `-gate`, a pasted dash, 6
  positionals, `0 --gate`, `-5 --gate` and `--max-growth-mb` without `--gate` are all refused.
- **An independent review** of the whole phase (one reviewer per item, a skeptic per finding): 8 findings confirmed
  (the user name in crash logs, the upload gate trusting the staging commit rather than the build's, two soak argument
  holes, four doc errors), all fixed in `1481f4a` and `c0fc573`. Re-checking them turned up one more (the manifest wrote
  the build time as 11/09/2026 13:05:49), fixed in `e715a5d`.

## Pictures

| Picture | What it shows |
| --- | --- |
| `09-steam-settings.jpg` | Settings → Game in the GitHub copy (with Check for updates) and the Steam copy (without) |
| `10-hide-hud.jpg` | The same moment with the HUD shown and hidden with X |
| `11-problem-report.jpg` | The title screen's notice after a crash, and Settings → Advanced → Save a report |
| `12-bookkeeping-checks.jpg` | The debug panel's bookkeeping row: all in order, then three planted faults named |

## Commits

`ab6ab63` the Steam-ready build (all eight items), `1481f4a` the review's code fixes, `c0fc573` the docs, `e715a5d` the
manifest's build time, then this report.

## For Andrew (left alone, as the plan said)

- **The old 1.x `windows.yml` workflow** ran on every merge to main and failed on every 2.x tag (it builds the
  Electron game). Fixed after this report on Andrew's "Fix this for me": it now runs only on Run workflow and on pull
  requests that touch the Electron files, and its Publish refuses a version older than the latest release.
- **Store art and achievement icons**: none made; they wait for your call on art.
- **Steamworks**: the App ID and depot ID, the beta branch and the first upload (you run steamcmd), Steam Cloud and
  achievements all need the App ID first. [docs/steam/steamworks-setup.md](../../docs/steam/steamworks-setup.md) has
  the steps.
- **Unity's hardware statistics** setting in Player Settings is left as it is; worth deciding before a Steam release.

## Left open

- Not tried by a person: the problem report from a real crash, X while playing, the Steam copy installed by Steam.
- The exe is not code-signed (a warning only; Steam does not need it).
- Phase 2 (Late-career depth) is in its own thread and will be merged onto this branch there.
