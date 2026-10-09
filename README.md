# WareFlow: Logistics Command

An isometric warehouse logistics management game for the browser. You start at
**Southfield Distribution Center**, seen from above: trucks arrive at the gate,
reverse onto loading docks and leave; forklifts carry every pallet between the
trucks, the racks and the dock staging lanes; staff walk the floor and work in
shifts; stock, shipments, money and performance all follow from what physically
happens in the world. Click anything like an RTS unit, give orders with a
right-click, buy upgrades, roster your crews, and open more sites as the network
grows.

![WareFlow in play](docs/screenshot-overview.png)

## Run it

Requirements: Node.js 22 or newer (see `.nvmrc`).

```bash
npm ci             # installs the exact versions pinned in package-lock.json
npm run dev        # opens http://localhost:5173
```

Other scripts:

| Script | What it does |
| --- | --- |
| `npm run build` | Type-check, then build a production bundle into `dist/` |
| `npm run preview` | Serve the production build locally |
| `npm run typecheck` | Strict TypeScript check only |
| `npm test` | Unit tests for every simulation system (Node's test runner via `tsx`); `npm test -- staff` runs one file |
| `npm run sim:test` | Headless run of the acceptance scenario (A–O checks, see below) |
| `npm run check` | Type-check, unit tests and the acceptance scenario together |
| `npm run sim:soak -- 120 buyForklift,extraDock` | Long headless run (sim minutes, then optional upgrades, seed, storage strategy and network level) that reports throughput, money and anything stuck |
| `npm run audio` | Rebuild the sound samples in `public/audio` from the original recordings (git, Python 3 with NumPy and SciPy, ffmpeg; see Sound) |

### Continuous integration

`.github/workflows/ci.yml` runs on every push and pull request: it installs
the locked dependencies with `npm ci` (cached between runs), then runs the
type-check, the unit tests, the acceptance scenario and a production build, and
uploads `dist/` as a build artifact. `package-lock.json` pins every package,
including the platform builds of esbuild and Rollup for Linux, macOS and
Windows, so a fresh clone installs the same versions everywhere.

To pick up newer versions, run the **Refresh lockfile** workflow from the
Actions tab: it runs `npm update` within the ranges in `package.json`, proves
the result installs cleanly with `npm ci` and passes every check and the build,
and opens a pull request with the new lockfile. Locally, `npm update` followed
by `npm run check` does the same.

## How to play

Start a **New game** for a five-step guided first shift, or **Quick start** to
skip it (the yard autopilot is then on). Progress autosaves every 30 seconds to
`localStorage`; **Continue** resumes it and **Reset save** clears it.

The job: keep goods moving and shipments on time.

- **Inbound trucks** bring pallets. Give them a dock; forklifts unload each
  pallet and carry it into the racks. Stock on hand only rises when a pallet
  lands in storage.
- **Outbound orders** are picked from the racks to a dock's staging lane. Dock
  the truck there and forklifts load it. When it leaves, the order is in
  transit and pays on delivery.
- **Money**: revenue on delivery (bonuses for express and rush work, pro-rated
  for part-loads), wages for everyone on site, equipment and building costs,
  detention fees for trucks kept waiting, penalties for late orders and claims
  for damaged goods. Fall below the credit line and the run ends.
- **Bottlenecks** are real: when every dock is busy trucks queue in staging and
  then on the public road; when forklifts are busy jobs wait; when the racks are
  full unloading stops; when stock runs out orders ship short; batteries run
  down and forklifts must charge; a forklift with nobody aboard stays parked.
  The **Needs attention** list explains what is slowing you down and links to a
  fix.
- **Upgrades** (right panel) change the simulation: extra docks and rack faces
  are built into the warehouse, more forklifts join the fleet, sorting speeds
  every pallet move, the yard upgrade speeds trucks, chargers charge faster, the
  operations software makes the autopilot smarter, the cold room stores frozen
  goods, and the yard tractor helps trucks onto the docks.
- **Events** (rush orders, breakdowns, dock faults, traffic, stock mismatches,
  early arrivals, surges, damaged pallets) ask for a decision; if you ignore
  one, its default happens when the timer runs out.
- **Progression**: completed shipments earn XP. Each network level brings
  busier contracts, new products, bigger trucks and tighter deadlines, and
  unlocks the next site.

### Sites

Open the site menu (the site name in the top bar, left of the clock) to see the
network:
**Southfield DC** (WH-01), **Riverside Hub** (WH-02, level 2, $30,000),
**Eastport Cold Chain** (WH-03, level 3, $45,000) and **Regional DC** (WH-04,
level 4, $70,000). Each site opens with its own facilities, fleet, crew,
starting stock and customer mix: Riverside handles electronics and machine
parts with four docks, Eastport runs a cold room for frozen goods around the
clock, Regional is the largest building and takes hazardous goods. Every open
site keeps running while you look at another one; they share the company's
cash, reputation and network level, so a busy site pays for a quiet one. A
critical problem at a site you are not watching pops up as an alert naming the
site, and the site menu shows how each one is doing. Click a site to switch to
it.

### Staff and shifts

The **Staff** tab rosters three shifts (day 06–14, evening 14–22 at +10% pay,
night 22–06 at +30%) and three roles, each with a coloured vest in the world:

- **Forklift operators** (orange) walk in through the personnel door, climb onto
  a forklift and drive it. A forklift without an operator stays parked. By
  default every forklift is crewed on every shift; switch that off to set the
  operator count per shift by hand (fewer people at night saves wages but
  leaves forklifts idle).
- **Dock checkers** (lime) stand at the doors where trucks are docked. Without
  one, the forklift operator checks and signs for every pallet at the door,
  which costs about 50 seconds per pallet.
- **Gate clerks** (blue) check trucks in and out. With none on duty the gate is
  a slow self-service kiosk; two run a fast lane.

At each shift change the next crew walks in and takes over: drivers finish the
job in hand, park, and hand the forklift over before walking home. Walkers stop
for forklifts crossing their path. Click anyone to see who they are and what
they are doing.

By default every forklift is crewed and every door has a dock checker on every
shift, with one gate clerk. The roster shows what each shift costs per hour;
wages are paid for everyone on site and appear as their own line under
Performance. The **Needs attention** list flags a forklift with no operator, a
dock without a checker and a gate on self-service, with a link to the Staff
tab.

### Yard tractor

The **Yard tractor** upgrade (level 2) adds YT-1, a terminal tractor parked in
a painted bay east of the docks. When a truck heads for a dock, the tractor
drives to the gap beside that door and waits there; while it stands there the
truck reverses onto the dock 60% faster. It gives way to trucks, backs out of
the way if it is blocking one, waits by the docks between jobs and returns to
its bay when the yard is quiet. Select it to see how many trucks it has guided
in today and the docking time saved; with YT-1 selected, right-click a dock to
send it there.

### Storage strategy (slotting)

The **Storage** section of the Overview tab sets where put-aways go:

- **Nearest**: the nearest free rack slot (the default behaviour of a simple
  warehouse).
- **By demand**: every outbound pick counts towards its product's demand, a
  running average over the last few game hours. Products are ranked into
  classes A (fast movers that make up half of all picks), B and C. Fast movers
  are stored in the slots nearest the docks and lowest in the racks, slow
  movers deeper in. When the floor is quiet, idle forklifts re-slot one
  misplaced pallet at a time (a fast mover stuck at the back is brought
  forward; a slow mover hogging prime space is moved back).
- **Grouped**: next to pallets of the same product.

A map of the racks shows every slot coloured by the class of what is in it,
with the travel per pallet move today underneath.

## Controls

| Mouse | |
| --- | --- |
| Left click | Select a truck, forklift, member of staff, the yard tractor, pallet, dock, rack slot, staging bay, charger, the gate or the warehouse |
| Right click | Orders for the selected unit at the target (or the target's own actions) |
| Drag | Pan |
| Middle drag | Rotate (snaps to 90°) |
| Wheel | Zoom towards the pointer |
| Double click | Focus the camera on an object |

| Touch | |
| --- | --- |
| Tap | Select |
| One-finger drag | Pan |
| Pinch | Zoom around the fingers |
| Two-finger twist | Rotate (snaps to 90° when you let go) |
| Two-finger drag | Pan |
| Long press (½ s) | Orders menu at that point (like a right-click) |

Right-click orders: with a **truck** selected, right-click a dock to assign it,
a staging bay to park, the gate to depart. With a **forklift** selected,
right-click a pallet to pick it up, an empty rack slot to store it, a dock to
deliver it, a charger to charge, or the floor to drive there. With the yard
tractor **YT-1** selected, right-click a dock to send it there.

| Keyboard | |
| --- | --- |
| `Space` | Pause / resume |
| `1` `2` `3` | Speed 1× / 2× / 4× |
| `F` | Focus selected (press twice to follow) |
| `Esc` | Close menu, stop following, deselect |
| `Tab` / `Shift+Tab` | Cycle through trucks and forklifts |
| `W A S D` / arrows | Pan |
| `Q` `E` | Rotate 90° |
| `+` `-` | Zoom |
| `R` | Reset camera |
| `O` | Whole-site view |
| `C` | Roof: auto / open / closed |
| `L` | Labels: smart / all / off |
| `/` | Search |
| `H` | Controls help |
| `` ` `` | Debug tools (dev builds, or Settings → Developer tools) |

## Sound

Every sound comes from published, freely licensed sound files. The click and
the warning tone are Kenney's Interface Sounds; everything else is a recording.
One-shots: a struck bell for good news and successes (re-pitched into a
two-note chime and a three-note rise), a cash register, a pallet set down in
Adafruit's warehouse and a truck's reversing alarm. Three loops follow the view: a diesel truck idling
(BigSoundBank's "Truck engine" by Joseph Sardin), an electric whirr for the
forklifts (factory fans recorded by IanStarGem, raised in pitch), and the yard
in the background (an outdoor recording by Apostolinkyyti over an air
conditioner's rumble by LudwigMueller). Settings → Sound lists who recorded
what, and `public/audio/CREDITS.md` gives each file's sources, edits and
licence: all are CC0 except the reversing beeper and the yard ambience, which
are CC BY-SA 4.0 because their source files come from the CC-Sounds pack.

`scripts/build-audio.py` (`npm run audio`) makes the samples: it fetches the
original files from their public Git repositories at pinned commits (only the
files it uses, cached in `.cache/audio-sources`), trims and filters them, cuts
the loops where each recording best matches itself and cross-fades the seam,
resamples them by a fraction of a percent to their exact lengths
(`LOOP_SECONDS` in `src/game/audio/samples.ts`), levels everything to fixed
loudness targets and encodes 96 kbit/s mono MP3s. It also writes the credits
(`CREDITS.md` and `src/game/audio/credits.ts`). If a file can't be loaded, a
WebAudio synth stands in for one-shots, so the game never depends on them.
Settings has Sound, Volume and Ambience (the background loops) switches.

## Acceptance scenario

A new game starts in exactly the scenario from the brief: $25,000 cash; Dock 1
occupied by TRK-2206 (FL-02 loading its last pallet), Docks 2 and 3 free, FL-01
idle, and TRK-2481 arriving with 8 pallets. Select TRK-2481, press
**Assign Dock 2** (or right-click Dock 2), and watch it drive and reverse onto
the dock, FL-01 unload and store each pallet (stock rises per pallet), progress
reach 100%, the shipment turn *Delivered*, revenue land, the truck leave and
Dock 2 free up. `npm run sim:test` runs the same sequence headlessly and checks
every step.

## Architecture

```
src/
  types/game.ts            Strongly typed, JSON-serialisable GameState and entities
  data/                    Products, carriers, people, destinations
  game/
    config/                Balance, vehicle specs, levels, upgrades, sites, staff
    layout/                Site plan, dock/rack/slot geometry (with handling cost), truck routes
    pathfinding/           Forklift lane graph + A*
    entities/              Factories and id helpers
    simulation/            Simulation loop, site Network, commands (all player actions), helpers
    systems/               Schedule, Event, Truck, Yard, Dock, Slotting, Task, Forklift, Staff,
                           Inventory, Shipment, Economy, Metrics, Progression systems
    save/                  Versioned localStorage saves with migrations
    audio/                 Audio service (samples with synth fallback, positional one-shots, loops), credits
    render/                Three.js world: camera rig, layers (incl. people), models, labels, picking
    ui-model/              Pure view-models that turn state into HUD data
  stores/                  Zustand: game store (site network + version) and UI store
  hooks/                   useSim / useNetwork selector hooks, keyboard, autosave, HUD layout, game flow
  components/
    game/                  Mounts the world renderer
    ui/                    Top bar (site menu), settings, primitives, generated icon set
    hud/                   KPI cards, right panel + detail panels (incl. Staff), tracking,
                           fleet table, context menu, toasts, tutorial, events, title, debug panel
public/audio/              Sound samples and their CREDITS.md (built from recordings, see Sound)
scripts/                   Headless acceptance and soak tests, test runner, audio build
tests/                     Unit tests per system (docks, trucks, forklifts, inventory, shipments,
                           economy, events, pathfinding, staff, yard tractor, slotting, network)
```

- **Simulation** (`game/simulation/Simulation.ts`) runs fixed 1/30 s ticks,
  scaled by the game speed and clamped per frame, so 1×, 2× and 4× give the same
  results and pause truly freezes everything. Systems run in a fixed order:
  schedule + events → trucks + yard tractor → docks → slotting, forklift tasks +
  forklifts → staff → inventory → shipments → economy → metrics + progression.
- **Network** (`game/simulation/Network.ts`) holds one Simulation per open
  site and ticks them all in lockstep. Before each site ticks it gets the shared
  cash and reputation and afterwards they are read back; all sites share one
  progress record. Only the site on screen sends sounds and toasts to the UI;
  other sites' critical alerts are forwarded with the site's name.
- **State** is one plain object per site mutated in place by the systems. React
  never owns it: the game store only bumps a version a few times per second (and
  after every command), and components read derived values through
  `useSim(selector)`, which re-renders only when the selected value changes.
- **Player actions** go through `commands.ts`, which validates them against the
  live state and returns a readable result shown next to the cursor.
- **Trucks** follow waypoint routes (road → gate → staging → dock → exit) with a
  kinematic tractor/trailer chain, reverse into docks along a Bézier path, keep
  their distance in traffic, queue single-file at the gate and break genuine
  deadlocks by letting one vehicle pass. The yard tractor is a two-axle chain
  driven the same way; it yields to trucks (gap acceptance over the area a
  truck will sweep, including trailer off-tracking) and trucks treat it as an
  obstacle.
- **Forklifts** get tasks from a priority queue (nearest suitable forklift,
  battery- and deadline-aware), compile them into drive/turn/lift/pick/drop
  steps over the lane graph and lock narrow zones (dock lanes, rack aisles) so
  they never meet head-on. Only crewed forklifts take work.
- **Staff** walk along fixed walkways between the personnel door, the break
  area, the dock doors and the gate, hand forklifts over at shift changes and
  are paid by the hour while on site.
- **Inventory** is derived from where pallets physically are, so every number in
  the HUD changes exactly when a pallet moves.
- **Rendering** uses vanilla Three.js with an orthographic isometric camera,
  merged vertex-coloured geometry, instanced pallets and people, interpolated
  vehicle motion, a roof cutaway and DOM labels. Scenery around the site
  (river quay, container harbour, trailer park) changes with the site.

### Stack notes

React 19 + TypeScript + Vite + Three.js + Zustand, styled with CSS modules and
design tokens. Two deliberate differences from the suggested stack:

- The world is rendered with **vanilla Three.js** behind a small imperative
  renderer instead of React Three Fiber. The scene is driven by the fixed-step
  simulation at 60 fps; keeping it outside React avoids reconciling dozens of
  moving objects every frame and gives direct control over instancing, picking
  and interpolation.
- Icons are a **generated subset of Lucide** (`components/ui/icons.tsx`, ISC
  license) rather than the `lucide-react` package, so only the icons used ship.

## Debug tools

In development builds (or with Settings → Developer tools on) press `` ` `` for
the debug panel: spawn inbound/outbound trucks, spawn a shipment, add $10,000,
set the game speed, complete the current task, refill batteries, clear the
truck queue and level up. In dev builds the console also exposes
`__wf.game.getState()` (the site network, the active site's `commands`,
`switchSite` and `openSite`) for scripted testing.

## Saves

Saves are `{ version, savedAt, state, others, settings, selectedSite }` under
`wareflow.save`: `state` is the site on screen and `others` every other open
site (version 5: staff and shifts, the yard tractor and storage strategies).
Older versions are migrated step by step and missing fields are filled from a
fresh state (a save from before staffing gets the current shift's crew put on
duty). A save that can't be read is copied to `wareflow.save.backup` and never
overwritten. If storage is unavailable the game simply runs without saving.
