# WareFlow (Unity) test and performance plan

Phase 0 of the 2026-11-06 master brief. What is tested today, how each test the brief asks for maps onto this game,
what stage 1 adds, and how performance will be measured. Status words: **VERIFIED** (executed and observed),
**CODE REVIEWED** (read in the code), **UNTESTED**, **BLOCKED**.

## 1. How the game is tested today

| Layer | What runs | How | Status |
| --- | --- | --- | --- |
| Simulation unit and parity tests | `unity/Sim/WareFlow.Sim.Tests`: 751 cases (600 Facts and 31 Theories in 78 classes; 62 classes are ports of the TypeScript `tests/*.test.ts`). Parity classes compare whole states, views, saves, the harness and the soundscape with fixtures recorded from the TypeScript game | `pwsh unity/Sim/test.ps1` (.NET 9 SDK only) | VERIFIED 2026-11-06 on branch base `b64cfde`: **738 passed, 13 skipped, 0 failed of 751**, 24 min 15 s (with other work running on the PC); after stage 1, 800 cases (see the [implementation log](implementation-log.md)) |
| Headless gates | `wareflow-sim acceptance` (19 checks of the opening), `peaks` (36 multi-day runs with gates against `tests/fixtures/peaks/baseline-hub.json`), `soak`, `career`, `workload`, `door-queue`, `traffic`, `trace` | `unity/Sim/WareFlow.Sim.Tools` (see `unity/README.md`) | CODE REVIEWED; stage 1 runs acceptance and peaks |
| Unity player build | `WareFlow.Game.EditorTools.BuildTools.Windows` in batch mode | `Unity.exe -batchmode -quit -projectPath unity/WareFlow -executeMethod …` | VERIFIED 2026-11-06: "Build Finished, Result: Success", 9.3 min |
| Screenshots with the HUD | `WareFlow.Game.EditorTools.HudShot.Run` (play mode in batch; steps such as `new:guided`, `tut:N`, `truck:ID`, `help:on`, `run:N`) | see `unity/README.md` | VERIFIED 2026-11-06: baseline pictures of the guided shift's dock step, the truck panel and the help taken (0.4 min a run with a warm Library) |
| Player smoke check | `WareFlow.exe -wareflowSmoke -wareflowShot x.png` | | Before stage 1 it always exited 0 and could hang on a bad path. After package B: VERIFIED exit 0 with the picture written, exit 1 when the picture cannot be written or an error is logged |
| Unity Test Framework (edit/play mode) | none | | MISSING: no test assemblies under `Assets`; `com.unity.test-framework` is only a transitive dependency |
| CI | `.github/workflows/ci.yml` runs only the TypeScript game (typecheck, lint, tests, `sim:test`, Vite build); ESLint ignores `unity/` | GitHub Actions | MISSING for C#/Unity |

The Unity log of every batch run also shows an `ArgumentOutOfRangeException` from `UnityEditor.Search.SearchDatabase`
at editor start-up (Unity's own search indexer, not game code); it does not affect the run.

## 2. The brief's tests, mapped onto this game

The game is a pallet-level third-party warehouse: orders and deliveries are Shipments with lines of whole pallets
(roll cages at the hub), forklifts own the tasks, stock is derived from where pallets are, and there is no packing
station or free placement. Where a brief test assumes otherwise, the row says what the equivalent is.

| Brief test | Equivalent here | Today | Stage 1 |
| --- | --- | --- | --- |
| Receive +N, reserve k, ship k: balances align, never negative | stock rises only when a pallet lands in a rack; an order reserves stored pallets and creates picks | PARTIAL (`Ported/InventoryTests`, `ShipmentsTests`, acceptance H/I, whose "not while on forks" check could never fail) | acceptance H/I fixed (package F) |
| Concurrent reservations cannot exceed stock | two orders for the same SKU never share a pallet; the second is counted short | PARTIAL (`ShipmentsTests` short count, `Invariants.PalletViolations`) | scenario tests (package F) |
| Reserve then cancel/fail releases once | sent-away trucks and broken-down forklifts release jobs, slots and holds | EXISTING (`AdmissionTests`, `TrucksTests`, `RerouteTests`) — except a breakdown during a manual pick-up or re-slot move, which orphaned the job | regression tests and fix (package F) |
| Invalid status transition rejected; repeated completion pays once | delivering a shipment twice pays once | PARTIAL (goal, repair and event payments tested once-only; no test of a double delivery) | scenario test (package F) |
| Slot weight/volume/type rules | storage types (general, fragile, cold, hazard, oversize) against slot zones and levels; no weight or volume | PARTIAL (`ContractsTests`, `DocksTests` cold room) | — |
| Duplicate or cancelled task cannot keep a forklift | one forklift per task, one task per forklift, locks consistent | EXISTING (`Invariants.TaskViolations`, `LockViolations`, `TrafficTests`) | dispatch-round scenario test (package F) |
| Contract reward and penalty maths deterministic | on-time bonus, late penalty, pro-rata short, cancellation fee, detention | EXISTING (`ShipmentsTests`, `ContractsTests`, `EconomyTests`, `SimTests`) | — |
| Seeded scenario repeatable | same seed same game; 1× and 8× the same ticks | EXISTING (`SimulationTests`, `RngTests`, `AdmissionTests`) | — |
| Save schema version and round trip | v1→v11 migrations; newer versions refused; real 1.4.0–1.11.0 careers | EXISTING (`SavesTests`, `SaveTests`, `SaveSafetyTests`) — the Unity slot files themselves untested | atomic write, backup and ordering tests (package B) |
| Play mode: order end to end from the boot scene | acceptance: TRK-2481 unloaded, stored, paid; guided shift end to end | PARTIAL (simulation level only; no scene test) | first-shift door and outcome tests (packages A1, A2) |
| Block a path, recover, unblock | lanes shut by breakdowns, offline docks, jams broken | EXISTING at simulation level | — |
| Place a rack/bench/dock, reject collisions | the layout grows only through upgrades | not applicable (no placement in the game) | — |
| Pause freezes timers, UI works | pause freezes the simulation; commands work while paused | PARTIAL (no camera/UI test) | — |
| Reload during a pending order | mid-traffic and mid-peak saves continue identically | EXISTING (`TrafficTests`, `PeaksTests`, peaks reload gate) | save-and-continue books money once (package F) |
| Extended shift with spawning, cancellation, reassignment | 36 multi-day peaks runs with orphan, invariant and economy gates | EXISTING (`wareflow-sim peaks`) | peaks rerun after the simulation fix (package F) |
| 2.8: full storage never overfills | unloading stops with a reason; sort lanes full send deliveries straight to racks | EXISTING (`InventoryTests`, `SortingTests`, `DocksTests`) | scenario test (package F) |
| 2.8: missing goods hold, later receipt unblocks | short orders, "Waiting for stock" door reason, InventorySystem fills short orders as stock is racked | PARTIAL (no test of the fill after a later delivery) | scenario test (package F) |
| 2.8: 10–30 min accelerated run, no runaway memory or stuck work | `soak`, `career`, `traffic` detect stuck work but always exit 0 and measure no memory | PARTIAL | 30 sim-minute invariant run (package F); a gated soak stays in the backlog |

## 3. Stage 1 verification plan

Carried out on 2026-11-06; what ran and what did not is in the [implementation log](implementation-log.md), section 5.

Each package of stage 1 (see the implementation log) is checked as follows before it counts as done:

1. **Compile:** the Game code compiles against Unity's assemblies (a scratch project compiles `Game/*.cs` and
   `Game/Editor/*.cs` with the URP and Input System assemblies), then the whole Unity project compiles in the batch
   player build.
2. **Tests:** new xUnit tests for each package, then the full suite: 0 failed, and the 13 known skips unchanged.
3. **Parity:** `SimTests`, `ViewTests`, `SaveTests` and `HarnessTests` unchanged; for the one simulation change
   (package F), `wareflow-sim acceptance` 19/19 and `wareflow-sim peaks --baseline=tests/fixtures/peaks/baseline-hub.json`
   reproducing every run.
4. **Screens:** HudShot pictures before and after for the guided shift's dock and unload steps, the truck panel's
   door buttons, the order panel, the controls help, and the status line.
5. **Player:** a Windows player build and a smoke run.

What cannot be checked here: a person playing the first 15 minutes, editor play sessions (domain-reload behaviour),
and frame-time numbers (below) until the benchmark exists.

## 4. Performance

**Reference machine (VERIFIED 2026-11-06):** Intel Core Ultra 7 270K Plus (24 cores), 63 GB RAM, NVIDIA GeForce RTX
5070 Ti (driver 32.0.16.2101) and Intel Graphics (driver 32.0.101.9150), Windows 11 Pro 10.0.26300. Andrew also
benches the integrated GPU.

**Today:** no Unity measurement exists (`docs/steam/performance-matrix.md` is the Electron game). The audit found
likely costs by reading the code, none measured: per-frame string and collection allocations that grow with pallets
(world sync), per-frame arrays in rain and snow, the right-hand panel rebuilt every 0.4 s even when collapsed, about
three renderers per pallet and one per conveyor roller, SSAO and four shadow cascades not tiered at Low. Incremental
GC is on (`ProjectSettings.asset` `gcIncremental: 1`), which softens GC spikes.

**Plan (backlog PERF-BENCH):**

1. A `-wareflowBench` mode in the player: a fixed busy save (or a seeded peaks scenario run to a busy hour), a fixed
   camera path, an 8 s warm-up, then 10 s of capture per Graphics preset, written as CSV/JSON: fps, p50/p95/p99 frame
   time, main-thread and render-thread time (ProfilerRecorder), batches, SetPass calls, triangles, GC bytes per frame,
   total memory, and load time.
2. Run it in a **standalone player** (GraphicsQuality applies only in players), on both GPUs, before and after any
   rendering change, same save and seed.
3. Targets (provisional): 60 fps at 1080p at Ultra on the RTX 5070 Ti and at Balanced or Low on the Intel GPU; GC
   allocation in `WorldView.Update` under 1 KB a frame in clear weather; memory flat across 20 site switches.
4. Memory: a live count of tracked world meshes (stage 1, package D) and the Memory Profiler across 20 site switches
   and 10 dock-direction changes.
