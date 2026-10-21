/**
 * The doors over the next hour, truck by truck: an estimate of when each truck on site, on the road or booked reaches a
 * door and how long it waits in the yard first, and the plan the Dock schedule's "Spread arrivals" proposes from it.
 *
 * The estimate plays the doors forward without the simulation: every door is free when its truck's remaining pallets
 * are across (WORKLOAD's door minutes with the door queue's calibrated scale), a shut door from when its fault ends;
 * trucks waiting in the yard go first in the order they came, then each arrival takes the door that frees soonest among
 * those that take its direction (a conveyor door deliveries only), after the yard's look (DOOR_QUEUE.assignMinutes).
 * It knows nothing of a door held while an order waits for its stock, a sorting area that cannot take more, forklifts
 * held up in the aisles, breakdowns, the weather or traffic on the public road, so it is labelled an estimate and
 * those are named beside it (the capacity forecast misses the same holds at Regional: docs/post-v1.13-report.md).
 *
 * Pure: state in, numbers out; nothing is changed and no random number is drawn.
 */
import type { GameState, Truck, TruckDirection } from '../../types/game';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { isDockedStatus } from '../simulation/helpers';
import { gameMinutes } from '../../utils/format';
import { DOOR_QUEUE } from './dockQueue';
import { MOVE_STEPS, bookToday, checkMove, dockTakes, doorMinutes, freeLeft, moveBlock } from './appointments';
import { APPOINTMENTS } from '../config/appointments';
import { WORKLOAD } from '../config/contracts';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

export interface TimelineEntry {
  truckId: string;
  direction: TruckDirection;
  /** Sim time it reaches the gate (its place in the yard's order for a truck already waiting there). */
  arrive: number;
  /** Sim time it is likely to reach a door, and which. */
  start: number;
  dockId: string | null;
  /** Game minutes it is likely to wait in the yard for that door. */
  wait: number;
  /** Booked and not on the road yet. */
  booked: boolean;
}

export interface Timeline {
  entries: TimelineEntry[];
  byId: Record<string, TimelineEntry>;
  /** Game minutes of yard waiting, all trucks together, and the longest one truck's. */
  waitTotal: number;
  waitMax: number;
}

interface DoorClock {
  id: string;
  number: number;
  freeAt: number;
  conveyor: boolean;
  takes: (dir: TruckDirection) => boolean;
}

/** Where a truck stands in the doors' order: at a door, waiting in the yard, on the road, or booked. */
function stage(t: Truck): 'door' | 'yard' | 'road' | 'booked' | null {
  if (t.status === 'scheduled' || t.status === 'delayed') return 'booked';
  if (!t.spawned) return null;
  if (isDockedStatus(t) || t.status === 'movingToDock' || t.status === 'docking') return 'door';
  if (t.status === 'waitingAtGate' || t.status === 'queued') return 'yard';
  if (t.status === 'approaching') return 'road';
  return null;
}

export interface TimelineOptions {
  /**
   * Count the clients' next bookings too: each active contract's next delivery and order are booked at a time the
   * game already holds (`nextInAt`, `nextOutAt`), and arrive 20 to 38 game minutes after that; each is counted as a
   * truck of the contract's average load at its average arrival, so a move into the next quarter-hour sees the trucks
   * that will be booked into it meanwhile.
   */
  expected?: boolean;
  /** Door minutes times this (the calibration's door time; 1 is the capacity forecast's). */
  doorScale?: number;
}

/** A truck in the doors' order: a real one, or a client's next booking (`expected`). */
interface Arrival {
  id: string;
  direction: TruckDirection;
  arrive: number;
  booked: boolean;
  expected: boolean;
  order: number;
  /** Game minutes at a forklift door and at a conveyor door. */
  minutes: (conveyor: boolean) => number;
}

/** Game minutes after a booking its truck arrives, on average (scheduleSystem: deliveries 20–34, orders 24–38). */
const BOOKED_AHEAD = { inbound: 27, outbound: 31 };

/** How far ahead a client's next booking is counted (game minutes of booking time from now). */
const EXPECTED_WITHIN = 45;

/**
 * Play the doors forward from now. `shifts` moves booked trucks' arrivals (sim seconds per truck id), as a planned
 * rebooking would.
 */
export function doorTimeline(s: GameState, shifts: Record<string, number> = {}, opts: TimelineOptions = TIMELINE): Timeline {
  const now = s.time;
  const k = opts.doorScale ?? 1;
  const doors: DoorClock[] = Object.values(s.docks)
    .sort((a, b) => a.number - b.number)
    .map((d) => ({
      id: d.id,
      number: d.number,
      freeAt: d.status === 'offline' ? Math.max(now, d.offlineUntil) : now,
      conveyor: d.conveyor === 'fitted',
      takes: (dir: TruckDirection) => dockTakes(d, dir),
    }));
  const byDoor = new Map(doors.map((d) => [d.id, d]));
  const queue: Arrival[] = [];
  const real = (t: Truck, arrive: number, booked: boolean, order: number): Arrival => ({
    id: t.id,
    direction: t.direction,
    arrive,
    booked,
    expected: false,
    order,
    minutes: (conveyor) => doorMinutes(s, t, conveyor) * k,
  });
  for (const t of Object.values(s.trucks)) {
    const at = stage(t);
    if (!at) continue;
    if (at === 'door') {
      // at its door or on the way there: the door is free once its pallets are across
      const d = t.assignedDock ? byDoor.get(t.assignedDock) : undefined;
      if (d) {
        const lead = isDockedStatus(t) ? 0 : 2 * MIN;
        d.freeAt = Math.max(d.freeAt, now + lead + doorMinutes(s, t, d.conveyor) * k * MIN);
      }
      continue;
    }
    if (at === 'yard') {
      // a truck the yard has given a free door to goes there next
      const d = t.assignedDock ? byDoor.get(t.assignedDock) : undefined;
      if (d && s.docks[d.id]?.truckId === t.id) {
        d.freeAt = Math.max(d.freeAt, now + 2 * MIN + doorMinutes(s, t, d.conveyor) * k * MIN);
        continue;
      }
      queue.push(real(t, Math.min(now, t.waitStartAt > 0 ? t.waitStartAt : t.statusSince), false, 0));
      continue;
    }
    queue.push(real(t, Math.max(now, t.eta + (shifts[t.id] ?? 0)), at === 'booked', 1));
  }
  if (opts.expected) for (const a of nextBookings(s, k)) queue.push(a);
  queue.sort((a, b) => a.order - b.order || a.arrive - b.arrive || (a.id < b.id ? -1 : 1));
  const entries: TimelineEntry[] = [];
  const look = DOOR_QUEUE.assignMinutes * MIN;
  for (const q of queue) {
    const ready = Math.max(now, q.arrive) + look;
    let best: DoorClock | null = null;
    let bestStart = Infinity;
    for (const d of doors) {
      if (!d.takes(q.direction)) continue;
      const start = Math.max(ready, d.freeAt);
      if (start < bestStart - 1e-6) {
        best = d;
        bestStart = start;
      }
    }
    if (q.expected) {
      // a booking not made yet holds a door like any truck, but is no entry of its own
      if (best) best.freeAt = bestStart + q.minutes(best.conveyor) * MIN;
      continue;
    }
    if (!best) {
      entries.push({ truckId: q.id, direction: q.direction, arrive: q.arrive, start: Infinity, dockId: null, wait: Infinity, booked: q.booked });
      continue;
    }
    best.freeAt = bestStart + q.minutes(best.conveyor) * MIN;
    const wait = Math.max(0, gameMinutes(bestStart - Math.max(now, q.arrive)) - DOOR_QUEUE.assignMinutes);
    entries.push({ truckId: q.id, direction: q.direction, arrive: q.arrive, start: bestStart, dockId: best.id, wait, booked: q.booked });
  }
  const byId: Record<string, TimelineEntry> = {};
  let waitTotal = 0;
  let waitMax = 0;
  for (const e of entries) {
    byId[e.truckId] = e;
    if (!Number.isFinite(e.wait)) continue;
    waitTotal += e.wait;
    waitMax = Math.max(waitMax, e.wait);
  }
  return { entries, byId, waitTotal, waitMax };
}

/** The clients' next bookings within EXPECTED_WITHIN game minutes: a truck each at its average arrival and load. */
function nextBookings(s: GameState, k: number): Arrival[] {
  const out: Arrival[] = [];
  const now = s.time;
  for (const c of Object.values(s.contracts.active)) {
    if (c.status !== 'active') continue;
    const t = c.terms;
    const pallets = (t.pallets[0] + t.pallets[1]) / 2;
    for (const dir of ['inbound', 'outbound'] as const) {
      const at = dir === 'inbound' ? c.nextInAt : c.nextOutAt;
      if (!(at >= now) || gameMinutes(at - now) > EXPECTED_WITHIN) continue;
      const scale = dir === 'inbound' ? DOOR_QUEUE.inScale : DOOR_QUEUE.outScale;
      out.push({
        id: `next:${c.id}:${dir}`,
        direction: dir,
        arrive: at + BOOKED_AHEAD[dir] * MIN,
        booked: true,
        expected: true,
        order: 1,
        minutes: (conveyor) => (WORKLOAD.dockBase + pallets * (conveyor ? WORKLOAD.conveyorPerPallet : WORKLOAD.dockPerPallet)) * scale * k,
      });
    }
  }
  return out;
}

/**
 * The timeline the game uses, as scripts/appointment-audit.ts calibrated it (grow, grown and regional4, three seeds each,
 * 72 game hours, 1,921 trucks, 2026-10-21): the clients' next bookings counted and door times 1.3 times the forecast's
 * (mean predicted wait 1.7 game minutes against 1.4 measured, correlation 0.57 against 0.48 as first written).
 */
export const TIMELINE: TimelineOptions = { expected: true, doorScale: 1.3 };

export interface PlannedMove {
  truckId: string;
  /** Game minutes from its booking as it stands. */
  minutes: number;
}

export interface SpreadPlan {
  moves: PlannedMove[];
  before: Timeline;
  after: Timeline;
  /** Of the moves, those the office's free changes cover and those a carrier charges for, and what that costs. */
  free: number;
  charged: number;
  fees: number;
}

/** Fewest game minutes of yard waiting a move must save, all trucks together, to be worth a change. */
const MIN_GAIN = 5;
/** A move may not bring any truck to its door later than this (game minutes): moved ones included. */
const NO_LATER = 2;
/** Most moves in one plan. */
const MAX_MOVES = 8;
/**
 * A truck is moved later only when the timeline expects it to wait this many game minutes beyond the move, and to keep
 * this many to spare before it must be done by: the audit found the timeline's long waits right only one time in three
 * to five, and a move made on a wrong one makes the truck later at its door (the suite's first try: late at the dock
 * +18% at grow).
 */
const LATER_MARGIN = 10;
const LATER_SPARE = 10;
/** A truck is brought earlier only into a door the timeline expects free then (game minutes of wait at most). */
const EARLIER_WAIT = 2.5;

/**
 * Spread the booked arrivals: the best move at a time (the one that saves most yard waiting, all trucks together),
 * while one saves at least MIN_GAIN game minutes and brings no truck to its door later than it would have come
 * (NO_LATER), so a truck moved later waits off site instead of in the yard and nobody is worse for it. A move later
 * needs a long expected wait (LATER_MARGIN) and time to spare (LATER_SPARE); a move earlier a door expected free
 * (EARLIER_WAIT). Within the free changes left today, or with `paid`, carrier-charged ones too.
 */
export function planSpread(s: GameState, opts: { paid?: boolean; minGain?: number; laterMargin?: number } = {}): SpreadPlan {
  const minGain = opts.minGain ?? MIN_GAIN;
  const laterMargin = opts.laterMargin ?? LATER_MARGIN;
  const before = doorTimeline(s);
  const shifts: Record<string, number> = {};
  const moves: PlannedMove[] = [];
  const freeNow = freeLeft(s);
  const budget = opts.paid ? MAX_MOVES : Math.min(MAX_MOVES, freeNow);
  let cur = before;
  const candidates = Object.values(s.trucks).filter((t) => !moveBlock(s, t));
  while (moves.length < budget) {
    let best: { t: Truck; minutes: number; tl: Timeline; gain: number } | null = null;
    for (const t of candidates) {
      if (shifts[t.id] !== undefined) continue;
      for (const minutes of MOVE_STEPS) {
        const check = checkMove(s, t, minutes, shifts);
        if (!check.ok) continue;
        const was = cur.byId[t.id]?.wait ?? 0;
        if (minutes > 0 && (was < minutes + laterMargin || check.spare < LATER_SPARE)) continue;
        const trial = { ...shifts, [t.id]: minutes * MIN };
        const tl = doorTimeline(s, trial);
        if (minutes < 0 && (tl.byId[t.id]?.wait ?? Infinity) > EARLIER_WAIT) continue;
        const gain = cur.waitTotal - tl.waitTotal;
        if (gain < minGain || (best && gain <= best.gain)) continue;
        // nobody reaches a door later than they would have
        let worse = false;
        for (const e of tl.entries) {
          const was = cur.byId[e.truckId];
          if (was && Number.isFinite(was.start) && e.start > was.start + NO_LATER * MIN) {
            worse = true;
            break;
          }
        }
        if (!worse) best = { t, minutes, tl, gain };
      }
    }
    if (!best) break;
    shifts[best.t.id] = best.minutes * MIN;
    moves.push({ truckId: best.t.id, minutes: best.minutes });
    cur = best.tl;
  }
  const free = Math.min(moves.length, freeNow);
  const charged = moves.length - free;
  return { moves, before, after: cur, free, charged, fees: charged * APPOINTMENTS.fee };
}

/** Free changes used and charged today, as the Dock schedule shows them. */
export function changesToday(s: GameState): { free: number; charged: number; fees: number } {
  const b = bookToday(s);
  return { free: b.free, charged: b.charged, fees: b.fees };
}
