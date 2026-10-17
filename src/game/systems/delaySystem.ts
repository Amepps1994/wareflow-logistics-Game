/**
 * DelaySystem — where shipments lose time. Twice a sim second it looks at every
 * truck on site and, if it is waiting, books the time to a cause: the gate
 * queue, a free dock (or, while one stands free, its assignment), yard traffic,
 * or (at the door) a forklift, its picks, stock, rack space or a dock repair.
 * Arrival delays on the road are booked
 * when the truck checks in. Each shipment keeps its own breakdown (until it is
 * delivered or leaves); the site keeps today's totals and counts late
 * shipments by their main cause.
 */
import type { DelayCause, GameState, Shipment, Truck } from '../../types/game';
import { TRUCK } from '../config/balance';
import { DELAY_CAUSES } from '../config/delays';
import type { SimContext } from '../simulation/context';

/** Ticks between samples (every half sim second). */
const STEP = 15;

/** A door this truck could be sent to right now: free, nobody booked or queued for it, the right mode. */
function fittingDockFree(s: GameState, t: Truck): boolean {
  return Object.values(s.docks).some(
    (d) => d.status === 'available' && !d.truckId && d.queue.length === 0 && d.conveyor !== 'fitting' && (d.mode === 'any' || d.mode === t.direction),
  );
}

/**
 * Why a checked-in truck still waits for a door: a dock shortage when none fits it; rack space when the autopilot
 * keeps it off the free one because its load would not fit; otherwise nobody has sent it to the free one yet,
 * which is nothing to book against a truck the player is holding in the yard on purpose.
 */
function dockWait(s: GameState, t: Truck): DelayCause | null {
  if (!fittingDockFree(s, t)) return 'dock';
  if (t.hold) return null;
  // kept off a free door by the autopilot because the racks could not take its load
  return s.settings.autopilot && t.waitCause === 'storage' ? 'storage' : 'assign';
}

/** Why this truck is losing time right now, or null while it is moving or being worked. */
export function delayCause(ctx: SimContext, t: Truck): DelayCause | null {
  const { s, mods } = ctx;
  switch (t.status) {
    case 'approaching': {
      // stopped in the queue on the way to the barrier (not just slowing for a turn)
      if (t.speed > 0.3 || t.blockedFor < 0.5) return null;
      const head = s.gate.entryTruck ? s.trucks[s.gate.entryTruck] : undefined;
      if (!head?.checkedIn) return 'gate';
      return fittingDockFree(s, head) ? 'assign' : 'dock';
    }
    case 'waitingAtGate':
      if (!t.checkedIn) return s.time - t.statusSince > TRUCK.checkInTime * mods.checkIn * (s.shipments[t.shipmentId]?.advised ? mods.advisedCheckIn : 1) ? 'gate' : null;
      return dockWait(s, t);
    case 'queued':
      // booked on a busy door: a dock shortage
      return t.assignedDock ? 'dock' : dockWait(s, t);
    case 'waiting':
      return t.waitCause ?? 'forklift';
    case 'movingToDock':
    case 'docking':
    case 'leaving':
      return t.blockedFor > 0.5 ? 'traffic' : null;
    default:
      return null;
  }
}

/** Is the shipment still on the clock (its deadline not yet met or missed for good)? */
function counting(sh: Shipment): boolean {
  return sh.status !== 'delivered' && sh.status !== 'cancelled' && sh.status !== 'inTransit';
}

/** Book `seconds` of lost time against a truck's shipment and today's totals. */
export function addDelay(s: GameState, t: Truck, cause: DelayCause, seconds: number): void {
  if (seconds <= 0) return;
  const today = (s.metrics.delayToday ??= {});
  today[cause] = (today[cause] ?? 0) + seconds;
  const sh = s.shipments[t.shipmentId];
  if (sh && counting(sh)) {
    const d = (sh.delays ??= {});
    d[cause] = (d[cause] ?? 0) + seconds;
  }
}

export function delaySystem(ctx: SimContext): void {
  const { s } = ctx;
  if (s.tick % STEP !== 0) return;
  const dt = STEP * ctx.dt;
  for (const t of Object.values(s.trucks)) {
    if (!t.spawned) continue;
    const cause = delayCause(ctx, t);
    if (cause) addDelay(s, t, cause, dt);
  }
}

/** The cause that cost a shipment the most time (null if it lost none worth naming). */
export function mainDelay(sh: Shipment, minSeconds = 0): DelayCause | null {
  let best: DelayCause | null = null;
  let bestT = minSeconds;
  for (const c of DELAY_CAUSES) {
    const v = sh.delays?.[c] ?? 0;
    if (v > bestT) {
      best = c;
      bestT = v;
    }
  }
  return best;
}

/** Total time a shipment lost (sim seconds). */
export function totalDelay(sh: Shipment): number {
  let sum = 0;
  for (const c of DELAY_CAUSES) sum += sh.delays?.[c] ?? 0;
  return sum;
}
