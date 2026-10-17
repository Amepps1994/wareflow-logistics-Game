# Release checklist

Fill in as each gate is passed: date, PC, build (the Desc on Steam's Builds page, `WareFlow <version>
<commit>`), who checked. A row stays NOT TESTED until someone actually did it.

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
- On Intel integrated graphics the GPU process's memory climbs to about 4.4 GB over ~18 minutes of play
  before the driver frees it (measured on Xe-LPG; under investigation, see performance-matrix.md).
- WareFlow.exe is not code-signed (matters only for the GitHub download's SmartScreen prompt).
