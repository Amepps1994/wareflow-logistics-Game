# Post-1.13.0 gameplay and graphics pass (21 October 2026)

The pass after WareFlow 1.13.0, done to the "v1.13.0 gameplay & graphics master implementation brief" of 20–21 October
2026. Status words: IMPLEMENTED (code on this branch), TESTED (a command or test run now, result recorded), MEASURED
(a reproducible number from a run now), DOCUMENTED (an earlier report only), EXPERIMENT REVERTED, NOT RUN, REQUIRES
OWNER APPROVAL. Every figure below was produced in this session on the owner's PC unless it says DOCUMENTED.

**In short.** The night "stuck" warning was a quiet night, and the career check now says so (nothing in the game
changed). The Contracts tab, offers, upgrade cards, Needs attention and the day report now say how long trucks are
likely to wait for a door at the rush, from a door-queue model calibrated on 6 seeds and checked on 6 others: it
ranks and flags door waits better than 1.13 did and raises a third as many false alarms. In the Operations view each
door's state is visible again (signals on the bollards). No simulation rule, balance figure, save field or layout
changed; the multi-day suite is byte-for-byte the post-1.12 baseline. Nothing is pushed.

## A. Checkout and baseline

- Repository `Amepps1994/wareflow-logistics-Game`, `main` at `8ce830d` (merge of PR #37, package 1.13.0; the brief's
  SHA). The main checkout (`release-fixes-1.4.0`, clean) and every other worktree were left alone; `C:\Games\WareFlow`
  was not touched. No dirty or owner-modified files were met.
- Work branch `claude/project-thread-0z6j5n` in a new worktree, `.worktrees\master-1.13`. `node_modules` copied from
  `.worktrees\master-1.12` (the same `package-lock.json`, hash 64F0…59D1; 16,986 files): no `npm install` ran.
- PC: Core Ultra 7 270K Plus, 63.4 GB RAM, Windows 11 Pro 10.0.26300; NVIDIA RTX 5070 Ti (driver 32.0.16.1742) and
  Intel Graphics (32.0.101.5869, LUID 0,99038 this boot); Node 26.11.1, npm 11.20.0, Electron 44.7.0, PowerShell 7.6.7.
- "Before" for comparisons: the `.worktrees\master-1.12` worktree, which sits on `release-1.13.0` (`d2f9faf`, the same
  tree as `main`), run read-only from there (its own build of 19 October for the desktop runs).
- Baseline, TESTED: `npm.cmd run check` PASS (typecheck, lint, 667 unit tests, 19/19 acceptance); `npm.cmd run build`
  PASS; `sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.12.json` PASS, all 36 runs as the baseline;
  the 72-career matrix of the 1.12 report reproduced exactly (grow $63,428, expand $103,449, hybrid $89,607, …).
- What 1.13 already had and this pass did not redo: the seven-limit capacity forecast, the Operations view, charger
  screens, the short-crew charger handover, the 1.11 own-door admission, road penalty 0.3, Intel low-latency Auto.

## B. Gameplay changes a player sees

| Change | Why a player benefits | Evidence | Status |
| --- | --- | --- | --- |
| **Door waits in the forecast.** Each direction's likely wait for a door at the rush, as its own line in the Contracts tab ("Order door: trucks likely to wait about 7 min at the rush (1 order door; trucks come in bunches) · estimate"), apart from the percentage bars; the Doors bar's note says when its share hides a queue | at one or two doors a direction trucks queue well below full use: the bars said "Room to grow" and nothing said how long trucks would stand at the gate | D; `tests/doorQueue.test.ts` (13) | IMPLEMENTED, TESTED, MEASURED |
| **Offers** say what they do to a wait ("Order door: wait about 4 min → about 8 min at the rush (estimate)") | the risk is visible before Accept, even with every bar under the mark | doorQueue test, UI audit | IMPLEMENTED, TESTED |
| **Upgrade cards**: another dock names the wait it shortens; a forklift card at a door-limited site says a forklift adds no door | "should I buy a forklift or a dock?" answered with the right limit | doorQueue test | IMPLEMENTED, TESTED |
| **A long wait alone** (10+ minutes a truck with every limit under the mark) makes the site "Stretched" with the doors named and why, advice the site can act on (a dock only where one can be built; the next building size at the van unit; a door kept to the other direction opened to both; never a conveyor door for orders), a "Show Dock N" button for the right door, and an info line in Needs attention | an honest warning in the rare case it matters, without crying wolf (no measured "Room to grow" day reached it) | doorQueue test (van unit with nine big orders a day: 11 min, Stretched) | IMPLEMENTED, TESTED |
| **Needs attention, trucks waiting for a dock**, now says why: "2 orders for 1 order door (Dock 1's truck waits for stock)", doors shut for a fault, doors held by a truck that is itself waiting | tells a door shortage from a door held up downstream, which another dock would not fix | `yardWhy` in `ui-model/views.ts`; UI audit text | IMPLEMENTED |
| **Day report after a dock** names the wait it was to shorten beside the share, still "not a controlled test" | after-action feedback without a causal claim | doorQueue test | IMPLEMENTED, TESTED |
| **Contracts tab layout**: what gives first and why at the top, then the door lines, then the three tightest bars; "All 7 limits" shows the rest | at 1280×720 the seven bars pushed the bottleneck's sentence and the offers below the fold (screenshot before the change) | `shortRows` test; UI audit | IMPLEMENTED, TESTED |
| The 1.13 one-door risk note is gone, replaced by the door lines | it came at every one-door site however few trucks came (14 % false alarms in the audit's quiet rushes) | D | IMPLEMENTED |

**No game rule changed.** The simulation, prices, SLAs, XP, staffing defaults, truck arrival and movement, the own-door
rule, the road penalty and the charger handover are as in 1.13.0; the save format is unchanged.

**Career check (not the game).** `scripts/career.ts` called a yard stuck after two hours without a completion and
three trucks on the map; it now calls it stuck only when a truck waited on site through those hours, and reports a
quiet spell otherwise (E).

## C. Graphics changes a player sees

| Change | Drives it | Where to see it | Status |
| --- | --- | --- | --- |
| **Dock signals on the bollards.** Each dock's status light (green free, amber a truck on its way, red a truck at it or shut for a fault) also sits on the bollard east of its door, on the apron. The dock wall's light goes with the wall when the wall is cut away, so in the Operations view and with the roof lifted no door showed its state (screenshot before). The bollard one stays, and the default view sees it past a truck at the door | `Dock.status` only (`dockLightColor`, shared with the wall light); nothing animates on its own; one sphere a dock plus a housing in the bollards' merged mesh | `.cache\review-v113\dock-signals-before-after.jpg` (sent with the report): grow save close-up, Operations view at night, Regional 4 Operations view | IMPLEMENTED, TESTED (`tests/statusCues.test.ts`: colour per state, drawn with the wall cut away, no change without a state change; coplanar test passes) |
| **Top bar at 1920×1080 with 125 % scaling.** The weather's second line ("Rain tomorrow 01:00") now hides below 1680 px: with a long one the settings button went off the right edge at 1536 px | — | UI audit: `1920x1080@125-standard` offscreen controls "Settings" ×5 on the branch before the fix; 0 on 1.13.0 with a shorter forecast that day | IMPLEMENTED (re-audit in H) |

Not changed: the camera, the Operations framing (it frames every site's working floor in the shots), art, palette,
lighting, post-processing. Considered and not done: a separate "held up" colour for a door whose truck waits for
stock (the amber cause marker already shows it on selection, and a fourth colour would break the familiar red/green);
pre-warming the Operations view's first-frame shader (53 ms once, DOCUMENTED; no tester has reported it).

## D. Door forecast evidence

Full method and tables: `docs/workload-forecast-calibration.md` §7. Summary:

- **Data.** `npm run sim:workload -- all --seeds=12` (12 scenarios × 12 seeds, 144 runs; two new scenarios: the van unit
  kept as it is, and over-signed to 105 %). The probe now records door waits per direction, quarter-hour arrivals,
  queue lengths, road time and each truck's wait. **Training seeds: the suite's first six; held out: the other six.**
- **Models.** A: a burst-aware fluid queue (quarter hours, Poisson-90th-percentile bunches, backlog carried). B (kept):
  M/G/c by Allen–Cunneen, capped by the rush's build-up, doors open to both pooled, conveyor doors on deliveries only;
  fitted by least squares on the training seeds: variability 0.3, door times ×0.8 (deliveries) / ×0.9 (orders), 1.75
  min for the yard to send a truck on. Pure: no state, no random draw.
- **Held out (training):** rank correlation with the measured wait: 1.13 doors figure 0.66 (0.58), A 0.62 (0.57),
  **B 0.72 (0.66)**; B's mean error 1.9 (1.6) game minutes a truck, bias −0.2 (0.0).
- **Warnings** (5+ minutes a truck "material", under 2 "quiet"): 1.13's one-door note or doors at the mark warned of 64 %
  (58 %) of material rushes with 14.0 % (14.2 %) false alarms; **B's line warns of 69 % (62 %) with 5.1 % (7.8 %)**, and
  where it warns trucks waited 5.8 minutes on average (1.13: 4.5). The 3-minute mark was chosen on the training seeds.
- **"Room to grow" days** (held out, 92): the 15 with 5+ minute waits had twice the road queue (6.0 vs 3.0 truck-min
  a day) but no more late shipments (4.5 vs 4.4 a day; training 5.7 vs 4.2). The line comes on 34 of the 92 (measured
  wait 5.0 vs 1.8 on the others). No room day reached the 10-minute mark, so **no measured day's status changed**:
  the door queue informs; it does not reclassify sites whose lateness says they are fine.
- **Where it is wrong.** Regional 10 orders wait 9.4 minutes against 2.5 predicted: their doors stay held while picks
  wait for the sorting area and the aisles (the forecast names the sorting area, 113 %); the line says slow loading or
  a full sorting area keeps doors busy longer. Classic Southfield over-signed reads 4.0 against 6.3. Not modelled: a
  client's window length, weather, breakdowns, the yard's ordering rules; the simulation has no truck class a door
  refuses (brief Q14 does not apply).
- **Cost:** the forecast with the queue 0.017 ms (1.13: 0.013), the Contracts tab 0.069 ms (0.063), Needs attention
  0.066 ms (0.064), all 18 upgrade cards 0.60 ms (0.39) a refresh, on the Regional 10 save (medians of 400, this PC;
  the 1.12 report's 0.14/0.08/0.6 ms were another session). Not per frame.
- **Business outcome, two comparisons.** Fixed policy, different code: the suite's player signs by the 1.12 estimate,
  and the suite is byte-for-byte the post-1.12 baseline (36/36). Fixed code, different policy: the forecast-guided
  player (`--player=forecast`) plays the suite and the 36 careers exactly as on 1.13.0 (results identical): the door
  queue never changed one of its decisions, because it signs by the overall figure and the high mark never came first.

## E. Night stall diagnosis (career seed 3, day 2, 00:25–02:25)

**A quiet night, not broken progress.** `npm run sim:career -- 120 3 0.85 24 unit defaults grow network
--trace=1:23.5-2:3` (read-only snapshots every ten game minutes, `scripts/lib/nightTrace.ts`; the run's summary is
byte-for-byte the untraced one):

| Game time | What the trace shows |
| --- | --- |
| 23:30–00:20 | no truck on site; one delivery booked (in at 00:20, finished 00:25: the last completion) |
| 00:30–01:00 | yard empty, both doors free, 0 jobs, 3 forklifts idle and crewed; next bookings 32–205 min away (night rate, `TRAFFIC.night` = 1/1.7) |
| 01:02 | one order booked (SHP-78599); a traffic event puts its truck 31 minutes late on the road |
| 01:20 | its 4 pallets picked and staged; the truck still on the road |
| 02:10 | the truck reaches its door; the conveyor door (D2) has a fault until 02:20 |
| 02:25 | the old check fires: three trucks on the map, all arrived in the last 15 minutes |
| 02:28 | the order's truck finishes; deliveries resume at 02:30 |

Classification **A** (no demand at night) with a late truck and a door fault: nothing waited through the two hours,
no job was starved, no resource was blocked. Fix (classification E, the script): `scripts/lib/progressWatch.ts`
calls a yard stuck only when a truck on site since before the last completion is still there after two hours, and
reports two empty hours as a quiet spell; the day's truck counts going back to 0 at midnight no longer count as a
completion. Tests (`tests/progressWatch.test.ts`, 4): a quiet night, a waiting truck, midnight, and in the simulation
forklifts that never come back from a breakdown (stuck) against an empty site (quiet only). **No game code changed.**
The 72-career matrix is identical in every summary figure; STUCK 6 → 0 (seed 3, every policy and player); 10 quiet
spells reported (seeds 2 and 3).

## F. Multi-day simulation and economics

| Run | Result | Status |
| --- | --- | --- |
| `sim:peaks -- all --baseline=…post-1.12.json` (36 runs), before and after the forecast | PASS, all gates; results byte-for-byte equal (timings aside) | TESTED |
| — the 6 Regional 10 stress runs | still 6 of 6 collapsed, on time 67.9 %, own-door p95 58.8 min: as the baseline, a stress fixture by design | MEASURED |
| `sim:peaks -- all --player=forecast` (EXPERIMENT) | as on 1.13.0, identical results: grow 1 collapse (as the baseline, its lowest reputation 55.8 → 80.6), grown 2 → 1, Regional 10 stress 6 → 5 collapsed, on time 67.9 → 76.8 %, revenue −16 %, shipments −15 %; revenue and shipment gates fail by design (another player); safety nets all 0 | MEASURED |
| 72 careers (12 seeds × grow, expand, hybrid × two players, 120 game hours) | identical to 1.13.0 in every figure (table below); forecast-guided careers identical after the door queue too | MEASURED |

| Policy | Player | Median net (min–max) | Lowest cash, median | Below $0 | Capital, median | Median rep (lowest) | On time | L3 at (h) | 2nd site (h) |
| --- | --- | --- | --- | ---: | --- | --- | --- | ---: | ---: |
| grow network | 1.12 estimate | $63,428 ($52,991–$69,555) | $3,893 | 0 | $92,250 | 88.5 (55.8) | 92.9 % | 76.9 | – |
| grow network | forecast-guided | $63,739 ($58,976–$72,371) | $3,847 | 0 | $74,500 | 88.0 (80.6) | 94.6 % | 77.9 | – |
| expand | 1.12 estimate | $103,449 ($83,537–$114,263) | $3,720 | 0 | $144,750 | 92.6 (72.4) | 94.6 % | 57.2 | 29.7 |
| expand | forecast-guided | $115,972 ($72,902–$123,502) | $3,900 | 0 | $149,250 | 91.1 (86.8) | 92.9 % | 58.4 | 30.4 |
| hybrid | 1.12 estimate | $89,607 ($69,311–$95,684) | $3,816 | 0 | $133,500 | 92.6 (89.9) | 94.6 % | 76.9 | 63.9 |
| hybrid | forecast-guided | $84,247 ($56,756–$107,663) | $3,765 | 0 | $133,250 | 93.6 (84.0) | 94.6 % | 80.8 | 64.0 |

Expanding at level 2 still nets the most for both model players. That is a model player's result, not a player's
preference; no economy change is proposed (no player evidence yet: playtest task 11).

**M3, the Regional high-load question, diagnostic only.** `sim:peaks -- replay regional10 3` and the 12-seed audit:
at Regional 10 the work waits for the one-forklift lanes, not for forklifts. In the rush jobs held by a rack aisle
were 20 % of the waiting, by the sorting area 27–29 %, by a door lane 14 %, and about 5 % waited for a free forklift;
the busiest aisle was occupied 58–62 % of the rush, the sorting area 65–71 % (it levels off at 70–78 %). In the replay
orders held their doors 50–80 game minutes while 2–6 forklifts stood idle behind full lanes. The forecast already reads
these sites as overloaded (sorting area 111–113 %) and the suite's player signs at 90 % of the older estimate, which
reads about 80 %: the collapses are the expected result of signing past the warning. Own-door feasible starvation 0 in
every run; no charger held without crew. **No engine defect found; no rule changed.** The aisle hot spot is not in the
forecast (K, L).

## G. Performance and rendering

**Frame rate and memory** (MEASURED): `node scripts/desktop-session.mjs 4 balanced 1 --size=1920x1080
--save=<grow save> [--keys=i] [-- --use-adapter-luid=0,99038]`, the built game, vsync on as players have it, 1×,
4 minutes, medians of the 15-second samples after the first. 1.13.0 is the `.worktrees\master-1.12` build, run from
there; the branch is this build (with the bollard signals and the forecast). Vsync caps the frame rate at the 60 Hz
display, so these show no loss under vsync, not the uncapped cost.

| Run | GPU | fps | p95 / p99 (ms) | Worst frame (first sample; later) | GPU process private, first → last (slope) | JS heap |
| --- | --- | ---: | --- | --- | --- | --- |
| 1.13.0, default view | RTX 5070 Ti | 56.9 | 18.1 / 18.3 | 19; 19 ms | 400 → 423 MB (0.10 MB/s) | 51 → 46 MB |
| branch, default view | RTX 5070 Ti | 56.9 | 18.1 / 18.2 | 19; 19 ms | 388 → 407 MB (0.08 MB/s) | 59 → 37 MB |
| 1.13.0, Operations view (I) | RTX 5070 Ti | 56.9 | 18.1 / 18.3 | 52 ms (the first press); 19 ms | 398 → 415 MB (0.08 MB/s) | 76 → 44 MB |
| branch, Operations view (I) | RTX 5070 Ti | 56.9 | 18.1 / 18.3 | 53 ms (the first press); 19 ms | 400 → 423 MB (0.10 MB/s) | 73 → 57 MB |
| 1.13.0, Operations view, low-latency Auto | Intel Graphics | 56.7 | 18.1 / 18.4 | 70 ms (the first press); 19 ms | 611 → 632 MB (0.09 MB/s) | 52 → 46 MB |
| branch, Operations view, low-latency Auto | Intel Graphics | 56.7 | 18.1 / 18.4 | 71 ms (the first press); 19 ms | 618 → 643 MB (0.11 MB/s) | 53 → 64 MB |

No context losses and no console errors in any run. The Intel GPU process stays flat with the Operations view under
Auto on both builds (the 1.12 report's Off runs climbed about 3 MB/s; not repeated: nothing in the compositing
changed). The first press of I costs a one-off frame of 52–71 ms on both builds (the roof's shader), as DOCUMENTED.

**Leak check** (`node scripts/world-shots.mjs <out> --save=<grow save> --only=s-operations --toggles=N`): WebGL
geometries / textures / programs 167 / 37 / 25 before; 168 / 39 / 27 after 2 presses and the same after 120 (the
first roof lift's one-off texture and shader, as on 1.13.0: 164 / 37 / 25 → 165 / 39 / 27 after 120). The branch has
three geometries more at that save: its three docks' signal lamps. No growth.

**Frames** (real renderer, RTX, High, 1920×1080, HUD hidden, saves played by the career check's player and labelled
so): grow (Southfield grown from the unit, seed 1, day 4 14:00) and regional4 (seed 1, day 2 10:00); views a, c, s,
t, u, v (default, dock close-up, Operations by day, night, rain, a quarter turn). The contact sheet
`dock-signals-before-after.jpg` sets the same moments side by side: in 1.13.0 no door shows its state with the wall
cut away; on the branch each bollard's lamp does (red at the two docks with a truck, green at the free conveyor door;
five greens at Regional 4's empty doors). The lamps read at the default and Operations zoom, at night (unlit
material) and in rain, and the default yaw sees them past a parked truck; turned a quarter, a truck's box partly hides
the lamp of its own door (the truck itself shows the door is taken; the free door's lamp stays clear). Nothing else in the frames changed.

**Hardware not available here:** an 8 GB integrated-GPU laptop (NOT RUN, REQUIRES HARDWARE: `human-test-kit.md` §2,
now with an Operations run), AMD graphics, other Intel drivers.

## H. Quality and tests

All TESTED on this PC on 21 October 2026, on the final code.

| Command | 1.13.0 | Branch (final) |
| --- | --- | --- |
| `npm.cmd run check` (typecheck, lint, unit tests, acceptance) | PASS: 667 tests, 19/19 | PASS: 686 tests (19 new: door queue 14, progress watch 4, bollard signals 1), 19/19 |
| `npm.cmd run build` | PASS | PASS (Vite's usual chunk-size notice) |
| `npm.cmd run desktop:smoke` | — | PASS: four launches, WebGL, fonts, sounds, a killed launch's save kept, no network requests, no errors |
| `npm run sim:peaks -- all --baseline=…post-1.12.json` (36 runs) | PASS (the baseline) | PASS, every run byte-for-byte the baseline (timings aside) |
| `sim:peaks -- all --player=forecast` | (failing the revenue and shipment gates by design, another player) | identical to 1.13.0's results; same gate failures (F) |
| `npm run sim:traffic -- everything 6 60` | — | exit 0 (no simulation code changed, so its numbers are 1.13.0's) |
| `npm run sim:soak -- 240 buyForklift,extraDock` | — | exit 0 |
| `sim:career`, 72 careers | reproduces the 1.12 report | identical figures; STUCK 6 → 0, 10 quiet spells (E) |
| `sim:workload -- all --seeds=12` (144 runs) | — | D; calibration notes §7 |
| `node scripts/ui-qa.mjs` (16 screen sizes, UI sizes and Windows scalings, with the Operations view and a decision card) | (1.12: clipped 2, offscreen 6) | 0 low contrast, 0 past the edge, 0 tiny controls everywhere; the same 2 clipped lines as 1.13 (a long client product list in Compact at 1920×1080, "Operators" in the Staff roster); offscreen controls are list items below a scroll (as before) and, at 1920×1080 with 125 % scaling, the settings button with a long weather forecast: fixed and re-checked (0). Compact's 10.8 px text as in 1.13 |
| `node scripts/world-shots.mjs` (two saves, six views) and `--toggles=2` / `--toggles=120` | — | C, G |
| `node scripts/desktop-session.mjs`, six 4-minute runs | — | G |

Saves and determinism: no save field and no new setting (the folded limits are the panel's own state); the save
fixtures from 1.4.0 to 1.11.0 load and play as before (`tests/saveSafety.test.ts` in `check`), the same-seed 1×/8×
test passes, and the suite's `grow-reload` careers run on identically after a save and load in an evening peak. The
forecast changes nothing (a purity test: state and random-draw counter equal before and after 50 calls). No network
code, telemetry, dependency or remote asset was added; nothing was installed.

## I. Experiments not kept, risks

- Option A (fluid queue with bunches): kept only in the calibration script; ranked worse, more false alarms.
- A least-absolute-error fit (variability 0.4, no assignment wait) biased low (−1.0 min); not used.
- Medium marks of 4 and 5 minutes: fewer false alarms (0.8 %, 0.3 %) but caught 54 % and 30 % of material rushes.
- Risks: the door line now shows at many small sites in normal play (34 of 92 held-out room days) as an info line;
  if players read it as alarming it can be raised to 4 minutes (one constant, `DOOR_QUEUE.medium`). The wait figures
  are for the career check's player's contracts and windows. Regional's downstream door holds are under-read (D).

## J. Files, commits, artefacts

Commits on `claude/project-thread-0z6j5n` (local only): `835003e` career check: a quiet night is not a stuck yard;
`e547041` forecast: door waits and the tabs; `d9b0cec` dock signals on the bollards; `462b863` the top bar at 125 %
and larger lamps; `c5c550e` and the next commit: this report, the calibration notes (§7), playtest tasks 21–23 and
the 8 GB kit's Operations run.

New: `src/game/systems/dockQueue.ts`, `scripts/door-queue.ts`, `scripts/lib/nightTrace.ts`,
`scripts/lib/progressWatch.ts`, `tests/doorQueue.test.ts`, `tests/progressWatch.test.ts`, this report. Changed:
`systems/capacityForecast.ts`, `ui-model/capacity.ts`, `upgradeImpact.ts`, `views.ts`, `dayReport.ts`,
`ContractsPanel.tsx/.module.css`, `UpgradesPanel.tsx`, `TopBar.module.css`, `render/layers/warehouse.ts`,
`scripts/career.ts`, `scripts/workload-audit.ts`, `scripts/lib/workloadProbe.ts`, `tests/statusCues.test.ts`,
`docs/workload-forecast-calibration.md`, `docs/steam/playtest-plan.md`, `playtest-observer-notes.md`,
`human-test-kit.md`. Evidence (not committed): the worktree's `.cache\review-v113\` (audit JSON 27 MB, traces,
suite and matrix JSON, shots before and after, UI audit, desktop sessions). **Nothing pushed; no PR, tag or release.**

## K. Owner decisions

1. **Push.** Say "Push" (or "Push and publish") in the thread when you want this on GitHub.
2. **The door line's mark: 3 minutes (as built) or 4.** At 3 the line comes on 69 % of held-out rushes where trucks
   waited 5+ minutes, with 5 % false alarms, and shows at about a third of small "Room to grow" sites; at 4 it catches
   54 % with 0.8 % false alarms and shows less often. **Decided: Andrew, "Keep as 3" (21 October 2026, 07:32Z)**;
   to revisit only if the playtest (tasks 21–22) says it reads as noise.
3. **Rack-aisle hot spots at Regional** (F): a forecast line for the busiest aisle (no rule change), or a slotting
   change that spreads fast movers (a rule change: suite and your approval first). Suggested: the forecast line next.

## L. Next three

1. **Playtest tasks 16–23** (owner, 10–20 people): the Operations view, the bottleneck line, the door lines, the
   bollard signals. Benefit high; they decide whether the door line's mark and the folded tab are right.
2. **Busiest rack aisle in the forecast** (Claude): Regional's work waits there as much as at the sorting area; read
   only, calibrate with the same audit.
3. **8 GB integrated-GPU laptop** (owner or tester): `docs/steam/human-test-kit.md` §2, now with an Operations run.
   NOT RUN, REQUIRES HARDWARE; human headphones, Steam client, licence and AI-disclosure gates are unchanged and open.
