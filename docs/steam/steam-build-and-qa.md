# Steam build and local QA

How the Steam depot folder is built, what it must hold, and how it is checked before anything goes to
Steam. Everything here runs on the developer's PC and uploads nothing.

## Build, check, smoke-test

```powershell
Set-Location 'C:\Users\andre\Documents\GitHub\wareflow-logistics-command\.worktrees\steam-launch'
npm.cmd ci --no-audit --no-fund; node node_modules\electron\install.js   # once per lockfile; npm 11 skips Electron's install script
npm.cmd run desktop:steam                 # type-check, Vite build, package → release-steam\win-unpacked\
npm.cmd run steam:validate                # file-by-file check + release-steam\steam-manifest.json
node scripts/desktop-smoke.mjs --channel steam release-steam/win-unpacked/WareFlow.exe
```

`desktop:steam` takes about 6 s on this PC once dist/ is built. Two builds of the same commit come out
identical file for file (same content SHA-256), so a manifest identifies a build.

## What the depot holds (VERIFIED IN CODE, PASSED AUTOMATED TEST)

`release-steam\win-unpacked\` is the depot root: 72 files, 390 MB.

- `WareFlow.exe` at the root: the only program. The Steamworks launch option is just `WareFlow.exe`.
- Electron 44.7.0's runtime beside it (`resources.pak`, `icudtl.dat`, the V8 snapshots, `ffmpeg.dll`,
  the D3D compiler, SwiftShader/Vulkan for PCs without a usable GPU, `locales\*.pak`), `LICENSE.electron.txt`
  and `LICENSES.chromium.html`.
- `resources\app.asar`: the game (`dist/`: index.html, one JS and one CSS bundle, the Barlow fonts, the
  10 MP3s with `audio/CREDITS.md`, `THIRD-PARTY-NOTICES.md`), the desktop shell (`desktop/*.mjs`,
  `preload.cjs`, the window icon), the packaged `package.json` with `"wareflowChannel": "steam"`, and
  electron-updater's 16 runtime packages. electron-updater ships because `main.mjs` imports it, but in the
  Steam channel it is never started.
- No `app-update.yml`, no installer, uninstaller or `elevate.exe` (those are the GitHub build's).

## `npm run steam:validate` (scripts/steam-validate.mjs)

Reads only the folder and this repository's `package.json`, `package-lock.json`, `public/audio` and
`desktop/icon.ico`; never follows a link out of the folder; never opens a save. Each failure prints how to
fix it, and the script exits 1.

| Check | Fails when |
| --- | --- |
| exe, one-program | WareFlow.exe isn't at the root, or another `.exe/.msi/.bat/.cmd/.ps1/.vbs` is in the folder |
| runtime | an Electron file (compared with `node_modules/electron/dist`) or `locales/en-US.pak` is missing or empty |
| no-updater | any `.yml` (app-update.yml would turn the GitHub updater on) |
| asar, asar-contents, page, audio | app.asar unreadable; the desktop files, index.html, notices or credits missing; an asset index.html loads isn't inside; a sound differs from `public/audio` |
| channel, version, entry | packaged `wareflowChannel` isn't `steam`; version isn't package.json's; `main` isn't `desktop/main.mjs` |
| dependencies | a package in app.asar that package-lock.json marks as development only (React, Three.js… belong in the bundle) |
| forbidden | `.env*`, keys and certificate stores, SSH keys, `.npmrc`, Steam Guard `ssfn*` and `config.vdf`/`loginusers.vdf`, `.vdf` build scripts, `.git`, logs and dumps, archives, updater files, `window-state.json`/`result.json`, Electron profile folders (Local Storage, IndexedDB, caches), exported saves, source maps, source/doc folders, screenshots |
| exe-info, exe-icon | WareFlow.exe's ProductName/FileVersion don't match package.json; it doesn't carry every image of `desktop/icon.ico` |
| exe-company (warning) | CompanyName is empty or Electron's "GitHub, Inc." |
| signature (warning) | no Authenticode signature |

It also writes `release-steam\steam-manifest.json` (beside the folder, never inside it): every file's
path, size and SHA-256 in byte order, the version, the commit and whether the tree was dirty, and one
content SHA-256. To check a copy Steam installed against the build you uploaded:

```powershell
node scripts/steam-validate.mjs "C:\Program Files (x86)\Steam\steamapps\common\WareFlow" --compare release-steam\steam-manifest.json
```

## Smoke test (scripts/desktop-smoke.mjs)

Launches the exe four times with its data in a temporary folder (never `%APPDATA%\WareFlow`), then deletes
it. Launches 1, 2 and 4 quit by themselves; launch 3 is killed (`taskkill /F /T`) the moment it has saved,
and launch 4 must still find that save. Each launch checks: served from `wareflow://game/`, title screen
rendered, WebGL, the bundled fonts, a sound file, the desktop bridge, the Quit button, the version, exit
code 0, **no request to the network** (every Electron session is watched, so the game is shown to start and
run offline), no console errors, and per channel: Steam has no update calls and no `app-update.yml`, GitHub
has both. `--channel steam|github` fails on the wrong channel; `--steam-env` starts the game with the
variables the Steam client sets (`SteamAppId=480` etc.), which must switch any build to the Steam channel.

| Run (2026-10-15, this PC) | Result |
| --- | --- |
| `--channel steam release-steam/win-unpacked/WareFlow.exe` | PASSED (4 launches, ~1–2 s each) |
| `--channel github release/win-unpacked/WareFlow.exe` | PASSED |
| `--steam-env release/win-unpacked/WareFlow.exe` | PASSED: GitHub build started as Steam would → channel steam, updater off |
| Same run with the save flush removed (control) | FAILED as expected: launch 4 lost launch 3's save |

**This is a direct launch of WareFlow.exe, not a Steam client launch.** Installing and starting through the
Steam client is only verified by the checklist in [steamworks-setup.md](steamworks-setup.md#verify-in-the-steam-client).

## Launch model (A1)

- **UAC / admin**: none needed. The exe's manifest asks for `asInvoker` (no elevation), the smoke tests
  ran from a non-elevated shell, and saves go to the user's `%APPDATA%`. Steam installs it in the library
  folder.
- **Working directory**: irrelevant: main.mjs finds its files from its own location (`import.meta.url`)
  and `process.resourcesPath`, not the current directory.
- **Offline**: the game makes no network request in the Steam channel (smoke test). Fonts and sounds are
  bundled. Links (sound credits) open the default browser only when clicked.
- **Exit**: Quit on the title screen, Save and quit, or closing the window ends every process (exit code 0).
  A second launch only brings the open window forward (single-instance lock).
- **Uninstall**: Steam removes the install folder. Saves stay in `%APPDATA%\WareFlow` and come back on a
  reinstall (and are shared with a GitHub copy on the same PC).
- **Code signing**: WareFlow.exe is **not signed**. electron-builder prints "signing with signtool.exe" even
  with no certificate; `Get-AuthenticodeSignature` says NotSigned. Steam doesn't require a signature.
  Signing (an OV/EV certificate, `win.signtoolOptions` in electron-builder.yml) only matters for the GitHub
  download's SmartScreen warning; it's an owner decision with a yearly cost.
- **Icon and name**: the exe carries all 7 images of `desktop/icon.ico`; ProductName WareFlow, FileVersion
  = package.json version, CompanyName now `WareFlow` (package.json `author`; set your publisher name there).

## Versions and the two channels (A5)

- The GitHub channel only publishes from the **Windows app** workflow (tag `v<version>` or Run workflow on
  main with Publish ticked). Its first step refuses a tag that doesn't match package.json and a version
  already on `wareflow-releases`; that guard stopped the 15 Oct `v1.4.0` tag run and is unchanged.
- The Steam build has its own upload (`npm run steam:scripts`, below) and never touches GitHub releases.
  Uploading a revised Steam build: commit, `npm.cmd run desktop:steam`, `npm.cmd run steam:validate`,
  `npm.cmd run steam:scripts -- --app <id> --depot <id> --upload --branch <beta>`, then steamcmd. No tag, no
  workflow run, no GitHub release.
- A new player-facing version (either channel): bump `version` in package.json first. Keep one version
  number per content: if the same commit goes to both channels, use the same version; a Steam-only fix still
  gets a new patch number, so a later GitHub release of it doesn't collide with the guard.
- Building a Windows release without publishing: Run workflow with Publish unticked (artifact only), or build
  locally with `npm.cmd run desktop:win`.

## CI

`.github/workflows/windows.yml` now also validates the Steam folder (`node scripts/steam-validate.mjs`),
smoke-tests it with `--channel steam`, and smoke-tests the GitHub build with `--steam-env`. Artifacts are
kept 7 days (`retention-days: 7`, unchanged). Storage was 491 MB on 15 Oct (35 artifacts, two of 224 MB).
If the next run fails at "upload-artifact" with a quota message, that is storage, not the build. Freeing the
older Windows build (the owner's call; it can't be undone):

```powershell
gh api -X DELETE repos/Amepps1994/wareflow-logistics-Game/actions/artifacts/11778809493
```

`scripts/desktop-update-test.mjs` installs WareFlow over this Windows user's copy and updates it to a test
build, so it now runs only where `CI` is set (GitHub Actions) or with `--allow-install` on a test PC.
