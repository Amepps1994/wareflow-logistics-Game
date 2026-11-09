# Steamworks and SteamPipe setup

A runbook for putting the Unity game's Steam build on Steam once the game has a Steamworks app. Each step marked
**ANDREW** needs his Steamworks account and can't be done from this repository. None of it has been done: there is
no App ID, depot ID, upload or Valve review yet.

> Electron-era: the 1.x version of this page is in Git: `git show 80ca2c3:docs/steam/steamworks-setup.md`.

Sources: Valve's SteamPipe, Playtest, Cloud, store and release documentation, read on 2026-10-15
(partner.steamgames.com/doc/sdk/uploading and the pages linked from it). Read them again before the first upload:
Steamworks menu labels change, and if one below doesn't match, look for the page title in Valve's docs.

## 1. Create the app (ANDREW)

1. Sign in to partner.steamgames.com with the account that will own the game. Finish Steam Direct onboarding: the
   partner agreement, identity verification, tax and bank information, and the Steam Direct fee for one app. Valve
   can take some days to confirm these.
2. Create the app. Steamworks gives it an **App ID** and usually one Windows depot, **App ID + 1**.
3. Add a separate **build account** (its own Steam account) under Users & Permissions with only "Edit App Metadata"
   and "Publish App Changes To Steam" for this app, and Steam Guard on. Builds are uploaded with it, so a leaked
   build login can't change prices or the store page.

## 2. Depot, launch option, packages (ANDREW)

1. **App Admin → SteamPipe → Depots**: note the depot ID and set it to Windows, 64-bit. One depot holds the whole
   game. Tick no redistributables: the player carries its own runtime (Mono, the DirectX 12 Agility SDK), which the
   clean Windows 10 and 11 checks below confirm.
2. **App Admin → Installation → General Installation**: install folder `WareFlow`; a launch option with executable
   `WareFlow.exe` (no path), no arguments, operating system Windows, CPU 64-bit, description "Play WareFlow". Leave
   the working directory empty. Never give it one of the check switches (`-wareflowSmoke`, `-wareflowSaveCheck`,
   `-wareflowSaveDir`, `-wareflowDevTools` and the like).
3. **Associated Packages & DLC**: check the depot is in the store package and in the developer comp package
   Steamworks makes, so owners and test accounts get it.
4. Later, and only if wanted: Steam Cloud ([save-integrity-and-cloud-options.md](save-integrity-and-cloud-options.md)),
   Steam achievements, rich presence. SteamPipe needs none of them, and the store page must not mention them until
   they work.
5. **Publish** the Steamworks changes (Publish tab, "Prepare for publishing", review the diff, publish), only after
   reviewing what changed: it changes what Steam serves.

The upload helper takes the IDs as arguments or from `STEAM_APP_ID` and `STEAM_DEPOT_ID`; keep them out of tracked
files if you prefer.

## 3. A preview build (nothing uploaded)

1. Download the **Steamworks SDK** from Steamworks (Downloads) and unzip it, for example to `C:\SteamworksSDK`. The
   uploader is `tools\ContentBuilder\builder\steamcmd.exe`.
2. In the repository, in PowerShell 7 (paths without spaces), build the Steam player and run its smoke and save
   checks as in [steam-build-and-qa.md](steam-build-and-qa.md), then:

   ```powershell
   pwsh unity/Steam/steam-depot.ps1 -Replace
   pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID>
   ```

   `steam-depot.ps1` stages the player into `unity\Build\Steam\depot\`, checks it and writes its manifest beside it.
   `steampipe-scripts.ps1` first refuses, before it reads or writes anything, an ID that is a placeholder or not a
   number, Valve's example App ID 480 (Spacewar), an App ID equal to the depot ID, `-Branch` without `-Upload` and the
   default branch (`default`, `public`). Then it checks the depot again and holds it to its manifest, and writes
   `unity\Build\Steam\steampipe\scripts\app_build_<App ID>.vdf` and `depot_build_<depot ID>.vdf` from
   [steam/steamworks-templates](../../steam/steamworks-templates/) with `"Preview" "1"`, absolute `ContentRoot`
   (`unity\Build\Steam\depot\`) and `BuildOutput` paths, and backslashes doubled as VDF needs. Every file under
   ContentRoot goes to the depot root, so `WareFlow.exe` lands at the install folder's root. It never logs in, never
   runs steamcmd and never uploads.
3. Run the command it prints, typing the password and Steam Guard code when steamcmd asks (never put them on the
   command line or in a file; steamcmd keeps a login token in its own `config\config.vdf` afterwards):

   ```powershell
   & 'C:\SteamworksSDK\tools\ContentBuilder\builder\steamcmd.exe' +login <build account> +run_app_build "<repo>\unity\Build\Steam\steampipe\scripts\app_build_<App ID>.vdf" +quit
   ```

4. A preview writes only logs and a manifest to `unity\Build\Steam\steampipe\output\`. Read the `.log` files there
   (errors show there, not in the console) and check that the file count and size match
   `unity\Build\Steam\depot-manifest.json` (about 194 files and 167 MB for 2.2.0 with DLSS and FSR 2).

## 4. A real upload to a private beta branch (ANDREW runs it)

1. **App Admin → SteamPipe → Builds**: create a beta branch, for example `internal`, with a password.
2. Commit everything (an upload needs a clean tree, so the build traces to a commit; Unity re-saves some settings
   files when it builds: commit those that really changed, and one that only changes line endings no longer counts),
   build, check and stage as in section 3, then:

   ```powershell
   pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID> -Upload -Branch internal
   ```

   and run the steamcmd command it prints. It refuses a tree with uncommitted changes, a depot not staged from that
   commit, and a player with no build stamp, one built with uncommitted C# changes or one built from a commit whose
   game code (C# under Assets, the package list) differs from this one: build the Steam player again then. `SetLive` puts the build live on `internal` after a successful upload. The **default** branch can't
   be set live from a script: Valve requires that by hand on the Builds page, which is the moment players get it.
3. Each build's Desc reads `WareFlow <version> <commit>`, so the Builds page shows which commit it is.

## Verify in the Steam client

On a PC signed in to a Steam account that owns the app (the developer account, or a key from the developer comp
package): Library → WareFlow → Properties → Betas → enter the `internal` password and pick the branch. Then work
through this list and note PASS or FAIL with the date, PC and build (Desc) in [release-checklist.md](release-checklist.md).

- [ ] Steam installs WareFlow to a clean library folder. Check the files against the depot that was staged:
      `pwsh unity/Steam/steam-validate.ps1 -Folder '<library>\steamapps\common\WareFlow' -Compare unity/Build/Steam/depot-manifest.json`
- [ ] Play starts WareFlow.exe with no administrator prompt; the title screen shows the version uploaded.
- [ ] Fullscreen (F11, Alt+Enter, Settings → Display), windowed, sound, the Graphics settings and the keyboard work.
- [ ] The guided first shift can be started, followed and finished, or skipped.
- [ ] A career survives quitting the game, restarting Steam and restarting the PC (Continue shows it).
- [ ] Steam's "Verify integrity of game files" leaves the career alone (the saves are in
      `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves`, outside the install folder).
- [ ] A second build uploaded to `internal`: Steam updates the game and the career is still there.
- [ ] No update notice anywhere (the title screen, the top bar) and no Check for updates switch in Settings → Game.
- [ ] Steam in offline mode: the game starts and plays (the store page may claim offline play only if this passes).
- [ ] Uninstall, then reinstall: the career comes back. To remove saves, a player deletes the folder above themselves.
- [ ] On a clean Windows 10 PC and a clean Windows 11 PC: launch, play ten minutes, quit; no crash or missing-DLL
      dialog, and no `WareFlow.exe` or `UnityCrashHandler64.exe` left in Task Manager.
- [ ] Steam's Stop button, and Task Manager's End task: the next launch has the career as of the last autosave (at
      most 30 seconds of play lost); after End task the title screen also offers a problem report for the run that
      did not close.
- [ ] With the GitHub copy installed on the same PC: both show the same careers, and starting one while the other
      runs brings the running one forward.
- [ ] Settings → Advanced → Problem report (Save a report) writes a zip that holds `Player.log`, the version and the
      commit.
- [ ] Shift+Tab: note whether the Steam overlay appears. It isn't promised, and the store page doesn't mention it.

A direct launch of `WareFlow.exe` (the smoke and save checks) doesn't count for any of these.

## 5. Release gates (ANDREW)

Store page, content survey, Valve's store review and build review, Coming Soon for at least two weeks, pricing and
the release date, then Release App: see [steamworks-approval-runbook.md](steamworks-approval-runbook.md). A Steam
Playtest is a separate, free app attached to the game: see [playtest-plan.md](playtest-plan.md#steam-playtest-setup).
