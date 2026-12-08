# Steam build and local QA

How the Unity game's Steam depot is built, what it holds and how it is checked before anything goes to Steam.
Everything here runs on the PC and uploads nothing, and none of it changes the GitHub copy: its build, installer,
update check and releases stay as they are.

> Electron-era: the 1.x version of this page is in Git: `git show 80ca2c3:docs/steam/steam-build-and-qa.md`.

## Two builds from one commit

| | GitHub copy | Steam build |
| --- | --- | --- |
| Built by | WareFlow > Build Windows player (`BuildTools.Windows`) | WareFlow > Build Steam player (`BuildTools.Steam`): the same game compiled with the scripting define `WAREFLOW_STEAM` for that build alone (`Game/BuildChannel.cs`) |
| Folder | `unity/Build/WareFlow/` | `unity/Build/WareFlow-Steam/`, then staged into the depot, `unity/Build/Steam/depot/` |
| Goes out as | `WareFlow-Setup-<version>.exe` on wareflow-releases (`unity/Installer/build-installer.ps1`) | the depot, through SteamPipe |
| Update check | on unless the player turns it off (Settings → Game → Check for updates): reads `latest.yml` from wareflow-releases at launch | off, and the setting is not shown; Steam updates the game |
| Web requests | that check only (`Game/UpdateCheck.cs`, the game's only one) | none |
| Saves | `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves` | the same folder, so a player who moves to Steam keeps every career |

Both carry the version in `Game/GameVersion.cs`. One copy of the game runs at a time: starting either while the other
runs brings the running one forward. The Steam build refuses to build into `unity/Build/WareFlow/`, the folder the
installer packs, and the define never goes into Player Settings, so the editor and the GitHub copy compile as before.

## Build, check, stage

In PowerShell 7, from the repository (or worktree) root, with the editor closed on the project and on paths without
spaces (Start-Process passes the line as it is):

```powershell
New-Item -ItemType Directory -Force unity/Build | Out-Null
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe'
$p = Start-Process $unity -Wait -PassThru -ArgumentList "-batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.BuildTools.Steam -logFile $PWD\unity\Build\steam-build.log"; $p.ExitCode
$b = "$env:TEMP\wareflow-steam-check-$(Get-Date -Format yyyyMMdd-HHmmss)"; New-Item -ItemType Directory $b | Out-Null
$exe = (Resolve-Path unity/Build/WareFlow-Steam/WareFlow.exe).Path
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowSmoke -wareflowShot $b\smoke.png -logFile $b\smoke.log"; $p.ExitCode
Select-String -Path $b\smoke.log -Pattern 'the Steam copy'
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowSaveCheck -wareflowSaveDir $b\saves -logFile $b\save-check.log"; $p.ExitCode
pwsh unity/Steam/steam-depot.ps1           # add -Replace when a depot is already there
```

The build exits 0 and its log says "WareFlow <version> Steam build: Succeeded". The smoke check starts a new game that
never touches the saves, writes the screen to `smoke.png` after ten seconds and quits; in the Steam build its log says
"the Steam copy", which shows the define reached the player. The save check opens a new career in slot 1 of its own
new folder (it refuses a folder that already holds a slot), saves and reloads it at five points from the first
morning to just past midnight, compares each save with the one before, and exits 1 on a difference or an error in the
log. Both exiting 0, with a picture of the game in `smoke.png`, is a pass. Their pictures, logs and saves go to the
temporary folder, never into the player's folder or the depot.

`steam-depot.ps1` then copies the player's own files, and only those, into `unity/Build/Steam/depot/`, runs every
check below on it, and when none fails writes `unity/Build/Steam/depot-manifest.json` beside it. Anything else in the
player's folder is named and left out, and the player's folder is not changed. A depot already there is kept unless
`-Replace`, which moves it aside (`depot.replaced-<UTC time>`) and prints the command to remove it; nothing is
deleted.

**These are direct launches of WareFlow.exe, not Steam client launches.** Installing and starting through the Steam
client is checked only by the list in [steamworks-setup.md](steamworks-setup.md#verify-in-the-steam-client).

## What the depot holds

`unity/Build/Steam/depot/` is the depot root; Steam installs it as `steamapps\common\WareFlow\`. It holds the same
files the installer packs, from the same fixed list (`SteamDepotScriptTests` keeps the two in step):

- `WareFlow.exe`, the game: the only program the launch option names. `UnityCrashHandler64.exe` beside it is Unity's
  crash handler, which runs alongside the game and writes a report if it crashes.
- `UnityPlayer.dll`, `WareFlow_Data\` (the game's code, scene and resources) and `MonoBleedingEdge\` (the Mono runtime).
- `D3D12\D3D12Core.dll`, `dstorage.dll` and `dstoragecore.dll`: Microsoft's DirectX 12 Agility SDK and DirectStorage
  runtimes, which Unity's player carries.
- `nvngx_dlss.dll`, `NVUnityPlugin.dll` and `AMDUnityPlugin.dll`: NVIDIA DLSS and AMD FSR 2 for the Upscaling setting,
  with Unity's plugins for them (from the engine's NVIDIA and AMD modules).
- `SOUND-CREDITS.md`, `OFL.txt` and `THIRD-PARTY-NOTICES.txt`: the credits and licences (a build without one fails).
- Never: `WareFlow_BackUpThisFolder_ButDontShipItWithYourGame\` (the debugging files Unity leaves beside a build,
  which staging leaves out), `latest.yml`, the installer, logs, saves or screenshots.

The 2.2.0 GitHub player with DLSS and FSR 2 is 194 files, about 167 MB (175 million bytes) without that folder, 66 MB
of it the three upscaler libraries; the Steam depot should come out about the same.

## The depot check (`unity/Steam/steam-validate.ps1`)

`steam-depot.ps1` and `steampipe-scripts.ps1` run the same checks (`unity/Steam/SteamDepot.psm1`). They read only
the folder and this repository (`Game/GameVersion.cs`, `ProjectVersion.txt`, the credits and licences under Assets),
never follow a link out of the folder and never open a save. Each failure says how to fix it, and the script exits 1.
A folder fails when it:

- is not a folder, or holds a link or junction;
- holds anything at its root besides the player's own files (the list above);
- lacks `WareFlow.exe`, `UnityPlayer.dll`, `WareFlow_Data\` or `MonoBleedingEdge\`, or one of them is empty;
- lacks a file the player cannot start without (`app.info`, `boot.config`, `ScriptingAssemblies.json`, the game's
  assemblies, Unity's default resources, Mono's runtime, the scene and its settings);
- lacks an assembly `ScriptingAssemblies.json` names;
- has a company or product in `app.info` other than `Game/GameVersion.cs`'s;
- holds a version other than `Game/GameVersion.cs`'s in the player's settings (a warning only when the player is
  packed, so its version can't be read);
- was not built as the Steam copy: `BuildChannel.Steam` in its `WareFlow_Data\Managed\WareFlow.Game.dll` is not
  compiled as true (read from the assembly's code without loading or running it);
- is a Development Build (a debugger or profiler connection in `boot.config`);
- lacks one of the three credit and licence files, or has one that differs from its source under Assets;
- holds any other program than `WareFlow.exe` and `UnityCrashHandler64.exe` (`.exe`, `.msi`, `.bat`, `.cmd`,
  `.ps1`, `.psm1`, `.vbs`, `.com`, `.scr`, `.lnk`);
- holds anything that must never ship: `.env` files, keys and certificates, Steam login and Steam Guard files
  (`config.vdf`, `loginusers.vdf`, `ssfn*`), `.vdf` build scripts, `steam_appid.txt` and the Steamworks library,
  `.git` and editor folders, Unity project and source files, Unity's "don't ship" folders, debug symbols and the
  Direct3D 12 debug layer, logs and crash dumps, archives, `latest.yml` and other updater files, a `saves` folder,
  slots and their copies, `settings.json`, `window-state.json` and `profile.json`, exported careers, any other JSON,
  bench results and pictures;
- is under 50 MB (over 400 MB is a warning);
- has a `WareFlow.exe` that is not a 64-bit Windows program, or was made with another Unity than `ProjectVersion.txt`'s.

`WareFlow.exe` not being code-signed is a warning only (below). Run on the default depot, the check also compares it
with `depot-manifest.json`, which lists each file's path, size and SHA-256 with one hash of the whole content, the
version, the Unity version, the commit and whether the tree had uncommitted changes. To check a copy Steam installed
against the depot that was staged:

```powershell
pwsh unity/Steam/steam-validate.ps1 -Folder 'C:\Program Files (x86)\Steam\steamapps\common\WareFlow' -Compare unity/Build/Steam/depot-manifest.json
```

`pwsh unity/Steam/steam-selftest.ps1` tests the scripts themselves on made-up folders in `%TEMP%` (no Pester needed).

## Launch model

- **No administrator rights.** The game writes only to the player's own `AppData\LocalLow`, never to the install
  folder.
- **Working directory.** Not needed: Unity finds `WareFlow_Data` beside the exe. Leave it empty in Steamworks.
- **Offline.** The Steam build makes no web request; the sound credits' links open the browser only when clicked.
  Unity's own hardware statistics are on in Player Settings (`submitAnalytics: 1` in `ProjectSettings.asset`); what
  the engine sends with them is **not checked**.
- **Quitting.** Quit on the title screen, Main menu in the account menu, or closing the window: the career on screen
  is saved on the way out, as it is every 30 seconds of play and when the window is minimised.
- **One copy.** A second launch brings the running window forward and quits.
- **Uninstall.** Steam removes the install folder; the saves, settings, profile and log stay in `LocalLow`.
- **Code signing.** `WareFlow.exe` is not signed; Steam doesn't need it (it matters only for the GitHub download's
  SmartScreen prompt). Its file properties show Unity's engine version; the title screen shows the game's.
- **Logs.** `Player.log` (this launch) and `Player-prev.log` (the one before) in
  `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\`. Settings → Advanced → Problem report (Save a report) puts them
  in a zip the player saves where they choose, with the version, the commit the build was made from, the computer's
  details, the settings and a list of the saves folder, and the saved game only if they switch on "Saved game in the
  report"; nothing is sent. After a run that did not close normally (a crash, or a stop from outside), the title
  screen offers the same report. The log's folder follows the company and product names in Player Settings; the saves
  folder is pinned and does not.

## Versions and the two channels

- One version per content, from `Game/GameVersion.cs`. A commit that goes to both channels has one version; a
  Steam-only fix still takes a new patch number, so the GitHub release after it doesn't repeat one.
- The GitHub copy is built and published from the PC on Andrew's word: the player, `build-installer.ps1 -LatestYml`,
  then a release on wareflow-releases. No workflow builds it.
- The Steam build: build, check, stage (`steam-depot.ps1`), `unity/Steam/steampipe-scripts.ps1`, then Andrew runs
  steamcmd ([steamworks-setup.md](steamworks-setup.md)). An upload needs a clean Git tree, a depot staged from that
  very commit and a player built from the same game code (its build stamp, `WareFlow_Data/build-info.json`, names the
  commit), and each build's Desc on Steam names the version and the commit the player was built from. No tag, no workflow run, no GitHub
  release.

## CI

No GitHub workflow builds or checks the Unity player or the Steam depot: the runners have no Unity editor.
`.github/workflows/unity-sim.yml` runs the simulation's tests (`SteamDepotScriptTests` and `SteamDocsTests` among them)
and the acceptance scenario on pushes and pull requests that touch `unity/`, and at night the whole suite and the
peaks suite. `.github/workflows/windows.yml` builds only the 1.x Electron game, and only on Run workflow or a pull
request that touches its files ([README.md](README.md), "The 1.x workflows"); what this heading said about it for
1.x, with freeing artifact storage, is in the 1.x page in Git.
