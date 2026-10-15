# Steamworks and SteamPipe setup

A runbook for getting the Steam build onto Steam once the game has a Steamworks app. Every step marked
**HUMAN ACTION REQUIRED** needs the developer's Steamworks account and can't be done from this repository.
Nothing here has been done yet: there is no App ID, depot ID, upload or Valve review so far.

Sources: Valve's SteamPipe, Playtest, Cloud, store and release documentation, read on 2026-10-15
(partner.steamgames.com/doc/sdk/uploading and the pages linked from it). Steamworks menu labels change from
time to time; if one below doesn't match, the page title in Valve's docs is the thing to look for.

## 1. Create the app (HUMAN ACTION REQUIRED)

1. Sign in to partner.steamgames.com with the account that will own the game. Finish Steam Direct
   onboarding: the partner agreement, identity verification, tax and bank information, and the Steam Direct
   fee for one app. Valve can take some days to confirm these.
2. Create the app. Steamworks gives it an **App ID** and usually one Windows depot, **App ID + 1**.
3. Add a dedicated **build account** (a separate Steam account) under Users & Permissions with only
   "Edit App Metadata" and "Publish App Changes To Steam" for this app, and Steam Guard on. Builds are
   uploaded with it, so a leaked build login can't change prices or the store page.

## 2. Depot, launch option, packages (HUMAN ACTION REQUIRED)

1. **App Admin → SteamPipe → Depots**: note the depot ID. Set it to Windows, 64-bit. One depot holds the
   whole game; no shared redistributables are needed (Electron brings its own runtime).
2. **App Admin → Installation → General Installation**: install folder `WareFlow`; add a launch option:
   executable `WareFlow.exe` (relative to the install folder, no path), no arguments, operating system
   Windows, CPU 64-bit, description "Play WareFlow". Leave the working directory empty.
3. **Associated Packages & DLC**: check the depot is in the store package (and in the developer comp
   package Steamworks creates), so owners and your test accounts get it.
4. Optional, only if wanted later: Steam Cloud (see
   [save-integrity-and-cloud-options.md](save-integrity-and-cloud-options.md); not recommended for the
   first playtest), achievements, rich presence. SteamPipe distribution needs none of these; they are
   separate features and the store page must not mention them until they work.
5. **Publish** the Steamworks changes (Publish tab, "Prepare for publishing", review the diff, publish).
   Only publish after reviewing what changed: this changes what Steam serves.

Keep the IDs out of tracked files if you prefer; the helper below takes them as arguments or from
`STEAM_APP_ID` / `STEAM_DEPOT_ID`.

## 3. A preview build (nothing uploaded)

1. Download the **Steamworks SDK** from Steamworks (Downloads) and unzip it, e.g. to `C:\SteamworksSDK`.
   The uploader is `tools\ContentBuilder\builder\steamcmd.exe`.
2. In the repository:

   ```powershell
   npm.cmd run desktop:steam
   npm.cmd run steam:validate
   npm.cmd run steam:scripts -- --app <App ID> --depot <depot ID>
   ```

   `scripts/steampipe-scripts.mjs` checks the folder again, refuses placeholders, Valve's example App ID
   480, an App ID equal to the depot ID and the default branch, then writes
   `release-steam\steampipe\scripts\app_build_<App ID>.vdf` and `depot_build_<depot ID>.vdf` from
   [steam/steamworks-templates](../../steam/steamworks-templates/) with `"Preview" "1"`, absolute
   `ContentRoot` (`release-steam\win-unpacked\`) and `BuildOutput` paths, backslashes doubled as VDF needs.
   The depot script maps every file under ContentRoot to the depot root, so WareFlow.exe lands at the
   install folder's root.
3. Run the command it prints, typing the password and Steam Guard code when steamcmd asks (never put them in
   the command line or a file; steamcmd keeps a login token in its own `config\config.vdf` afterwards):

   ```powershell
   & "C:\SteamworksSDK\tools\ContentBuilder\builder\steamcmd.exe" +login <build account> +run_app_build "<repo>\release-steam\steampipe\scripts\app_build_<App ID>.vdf" +quit
   ```

4. A preview writes only logs and a manifest to `release-steam\steampipe\output\`. Read the `.log` files
   there (errors show there, not in the console) and check the file count and size match
   `release-steam\steam-manifest.json` (72 files, about 390 MB for 1.4.0).

## 4. A real upload to a private beta branch (HUMAN ACTION REQUIRED to run)

1. **App Admin → SteamPipe → Builds**: create a beta branch, e.g. `internal`, with a password.
2. Commit everything (an upload needs a clean tree, so the build can be traced to a commit), then:

   ```powershell
   npm.cmd run desktop:steam
   npm.cmd run steam:validate
   npm.cmd run steam:scripts -- --app <App ID> --depot <depot ID> --upload --branch internal
   ```

   and run the steamcmd command it prints. `SetLive` sets the build live on `internal` after a successful
   upload. The **default** branch can't be set live from a script: Valve requires doing it by hand on the
   Builds page, which is the moment players get it.
3. The Desc of each build reads `WareFlow <version> <commit>`, so the Builds page shows which commit it is.

## Verify in the Steam client

On a PC signed in to a Steam account that owns the app (your developer account, or a key from the
developer comp package): Library → WareFlow → Properties → Betas → enter the `internal` password and pick the
branch. Then work through this list and note PASS/FAIL with the date, PC and build (Desc) in
[release-checklist.md](release-checklist.md).

- [ ] Steam installs WareFlow to a clean library folder. Then check the files against the build:
      `node scripts/steam-validate.mjs "<library>\steamapps\common\WareFlow" --compare release-steam\steam-manifest.json`
- [ ] The Play button starts the right WareFlow.exe, with no browser, developer tools or admin prompt.
- [ ] Fullscreen (F11, Alt+Enter, Settings → Display), windowed, sound, graphics settings and keyboard work.
- [ ] The first-run guided shift can be started, followed and finished (or skipped).
- [ ] A career survives quitting the game, restarting Steam and restarting the PC (Continue shows it).
- [ ] Steam's "Verify integrity of game files" leaves the career alone (saves are in `%APPDATA%\WareFlow`,
      outside the install folder).
- [ ] Upload a second build to `internal`; Steam updates the game and the career is still there.
- [ ] No GitHub update notice or update switch appears anywhere (title screen, Settings → Advanced).
- [ ] Steam in offline mode: the game starts and plays (the store page may only claim offline play if this passes).
- [ ] Uninstall, reinstall: the career comes back (saves were kept); note that, to remove saves, a player
      deletes `%APPDATA%\WareFlow` themselves.
- [ ] On a clean Windows 10 and a clean Windows 11 PC: launch, play ten minutes, quit; no crash dialog,
      no leftover WareFlow process in Task Manager.
- [ ] Steam's "Stop" button and Task Manager's End task: the next launch still has the career as of the last
      autosave (at most 30 s lost).
- [ ] Shift+Tab: note whether the Steam overlay appears. It isn't promised; Electron games often don't
      show it, and the store page shouldn't mention it.

A direct launch of WareFlow.exe (the smoke test) doesn't count for any of these.

## 5. Release gates (HUMAN ACTION REQUIRED)

Store page, content survey, Valve's store review and build review, Coming Soon for at least two weeks,
pricing and the release date, then Release App: see
[steamworks-approval-runbook.md](steamworks-approval-runbook.md). A Steam Playtest is a separate,
free app attached to the game: see [playtest-plan.md](playtest-plan.md#steam-playtest-setup).
