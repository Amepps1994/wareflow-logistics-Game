# Baseline and gap analysis (2026-10-15)

> **Electron-era record (1.x).** The baseline of the 1.4.0 Electron game on 2026-10-15, kept as written; none of its
> tools, sizes or folders are the Unity game's (2.x). For 2.x start at [README.md](README.md).

Where WareFlow stood when the Steam launch work started, measured on the developer's PC, and what was
missing. Labels: **VERIFIED IN CODE**, **PASSED AUTOMATED TEST**, **MANUALLY TESTED**, **REQUIRES HUMAN
CHECK**, **UNKNOWN**, **BLOCKED**.

## Source and tools

| | |
| --- | --- |
| Checkout | `C:\Users\andre\Documents\GitHub\wareflow-logistics-command`, worktree `.worktrees\steam-launch` |
| Branch | `steam-launch-readiness`, cut from `origin/main` at `727454b822c22a6f44141b9a3891e40e03018b79` (clean, local only, no upstream) |
| Version | `1.4.0` in `package.json`; v1.4.0 is published on `Amepps1994/wareflow-releases` and the game repo (tag `v1.4.0` = `727454b`) |
| Tools | Node 26.11.1, npm 11.20.0, Electron 44.7.0 (Chromium 152), electron-builder 26.15.3, TypeScript 6 / 7 native, Vite 8 |
| PC | Windows 11 Pro 26300, Intel Core Ultra 7 270K Plus, 64 GB, NVIDIA RTX 5070 Ti (driver 32.0.16.1742) + Intel Graphics, 3840×2160 60 Hz at 150 % scaling; shell not elevated |

Other worktrees (`steam-polish`, `review-fixes`, `desktop-dx12`) and the main working tree
(`release-fixes-1.4.0`) were left untouched.

## Architecture and release channels (VERIFIED IN CODE)

- Electron shell `desktop/main.mjs` serves the Vite build from `wareflow://game/` (fixed origin, so
  `localStorage` saves persist), sandboxed page, `contextIsolation`, no `nodeIntegration`, CSP, navigation
  locked to the game, origin-checked IPC (`fromGame`), one instance at a time.
- **GitHub channel**: `npm run desktop:win` → NSIS installer + portable exe in `release/`; installed copies
  update from `Amepps1994/wareflow-releases` via `desktop/updates.mjs` (electron-updater, SHA-512 checked).
- **Steam channel**: `npm run desktop:steam` → `release-steam/win-unpacked/` (`electron-builder.steam.yml`:
  `dir` target only, `publish: null`, `extraMetadata.wareflowChannel: steam`). `distributionChannel()` also
  treats a copy started with `SteamAppId` (≠ 0) as Steam. Either way the GitHub updater never starts and
  the page gets no update calls (`desktop/preload.cjs`).
- Saves: versioned JSON in `localStorage` (`wareflow.save`, `.2`, `.3`, backups, settings, profile) under
  the Electron profile `%APPDATA%\WareFlow` (productName), shared by every copy on the PC. See
  [save-integrity-and-cloud-options.md](save-integrity-and-cloud-options.md).

## Baseline results (before any change)

| Command | Result |
| --- | --- |
| `npm.cmd run check` (typecheck, lint, unit tests, acceptance) | PASSED AUTOMATED TEST: 433/433 tests, 19/19 acceptance checks |
| `npm.cmd run desktop:steam` | PASSED: 6 s, 72 files, 390.2 MB |
| `node scripts/desktop-smoke.mjs release-steam/win-unpacked/WareFlow.exe` | PASSED twice: WebGL, fonts, audio, save kept, channel `steam`, no `app-update.yml`, no update calls |
| Two builds of the same commit | identical, file for file (content SHA-256 `800240…d01e`): the Steam folder builds reproducibly on this PC |
| `desktop-update-test.mjs` (1.4.0 → 1.4.1 with save) | not run locally (it installs over this user's copy of the game, see Phase A); PASSED on CI in run 38699538983 (2026-10-15) |

### GitHub Actions history (read with `gh run list`, `gh run view`)

| Run | When | What failed | Kind |
| --- | --- | --- | --- |
| CI 38643578314, Windows 38643578285 (main `727454b`) | 14 Oct 21:52 | `actions/upload-artifact` | artifact storage quota, not a build or test failure |
| CI/Windows on `review-fixes` (2 runs) | 14 Oct 20:56–21:08 | upload-artifact | same quota |
| Windows 38699538983 (main, Publish) | 15 Oct 07:33 | nothing: built, smoke-tested, update-tested, published v1.4.0 | success |
| Windows 38731986726 (tag `v1.4.0`) | 15 Oct 12:05 | "Check the release can be published" | the duplicate-version guard, by design |

Artifact storage now (15 Oct): 35 unexpired artifacts, **491 MB**, two of them the 224 MB Windows builds
(11969488481 expires 22 Oct, 11778809493 expires 11 Nov). If the account's limit is GitHub Free's
500 MB, the next Windows run's 224 MB upload can hit the quota again (**REQUIRES HUMAN CHECK**: the plan's
limit). Deleting is the owner's call; the command is in [steam-build-and-qa.md](steam-build-and-qa.md#ci).

## Earlier report claims

| Claim | Now |
| --- | --- |
| 433 unit tests, 19/19 acceptance | DONE (re-run; now 448 tests with this branch's additions) |
| Installer and portable package | DONE (re-built locally, 23 s) |
| Steam folder packages and passes the smoke test twice | DONE (now also validated file by file and smoke-tested with a hard kill) |
| Updater 1.4.0 → 1.4.1 keeps a save | DONE on CI 15 Oct; not re-run locally on purpose |
| Artifact quota failure resolved | PARTLY: the 15 Oct run uploaded, but storage is at 491 MB again |
| CC BY-SA audio needs checking | DONE as research: see [licensing-findings.md](licensing-findings.md), owner decision needed |
| 2–5 h before repetition, $7.99–9.99 | UNKNOWN: owner estimates, not measured |

## Gaps found, by priority

| # | Gap | Risk | Evidence | Status / owner |
| --- | --- | --- | --- | --- |
| 1 | A save made in the 4 s before a hard stop (Task Manager, forced shutdown, crash) was lost | P0 save loss | kill probe: lost at 0–4 s, kept at 8 s; smoke launch 3/4 | **FIXED** (flush after each save), PASSED AUTOMATED TEST |
| 2 | No check of what the Steam depot folder holds | wrong files on Steam | — | **FIXED**: `npm run steam:validate` |
| 3 | WareFlow.exe says CompanyName "GitHub, Inc." | looks wrong in Task Manager / properties | `VersionInfo` | **FIXED** (author `WareFlow`); final publisher name is the owner's |
| 4 | `desktop-update-test.mjs` installs over the player's copy if run on their PC | damages an installed game | script reads `%LOCALAPPDATA%\Programs\WareFlow` | **FIXED**: CI only, or `--allow-install` |
| 5 | Sounds' licences: two marked CC BY-SA 4.0 via a pack whose sources are CC0; AltSFX set is CC BY 3.0 although marked CC0 | legal | upstream files read | REQUIRES HUMAN CHECK, see licensing |
| 6 | Secondary and status text below 4.5:1 on tinted panels; white on green badge 3.5:1 | readability | UI audit, 59 shots | **FIXED** (tokens) |
| 7 | No SteamPipe scripts or Steamworks runbook | can't upload | — | **DONE** (templates, helper, runbook); upload BLOCKED on App ID |
| 8 | Steam client install, offline start, update, uninstall not tested | Valve review, players | needs Steamworks | BLOCKED (human, Steamworks account) |
| 9 | Hardware requirements unmeasured on low-end PCs | store claims | one PC measured | PROVISIONAL |
| 9a | On Intel integrated graphics the GPU process grows to ~4.4 GB over 18 min before it is freed | memory pressure on 8 GB laptops | 20-min session; ruled out the game's own GPU objects, NVIDIA, software rendering | OPEN (P2), REQUIRES HUMAN CHECK on a laptop |
| 10 | Store page, capsules, trailer, playtest | launch | — | drafts DONE; art and playtest are human work |
| 11 | WareFlow.exe unsigned | SmartScreen outside Steam | `Get-AuthenticodeSignature` | optional for Steam; owner decision |

## Needs a Steamworks account or a person

App ID and depot ID, Steam Direct fee, partner agreements, tax and bank details, build-account
permissions and Steam Guard, the first SteamPipe upload, installing through the Steam client, Steam Cloud
settings, store page and capsule art, the content survey, Valve's store and build reviews, pricing, the
release date, the Playtest, and pressing Release. See [steamworks-setup.md](steamworks-setup.md) and
[steamworks-approval-runbook.md](steamworks-approval-runbook.md).
