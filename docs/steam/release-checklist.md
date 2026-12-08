# Release checklist

Fill in as each gate is passed: the date, the PC, the build (the Desc on Steam's Builds page, `WareFlow <version>
<commit>`) and who checked. A row stays NOT RUN until someone has done it.

> Electron-era: the 1.x gates (1.4.0 to 1.11.0) and the 1.x known limitations are in Git:
> `git show 80ca2c3:docs/steam/release-checklist.md`.

## Release gates for the Unity game (phase 3 of the post-2.2.0 plan, TO FILL: date)

| Gate | State | Evidence | Next step, owner |
| --- | --- | --- | --- |
| Simulation tests, acceptance, peaks | TO FILL (phase 1, 9 November: 974 passed, 0 failed; 19/19; all 426 peaks values equal the baseline) | `pwsh unity/Sim/test.ps1`; `wareflow-sim acceptance`; `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json` | Claude, each phase |
| Soak gate (stuck work, a stuck yard, invariant violations, game over) | TO FILL | `wareflow-sim soak <sim minutes> --gate`; `SoakGateTests` | Claude |
| Bookkeeping checks in the game | TO FILL | the debug panel's bookkeeping row, with developer tools on (`-wareflowDevTools`); `InvariantWatchTests`, `InvariantsTests` | Claude |
| Windows player builds; smoke check | TO FILL (phase 1: 103 MB, 0 errors logged) | `BuildTools.Windows`, `-wareflowSmoke` | Claude |
| Steam build: builds, smoke check says "the Steam copy", save and reload in the player | TO FILL | `BuildTools.Steam`, `-wareflowSmoke`, `-wareflowSaveCheck`; `BuildChannelTests`, `SaveCompareTests` | Claude; nothing uploaded |
| Steam depot staged and checked, with its manifest | TO FILL | `unity/Steam/steam-depot.ps1`, `steam-validate.ps1`; `SteamDepotScriptTests` | Claude |
| SteamPipe scripts refuse bad IDs and write a preview | TO FILL (no App ID, so made-up IDs in the self-test) | `unity/Steam/steampipe-scripts.ps1`, `steam-selftest.ps1` | Claude |
| Problem report: a zip of the log, version, commit and settings, the save only when asked; nothing sent | TO FILL | Settings → Advanced → Problem report; `ProblemReportTests` | Claude |
| Saves: 1.x exports and 2.x slots load; never half written | PASS (automated) | `SaveTests`, `SlotStoreTests`, `SafeFileTests` | — |
| Saves folder pinned whatever the publisher name | TO FILL | `DataFolderTests` | Claude |
| The Steam pages agree with the game (counts, site names, no 1.x tools) | TO FILL | `SteamDocsTests` | Claude |
| System requirements | TBD: no busy-site bench yet | [test-and-performance-plan.md](../unity/test-and-performance-plan.md), section 4; backlog BENCH-PC | Andrew at the PC, then a laptop ([human-test-kit.md](human-test-kit.md), section 0) |
| Steam client: install, launch, offline, overlay, update, uninstall | NOT RUN (no App ID) | [steamworks-setup.md](steamworks-setup.md#verify-in-the-steam-client) | Andrew, once a private branch exists |
| Independent players (10–20) | NOT RUN | [playtest-plan.md](playtest-plan.md) | Andrew |
| Headphones listening review | NOT RUN | [human-test-kit.md](human-test-kit.md), section 1 | Andrew |
| Sound provenance (5 of the 15 clips) | NEEDS SIGN-OFF | [licensing-findings.md](licensing-findings.md) | Andrew: option A, B or C |
| Unity runtime, Mono and DirectX redistributable terms | REQUIRES HUMAN CHECK | [asset-license-inventory.csv](asset-license-inventory.csv), the Unity rows | Andrew |
| What Unity's hardware statistics send (`submitAnalytics: 1`), and the privacy line | REQUIRES HUMAN CHECK | `unity/WareFlow/ProjectSettings/ProjectSettings.asset` | Andrew |
| The Goals page's "a Steam copy will unlock the same ones there" | OWNER DECISION: no build does it | `Game/HudOverlays.cs`, the Goals page's summary | Andrew |
| AI-assisted content disclosure | NEEDS OWNER DECISION | [licensing-findings.md](licensing-findings.md) (draft answer) | Andrew |
| Store text, art, price, release date, Valve's reviews | NOT SIGNED OFF | [store-page-draft.md](store-page-draft.md), [marketing-assets-checklist.md](marketing-assets-checklist.md) | Andrew |

## Before every Steam upload

In PowerShell 7, from the repository root (paths without spaces):

```powershell
git status                                  # clean: commit any settings file Unity really changed
pwsh unity/Sim/test.ps1
$unity = 'C:\Program Files\Unity\Hub\Editor\6000.6.12f1\Editor\Unity.exe'
$p = Start-Process $unity -Wait -PassThru -ArgumentList "-batchmode -quit -projectPath unity/WareFlow -executeMethod WareFlow.Game.EditorTools.BuildTools.Steam -logFile $PWD\unity\Build\steam-build.log"; $p.ExitCode
# then the smoke and save checks in steam-build-and-qa.md: both exit 0, and the smoke log says "the Steam copy"
pwsh unity/Steam/steam-depot.ps1 -Replace   # stages and checks unity\Build\Steam\depot, writes depot-manifest.json
pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID>                         # a preview first
pwsh unity/Steam/steampipe-scripts.ps1 -App <App ID> -Depot <depot ID> -Upload -Branch internal
```

## Pre-playtest freeze

- [ ] The build has a version and a commit (the title screen's version; the Steam Desc `WareFlow <version> <commit>`)
- [ ] Release notes and known limitations written honestly (below)
- [ ] Saves safe in every launch path tried: direct, Steam's Play, after a Steam update, after a hard stop
- [ ] Steam distribution checked once with real Steam credentials ([steamworks-setup.md](steamworks-setup.md#verify-in-the-steam-client))
- [ ] No update notice and no Check for updates switch in the Steam build (automated: the smoke log says "the Steam
      copy"; by eye: the title screen, Settings → Game)
- [ ] Third-party assets signed off ([licensing-findings.md](licensing-findings.md))
- [ ] Playtest capsules and icons uploaded
- [ ] Testers know how to report: [playtest-survey.md](playtest-survey.md), Settings → Advanced → Problem report, the
      version
- [ ] Every open issue has an owner and a severity ([feedback-triage.md](feedback-triage.md))

## Before the paid launch

- [ ] No open P0 or P1 ([feedback-triage.md](feedback-triage.md))
- [ ] System requirements measured at a busy site on real PCs, store text updated
- [ ] Store page matches the build: nothing listed that the build doesn't do
- [ ] Price and release date set by Andrew; Coming Soon live for at least two weeks
- [ ] Store review and build review approved
- [ ] The default branch's build set live by hand; a GitHub release of the same content uses the same version

## Known limitations (2.x)

- English only; Windows 10 and 11, 64-bit, only; mouse and keyboard (a touchscreen pans, zooms and turns); no gamepad.
- No Steam Cloud, Steam achievements, overlay work or rich presence; the 53 achievements are kept in the game.
- Saves are per PC (`%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\saves`); move them with Export and Import. A
  1.x career opens only from a file exported in 1.x.
- Not carried over from 1.x: the window zoom (Ctrl + and Ctrl −; Settings → Display → Interface size instead), the
  minimum window size, and the crash and not-responding dialogs (after a crash the title screen offers a problem
  report instead).
- Large forklift fleets (8 or more at one site) sometimes break a jam by one forklift passing through another, as in
  1.x (visible, not progression-blocking; `wareflow-sim traffic`).
- `WareFlow.exe` is not code-signed (it matters only for the GitHub download's SmartScreen prompt); its file
  properties show Unity's engine version, not the game's.
- System requirements not yet measured at a busy site.
