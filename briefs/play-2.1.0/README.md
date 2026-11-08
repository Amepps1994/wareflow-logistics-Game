# WareFlow 2.1.0 play-through (7 November 2026)

Andrew asked for 2.1.0 to be installed from the release, played, its fixes and improvements carried out, and its
graphics made as good as they can be. This folder holds what the play-through found and the pictures behind it.

## How it was played

- **Install.** `WareFlow-Setup-2.1.0.exe` from wareflow-releases (SHA-256 `739ef0b6…`, SHA-512 equal to the release's
  `latest.yml`), run silently. It replaced the installed 1.16.2 at `D:\Games\WareFlow`. Before that, the whole
  `%APPDATA%\WareFlow` folder was copied and the three 1.16.2 careers exported (exact saved text) to
  `Documents\WareFlow 1.16.2 backup`, so they can be imported into 2.x from the title screen.
- **Driving the game.** Control of the game window was declined, so the game was played through its own test hooks:
  - HudShot batch runs in the Unity editor: a new guided career followed step by step (including the right-click orders on
    a dock, a truck and a member of staff, through the new `menu:` and `menurun:` steps), every tab, the heat map, the
    account menu, help, search, the day report at midnight, night, rain, snow and fog;
  - the headless career player (`wareflow-sim career`): a classic and a small-unit career over 3 and 10 game days, whose
    saves were then imported into the game for late-game pictures (level 4, two sites, peak season);
  - the player's frame-rate bench on the installed 2.1.0, on the RTX 5070 Ti and the Intel GPU.

## Frame rate of the installed 2.1.0 (hub at 15:00, 1920×1080 window)

| Preset | RTX fps | RTX GPU ms | Intel fps | Intel GPU ms | Intel p99 ms |
| --- | --- | --- | --- | --- | --- |
| Ultra | 1111 | 0.67 | 83.1 | 12.01 | 13.95 |
| High | 1141 | 0.61 | 87.4 | 11.41 | 13.73 |
| Balanced | 1202 | 0.55 | 99.8 | 9.99 | 11.97 |
| Low | 1434 | 0.32 | 178.7 | 5.54 | 7.80 |

## What the play-through found

### Bugs and rough edges

1. **The guided shift can cost the first day.** The yard autopilot is held until the shift reaches its loading step. A
   player who leaves the shift waiting (does not give TRK-2481 its door, or does not open the Stock tab when asked) gets
   no client trucks all day (the shift books none until it ends), while its own two trucks wait and bill detention:
   day 1 closed at −$10,567 (penalties $7,280, all detention on TRK-2481 at the gate and TRK-2489 in staging) in one run
   and −$6,703 (penalties $3,660, all TRK-2489's detention, with 4 shipped and none late) in another.
   The day report then advised "let Operations software run a quicker yard autopilot", which cannot help while the
   shift holds it. (`before/run1-report-next.jpg`, `before/run2-report-next.jpg`)
2. **The day report does not say what penalties were for.** "Penalties $7,280" sits beside "Late 0 · On time 100%";
   the money was detention on the shift's waiting trucks, which the report never names.
3. **The right-click orders menu goes stale.** It stays open when the selection changes or a tab opens by any route
   other than a pointer press, still headed "Orders for" the previous selection, and its rows would order that unit.
   (`before/run1-forklift-first.jpg`)
4. **A refused order's reason is cut off.** A greyed row in the orders menu shows "Dock 1 loads orders: deliveries
   come in at the inbound …" on one line. (`before/run1-menu-dock-first.jpg`)
5. **Overview lists overlap and clip.** In Docks, "Inbound door 1 (inbound)" runs into the truck column; in Trucks,
   TRK-2481's "waiting 15 h 5…" is cut at the panel edge. (`before/gfx0-zoom-45.jpg`, `before/run1-report-next.jpg`)
6. **Naming.** The title screen promises "a small van unit", the shift says "a small parcel hub", the top bar says
   "Small unit" and the level is "Southfield Depot".
7. **Graphics settings that do nothing.** The camera runs without post-processing, so "AMD FSR" below 100 % is a plain
   stretch and Sharpness does nothing; the Balanced/Low anisotropy values are overridden; the Settings hint describes
   presets that do not exist. SSAO runs at full resolution on Low too.

### Right-click orders (never checked before)

Checked through the new `menu:`/`menurun:` steps with the menu built exactly as a right-click builds it:
- a dock with a truck selected: "Assign Dock 1" (greyed, with its reason), the dock's own "Assign TRK-2489 · outbound ·
  queued", Show details, Focus camera;
- Inbound door 1 with TRK-2481 selected: "Assign Inbound door 1" ran and the truck went to the door ("TRK-2481 →
  Inbound door 1"); the guided shift moved on to its next step;
- a truck with a forklift selected: "No orders for FL-01 here", then the truck's own Assign Inbound door 1, Hold in
  yard, Prioritize, Move to staging, Turn away (in red), Show details, Focus camera;
- a member of staff: Show details and Focus camera only (as in 1.x: staff are managed from the Staff tab).

### Graphics

- Midday is flat: the noon sun comes from behind the default camera, so walls facing the player are all lit alike and
  every shadow falls away out of sight; the ambient light is strong next to the sun; the golden hour barely shows.
- Shadows do not fit the camera: two of four cascades cover empty air at the opening view, and zoomed out the shadows
  stop short of the top of the screen.
- Reflections come from Unity's default blue day sky at every hour, rain included.
- Night is the strongest look (lamp pools, lit doors) but lamps, windows and signs do not glow.
- The roof, most of the screen at the opening view, is one flat slate tone; trees are perfect balls; the ground
  beyond the yard is one colour; the forklift's carriage rides above its uprights at the top rack level.

## What this pass changed

Branch `claude/project-thread-nwjxgo`, off main `9499b4b`. Six packages, each built on its own branch from the
groundwork commit `4b71661`, each reviewed by an independent reviewer and fixed. Five of them (render tiers, lighting,
the two art packages, the HUD) were then merged, reviewed again as a whole, tuned from side-by-side pictures against
2.1.0, built and benched. The guided-shift package had two more review rounds on its own and was merged after the bench
(`51040d5`); a final review of the whole branch followed, and its points were fixed and reviewed twice more (tip
`c4a8078`). The simulation changed in one reviewed step
(the guided shift, under D-PARITY b); everything else is the game's own code, shaders and settings.

### Fixed

1. **The guided shift no longer costs the first day** (finding 1). Once a step has waited 30 game minutes for the
   player, the shift hands the yard over: the autopilot comes on, the clients' trucks start, and a notice says so.
   The shift keeps its own two trucks (TRK-2481 and TRK-2489) for the player; after 60 minutes the autopilot docks them
   too. While it keeps one waiting, that order's clock waits with it (also in a queue for a busy door), so neither of
   the shift's orders goes late because of the hold, and the two trucks bill no detention after the hand-over. A
   handed-over shift ends by itself without its reward (on a yard step once both trucks have gone, at the latest at the
   end of the day); a player who comes back and follows the cards still finishes and is paid. The delays advice no
   longer points at Operations software for a wait the shift caused: while the shift holds the yard it says why and when
   the autopilot takes over, after the hand-over it names the trucks the shift still keeps, and for the rest of day 1,
   in the delays panel and in the day report's "Fix first", it says the wait was mostly the shift's own trucks, which no
   upgrade shortens. That holds for a player who reads each card slowly and never triggers a hand-over too (25 minutes a
   card: 98 of the day's 127 dock-assignment minutes were the shift's), and it gives way to the usual advice once the
   clients' trucks have waited more. A player who answers every card promptly plays exactly the game 2.1.0 plays (state
   compared every 30 ticks for 12 game hours, hub and classic, up to seven seeds).
   - The play-through's steps on a new guided career (each picture run starts its own random game, so not the same
     game), dock step left waiting: day 1 **−$10,567 → +$3,367**, penalties $7,280 → $97,
     3 → 37 shipped (`after/11-day1-report-dock-step-left.jpg`).
   - Stock step left waiting: **−$6,703 → +$2,653**, 4 → 34 shipped (`after/12-day1-report-stock-step-left.jpg`).
   - Only the C# recordings of the untouched guided career moved: they part from 2.1.0's at the hand-over, and each
     later move was proved to start at the change that caused it. Every TypeScript fixture still matches up to the
     hand-over.
2. **The day report says what penalties were for** (finding 2): a line under the numbers, such as "Penalties: late
   delivery $1,670 · damage claims $220 · detention $40", summed over the sites. Penalties the ledger no longer holds
   are counted as "earlier in the day, not itemised" (this shows on a career loaded part-way through a day, as in
   `after/18-day11-report.jpg`).
3. **The orders menu closes** when the selection or the page changes by any route (keys, links, notices, the guided
   shift) (`after/14-orders-menu-closed.jpg`).
4. **A refused order's reason wraps** instead of being cut off (`after/13-orders-menu-reason.jpg`).
5. **Overview lists line up**: one name column for every row (longer names end in an ellipsis with the full name on
   hover), the end column sized to its text, and "Inbound door 1" without a repeated "(inbound)".
6. **Naming**: the title screen now starts the player at "a small parcel hub at Southfield, a unit for vans", which is
   what a new career is (`after/15-title.jpg`).
7. **Graphics settings that did nothing now work**: post-processing is on, so AMD FSR really upscales below 100 % and
   Sharpness works; anti-aliasing per preset (Ultra MSAA 4×, High 2×, Balanced SMAA, Low FXAA); anisotropic filtering
   no longer forced; SSAO per preset (full resolution on Ultra, half on High and Balanced, off on Low); the Settings
   hint describes the presets as they are.
8. Smaller ones found by the reviews: the office kept dry in the rain, no allocations in Settings, the sky cubemap no
   longer leaked on a rebuild, the hub's Grow card counts the three extra sorters' wages, the empty part of the left
   column lets clicks through to the world. During the guided shift the Settings autopilot line says what the autopilot
   does at that point (held for the player, handed over, which of the shift's trucks it still leaves to the player,
   switched off), with its minutes taken from the simulation. After a hand-over, a card the autopilot moved on no longer
   swings the camera to a door or lifts the roof; a step the player's own click brings still does.
9. **Reset view** (R, or the house button) turns back to the angle a career opens on (15°), which the new sun path is
   set for, instead of 2.1.0's −45°, a different view from the one the game starts on.

### Improved (gameplay and HUD)

- **Upgrade cards state their running cost** (UPG-1): another forklift ($14/h plus an operator per shift), growing the
  building (upkeep and the extra sorters' wages), and the upgrades that bring staff (the sorting area, the training
  centre, the site office); a plain one-off purchase gets no running-cost line
  (`after/16-upgrade-running-cost.jpg`). No payback estimate: the forecast gives load, not revenue.
- **The HUD's left column scrolls** (LEFT-COLUMN) and never runs off the screen at 125 % or 150 %.
- **Dock status lamps and bollard signals have shapes** as well as colours (A11Y-WORLD): sphere free, triangle
  reserved, cross occupied or offline.

### Graphics

- **Light.** A new sun path gives three-quarter light from behind the camera in the morning and afternoon instead of
  flat noon light from straight behind it; full-strength day shadows; a directional ambient (a cool sky above, the
  ground's bounce below, a warm lobe from the sun's side) in place of one even grey; a longer, warmer golden hour; a
  time-of-day colour grade (neutral noon, warm evening, cool blue hour; flatter in cloud and fog).
- **Shadows fit the camera.** The shadow distance and cascade split follow the camera's distance, pitch and field of
  view, so the shadows reach the top of the screen from the opening view out to the whole-site view without wasting
  cascades on empty air (zoomed fully out they still stop short of the top: each preset has a farthest reach, 300 m on
  High and Balanced, 340 m on Ultra); cascades per
  preset (Ultra 3, High 2, Balanced 1, Low none).
- **Reflections follow the hour**: a small sky cubemap (horizon, zenith, ground bounce, sun or moon) rebuilt as the day
  turns, instead of Unity's default blue sky at every hour and in rain.
- **Night glows**: lamps, lit windows, signs and screens glow after the tone map (the dock status lamps keep their flat
  colours, so green stays green), with a soft bloom that
  only runs at night (it is skipped entirely by day). Vehicle lamps are lit while they move and dark when parked.
- **Weather on surfaces**: wet ground darkens and turns glossy, puddles take the sky's colour, rain rings ripple on
  up-facing wet surfaces on Ultra and High (and move with the vehicles they fall on), snow settles on what faces the
  sky but keeps lane paint and roof units readable, ground haze in fog and a dawn mist. Indoors stays dry.
- **Vehicles**: glass, mirrors and chrome glossy and tyres matte; three levels of grime per truck with mud over the
  rear wheels; chamfered small parts on High and Ultra; a two-stage forklift mast, so the carriage no longer floats
  above the uprights at the top rack; people with brighter hard hats, reflective braces and gloves; cargo with small
  tone steps between cartons.
- **Site**: a weathered roof (sheet tones, darker eaves, streaks, halos round the plant, yellow walkways to each unit,
  gutters); wall sheets with their own tones and faint grime; inner kick walls and lamps in the classic building;
  high-bay lamps over the indoor pools; varied trees (columnar trees and birches) and lumpy hedges; a ground that varies
  in tone with mown verges; kerbs, drains, manholes and a give-way marking; town blocks with parapets and single lit
  windows; contact shadows that ground props on Low.

### Frame rate after (the same bench, hub at 15:00 and 22:00, 1920×1080 window)

Built from the branch's tip `c4a8078` (`BuildTools.Windows`, 103 MB, 0 errors, 0 warnings) and benched like 2.1.0
above, on 8 November with the PC otherwise idle. Nobody was at the PC, so the numbers are provisional (windowed). An
earlier build at `253c36d` was within 1 % on the Intel GPU and up to 5 % slower on the RTX (noise at over 1,000 fps).

| GPU and hour | Ultra | High | Balanced | Low |
| --- | --- | --- | --- | --- |
| Intel, 15:00 | 83.1 → 78.6 | 87.4 → 106.5 | 99.8 → 128.9 | 178.7 → 199.7 |
| Intel, 22:00 | 81.3 → 70.8 | 86.3 → 98.3 | 93.6 → 123.6 | 175.0 → 195.4 |
| RTX 5070 Ti, 15:00 | 1111 → 1154 | 1141 → 1304 | 1202 → 1286 | 1434 → 1473 |
| RTX 5070 Ti, 22:00 | 1055 → 1048 | 1107 → 1182 | 1151 → 1146 | 1277 → 1350 |

Every run measured all four presets with no errors. High (the default), Balanced and Low are faster on the Intel GPU by
day and at night: half-resolution or no SSAO, fewer cascades fitted to the view, cheaper soft-shadow filters, and no
depth or opaque texture copies. The one real loss is Intel Ultra (−5 % by day, −13 % at night): it keeps 2.1.0's
full-resolution SSAO and adds the post-processing pass, the new shader work and, at night, the high-quality bloom. On
the RTX every preset is as fast as 2.1.0 or faster (Ultra and Balanced at night within 1 %), at over 1,000 fps.

### Tests and gates

On the branch's tip (`c4a8078`), and before that on the merge (`51040d5`, 905 passed) and after each review round:

- **Simulation suite** (`unity/Sim/test.ps1`): **925 passed, 0 failed**, 23 skipped (the fixture recorders), of 948, in
  27 minutes. 2.1.0 had 864 tests; the new ones cover the guided shift's hand-over, its orders and its end, the day-1
  advice for every kind of guided player, the Settings autopilot line, when the shift's card may move the camera, the
  penalty line and the running costs.
- **`wareflow-sim acceptance`**: 19/19.
- **`wareflow-sim peaks`** against `tests/fixtures/peaks/baseline-hub.json`: gates pass, and all 426 values (gates,
  5 summaries, 36 runs) equal the baseline, so the guided-shift change moves nothing outside the guided shift.
- **Game code** compiles against Unity 6000.6.8f1 with 0 warnings and 0 errors; the Windows player builds (103 MB) and
  ran the bench above with no errors logged.
- **Guided shift sweeps** (scratch probes, not in the suite): 41 seeds × hub and classic × 26 ways of leaving or
  following the shift, 8 game hours each: none of the shift's own orders late because of the hold, no detention after a
  hand-over, and no HUD view threw. Every shift was finished, ended by itself, or (left for good on a reading card)
  was still waiting for its reader at the end of the 8 hours, as designed (it ends at midnight).
- **Day-1 advice probes** (the last review, scratch): 344 guided games (prompt, 5 to 29 minutes a card, idle, left on
  each step, skipped at seven times, the autopilot switched on or off, saves with and without the new field), hub and
  classic, four seeds, to 14:00 on day 2: the advice every half hour and in day 1's report matched an independent count
  of each order's wait for a door. 136 games compared every 30 ticks for 12 game hours were identical to the commit
  before (and the prompt ones to 2.1.0) apart from the shift's own bookkeeping.

## Pictures

`before/` holds the play-through's pictures from 2.1.0 (JPEG, 1600 px wide). `after/` holds labelled pairs, 2.1.0 on
the left and this pass on the right, taken with the same steps:

| Picture | What it shows |
| --- | --- |
| `01-opening-1500`, `02-opening-1700` | The opening view at 15:00 and 17:00: three-quarter light, shadows to the top of the screen, the weathered roof |
| `03-site-1830` | The whole site at the golden hour |
| `04-docks-close` | The docks close up: the drains on the apron (new) and the status lamps |
| `05-rain`, `06-snow`, `07-fog` | Weather on surfaces |
| `08-night-hall`, `09-night-dock`, `10-night-rain` | Night: lamp pools indoors, glowing lamps and signs, rain at night |
| `11-day1-report-dock-step-left` | Day 1 with the dock step left waiting: the play-through (left) and a new guided career on this pass (right), −$10,567 → +$3,367 |
| `12-day1-report-stock-step-left` | The same with the stock step left waiting (again a new career on the right): −$6,703 → +$2,653 |
| `13-orders-menu-reason` | A refused order's reason, whole |
| `14-orders-menu-closed` | The orders menu gone once a forklift is picked |
| `15-title` | The title screen's new wording |
| `16-upgrade-running-cost` (this pass only) | The Grow card's running cost, sorters' wages included |
| `17-handover-overview` (this pass only) | 08:41 on day 1 after a hand-over: TRK-2481 moved to staging, its order still 45 min from due |
| `18-day11-report` | A two-site career on day 11 with the penalty line |

## Left open

- **Intel Ultra is slower than in 2.1.0** (above): it keeps full-resolution SSAO while paying for the new post pass and
  shader work. High is the default; Ultra could take High's half-resolution SSAO (or quarter-resolution bloom at night)
  on an integrated GPU if Intel Ultra matters.
- **Two small guided-shift edges**: a player who switches the autopilot on during the shift is still told the shift
  holds it once the shift reaches its loading step (where it no longer does); and if the player moves TRK-2481 to
  staging themselves and, after a hand-over, the autopilot later docks it, the camera still goes to its door.
- **A player who comes back to a handed-over shift** may wait 33–58 game minutes for TRK-2489's door behind a client's
  truck (the order stays on time). Keeping the staging door free for it would move the autopilot's choices in every
  handed-over game; that is a design choice.
- **A shift left on the crew card or a later card** keeps the guided shift (no offers, events or goals) until midnight,
  so a reader is never cut off mid-card.
- **Not tried by a person**: the bench with someone at the PC and full screen, the game played by hand (control of the
  window was declined), and the editor's two-play-sessions case.
