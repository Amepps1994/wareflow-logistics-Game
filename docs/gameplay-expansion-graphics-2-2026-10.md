# Gameplay expansion and Graphics 2.0: design record (October 2026)

The working design for the post-1.14.0 pass (brief "WareFlow v1.14 Gameplay Expansion + Graphics Overhaul 2.0",
21 October 2026). Branch `claude/project-thread-6vi8t7` off main `f13e7d1` (1.14.0). The results, with every number and
its status, are in `docs/gameplay-expansion-graphics-2-report.md`.

## A. What owns the truth today

| Thing | Owner | Notes that shaped this pass |
| --- | --- | --- |
| Bookings | `systems/scheduleSystem.ts` | Each active contract books its next delivery at `nextInAt` and order at `nextOutAt` (a rate per day, busier at 09:00–11:30 and 14:00–16:30, quieter at night). A booking creates the shipment **and** its `Truck` at once, status `scheduled`, `eta` 20–34 game minutes ahead (orders 24–38), `spawnAt` about three minutes before `eta`. There is no longer horizon of future bookings. |
| Deadlines | the shipment and its truck | A delivery's `deadline` = `eta` + its unload window; an order's = `eta` + load window + transit, with `leaveBy` = deadline − transit − `EXIT_ALLOWANCE`. Fixed at booking. |
| Arrival changes before this pass | `systems/eventSystem.ts` | The traffic delay and early arrival decisions already move `eta` and `spawnAt` together without touching the deadline (`syncEta`). The Dock schedule does the same. |
| Doors | `systems/dockSystem.ts`, `yardSystem.ts` | A door takes a truck if `mode` is `any` or its direction; a fitted conveyor door takes deliveries only; a door being fitted takes none. |
| Door queue forecast | `systems/dockQueue.ts` | 1.14's M/G/c rush-hour estimate per direction. Reused for the Dock schedule's hourly bands. |
| Lanes | `forkliftSystem.ts`, `taskSystem.ts` | One forklift holds a locked zone (`s.locks`: `aisle:A1`, `dock:D1`, `sort`, `cold`, `hazard`); others queue (`waitingFor`, `lockQueue`); jobs are held back by a full lane (`heldBy`, `LANE_ADMIT` 2). |
| Breakdowns | `eventSystem.ts` | Random forklift breakdowns and door faults from the event stream (the simulation's one RNG). |

## B. New player actions

| Action | Input | Cost | Limits | Result | Drawback |
| --- | --- | --- | --- | --- | --- |
| Rebook an arrival | Dock schedule (B, or from Contracts, a dock, the trucks list): −15 / +15 / +30 / +45 on a booked truck | 2 free changes a day, +2 per logistics coordinator; then $60 each (carrier fee) | Only while `scheduled` and 5+ game minutes before it sets off; ±15-minute steps, at most 45 later and 15 earlier than its first booking; never so late it cannot be handled by its deadline (door time + 15 min); no more booked arrivals of a direction in a quarter-hour than doors for it; express, rush, collections, guided-shift and delayed trucks keep their slots | `eta` and `spawnAt` move; the shipment's `eta` follows | The deadline stays: a truck moved later has less time once it is here; delaying a delivery delays its stock |
| Undo a rebooking | Undo on the row | Gives back the day's free changes it took; a fee paid stays paid | Same notice as a move | Back to the first slot | — |
| Spread arrivals | One button: the proposed moves, what they likely save, what they cost | As above | Only moves the door timeline expects to help: later only on a long expected wait (move + 10 min) with 10 min to spare, earlier only into a door expected free; no truck predicted to reach its door later | Moves made one by one through the same command | An estimate: see D |
| Traffic heat map | Camera bar flame button, or Performance → Forklift traffic | — | Read only | Floor patches by band, the busiest four named, a list with real figures | — |

## C. Data and saves

- `Truck.appointment?: TruckAppointment` (first `eta` and `spawnAt`, changes, free uses, fees, day). Optional: a truck never
  moved has none. A malformed one is dropped on load (the truck keeps the arrival it has).
- `GameState.appointments: AppointmentBook` (today's free and charged changes, fees, later/earlier counts). Read as empty
  when its `day` is not today: nothing resets in the tick.
- `GameState.traffic: TrafficRecord` (36 ten-game-minute buckets per zone: held, queued, jobs held back, went in; the
  current lane holders). Bounded; cleaned on load (`readTraffic`).
- Save version stays 10: every new field is filled from a fresh state when missing (`normalise`), so 1.4.0 to 1.14.0
  saves load as before, and 1.14.0 can still load a save from this branch (it ignores the new fields).

## D. Timing and determinism

- Appointments run only in commands; nothing is added to the tick and no random number is drawn. With no move the game
  is byte-identical (the 36-run suite reproduces 1.14.0 line for line).
- The door timeline (`systems/doorTimeline.ts`) and the planner are pure. Calibrated with `scripts/appointment-audit.ts`
  (1,921 trucks): next bookings counted, door times ×1.3; correlation with the real yard wait 0.57.
- The traffic meter runs once a sim second at the end of the tick and only writes `s.traffic`; a test wipes the record
  every second and the rest of the state stays identical.

## E. Visual state

- Scanners: up only while a truck is loaded or unloaded at the checker's door, or a pallet is on the sorter's bench
  (`workPose`); low at their side otherwise; a small nod from sim time, frozen when paused or with reduced motion.
- New truck cab and forklift details are geometry only: no new state, no new animation driven by anything but the
  existing ones (wheel roll, fork height).

## F. Budgets

- Truck cab: about 30 more boxes per cab geometry (cached per kind and livery). Forklift: 12 more parts in the shared
  body geometry. No new materials, textures or lights.
- Heat map: one plane per zone (≤ 20), five shared materials, one 64×64 stripe texture, updated every 5 sim seconds;
  off by default.
- No post-processing pass added: GTAO/SMAA stay deferred (the composer would collide with the MSAA scene target, the
  FSR/NIS passes and the Intel low-latency canvas; see `docs/visual-overhaul-2026-10.md`).

## G. Tests

`tests/appointments.test.ts` (14), `tests/heatmap.test.ts` (6), the suite with `--player=appointments`,
`scripts/appointment-compare.ts`, `scripts/appointment-audit.ts`, UI QA with the Dock schedule and the heat map,
world-shots before and after.

## H. Scope and owner decisions

| Feature | Status |
| --- | --- |
| Dock appointments (manual, undo, spread) | Built |
| Contract-level delivery windows (book a client outside the rush) | Proposed: it changes bookings and their deadlines, an owner call |
| Heat map (read only) | Built |
| Opt-in put-away rule away from the busiest aisle | Andrew: "Heat map only" (21 Oct); tried as an experiment at 20 m and 60 m, failed the gates, reverted |
| Graphics 2.0: cabs, forklift, task poses | Built; site-wide (the models are shared) |
| Off-peak deliveries per client (Andrew: "do what is recommended") | Built: `systems/offPeak.ts` |
| Preventive forklift service | Built: `systems/maintenance.ts`, its own random stream |
| Second sorting lane (first build pad) | Built, failed the gates at Regional, reverted (patch kept) |
| Inter-site transfers | Wait |
