# Human and hardware test kit (after 1.11.0)

The checks no script can pass for a person: listening with headphones, the 8 GB laptop run, hands-on Windows checks
and the playtest. Each says who does it, how long it takes, what to write down and where it goes. Nothing here is
marked done until someone has actually done it; the states are kept in [release-checklist.md](release-checklist.md).
Automated checks that support these (and what they cannot tell) are listed with each.

Use a scratch copy of a save for every check (Settings → Saves → Export, then Import into a spare slot). Never test
on a real career, and don't send a save that holds a name you would rather keep private.

> **2.x note (2026-11-09).** Sections 1, 3 and 4 hold for the Unity game, with these changes: Export and Import are on
> the title screen's save slots; the automated support is the Unity checks (`pwsh unity/Sim/test.ps1`, the smoke and
> save checks in [steam-build-and-qa.md](steam-build-and-qa.md)), not the `npm.cmd` scripts named below; and a tester
> sends Settings → Advanced → Problem report with any problem. Section 2 is the Electron-era laptop run (Chromium's
> GPU process); for 2.x use section 0.

## 0. The laptop run for the Unity game (the owner or a tester with the hardware, about 1 hour)

Why: the minimum specification stays TBD until a busy site has run on low-end hardware. Record the laptop as in
section 2.1. Copy a built player folder to the laptop (`unity/Build/WareFlow-Steam/`, or install the GitHub copy on a
laptop where nobody plays a career), then in PowerShell 7 (paths without spaces):

```powershell
$b = "$env:TEMP\wareflow-bench"; New-Item -ItemType Directory -Force $b | Out-Null
$exe = '<the folder>\WareFlow.exe'
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowBench $b\hub.csv -wareflowSaveDir $b\saves-hub -logFile $b\hub.log -screen-fullscreen 1 -screen-width 1920 -screen-height 1080"; $p.ExitCode
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowBench $b\classic.csv -wareflowBenchClassic -wareflowSaveDir $b\saves-classic -logFile $b\classic.log -screen-fullscreen 1 -screen-width 1920 -screen-height 1080"; $p.ExitCode
$p = Start-Process $exe -Wait -PassThru -ArgumentList "-wareflowLeakCheck $b\leaks.csv -wareflowSaveDir $b\saves-leaks -logFile $b\leaks.log"; $p.ExitCode
```

Each exits 0 when it ran through and quits by itself; keep the mouse off the window, and use the laptop's own screen
size if it has no 1920 × 1080. Every 5 minutes note Task Manager → Performance → Memory "In use" and "Committed".
Then 30 minutes of play by hand on a scratch career, as at the end of section 2.3 (1× and 8×, a page open half the
time, switch sites, alt-tab, minimise and restore, resize once), noting any stutter, black screen or freeze.

Send back the folder `$b` (the CSV files, the logs and anything else the runs wrote), the notes and the record from
2.1. The bench's scene is light (the parcel hub at 15:00 on day 1); the busy-site bench (backlog BENCH-PC) is still
to come and runs the same way once it exists. **State: NOT RUN — REQUIRES HARDWARE.**

## 1. Headphones listening review (a person, 20–30 minutes)

**Automated already (not proof of a good mix):** every sound has a file and a credit; voices are capped and cleaned
up; positional sounds pan with the camera's turn and fall off with distance; pause keeps only the ambience and the
sky; Sound off and volume 0 give no output; Ambience off mutes the loops; the audio suspends while the window is
hidden (`tests/audio.test.ts`, `npm.cmd run desktop:smoke`).

**Set-up:** closed-back or in-ear headphones, Windows volume at a comfortable level for music, the game at master
volume 70 %, Ambience on. A busy save with trucks at the doors (Southfield after a few game days, or any Regional
career). Write the headphone model on the sheet.

| # | Do this | Listen for |
| --- | --- | --- |
| 1 | Zoom to a truck idling at a door, then let it pull away | engine idle level against the yard; the drive-away fades, not cuts |
| 2 | Watch a truck reverse onto a door; turn the camera (Q/E) while it beeps | the reverse beep comes from the truck's side and moves as the camera turns |
| 3 | Follow a forklift (F) as it passes close to the camera | approach and pass-by: no jump in level, no click as it leaves range |
| 4 | Watch a forklift lift a pallet into a high rack | motor and hydraulics while stationary; the pallet's clunk not harsher than the rest |
| 5 | A conveyor under load, then empty, then paused, then at 8× | the belt loop rises and falls with load; silent when the loads stand; 8× not shrill |
| 6 | Rain (wait for it, or a rainy day): roof on, then lifted (C), then back | rain on the roof inside, outside rain outside; the switch is a cross-fade, not a jump |
| 7 | Many forklifts and trucks near and far (Regional) | nothing harsh or piercing in the mix; no single sound dominating |
| 8 | Master volume 0, 70 and 100; Ambience off and on | 0 is silent; 100 not distorted; Ambience off leaves the event sounds |
| 9 | Alt-tab away for a minute and back; minimise and restore | sound stops while hidden and comes back cleanly, no burst of queued sounds |
| 10 | Leave it running for 30 minutes at 1×, then 8× | anything that becomes tiring (a repeated sound, a loop with an audible seam) |
| 11 | Settings → Sound → credits | the credits list is there and readable |

**Record sheet** (one row per thing heard; FINE rows are welcome too):

| # | Site, zoom, what was happening | TOO LOUD / TOO QUIET / HARSH / MISSING / FINE | What you heard (your words) | Headphones |
| --- | --- | --- | --- | --- |
| | | | | |

A gain change in `scripts/build-audio.py` needs an audible problem written here first, a before/after listen and the
credits check. **State: NOT RUN — REQUIRES HUMAN.**

## 2. The 8 GB integrated-GPU laptop run (the owner or a tester with the hardware, about 2 hours)

Why: on this project's desktop Intel GPU the Chromium GPU process's private memory climbs while the HUD is drawn over
the running game (2–5 MB a second) until about 3.5 GB is handed back at once with a frame hitch. On a desktop with
64 GB that is harmless; on a laptop whose 8 GB is shared with the GPU it may not be. It cannot be simulated on the
desktop by picking another adapter. See [performance-matrix.md](performance-matrix.md) and the post-1.11 report for
what was measured, and section 2.4 below for the experiment to repeat there.

### 2.1 Record first

Model, CPU, GPU, installed RAM and how much is reserved for graphics (Task Manager → Performance → GPU → Shared GPU
memory), Windows edition and build (`winver`), screen resolution and scaling, graphics driver version (Device
Manager → Display adapters → Properties → Driver), power plan and whether plugged in, other programs running, and the
commit limit (Task Manager → Performance → Memory → Committed, the second number).

### 2.2 Build the matching revision (nothing is installed over a released game)

```powershell
git clone <the repository> wareflow-test; cd wareflow-test
git checkout <the commit or tag under test>
npm.cmd ci
npm.cmd run build
```

(PowerShell blocks the npm `.ps1` shims on some PCs: use `npm.cmd`, don't change the execution policy.)

### 2.3 Runs (each opens its own window without focus and writes a JSON file; leave the laptop alone)

```powershell
# Balanced, 30 minutes, at the laptop's own resolution (1920x1080 or 1366x768 ...)
node scripts/desktop-session.mjs 30 balanced 1 --size=1920x1080 --json=.cache\laptop-balanced.json
# the same with the management page open (twice the HTML on screen)
node scripts/desktop-session.mjs 30 balanced 1 --size=1920x1080 --keys=v --json=.cache\laptop-balanced-page.json
# Low, 30 minutes
node scripts/desktop-session.mjs 30 low 1 --size=1920x1080 --json=.cache\laptop-low.json
# the Operations view (I) all the while: the roof lifted, the dock wall cut away, the bollard signals in view
node scripts/desktop-session.mjs 30 balanced 1 --size=1920x1080 --keys=i --json=.cache\laptop-operations.json
```

Every 5 minutes, Task Manager → Performance → Memory: note "In use" and "Committed". Details tab: add the "Commit
size" column and note the `electron.exe` whose command line has `--type=gpu-process`.

**Stop and write down the minute** if Committed passes 90 % of its limit, the screen goes black or the 3D view
disappears, the driver resets (a flicker and a "display driver stopped responding" notice), or the session log shows
frames over 100 ms for several samples in a row.

Then 30 minutes of play by hand on a scratch save: 1× and 8×, a management page open half the time, switch sites,
alt-tab away and back, minimise and restore, change the window size once. Note any stutter, black screen, freeze or
"running slowly" notice.

### 2.4 The compositing experiment to repeat on the laptop

Since the post-1.11 branch the game draws the 3D view as a low-latency canvas on Intel graphics (Settings → Display →
Low-latency 3D view: Auto), which on the desktop Intel GPU stopped the climb at the same frame rate (post-1.11 report,
section C.4). Run each of these for 20 minutes, alternating them (A, B, A, B), with the page open (`--keys=v`):

```powershell
node scripts/desktop-session.mjs 20 balanced 1 --size=1920x1080 --keys=v '--settings={"lowLatency":"off"}' --json=.cache\laptop-A.json --shots=.cache\laptop-A
node scripts/desktop-session.mjs 20 balanced 1 --size=1920x1080 --keys=v '--settings={"lowLatency":"on"}' --json=.cache\laptop-B.json --shots=.cache\laptop-B
```

Also watch B's window while it runs, and turn the camera in a normal game with the setting on: note any tearing,
flicker, the HUD drawn behind the 3D view, or the 3D view lagging behind the HUD. The `--shots` folders hold the
frames as Windows showed them at the first and last sample. On an AMD laptop Auto leaves it off: run the same pair.

### 2.5 Since 1.16.1: loading bays, the heat map, weather and the frame tail (after 2.3, about 1.5 hours)

1.16 added the loading-bay gear, loads inside trailers and the wet yard, and the heat map; on the desktop's Intel GPU
the heat map's view had rare slow frames (post-v1.16 report, M1). Make the two saves on the laptop itself (they are
the same on every PC: the career check's own player plays them, not a person), then run each case once (the session harness takes `--click` from the release after 1.16.1):

```powershell
# a busy Southfield day (the van unit grown, conveyors running, trucks at the doors), and a Regional stress case
npx.cmd tsx scripts/peaks.ts save grow 1 4 10 .cache\laptop-southfield.json --busy=2
npx.cmd tsx scripts/peaks.ts save regional10 20481 2 17 .cache\laptop-regional.json --busy=2
$heat = '--click=button[aria-label^="Traffic heat map"]'
# A. Southfield, Balanced, 10 minutes at 1x, the HUD as players see it
node scripts/desktop-session.mjs 10 balanced 1 --size=1920x1080 --save=.cache\laptop-southfield.json --json=.cache\laptop-A-southfield.json
# B. the same with the heat map on (it opens the Operations view)
node scripts/desktop-session.mjs 10 balanced 1 --size=1920x1080 --save=.cache\laptop-southfield.json $heat --json=.cache\laptop-B-heat.json
# C. Regional with the heat map, Low, 8x
node scripts/desktop-session.mjs 10 low 4 --size=1920x1080 --save=.cache\laptop-regional.json $heat --json=.cache\laptop-C-regional.json
# D. 60-second frame-time aggregates per Graphics setting (no vsync), heat map off then on
node scripts/desktop-bench.mjs balanced,low 60 --save=.cache\laptop-southfield.json --json=.cache\laptop-D-off.json
node scripts/desktop-bench.mjs balanced,low 60 --save=.cache\laptop-southfield.json $heat --json=.cache\laptop-D-on.json
```

Then by hand, on a scratch career (Settings → Graphics Balanced, then Low), each for a few minutes, with a phone
recording 15–30 seconds of the screen while the camera moves and a truck is unloaded:

| # | Case | What to watch | Pass / fail, notes |
| --- | --- | --- | --- |
| 1 | Start the game, continue a save | time to the first frame, any black screen | |
| 2 | Operations view (I) once, then ten times quickly | a stall on the first press; the roof coming back each time | |
| 3 | Roof on automatic, zoom in and out over the docks | the roof lifting smoothly, no flicker | |
| 4 | Day → night → rain → after rain (Settings → Weather on; play at 8×) | wet yard and lamp pools readable, no glare over the dock signals | |
| 5 | Heat map on and off | the striped patches, the floor labels, any stutter when it opens | |
| 6 | 1× and 8× with trucks at the doors | levellers, shutters and loads moving with the work, not ahead of it | |
| 7 | 1280×720 window, Compact UI | the camera bar and the site menu not covering the loading bay | |
| 8 | Switch sites quickly (if a second site is open) | no growing stall, no lost frames after several switches | |
| 9 | Save while a truck is half unloaded; quit; reopen; continue | the same pallets on the truck and on the floor | |
| 10 | Sleep the laptop and wake it (if practical) | the 3D view back, the game paused or running as it was | |
| 11 | Low-latency 3D view Auto / On / Off (Settings → Display), one at a time, a minute each | tearing, the HUD behind the 3D view, lag | |

Record for each automated run the JSON file; for the session runs, Task Manager's "In use" and "Committed" every 5
minutes and the `--type=gpu-process` electron's commit size. The game's minimum specification stays provisional
until a laptop like this has run it: **state NOT RUN — REQUIRES HARDWARE** until these rows are filled.

### 2.6 Send back

The JSON files, the 5-minute notes and the hand-played notes, with the record from 2.1. The minimum specification
stays provisional until this is done. **State: NOT RUN — REQUIRES HARDWARE.**

## 3. Manual Windows checks (the owner, about 1 hour)

| Check | How | State |
| --- | --- | --- |
| Starts with no network | unplug or turn off Wi-Fi, start the game, start a career, continue an old one | automated part PASS (`desktop:smoke` sees no network request); by hand NOT RUN |
| UI from 1280×720 to 4K, 100/125/150 % scaling | change the window size and Windows scaling; Settings → Display → UI size Compact/Standard/Large | automated part PASS (`scripts/ui-qa.mjs` screenshots); reading them by eye NOT RUN |
| Fullscreen and windowed | F11 or Settings, both ways, twice | NOT RUN |
| Alt-tab, minimise, restore at 1× and 8× | while trucks move | NOT RUN |
| A long session | leave a career running for an hour at 8× with the HUD showing | NOT RUN (automated 10-minute sessions only) |
| Two open sites | a career with Riverside open; switch sites, buy at each | NOT RUN by hand (automated in tests/ledger.test.ts and network tests) |
| Save, force-close, reopen | Task Manager → End task while playing; reopen; Continue | automated PASS (smoke test kills a launch after a save); by hand NOT RUN |
| Profiles and achievements kept | after the above, the profile and unlocked achievements are still there | NOT RUN |
| Controls | Settings → Controls: rebind a key, use it, reset | automated part PASS (tests); by hand NOT RUN |
| Reduced motion and colour palettes | Settings → Accessibility: reduced motion on; each vest palette; the amber cause marker stays steady | NOT RUN |
| Graphics adapter change | on a laptop with two GPUs, switch the game between them in Windows Graphics settings; restart | NOT RUN |
| No real save touched | the tests use fixtures and scratch saves only | PASS (by construction) |

## 4. Playtest (the owner, 10–20 people)

Use [playtest-plan.md](playtest-plan.md) (who, consent, tasks, invitation), [playtest-observer-notes.md](playtest-observer-notes.md)
(one sheet per tester, codes T01, T02 …, no personal data), [playtest-survey.md](playtest-survey.md) and
[feedback-triage.md](feedback-triage.md). Questions the post-1.11 numbers make worth asking, in this order:

1. **Grow or expand?** The career check's player nets about 63 % more by opening Riverside at level 2 than by growing
   Southfield first (median $103,449 against $63,428, 12 seeds, 120 game hours), without running short of cash. Do
   players see that choice, what do they expect each to cost and earn, and does the outcome match?
2. **Trucks on the public road.** They cost reputation while they wait outside the gate (since the post-1.11 branch a
   quarter of what 1.11 charged, 0.3 a truck a game minute). Do players notice the road warning, understand what to
   do (free a door, assign one sooner, the operations software upgrade), and feel the cost is fair?
3. **The workload bar.** At the Regional depot a site the bar calls 85 % loaded can still lose its reputation over
   three days. Ask what the bar promises them, then watch whether they trust it.
4. **Waiting jobs and the amber marker.** Can they find what holds a waiting forklift or truck up, and say what would
   help?

Don't claim any of this happened until it has. **State: NOT RUN — REQUIRES HUMAN.**
