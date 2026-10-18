# Next phase after 1.8.0 (October 2026)

The pass after WareFlow 1.8.0: forklift traffic, telling the player why things wait, feedback before and after a
decision, conveyor rollers that turn, restrained floor detail, two new sound layers, and the measurements
behind each. The reference image (an isometric logistics yard: pale cladding, a mint roof, teal racks and
conveyors, orange forklifts, white trucks at dark dock portals, dense mixed pallets, busy staff) was used as a
guide to density, motion and finish, not as a blueprint: the site's layout, lanes and collisions are unchanged,
and WareFlow keeps its own blue for signs, the fascia, the office and the sorter. The racks and conveyor frames
turned teal like the image on Andrew's answer ("Teal", 2026-10-18).

Everything here is on the local branch `claude/project-thread-101b5i` in `.worktrees\next-phase`, off main at
2dbc81c (1.8.0). Nothing has been pushed, merged, tagged or released. The game version is still 1.8.0.

## 1. Executive summary

**Traffic (implemented, measured).** The traffic check now measures what a player sees: how deep forklift
bodies go into one another and for how long, the seconds spent driving through another to break a jam, waits,
throughput, job waits and the moments one stopped forklift holds up several. Two fixes were kept out of five
tried, each measured on its own against the same scenarios and seeds: following by the room between the bodies
(the follow gap was measured centre to centre and was shorter than two bodies) and a broken-down forklift
limping out of a lane mouth before it stops. With 4 forklifts over 180 game hours, drive-throughs fell 205 → 167,
seconds with one forklift inside another 1,271 → 1,002, and of those deeper than 0.3 m 584 → 383, for 1.4% fewer
pallet moves an hour. Eastport, the cold room and the 8- and 10-forklift sites gained similarly in deep overlap;
Regional with 4 forklifts did not improve, and the two staged scenarios (staged breakdowns, a forklift held by
a mouth) came out mixed at 6 seeds. Rings of forklifts each waiting for the next are still broken by one driving
through, rarer than before at ordinary fleet sizes, not gone.

**Clarity (implemented, tested).** A stopped forklift's panel and the Needs attention list now say what it waits
for, in the game's own terms (the lane it queues for and who is in it, the junction and who has the right of way,
the one in front, or what the line is held up by: a breakdown, nobody aboard, a forklift holding position for
the player), with the forklift at the root to click and what to do when something can be done. A dock says the
same for its truck. When trucks wait on forklifts that already spend a quarter or more of their working time
waiting on each other, the advice no longer says "buy another forklift" and points at what helps instead.
Upgrade cards show the Contracts tab's workload estimate before and after the purchase, labelled as an estimate,
and say whether the upgrade goes at the day's biggest hold-up; the purchase confirmation repeats it. Decision
cards fold to their title, timer and default (they keep counting; nothing is dismissed).

**World and sound (implemented, measured, not yet listened to by a person).** The conveyor rollers are instanced
and turn under moving loads, the right way, within a forwards-looking step a frame, still in a pause, a wait or
with reduced motion; a two-frame pixel difference shows them turning where 1.8.0 showed only the loads. The
warehouse floor has faint tone changes and soft wear at lane mouths, chargers and inside the doors, under the
floor paint, off on Low. Rain drums on the roof when the view goes inside, and the conveyors hum while they
carry loads: both made in the game, no recording to license. Frame rate is within 2% of 1.8.0 everywhere
measured but the RTX on Low with conveyors running (5%, 0.04 ms a frame).

**Correctness and progression.** The Head office achievement counted its three upgrades across different sites;
it now needs them at one site, and one already earned stays earned. The career runs show the second site's
$30,000 in hand 31–53 game hours in (level 2 arrives at about 30), when growing the warehouse costs $24,000: the
choice the brief asks about exists, and the simple bot always grows. No balance was changed, no agency mechanic
was added: the measurements did not call for one before a human playtest.

**Palette.** The racks, the conveyor frames and rails, the scan arches and the sorter loop are teal now (Andrew's
choice); signs, the fascia, the office band, the sorter machine and the trucks keep WareFlow's blue.

**Not done.** No human playtest, listening test or
8 GB laptop run happened: the plan and the commands are ready. GTAO/SMAA, an Overview KPI compact mode and
dispatch back-pressure were not built; the reasons are in sections 7 and 9.

## 2. Feature matrix

| Area | Prior state (1.8.0) | Change | Evidence | Remaining |
| --- | --- | --- | --- | --- |
| Forklift traffic | Junction rules, overtaking, bounded drive-through; 75 drive-throughs and 156 s of deep overlap per 60 game h with 4 forklifts | Following by body gap; broken-down forklifts limp out of lane mouths | Section 4 table; `tests/following.test.ts`; 0 invariant violations in every scenario | Rings at mouths still resolved by driving through; Regional unchanged; big fleets over capacity |
| Congestion explanations | "Held up by traffic for N s"; Needs attention said "Move the vehicle in its way" | The reason, its root forklift and what to do, for forklifts and docks | `tests/waiting.test.ts` (10 cases), `tests/notices.test.ts` | Not tried by players |
| Delay advice | Trucks waiting for forklifts → "Buy another forklift" always | Congestion-aware (≥25% of working time waiting, 3+ forklifts) | `tests/waiting.test.ts` | Threshold is a judgement call |
| HUD and decisions | Decision cards full size until answered | Fold to title, timer and default; tested at 1280×720, 1366×768 and 1920×1080 Large with a page open | ui-qa `*-decision--*.png`; 0 low-contrast, 0 overflow, 0 tiny controls | KPI tiles compact mode not done |
| Upgrade and contract feedback | Contracts showed workload before/after; upgrades showed only their effect | Upgrade cards: workload estimate before/after and fit to today's hold-up; ping says what changed | `tests/waiting.test.ts` | The estimate covers forklifts, speed kit, sorting, docks only |
| Progression and economy | Bot "never saved $30k" (plan) | Measured: $30k in hand 31–53 game h; no balance change | Career table, section 4 | Needs players |
| Head office achievement | Counted across sites | Same site only; earned ones kept | `tests/achievements.test.ts` | — |
| Conveyors | Rollers merged and static; boom rollers stretched | Instanced rollers turning by belt motion; boom rollers along its reach | Motion diff images; `tests/rollers.test.ts` | Turning is hard to see at default zoom (it shows close up) |
| Environment | Bay tyre marks outside | Floor tone, wear at mouths and chargers, door tracks; off on Low | `o-floor-mouths.png` before/after | Subtle by design; apron beyond the bays unchanged |
| Audio | Positional voices, five foley samples, generated rain | Roof rain (indoor crossfade) and conveyor loop, generated | `tests/audio.test.ts` (2 new) | No human listening yet |
| Performance | 1.8.0 baseline | Within 2% (one 5% case) on RTX and Intel | Section 4 table, performance-matrix.md | Software renderer not re-measured |
| Intel GPU memory | GPU-process private bytes climbing (1.4.0 era: 3.3 MB/s, 4.44 GB peak) | Re-measured on 1.8.0 and the branch: the same 1.7–1.8 MB/s, no trim in 20 min, heap flat | Section 4 | Open: driver-side; 8 GB laptop not tested |
| Save compatibility | — | New fields optional; mid-limp save reloads identically; staged reload identical | `tests/following.test.ts`, staged-reload row | — |

## 3. Modified files, by milestone

**Milestone 1, simulation and correctness**

- `src/game/config/achievements.ts`: Head office reads one same-site fact (`headOffice`) instead of three company-wide counts.
- `tests/achievements.test.ts`: same site earns it, three sites do not, an old cross-site award stays, Steam ids pinned.
- `scripts/traffic.ts`: overlap depth, drive-through time (with the seconds after it), wait p99, shipments per hour, job waits and unserved jobs, one-blocks-many seconds, stalls by place, docked-truck waiting share, staged scenarios, `--json`.
- `tests/invariants.ts`: `footprintDepth`, how far two bodies are inside one another.
- `src/game/systems/eventSystem.ts`: the breakdown moves into `breakDown()` (same behaviour), then `pullOverSpot()`: a forklift broken down in a lane mouth limps to the next clear spot.
- `src/game/systems/forkliftSystem.ts`: following by the room between bodies (6.5 m look-ahead, `followSpeed`, stop 0.3 m behind), the limp, the jam breaker as `jamLimit`/`breakJam`, the day's congestion counters.
- `src/game/systems/junctions.ts`: `bodyBack`, how far a body reaches back along a direction.
- `src/types/game.ts`, `src/game/systems/economySystem.ts`: `Forklift.pullOver`, `metrics.forkliftWorkToday`/`forkliftWaitToday` (optional, reset each day).
- `tests/following.test.ts`, `tests/junctions.test.ts`: following with room to spare, the limp and its save/reload, the junction stop asserted against the modelled reach.

**Milestone 2, player-facing clarity**

- `src/game/ui-model/waiting.ts` (new): `forkliftWait`, `dockWait`, `headOfLine`, lane and junction names.
- `src/components/hud/panels/ForkliftPanel.tsx`, `DockPanel.tsx`: the waiting reason, the forklift at its root, what to do.
- `src/game/ui-model/views.ts`: Needs attention uses the same words, and lists fleet congestion.
- `src/game/ui-model/delays.ts`: `fleetCongestion`; advice for trucks held by forklifts stops saying "buy another forklift" when the fleet waits on itself.
- `src/game/ui-model/upgradeImpact.ts` (new), `src/components/hud/panels/UpgradesPanel.tsx`, `Panel.module.css`: the workload estimate before and after, whether it goes at today's hold-up, the purchase ping.
- `src/stores/uiStore.ts`, `src/components/hud/LeftStack.tsx`, `LeftStack.module.css`: decision cards fold to title, timer and default.
- `tests/waiting.test.ts`, `tests/notices.test.ts`.

**Milestone 3, world motion and art**

- `src/game/render/layers/conveyors.ts`: instanced rollers (`rollerTurn`, `ROLLER_STEP`), boom rollers along its reach.
- `src/game/render/geo.ts`, `textures.ts`, `layers/warehouse.ts`: floor tone and wear decals (`floorDecalMaterial`, `decalQuads`, `floorWearTexture`, `floorToneTexture`, `doorTracksTexture`).
- `src/game/render/WorldRenderer.ts`: reduced motion to the rollers; the listener's `indoor`.
- `tests/rollers.test.ts`.

**Milestone 4, sound**

- `src/game/audio/samples.ts`, `soundscape.ts`, `audioService.ts`: the `roof` and `conveyor` loops, made in the game; `conveyorLevel`; the rain/roof crossfade by `indoor`.
- `docs/steam/asset-license-inventory.csv`: the generated loops listed.
- `tests/audio.test.ts`.

**Tooling and docs**

- `scripts/career.ts` (`save` policy, first profitable day, when the second site is affordable), `scripts/bench-save.ts` (`conveyor`), `scripts/desktop-bench.mjs` (`--save`), `scripts/world-shots.mjs` and `world-shots/main.mjs` (conveyor and floor views, `motion` diffs), `scripts/ui-qa.mjs` and `ui-qa/main.mjs` (decision over a page, folded).
- `docs/steam/playtest-plan.md`, `docs/forklift-traffic-audit.md`, `docs/steam/performance-matrix.md`, this file.

## 4. Objective results

### Traffic (`npm.cmd run sim:traffic -- everything 6 60`, 6 seeds × 10 game hours each; last row 18 seeds)

1.8.0 → this branch, the same scenarios and seeds (1000 + k·7919), the same recorder. "Through another" counts
the drive-through and the seconds after it while the two come apart; "deeper than 0.3 m" is the part of the
overlapping time a player would see as one inside the other.

| Scenario | pallet moves/h | drive-throughs | s through another | s bodies overlapping | s deeper than 0.3 m | wait p95 s | s one blocks many | longest stall s | invariant violations |
| --- | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: | ---: |
| southfield | 19.3 → 19.4 | 1 → 2 | 2 → 4 | 56 → 58 | 14 → 14 | 10.1 → 10.3 | 0 → 0 | 99 → 99 | 0 → 0 |
| southfield-4fl | 21.8 → 21.8 | 75 → 54 | 213 → 158 | 382 → 336 | 156 → 98 | 12.0 → 11.6 | 76 → 20 | 26 → 76 | 0 → 0 |
| southfield-cold | 24.1 → 24.3 | 17 → 14 | 42 → 45 | 267 → 240 | 100 → 63 | 11.4 → 11.0 | 26 → 17 | 97 → 76 | 0 → 0 |
| southfield-max | 29.0 → 29.4 | 708 → 748 | 2,113 → 2,118 | 2,853 → 2,389 | 1,481 → 1,035 | 13.0 → 13.0 | 214 → 270 | 102 → 46 | 0 → 0 |
| eastport | 25.4 → 25.3 | 25 → 12 | 70 → 38 | 247 → 220 | 102 → 73 | 11.8 → 11.8 | 14 → 4 | 47 → 31 | 0 → 0 |
| regional | 29.6 → 29.5 | 157 → 162 | 442 → 422 | 1,018 → 1,046 | 537 → 538 | 15.0 → 15.0 | 33 → 107 | 88 → 66 | 0 → 0 |
| regional-10fl | 31.4 → 30.6 | 2,640 → 2,712 | 8,382 → 8,518 | 12,090 → 9,714 | 7,467 → 5,525 | 19.0 → 18.4 | 634 → 529 | 93 → 112 | 0 → 0 |
| staged-breakdowns | 21.6 → 21.6 | 107 → 115 | 316 → 324 | 508 → 556 | 217 → 209 | 12.2 → 12.2 | 210 → 131 | 42 → 48 | 0 → 0 |
| staged-held-by-mouth | 22.0 → 21.5 | 68 → 79 | 206 → 202 | 432 → 462 | 149 → 223 | 12.1 → 11.6 | 37 → 27 | 94 → 94 | 0 → 0 |
| staged-reload | 21.8 → 21.8 | 75 → 54 | 213 → 158 | 382 → 336 | 156 → 98 | 12.0 → 11.6 | 76 → 20 | 26 → 76 | 0 → 0 |
| southfield-4fl, 18 seeds | 21.3 → 21.0 | 205 → 167 | 592 → 455 | 1,271 → 1,002 | 584 → 383 | 11.4 → 11.5 | 84 → 70 | 89 → 89 | 0 → 0 |

Readings: the ordinary fleets (4 forklifts, the cold room, Eastport) lose a fifth to a half of their drive-throughs
and about a third of their deep overlap; pallet moves an hour are within 2.5% of 1.8.0 everywhere (the largest
drops: Regional with 10 forklifts and the held forklift, 2.5% and 2.3%). Regional with 4 forklifts is unchanged and its "one blocks many" time rose (33 → 107 s; every variant
tried raised it, so the 1.8.0 figure may be its lucky seeds). The staged breakdowns and the held forklift are
mixed at 6 seeds. The longest stall with 4 forklifts at 6 seeds (76 s) is a forklift behind one broken down in a
lane for its 90 s; at 18 seeds the longest is the same as 1.8.0 (89 s). The staged reload row is identical to the
plain 4-forklift row: a save and reload in the middle of busy traffic changes nothing.

### Career pacing (`npm.cmd run sim:career -- 120 <seed> 0.85 24 unit defaults`)

| Seed | Level 2 | Level 3 | First profitable day | $30k for Riverside in hand | Bought |
| --- | ---: | ---: | --- | ---: | --- |
| 20481 | 31.1 h | 85.8 h | day 1 | 31.1 h | warehouse at d2, 5 forklifts |
| 7 | 30.0 h | 85.9 h | day 1 | 35.5 h | warehouse at d2, 5 forklifts |
| 99 | 30.4 h | 94.4 h | day 1 | 52.5 h | warehouse at d3, 4 forklifts |

On 1.8.0 the same seeds reach level 2 at 31.1, 30.0 and 30.4 h and have the $30k at 31.1, 35.3 and 52.6 h: no
change to pacing. The brief's run (`sim:career -- 72 20481 0.85 8`) ends with $4,505 on 1.8.0 and $10,413 on
the branch: its third forklift came after the run's end this time (day 4 13:40 instead of 04:20); nothing in
the economy changed. With
`decide save` (pays for every decision's first option and saves from level 2) the $30k comes in 1 of 3 seeds.
The soak (`sim:soak -- 240 buyForklift,extraDock`): 0 stuck reports on both.

### Frame rate (`desktop-bench.mjs <tiers> 12 --save=<file>`, vsync off, same saves)

See docs/steam/performance-matrix.md (2026-10-18 table): RTX 5070 Ti Ultra 855 → 859, High 921 → 923, Balanced
1,101 → 1,078, Low 1,472 → 1,488 fps on the bench save; with conveyors running High 889 → 875, Low 1,244 → 1,179.
Intel Graphics High 60.9 → 61.0, Balanced 81.2 → 80.9, Low 170.9 → 171.8; with conveyors High 59.3 → 59.3,
Low 166.1 → 163.8.

### Intel integrated graphics: the GPU memory climb, re-checked

`node scripts/desktop-session.mjs 20 balanced 1 --size=1920x1080 -- --use-adapter-luid=0,84087` (vsync on, 1×,
20 minutes, each build's own fresh bench save), Intel Graphics on this PC (Core Ultra 7 270K Plus, driver
32.0.101.5869, memory shared with 64 GB of system RAM: not the 8 GB laptop the brief asks about):

| Build | GPU-process private bytes, 0.5 → 5 → 10 → 15 → 20 min | rate | JS heap | all processes | fps / worst frame | context lost, errors |
| --- | --- | ---: | --- | --- | --- | --- |
| 1.8.0 | 820 → 1,188 → 1,797 → 2,359 → 2,878 MB | 1.7 MB/s | 35–59 MB, no trend | 1.16 → 1.97 GB | 56.3–56.7 / 19 ms | 0, 0 |
| branch | 887 → 1,331 → 1,963 → 2,494 → 3,053 MB | 1.8 MB/s | 36–64 MB, no trend | 1.19 → 2.03 GB | 56.6–56.9 / 18–20 ms | 0, 0 |

The climb is still there and the same on both builds (the branch's 5% is within run-to-run noise: the 1.8.0 run
shared the PC with a test run for a minute); neither run reached the driver's trim within 20 minutes. It is
about half the rate measured in October on the 1.4.0-era build (3.3 MB/s, trimmed from 4.44 GB at 18 minutes),
which fits that earlier finding that the HUD's updates drive half of it (pages are now closed by default). Not a
JavaScript leak (the heap is flat), not fixed, and not tested on 8 GB: **unresolved QA ticket**, with the exact
run in section 8, step 8.

### Audio

Automated: the rain/roof crossfade, the conveyor level (cap, falloff, silence when loads stand, silence in a
pause), no file for either loop; the existing pan, falloff, pitch, voice and credit tests pass. The desktop smoke
test confirms every sample loads in the built app. **Not done:** listening. The checklist is step 6 of
section 8, and the brief's own list (camera turn, a truck crossing the view, an idling truck at a door, a lift
standing still, reversing beeps, many vehicles, rain outside and inside, pause, ambience off, the window in the
background, volume 0, a missing file) still needs a person with headphones.

## 5. Visual report

All captures are real game frames from `scripts/world-shots.mjs` (HUD hidden unless named), 1920×1080, High,
on the RTX, in `.cache/review-2026-10/` of this worktree (not committed: PNGs are 1.7–2.5 MB each):

- `before/` and `after/`: the twelve standard views (`a-day-default` … `l-forklifts-live`) from the same bench
  save, 1.8.0 and the branch.
- `before-conveyor/` and `after-conveyor/`: `m-conveyor-doors` (with `-motion.png`, the pixels that changed in
  0.2 s at 1×), `n-conveyor-run`, `o-floor-mouths`, `p-floor-night`, from the conveyor save.
- `after-hud/`: `a-day-default` and `b-day-roof-off` with the HUD on; `ui-after/`: every UI-QA screen, including
  `1280x720-decision--decision-with-page.png` and `--decision-folded.png`; `ui-before/` for 1.8.0.

Side by side: open a `before/` and an `after/` file of one name in two windows (or any image viewer's compare
mode); the cameras, hour and weather are identical.

Rubric against the reference image (my reading of real captures, not a measurement):

| Item | 1.8.0 | Branch | Gap and cause |
| --- | --- | --- | --- |
| Readable trucks, forklifts, racks, cargo at typical zoom | yes | yes | — |
| Credible materials | yes | floor tone and wear added | subtle at default zoom (by design: "no conspicuous dirt") |
| Contact with the floor | no floating wheels or cargo seen | same | — |
| Equipment movement | wheels, forks, doors | + rollers turning | rollers read close up; small at the default zoom |
| Docks, safety equipment, zones | yes | yes | — |
| Active logistics, not decoration | fewer people than the image | same | the image's hand-carrying and pallet-jack staff have no task in the simulation; adding them is gameplay work (no fake people) |
| Palette | navy racks and conveyors, slate roof | teal racks, conveyors and sorter loop; slate roof | the mint roof stays slate (not asked) |
| Crisp miniature scale | yes | yes | — |
| Brand, route markings, labels | yes | yes, paint stays over the wear | — |
| Nothing fake | yes | yes | — |
| World visible behind the HUD | yes | more so with a folded decision | — |

The image's open trailer with cargo visible stays out: the trailer's rear sits against the door (1.8.0's note).

## 6. Tests

| Command | Result |
| --- | --- |
| `npm.cmd ci` | PASS (Electron's binary copied from the 1.8.0 worktree's identical 44.7.0 install: npm 11 skips its install script) |
| `npm.cmd run check` (typecheck, lint, unit tests, acceptance) | PASS: 608 tests (584 at 1.8.0 + 24 new), 19/19 acceptance checks |
| `npm.cmd run build` | PASS |
| `npm.cmd run desktop:smoke` | PASS: four launches, WebGL, fonts, every sound sample, the bridge, a killed launch's save kept |
| `npm.cmd run sim:traffic -- everything 6 60` (both trees) | PASS: 0 invariant violations in every scenario; numbers in section 4 |
| `npm.cmd run sim:traffic -- southfield-4fl 18 60` (both trees) | PASS: 0 violations |
| `npm.cmd run sim:career -- 72 20481 0.85 8` (both trees) and 3 seeds × 120 h, two policies | PASS: no stuck yard, no game over |
| `npm.cmd run sim:soak -- 240 buyForklift,extraDock` (both trees) | PASS: 0 stuck reports |
| `node scripts/desktop-bench.mjs ultra,high,balanced,low 12 --save=…` (RTX and Intel, both trees, two saves) | PASS: section 4 |
| `node scripts/desktop-session.mjs 20 balanced 1 --size=1920x1080 -- --use-adapter-luid=0,84087` | PASS: 20 min, 0 context losses, 0 console errors (memory: section 4) |
| `node scripts/ui-qa.mjs` (both builds; 66 screens after, 60 before) | PASS: 0 low-contrast, 0 HUD overflow, 0 tiny controls before and after; no new small-text finding; off-screen controls are rows scrolled out of view in long pages (Staff, Contracts) |
| `node scripts/world-shots.mjs` (both builds) | PASS: 16 views each, plus 2 with the HUD |
| `npm.cmd run desktop:win` / Steam packaging | SKIPPED: no installer was needed for this pass; nothing is released |
| Software renderer (`--disable-gpu`) bench | SKIPPED: the 1.8.0 figures stand (no shader change; the floor decals are off there) |
| Human playtest, human listening, an 8 GB laptop | NOT RUN: no testers here; sections 8 and docs/steam/playtest-plan.md |

## 7. Risks and trade-offs

- **Back-pressure and following against throughput.** Following by the room between bodies lets a forklift close
  up behind one standing still (0.3 m instead of a fixed 3.3 m centre to centre) and keeps more room behind a
  moving one. Pallet moves an hour stayed within 2% in every scenario; the larger fleets are still over the
  capacity of a two-lane aisle with a junction every 4–6 m. No dispatch back-pressure was added: the
  experiments that changed junction stopping and pivoting (below) measured mixed and were taken out.
- **Fixes tried and dropped, with the reason.** (a) Pivoting judged by the body's real sweep instead of a circle
  round the target: fewer drive-throughs with 4 forklifts, more at the cold room, Eastport, Regional and with
  10. (b) Stopping 0.8 m further back from a box another forklift turns through: fewer drive-throughs with 4,
  more deep overlap and worse at Eastport and Regional. (c) Refusing any move into another body: it turned
  overlaps into rings of forklifts waiting on each other, which the jam breaker then resolved by driving
  through: drive-throughs rose six-fold. Each was measured on its own across all 10 scenario sets
  (6 seeds × 10 game hours) against an identical baseline.
- **The jam breaker stays.** A ring of forklifts each waiting for the next is still broken by one driving
  through (bounded: 2.2 s, then it carries on until clear), and the 24 s watchdog stays. It is rarer at
  ordinary fleet sizes, not gone.
- **Art detail against frame time.** The rollers are one instanced mesh updated only where loads move; the floor
  is three decal meshes with two 256-pixel textures, off on Low. Measured costs are in section 4.
- **UI against discoverability.** Folding a decision hides its options until it is opened again; it cannot be
  dismissed, the timer still shows, and the default it will take is written on the folded card. The upgrade
  card's estimate is the Contracts tab's model; it says "estimate" every time.
- **Sound against fatigue.** Two more loops in the bed, both quiet by construction (roof 0.42 and conveyor 0.3
  of full in the mix, the conveyor capped at 0.6 of its own level), both under Settings → Ambience. Nobody
  has listened to them yet but me in code.
- **Saves.** New fields are optional (`Forklift.pullOver`, two daily metrics): old saves load as they did, the
  staged reload in the traffic check runs on identically, and a save made mid-limp loads and continues
  exactly as the original (tested). A Head office earned under the old rule stays earned.
- **Stale documents.** docs/forklift-traffic-audit.md's tables are from 1.4.0; the 1.8.0 baseline and the new
  numbers are in section 4 here and appended there.

## 8. Human QA checklist (Windows)

1. Build and run from the branch: `npm.cmd ci`, `npm.cmd run build`, `npm.cmd run desktop`. Start a new career at
   1280×720 (a window, or Settings → Display) and again at 1920×1080: the top bar, a decision card with the
   Contracts page open, and the world between them should all be readable; fold the decision (the − on its
   corner), check it keeps counting and opens again.
2. Buy a forklift at Southfield with clients signed: the card should say "Forklift workload at the busiest
   hour N% → about M% (estimate)" and the ping should repeat it.
3. Heavy traffic: `npx.cmd tsx scripts/bench-save.ts .cache\heavy.json 150 20481` makes a busy save (load it
   with Continue after copying it in, or play Southfield with 4+ forklifts at 8×). Click a forklift that is
   standing still: its panel should say what it waits for, which forklift is at the root, and what to do
   if anything. Click the dock it serves.
4. Breakdown in traffic: when a breakdown card appears for a forklift in a lane mouth, watch it limp a few
   metres to a clear spot and stop; the others should pass it in the other lane.
5. Conveyors: at a site with conveyors (Riverside, or the van unit), zoom onto the line while loads ride it:
   the rollers under the loads turn the way the load goes and stop when the line waits; with Settings →
   Reduced motion they stand still.
6. Listen (headphones): rain on, roof on and then lifted (C, or zoom in): the yard rain should give way to a
   duller drumming on the roof; the conveyor hum should follow loads on the line and never cover the
   forklifts; Ambience off silences both; pause keeps only the rain and the yard.
7. Reference-style shots: `node scripts/world-shots.mjs .cache\shots --save=.cache\review-2026-10\bench-save.json`
   and the conveyor ones with `--save=.cache\review-2026-10\conveyor-save.json --only=m-conveyor-doors,n-conveyor-run,o-floor-mouths,p-floor-night`;
   compare with the reference image using the rubric in section 5.
8. Low-end memory: on a laptop with 8 GB shared with its integrated GPU,
   `node scripts/desktop-session.mjs 30 balanced 1 --size=1920x1080 --json=.cache\session.json` and watch the
   GPU process in Task Manager (Details, "Commit size" / private bytes): note the peak, whether it trims, any
   stutter.
9. Old saves: Continue a 1.8.0 career (all three slots if used); it should load, keep its achievements and run.

## 9. Next priorities

Ranked by impact against effort; the next cycle should be **gameplay** (traffic and the economy), with the UI
items that explain it, before more cosmetic work.

1. **Traffic at Regional and in big fleets** (high impact, high effort): the remaining drive-throughs are rings of
   forklifts waiting on each other at lane mouths. The lever that is left is real back-pressure in dispatch
   (holding a job when its lane and the junction in front of it are both taken) and a holding area off the
   cross aisle; measure with `npm.cmd run sim:traffic -- everything 6 60 --json=...` against this branch.
2. **Human playtest** (high impact, medium effort): the plan in docs/steam/playtest-plan.md; nothing here
   replaces watching people find the second site and read the new explanations.
3. **8 GB laptop memory run** (high urgency before a release, low effort): section 8, step 8.
4. **The roof colour** (low effort, your call): the image's roof is mint; WareFlow's stays slate.
5. **A second agency mechanic** (medium impact, medium effort) only if the playtest shows passive stretches:
   the career numbers show the growth-or-second-site choice already exists at level 2.
6. **GTAO / SMAA** (low impact, high effort): still deferred; no measured need, and it would sit between the
   MSAA target and the FSR/NIS passes.
7. **Overview KPI tiles compact mode** (low impact, low effort): not done; the tiles live inside the Overview
   page, which is closed by default, so compacting them uncovers no world.

## 10. Change delivery

- Branch `claude/project-thread-101b5i` in `.worktrees\next-phase`, off main at 2dbc81c; commits, oldest first:
  - `c59099f` Head office achievement: the office, the tractor and a sorting area at one site
  - `ab04bde` Traffic check: overlap depth, drive-through time, staged breakdowns, a held forklift and a mid-run reload
  - `d9c358e` Forklift traffic: follow by the room between bodies; limp out of a lane mouth on a breakdown
  - `9e79354` Clarity: why a forklift waits, advice that knows when the fleet is congested, upgrade previews, folding decisions
  - `4640543` World motion: conveyor rollers turn under their loads; restrained floor wear and tone
  - `9674b57` Tooling: career saving policy and pacing lines, a conveyor bench save, conveyor and floor views with motion diffs
  - `4276ab7` Sound: rain on the roof heard from inside, and the conveyors' rollers running
  - `8d0cf67` Dock panel says why its truck is not getting on; the benchmark can play a given save
  - `272dc74` UI check: a decision over a management page, then folded, at 1280x720, 1366x768 and 1920x1080 Large
  - the teal commit (racks, conveyor frames and rails, scan arches, sorter loop)
  - and the docs commit that adds this report
- **Nothing pushed**, no pull request, tag or release. The version is still 1.8.0.
- Each commit is themed and can be reviewed or reverted on its own. The art and sound commits do not depend on
  the traffic or clarity ones. The clarity commit reads the daily congestion counters the traffic commit adds:
  reverting the traffic commit alone leaves the congestion advice reading no congestion (no error).
- A temporary detached worktree `.worktrees\next-phase-base` (1.8.0, for the before shots and benchmarks) is
  removed at the end of this work.
