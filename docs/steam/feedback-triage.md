# Feedback triage

How playtest and early-access reports are sorted and handled. Summaries report what testers said and did;
no scores or counts are invented, and a quantitative claim needs the raw answers behind it.

## Severity

| Level | Means | Examples | Before paid launch |
| --- | --- | --- | --- |
| P0 | save loss, security, crash on launch | a career gone after an update; the game won't start on a supported PC | fix, always |
| P1 | progression blocked | a goal that can't complete; a truck stuck forever; bankruptcy from a false alert | fix |
| P2 | UX or performance | a control nobody finds; text unreadable at 1366×768; below 30 fps at minimum spec | fix the ones most testers hit |
| P3 | cosmetic | a label overlapping in one view; a sound too loud | when convenient |

## Reproducing a report

1. Version (title screen), Windows version, GPU, resolution and display scaling, graphics setting.
2. The exported save, if the tester offered one: import it into a spare slot (Import save) on a test PC,
   never into a real career.
3. For a simulation problem, a seed: `wareflow-sim career <hours> <seed>` or `wareflow-sim soak <sim minutes>`
   reproduces headless runs deterministically (unity/README.md, "The headless tools"); turn a confirmed bug into a
   seeded test in `unity/Sim/WareFlow.Sim.Tests`.
4. For anything else, the tester's problem report (Settings → Advanced → Problem report): `Player.log` and
   `Player-prev.log`, the version, the commit, the computer and the settings, and the save only if they switched it
   on. Without one, ask for `Player.log` from `%USERPROFILE%\AppData\LocalLow\WareFlow\WareFlow\`, not the whole
   folder.

## Log

| # | Date | Version | Tester | Report (their words, short) | Severity | Reproduced | Fix / commit | Status |
| --- | --- | --- | --- | --- | --- | --- | --- | --- |
| | | | | | | | | |

Keep release notes and the known-issues list in [release-checklist.md](release-checklist.md) in step with
this log.
