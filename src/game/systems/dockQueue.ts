/**
 * Door queues at the rush: how long a truck is likely to wait for a door, by direction, from the contracts' terms and
 * the doors each direction may use (part of the capacity forecast, systems/capacityForecast.ts).
 *
 * The doors figure (truck minutes against door minutes) says how much of the rush the doors are in use. A site whose
 * deliveries or orders have one or two doors queues well below full use, because the clients' trucks do not arrive
 * evenly: each client books on its own clock, and a truck's arrival scatters over a quarter of an hour. So the door
 * queue is modelled as a queue with a few servers (the doors): the Erlang C chance that a truck finds every door it may
 * use taken, times the mean wait of those that do, scaled by how irregular arrivals and door times are (the
 * Allen–Cunneen approximation, M/G/c), and capped by what the rush, a few hours long, can build up when demand
 * outruns the doors. The variability factor, the door times and the risk marks are calibrated on the simulation
 * (scripts/door-queue.ts, docs/workload-forecast-calibration.md), on training seeds, and checked on others.
 *
 * Doors open to both directions are shared: with no door kept to one direction the site is one pool; with some kept
 * to a direction, each direction gets its own doors and the shared ones, less the other direction's overflow onto
 * them. A conveyor door takes deliveries only. Pure: numbers in, numbers out; no state, no random draw.
 */

import { PEAK_LOAD, WORKLOAD, inboundPallets, outboundPallets } from '../config/contracts';

export type QueueDirection = 'inbound' | 'outbound';
export type QueueRisk = 'low' | 'medium' | 'high';

/** The doors a site has, by what they take. */
export interface DoorSet {
  /** Doors kept to deliveries (a conveyor door is one), kept to orders, and open to both. */
  inOnly: number;
  outOnly: number;
  both: number;
}

/** One direction's trucks at the rush. */
export interface DoorStream {
  trucksPerHour: number;
  /** Mean game minutes a truck holds its door (manoeuvres and the pallets). */
  minutesPerTruck: number;
}

export interface DoorQueueParams {
  /** (arrival irregularity² + door-time irregularity²) / 2: 1 for random arrivals and door times as varied as random. */
  variability: number;
  /** A truck's time at its door against the workload estimate's (WORKLOAD.dockBase + a pallet's minutes), by direction. */
  inScale: number;
  outScale: number;
  /** Game minutes every truck waits after checking in before the yard sends it to a free door (the autopilot's look). */
  assignMinutes: number;
  /** Game minutes the rush lasts: a queue cannot build for longer. */
  horizon: number;
  /** Utilisation from which the steady-state wait gives way to the build-up over the rush. */
  steadyUpTo: number;
  /** Mean wait (game minutes a truck) from which the risk is medium, and high. */
  medium: number;
  high: number;
}

export interface DirectionQueue {
  direction: QueueDirection;
  /** Doors this direction can use (its own and the shared ones). */
  doors: number;
  trucksPerHour: number;
  minutesPerTruck: number;
  /** Share of those doors' time its trucks (and the other direction's overflow) need. */
  utilisation: number;
  /** Chance a truck finds every door it may use taken. */
  waitChance: number;
  /** Mean game minutes a truck waits for a door at the rush (an estimate). */
  waitMinutes: number;
  risk: QueueRisk;
  /** What drives it: too few doors for the trucks, or bunching at a door or two well below full use. */
  cause: 'none' | 'doors' | 'bunching';
  /** It shares its doors with the other direction (one pool). */
  shared: boolean;
}

/** The calibrated figures (scripts/door-queue.ts; docs/workload-forecast-calibration.md §7). */
export const DOOR_QUEUE: DoorQueueParams = {
  // least squares on the training seeds' 725 rush directions (12-seed audit, 2026-10-21): arrivals and door times
  // are more regular than random (each client books at a steady interval, give or take a quarter)
  variability: 0.3,
  inScale: 0.8,
  outScale: 0.9,
  assignMinutes: 1.75,
  horizon: 150,
  steadyUpTo: 0.9,
  // the marks: from 3 minutes a truck the wait is worth a line (it caught 62% of the training rushes with 5+ minutes
  // of waiting, against 58% for 1.13's one-door note, with half its false alarms); from 10 a door queue alone makes
  // the site stretched (a quarter of a tight order window)
  medium: 3,
  high: 10,
};

/** What a contract's terms bring to the doors (the forecast's own reading of them). */
export interface DoorTerms {
  inPerDay: number;
  outPerDay: number;
  pallets: [number, number];
}

/** The doors as the forecast counts them: a conveyor door takes deliveries only. */
export interface DoorCounts {
  conveyor: number;
  inOnly: number;
  outOnly: number;
  both: number;
}

/** Pallets a delivery brings in steady state (capacityForecast's steadyIn): no more than its orders take. */
function steadyIn(t: DoorTerms): number {
  return Math.min(inboundPallets(t), (t.outPerDay * outboundPallets(t)) / Math.max(0.1, t.inPerDay));
}

/**
 * Each direction's trucks an hour at the rush and their mean time at a door, from the terms: the workload estimate's
 * door minutes (manoeuvres, then each pallet by forklift or, at a conveyor door, onto the belt) for the share of
 * deliveries it puts on a conveyor, scaled by the calibrated door times.
 */
export function doorStreams(terms: DoorTerms[], d: DoorCounts, p: DoorQueueParams = DOOR_QUEUE): { doors: DoorSet; inbound: DoorStream; outbound: DoorStream } {
  // the 1.12 estimate's rule for the share of deliveries a conveyor takes (conveyor doors against doors open to both)
  const conveyed = d.conveyor ? d.conveyor / (d.conveyor + d.both) : 0;
  const inPer = conveyed * WORKLOAD.conveyorPerPallet + (1 - conveyed) * WORKLOAD.dockPerPallet;
  let inTrucks = 0;
  let outTrucks = 0;
  let inMinutes = 0;
  let outMinutes = 0;
  for (const t of terms) {
    inTrucks += t.inPerDay;
    outTrucks += t.outPerDay;
    inMinutes += t.inPerDay * (WORKLOAD.dockBase + steadyIn(t) * inPer);
    outMinutes += t.outPerDay * (WORKLOAD.dockBase + outboundPallets(t) * WORKLOAD.dockPerPallet);
  }
  const perHour = (perDay: number) => (perDay * PEAK_LOAD) / 24;
  return {
    doors: { inOnly: d.conveyor + d.inOnly, outOnly: d.outOnly, both: d.both },
    inbound: { trucksPerHour: perHour(inTrucks), minutesPerTruck: inTrucks ? (inMinutes / inTrucks) * p.inScale : 0 },
    outbound: { trucksPerHour: perHour(outTrucks), minutesPerTruck: outTrucks ? (outMinutes / outTrucks) * p.outScale : 0 },
  };
}

/** Erlang C: the chance an arrival waits, with `c` servers and `a` Erlangs offered (1 when a >= c). */
export function erlangC(c: number, a: number): number {
  if (c <= 0) return 1;
  if (a <= 0) return 0;
  if (a >= c) return 1;
  // Erlang B by the stable recursion, then C from B
  let b = 1;
  for (let k = 1; k <= c; k++) b = (a * b) / (k + a * b);
  const rho = a / c;
  return b / (1 - rho + rho * b);
}

/**
 * Mean wait (game minutes) at `c` doors for trucks arriving `lambda` an hour that hold a door `s` minutes: M/G/c by
 * Allen–Cunneen below `steadyUpTo`, and from there the queue the rush builds (demand past the doors piles up for
 * `horizon` minutes, so the mean truck waits half of the pile's span), joined so that more load never waits less.
 */
export function queueWait(c: number, lambda: number, s: number, p: DoorQueueParams): { wait: number; chance: number; rho: number } {
  if (lambda <= 0 || s <= 0) return { wait: 0, chance: 0, rho: 0 };
  if (c <= 0) return { wait: p.horizon, chance: 1, rho: Infinity };
  const a = (lambda * s) / 60;
  const rho = a / c;
  const steady = (r: number) => {
    const ar = r * c;
    const pc = erlangC(c, ar);
    return { wait: ((pc * s) / (c - ar)) * p.variability, chance: pc };
  };
  if (rho <= p.steadyUpTo) {
    const w = steady(rho);
    return { wait: Math.min(w.wait, p.horizon), chance: w.chance, rho };
  }
  const edge = steady(p.steadyUpTo);
  // the pile-up: from the edge on, each Erlang past it adds its share of the rush to the mean wait
  const over = ((rho - p.steadyUpTo) / rho) * (p.horizon / 2);
  return { wait: Math.min(edge.wait + over, p.horizon), chance: Math.max(edge.chance, Math.min(1, rho)), rho };
}

function riskOf(wait: number, p: DoorQueueParams): QueueRisk {
  return wait >= p.high ? 'high' : wait >= p.medium ? 'medium' : 'low';
}

/** The door queue of each direction at the rush. */
export function doorQueues(doors: DoorSet, inbound: DoorStream, outbound: DoorStream, p: DoorQueueParams): DirectionQueue[] {
  const aIn = (inbound.trucksPerHour * inbound.minutesPerTruck) / 60;
  const aOut = (outbound.trucksPerHour * outbound.minutesPerTruck) / 60;
  const pooled = doors.both > 0 && doors.inOnly === 0 && doors.outOnly === 0;
  const out: DirectionQueue[] = [];
  const one = (dir: QueueDirection, st: DoorStream, own: number, other: { a: number; own: number; st: DoorStream }) => {
    if (st.trucksPerHour <= 0) return;
    let c: number;
    let lambda: number;
    let s: number;
    if (pooled) {
      // one pool: every truck at any door, the door time their mix's
      c = doors.both;
      lambda = st.trucksPerHour + other.st.trucksPerHour;
      s = (st.trucksPerHour * st.minutesPerTruck + other.st.trucksPerHour * other.st.minutesPerTruck) / Math.max(1e-9, lambda);
    } else {
      c = own + doors.both;
      // the other direction's trucks beyond its own doors spill onto the shared ones (as Erlangs of this door time)
      const spill = doors.both > 0 ? Math.max(0, other.a - other.own * 0.8) : 0;
      lambda = st.trucksPerHour + (spill * 60) / Math.max(1e-9, st.minutesPerTruck);
      s = st.minutesPerTruck;
    }
    const q = queueWait(c, lambda, s, p);
    const wait = q.wait + p.assignMinutes;
    const risk = riskOf(wait, p);
    out.push({
      direction: dir,
      doors: c,
      trucksPerHour: st.trucksPerHour,
      minutesPerTruck: st.minutesPerTruck,
      utilisation: Number.isFinite(q.rho) ? q.rho : 9.99,
      waitChance: q.chance,
      waitMinutes: wait,
      risk,
      cause: risk === 'low' ? 'none' : q.rho >= 0.85 ? 'doors' : 'bunching',
      shared: pooled,
    });
  };
  one('inbound', inbound, doors.inOnly, { a: aOut, own: doors.outOnly, st: outbound });
  one('outbound', outbound, doors.outOnly, { a: aIn, own: doors.inOnly, st: inbound });
  return out;
}
