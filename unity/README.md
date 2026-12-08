# WareFlow in Unity

The game moving from Electron, Three.js and TypeScript (`src/`) to Unity 6. The plan, what carries over and the order
of work are in the port plan (a Claude Doc shared in the project). This folder holds:

| Path | What it is |
| --- | --- |
| `WareFlow/` | The Unity 6 project (6000.6.12f1, Universal Render Pipeline, Input System), made from the 3D URP template |
| `WareFlow/Assets/WareFlow/Sim/` | The simulation in C#: a translation of `src/game` (model, config, data, layout, systems, commands, network, saves). Assembly `WareFlow.Sim`, no engine references, C# 9 |
| `WareFlow/Assets/WareFlow/Game/` | The Unity side: the world view, camera, HUD and title screen (UI Toolkit), sound, settings, the game runner and its save slots, the desktop window; Steam to come |
| `WareFlow/Assets/WareFlow/Scenes/WareFlow.unity` | The game's scene (build scene 0) |
| `Sim/WareFlow.Sim/` | The same simulation sources compiled as a .NET library (netstandard2.1), so tests and tools run without the editor |
| `Sim/WareFlow.Sim.Tests/` | xUnit tests. `Fixtures/*.json.gz` are what the TypeScript game computes, for the port to be checked against |
| `Sim/WareFlow.Sim.Tools/` | The headless tools (`wareflow-sim`): the original `scripts/*.ts` (acceptance, peaks, soak, career, workload, door-queue, traffic) and a state trace against the TypeScript game; see below |
| `Sim/Dump/` | The scripts that write the fixtures from the TypeScript sources, and the trace's TypeScript side (`trace-dump.ts`) |
| `Installer/` | The Windows installer: `WareFlow.nsi`, its icon and `build-installer.ps1`, which builds it from the player |
| `Steam/` | The Steam depot (PowerShell 7): `steam-depot.ps1` stages and checks the depot folder, `steam-validate.ps1` checks one, `steampipe-scripts.ps1` writes the SteamPipe scripts, `steam-selftest.ps1` tests them; see The Steam depot below |

## Playing it in the editor

Open `unity/WareFlow` in Unity 6000.6.12f1 (Unity Hub → Add), open `Assets/WareFlow/Scenes/WareFlow.unity` and press
Play. The title screen opens over a live world: Continue, New game (with the guided first shift) or Quick start, the
three save slots (load, export, delete), Import a save, Settings and Quit. Untick **Show Title** on the WareFlow
object's Game Runner to go straight into a game (slot 1 if it holds a career; tick **Unit** for a new career's unit).

- Space pauses and resumes; the top row's 1, 2, 3 and 4 set 1×, 2×, 4× and 8× by where the keys sit (as in the
  original game), and the number pad's 1, 2, 4 and 8 the speed they name.
- Left-drag pans the camera, middle-drag turns it (snapping to the nearest 90° step on release) and the wheel zooms
  towards the pointer; W A S D and the arrow keys pan and Q and E turn it 90° (all by where the keys sit), + and −
  zoom. With Edge scrolling on (Settings → World) a pointer resting at the window's edge pans too. On a touchscreen
  one or two fingers pan, a pinch zooms and a two-finger twist turns.
- Click a truck, forklift, person, pallet, dock, slot or the warehouse for its panel and orders (dock assignment,
  hold, priority, staging, send away; charge, automatic work, service; door repair, direction and conveyor); a double
  click also focuses the camera on it. Right-click (or a long press) opens the orders menu for what is under the
  pointer: the selected unit's orders aimed there (a truck to a dock, a staging bay or the gate; a forklift to a
  pallet, a slot, a dock, a docked truck, a charger or the floor), then that thing's own actions. Turning a truck away,
  dispatching it part-loaded or sending a delivery away unfinished asks first: the button (or the menu's row) turns into
  Confirm …, a second press within four seconds sends it, and Escape takes it back.
- Decisions come up as cards at the top of the left column, with their options and timer.
- The career on screen is saved to its slot every 30 seconds of play, on Main menu (the account menu under the
  profile badge, top right) and on quitting
  (`%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves\slot1.json` … `slot3.json`; the save format is the original
  game's, field for field, so a save exported from the original imports here). Settings live beside them in
  `settings.json`, and the window's size and place in `window-state.json`. `-wareflowSaveDir <folder>` on the command
  line uses another folder (checks). The folder is pinned (`Game/DataFolder.cs`): it stays `LocalLow\WareFlow\WareFlow`
  whatever company or product name Player Settings carry later, and the GitHub and Steam copies share it; only Unity's
  own `Player.log` follows the names (`Application.consoleLogPath`). Each save keeps the one before it as
  `slotN.json.bak`, and a deleted career is kept as `slotN.json.deleted`. A slot that cannot be read says so on the
  title screen (or that a newer version of WareFlow wrote it), can still be exported as it is, and offers Restore the
  backup when its `.bak` loads: the backup takes its place and the file that could not be read is kept beside it as
  `slotN.json.unreadable`.
- Each tab has a key, again to close it: M Overview, J Contracts, K Stock, T Staff, U Upgrades, P Performance, G Goals
  and B the Dock schedule.
- The day report's card closes with its ×; the Performance tab's Day N report button (at the top of the tab) or Y
  (again to close) opens the newest one again, and a row of Previous days opens that day's. It is built from the day
  records the save keeps (14 days a site), so it also works after a load and with Settings' Day report off. Before the
  first midnight the button is off and says when the first comes.
- F11 or Alt+Enter switch fullscreen in a built player (Settings → Display → Fullscreen too).
- X hides the whole HUD for a screenshot while the world goes on; a note at the top says for three seconds how to bring
  it back. X again or Esc shows it, and so do a decision coming up, the game stopping for a page with Pause while
  reading on, a dialog, the orders menu (a right-click) and the keys that open a page, the labels, search or the help.
  The camera's keys, Tab, Space and the speed keys work with it hidden, a click still selects, and nothing moves when
  it comes back. Nothing about it is saved: each launch starts with the HUD shown.
- / puts the cursor in the search box (trucks, forklifts, people, pallets, docks, sites). Settings → Controls (on the
  title screen, or from the top bar's gear over a game) moves any single-key shortcut to another key (Esc gives up);
  the help (H) lists the mouse, touch and keyboard controls, with the keys as bound.
- The player's profile (name, job title, badge colour) is kept in `saves/profile.json`, beside the slots and never
  inside a save. Replay the guided shift (account menu) starts a practice run that saves nothing; Back to my career
  returns to the career as it was left.
- Developer tools (Settings → Advanced) are offered in the editor and in a player started with `-wareflowDevTools`
  (or the original's `--dev-tools`): the backtick key then opens the debug panel. A career changed with it is marked
  on its saved game. With them on, the game also runs its bookkeeping checks (lane locks, pallet places, jobs,
  chargers and numbers: `Sim/Simulation/Invariants.cs`, the same checks as the tests and the headless tools) on every
  open site every 3 seconds of real time, panel open or not, and the panel's bookkeeping row shows what they found;
  the first problem also goes to Player.log as a warning. The checks only read the game and do not mark the career.
- Settings → Advanced → **Problem report**: Save a report zips this run's log and the one before (`Player.log` and
  `Player-prev.log` in `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow`, wherever `Application.consoleLogPath` puts
  them; `Editor.log` in the editor), `report.txt` (the version, the GitHub or Steam copy, the build's commit from
  `build-info.json`, Unity, the operating system, processor, memory, graphics card and API, display, quality and the
  career on screen), `settings.json`, a list of the saves folder, Unity's `error.log` from the newest crash folder of
  the last two weeks (`%TEMP%\WareFlow\WareFlow\Crashes`) and, only with **Saved game in the report** on (off each
  time Settings opens), the career's `slotN.json` as it is, into a `.zip` picked in Windows' Save As. In the texts the
  user's folder is written `%USERPROFILE%` and the temp folder `%TEMP%`; the computer's name, Unity's device id and
  the profile stay out. Nothing is sent (`Game/ProblemReport.cs`, `Game/ProblemReporter.cs`).
- Settings → Accessibility: High contrast (darker ink and lines, solid panels, a ring round the control in use, bolder
  selection brackets; from the next start), Camera speed (0.5× to 2× for the keys, the edges, the wheel and the middle
  button) and Pause while reading (the help, Settings over the game, the Goals tab, the day report and the guided
  shift's cards with nothing to do in the yard stop the clock; a pause or a speed the player set stands). Interface size (Display) goes to 150 %, as far as the window has room for a 1280 × 720 HUD; Reduced
  motion (World) also stills the selection, the pins, the counting figures and the notices' timer bars; Sound has a
  level for each kind of sound. All are off or at the game's own values unless the player changes them.

## Building the Windows player

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe" -batchmode -quit -projectPath unity/WareFlow `
  -executeMethod WareFlow.Game.EditorTools.BuildTools.Windows
```

(or WareFlow > Build Windows player in the editor) builds `unity/Build/WareFlow/WareFlow.exe` with its credits and licences
beside it. `WareFlow.exe -wareflowSmoke -wareflowShot shot.png` checks a build: a new game that never touches the saves,
the screen written to the picture after ten seconds, then it quits; `-wareflowSaveCheck -wareflowSaveDir <new folder>`
checks that it loads back what it saves (The save check, below). Nothing signs or publishes the build;
`unity/Installer/build-installer.ps1` packs it into an installer (below). The GitHub copy only checks for a newer
release at launch and links to it (`Game/UpdateCheck.cs`).

**The Steam player.** WareFlow > Build Steam player (or `-executeMethod WareFlow.Game.EditorTools.BuildTools.Steam`,
with `-buildOut <folder>` for another folder) builds the same game into `unity/Build/WareFlow-Steam`, compiled with the
scripting define `WAREFLOW_STEAM` for that build alone (`Game/BuildChannel.cs`). Steam keeps that copy up to date, so
it never asks GitHub for a newer release and Settings → Game has no Check for updates line; its log says "the Steam
copy". Nothing is written into Player Settings, so the editor and the GitHub build are as before, and the Steam build
refuses `unity/Build/WareFlow`, which the installer packs. It holds no Steamworks code and nothing uploads it. Both
copies use the same saves folder and the same one-copy-at-a-time lock. In the editor, `-wareflowAsSteam` on Unity's
command line plays the Steam copy (for HudShot: `-shotSelect settings:GAME` opens Settings at its Game group).

Before every build `Editor/BuildTools.cs` writes the game's identity into Player Settings, so the project settings
need no hand edits: the product **WareFlow**, the company **WareFlow** (the original's `package.json` author; the
saves folder does not follow it: see above), the version from `Game/GameVersion.cs` (**2.0.0**: the Unity game follows
the original's 1.x) and the WareFlow icon, `Resources/AppIcon.png` (a copy of the original's `desktop/icon.png`,
imported uncompressed for every icon size). It also leaves fullscreen switching and the single copy to the game itself
(Unity's own Alt+Enter and Force Single Instance are off). The exe's file properties still show Unity's engine version:
Unity writes no product version there, and the installer and Settings → Apps carry 2.0.0 instead.

After a build it copies the credits and licences beside the exe: `SOUND-CREDITS.md` (from `Resources/Audio/CREDITS.md`),
the fonts' `OFL.txt` (from `Resources/Fonts`) and `THIRD-PARTY-NOTICES.txt` (from `Game/Editor`: what else the player
contains, Newtonsoft.Json, Unity's runtime and its packages, with the licence of each and the packages' own notices in
full). A build that cannot copy one of them fails. When a package changes version or another one comes into the
player, update the notices: `ShippedNoticesTests` fails until they name each package at the version
`Packages/packages-lock.json` locks. Each one's record is in `docs/steam/asset-license-inventory.csv`.

It also writes `WareFlow_Data/build-info.json`: the version, git's commit (`rev-parse --short=12 HEAD`), whether C#
under `Assets` had changes not yet committed, the time and the Unity version, which problem reports read back. Without
git on the PATH the stamp says the commit is unknown; the build does not fail over it. The installer packs it with
`WareFlow_Data`, so its file list does not change.

## The desktop game

What the original's Electron shell (`desktop/main.mjs`) did for the window, the Windows player does in
`Game/WindowState.cs`, `Game/SingleInstance.cs` and `Game/WinWindow.cs` (user32 calls; none of it runs in the editor,
in batch mode or in a `-wareflowSmoke` check):

- **One copy at a time.** The first copy holds the mutex `Local\WareFlow.Game`; starting the game again brings its
  window forward (restored if it was minimised) and the new copy quits before it shows anything, without saving. As the
  original's lock belonged to its data folder, a copy started with its own `-wareflowSaveDir` runs beside it.
- **The window as it was left.** The first launch opens maximised; after that the window comes back with its size and
  place (pulled onto the display it lands on, and only if its title bar would be on a connected display), maximised or
  not, and fullscreen or not. That is `window-state.json` beside `settings.json`, written when the game quits (and when
  it is minimised). The title bar says *WareFlow: Logistics Command*.
- **Fullscreen.** F11 or Alt+Enter switch it, and so does **Fullscreen** under Settings → Display ("F11 or Alt+Enter
  also switch it."): a borderless window over the whole display the game is on, at its resolution; leaving it puts
  the window back where it was.
- **Minimised, it stops.** As the original's page stopped when its window was hidden, a minimised window saves the
  career on screen and the game stops until it comes back (`Application.runInBackground` is off while minimised),
  whatever Pause in the background says. Unity starts again when the window has the focus back, so a window restored
  without it (rare) waits for a click.
- **After a run that did not close.** `running.json` in the saves folder is written as the game starts and taken away
  when it quits; one left behind (a crash, Task Manager, a power cut) puts an amber notice on the title screen
  ("WareFlow crashed the last time it ran" when `Player-prev.log` holds Unity's crash report, "did not close normally"
  otherwise) with **Save a report** and **Not now**. The second copy never touches the running copy's marker
  (`Game/ProblemReporter.cs`).

Not carried over: the original's window zoom (Ctrl + and Ctrl −; Settings → Display → Interface size does the HUD's
size here), its minimum window size (1024 × 600) and its not-responding dialog (its crash dialog is the notice above).

## The Windows installer

```
pwsh unity/Installer/build-installer.ps1
```

packs `unity/Build/WareFlow` into `unity/Build/WareFlow-Setup-2.0.0.exe` (about 27 MB) with `unity/Installer/WareFlow.nsi`
and the NSIS that electron-builder keeps in its cache (`%LOCALAPPDATA%\electron-builder\Cache\nsis\nsis-3.0.4.1`, on
the PC from the original's builds; `-MakeNsis` points at another NSIS 3). It lists the player's files for the
installer and the uninstaller from a fixed list: `WareFlow.exe`, `UnityPlayer.dll`, `WareFlow_Data`,
`MonoBleedingEdge`, the credits and licences above (a player without one is refused), and
`UnityCrashHandler64.exe`, `D3D12`, `dstorage.dll`, `dstoragecore.dll`, `nvngx_dlss.dll`, `NVUnityPlugin.dll` and
`AMDUnityPlugin.dll` (the Upscaling setting's DLSS and FSR 2) when the build has them. Anything else in
the folder (a log, a screenshot, a file an older build left) is named in a warning and left out, and Unity's "don't
ship" folders quietly; nothing in the folder is changed or deleted. It takes the version from `GameVersion.cs` and
builds with warnings as errors. `-PlayerDir`, `-OutDir` and `-Version` change the defaults; `-LatestYml` also
writes `latest.yml` beside it (see below). It installs nothing and runs nothing.

The installer does what the original's electron-builder installer did (`electron-builder.yml`, `desktop/installer.nsh`):

- for the current Windows user only, so it never asks for administrator approval;
- into `%LOCALAPPDATA%\Programs\WareFlow`, or the folder an earlier WareFlow was installed in; the player can pick
  another (one whose path does not name WareFlow gets a `WareFlow` folder inside it);
- Start menu and desktop shortcuts named WareFlow, and the game can be started from the last page;
- an uninstaller, `Uninstall WareFlow.exe`, listed in Settings → Apps as *WareFlow 2.0.0* by WareFlow, under the
  original's registry key (`HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\5183b3b4-b7d1-5a06-8c75-44cee4bc7076`,
  electron-builder's id for `io.github.amepps1994.wareflow`), so it replaces an installed WareFlow 1.x or an earlier
  2.x: their own uninstaller runs first, quietly, keeping their data;
- a running WareFlow (this game, or the original) is asked to close first, with the original's words; it saves as it
  quits;
- the saves are never touched: the Unity game's are under `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow` (pinned by
  `Game/DataFolder.cs`, whatever the company name becomes), the original's under `%APPDATA%\WareFlow`, and the
  uninstaller removes only the files the installer put in.

When it finds WareFlow 1.x (the Electron game) installed, it says before anything changes that 2.0.0 replaces it, and
that the careers of 1.x stay on the computer but open in 2.0.0 only from an exported file (Export in 1.x, then Import
a save here), with Cancel to export them first. `/S` installs silently and `/D=<folder>` picks the folder;
`--updated`, `--force-run` and `--no-desktop-shortcut` work as electron-builder's did. The installer is not
code-signed, so Windows shows "Windows protected your PC" the first time (More info → Run anyway), as for the original.

**Publishing.** The Unity game's update check reads `latest.yml` from the latest release on `wareflow-releases`, so a
2.x release needs one for 2.x copies to see it (`-LatestYml` writes it in electron-builder's format, with the
installer's size and SHA-512). Installed 1.x copies read the same file: their updater would then download the 2.0.0
installer on its own and run it silently when the game quits, replacing 1.x before its player has exported anything.
Whether, and when, a release carries `latest.yml` is a decision to make before publishing 2.0.0. Nothing here
publishes, tags or uploads.

## The Steam depot

`Steam/` turns the Steam player into a SteamPipe depot, in PowerShell 7 (`SteamDepot.psm1` and four scripts). It is
the Unity game's port of the original's `scripts/steam-validate.mjs` and `scripts/steampipe-scripts.mjs`, with the
same templates (`steam/steamworks-templates`). Nothing in it logs in to Steam, runs steamcmd, Unity or the game,
uploads or publishes, and everything it writes goes under `unity/Build/Steam`:

```
pwsh unity/Steam/steam-depot.ps1                                         # the depot, checked, with its manifest
pwsh unity/Steam/steam-validate.ps1                                      # check it again, and against its manifest
pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID>   # the SteamPipe scripts for a preview build
pwsh unity/Steam/steam-selftest.ps1                                      # the scripts' own checks (no Pester needed)
```

- **The depot.** `steam-depot.ps1` copies the Steam player (`unity/Build/WareFlow-Steam`, from WareFlow > Build Steam
  player; `-PlayerDir` for another) into `unity/Build/Steam/depot`, the folder SteamPipe uploads: only the files the
  installer packs, from the same fixed list (`SteamDepotScriptTests` keeps the two in step). Unity's "don't ship"
  folders and anything else are named and left out, and the player's folder is not changed. A depot already there is
  kept unless `-Replace`, which moves it aside (`depot.replaced-<UTC time>`) and prints the command to remove it. When
  every check passes it writes `unity/Build/Steam/depot-manifest.json` beside the depot, never in it: every file's
  path, size and SHA-256 in byte order and one SHA-256 over that list (the original's format), with the version, the
  Unity version and the commit. The 2.2.0 player with DLSS and FSR 2 stages as 194 files (its build stamp among them), about 167 MB.
- **The checks** (`steam-validate.ps1`; the other two run them too; each failure says how to fix it, and the script
  exits 1): only the player's own files at the root, no link or junction, the data folder whole with every assembly
  `ScriptingAssemblies.json` names, `app.info` and the version in the player's settings as `GameVersion.cs` says, the
  Steam build and not the GitHub one (`Game/BuildChannel.cs`'s `Steam` property compiled `true` in the player's
  `WareFlow.Game.dll`, read from its IL without loading it; the GitHub build's is `false`, and a player from before the
  two copies were told apart has no `BuildChannel` at all), not a Development Build, the credits and licences byte for
  byte as under Assets, no program but WareFlow.exe and Unity's crash handler, nothing a depot must never carry (keys
  and certificates, Steam login and sentry files, `steam_appid.txt` and the Steamworks library, `.vdf` scripts, Git
  and editor folders, project and source files, Unity's "don't ship" folders, debug symbols and the Direct3D 12 debug
  layer, logs and dumps, archives, `latest.yml` and other updater files, saves and their backups, settings, window
  state, profiles, exported saves, any other JSON, benchmark results, pictures), at least 50 MB, and a 64-bit exe
  made with the project's Unity version; a depot over 400 MB and an exe that is not code-signed are warnings. `steam-validate.ps1
  "<library>\steamapps\common\WareFlow" -Compare unity/Build/Steam/depot-manifest.json` checks a copy Steam installed
  against the depot that was staged.
- **The SteamPipe scripts.** `steampipe-scripts.ps1` refuses, before it reads or writes anything (exit 2), an ID that
  is a placeholder or not a number, Valve's example App ID 480 (Spacewar), an App ID equal to the depot ID, `-Branch`
  without `-Upload`, the default branch (`default`, `public`), which is set live by hand in Steamworks only, and an
  unknown argument. Then it checks the depot again and holds it to its manifest, fills the templates into
  `unity/Build/Steam/steampipe/scripts/app_build_<App ID>.vdf` and `depot_build_<depot ID>.vdf` (`"Preview" "1"`,
  absolute `ContentRoot` and `BuildOutput`) and prints the steamcmd command to run by hand. `-Upload` makes it a real
  upload, which needs a clean Git tree, a depot staged from that commit and a player built from committed code that
  has not changed since (its build stamp names the commit; Unity re-saves some settings files when it builds: commit
  real changes, and a re-save that only changes line endings no longer counts); `-Branch <beta>` sets the uploaded build live on that beta branch. The IDs can
  also come from `STEAM_APP_ID` and `STEAM_DEPOT_ID`.
- **The self-test** (`steam-selftest.ps1`, PowerShell 7.5 or later) runs the checks on small stand-in players in a
  temporary folder of its own (with stand-in `WareFlow.Game.dll`s written for the Steam, GitHub and older builds), the
  staging, the manifest, the IDs, the templates and the scripts' refusals, then removes that folder (`-Keep` leaves it).

## Running the tests

```
pwsh unity/Sim/test.ps1
```

The .NET 11 SDK is all it needs (the tests run on xUnit v3 through `dotnet test`). `pwsh unity/Sim/test.ps1 --filter LayoutTests` runs one class. The tests compare the
C# simulation with the TypeScript game: the layouts, the maths, seven whole-game scenarios over up to three game days
(every value of the game state at every snapshot), and four saved careers from 1.4.0 to 1.11.0 loaded and played on as
a network of sites.

On GitHub, `.github/workflows/unity-sim.yml` runs them on a Windows runner. A push to main or a pull request that
touches `unity/` builds the tools, runs `acceptance` and every test but the eight slowest whole-game comparisons with
the TypeScript game (`SimTests`, `ViewTests`, `StorageViewsTests`, `TrafficViewsTests`, `TrafficCauseTests`,
`DayReportTests`, `ServiceAdviceTests` and `OffPeakAdviceTests`), which leaves nine in ten of the cases and about five
minutes on the PC held to four processors. At night, when main has changed under `unity/`, `tests/fixtures/peaks` or the
workflow since the last nightly that passed (or that cannot be told, as before the first), and on Run workflow, the
whole suite runs, then `peaks --baseline=tests/fixtures/peaks/baseline-hub.json`, whose numbers must also equal
the baseline's. The quick set here is `pwsh unity/Sim/test.ps1 --filter "<the filter in the workflow>"`.

### The original's unit tests

`WareFlow.Sim.Tests/Ported/` holds the TypeScript unit tests (`tests/*.test.ts`) in C#, on the same shared helpers:

- `Harness.cs` is `tests/harness.ts`. `harness(opts)` is `Harness.Create(tutorial:, seed:, start:)` (named options, as
  the original's object literal: `Harness.Create(start: "unit")`), returning a `SimHarness` (the original's `Harness`)
  with `sim`, `cmd`, `s`, `L()`, `Ctx()` and `Run(seconds, until)`. `ClassicUnit`, `Quiet`, `AutoResolve`,
  `FillRacks` and `Fingerprint` keep their names; `Spread(s, "traffic", x)` is `{ ...s, traffic: x }` and
  `Stringify` is `JSON.stringify` as V8 writes it. A fingerprint compares with other fingerprints made in C#, not with
  the TypeScript game's string (key order and null members differ).
- `tests/invariants.ts` is `Invariants` in the simulation itself
  (`unity/WareFlow/Assets/WareFlow/Sim/Simulation/Invariants.cs`, the one copy, shared with the headless tools' peaks,
  soak and traffic checks and the game's debug panel): `CheckInvariants` (locks, pallets, tasks, numbers; each also
  on its own) with the original's messages word for word, `FootprintDepth` and `FootprintsOverlap`.
- `HarnessTests` and `InvariantsTests` check both against the TypeScript helpers (`Fixtures/harness-ts.json.gz`, made
  by `Dump/harness-dump.ts`): the same runs to the same ticks and states, the same footprints, and the same violation
  lists for states broken one way at a time.
- Each ported test keeps the original's sentence as its display name. 60 of the 90 test files are ported (557
  tests, some with several cases). Left out, each named in its group's file or the summary of its class: tests of three.js rendering and
  WebGL (the Unity world is its own code), of the browser, React stores, Electron and `localStorage`, and of the
  scripts' own helpers (the headless tools are compared with the scripts line for line instead). The whole suite is
  751 tests, 13 of them skipped entries that say why.

`pwsh unity/Sim/test.ps1 --filter FullyQualifiedName~WareFlow.Sim.Tests.Ported` runs them all.

## Refreshing a fixture

From the repository root, with the TypeScript game's `node_modules` in place:

```
npx.cmd tsx unity/Sim/Dump/layout-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/layout-ts.json
node unity/Sim/Dump/math-dump.mjs unity/Sim/WareFlow.Sim.Tests/Fixtures/math-ts.json
npx.cmd tsx unity/Sim/Dump/sim-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/sim-ts.json
npx.cmd tsx unity/Sim/Dump/soundscape-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/soundscape-ts.json
npx.cmd tsx unity/Sim/Dump/save-dump.ts unity/Sim/WareFlow.Sim.Tests/Fixtures/saves-ts.json
```

(and the others in `Dump/` the same way, such as `npx.cmd tsx unity/Sim/Dump/harness-dump.ts
unity/Sim/WareFlow.Sim.Tests/Fixtures/harness-ts.json`), then gzip each to `*.json.gz` and delete the `.json`. The save dump reads `tests/fixtures/saves`, copied to
`Fixtures/saves` for the C# side.

## The headless tools

`Sim/WareFlow.Sim.Tools` is a console app, `wareflow-sim`, with the original `scripts/*.ts` as its commands: the same
seeds, scenarios, scripted player (`Lib/CareerPlayer.cs`, from `scripts/lib/careerPlayer.ts`), arguments, output and
gates, on the C# simulation. Build it once, then run the exe (the suites start copies of it, one run each, as the
originals start copies of themselves):

```
dotnet build unity/Sim/WareFlow.Sim.Tools -c Release
$sim = "unity/Sim/WareFlow.Sim.Tools/bin/Release/net11.0/wareflow-sim.exe"
& $sim acceptance                                    # npm run sim:test: the opening's 19 checks, exit 1 on a failure
& $sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json   # npm run sim:peaks: the 36-run suite and its gates
& $sim soak 60                                       # npm run sim:soak
& $sim soak 30 --gate                                # pass or fail: stuck work, invariants, game over; a memory line
& $sim career 48 20481                               # npm run sim:career
& $sim workload all --seeds=12 --json=audit.json     # npm run sim:workload
& $sim door-queue audit.json --fit                   # scripts/door-queue.ts (reads either side's audit)
& $sim traffic all 6 60                              # npm run sim:traffic
& $sim trace unit 20481 --against=ts.json            # the first tick where the port and the original differ
```

| Command | Original | What it does |
| --- | --- | --- |
| `acceptance` | `scripts/acceptance.ts` | The tutorial opening: TRK-2481 assigned to Dock 2, unloaded pallet by pallet, stored, paid; pass or fail |
| `peaks [scenarios] [--seeds=N] [--hours=H] [--par=8] [--json=f] [--baseline=f] [--baseline-out=f --label=t] [--reintroduce=v1.10-admission] [--player=…]` | `scripts/peaks.ts` (+ `lib/peakScenarios`, `lib/peakMeter`, `tests/invariants.ts`) | grow (12 seeds), grow-reload, grown, regional4, regional10 (6 each); the gates: collapses, median reputation and on-time share (3 points), revenue and shipments (5 %), dock dwell p95, own-door starvation, invariants, orphaned jobs, economy faults, save/reload fidelity. `peaks replay <scenario> <seed>` and `peaks save <scenario> <seed> <day> <hour> <file>` as the original's, and its experiment players (`--player=forecast`, `appointments`, `appointments-paid`, `maintenance`, `offpeak`, `service-advice`, `service-weigh`, `service-poor`, `offpeak-advice`, `offpeak-poor`, `--callouts=pay`, `--planner=strict`, `--service-hour=H`, `--classic=1`) |
| `soak [minutes] [upgrades] [seed] [storage] [level] [--gate] [--max-growth-mb=N]` | `scripts/soak.ts` (with `--gate`, also `lib/progressWatch` and `tests/invariants.ts`) | Autopilot with events auto-resolved, a report every two sim minutes, anything still for five flagged; `--gate` (below) makes it pass or fail and reads the managed memory |
| `career [hours] [seed] [maxLoad] [reportEvery] [unit\|classic] [decide] [grow\|save\|expand\|hybrid] [network] [--player=forecast] [--save=f] [--trace=d:h-d:h]` | `scripts/career.ts` (+ `lib/progressWatch`, `lib/nightTrace`) | The career check: pacing, levels, cash, the stuck/quiet detector, `summary-json` |
| `workload [scenarios] [--seeds=N] [--hours=H] [--par=8] [--json=f] [--player=forecast]` | `scripts/workload-audit.ts` (+ `lib/workloadProbe`) | Hour-by-hour limits against the capacity forecast, 12 scenarios |
| `door-queue <audit.json> [--fit] [--loss=mae] [--marks=a,b] [--sweep] [--csv=f]` | `scripts/door-queue.ts` | The door-queue models against the audit's measured waits |
| `traffic [scenario\|all\|staged\|everything] [seeds] [minutes] [verbose] [diag] [--json=f]` | `scripts/traffic.ts` | Forklift traffic: drive-throughs, stalls, waits, overlaps, invariants, the backlog |
| `trace <opening> <seed> [--ticks=259200] [--every=30] [--from=0] [--out=f] [--against=ts.json] [--state-at=T --state-out=f]`, `trace diff <ts.json> <cs.json>` | `Dump/trace-dump.ts` | A fingerprint of the state every `--every` ticks (below) |

`soak --gate` is this port's own: `scripts/soak.ts` always exits 0, and without the flag the soak still prints what the
original prints, line for line. With it the run also watches the yard as the career check does (`Lib/ProgressWatch.cs`)
and checks the invariants (the multi-day suite's, from `tests/invariants.ts`) once a sim second, all without changing
the run, so the original's lines come first and are the same; then a `memory:` line (the live managed heap after a full
collection at the start and at the end and how much it grew, the most in use between, sampled once a sim second, what
was allocated and how many collections ran, and the process's peak working set) and the verdict: `soak gate passed`, or
`SOAK GATE FAILED` with a line for each reason, and exit 1. It fails on a `STUCK?` report (a truck or forklift neither
idle, charging, queued nor at the gate that has not changed for 300 sim seconds), a stuck yard (two game hours with
nothing finished while a truck waited through them), an invariant violation, or game over. Memory is reported, not
judged, unless `--max-growth-mb=N` is given with `--gate`: then the live heap growing more than N MB over the run fails
it too. Any other `--` flag is refused, so a misspelt `--gate` cannot pass a run unchecked. `soak 30 --gate` (30 sim
minutes, five game hours) is the short accelerated run to check before a release.

Openings for the trace: `classic` (the three-dock building), `unit` (a new career's parcel hub), `site:<id>` (a site
opened at level 3) and `peaks:<scenario>` (a suite scenario with the career check's player and its staged events; the
bare openings have no player: events lapse to their defaults). The fingerprint is the state as a save writes it, each
object's keys in order and null members left out, numbers as JavaScript prints them, hashed with SHA-256 (16 hex
digits), for the whole state and for each top-level member. To find the first tick where the port parts from the
original:

```
npx.cmd tsx unity/Sim/Dump/trace-dump.ts unit 20481 ts.json                 # the TypeScript side (from the repository root)
& $sim trace unit 20481 --against=ts.json --state-out=cs-state.json         # FIRST DIFFERENCE at tick T: the members that differ
npx.cmd tsx unity/Sim/Dump/trace-dump.ts unit 20481 ts1.json --from=<T-30> --every=1 --ticks=<T>   # then tick by tick
& $sim trace unit 20481 --against=ts1.json --from=<T-30> --every=1 --ticks=<T> --state-out=cs-state.json
npx.cmd tsx unity/Sim/Dump/trace-dump.ts unit 20481 x.json --ticks=<t> --state-at=<t> --state-out=ts-state.json
& $sim trace diff ts-state.json cs-state.json                               # the paths that differ
```

The suites' runs are deterministic, so the C# suite reproduces a baseline file exactly when the simulation does:
`peaks --baseline-out=f` writes the same summaries and per-run numbers as `tests/fixtures/peaks/baseline-hub.json`.

## Screenshots from the command line

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe" -batchmode -quit -projectPath unity/WareFlow `
  -executeMethod WareFlow.Game.EditorTools.SceneTools.Shot -shotOut shot.png -shotTicks 27000 -shotTarget -14,8 -shotDistance 105
```

renders the world (not the HUD) after so many ticks of a new game; `-shotUnit` starts the unit instead. Run it without
`-nographics`.

With the HUD, as a player sees it (the main scene in play mode; slot 1 is neither read nor written):

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe" -batchmode -projectPath unity/WareFlow `
  -executeMethod WareFlow.Game.EditorTools.HudShot.Run -shotOut hud.png -shotTicks 36000 `
  -shotTab overview,contracts,staff -shotSelect truck:first,forklift:first
```

writes `hud-tab-overview.png`, `hud-tab-contracts.png`, … and `hud-truck-first.png` beside `-shotOut` (a single shot
is written to `-shotOut` itself). Leave out `-quit`: it quits once the pictures are written. In `-shotSelect`,
`run:N` runs the same game on by N more ticks before its picture (10,800 ticks are an hour on the site clock, so
`run:80000` takes the noon game into the evening), `zoom:D` clears the selection and sets the camera's distance,
`look:x:z:d` closes the panel and puts the camera on a plan point (`look:x:z:d:yaw:pitch` turns it too; yaw 15 looks
north, 195 south), `cutaway:on` (off, auto, setting) overrides the Cutaway setting for the pictures that follow, `weather:rain` (snow, fog, overcast, site) forces
the weather, `cash:N`, `level:x`, `upgrade:Id` and `conveyor:D1` set the game up, `assign:TRK-2481:N1` gives a truck
a door as its Assign button does, `title:menu` and
`title:settings` open the title screen, and with `-shotSaves -wareflowSaveDir <folder>` also `new:quick`,
`new:guided`, `save:x`, `import:<file>` and `load:N` work the save slots in that folder. `-shotUnit` starts the
parcel hub. The HUD's own states: `account:menu` (`editor`, `off`), `settings:game` (Settings over the game; `off`),
`search:TRK` (`off`), `debug:on`, `help:on` (each `off` too), `hidehud:on` (the HUD hidden as X hides it, its note held
for the picture; `hidehud:quiet` without the note, the world alone; `hidehud:off`), `books:broken` (after `debug:on`:
the panel's bookkeeping row with the three problems of a broken copy of the site on screen, the game left as it is;
`books:now` checks the game at once) and, only with `-wareflowSaveDir`, `profile:Name|Title|badge`
or `profile:skip`. `scroll:Finances` scrolls the open page to the section with that heading. Steps cannot hold spaces (PowerShell's Start-Process does not quote them); without a profile in
the saves folder the title screen opens on the profile form, as the original's first launch.

Steps for the states a player reaches only when something goes wrong or a key is pressed:

- `savefail:on` makes the career's saves fail for real and saves, so the "Saving failed" card comes up with the
  system's reason (SafeFile writes a slot's text to `slotN.json.tmp` first: the step makes a folder of that name);
  `savefail:off` takes away only that folder and saves again, and the card goes. Only with
  `-shotSaves -wareflowSaveDir <folder>` and a career in a slot: the run's game is in slot 1 only while the folder has
  no slot 1, so give each run an empty folder (or put `new:quick` first). The folder also goes when the run ends.
- `rebind:focus:k` opens Settings over the game scrolled to its Controls rows, sets the shortcut's row waiting for a
  key as a click on its key does, and hands it the key as a key press does (Settings → Controls' `BindPress`).
  `rebind:focus` leaves the row waiting ("Press a key…"), `rebind:focus:Escape` gives up, and a fixed key
  (`rebind:goals:w`) shows the note that refuses it. The ids are `Keybinds.SHORTCUTS`' (`focus`, `nextIssue`, `goals`,
  `page`, `schedule`, `reset`, `overview`, `operations`, `roof`, `labels`, `search`, `help`, `tabOverview`,
  `tabContracts`, `tabStock`, `tabStaff`, `tabUpgrades`, `tabPerformance`, `lastReport`, `hideHud`). The binding is kept in
  the settings file, so only with `-wareflowSaveDir`; `settings:off,help:on` after it shows the new key in the help.
- `pickup:FL-01:PAL-1034` gives a forklift a pick-up order as its orders menu does, and
  `pickup:FL-01:first-in-truck:TRK-2481` orders it to a pallet still aboard that truck that no forklift is on its way
  to; either id may be `first` (the first forklift free to take an order, the first inbound truck at a door the
  forklifts unload). `breakdown:FL-01` breaks the forklift down now as the random breakdown event does to the one it
  picks (the debug command `BreakDownForklift`, which marks the career as the debug tools do), so its card comes up.
  `breakdown:picked` and `forklift:picked` name the forklift of the last pickup step.
- `buy:buyForklift` buys an upgrade as the Upgrades tab's Buy does: its message, and the note of what the forecast
  expected it to ease, which the report of the day after the purchase reads out under "Since your upgrade"
  (`upgrade:Id` buys through the command alone, with no note). `report:next` runs on to the next midnight, so that
  day's report opens (with Settings' Day report on, as a fresh `-wareflowSaveDir` has it). `dayreport:last` opens the
  newest day's report again as the Performance tab's button and Y do (`dayreport:3` a day still on record;
  `dayreport:off` closes it as its × does); before the first midnight it logs why there is nothing to open.
  `order:depart` presses the selected truck's panel order of that id (`order:hold`, `order:priority`, …): a
  two-step one (Turn away, Dispatch part-loaded, Send away unfinished) only asks, and the same step again sends it;
  `menurun:Turn away` likewise asks first in the orders menu.
- `warn:sickCall` (`warn:dockWorks`, `warn:powerLimit`) tells a warned incident now as the debug panel's Warn buttons
  do (`Debug.WarnNow`, which marks the career), its card up; `strain:first` (or `strain:ST-004`) makes someone at work
  an Expert at the end of their strain, so their notice card comes up (`Debug.StrainExpert`); `decide:allow` answers
  the open card with that option as its button does. `sellback:press` selects the newest forklift and presses its Sell
  back once (it only asks: "Confirm: sell …" in red), `sellback:confirm` presses it again to sell.
- The new elements (round 3; the Company tab is `-shotTab company`): `research:start:scanners` starts a project as its
  Start does (both presses), `research:finish` makes the one in hand ready now and finishes it, `research:done:wrap+scanners`
  marks projects finished for a picture of a later programme; `challenge:turnaround` starts a challenge as Play does
  (seed 20481; it is saved only with `-shotSaves -wareflowSaveDir`), `challenges:open` shows the title screen's list
  (`challenges:off` the menu), and `stars:turnaround:2` keeps a result as if it had been played (in memory, or in the
  run's own `challenges.json`). `level:x` raises the level on the next tick: put `run:30` between two of them.
- `problem:crash` and `problem:stopped` put the title screen's notice up as after a run that crashed or did not close
  (`problem:off` takes it away), `problem:settings` opens Settings at its Advanced section, `problem:withsave` turns on
  Saved game in the report, and `problem:save` saves a report as Save a report does, as `problem-report-shot.zip` in the
  run's saves folder (only with `-wareflowSaveDir`), its outcome under the line.

Recipes for them (the classic opening, seed 20481; the pick-up and report numbers were checked on the same game in
the simulation):

```
$unity = "C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe"
$shot = "-batchmode", "-projectPath", "unity/WareFlow", "-executeMethod", "WareFlow.Game.EditorTools.HudShot.Run"
# the "Saving failed" card, then the same game saving again (hud-savefail-on.png, hud-savefail-off.png)
& $unity @shot -shotOut save.png -shotSaves -wareflowSaveDir "$env:TEMP\wf-shot-saves-$(Get-Random)" -shotTicks 3000 `
  -shotTab overview -shotSelect savefail:on,savefail:off
# a row waiting, the new key in its row, a refused key, and the help with the new key
& $unity @shot -shotOut keys.png -wareflowSaveDir $env:TEMP\wf-shot-keys -shotTab overview `
  -shotSelect rebind:focus,rebind:focus:k,rebind:goals:w,settings:off,help:on
# at 3,000 ticks TRK-2481 is unloading at D1 and FL-01's forks are empty: its order for a pallet aboard, its panel,
# then the breakdown card saying that order is cancelled
& $unity @shot -shotOut fault.png -shotTicks 3000 -shotTab overview `
  -shotSelect pickup:FL-01:first-in-truck:TRK-2481,forklift:FL-01,breakdown:FL-01
# bought at 00:40 on day 2; the day 3 report (the last picture) has the "Since your upgrade" line
& $unity @shot -shotOut report.png -shotTicks 180000 -shotTab overview -shotSelect buy:buyForklift,report:next,report:next
# 23:44 on day 1: the Performance tab's report button off with its reason; day 1 closes and its card opens; closed;
# opened again as the button and Y open it
& $unity @shot -shotOut reopen.png -wareflowSaveDir $env:TEMP\wf-shot-reopen -shotTicks 170000 -shotTab performance `
  -shotSelect report:next,dayreport:off,dayreport:last
# the HUD hidden as X hides it (its note at the top), the world alone, then the HUD back as it was
& $unity @shot -shotOut hide.png -shotTab overview -shotSelect truck:first,hidehud:on,hidehud:quiet,hidehud:off
# the title screen before and with the notice after a crash and after a stop, Settings → Advanced's two lines, and the
# report saved with slot 1's save (problem-report-shot.zip in the folder)
& $unity @shot -shotOut problem.png -shotSaves -wareflowSaveDir "$env:TEMP\wf-shot-problem-$(Get-Random)" -shotTicks 3000 `
  -shotTab overview -shotSelect profile:skip,new:quick,title:menu,problem:crash,problem:stopped,problem:settings,problem:withsave,problem:save
```

The pick-up also works with `pickup:first:first-in-truck:first,breakdown:picked` at 12,000 or 36,000 ticks (FL-02
and TRK-2497, TRK-2505); at the default 27,000 no inbound truck is at a forklift door. Each `report:next` runs up to a
day of ticks, so the last recipe takes a while.

## Benchmark

A built player measures itself (backlog PERF-BENCH): `Game/BenchRun.cs` times the Graphics presets and
`Game/LeakCheck.cs` counts what rebuilding the world leaves behind. Neither reads or writes a save slot or the
window's saved size and place, and a copy of the game already running does not stop them. Each run gets a folder of
its own for its settings (the bench refuses to run without one: it changes the Graphics setting, which is saved):

```
$b = "$env:TEMP\wareflow-bench"; New-Item -ItemType Directory -Force $b | Out-Null
$exe = (Resolve-Path unity/Build/WareFlow/WareFlow.exe).Path
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowBench $b\hub.csv -wareflowSaveDir $b\saves-hub -logFile $b\hub.log -screen-fullscreen 1 -screen-width 1920 -screen-height 1080"; $p.ExitCode
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowBench $b\classic.csv -wareflowBenchClassic -wareflowSaveDir $b\saves-classic -logFile $b\classic.log -screen-fullscreen 1 -screen-width 1920 -screen-height 1080"; $p.ExitCode
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowLeakCheck $b\leaks.csv -wareflowSaveDir $b\saves-leaks -logFile $b\leaks.log"; $p.ExitCode
```

(paths without spaces: Start-Process passes the line as it is). Each exits 0 when it ran through (the leak check: and
the counts came back, below) and nothing logged an error or an exception, 1 otherwise, and always quits by itself.
Keep the mouse off the window while the bench runs.

**The bench** (`-wareflowBench <csv>`) opens a new career's parcel hub (`-wareflowBenchClassic`: the classic
three-dock building) from seed 20481 without the title screen, runs it on 75,600 ticks to 15:00 on day 1, the
afternoon rush (`-wareflowBenchTicks N` for another hour; 10,800 ticks are an hour), and plays on at 1× with v-sync
and the frame cap off. The camera holds four views in turn, a quarter of the time each: the view a game opens on, the
whole site, the dock doors close in from the yard, and the warehouse floor from above. The HUD stays as a game
opens. For each Graphics preset (Ultra, High, Balanced, Low) it warms up for 8 s and measures 10 s: about 75 s in
all after loading. It writes

- `hub.csv`, a row per preset: the screen and the world's render scale, frames, fps, frame time mean, p50, p95,
  p99 and max (from the unscaled frame time), main-thread, render-thread and GPU time (ms a frame), batches, draw
  calls, set-pass calls, triangles and vertices (a frame), managed allocation (bytes a frame), the memory in use and
  the managed heap (MB), the renderers in the scene, the trucks on site and the site's forklifts, pallets and staff,
  the site clock, the GPU, the graphics API and the versions;
- `hub.json`, the same rows with the computer (GPU, its driver and memory, CPU, RAM, Windows), the screen, the load
  time (from launch to the game's third frame) and the run-on time, the settings that bear on it (upscaler, render
  scale), and which profiler counter each column read;
- `hub-counters.txt`, every profiler counter the player offers (category, name, unit);

and a line per preset in the log (`WareFlow bench: hub ultra: … fps; frame time p50 …`).

The columns after the frame times come from Unity's profiler counters (`ProfilerRecorder`), by the names in Unity
6.6's counters reference: `CPU Main Thread Frame Time`, `CPU Render Thread Frame Time` (the manual lists both as
available in a release player when Frame Timing Stats is on, which Player Settings leaves off, and also says a
ProfilerRecorder does not need it), `GPU Frame Time`, `Draw Calls Count`, `SetPass Calls Count`, `Triangles Count`,
`Vertices Count`, `Total Used Memory` (available in a release player), `Batches Count` (no longer in the reference:
expect it blank; draw calls stand in) and `GC Allocated In Frame` (a development player only). A counter that gives
nothing leaves its column blank, never 0. `gc_growth_bytes_per_frame` is filled in any player: the managed heap's
growth from frame to frame, added up (it misses what a collection frees in the same frame, so it is an estimate from
below). **UNTESTED**: no player has run the bench yet; the first run's `-counters.txt` and the `counters` list in the
JSON show which names this player fills.

**The leak check** (`-wareflowLeakCheck <csv>`) opens the classic building from the same seed, runs it on an hour and
pauses it, then turns its first door to Outbound and back ten times through the dock panel's command, starts a new
game five times (Quick start's way, unsaved), opens Riverside in the last one (the debug commands' level-up and cash
pay for it) and switches the view between the two sites twenty times. A quarter of a second after each rebuild a row
goes to the CSV: the world's own meshes alive (`OwnedMesh.Live`, the debug panel's "world"), every mesh loaded (its
"in all"), the materials, textures and game objects, and the memory in use. It exits 0 when, for each kind of rebuild
(door outbound, door back, new game, a switch to each site), both mesh counts stay within 2 % (at least 4) of where
the first rebuild of that kind left them and every step did rebuild the world; the `ok` and `note` columns name a row
that did not. The materials, textures, game objects and memory are logged at the end, first to last, without deciding
the exit code. The verdict, the percentiles and the CSV text are `Game/CheckReport.cs`, which has no Unity in it and is
checked by `CheckReportTests`; the checks themselves are **UNTESTED** (never run in a player).

**Which GPU.** Unity's `-force-device-index <n>` (a Standalone Player argument, for Direct3D 11 and 12 and Vulkan)
renders on the GPU with that index in DXGI's order, where 0 is usually the one the main display is plugged into. On
the PC (RTX 5070 Ti and Intel Graphics) run the bench with `-force-device-index 0` and `-force-device-index 1` and read
`gpu_name` in the CSV to see which ran. Windows' own choice per app does the same from Settings → System → Display →
Graphics: add `WareFlow.exe`, then Options → Power saving (the Intel GPU) or High performance (the RTX). A GPU the
display is not plugged into hands each frame across to the one it is, which costs a little; for the integrated GPU's
own numbers, plug the display into the motherboard. **UNTESTED**: neither way has been tried with this player.

## The save check

`Game/SaveCheck.cs` checks that a built player loads back exactly what it saved. With `-wareflowSaveCheck
-wareflowSaveDir <new folder>` the game opens a new career's parcel hub from seed 20481 in slot 1 of that folder,
without the title screen and paused, and stops at five points of its first day: 09:00 with one site; Riverside opened
(the debug commands' level-up and cash pay for it, as in the leak check); 15:00, the afternoon rush; Riverside on
screen; and 00:11 on day 2, after the first midnight. At each it saves the career through its slot as the game does
(`slot1.json`, the save before kept as `.bak`), reads it back and puts it on screen as Continue does after a restart
(`GameRunner.ReloadSlot`), saves that, reads and saves it again, and after a few paused frames with the HUD and the
world on the loaded career saves it once more. `Game/SaveCompare.cs` holds the texts to each other: every save after
the first must be the same text but for `savedAt`, and the first reload may only drop references to trucks, pallets,
jobs, orders, forklifts or staff no longer on the site (what loading tidies in a running game, such as a delivered
order's pallets that left with its truck). It is the written text that is compared, so a number a rounding apart, a
whole number written as a decimal, a null against a missing member and members in another order all count.
`SaveCompare.cs` has no Unity in it and is checked by `SaveCompareTests`, which also plays the same five points through
`SlotStore` without Unity, so a difference shows in `pwsh unity/Sim/test.ps1 --filter SaveCompareTests` before any build.

```
$c = "$env:TEMP\wareflow-savecheck-$(Get-Random)"; New-Item -ItemType Directory -Force $c | Out-Null
$exe = (Resolve-Path unity/Build/WareFlow/WareFlow.exe).Path
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowSaveCheck -wareflowSaveDir $c\saves -logFile $c\save-check.log"; $p.ExitCode
```

It exits 0 when every save matched and nothing logged an error or an exception, 1 otherwise, with a line per point and
a last line in the log (`WareFlow save check: 5 of 5 points checked, every save loaded back as it was saved; 0 errors
logged; exit code 0`). A difference is logged with the first 20 paths that differ, and both saves are kept beside the
slot as `save-check-<point>-<which>.json`. It always quits by itself, after 15 minutes at the most; the last point runs
nine hours of two sites on in one frame, so the window may show as not responding for a while. Keep the keyboard and
mouse off it (Space would start the clock). It refuses, with exit 1 and no save written, without `-wareflowSaveDir`,
with a folder that already holds a `slot*` file (it never writes over a career: give each run a new folder), and beside
`-wareflowSmoke` or `-wareflowShot`. One check a run: with `-wareflowBench` or `-wareflowLeakCheck` on the line as well,
that one runs instead. **UNTESTED** until the first player run (then say VERIFIED with the numbers).

## The world

The world is drawn from code, as the original's was: `Game/GeoBuilder.cs` builds each model from boxes, cylinders and
flats in three.js's frame with its colours in the vertices (`Game/P.cs` is the palette), and one material,
`Shaders/VertexLit.shader`, lights them with URP's physically based lighting and the original's tone mapping. The
vehicles, pallets and loads, racks and equipment, the building with its cutaway (walls drop and the roof lifts when the
camera comes close or something inside is selected), people, the yard and its surroundings, and the light of each hour
(`Game/Daylight.cs`), the markers and labels, the office block and car park, night lights, the weather, the conveyors and
the parcel hub's chute bank, the pallets inside a truck standing open at its dock, the dock gear (the leveller's deck
and lip, the bay lamp, the shelter's curtains: `Game/DockPose.cs`), contact shadows (`Game/ContactShadows.cs`), the
floor's and the yard's wear and standing water after rain, the ground's grain and concrete slabs (laid over the plan by
VertexLit's `_GroundTex`), the signs and dock plates, and the staff's work poses are in. The textures the original drew
on a canvas are drawn in code (`Game/WearTextures.cs`).

The Graphics setting (Ultra, High, Balanced, Low) sets the resolution, shadows, MSAA and the ground's texture; Upscaling
and Render scale draw the world smaller and scale it up with URP's FSR 1 (`Game/GraphicsQuality.cs`). The render
settings go on a copy of the URP asset made at start in a player build only, so the editor's own are never changed.

## Sound

`Game/GameAudio.cs` is the original's audio service, playing its samples (`Resources/Audio`, licences and sources in
`Resources/Audio/CREDITS.md`, which ships with the game, and in Settings under Sound credits). What the view should sound
like is `Sim/Audio/Soundscape.cs`, the original's soundscape in C# (`SoundscapeTests` checks it against the TypeScript
game, value for value): six loops follow it, ramping smoothly (truck engines, forklift motors, the yard's ambience, the
rain on the yard giving way to the rain drumming on the roof as the view goes inside, and the conveyors' rollers under
moving loads; the last three made by `Game/SoundSynth.cs`), and the few loudest trucks and forklifts near the view each
get a loop of their own, panned across the screen and pitched by their speed. Everything is heard from where the camera
looks (full within 15 m, gone by 70 m, louder closer in); the simulation's one-off sounds play where they happen, panned
and rate-limited as the original's, with a synth standing in for any sample that is missing. Pausing silences the
vehicles, the Ambience setting the loops, and a minimised window everything. Under Volume, Settings → Sound sets a
level for each kind: World sounds (the one-offs placed in the world), Alerts and clicks (the notices' chimes and
warnings, cash and the HUD's clicks, heard in the ear) and the Ambience level (the loops and the vehicles' voices).

## The HUD

The HUD is UI Toolkit built in code (`Game/Hud*.cs`, widgets in `Game/UiKit.cs`, the original's design tokens in
`Game/Theme.cs`: light glass panels, ink-blue text, the cladding blue, the status colours, radii and the type scale,
in Barlow and Barlow Semi Condensed from `Resources/Fonts` under the SIL Open Font License): the top bar, the tabs, the
operations panel on the right with each tab's page (overview, contracts, stock, staff, upgrades, performance, goals,
dock schedule) and the page of whatever is selected, the decision cards and the notices. Every figure and sentence on
it comes from `Sim/UiModel`, the original HUD's view models in C#; `ViewTests` checks them against the TypeScript game
in seven scenarios, every eighth of a day (`Dump/views-dump.ts` makes `Fixtures/views-ts.json.gz`).

## Exactness

The port computes the same doubles as the TypeScript game, not merely close ones: `JsMath` reproduces V8's sin, cos,
atan2, exp (fdlibm), hypot and round, `OrderedMap` keeps the insertion order JavaScript objects iterate in, and
`Js.StableSort` is stable as `Array.prototype.sort` is. Numbers print as JavaScript prints them: `Js.S` is
`String(x)` (all the shortest round-trip digits, never a decimal conversion's fifteen), `Format.ToFixed` is
`toFixed` (an exact tie rounds up, 28.25 to "28.3", where .NET's "F" format rounds it to even), and `Format.Fmt1` is
`Intl.NumberFormat`'s one decimal. That is what lets a seeded run be compared tick for tick with the original (the
trace above), and the tools' reports line for line.

## Opening the project

Unity Hub → Add → `unity/WareFlow`, or from the command line:

```
& "C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe" -projectPath unity/WareFlow
```
