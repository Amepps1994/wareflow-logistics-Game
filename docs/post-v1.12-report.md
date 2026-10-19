# Post-1.12.0 gameplay and graphics pass (19 October 2026)

The pass after WareFlow 1.12.0, done to the post-1.12 gameplay and graphics brief of 19 October 2026. Labels:
IMPLEMENTED, MEASURED, TESTED, EXPERIMENT, NOT RUN, REQUIRES HUMAN, REQUIRES HARDWARE, NEEDS OWNER.

## A. Executive result

**What changed for a player:**

- **The Contracts tab names the limit that will give first, and why.** Before, it graded two bars (forklifts and
  doors), so a Regional depot whose sorting area (one forklift at a time) was saturated read "Room to grow" in most
  rush hours. Now it lists every limit the site has (forklifts on each shift's crew, doors, the sorting area, sorters,
  the busiest door lane, chargers, racks; the sorting area as not built where there is none), names the likely
  bottleneck with the numbers behind it, says what would help and when another forklift would not, offers a button
  where the site can act (the upgrade, the Staff tab, or the sorting area in the warehouse), lists what the figures
  leave out, and shows for an offer or a renewal which limits it moves. Upgrade cards, Needs attention, the delay
  advice and the day report read the same forecast, so they agree.
- **An Operations view** (a new camera-bar button, and I, rebindable): one press frames the docks, staging, racks and
  sorting area of the site on screen with the roof lifted, as close as the free part of the screen allows; pressing
  again goes back to the view the player came from. The roof setting is left as it was.
- **Charger screens** light while a forklift charges there, with a bar at its battery.
- **The day after an upgrade**, the day report says what it was expected to ease and what the matching delays did,
  as an observation, not a controlled test.
- **With crews set by hand below the fleet, a forklift nobody will drive this shift no longer keeps a charger all
  shift** (Andrew: "Fix it"): its driver finishes the charge, parks it in a free bay and goes home. At a site with 4 of
  8 forklifts crewed in the evening, late shipments fell from 9.4 to 6.6 a day.

**Largest gameplay benefit:** the forecast now separates trouble. In 60 simulated runs (161 site-days), days the
forecast read "Room to grow" averaged 5.0 late shipments, "Stretched" 7.8 and "Overloaded" 13.6–14.9; the 1.12
estimate's "Room to grow" days averaged 7.9, because it read the saturated Regional depots as comfortable on 18 of
their 24 days (the forecast: none). **Largest visible graphics benefit:** the Operations view brings each site's
working floor into a close isometric frame, from the van unit to Regional (E.1).

**Status: done for everything that can be automated. The human, hardware and owner gates are still open (G).**
Nothing is pushed. One game rule changed, on Andrew's word: the shift handover above, which only acts where a shift
is rostered with fewer operators than forklifts. No balance figure, save field or layout changed. The multi-day suite
passes every gate against the 1.12 baseline; 30 of its 36 runs are byte-for-byte 1.12's, and the 6 that changed are the
Regional 10 stress runs (7 night operators for 10 forklifts).

## B. Environment and provenance

- Repository `Amepps1994/wareflow-logistics-Game`, starting at `main` `77536f0` (1.12.0, package 1.12.0). The main
  checkout (on `release-fixes-1.4.0`, clean) and every other worktree were left alone, as was `C:\Games\WareFlow`.
  No dirty files were met.
- Work branch `claude/project-thread-eizxpb` in a new worktree, `.worktrees\master-1.12`. Commits: `87f980c`
  forecast and audit, `10edb0b` Operations view, `bd718fa` the panels read the forecast, `80081fb` charger screens,
  `24be78a` test kit and forecast-guided player, `2f7af06` view leak check, `cb64bcb` guided-shift hint, `0b6485e`
  hazard cage and reload-twin fixes, `860419d` the crew risk note, `d892831` this report, `4822596` the charger fix (and this update). **Nothing pushed, no pull request,
  tag, release or upload.**
- PC: Core Ultra 7 270K Plus, 63.4 GB RAM, Windows 11 Pro 10.0.26300, NVIDIA RTX 5070 Ti (driver 32.0.16.1742) and
  Intel Graphics (driver 32.0.101.5869, LUID 0,84087, booted 14 October); Node 26.11.1, npm 11.20.0, Electron 44.7.0,
  PowerShell 7.6.7. Everything ran on this PC. Before/after comparisons used a pristine copy of `77536f0`
  (`git archive`, node_modules linked).

## C. What I changed

| Change | Player-visible behaviour | Paths | Tests | Status |
| --- | --- | --- | --- | --- |
| Capacity forecast (pure: no state change, no random draw) | each limit at the busiest hour of each shift, the likely bottleneck, risk notes; weighs an offer, a renewal in place of the old terms, an upgrade or a crew change | `src/game/systems/capacityForecast.ts`, `config/contracts.ts` (`CAPACITY`) | `tests/capacity.test.ts` (13: no sort area reads not applicable, monotone in demand, saturated sorting area and a forklift, conveyor counted once, short evening crew, no operators finite, renewal replaces, purity and determinism, upgrades move their limits, cold/hazard goods, full cage) | IMPLEMENTED, TESTED, calibrated (D) |
| Contracts tab | rows per limit with notes, the bottleneck's why and advice, action buttons, risks, what the figures are; offers and renewals show the limits they move | `ui-model/capacity.ts`, `ui-model/contracts.ts`, `ContractsPanel.tsx/.module.css` | `tests/capacityView.test.ts` (7 scenarios), `tests/contracts.test.ts` | IMPLEMENTED, TESTED |
| Upgrade cards | every limit the upgrade moves; "leaves the likely bottleneck as it is"; a forklift warned against where a one-forklift lane or the sorters limit | `ui-model/upgradeImpact.ts`, `UpgradesPanel.tsx` | `tests/waiting.test.ts`, `capacityView` | IMPLEMENTED, TESTED |
| Needs attention | a rush-hour forecast over capacity, pointing at its place; an offer's line says what it would do | `ui-model/views.ts` | `capacityView` | IMPLEMENTED, TESTED |
| Delay advice for a backed-up conveyor | names the sorting area's lane or the forklifts when the sorters kept up (the old advice always said "more sorters") | `ui-model/delays.ts`, `ui-model/dayReport.ts` | `capacityView` | IMPLEMENTED, TESTED |
| After an upgrade | the day report the next day: what it was expected to ease, that delay on the day before and after, shipments; "not a controlled test" (session only, not saved) | `ui-model/dayReport.ts`, `LeftStack.tsx`, `stores/uiStore.ts` | `capacityView` | IMPLEMENTED, TESTED |
| Operations view | button and I (Settings → Controls can move it); frame from the layout, the rotation and the HUD insets; roof lifted without touching the setting; again goes back; zooming out, taking the roof back, Reset, Whole site, a focus or another site end it; reduced motion lands at once | `render/operationsView.ts`, `WorldRenderer.ts`, `CameraToolbar.tsx`, `keys.ts`, `useKeyboardShortcuts.ts`, `uiStore.ts` | `tests/camera.test.ts` (3: every framed point on screen for three sites × three screens × three rotations; site adaptation; the state machine), `tests/keyboard.test.ts` (rebinding) | IMPLEMENTED, TESTED |
| Charger screens | lit while charging with the battery bar, dark when free; nothing animates on its own | `render/layers/warehouse.ts` | `tests/statusCues.test.ts` | IMPLEMENTED, TESTED |
| Guided shift | the unload step names the Operations view beside the roof key | `tutorialCopy.ts` | `tests/tutorial.test.ts` | IMPLEMENTED, TESTED |
| Workload audit | `npm run sim:workload` | `scripts/workload-audit.ts`, `scripts/lib/workloadProbe.ts`; suite scenarios in `scripts/lib/peakScenarios.ts` (suite output unchanged) | — | IMPLEMENTED |
| Forecast-guided career player | `--player=forecast` in `sim:career`, `sim:peaks`, `sim:workload`: signs by the forecast and buys the named limit's remedy | `scripts/lib/careerPlayer.ts` | — | EXPERIMENT (D.4, D.5) |
| Test kit | Operations shots, view leak check (`--toggles`), UI-audit steps; five new playtest tasks | `scripts/world-shots*`, `scripts/ui-qa.mjs`, `docs/steam/playtest-*.md` | — | IMPLEMENTED |
| Shift handover with a short roster (Andrew: "Fix it") | on a shift rostered with fewer operators than forklifts, once every operator has a forklift and none has this one, the outgoing driver finishes a charge under way, waits up to 20 game minutes for a free bay, unplugs and parks; nothing changes with every forklift crewed | `src/game/systems/staffSystem.ts` (`releaseOutgoing`) | `tests/staff.test.ts` (2: parked off the charger, failing on 1.12.0; handed over at the charger when relief comes) | IMPLEMENTED, TESTED, MEASURED |

Not changed: the default camera, art, palette, materials, lighting, post-processing, worker population, cargo, any
other simulation rule, balance, reputation (road penalty stays 0.3 a truck a game minute), XP, prices, saves or layout.
Rejected or deferred: a queueing-aware door model (D.3); a first version of the handover fix that unplugged whenever the
relief had not yet arrived, which also moved fully crewed sites (classic Southfield on time 89 → 79 % in the suite);
a sorter "scan only while scanning" pose (the scanner already shows while a sorter works; no evidence it misleads).
Tried and left out on measurement: switching off a forklift nobody is aboard so it keeps its charge (Andrew asked for
the fix). Applied everywhere it moved fully crewed sites (classic Southfield on time 92 → 86.6 % in the suite, a gate
failure). Applied only to shifts rostered below the fleet, the short-crew site ran 7.9 late a day instead of 6.6 and
the suite's Regional 10 on time fell to 60.7 % (gate 65.2 %); adding a top-up by the next crew's operator before the
rush gave 7.6 late a day and failed the same gate. The drain stays as it was in 1.12.

## D. Gameplay capacity evidence

The full calibration is in `docs/workload-forecast-calibration.md`. In short:

### D.1 Named constraints, before and after (rush hours, career-player sites, 6 seeds each)

| Site | 1.12 estimate | Capacity forecast: figure, named limit | What the site did |
| --- | --- | --- | --- |
| Regional, 10 forklifts, game's own crews | 81 %, "Room to grow" | 113 %, sorting area (every rush hour), overloaded | sort lane busy 70 % (saturated), every sort lane full 45 % of the rush, 220 late shipments in 12 site-days |
| Regional 10, staged stress | 80 % | 111 %, sorting area | sort lane 68 %, 281 late in 12 days |
| Regional 4 | 79 % | 79 %, forklifts | 35 late in 12 days |
| Regional 4 over-signed (120 %) | 113 % | 113 %, forklifts | conveyor backed up by forklifts not clearing the lanes (sort lane 43 %); the advice now says forklifts, not sorters |
| Southfield from the van unit | 80 % | 88 %, sorting area 55 % / forklifts 34 % of rush hours | trucks wait for a door (one door each way): 18 truck-min a rush hour; a risk note now says so |
| Classic Southfield, 4 forklifts | 88 % | 88 %, forklifts | as before; door queues 10 truck-min a rush hour |

### D.2 Late shipments by band

| Band | Forecast: site-days, late a day (p90) | 1.12 estimate: site-days, late a day (p90) |
| --- | --- | --- |
| Room to grow | 75, **5.0** (10) | 108, **7.9** (19) |
| Stretched | 37, 7.8 (17) | 30, 11.7 (23) |
| Overloaded | 49, 14.3 (27) | 23, 7.5 (13) |

### D.3 Where it is still wrong (from the same runs)

- Door queues at one or two doors each way: 13–24 truck-minutes a rush hour lost at door figures of 50–100 %. The door
  figure is the 1.12 model's, unchanged; a risk note names one-door sites. A queueing-aware model is the top next step.
- The named limit matches the game's booked delay cause in 17 % of held-up rush hours (1.12: 14 %): the game books time
  where trucks wait (mostly for a door), not at the limit that kept the door busy. Not a useful test either way.
- A short crew (4 of 8) read 78 % "Room to grow" while the site ran 9.4 late a day: forklifts left without an operator
  stood on two of three chargers all shift and the crewed ones queued to charge. Fixed in the simulation on Andrew's
  word (C): 6 seeds, 72 h, late 9.4 → 6.6 a site-day, truck time lost 29.0 → 4.7 h a day, jobs waiting for a forklift
  6.1 → 1.7, forklift-seconds waiting for a charger 127 → 90 an hour.
- Chargers and door lanes are rough estimates (over-read at small sites, under-read with a 60 % charge threshold).
- Found and fixed in the audit: a full four-position hazard cage read Regional as "Overloaded" (36 % of rush hours)
  with no storage delay at all; specialty zones are now risk notes unless an offer's goods need them.

### D.4 A player who heeds the forecast (multi-day suite, EXPERIMENT)

`npm run sim:peaks -- all --player=forecast` against the branch (= 1.12) baseline; the player signs by the forecast and
buys the named limit's remedy. Same seeds; every run takes its own path once a decision differs.

| Scenario | Collapsed | Median reputation (lowest) | On time | Revenue | Shipments |
| --- | --- | --- | --- | --- | --- |
| grow (12) | 1 → 1 | 88.4 (55.8) → 87.9 (80.6) | 92.0 → 92.9 % | −2.2 % | −6.1 % |
| grow, reloaded (6) | 0 → 0 | 89.3 (82.1) → 87.4 (84.3) | 90.2 → 88.4 % | −4.0 % | −6.2 % |
| grown (6) | 2 → 1 | 77.0 (48.0) → 87.4 (3.2) | 89.3 → 92.0 % | −8.7 % | −9.0 % |
| regional4 (6) | 2 → 2 | unchanged | unchanged | unchanged | unchanged |
| regional10, stress (6) | 6 → 5 | 1.3 (0) → 20.0 (8.1) | 65.2 → 71.4 % | −24 % | −22 % |

Fewer collapses and a higher worst case at grow and the stress site, for 2–24 % less revenue; not uniformly better
(one grown seed collapsed that did not before, and two that did recovered). Safety nets: 0 invariants, orphans,
economy faults or reload differences. It shows the forecast is useful to heed, not that players should be made to:
the game never blocks a contract.

### D.5 Grow, expand and hybrid

`node career-matrix.mjs` (a runner for `scripts/career.ts 120 <seed> 0.85 24 unit defaults <policy> [network]
[--player=forecast]`, the suite's 12 seeds, 72 careers of 120 game hours). Medians are the upper middle of 12, as in
the 1.12 report, whose figures the 1.12 player reproduces exactly (grow $63,428, expand $103,449, hybrid $89,607, the
same lowest cash, reputation and on-time share): no hidden change to contracts, pay or the random draws.

| Policy | Player | Median net (min–max) | Lowest cash, median | Runs below $0 | Capital spent, median | Median reputation (runs under 50) | On time | Level 3 at (game h) | Second site opened (game h) |
| --- | --- | --- | --- | ---: | --- | --- | --- | ---: | ---: |
| grow network | 1.12 estimate | $63,428 ($52,991–$69,555) | $3,893 | 0 | $92,250 | 88.5 (0) | 92.9 % | 76.9 | – |
| grow network | forecast-guided | $63,739 ($58,976–$72,371) | $3,847 | 0 | $74,500 | 88.0 (0) | 94.6 % | 77.9 | – |
| expand | 1.12 estimate | $103,449 ($83,537–$114,263) | $3,720 | 0 | $144,750 | 92.6 (0) | 94.6 % | 57.2 | 29.7 |
| expand | forecast-guided | $115,972 ($72,902–$123,502) | $3,900 | 0 | $149,250 | 91.1 (0) | 92.9 % | 58.4 | 30.4 |
| hybrid | 1.12 estimate | $89,607 ($69,311–$95,684) | $3,816 | 0 | $133,500 | 92.6 (0) | 94.6 % | 76.9 | 63.9 |
| hybrid | forecast-guided | $84,247 ($56,756–$107,663) | $3,765 | 0 | $133,250 | 93.6 (0) | 94.6 % | 80.8 | 64.0 |

- **Expanding at level 2 still nets the most** with either player (+63 % over growing first with the 1.12 player, +82 %
  with the forecast-guided one). Generated by a model player, not players' choices or enjoyment: a question for the
  playtest (task 11), not a rebalance. No price, XP or reward was changed.
- **The forecast-guided player** (a fourth strategy, "logistics-efficient": it signs by every limit and buys the named
  limit's remedy instead of a forklift or a dock by default) spends $17,750 less on its growing career for the same
  net and 1.7 points more on time; it nets 12 % more expanding and 6 % less with the hybrid (wider spread). It plays by
  the information the Contracts tab shows, under the same 85 % limit, with no extra money.
- One run in every group (seed 3) logs the career check's STUCK warning: no truck finished for two game hours on
  day 2 at night (00:25–02:25). Pristine 1.12.0 logs the same at the same moment, so it predates this pass; the 1.12
  report's "none stuck" missed it. Not investigated further here (H).
- Engagement time without a meaningful choice, downtime, contracts lost and credit use: the career check prints the
  longest stretch without a choice and the clients each day; not tabulated in this pass (NOT RUN).

## E. Graphics evidence

### E.1 Frames (real renderer, RTX 5070 Ti, High, 1920×1080, HUD hidden; saves played by the career check's player, not a person)

`node scripts/world-shots.mjs <out> --save=<save> --only=a-day-default,b-day-roof-off,s-operations,t-operations-night,u-operations-rain,v-operations-yaw2,w-operations-live`
on four saves written by `npm run sim:peaks -- save`: grow seed 1 day 4 14:00 (Southfield grown from the unit),
grown seed 1 day 3 10:00 (classic, 4 forklifts), regional4 seed 1 day 2 10:00, regional10 seed 1 day 2 17:00
(**staged stress**). Contact sheet: default view against the Operations view, one row per save
(`operations-view-sheet.jpg`, sent with this report; frames in the session's scratch folder, not committed).

- Every save frames its own working floor: the unit's two doors, conveyor and sorting area; the classic warehouse's
  four doors and racks; Regional's five doors, eight rack lines, conveyors, sorting area and cold-room edge. Racks,
  conveyors, forklifts with pallets, checkers and sorters read at that zoom; nothing was staged or added.
- The roof lifts although the setting stays "closed"; night and rain stay readable (the docks' lights and the work
  lamps carry the night shot); a quarter turn re-frames from the same rotation.
- 1280×720 and the other UI-audit sizes: the frame sits in the part of the screen the pages and a decision card leave
  free (`ui-qa` shots `operations` and `decision-operations`).

### E.2 Interaction, accessibility and performance

- UI audit (`node scripts/ui-qa.mjs`, the built game, 16 screen sizes, UI scales and Windows scalings, now with the
  Operations view over the clean view and over a decision card): on every new or changed screen 0 low-contrast text,
  0 past the edge, 0 tiny controls. Compact's 10.8 px text and the two clipped client lines are as in 1.12.
- View models: the Contracts tab 0.14 ms, Needs attention 0.08 ms, all 18 upgrade cards 0.6 ms a refresh on the
  Regional 10 save.
- Leak check (`world-shots --toggles`): WebGL geometries/textures/programs 212/49/26 before; 212/50/27 after 2
  presses and the same after 320 (the first roof lift's one-off texture and shader); JS heap flat.

### E.3 Frame rate and memory (built game, vsync on as players have it, Balanced, 1920×1080, 1×, the grow save)

`node scripts/desktop-session.mjs 4 balanced 1 --size=1920x1080 --save=<grow save> [--keys=i] [--settings={"lowLatency":"off"}] [-- --use-adapter-luid=0,84087]`;
the 1.12.0 run is the pristine copy's own build. Medians of the 15-second samples after the first; the display refreshes
at 60 Hz, so frame rate tops out there and these show no loss under vsync, not the uncapped cost.

| Run | GPU | fps | p95 / p99 (ms) | Worst frame | GPU process private, first → last (slope) | JS heap |
| --- | --- | ---: | --- | ---: | --- | --- |
| 1.12.0, default view | RTX 5070 Ti | 56.7 | 18.2 / 18.5 | 19 ms | 388 → 407 MB (0.08 MB/s) | 56 → 44 MB |
| branch, default view | RTX 5070 Ti | 56.8 | 18.2 / 18.4 | 19 ms | 393 → 421 MB (0.12 MB/s) | 50 → 51 MB |
| branch, Operations view (I) | RTX 5070 Ti | 56.8 | 18.2 / 18.5 | 53 ms once (the first press: the roof's shader), then 19 | 393 → 415 MB (0.10 MB/s) | 79 → 53 MB |
| branch, default view, low-latency Auto | Intel Graphics | 56.7 | 18.1 / 18.5 | 19 ms | 579 → 609 MB (0.13 MB/s) | 71 → 41 MB |
| branch, Operations view, low-latency Auto | Intel Graphics | 56.7 | 18.1 / 18.4 | 53 ms once, then 19 | 578 → 601 MB (0.10 MB/s) | 77 → 57 MB |
| branch, Operations view, low-latency Off | Intel Graphics | 56.7 | 18.1 / 18.2 | 53 ms once, then 19 | 871 → 1,562 MB (**3.07 MB/s**) | 65 → 57 MB |

No context losses or console errors in any run. The Operations view costs nothing measurable here, on either card;
with the low-latency view Off the Intel GPU process climbs as 1.11 measured (2.3–4.1 MB/s), Auto keeps it flat with the
Operations view on too. The 8 GB laptop is still not tested (REQUIRES HARDWARE), and one desktop's two GPUs say nothing
about AMD or other Intel drivers.

## F. Regression and test summary

All on this PC, 19 October 2026.

| Command | 1.12.0 | Branch (final) |
| --- | --- | --- |
| `npm.cmd ci` (Electron's 44.7.0 binary copied from the 1.11 worktree) | — | PASS |
| `npm.cmd run check` (typecheck, lint, unit tests, acceptance) | PASS: 640 tests, 19/19 | PASS: 667 tests (27 new: capacity 13, capacity view 7, camera 3, staff 2, keyboard 1, status cues 1; the tutorial, contracts and waiting tests extended), 19/19 |
| `npm.cmd run build` | PASS | PASS (Vite's usual chunk-size notice) |
| `npm.cmd run desktop:smoke` | PASS | PASS: four launches, WebGL, fonts, sounds, a killed launch's save kept, no network requests |
| Steam folder: `electron-builder --config electron-builder.steam.yml` to the scratch folder, `steam-validate.mjs`, `desktop-smoke.mjs --channel steam` | 19 checks, 1 warning | PASS: 19 checks, 1 warning (exe not code-signed); Steam-channel smoke passed. Nothing uploaded |
| `npm run sim:peaks -- all --baseline=tests/fixtures/peaks/baseline-post-1.11.json` (36 runs, 3–5 game days) | the baseline | Before the charger fix: PASS, **every run identical** to the baseline. With it: PASS, all gates; 30 runs identical; Regional 10 stress: on time 65.2 → 67.9 %, own-door wait p95 66 → 59 game min, revenue −2.3 %, shipments −3.7 %, still 6 of 6 collapsed. Kept as `tests/fixtures/peaks/baseline-post-1.12.json` |
| `sim:peaks` with `--player=forecast` | — | EXPERIMENT (D.4): safety nets all zero, reloads identical; revenue and shipment gates fail by design (a different player) |
| `npm run sim:workload -- all` (60 runs) | — | D, calibration notes; with `--player=forecast` as well |
| `sim:career` 12 seeds × 3 policies × 2 players × 120 h | reproduces the 1.12 report | D.5; no game over, nobody below $0; seed 3's pre-existing STUCK warning in every group |
| `node scripts/ui-qa.mjs` (16 screen sizes and scales, with the Operations view) | (1.12: 66 screens) | 0 low contrast, 0 past the edge, 0 tiny controls on every new or changed screen |
| `node scripts/world-shots.mjs` on four saves, and `--toggles=2` / `--toggles=320` | — | E.1, E.2 |
| `node scripts/desktop-session.mjs 4 balanced 1 --size=1920x1080` on the RTX and the Intel GPU | — | E.3 |

Saves and determinism: no save field, no new setting (the Operations view and the day report's note are session
state), so the 1.4.0, 1.9.0, 1.10.0 and 1.11.0 fixtures load and play on as before (`tests/saveSafety.test.ts` in
`check`); the same-seed 1×/8× determinism test passes; a save and load in an evening peak runs on identically in all six
`grow-reload` careers, with either player. Accessibility: the new button has a label with its key, the rows carry text
labels and screen-reader names (colour is never the only cue), reduced motion snaps the Operations view, and the key
can be moved in Settings → Controls. Offline and security: no network code, telemetry, dependency or remote asset.

## G. Open risks and owner actions

| Item | State | Owner / next actor |
| --- | --- | --- |
| Forklifts left without an operator held the chargers (crews set by hand below the fleet) | FIXED on Andrew's word (C, D.3); suite gates pass | — |
| Forklifts left without an operator drain while they stand (one went from 41 % to 0 % overnight in the trace) and come back to the next crew low | TRIED on Andrew's word ("fix"), LEFT OUT: both versions failed a suite gate (below) | Claude, later: find why a flat forklift at the change helps the next crew before trying again |
| Door queues at one or two doors each way read "Room to grow" | MEASURED; risk note | Claude, next pass: a queueing-aware door figure (changes what players and the career player sign; suite and approval first) |
| Independent playtest (now 20 tasks, five new) | NOT RUN, REQUIRES HUMAN | owner: `docs/steam/playtest-plan.md`, `playtest-observer-notes.md` |
| 8 GB integrated-GPU laptop, 30+ min, with the Operations view | NOT RUN, REQUIRES HARDWARE | owner or tester: `docs/steam/human-test-kit.md` §2 |
| Headphones listening, manual Windows checks, Steam client, sounds licence, AI disclosure, store assets | unchanged from 1.12: NOT RUN / NEEDS OWNER | owner |
| Career check seed 3: no truck finished for two game hours on day 2 at night (also on pristine 1.12.0) | MEASURED, not investigated | Claude, a later pass |
| Publish | NOT DONE | owner: say "Push" or "Push and publish" |

Trade-offs to accept or reject:
- The Contracts tab's figure is now the largest of more limits, so some sites read tighter than in 1.12 (Regional 10:
  81 % → 113 %). Suggested: accept (it is what the site does).
- A forecast-guided player trades 2–24 % revenue for fewer collapses (D.4). No game change; suggested: no rebalance.

## H. Recommended next three iterations

1. **Queueing-aware door figure** (player benefit high, risk medium, effort medium, confidence medium): the one
   limit the audit shows under-read; it needs the suite and an owner decision because it changes what gets signed.
2. **The night stall in career seed 3** (benefit unknown, risk low, effort small to look): no truck finished for two
   game hours on day 2 at night, on 1.12.0 too; find out whether it is a quiet night or a jam.
3. **Playtest the forecast and the Operations view** (benefit high, effort owner time): tasks 16–20; whether players
   find the view and read the bottleneck correctly decides what to do next.

## Final table

| Requirement | Status | Evidence | Remaining work | Owner / next actor |
| --- | --- | --- | --- | --- |
| M0 audit and baseline | DONE | B; suite and career matrix reproduce 1.12 exactly | — | — |
| M1 forecast with sorting, lanes, crews, charging, racks | DONE (doors keep the 1.12 model) | `capacityForecast.ts`, 13 tests, calibration notes | queueing-aware doors (D.3) | Claude, next pass |
| M1 forecast never mutates state or uses RNG | TESTED | purity test; suite byte-for-byte | — | — |
| M1 overloaded Regional not called comfortable | TESTED, MEASURED | Regional 10: "room" on 0 of 24 site-days (1.12: 18) | — | — |
| M2 named bottleneck before accepting | DONE | offer cards, capacity view tests, UI audit | playtest tasks 17–18 | owner |
| M2 upgrade advice agrees with forecast and delays | DONE | upgrade cards, delay advice, Needs attention, day report share one model; tests | — | — |
| M2 after-action feedback | DONE (session only) | day report line, test | playtest task 19 | owner |
| M3 Operations view at every site size | DONE | contact sheet (four saves), camera tests on three layouts × three screens × three rotations | playtest task 16 | owner |
| M3 roof restored, keybinds, reduced motion, site switch | TESTED | OperationsMode and keyboard tests; reduced motion via the rig's snap | — | — |
| M3 no leaks over 100+ toggles | MEASURED | 320 presses: no growth after the first | — | — |
| M4 truthful, state-driven cues only | DONE (charger screens) | statusCues test; no fake workers, cargo or events | playtest task 20 | owner |
| M4/E graphics cost | MEASURED (RTX, Intel desktop) | E.3 | 8 GB laptop | owner or tester |
| M5 grow / expand / hybrid matrix, fourth strategy | DONE | D.5 | playtest task 11 | owner |
| M5 no unsupported rebalance | KEPT | no balance, price, XP, reputation change | — | — |
| Multi-day safety gates | PASS | suite: 0 invariants, orphans, economy faults, reload differences | — | — |
| Save compatibility | PASS | saveSafety fixtures 1.4–1.11; no schema change | — | — |
| Uncrewed forklifts on chargers | FIXED (Andrew: "Fix it") | staff tests; audit 9.4 → 6.6 late a day; suite gates pass | — | — |
| Independent playtest, headphones, Steam client, licence, AI disclosure | NOT RUN / NEEDS OWNER | kit in `docs/steam` | as listed in G | owner |
| Publish | NOT DONE | — | "Push" / "Push and publish" | owner |
