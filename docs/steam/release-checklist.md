# Release checklist

Fill in as each gate is passed: date, PC, build (the Desc on Steam's Builds page, `WareFlow <version>
<commit>`), who checked. A row stays NOT TESTED until someone actually did it.

## Release gates after 1.11.0 (2026-10-19, post-1.11 branch)

Each gate rechecked rather than carried forward: its state after 1.10, what was actually run now, the evidence, and
who does the next step. Details in [../post-v1.11-report.md](../post-v1.11-report.md).

| Gate | After 1.10 | Now (2026-10-19) | Evidence | Next step, owner |
| --- | --- | --- | --- | --- |
| Build, type check, lint, unit tests, acceptance | PASS | PASS: 640 tests, 19/19 acceptance, build | `npm.cmd run check`, `npm.cmd run build` | — |
| Desktop launch, sounds, saves survive a kill, no network requests | PASS | PASS (four launches; no network request) | `npm.cmd run desktop:smoke` | — |
| No save-loss bug; 1.4.0, 1.9.0, 1.10.0 saves load | PASS | PASS (automated), plus a save and load in an evening peak runs on identically (6 careers, and `tests/peaks.test.ts`) | `tests/saveSafety.test.ts`, `npm.cmd run sim:peaks` | — |
| No progression blocker, traffic deadlock or evening reputation collapse | PASS (10-hour traffic, careers) | PASS on the safety gates (0 invariant violations, orphans, cash faults, reload differences; no own-door job starved) in 36 multi-day runs; 0 traffic violations; grow careers collapsing 4 of 12 → 1 with the road-penalty fix. Two Regional gates miss by 6–13 % (approved trade-off) | `npm.cmd run sim:peaks` against `tests/fixtures/peaks/baseline-post-1.11.json`; `sim:traffic` | rerun before every dispatch change, Claude |
| Every dollar of cash in the books | not checked | PASS (automated, every sim second in the suite; two-site test) | `tests/ledger.test.ts` | — |
| Intel integrated GPU memory | BLOCKED (no 8 GB laptop) | Desktop Intel: the climb stops with the low-latency 3D view (Auto on Intel), same frame rate; **8 GB laptop still BLOCKED** | post-1.11 report C.4 | run [human-test-kit.md](human-test-kit.md) §2, owner or tester with the laptop |
| Steam folder packaging and validation | PASS (19 checks, unsigned exe warning) | PASS: 19 checks, 1 warning (exe not code-signed); Steam-channel smoke passed. Nothing uploaded | `electron-builder --config electron-builder.steam.yml`, `steam-validate.mjs`, smoke `--channel steam` | — |
| Steam client install, launch, offline, overlay, update, uninstall | NOT RUN (no App ID) | NOT RUN | [steamworks-setup.md](steamworks-setup.md) | owner, once Steamworks has an App ID and a private branch |
| Independent players (10–20) | NOT RUN | NOT RUN — REQUIRES HUMAN | [human-test-kit.md](human-test-kit.md) §4, [playtest-plan.md](playtest-plan.md) | owner |
| Headphones listening review | NOT RUN | NOT RUN — REQUIRES HUMAN | [human-test-kit.md](human-test-kit.md) §1 | owner |
| Sound provenance, codecs | NEEDS SIGN-OFF | NEEDS SIGN-OFF; a fourth AltSFX-derived file found (breakdown.mp3), inventory completed | [licensing-findings.md](licensing-findings.md) | owner (option A, B or C) |
| AI-assisted content disclosure | NEEDS OWNER DECISION | NEEDS OWNER DECISION (draft wording in licensing-findings.md) | — | owner |
| Store assets, price, release date, Valve review | NOT SIGNED OFF | NOT SIGNED OFF | [marketing-assets-checklist.md](marketing-assets-checklist.md) | owner |
| UI at 1280×720 to 2560×1440, Compact/Standard/Large, 125/150 % | PASS (automated) | PASS (automated: 66 screens, 0 low contrast, 0 past the edge, 0 tiny controls; Compact's 10.8 px text and 2 clipped list labels as before); reading by eye NOT RUN | `node scripts/ui-qa.mjs` | owner, by eye |

## Release gates after 1.10.0 (2026-10-19)

Rechecked on the post-1.10 branch (docs/post-v1.10-improvement-report.md). A gate is PASS only where something
was actually run; everything that needs a person, a Steam account or other hardware stays open.

| Gate | State | Evidence |
| --- | --- | --- |
| No save-loss bug, saves from 1.4.0 and 1.10.0 load | PASS (automated) | `tests/saveSafety.test.ts` (1.4.0 and 1.10.0 fixtures made with those releases' own code), smoke test hard kill |
| No progression blocker or game-breaking traffic deadlock | PASS (automated, 12 scenarios × 6 seeds and 5 × 18, 0 invariant violations; 72 career runs of 120 game h, none stuck; 1.10.0's evening reputation collapse at a grown site fixed) | traffic and career tables in the report |
| Intel integrated GPU memory on the minimum specification | BLOCKED / UNVERIFIED: no 8 GB laptop tested | report section 5; laptop procedure in master-pass-2026-10.md section 9 |
| Independent players finish the tutorial and understand the core loop | NOT RUN | [playtest-plan.md](playtest-plan.md) |
| Third-party rights (sound provenance, codecs) and AI disclosure | NEEDS OWNER SIGN-OFF | [licensing-findings.md](licensing-findings.md) |
| Steam client install, launch, offline, overlay | NOT RUN (no App ID) | [steamworks-setup.md](steamworks-setup.md) |
| Headphones listening review | NOT RUN | checklist in master-pass-2026-10.md section 6 |
| Store content, accessibility and privacy checklists | NOT SIGNED OFF | [marketing-assets-checklist.md](marketing-assets-checklist.md), [ui-and-accessibility-qa.md](ui-and-accessibility-qa.md) |

## Release criteria matrix (as of 2026-10-15)

| Gate | State | Evidence |
| --- | --- | --- |
| STEAM CLIENT INSTALL | NOT TESTED | needs an App ID and an upload |
| STEAM OFFLINE START | NOT TESTED in the Steam client; the game itself makes no network request (smoke test, both channels) | `desktop-smoke.mjs` network check |
| SAVE / QUIT / RESTART | PASS (direct launch, automated); NOT TESTED through Steam | smoke launches 1–4, including a hard kill |
| SAVE ACROSS STEAM UPDATE | NOT TESTED (Steam); the GitHub updater's 1.4.0 → 1.4.1 kept the save on CI | CI run 38699538983 |
| STORE ASSET REQUIREMENTS | BLOCKED (no art yet) | [marketing-assets-checklist.md](marketing-assets-checklist.md) |
| ATTRIBUTION AND LICENSING | NEEDS SIGN-OFF (sounds, codecs, AI disclosure) | [licensing-findings.md](licensing-findings.md) |
| SYSTEM REQUIREMENTS | PROVISIONAL (one PC: RTX 5070 Ti, Intel Xe-LPG, software) | [performance-matrix.md](performance-matrix.md) |
| PLAYTEST | NOT RUN | [playtest-plan.md](playtest-plan.md) |
| VALVE REVIEW | NOT SUBMITTED | [steamworks-approval-runbook.md](steamworks-approval-runbook.md) |

## Before every Steam upload

```powershell
git status                                   # clean
npm.cmd run check                            # typecheck, lint, unit tests, acceptance
npm.cmd run desktop:steam
npm.cmd run steam:validate                   # writes release-steam\steam-manifest.json
node scripts/desktop-smoke.mjs --channel steam release-steam/win-unpacked/WareFlow.exe
npm.cmd run steam:scripts -- --app <App ID> --depot <depot ID>             # preview first
npm.cmd run steam:scripts -- --app <App ID> --depot <depot ID> --upload --branch internal
```

## Pre-playtest freeze

- [ ] The build has a version and commit (title screen version; Steam Desc `WareFlow <version> <commit>`)
- [ ] Release notes and known limitations written honestly (below)
- [ ] Saves safe in every launch path tested: direct, Steam Play, after a Steam update, after a hard stop
- [ ] Steam distribution verified once with real Steam credentials (the client checklist in
      [steamworks-setup.md](steamworks-setup.md#verify-in-the-steam-client))
- [ ] No GitHub update notice in the Steam build (automated: smoke test; by eye: Settings → Advanced)
- [ ] Third-party assets signed off ([licensing-findings.md](licensing-findings.md))
- [ ] Playtest capsules and icons uploaded
- [ ] Testers know how to report: [playtest-survey.md](playtest-survey.md), exported save, version
- [ ] Every open issue has an owner and a severity ([feedback-triage.md](feedback-triage.md))

## Before the paid launch

- [ ] No open P0 or P1 ([feedback-triage.md](feedback-triage.md))
- [ ] Minimum and recommended specs confirmed on real PCs, store text updated
- [ ] Store page matches the build: nothing listed that the build doesn't do
- [ ] Price and release date set by the owner; Coming Soon live for at least two weeks
- [ ] Store review and build review approved
- [ ] The default branch build set live by hand; the GitHub channel's release (if any) uses the same version

## Known limitations (1.4.0 + this branch)

- English only; Windows 10/11 64-bit only; mouse and keyboard (touch works), no gamepad.
- No Steam Cloud, achievements, overlay integration or rich presence.
- Saves are per PC (`%APPDATA%\WareFlow`); move them with Export and Import.
- Large forklift fleets (8+ on one site) sometimes resolve a jam by one forklift passing through another
  (visible, not progression-blocking; `npm.cmd run sim:traffic`).
- Without a usable GPU the game draws in software: about 23 fps on Low at 1080p, 31 fps at 720p.
- On Intel integrated graphics the GPU process's memory climbed while the game ran (about 2–5 MB a second on
  this PC's Intel Graphics, faster with a management page open) and was handed back at about 3.5 GB. Since the
  post-1.11 branch the 3D view is drawn as a low-latency canvas there (Settings → Display → Low-latency 3D view,
  Auto), which keeps it flat on this PC at the same frame rate; not yet measured on an 8 GB laptop, and other cards
  keep the old path unless the setting is turned on (see performance-matrix.md and the post-1.11 report).
- WareFlow.exe is not code-signed (matters only for the GitHub download's SmartScreen prompt).
