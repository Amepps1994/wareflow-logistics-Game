# WAREFLOW LOGISTICS COMMAND
## Comprehensive Game Improvement Roadmap — Design, Gameplay, Visuals, Production & Quality

**Prepared:** 6 November 2026  
**Intended project root:** `C:\Users\andre\Documents\GitHub\wareflow-logistics-command\unity`  
**Status:** Strategic, **audit-first** design plan. The local project was not available for inspection and no accessible matching GitHub repository was found. Every description of existing gameplay is an assumption to verify, not a claim that the feature exists.

---

## 1. Vision and scope

**Proposed positioning:** a highly readable, systems-rich warehouse logistics and command game in which the player designs a facility, processes freight, coordinates staff and equipment, keeps customers satisfied, and scales from a small operation to a highly automated distribution hub.

**Non-negotiable constraint:** preserve the game's actual identity and working systems. If inspection reveals a different camera style, gameplay genre, art direction, control model, or progression structure, adapt this roadmap rather than rewriting the game to match an imagined concept. High-fidelity 3D requirements apply only if the project is 3D or the owner explicitly elects a 3D conversion.

**Four design pillars:**
1. **Visible logistics:** every important shipment has an understandable journey and a meaningful location/state.
2. **Operational decisions:** layout, labor, equipment, scheduling, and contracts compete for limited resources.
3. **Readable spectacle:** attractive models, warehouse activity, and clear feedback communicate the simulation.
4. **Approachable depth:** new players learn through a guided first shift; experts optimize throughput, reliability, and margins.

**Target experience (to confirm in audit):** a top-down/isometric managerial camera with optional close-up inspection/follow camera, single-player offline play, mouse/keyboard controls, pause and 1×/2×/4× simulation speeds, and repeatable missions plus a free-play sandbox. These are proposals, not assumed existing controls.

**Gameplay loop:** acquire contract → prepare warehouse zones/stock and people → receive deliveries → verify/put away → prioritize and pick orders → pack/quality-check → stage and load → dispatch → receive revenue/reputation → analyze bottlenecks → reinvest/expand → face more complex logistics.

**First 15 minutes goal:** the player sees a shipment arrive, routes it to storage, watches an order get picked and packed, loads a dispatch, earns payment, and understands what to improve next.

---

## 2. Priority model and release gates

| Tier | Meaning | Typical work |
|---|---|---|
| P0 | Broken functionality, regression risk, foundational visibility | Project audit, reproducible build, simulation invariants, input stability, data model, save safety |
| P1 | Primary player value | Order pipeline, inventory, tasks, worker/vehicle control, HUD, first-shift tutorial |
| P2 | Management depth and production visuals | Contracts/economy, layout upgrades, pathfinding, art direction, core models, visual effects |
| P3 | Advanced depth and variety | Automation, dynamic events, research, weather/time, advanced analytics, scenarios |
| P4 | Optional stretch | Multiple sites, extensive campaign, mod support, complex supply-chain trading, multiplayer |

A phase **cannot be considered finished** merely because code was added. Every phase needs playable evidence, compilation, test evidence, performance impact assessment, and a non-destructive rollback path.

---

## 3. Detailed gameplay systems

### 3.1 End-to-end order and cargo lifecycle [P0/P1]

Represent the physical or simulated journey as explicit transitions:

`Announced -> Arrived -> Unloaded -> Inspected -> PutawayQueued -> Stored -> Reserved -> Picking -> Picked -> Packing -> QA -> Staged -> Loaded -> Dispatched -> Delivered/Closed`

Support `Blocked`, `Damaged`, `Missing`, `Late`, `Cancelled`, and `Returned` paths where needed. Not every project needs every step in v1: adopt the smallest set consistent with existing mechanics. Every transition must have clear conditions, audit information and a player-facing explanation. Prevent duplicate fulfillment; never permit inventory to become negative; release reservations after cancellation/failure.

Mechanics: multiple stock keeping units (SKUs) per order; quantity, dimensions, mass and handling tags; order priority; due time; partial fulfillment if intended; dock assignment; dispatch confirmation; service-level score. Add a visible per-order timeline with current blocker and predicted ETA.

### 3.2 Inventory and slotting [P0/P1]

Each SKU should have a unique stable ID, category, volume, mass, storage constraints, nominal value and optionally expiry/fragility/hazard class. Distinguish **on-hand, reserved, available, inbound, damaged, and in-transit** quantities. Capacity is limited by rack/slot volume and compatible weight. Implement put-away rules: nearest valid slot, grouped SKUs, high-turnover location, FEFO/FIFO where relevant, and no stacking beyond capacity.

Player interactions: filter inventory by SKU/status, search goods, locate a pallet, highlight pick path, manually override slotting if supported, see low-stock warnings, and recover from misplaced items. Deterministic test cases should cover simultaneous reservations, full slots, blocked aisles, rejected loads, and returning goods.

### 3.3 Warehouse building, zoning and layout [P1/P2]

Proposed buildable zones: receiving docks, unloading/inspection, rack storage, bulk storage, picking lanes, packing benches, staging lanes, shipping docks, charging/maintenance, office/staff areas, and circulation aisles. Placement must validate collision, access routes, construction expense, and facility bounds. Provide placement ghost with legal/illegal feedback, rotation, snap-to-grid where existing architecture supports it, undo before final confirmation, and route overlays.

Interesting trade-offs: dense storage increases capacity but may create congestion; more pack benches reduce backlog but consume space; extra docks improve peaks but cost upkeep; specialization speeds tasks but requires staffing. Show bottleneck heatmaps, traffic density, utilization, and travel distance.

### 3.4 Task dispatch, worker AI and staffing [P1]

Task types: unload, inspect, transport, put away, pick, pack, QA, stage, load, replenish, charge, repair, and clean. Model tasks with prerequisites, location, urgency, equipment, expected duration, reserved resources, and cancellation handling. Allocate through an inexpensive deterministic scoring policy incorporating task priority, travel distance, skill, workload, equipment access, shift eligibility, and blocked status. First validate single-task ownership before advanced scheduling.

AI states might include `Idle, SeekingTask, Traveling, Working, Waiting, Recharging/Resting, Blocked, OffShift`. Avoid 'teleporting workers' when visible travel is central to gameplay. Add operational feedback: selected employee shows assignment, route, ETA, productivity, fatigue (if implemented) and why they are idle. Support pause/resume, shift patterns, training tiers and break scheduling only after task accuracy is stable.

### 3.5 Vehicles and equipment [P1/P2]

Fleet hierarchy: pallet jack, forklift, reach truck, yard tractor, delivery truck, automated guided vehicle (AGV) and autonomous mobile robot (AMR) if appropriate. Vehicles have assigned jobs, payload capacity, speed, turning radius, access zones, operating cost, battery/fuel, wear, and a recovery state. Prevent impossible pickup geometry, overlapping loads, and equipment starvation; give player manual intervention/recall controls.

Vehicle experience: convincing acceleration/deceleration and wheel/steering behavior; forklift mast raising/lowering, load alignment, physical clearance and warning beacons; truck dock arrival/departure animation. Simulation reliability matters more than fully physical rigidbody cargo for every box. Prefer authored animation and constrained interactions to unstable piles of active rigidbodies.

### 3.6 Orders, customers, contracts and economy [P1/P2]

Introduce varying contract sizes, deadlines, payment terms, difficulty and service expectations. Revenue = completion reward + optional speed/accuracy bonus − lateness/damage penalties; expenses include wages, utility, equipment, maintenance, expansion, financing if applicable, and inventory carrying. All financial events should be recorded once in a ledger with understandable tooltips; no hidden double billing. Add customer satisfaction/reputation, unlock gates, and contract risk/reward previews.

Difficulty progression: more SKUs → larger orders → tighter deadlines → concurrent receiving/shipping → fragile/heavy/temperature-sensitive goods → automation/repair constraints → peak-season volatility. Avoid punishing early players with unrecoverable bankruptcy; include fail-forward recovery options.

### 3.7 Campaign, progression and player agency [P2]

Campaign chapters: (1) First Shift, (2) Storage Discipline, (3) Dispatch Rush, (4) Fleet Expansion, (5) Bottleneck Crisis, (6) Automated Warehouse, (7) Regional Hub. Each chapter introduces a maximum of one or two new primary mechanics and validates mastery through a scenario. Complement with sandbox, procedural contracts, optional achievements, customizable difficulty modifiers, and multiple viable warehouse layouts.

Upgrades: capacity, conveyors, forklifts, employee training, pack-line throughput, dock throughput, task dispatch software, quality inspection, energy efficiency, automation and analytics. Make tradeoffs explicit, with previews of capex, upkeep, power draw, expected bottleneck change and payback uncertainty.

### 3.8 Dynamic events and emergencies [P3]

Examples: late supplier, unexpected large order, damaged pallet, forklift breakdown, dock blockage, labor shortage, demand surge, power interruption or shipment quality issue. These should stress existing systems, not rely on arbitrary randomness: use seeded events, warning periods, control options and clear attribution. Add a scenario designer data model rather than hard-coded one-off exceptions.

### 3.9 Management overlays and intelligence [P1/P2]

Essential overlays: order status, inventory location, aisle congestion, worker assignments, vehicle routes, dock occupancy, throughput/hour, on-time dispatch, utilization, backorders, failure causes and financial margin. Diagnostic drill-down answers: **What is stuck? Where? For how long? What action helps?** Support selecting any order/worker/vehicle and focusing the camera on it.

### 3.10 User onboarding, controls and accessibility [P1]

Build a first-shift guided objective chain with contextual controls, optional tooltips, skip/restart option and non-blocking prompts. Add rebinding where practical, camera speed/zoom settings, subtitles, color-blind-safe signals beyond color, scalable UI text, reduced motion/camera shake, audio sliders, high-contrast selection outlines and pause-while-reading. Design for controller input only if it is in actual target-platform scope.

---

## 4. Camera, UI and game feel

**Camera:** smooth strategic pan, keyboard edge-scroll optional, zoom focusing under cursor, bounds, rotation when appropriate, focus-on-entity, cinematic arrival/departure shots, and selected-unit follow mode. Respect occluders using fade/dissolve for roofs or shelves rather than hiding cargo. Motion should feel responsive without excessive lag.

**HUD zones:** top bar (cash, reputation, shift clock, demand), left panel (objectives/alerts), center interaction world, right context-inspector (selected entity), bottom tool bar (build/orders/fleet/analytics). This is a layout suggestion: fit it to actual existing UI framework (uGUI or UI Toolkit). Avoid covering the world with permanent tables; expose detailed data through expandable views.

**Interaction feedback:** hover highlight, selection outline, clearly labeled action consequences, placement previews, drag selection if game type supports it, confirmation for destructive actions, small world-space work indicators, calm toast alerts, urgent but accessible alarms, and animated transitions kept under ~250 ms where responsive.

**Sound and haptics:** spatial forklifts, loading clanks, rollers, dock seals, radios, weather/ventilation, footsteps, office hum, and subtle UI confirmation tones. Mix by distance and priority with voice limits. Avoid constant warning sound fatigue. A restrained industrial ambient score should rise during peak loads without masking action cues. Source only licensed original/cleared audio.

---

## 5. High-fidelity visual direction

### 5.1 Art direction

Create a unified **modern industrial realism** art bible: clean readable shapes, slightly worn painted metal, concrete and rubber, bright safety markings, restrained color language, realistic but not noisy materials, recognizable scale and responsive functional animation. Use color to encode operations: inbound blue, storage neutral, active pick amber, outbound green, error red **paired with icon/text/pattern**. Choose one canonical metric scale (1 Unity unit ≈ 1 metre if consistent with existing scale).

**Lighting:** convincing fluorescent/LED light banks, soft daylight at dock doors, adjustable time-of-day if relevant, contact shadows, reflection probes/SSR where supported, ambient occlusion and tonemapping with restrained bloom. Never switch URP ↔ HDRP without a documented migration decision; improve existing pipeline first. Establish low/medium/high quality tiers before expensive effects.

### 5.2 Environment and prop kit

Build a coherent modular kit: structural columns, polished concrete floors, walls, windows, dock doors, ramp levelers, rack bays, rack end guards, bollards, aisle lines, overhead signs, lights, sprinklers, office glass, cables, pallets, cartons, wrapped freight, barcode scanners, handheld terminals, pack tables, printers, conveyor rollers, turntables, sensors and chargers. Each prop must have scale standards, pivot convention, collision choice, materials, LODs and a realistic use case.

**Set-dressing rules:** concentrate detail in player-visible zones, avoid random clutter blocking routes, vary packaging/bulk goods through small reusable texture and mesh sets, and keep key gameplay objects easy to recognize at the tactical camera's smallest usable zoom.

### 5.3 High-quality model requirements

| Asset family | Detail targets | Animation/physics needs | Reuse strategy |
|---|---|---|---|
| Forklift | Clear cabin/guard, mast/carriage, forks, tires, decals, wear | Steering, mast lift, fork tilt, load anchor, beacon | Shared base chassis, skins/configurations |
| Reach truck & pallet jack | Correct industrial silhouettes and lifting interfaces | Lift/fork motions, wheels, selected load | Shared materials and pallet interfaces |
| Semi-truck / trailer / delivery van | Dock-facing doors, chassis, cab, wheels, lights | Wheel motion, docking, doors, optional suspension | Multiple body liveries |
| Modular racks | Beams, uprights, braces, guards, slot markings | Static collision, occupancy markers | Modular 1/2/3-bay combinations |
| Conveyor system | Rollers, drives, rails, switches, sensors, safety guards | Belt movement, package transfer, diversion | Reusable straight/corner/junction modules |
| Pallets, cartons, totes | Believable edge profiles, packaging and labels | Stable carried/stacked states; limited physics | Atlas and label variants |
| Workers | Uniforms, PPE, readable silhouettes, proportionate tools | Rig, locomotion, idle, carry, scan, pick, lift | Shared rigs, outfit palettes |
| Warehouse architecture | Trim sheets, concrete, glass, safety markings | Mostly static; doors and signals animate | Grid-compatible modular kit |
| AGV/AMR and pack machines | Sensors, wheels, conveyors, screens, safety lights | Drive, status light, queue/transfer states | Configurable equipment prefabs |

**Indicative, not mandatory, LOD0 budgets** for a desktop strategic view: primary forklift 25k–65k triangles, hero truck 40k–90k, worker 10k–30k, rack bay 2k–10k, conveyor module 2k–12k. Set LOD1/LOD2 using measured screen-size degradation and performance; counts depend on simultaneous visible instances. Prefer instanced materials, texture atlases, 1–2K maps on most repeated props, and 2–4K textures only where truly visible. Required physically based maps typically include base color, metallic, roughness/smoothness, normal and ambient occlusion as supported. Use legal sources and maintain author/license/attribution records. Never present low-detail primitives as finished hero models.

**Asset production gate:** for each model provide concept/reference, blockout, silhouette approval, high/low poly, UVs, PBR textures, LOD chain, correct pivots/scale, colliders, animation if needed, prefab setup and inspection in a representative Unity scene. If Blender or an approved model library is unavailable, create a production-ready asset specification and use a clearly labeled temporary proxy rather than claiming production-quality art is delivered.

### 5.4 Effects and polish

Subtle dust in sunlight, forklift exhaust only if technically appropriate, moving light reflections, wheel contact, tiny packing debris, conveyor belt motion, pallet wrap glints, dock door mechanics, placement ghost effects, status indicator lights and nonintrusive VFX for milestone completion. Avoid particle spam in bird's-eye scenes. For damage/blocked states, provide readable world-space signage and UI explanation.

---

## 6. Architecture and engineering

**Audit before architecture changes:** read Unity version, render pipeline, package manifest, build target, entry scenes, existing namespaces/asmdefs, prefabs, ScriptableObjects, systems, tests, repository conventions, licensing and current functionality. Preserve GUIDs and `.meta` files; do not delete/rebuild scenes unnecessarily.

**Suggested boundaries (map to existing code; do not force):**
- `Core`: IDs, clock, deterministic random, event contracts and configuration.
- `Simulation`: fixed-step scheduler, runtime state, entity registry, snapshots.
- `Orders/Inventory`: immutable definitions, stock ledger, reservations and fulfillment.
- `Warehouse`: zoning, occupancy, routing graph, capacity and placement.
- `Agents/Fleet`: task dispatch, navigation, worker/vehicle state machines.
- `Economy/Progression`: contracts, payouts, upkeep, unlocks and reputation.
- `Presentation`: UI presenters, camera, animation, VFX and audio adapters.
- `Persistence/Diagnostics`: save versions, migration, profiling and event logs.

**Authoritative state:** keep order/inventory/money updates in model/services, not scattered MonoBehaviour Update loops or UI callbacks. Use stable IDs, typed events, data-defined SKU/equipment/contracts (ScriptableObjects or existing system), object pooling for repeated objects, capped path recalculation and explicit task resource ownership. Prefer fixed-step simulation over uncontrolled `Time.deltaTime` dependency. Seed scenarios so a bug can be reproduced.

**Data invariants:** no negative availability; `available = onHand − reserved − unavailable` as appropriate to physical model; no stock simultaneously stored and being carried; one active owner per task; one legal route/load per vehicle at a time; no revenue event paid twice; no orphan references after delete; save-reload reconstructs equivalent state. Design the ledger and tests around these rules.

**Pathfinding:** choose between project-native NavMesh, grid/A* or graph by actual world design. Dynamic obstacle invalidation should be bounded and cancellable. Use lane direction and reservations only if congestion requires them. Avoid per-agent full-path searches each frame.

**Saves:** create versioned save schema, atomic temporary-write/replace where feasible, autosave/rotating backup, corruption handling, migration of older versions and testable roundtrips. Ensure consistent replay/pause/resume. Never silently overwrite existing user saves during development.

**Tests and observability:** edit-mode tests for inventory/ledger/contract math/task ownership; play-mode tests for full dispatch, block/unblock, path recovery, placement, save/load and camera interactions; synthetic throughput soak test with counters for active orders, stranded goods, queue sizes, AI stuck durations, dropped event counts and frame allocations. Write a debug-only overlay, not noisy production logs.

---

## 7. Performance and technical quality targets

Targets are **provisional** until profiling against actual supported hardware and art direction.

- **Desktop baseline:** aim for consistent 60 fps at 1920×1080 on a chosen midrange reference system; define actual hardware during audit, and support scalable Low/Medium/High settings. Record CPU main thread, render thread, GPU and memory budget.
- **Stress fixture:** target at least ~100 concurrent active logistics entities and hundreds/thousands of inventory records in simulation without unbounded frame spikes; tune based on observed gameplay rather than an arbitrary maximum.
- **Pause correctness:** if simulation is paused, timers, deliveries and business state do not advance while UI and camera still work.
- **Garbage collection:** no persistent large per-frame allocation in hot gameplay, and no string-heavy debug logs in per-item update loops.
- **Loading:** usable loading/progress experience; pooled frequently spawned props; deferred heavy asset loading where suitable.
- **Visual tiers:** baked/static lighting where possible, GPU instancing for recurring racks/cartons, LODs, occlusion, culling, texture compression and texture-memory budgets.
- **Robustness:** no unhandled exceptions, no mission-blocking state, consistent save restore, and recovery action for jammed or unreachable work.

---

## 8. Sequenced implementation roadmap

The schedule below is **relative effort**, not a promise. One skilled developer with an existing codebase may need several months; large art pipelines can add substantial time. Audit results determine final sizing.

| Stage | Priority | Work package | Dependencies | Deliverable and exit condition |
|---|---|---|---|---|
| 0 — Discovery | P0 | Repro build/play, architecture+asset audit, risk list, baseline screenshots/profiler | None | Written audit; known build/run path; no accidental edits |
| 1 — Stabilize | P0 | Fix build errors/crashes, state invariants, core diagnostics, test harness | Stage 0 | Clean build and smoke test, unchanged working gameplay |
| 2 — Logistics vertical slice | P1 | 1 goods receipt → putaway → pick → pack → dispatch; order/stock UI | Stage 1 | First order end-to-end, no duplicate stock/revenue |
| 3 — Worker/fleet control | P1 | Task queue, ownership, pathing, stuck recovery, key equipment | Stage 2 | Multiple jobs compete without deadlock |
| 4 — Management layer | P1/P2 | Contracts, finances, upgrades, shift, tutorial and onboarding | Stage 2–3 | One full profitable shift with readable decisions |
| 5 — Visual foundations | P2 | Art bible, camera polish, lighting, UI style, environments, LOD/material rules | Stage 0, incremental with 2–4 | Cohesive before/after demo and art benchmark scene |
| 6 — Hero assets | P2 | Forklift, racks, pallets, workers, trucks, conveyors; animations and prefabs | Stage 5 specifications | Approved asset checklist; no conspicuous proxy hero art |
| 7 — Advanced systems | P3 | Automation, incidents, demand spikes, skills, advanced dashboards | Stage 3–4 | Measurable new player decisions, tested scenario replay |
| 8 — Optimization/QA | P0 for release | Memory/CPU/GPU pass, input/accessibility, save migration, regression tests | All selected release stages | Measured performance, clean build and release checklist |
| 9 — Stretch | P4 | Multi-site, campaign expansion, mods, online features if justified | Validated core | Separate product decision and independent budget |

**Suggested first playable milestone:** order flow works for 3 SKUs, 2 workers, 1 forklift, 1 delivery dock, at least 10 simultaneous orders and a short tutorial. This is a test fixture target and can be scaled to actual project maturity.

**Suggested second milestone:** player can make at least three meaningful layout/labor/equipment decisions and observe the consequence in throughput/late-order metrics.

**Suggested presentation milestone:** production-quality hero forklift + rack + pallet + worker, cohesive lighting, warehouse floor kit, polished UI state screen, and consistent 60-fps target on reference machine.

---

## 9. Metrics and balancing

Instrument and visualize:

- Orders received / processed / shipped per shift; throughput by zone and worker.
- On-time-in-full (OTIF) percentage; mean and p95 cycle time; dwell and queue time.
- Inventory accuracy, space utilization, pick accuracy, packing error and damage rate.
- Travel metres per completed job, congestion time and fleet utilization.
- Gross revenue, wages/energy/maintenance, net margin, cash runway and upgrade ROI.
- Tutorial completion, idle time before first successful dispatch, mission completion and reasons for failure.

**Design targets to validate with playtests (not claimed industry standards):** new users complete a first dispatch in ~5–10 minutes; warnings arise before irreversible failure; the player can identify the top bottleneck within two UI interactions; early missions remain solvable after a few mistakes; upgrades generate meaningful but not trivial ROI. Tune with session captures and scenario tests.

---

## 10. Practical quality gates for every feature

1. **Design:** player benefit, constraints, integration points and non-goals written down.
2. **Correctness:** tests cover normal flow and at least two failure or cancellation paths.
3. **Presentation:** UI feedback, world-space readability and consistent art treatment.
4. **Performance:** no unmeasured hot-loop work; benchmark before/after for expensive systems.
5. **Persistence:** stable across save/load and, where supported, across version upgrades.
6. **Accessibility:** non-color-only error/status, legible contrast, keyboard navigation where applicable.
7. **Documentation:** update feature matrix, controls, tuning knobs and implementation notes.
8. **Source control:** small coherent commits, no overwriting unrelated changes, Unity `.meta` integrity.

---

## 11. Risk register and mitigations

| Risk | Why it matters | Mitigation |
|---|---|---|
| Existing gameplay differs from assumed warehouse sim | Plan may redesign the wrong game | Inventory current mechanics and adapt plan before code changes |
| Scope explosion | Many partially implemented systems, no polished loop | Build one vertical slice, hard stage gates, defer stretch goals |
| Visual ambition exceeds frame budget | Detailed props repeat hundreds of times | Style guide, LODs, atlases, instancing, tiered quality, profile |
| Worker/vehicle path deadlock | Order pipeline stalls with little explanation | Deterministic task ownership, timeout recovery, debug overlays |
| Inventory corruption | Core simulation loses player trust | Stock ledger, invariant tests, save migration and backups |
| Model art licensing/import issues | Blocks distribution | License manifest, import checklist, artist provenance |
| Render pipeline package conflict | Breaks existing lighting/materials | Detect URP/HDRP/built-in; avoid auto-migration |
| Controller/UX complexity | Dilutes primary target platform | Confirm controls/platforms; defer unsupported input modes |
| AI-agent overreach on local repo | Destructive edits and incomplete output | Audit-first Claude instructions, small increments, no auto-delete |

---

## 12. Definition of a genuinely improved game

The game should demonstrate: a complete reliable playable logistics loop; varied meaningful decisions; clearly visible workers, inventory and equipment; a smooth command UI; coherent high-quality visuals with at least the main hero models meeting documented standards; understandable progression; save/reload reliability; stable performance; and automated tests for economic and logistics correctness. Ambitious feature count alone is **not** completion.

**Next action:** place the accompanying `Wareflow_Claude_Code_Master_Brief.txt` into the repository (or paste it into Claude Code), run its Stage 0 audit against the real files, revise the scope by evidence, then implement the first vertical slice in reviewable increments.
