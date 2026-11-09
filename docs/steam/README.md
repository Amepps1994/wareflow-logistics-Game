# WareFlow on Steam: start here

WareFlow 2.x is the Unity game in `unity/`. Most of this folder was written in October 2026 for the 1.x Electron
game; this page says which pages now describe the Unity game and which are kept as the 1.x record. Nothing has been
uploaded, submitted or published, and the game has no Steam App ID yet.

## The Unity game at a glance

| | |
| --- | --- |
| Version | `Game/GameVersion.cs` (2.2.0 on main; the next number comes with a publish, on Andrew's word) |
| Engine | Unity 6000.6.8f1, Windows 64-bit player (Mono) |
| Size | about 103 MB in 191 files (the 2.2.0 player, measured 9 November 2026) |
| Builds | the GitHub copy (WareFlow > Build Windows player → `unity/Build/WareFlow/`, then the installer) and the Steam build (WareFlow > Build Steam player → `unity/Build/WareFlow-Steam/`, staged into the depot folder `unity/Build/Steam/depot/`), from the same commit |
| Saves | `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves`, shared by both builds and pinned there whatever the publisher name becomes (`Game/DataFolder.cs`) |
| Log | `Player.log` and `Player-prev.log` in `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\` (Unity's; this folder follows the company and product names in Player Settings) |
| Network | the GitHub copy's update check at launch (`Game/UpdateCheck.cs`), nothing else; the Steam build makes no request |
| Steam features | none: no Steamworks code, Steam Cloud, Steam achievements or overlay work |
| The career | 18 goals in three chapters, 30 achievements kept in the game, four sites, a ten-step guided first shift |

## The pages

| Page | What it covers | State |
| --- | --- | --- |
| [steam-build-and-qa.md](steam-build-and-qa.md) | building, staging and checking the Steam depot | 2.x |
| [steamworks-setup.md](steamworks-setup.md) | Steamworks, SteamPipe and the Steam client checks | 2.x |
| [save-integrity-and-cloud-options.md](save-integrity-and-cloud-options.md) | where a player's data lives; Steam Cloud | 2.x |
| [release-checklist.md](release-checklist.md) | the release gates and known limitations | 2.x; the 1.x gates are in Git |
| [store-page-draft.md](store-page-draft.md) | store text, for Andrew to approve | 2.x draft |
| [steamworks-approval-runbook.md](steamworks-approval-runbook.md) | Valve's reviews, from onboarding to release | general, with 2.x notes |
| [marketing-assets-checklist.md](marketing-assets-checklist.md), [trailer-storyboard.md](trailer-storyboard.md) | store art, screenshots, the trailer | general, with 2.x notes |
| [licensing-findings.md](licensing-findings.md), [asset-license-inventory.csv](asset-license-inventory.csv) | what ships, on what terms | 1.x findings and a 2.x section |
| [playtest-plan.md](playtest-plan.md), [playtest-observer-notes.md](playtest-observer-notes.md), [playtest-survey.md](playtest-survey.md), [feedback-triage.md](feedback-triage.md) | the playtest | general, with 2.x notes |
| [human-test-kit.md](human-test-kit.md) | checks only a person can do | section 0 is the 2.x laptop run; section 2 is Electron-era |
| [release-readiness.md](release-readiness.md), [baseline-and-gap-analysis.md](baseline-and-gap-analysis.md), [performance-matrix.md](performance-matrix.md), [ui-and-accessibility-qa.md](ui-and-accessibility-qa.md) | the 1.x launch study of October 2026 | **Electron-era record**, kept as written; not true of 2.x |

Each page rewritten for 2.x says where its 1.x text is: `git show 80ca2c3:docs/steam/<page>` (main at 2.2.0, where
every page here was still as the 1.x work left it).

In the CSV, the rows from "Barlow and Barlow Semi Condensed (Unity player)" down are the Unity player's. The rows
above them are the 1.x game's (paths under `src/`, `public/`, `desktop/`, `node_modules`, `resources/app.asar` and
`release-steam/`), except the store art row, which is made for neither yet.

The 1.x tools (`scripts/steam-validate.mjs`, `scripts/steampipe-scripts.mjs`, `scripts/desktop-*.mjs` and
`electron-builder.steam.yml`) work only on the Electron game. The Unity game's are in `unity/Steam/`, in PowerShell 7:
`steam-depot.ps1` stages and checks the depot, `steam-validate.ps1` checks a folder, `steampipe-scripts.ps1` fills
the VDF templates in `steam/steamworks-templates/`, and `steam-selftest.ps1` tests them (unity/README.md, "The Steam
depot").

## Left alone, for Andrew

- **The 1.x Windows app workflow** (`.github/workflows/windows.yml`). It runs on every push to main, so on every
  merge whatever it changes, on every `v*` tag, on pull requests that touch the Electron files, and on Run workflow.
  It builds and checks the 1.x Electron game and its Steam folder; it never builds the Unity game, which is built and
  published from the PC. On a 2.x tag its first check, "Check the release can be published", compares the tag with
  `package.json`, which still says 1.16.3, and stops ("Tag v2.1.0 does not match version 1.16.3 in package.json"), so
  every 2.x tag shows a failed run, and every merge spends Windows minutes on a game that is no longer released.
  Changing it changes what GitHub runs, so it waits for Andrew: leave it, keep it for Run workflow only (drop its
  `push` triggers for main and tags), or retire it. `.github/workflows/ci.yml` still runs the 1.x TypeScript checks
  on every push and pull request; it passes.
- **Store art**: the capsules, library art, icons, five or more screenshots and a trailer. None is made
  ([marketing-assets-checklist.md](marketing-assets-checklist.md)).
- **Achievement icons**: only if the game's 30 achievements become Steam achievements, which needs Steamworks code and
  the App ID; two icons each. Meanwhile the Goals page tells players "a Steam copy will unlock the same ones there"
  (`Game/HudOverlays.cs`, the Goals page's summary), which no build does: Andrew to say whether that line stays.
- **Steamworks and Steam Cloud**: the app, depot, launch option, build account, the first upload, the client checks
  and any Cloud set-up all need the App ID, which comes after Steam Direct onboarding
  ([steamworks-setup.md](steamworks-setup.md), sections 1 and 2). Cloud would now sync the save files themselves; the
  choice is in [save-integrity-and-cloud-options.md](save-integrity-and-cloud-options.md).
- **Unity's hardware statistics**: Player Settings has them on (`ProjectSettings.asset`, `submitAnalytics: 1`). What
  the engine sends with them, and so whether the store may say the game sends nothing, is not checked; turning them
  off would change the GitHub build too.
- **The store text** ([store-page-draft.md](store-page-draft.md)) waits for Andrew's approval; the system
  requirements stay TBD until a busy site has been benched.
