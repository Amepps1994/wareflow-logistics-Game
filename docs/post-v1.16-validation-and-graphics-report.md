# Validation, frame pacing and night lighting: report (post-1.16.1 pass)

Brief: "WareFlow v1.16.1 Gameplay + Graphics + Validation, Claude Code master implementation brief" (22 October 2026,
copy in the project files, `briefs/v1.16.1-master/`). Companions: `docs/graphics-frame-pacing-v116-followup.md` (M1 in
full) and `docs/inter-site-freight-design.md` (M7). Status words as the brief asks: IMPLEMENTED, TESTED, MEASURED,
EXPERIMENT REVERTED, NOT RUN, OWNER-GATED. Every number comes from a run on Andrew's PC on 22 October 2026; the
simulations are played by the career check's model player, not people.

## A. Executive player outcome

- **What a player will notice is small, on purpose.** A door shut for a fault no longer lights its bay lamp, so it
  doesn't look as if work is going on there. A forklift service can no longer push the company over the credit line,
  which ends the run: "service now" is refused with the reason, and a night booking that would do so is called off with
  a notice. The day report says when each service began. A truck whose wheel mesh grows no longer draws its wheels at
  no size for a frame. Everything else that was built was measured, and taken out where it cost frames (below).
- **The heat map's slow frames are real, and found as far as the tools reach.** With clean runs, 1.16.1's heat-map-on
  p99 is 32 % over 1.15.0's at High and 10 % at Low, as the 1.16.1 report said. It is not the heat map: its button
  opens the Operations view, and the overlay itself costs nothing measurable. The late frames are a wait inside the
  draw on the GPU side, not game code, uploads or shader builds, and no single part of the scene causes them.
  **Still failing the brief's gates; not fixed** (D).
- **A night-lighting bug found:** on every graphics card the warehouse's own night light (meant to light the interior
  "from within") has never shown, because it is added after the shader has summed its light. Fixed, it makes the
  interior readable at night; it costs the Intel 2.4–4.1 % of its frame rate. Kept off, on a local branch, for
  Andrew to decide, with matched night shots (F).
- **Two changes reverted after clean measurement:** sending the conveyor, car and wheel buffers only when they
  change (more dropped frames), and the night-light shader patch as a whole. Three spot lights over the bay lamps cost
  20–24 % and were rejected (F).
- **Tools that make the next investigation quicker:** a frame probe that is off for players, bench runs that click
  through views and record per-frame WebGL work, matched A/B screenshots of one paused moment.
- **Owner gates are still open:** no person has played this build, no 8 GB laptop has run it, nothing went through
  Steam. Nothing is pushed.

## B. Repository and worktree

| | |
| --- | --- |
| Checkout | `C:\Users\andre\Documents\GitHub\wareflow-logistics-command`, remote `Amepps1994/wareflow-logistics-Game` |
| Base | `main` = `c909af1` (1.16.1, PRs 44 and 45), package version 1.16.1, as the brief recorded |
| Work | new worktree `.worktrees\master-1.16`, branch `claude/project-thread-rn0nv9`; nothing else touched (the main checkout stayed on `release-fixes-1.4.0`, clean) |
| Comparison builds | detached worktrees `.worktrees\v116-base-1.15.0` (`08100f5`), `.worktrees\v116-c909` (`c909af1`, for single-change builds), `.worktrees\v116-x1-research` (`2d2dd0f`, the X1 commit) |
| Local branches kept | `m3-night-light-experiment` (`d2e013e`, the night-light patch); `x1-sort-split` untouched |
| Not touched | `C:\Games\WareFlow`, `.worktrees\master-1.15-base`, the shipped worktrees, the far-east second-lane patch |
| Commits on the branch (local, not pushed) | `b170102` tooling, `c5abbfb` uploads (reverted by `bd93850`), `5b452f9` night light and faulty-door lamp (light backed out by `566da16`), `99b9fcf` services and credit line, `98beb83` docs, `566da16`, `bd93850`, and this report |
| Shell | PowerShell 7.6.7, `npm.cmd`/`npx.cmd`; no install, no execution-policy change |

## C. Milestone matrix

| | Milestone | Status | Where |
| --- | --- | --- | --- |
| M0 | Inventory and baseline | TESTED: 738 tests, 19/19, build, smoke; peaks gates passed, 36/36 identical to 1.15.0; traffic, soak, career | `.cache/review-v116/baseline/` |
| M1 | Intel heat-map pacing | MEASURED, diagnosed to a GPU-side wait, **UNRESOLVED** (gates FAIL as in 1.16.1); upload experiment REVERTED | D, frame-pacing doc |
| M2 | Long-run and low-end | MEASURED on the desktop Intel (two 30-minute sessions); 8 GB laptop NOT RUN, run sheet in `human-test-kit.md` 2.5 | E |
| M3 | Night lighting | spot lights REVERTED (−20 to −24 %); interior-light bug found, fix MEASURED (−2.4 to −4.1 %), OWNER-GATED; bay-lamp shader light REVERTED | F |
| M4 | Loading bay, cargo, people | IMPLEMENTED, TESTED: dark lamp at a faulty door; wheel mesh growth keeps its wheels; audit of dock poses, cargo and poses found the rest already state-driven and tested | F |
| M5 | Decision aids | IMPLEMENTED, TESTED: credit-line check for services, service times in the day report; advice logic unchanged (1.16.0's measured rules) | G |
| M6 | Second sorting entry | RESEARCHED, EXPERIMENT ONLY, NOT SHIPPED | I |
| M7 | Inter-site freight | DESIGN ONLY, NOT IMPLEMENTED | J, `docs/inter-site-freight-design.md` |
| M8 | UI, playtest, Steam | UI QA and Steam folder checks run (M); playtest tasks 39–42 added; human, laptop, Steam client NOT RUN | M, N |
| M9 | Final validation | TESTED on the final code (K) | K |

## D. Intel analysis

In full in `docs/graphics-frame-pacing-v116-followup.md`. In short:

- **Two sittings.** Overnight the PC was idle and the runs were noisy: 10–50 frames over 50 ms a minute in every build,
  p99 varying up to 3× between runs of one build, vsync and RTX runs stalling for seconds. In the morning, with Andrew
  at the PC, the same harness gave clean runs (0 such frames, p99 spreads of a few per cent). The decisions rest on the
  morning runs.
- **Method fixes:** "heat map on" opens the Operations view, so it was measured against the Operations view without
  the heat map and against the roof opened in place; a continued game's own settings overrode the bench's roof
  setting (fixed by pressing the roof's button); p99 is reported with its spread and from pooled frames.
- **Heat map overlay:** hiding just its patches in the clean runs (High, heat map on) changed the frame rate by −0.2 %;
  overnight, with and without it in the Operations view and with the roof opened in place, the differences were
  −2 % to +4 % with no consistent sign. The cost is the Operations view's exposed interior and closer camera.
- **1.15.0 → 1.16.1 → this branch (clean, three runs each):** frame rate within 1.5 % everywhere; heat map on, p99
  High 30.3 → 40.0 → 36.6 ms, Low 13.0 → 14.3 → 14.4 ms; heat map off, p99 within 2.3 % of 1.15.0 at every tier.
- **Mechanism:** the frame before a late one spends 40–48 ms inside the draw (24 ms normally), with the same uploads,
  draw calls and no shader build or texture upload: a wait in the driver or GPU. No single part of the scene, hidden,
  brings the late frames back to 1.15.0's level. A GPU trace (PIX/GPUView) is the next tool; installing it needs
  Andrew's yes.
- **Gates (brief section 04):** heat map off PASS; heat map on, Low p99 FAIL (+10.8 %), High p95 PASS at the limit
  (+9.9 %), High p99 FAIL (+20.8 %). The same as 1.16.1.
- **Upload experiment, reverted:** sending the conveyor, car and wheel buffers only when they change cut uploads a
  frame at Low from 28 to 15 (156 → 60 KB) but made 2.9–3.8 % of frames late by day at Ultra and High (1.16.1:
  0.1–0.5 %) at the same frame rate.

## E. GPU memory and low-end

- **Desktop Intel, 30 minutes each** (`desktop-session.mjs 30 high 4 --size=1920x1080 --click=<heat map>`: High, the heat
  map on, 8×, vsync at 60 Hz as a player has it, a day and a night of game time; 1.16.1, then this branch):

  | | GPU process private (start → end, range) | rate | all processes | JS heap | fps (median) | p99 (median of 30 s samples) | worst frame | context lost | console errors |
  | --- | --- | --- | --- | --- | --- | --- | --- | --- | --- |
  | 1.16.1 | 686 → 747 MB (686–776) | 0.03 MB/s | 1,136 → 1,212 MB | 47 → 55 MB | 55.9 | 18.5 ms | 36 ms | 0 | 0 |
  | this branch | 694 → 756 MB (694–782) | 0.04 MB/s | 1,126 → 1,202 MB | 40 → 70 MB | 56.7 | 18.4 ms | 20 ms | 0 | 0 |

  The same: no sustained growth (the GPU process went up and down by about 90 MB inside the run), no context loss.
  The heap's end values are one sample between collections. MEASURED. This is a preview on a 64 GB desktop, not the
  minimum specification.
- **8 GB integrated-GPU laptop: NOT RUN.** None was available. Run sheet for the owner or a tester:
  `docs/steam/human-test-kit.md` 2.5 (busy Southfield and Regional saves made on the laptop by the model player, the
  heat map, Balanced and Low, 60-second and 10-minute aggregates, eleven hand checks from Operations presses to sleep
  and wake, a record sheet). Until it is filled the minimum specification stays provisional.
- **Not measured here:** Low and Balanced over 30 minutes, the low-latency canvas Auto/On/Off A/B (the 1.11 pass's
  result stands), site switching over a long run.

## F. Graphics: matched comparisons and night lighting

- **Spot lights over the bay lamps (the brief's pilot): REJECTED.** Three shadowless spot lights, given to the lit
  bay lamps nearest the view, lit the forklift and pallets at a worked door, but cost the Intel 20–24 % of its frame
  rate at High and Ultra (−20.4 % to −23.8 %, p95 +15 % to +68 %, night save, three runs each). Far outside the brief's
  budget (≥ 95 % frame rate, ≤ 110 % p95). The source is kept in the evidence folder (`m3/patches/`).
- **The interior's night light on graphics cards: a bug, fixed on a branch, OWNER-GATED.** `nightLights.ts` adds the
  interior's warm light to every lit material after dark; in the physically based shader (every GPU) it was added
  after the shader had summed its diffuse light, so it lit nothing; only the software tier showed it. Moved in front of
  `totalDiffuse` at a lower strength than the software tier's (0.32 against 0.62, set from the shots), the interior
  reads at night: racks, floor and work visible, the outside still dark, the high-bay pools still visible (matched
  shots of one paused moment: `m3/night-light-sheet.jpg`). Measured alone on 1.16.1 (the bench save, by day): **−2.4 % to −4.1 % frame rate
  at every setting, with no more late frames**; the shader does the same work at night. Within the brief's frame-rate
  budget, but a visible change to every GPU player's night and a cost by day too, so it is Andrew's call. On the local branch
  `m3-night-light-experiment`; the shader in this branch is 1.16.1's, with a comment on the known limit.
- **Bay-lamp light in the shader: REVERTED.** A diffuse term from the lit bay lamps (at most four, none by day or at
  an empty or faulty door) lit the forklift and load at the door visibly at −1.5 % to −5.1 % (night, High/Ultra), but
  the patch carrying it (a loop and new uniforms) made 3–5 % of frames late by day even with its code dead. Out.
- **Dark lamp at a faulty door:** `dockPose` keeps the lamp unlit when the door is shut for a fault, even with a truck
  held there (`tests/dockGear.test.ts`).
- **RTX A/B: NOT RUN** (overnight the display GPU stalled for seconds; not repeated). **AO/SMAA: NOT RUN** (the
  render-target reasons in `post-v1.15-design-notes.md` X5 stand). No texture, model or sound was added.

**Operations view and resources** (world-shots, development build, the RTX at 1920×1080 High, vsync, the Regional 10
save; 1.16.1 through `--root`): the first six presses of the Operations view built no program and uploaded no texture
in either build; the longest frame in the 1.2 s after a press 18.5 ms on both (median 17.6–17.7 ms: no hitch). After
120 presses the renderer held the same 239 geometries, 58 textures and 29 programs as before, in both builds (no
growth). The JavaScript heap after them: 92 → 97 MB (1.16.1), 66 → 94 MB (this branch), one sample each, between
collections. On the Intel: the two 30-minute sessions in E.

## G. Gameplay advice

- **Services and the credit line.** `serviceForklift('now')` charged its fee with no credit check, unlike every other
  paid command; a service at the limit could pass the credit line, which ends the run. Now refused with the reason
  (`creditBlocker`), nothing charged; a night booking whose fee would pass the line is called off when due, logged as
  cancelled, with a warning notice. TESTED (`tests/maintenance.test.ts`: refused now, called off at night, no ledger
  line, the same command going through with credit). Players far from the limit see no difference.
- **Day report.** Services now give their start times ("FL-01 at 22:40") and any called off; caught faults their times.
  Still observations, not savings claims (`tests/advice.test.ts`).
- **Unchanged, by the brief:** the service fee, cover, catch share, breakdown rate and RNG, off-peak discount and rush
  windows, the Dock schedule's move rules and planner defaults, the heat map's passivity. The advice rules from the
  1.16.0 pass (measured in its report, D1–D4) stand; this pass found no measured reason to change them.
- **Playtest tasks 39–42** added (night interior, a faulty door's dark lamp, a service refused at the credit line, the
  bay-lamp light if a build has it), with observer rows; no participants, no scores.

## H. Simulation and economy

- **36-run suite, final code** (`npm.cmd run sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.12.json`):
  gates passed; **36 of 36 runs identical** to this pass's baseline runs on 1.16.1 (and so to 1.15.0's, which those
  matched); grow-reload 6/6 identical after save and load; 0 invariant, orphan or economy faults. TESTED.
- **Traffic** (`sim:traffic -- everything 6 60`): identical to the baseline run, timing fields left out. **Soak**
  (240 sim minutes with a forklift and a dock bought): 0 stuck reports. **Career** (120 game hours, seed 3, grow
  then network): the same summary as the baseline (net $69,555, reputation 82.1, on time 87.5 %). TESTED.
- **Why identical is right:** the services' credit check changes the game only for a player who books a service with
  the company within a fee of its credit line; the suite's players book none. The rest of the final code changes
  nothing the simulation reads.
- **No experiment changed a rule.** The X1 suite (I) ran in its own worktree with its switch on.

## I. Sort split (X1)

**RESEARCHED / EXPERIMENT ONLY, NOT SHIPPED.** Full package: `docs/post-v1.16-sort-entry-decision.md`.

- The X1 patch (`x1-sort-split`, `2d2dd0f`) ran unchanged in a throwaway detached worktree; its 36-run suite reproduces
  the 1.16.0 pass's figures exactly: Regional 4 collapses 2 → 0 and +$3,940 a run; Regional 10 +$993 median (worst seed
  −$15,022), dwell p95 88.6 → 79.4; grow −$3,955 (worst −$16,185), 21.5 fewer shipments; gates passed, no faults.
- **New: where the congestion goes.** On Regional 10 (two seeds, 40 game hours) the jobs held by the sorting lane fall
  by three quarters, and the cross aisle takes the queueing: every stretch held 5–16 points more of the time,
  forklift-minutes queued there up 40–80 %, and a rack aisle becoming a new hot spot on one seed.
- **New: the Southfield shortfall is less work, not a jam.** The van unit has the sorting area from the start; with
  the split its two worst seeds did 19 % and 7 % fewer jobs and earned $16.2k and $9.7k less, with on time as high or
  higher and less congestion everywhere. The lost parking bay does not explain it. Next diagnostic: the offers and
  orders the career player takes, split on and off.
- Decision request for Andrew in the package; building it is an upgrade with a pending build and a save migration.

## J. Inter-site transfers

Design only, NOT IMPLEMENTED: `docs/inter-site-freight-design.md`. Findings from the code: stock is per site and no
system reads another site during a tick; "Riverside Hub" is already an order destination with a 40-minute transit and
no stock moving (a transfer must not be confused with it); the `wareflow` carrier is a livery, not a fleet. Proposed
minimal scope: Southfield → Riverside only, ambient pallets of a client served at both sites, a transfer record
saved beside the sites, the pallets leaving A and B's delivery being created in one network step, a fee charged once
at departure; with a two-site acceptance suite before any player sees it.

## K. Test results (final code)

All on the final code, `bd93850`, branch `claude/project-thread-rn0nv9`, Andrew's PC, 22 October 2026.

| Command | Result |
| --- | --- |
| `npm.cmd run check` (typecheck, lint, tests, acceptance) | PASS: **741 tests** (738 at 1.16.1, + 2 for `uploadIfChanged`, + 1 for the credit line; the faulty-door lamp and the day report's times extend existing tests), 0 failures; **19/19** acceptance checks |
| `npm.cmd run sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.12.json` | PASS: gates passed, 36/36 identical to 1.16.1, 0 faults (H) |
| `npm.cmd run sim:traffic -- everything 6 60` | PASS, identical to 1.16.1's run |
| `npm.cmd run sim:soak -- 240 buyForklift,extraDock` | PASS: 0 stuck reports |
| `npm.cmd run sim:career -- 120 3 0.85 24 unit defaults grow network` | PASS, the same as 1.16.1's run |
| `npm.cmd run desktop:smoke` | PASS: four launches, WebGL, fonts, sounds, a killed launch's save kept, no network requests, no errors |
| `npm.cmd run desktop:steam`, `npm.cmd run steam:validate` | PASS: 19 checks, 1 warning (the exe is not code-signed); 72 files, 390.7 MB; nothing uploaded |
| `node scripts/desktop-smoke.mjs --channel steam release-steam/win-unpacked/WareFlow.exe` | PASS |
| `node scripts/ui-qa.mjs` | done (M) |
| Intel bench, three builds, clean (`m9/intel-final4`) | MEASURED (D) |
| Baseline on 1.16.1, before any change | 738 tests, 19/19; peaks gates passed, 36/36 identical to 1.15.0; traffic, soak, career, smoke, build passed |

## L. Saves and determinism

No save field added or changed; the save version is unchanged. A service called off at the credit line uses the
maintenance log's existing `cancelled` entry. The 1.4.0–1.11.0 save fixtures load (`saveSafety`, in `check`); the
36-run suite's reload runs are identical after save and load (H). Nothing in the final build changes what or how the
game draws.

## M. UI and accessibility

- **Automated (`node scripts/ui-qa.mjs`, final build, 90 screens at 1280×720 to 2560×1440, Compact/Standard/Large
  UI, Windows scaling 125 % and 150 %, 7 min): 0 low-contrast texts, 0 HUD panels past the window, 0 tiny controls**;
  3 clipped texts (client names that take an ellipsis, a staff header), 143 small texts (the Compact size's own) and 12
  controls scrolled out of view inside lists, the same kinds as after 1.16.0 (18 then). No panel was changed in this
  pass; the new texts are a notice and a day-report line. TESTED.
- **By eye:** Claude looked at the 1280×720 Compact Operations view with the Dock schedule open (`uiqa-final/`): the
  schedule, the camera bar and the top bar readable, the loading bay and the sorting floor in view. That is not a
  person's review; a manual review at 720p and high DPI by a person remains NOT RUN.
- **Accessibility:** nothing in the final build adds colour-only state (the faulty door's dark lamp sits beside its red
  bollard signal, which has its own text in the dock panel); reduced motion, key bindings and the heat map's stripes
  are untouched.

## N. Human, hardware, Steam and rights gates

| Gate | Status |
| --- | --- |
| Independent playtest (10–20 people) | NOT RUN; tasks 29–42 ready in `docs/steam/playtest-plan.md` |
| 8 GB Intel/AMD laptop | NOT RUN; run sheet `docs/steam/human-test-kit.md` 2.5 (saves made on the laptop by the model player, heat map, weather, recordings) |
| Steam client install, offline, overlay, update, uninstall | NOT RUN (needs the App ID and Steamworks access) |
| Audio provenance (AltSFX-derived files), AI disclosure, store assets, code signing | OWNER, as after 1.16.1; no new asset of any kind in this pass |
| Release readiness | RELEASE CODING GATES: see K. HUMAN TEST GATES OPEN. HARDWARE MIN-SPEC OPEN. STEAMWORKS/LICENSING/STORE SIGN-OFF OPEN. |

## Scorecard (the brief, section 15)

Before = 1.16.1 unless marked 1.15.0; after = this branch's final build; clean morning runs, medians of three.

| Scenario | Before | After | Status | Notes |
| --- | --- | --- | --- | --- |
| Intel High, heat map off: fps | 49.9 | 49.9 | PASS | 1.15.0 50.2 |
| Intel High, heat map off: p95 / p99 ms | 21.8 / 26.9 | 22.0 / 27.1 | PASS | 1.15.0 21.7 / 26.5 |
| Intel High, heat map on: fps | 41.2 | 41.2 | PASS | 1.15.0 41.3 |
| Intel High, heat map on: p95 / p99 ms | 27.5 / 40.0 | 28.9 / 36.6 | p95 PASS, p99 FAIL vs 1.15.0 (30.3) | unchanged from 1.16.1; a driver wait (D) |
| Intel Low, heat map on: p99 ms | 14.3 | 14.4 | FAIL vs 1.15.0 (13.0; limit 13.7) | the historic exception, unchanged |
| Intel Balanced, heat map on: slow frames | 24.7 % | 22.8 % | as 1.15.0 (20.7 %) | Balanced is bimodal on both builds |
| Intel Low, Operations + 8× | NOT RUN | NOT RUN | NOT RUN | the sessions ran High at 8× |
| Intel GPU-process memory, 30 min | 686 → 747 MB | 694 → 756 MB | PASS (no growth beyond 1.16.1's) | High, heat map on, 8×, 1920×1080 |
| Intel 8 GB hardware | — | — | NOT RUN | owner/tester only |
| RTX High/Ultra daytime | — | — | NOT RUN | overnight runs stalled; not repeated |
| RTX High/Ultra night, real lights | — | — | REVERTED | the lights cost the Intel 20–24 % |
| Operations first press, worst frame | 18.5 ms | 18.5 ms | PASS | no program built (RTX, dev build) |
| Draw calls, busy bay (bench save) | 254 / 193 | 254 / 193 | same | default view / heat map on |
| WebGL resources after 120 presses | 239 / 58 / 29 | 239 / 58 / 29 | PASS | geometries / textures / programs |
| Shipments, reputation, economy (36 runs) | — | 36/36 identical | PASS | H |
| Save/load mid-peak | identical | identical | PASS | grow-reload 6/6 |
| UI QA 720p / 125 % / Compact | 0 / 0 / 0 | 0 / 0 / 0 | PASS | low contrast / past edge / tiny controls |
| Blind graphics preference | — | — | NOT RUN | needs people |

## O. Reverts and deferrals

| What | Why | Where it is |
| --- | --- | --- |
| Conveyor, car, wheel and route buffers sent only on change | late frames 0.1–0.5 % → 2.9–3.8 % by day at Ultra/High | reverted in `bd93850`; the change is `c5abbfb` |
| Spot lights over the bay lamps | −20 to −24 % frame rate on the Intel | `.cache/review-v116/m3/patches/` |
| Interior night light on GPUs | −2.4 to −4.1 % at every setting; a visible change | branch `m3-night-light-experiment`, Andrew's decision |
| Bay-lamp light in the shader | its patch made 3–5 % of frames late even unused | the same branch |
| Vsync and RTX timing | overnight stalls on the idle PC | NOT RUN |
| GPU trace of the heat-map late frames | needs a tool installed | NOT RUN, Andrew's decision |

## P. Next three actions

1. **Decide the interior night light** (owner, low risk): ship the fix at −2.4 to −4.1 % on the Intel, ship it at High
   and Ultra only, or leave it. Evidence: `m3/night-light-sheet.jpg`, F.
2. **A GPU trace of the heat-map late frames** (owner approval to install PIX or GPUView; medium effort): the only way
   past "a wait in the driver". Then a targeted fix measured as in D.
3. **The 8 GB laptop and the playtest** (owner hardware and people): run sheet 2.5, tasks 29–42. Until then the minimum
   specification is provisional and the advice is judged by the model player only.

## Q. Verdict

- Release-ready on the evidence here: the faulty-door lamp, the services' credit-line check, the day report's times,
  the wheel-growth fix (all tested, the simulation unchanged for players who do not hit the credit line) and the
  tooling and docs. They are small; a release of them alone is Andrew's call.
- Desktop-verified only: everything about frame rates and memory (one PC, its Intel and RTX).
- Not shippable without decisions or more work: the heat-map tail (still failing its gates, as in 1.16.1), the night
  light (owner decision), X1 (owner decision, I), inter-site freight (design only), and every human, laptop and Steam gate.
