# WareFlow: Logistics Command

An isometric warehouse logistics management game for the browser. You run
**Southfield Distribution Center** from above: trucks arrive at the gate,
reverse onto loading docks and leave; forklifts carry every pallet between the
trucks, the racks and the dock staging lanes; stock, shipments, money and
performance all follow from what physically happens in the world. Click
anything like an RTS unit, give orders with a right-click, buy upgrades, and
keep shipments on time as the network grows.

![WareFlow in play](docs/screenshot-overview.png)

## Run it

Requirements: Node.js 18.18 or newer.

```bash
npm install
npm run dev        # opens http://localhost:5173
```

Other scripts:

| Script | What it does |
| --- | --- |
| `npm run build` | Type-check, then build a production bundle into `dist/` |
| `npm run preview` | Serve the production build locally |
| `npm run typecheck` | Strict TypeScript check only |
| `npm run sim:test` | Headless run of the acceptance scenario (A–O checks, see below) |
| `npm run sim:soak -- 120 buyForklift,extraDock` | Long headless run (sim minutes, optional upgrades, seed) that reports throughput, money and anything stuck |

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
  for part-loads), running costs per hour, detention fees for trucks kept
  waiting, penalties for late orders and claims for damaged goods. Fall below
  the credit line and the run ends.
- **Bottlenecks** are real: when every dock is busy trucks queue in staging and
  then on the public road; when forklifts are busy jobs wait; when the racks are
  full unloading stops; when stock runs out orders ship short; batteries run
  down and forklifts must charge. The **Needs attention** list explains what is
  slowing you down and links to a fix.
- **Upgrades** (right panel) change the simulation: extra docks and rack faces
  are built into the warehouse, more forklifts join the fleet, sorting speeds
  every pallet move, the yard upgrade speeds trucks, chargers charge faster, the
  operations software makes the autopilot smarter, the cold room stores frozen
  goods.
- **Events** (rush orders, breakdowns, dock faults, traffic, stock mismatches,
  early arrivals, surges, damaged pallets) ask for a decision; if you ignore
  one, its default happens when the timer runs out.
- **Progression**: completed shipments earn XP. Each network level (Southfield
  Depot → Riverside Hub → Eastport Cold Chain → Regional Distribution Center)
  brings busier contracts, new products, bigger trucks and tighter deadlines.

## Controls

| Mouse | |
| --- | --- |
| Left click | Select a truck, forklift, pallet, dock, rack slot, staging bay, charger, the gate or the warehouse |
| Right click | Orders for the selected unit at the target (or the target's own actions) |
| Drag | Pan |
| Middle drag | Rotate (snaps to 90°) |
| Wheel | Zoom towards the pointer |
| Double click | Focus the camera on an object |

Right-click orders: with a **truck** selected, right-click a dock to assign it,
a staging bay to park, the gate to depart. With a **forklift** selected,
right-click a pallet to pick it up, an empty rack slot to store it, a dock to
deliver it, a charger to charge, or the floor to drive there.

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
    config/                Balance, vehicle specs, levels, upgrades
    layout/                Site plan, dock/rack/slot geometry, truck routes
    pathfinding/           Forklift lane graph + A*
    entities/              Factories and id helpers
    simulation/            Simulation loop, commands (all player actions), helpers
    systems/               Schedule, Event, Truck, Dock, Task, Forklift, Inventory,
                           Shipment, Economy, Metrics, Progression systems
    save/                  Versioned localStorage saves with migrations
    audio/                 Audio service (procedural placeholders, easy to swap for files)
    render/                Three.js world: camera rig, layers, models, labels, picking
    ui-model/              Pure view-models that turn state into HUD data
  stores/                  Zustand: game store (simulation + version) and UI store
  hooks/                   useSim selector hook, keyboard, autosave, HUD layout, game flow
  components/
    game/                  Mounts the world renderer
    ui/                    Top bar, settings, primitives, generated icon set
    hud/                   KPI cards, right panel + detail panels, tracking, fleet table,
                           context menu, toasts, tutorial, events, title, debug panel
scripts/                   Headless acceptance and soak tests
```

- **Simulation** (`game/simulation/Simulation.ts`) runs fixed 1/30 s ticks,
  scaled by the game speed and clamped per frame, so 1×, 2× and 4× give the same
  results and pause truly freezes everything. Systems run in a fixed order:
  schedule + events → trucks → docks → forklift tasks + forklifts → inventory →
  shipments → economy → metrics + progression.
- **State** is one plain object mutated in place by the systems. React never
  owns it: the game store only bumps a version a few times per second (and after
  every command), and components read derived values through `useSim(selector)`,
  which re-renders only when the selected value changes.
- **Player actions** go through `commands.ts`, which validates them against the
  live state and returns a readable result shown next to the cursor.
- **Trucks** follow waypoint routes (road → gate → staging → dock → exit) with a
  kinematic tractor/trailer chain, reverse into docks along a Bézier path, keep
  their distance in traffic, queue single-file at the gate and break genuine
  deadlocks by letting one vehicle pass.
- **Forklifts** get tasks from a priority queue (nearest suitable forklift,
  battery- and deadline-aware), compile them into drive/turn/lift/pick/drop
  steps over the lane graph and lock narrow zones (dock lanes, rack aisles) so
  they never meet head-on.
- **Inventory** is derived from where pallets physically are, so every number in
  the HUD changes exactly when a pallet moves.
- **Rendering** uses vanilla Three.js with an orthographic isometric camera,
  merged vertex-coloured geometry, instanced pallets, interpolated vehicle
  motion, a roof cutaway and DOM labels.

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
`__wf.game.getState().commands` for scripted testing.

## Saves

Saves are `{ version, savedAt, state, settings, selectedSite }` under
`wareflow.save`. Older versions are migrated step by step and missing fields are
filled from a fresh state; a save that can't be read is copied to
`wareflow.save.backup` and never overwritten. If storage is unavailable the game
simply runs without saving.
