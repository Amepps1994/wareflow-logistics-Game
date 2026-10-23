/**
 * Dock appointments: the site asks a carrier for another slot for a truck that is booked but has not set off yet, so
 * arrivals bunched at the rush spread over the quieter quarter-hours either side (config/appointments.ts).
 *
 * What moves and what does not:
 *  - a truck's booked arrival (`eta`) and when it sets off on the public road (`spawnAt`) move together, by a quarter
 *    of an hour at a time, as the traffic delay and early arrival decisions move them; the shipment's `eta` follows;
 *  - its deadline, load, client, pay and penalty never move: a delivery moved later has that much less time to be
 *    unloaded, an order that much less to be loaded, and a move that would leave too little time is refused;
 *  - express and rush loads (the customer's own slot), a client collecting its stock (its own truck), the guided
 *    shift's trucks, and a truck held up on the road (delayed: it comes when it can) keep their bookings;
 *  - once the driver is within APPOINTMENTS.noticeMinutes of setting off, the booking is fixed.
 *
 * Each quarter-hour slot takes no more booked arrivals of a direction than the doors that direction may use: a move
 * into a full slot is refused (the autopilot's own bookings are never refused, so a slot can already be over).
 *
 * The site office makes APPOINTMENTS.freePerDay changes a day for nothing, more with logistics coordinators; a carrier
 * charges APPOINTMENTS.fee for each one beyond. A move can be undone before the booking is fixed: it goes back to its
 * first slot and today's free changes it took come back; a fee paid is not refunded.
 *
 * Nothing here runs in the simulation's tick and nothing draws a random number: with no change asked for, the game
 * runs exactly as before. Every change goes through `moveArrival` / `undoArrival`, which check everything again
 * whatever the screen showed.
 */
import type { AppointmentBook, GameState, Truck, TruckDirection } from '../../types/game';
import { APPOINTMENTS } from '../config/appointments';
import { SHIFT_START_HOUR, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { WORKLOAD } from '../config/contracts';
import type { SimContext } from '../simulation/context';
import { leaveBy, spend } from '../simulation/helpers';
import { clockString, gameMinutes, plural } from '../../utils/format';
import { DOOR_QUEUE } from './dockQueue';
import { officeStaff } from './officeEffects';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

export function emptyAppointments(day = 1): AppointmentBook {
  return { day, free: 0, charged: 0, fees: 0, later: 0, earlier: 0 };
}

/** Today's rebookings (a book from an earlier day reads as empty: nothing is reset in the tick). */
export function bookToday(s: GameState): AppointmentBook {
  const b = s.appointments;
  return b && b.day === s.day ? b : emptyAppointments(s.day);
}

/** Changes a day the site office makes for nothing: the routine ones, and more per logistics coordinator on the roster. */
export function freeAllowance(s: GameState): number {
  return APPOINTMENTS.freePerDay + APPOINTMENTS.perCoordinator * officeStaff(s, 'logistics').length;
}

/** Free changes left today. */
export function freeLeft(s: GameState): number {
  return Math.max(0, freeAllowance(s) - bookToday(s).free);
}

/** Does a dock take trucks of this direction (a conveyor door takes deliveries only; one being fitted takes none)? */
export function dockTakes(d: GameState['docks'][string], dir: TruckDirection): boolean {
  if (d.conveyor === 'fitting') return false;
  if (d.conveyor === 'fitted') return dir === 'inbound';
  return d.mode === 'any' || d.mode === dir;
}

/** Doors that take a direction's trucks (open to it, whether or not a fault has one shut just now). */
export function doorsFor(s: GameState, dir: TruckDirection): number {
  return Object.values(s.docks).filter((d) => dockTakes(d, dir)).length;
}

/** The quarter-hour slot of a sim time (counted from the first midnight). */
export function slotOf(time: number): number {
  return Math.floor((SHIFT_START_HOUR * 60 + gameMinutes(time)) / APPOINTMENTS.step);
}

/** Pallets still to cross a truck's door: aboard a delivery, still to load on an order. */
export function palletsLeft(s: GameState, t: Truck): number {
  if (t.direction === 'inbound') return t.cargo.length;
  const sh = s.shipments[t.shipmentId];
  return sh ? Math.max(0, sh.totalPallets - sh.loaded - sh.short) : t.cargo.length;
}

/**
 * Game minutes a truck is likely to hold its door: the manoeuvres and its pallets, as the capacity forecast counts them
 * (WORKLOAD, with the door queue's calibrated scale), at a forklift door or (deliveries) a conveyor door.
 */
export function doorMinutes(s: GameState, t: Truck, conveyor = false): number {
  const per = conveyor ? WORKLOAD.conveyorPerPallet : WORKLOAD.dockPerPallet;
  const scale = t.direction === 'inbound' ? DOOR_QUEUE.inScale : DOOR_QUEUE.outScale;
  return (WORKLOAD.dockBase + palletsLeft(s, t) * per) * scale;
}

/** The latest a truck can be done by at this site: a delivery's deadline, an order's leave-by. */
export function doneBy(s: GameState, t: Truck): number {
  const sh = s.shipments[t.shipmentId];
  return sh ? leaveBy(sh) : t.deadline;
}

/** Why this truck's booking cannot move at all, or null if it can (some of its moves may still be refused). */
export function moveBlock(s: GameState, t: Truck | undefined): string | null {
  if (!t) return 'That truck is not booked at this site.';
  if (t.tutorial) return `${t.id} belongs to the guided shift.`;
  if (t.spawned || (t.status !== 'scheduled' && t.status !== 'delayed')) return `${t.id} is already on its way in.`;
  if (t.status === 'delayed') return `${t.id} is held up on the road: it comes when it can.`;
  const sh = s.shipments[t.shipmentId];
  if (!sh || sh.status === 'delivered' || sh.status === 'cancelled') return `${t.id} has no live shipment.`;
  if (sh.collection) return `${t.id} is the client's own truck collecting its stock: it keeps its slot.`;
  if (sh.priority === 'express') return `${t.id} is an express load: the customer's slot is fixed.`;
  if (sh.priority === 'rush') return `${t.id} is a rush order: it comes as soon as it can.`;
  if (gameMinutes(t.spawnAt - s.time) < APPOINTMENTS.noticeMinutes) return `${t.id} is about to set off: too late to rebook it.`;
  return null;
}

export interface MoveOption {
  /** Game minutes from the booking as it stands (negative: earlier). */
  minutes: number;
  ok: boolean;
  /** Why it is refused (empty when it is not). */
  reason: string;
  /** The arrival it would have. */
  eta: number;
  /** Game minutes it would leave before it must be done by, less its own door time. */
  spare: number;
}

/** The moves a booking is offered, a quarter of an hour apart. */
export const MOVE_STEPS = [-APPOINTMENTS.step, APPOINTMENTS.step, 2 * APPOINTMENTS.step, 3 * APPOINTMENTS.step];

/**
 * Whether a booking can move by `minutes` from where it stands, and why not. `planned` holds moves not made yet (the
 * spread planner's), in sim seconds per truck, counted where they would put their trucks when a slot is checked.
 */
export function checkMove(s: GameState, t: Truck, minutes: number, planned: Record<string, number> = {}): MoveOption {
  const delta = minutes * MIN;
  const eta = t.eta + delta;
  const spare = gameMinutes(doneBy(s, t) - eta) - doorMinutes(s, t) - APPOINTMENTS.keepMargin;
  const fail = (reason: string): MoveOption => ({ minutes, ok: false, reason, eta, spare });
  const block = moveBlock(s, t);
  if (block) return fail(block);
  if (!Number.isFinite(minutes) || minutes === 0 || minutes % APPOINTMENTS.step !== 0) return fail(`Bookings move by ${APPOINTMENTS.step} minutes at a time.`);
  const booked = t.appointment?.bookedEta ?? t.eta;
  const from = gameMinutes(eta - booked);
  if (from > APPOINTMENTS.maxLater + 1e-6) return fail(`The carrier can't come more than ${APPOINTMENTS.maxLater} minutes after its first booking (${clockString(booked)}).`);
  if (from < -APPOINTMENTS.maxEarlier - 1e-6) return fail(`The carrier can't come more than ${APPOINTMENTS.maxEarlier} minutes before its first booking (${clockString(booked)}).`);
  // earlier: the driver still needs the notice before setting off
  if (delta < 0 && gameMinutes(t.spawnAt + delta - s.time) < APPOINTMENTS.noticeMinutes) return fail(`Too soon: the driver needs ${APPOINTMENTS.noticeMinutes} minutes' notice to set off earlier.`);
  // later: the deadline stays, so it must still leave time to be handled
  if (delta > 0 && spare < 0) {
    const what = t.direction === 'inbound' ? 'unloaded' : 'loaded and out of the gate';
    return fail(`Its deadline stays at ${clockString(doneBy(s, t))}: arriving at ${clockString(eta)} would leave too little time to be ${what}.`);
  }
  // the slot: no more booked arrivals of a direction than the doors it may use
  const doors = doorsFor(s, t.direction);
  if (doors === 0) return fail(`No door takes ${t.direction === 'inbound' ? 'deliveries' : 'orders'} at the moment.`);
  const slot = slotOf(eta);
  let inSlot = 0;
  for (const o of Object.values(s.trucks)) {
    if (o.id === t.id || o.direction !== t.direction || o.checkedIn) continue;
    if (o.status !== 'scheduled' && o.status !== 'delayed' && o.status !== 'approaching') continue;
    if (slotOf(o.eta + (planned[o.id] ?? 0)) === slot) inSlot++;
  }
  if (inSlot >= doors) {
    const label = clockString(slot * APPOINTMENTS.step * MIN - SHIFT_START_HOUR * 60 * MIN);
    return fail(`The ${label} slot already has ${t.direction === 'inbound' ? plural(inSlot, 'delivery', 'deliveries') : plural(inSlot, 'order')} booked for ${plural(doors, 'door')}.`);
  }
  return { minutes, ok: true, reason: '', eta, spare };
}

export interface MoveResult {
  ok: boolean;
  message: string;
  /** What it cost (0 when the office's free changes covered it). */
  fee: number;
}

/** Move a booked arrival by `minutes` (a quarter-hour step): checked again here, whatever the screen allowed. */
export function moveArrival(ctx: SimContext, truckId: string, minutes: number, planned: Record<string, number> = {}): MoveResult {
  const { s } = ctx;
  const t = s.trucks[truckId];
  if (!t) return { ok: false, message: 'That truck is not booked at this site.', fee: 0 };
  const check = checkMove(s, t, minutes, planned);
  if (!check.ok) return { ok: false, message: check.reason, fee: 0 };
  const book = (s.appointments = bookToday(s));
  const free = book.free < freeAllowance(s);
  const fee = free ? 0 : APPOINTMENTS.fee;
  if (fee) {
    spend(ctx, fee, `Rebooking ${t.id}`, 'fee');
    book.charged++;
    book.fees += fee;
  } else book.free++;
  const a = (t.appointment ??= { bookedEta: t.eta, bookedSpawnAt: t.spawnAt, changes: 0, changedAt: s.time, free: 0, fees: 0, day: s.day });
  if (a.day !== s.day) {
    a.day = s.day;
    a.free = 0;
  }
  const before = gameMinutes(t.eta - a.bookedEta);
  const delta = minutes * MIN;
  t.eta += delta;
  t.spawnAt += delta;
  const sh = s.shipments[t.shipmentId];
  if (sh) sh.eta = t.eta;
  a.changes++;
  a.changedAt = s.time;
  if (fee) a.fees += fee;
  else a.free++;
  // today's later/earlier count: where the booking stands against its first slot
  tally(book, before, gameMinutes(t.eta - a.bookedEta));
  if (Math.abs(t.eta - a.bookedEta) < 1e-6) delete t.appointment;
  const when = clockString(t.eta);
  const keep = clockString(doneBy(s, t));
  const cost = fee ? ` The carrier charged $${fee}.` : '';
  return { ok: true, message: `${t.id} now arrives at ${when} (its deadline stays ${keep}).${cost}`, fee };
}

/** Count a booking's change against its first slot in today's later/earlier figures. */
function tally(book: AppointmentBook, before: number, after: number): void {
  const side = (m: number) => (m > 1e-6 ? 'later' : m < -1e-6 ? 'earlier' : null);
  const a = side(before);
  const b = side(after);
  if (a === b) return;
  if (a) book[a] = Math.max(0, book[a] - 1);
  if (b) book[b]++;
}

/** Put a moved booking back in its first slot, if the driver has not been told to set off yet. */
export function undoArrival(ctx: SimContext, truckId: string): MoveResult {
  const { s } = ctx;
  const t = s.trucks[truckId];
  const a = t?.appointment;
  if (!t || !a) return { ok: false, message: 'That booking has not been moved.', fee: 0 };
  const block = moveBlock(s, t);
  if (block) return { ok: false, message: block, fee: 0 };
  if (gameMinutes(a.bookedSpawnAt - s.time) < APPOINTMENTS.noticeMinutes) return { ok: false, message: `Too late: the driver would have had to set off at ${clockString(a.bookedSpawnAt)}.`, fee: 0 };
  const book = (s.appointments = bookToday(s));
  tally(book, gameMinutes(t.eta - a.bookedEta), 0);
  if (a.day === s.day) book.free = Math.max(0, book.free - a.free);
  t.eta = a.bookedEta;
  t.spawnAt = a.bookedSpawnAt;
  const sh = s.shipments[t.shipmentId];
  if (sh) sh.eta = t.eta;
  delete t.appointment;
  const back = a.day === s.day && a.free ? ` ${a.free} free change${a.free === 1 ? '' : 's'} back.` : '';
  return { ok: true, message: `${t.id} is back in its ${clockString(t.eta)} slot.${back}`, fee: 0 };
}
