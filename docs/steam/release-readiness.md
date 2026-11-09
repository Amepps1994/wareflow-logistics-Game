# WareFlow on Steam: release readiness (2026-10-15)

> **Electron-era record (1.x).** This report is about the 1.4.0 Electron game on 2026-10-15 and is kept as written;
> its folders, sizes, commands and results are not true of the Unity game (2.x). The current state is in
> [README.md](README.md) and [release-checklist.md](release-checklist.md).

**Recommendation: GO FOR INTERNAL STEAM TEST** as soon as Steamworks gives the game an App ID. NO-GO for a
public playtest or a paid launch until the human-only items below are done. The Steam build is ready to
upload to a private branch; nothing has been uploaded, submitted, priced or published.

Labels: VERIFIED IN CODE · PASSED AUTOMATED TEST · MANUALLY TESTED · REQUIRES HUMAN CHECK · UNKNOWN · BLOCKED.

## A. Current state

- Branch `steam-launch-readiness` in `.worktrees\steam-launch`, cut from main `727454b` (= tag v1.4.0),
  committed locally only, not pushed. Version 1.4.0 (already released on GitHub; the next release needs a
  new version number, and the duplicate-version guard is unchanged).
- Channels: the GitHub installer and portable exe (`npm run desktop:win`, updates from
  `Amepps1994/wareflow-releases`) and the Steam folder (`npm run desktop:steam` →
  `release-steam\win-unpacked\`, 72 files, 390 MB, WareFlow.exe at the root, no updater).

## B. Changes made

| Area | Change | Files |
| --- | --- | --- |
| Steam folder check | `npm run steam:validate`: depot layout, Electron runtime, app.asar contents, channel and version, no updater files, only runtime dependencies, nothing that must never ship, exe version strings, icon and signature; a SHA-256 manifest and `--compare` for an installed copy | `scripts/steam-validate.mjs`, `tests/steamValidate.test.ts` |
| Smoke test | four launches, the third killed after saving; fails on any network request; checks exit codes; `--channel`, `--steam-env` | `scripts/desktop-smoke.mjs`, `desktop/main.mjs` (self-check only) |
| **Save durability** | each save, import and delete is written to disk at once in the desktop app; before, a save made in the 4 s before a hard stop was lost (measured) | `src/game/save/saveSystem.ts`, `src/game/desktop.ts`, `desktop/preload.cjs`, `desktop/main.mjs` |
| Save tests | a two-site career saved by the v1.4.0 release's own code loads and plays; full disk; newer-version saves; settings and profile kept apart | `tests/saveSafety.test.ts`, `tests/fixtures/saves/`, `scripts/save-fixture.ts` |
| SteamPipe | VDF templates with placeholders; `npm run steam:scripts` fills them for a real App ID, preview unless `--upload`, never logs in or uploads | `steam/steamworks-templates/`, `scripts/steampipe-scripts.mjs`, `tests/steampipe.test.ts` |
| Readability | 131 low-contrast texts → 0 (secondary text, badges, status text, trait chips, focus ring); staff names no longer cut in the narrow column | `src/styles/tokens.css`, `global.css`, 6 CSS modules |
| Exe metadata | CompanyName "WareFlow" instead of Electron's "GitHub, Inc." (package.json `author`) | `package.json` |
| Safety | the update test, which installs over the player's copy, runs only on CI or with `--allow-install` | `scripts/desktop-update-test.mjs` |
| CI | Windows workflow validates the Steam folder and smoke-tests both builds the Steam way | `.github/workflows/windows.yml` |
| Tools | benchmark (from the earlier DirectX 12 study, unchanged), long-session check, UI audit | `scripts/desktop-bench.mjs`, `scripts/bench/`, `scripts/desktop-session.mjs`, `scripts/ui-qa*` |
| Docs | this folder | `docs/steam/*` |

Already in place and not changed: the Steam build config, channel detection, the CSP and sandboxing, save
versioning and migrations, Compact/Standard/Large UI sizes, the clean view, the guided first shift, goals.
Compatibility: the save format is unchanged; the GitHub build's updater and installer are unchanged.

## C. Test results (this PC, 2026-10-15)

| Command | Result |
| --- | --- |
| `npm.cmd run check` | PASSED: typecheck, lint, 448/448 unit tests, 19/19 acceptance |
| `npm.cmd run desktop:steam` + `npm.cmd run steam:validate` | PASSED: 19 checks, 1 warning (WareFlow.exe unsigned); 72 files, 390.2 MB, content SHA-256 `9916c5c1…ef0a` |
| `desktop-smoke.mjs --channel steam` (Steam folder) | PASSED, 4 launches incl. hard kill |
| `desktop-smoke.mjs --channel github` and `--steam-env` (GitHub build), and from source | PASSED |
| Same smoke test with the save flush removed | FAILED as expected (control) |
| Two Steam builds of one commit | identical file for file |
| `sim:career 72`, `sim:soak 240`, `sim:traffic all 6 60` | completed; see [playtest-plan.md](playtest-plan.md) |
| UI audit, 59 screenshots | 0 low-contrast texts, no panel past the window, see [ui-and-accessibility-qa.md](ui-and-accessibility-qa.md) |
| Benchmark and long session | see [performance-matrix.md](performance-matrix.md) |
| `desktop-update-test.mjs` | not run here on purpose (installs over the user's copy); passed on CI 15 Oct |

**Every launch above is a direct launch of WareFlow.exe. Nothing has been installed or started through the
Steam client.**

## D. Steam launch checklist

| Milestone | State | Priority | Owner | Next step |
| --- | --- | --- | --- | --- |
| Reproducible Steam folder | COMPLETED | — | — | — |
| Folder validation and manifest | COMPLETED | — | — | — |
| Save safety (local) | COMPLETED | — | — | — |
| SteamPipe scripts | COMPLETED (templates, helper) | — | — | fill with real IDs |
| Steamworks app, depot, launch option | NOT STARTED | P0 | developer | [steamworks-setup.md](steamworks-setup.md) §1–2 |
| First upload to a private branch | BLOCKED (App ID) | P0 | developer | §3–4 |
| Steam client checks | BLOCKED (upload) | P0 | developer | "Verify in the Steam client" |
| Sound licences | PARTIAL (researched) | P0 before public builds | developer | choose option A/B/C in [licensing-findings.md](licensing-findings.md) |
| AI content disclosure | NOT STARTED | P1 | developer | content survey |
| Store page text | PARTIAL (draft) | P1 | developer | review [store-page-draft.md](store-page-draft.md) |
| Capsules, screenshots, trailer | NOT STARTED | P1 | developer / artist | [marketing-assets-checklist.md](marketing-assets-checklist.md) |
| System requirements | PARTIAL (one PC) | P1 | developer | a low-end laptop run |
| Playtest | NOT STARTED | P1 | developer | [playtest-plan.md](playtest-plan.md) |
| Valve reviews, price, date, release | NOT STARTED | P0 for launch | developer | [steamworks-approval-runbook.md](steamworks-approval-runbook.md) |
| Steam Cloud | DEFERRED (recommended) | P3 | developer | decide; [save-integrity-and-cloud-options.md](save-integrity-and-cloud-options.md) |
| Code signing | OPTIONAL | P3 | developer | only for the GitHub download |

## E. Licences, saves, security

- Open legal questions: the AltSFX set's CC BY 3.0 and the CC-Sounds repository's CC BY-SA 4.0 over
  CC0 originals (5 sound files); ffmpeg's AAC/H.264 codecs; the AI content disclosure. Recommended: rebuild
  the five sounds from their CC0 originals (needs a Freesound login).
- Steam Cloud: recommended to defer; nothing in the save format changed.
- Security: the Electron hardening (contextIsolation, sandbox, no nodeIntegration, CSP, navigation lock,
  origin-checked IPC) is unchanged; the one new IPC message (`wareflow:flush-storage`) is origin-checked and
  takes no arguments. The validator refuses Steam login files, keys and `.env` files in the depot.
- Sign-offs needed: sounds, codecs, AI disclosure, publisher name (`author`).

## F. Human actions required

1. Steam Direct onboarding and the app (agreements, identity, tax, bank, fee): partner.steamgames.com.
2. A build account with upload-only permissions and Steam Guard. Type its password into steamcmd only.
3. Give the App ID and depot ID to `npm.cmd run steam:scripts` (or set `STEAM_APP_ID`/`STEAM_DEPOT_ID`
   locally); never commit credentials.
4. Install through the Steam client on two PCs and work through the checklist.
5. Decide the sound licensing option, the AI disclosure, the publisher name, Steam Cloud (defer?).
6. Make the capsules and screenshots; review the store text; run the playtest.
7. A low-end laptop benchmark for the minimum specification.

## G. Release recommendation

**GO FOR INTERNAL STEAM TEST** (private branch, developer accounts). Residual risks:

1. **No Steam client test yet**: install, Play, update, verify, offline mode and uninstall are only
   reasoned from the build and direct launches (BLOCKED on an App ID).
2. **Sound licensing ambiguity** on 5 of 10 sounds (licensing-findings.md): resolve before any public build.
3. **Minimum spec unknown, and memory on Intel graphics**: measured on one high-end PC. On its Intel GPU the
   game's GPU process climbs to about 4.4 GB over 18 minutes before the driver hands it back (not seen on
   NVIDIA or in software; the game's own GPU objects stay constant). Check on an 8 GB laptop before a public build.
4. **No store assets** (capsules, five screenshots, trailer) and the content survey not done: Valve's store
   review can't start.
5. **GitHub Actions storage at 491 MB** of what may be a 500 MB limit: the next Windows workflow run can fail
   at its upload step (the GitHub channel, not Steam). Deleting old artifacts is the owner's call.

## H. Next three steps

```powershell
# 1. look at the work (local only)
Set-Location 'C:\Users\andre\Documents\GitHub\wareflow-logistics-command\.worktrees\steam-launch'
git log --oneline 727454b..HEAD
```

2. In Steamworks: finish onboarding, create the app, note the App ID and depot ID, set the launch option
   to `WareFlow.exe` (steamworks-setup.md §1–2).

```powershell
# 3. a preview build (uploads nothing), then run the steamcmd line it prints and read its logs
npm.cmd run desktop:steam; npm.cmd run steam:validate; npm.cmd run steam:scripts -- --app <App ID> --depot <depot ID>
```

## Documents

[Baseline and gaps](baseline-and-gap-analysis.md) · [Steam build and QA](steam-build-and-qa.md) ·
[Steamworks setup](steamworks-setup.md) · [Saves and Steam Cloud](save-integrity-and-cloud-options.md) ·
[Licensing findings](licensing-findings.md) and [inventory](asset-license-inventory.csv) ·
[UI and accessibility](ui-and-accessibility-qa.md) · [Performance](performance-matrix.md) ·
[Playtest plan](playtest-plan.md), [survey](playtest-survey.md), [triage](feedback-triage.md) ·
[Store page draft](store-page-draft.md) · [Marketing assets](marketing-assets-checklist.md) ·
[Trailer storyboard](trailer-storyboard.md) · [Approval runbook](steamworks-approval-runbook.md) ·
[Release checklist](release-checklist.md)
