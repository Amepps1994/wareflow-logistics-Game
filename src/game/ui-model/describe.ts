/**
 * Pure helpers that turn simulation state into words, tones and positions for
 * the HUD and world labels. No React in here.
 */
import type {
  DockStatus,
  EntityRef,
  Forklift,
  ForkliftStatus,
  GameState,
  Shipment,
  ShipmentStatus,
  TractorStatus,
  Truck,
  TruckStatus,
  YardTractor,
} from '../../types/game';
import { product } from '../../data/products';
import { carrier } from '../../data/carriers';
import { FLOOR_Y, INTERIOR, LANES, STALL_XS, STALL_Z, dockDir, dockName, dockWallZ, dockX, type SiteLayout } from '../layout/siteLayout';
import { leaveBy, palletWorldPos, truckCenter } from '../simulation/helpers';
import { EXIT_ALLOWANCE, GAME_SECONDS_PER_SIM_SECOND, SHIFT_START_HOUR } from '../config/balance';
import { truckProgress } from '../systems/truckSystem';
import { inService } from '../systems/maintenance';
import { clockString, fmtDuration, fmtRelative, gameMinutes, plural } from '../../utils/format';

export type Tone = 'good' | 'info' | 'warn' | 'bad' | 'neutral' | 'accent';

export const TRUCK_STATUS_LABEL: Record<TruckStatus, string> = {
  scheduled: 'En route',
  delayed: 'Delayed',
  approaching: 'Approaching',
  waitingAtGate: 'At gate',
  queued: 'Queued',
  movingToDock: 'Moving to dock',
  docking: 'Docking',
  loading: 'Loading',
  unloading: 'Unloading',
  waiting: 'Waiting',
  leaving: 'Leaving',
  inTransit: 'In transit',
  completed: 'Completed',
};

export const TRUCK_STATUS_TONE: Record<TruckStatus, Tone> = {
  scheduled: 'neutral',
  delayed: 'warn',
  approaching: 'info',
  waitingAtGate: 'warn',
  queued: 'warn',
  movingToDock: 'info',
  docking: 'info',
  loading: 'good',
  unloading: 'good',
  waiting: 'warn',
  leaving: 'neutral',
  inTransit: 'accent',
  completed: 'neutral',
};

export const FORKLIFT_STATUS_LABEL: Record<ForkliftStatus, string> = {
  idle: 'Idle',
  moving: 'Moving',
  pickingUp: 'Picking up',
  carrying: 'Carrying',
  droppingOff: 'Dropping off',
  charging: 'Charging',
  queued: 'Waiting for lane',
  blocked: 'Blocked',
  broken: 'Broken down',
};

/** A forklift's status in words: one off the floor for a service reads so, not broken down (systems/maintenance). */
export function forkliftStatusLabel(s: GameState, f: Forklift): string {
  return f.status === 'broken' && inService(s, f) ? 'In service' : FORKLIFT_STATUS_LABEL[f.status];
}

export const FORKLIFT_STATUS_TONE: Record<ForkliftStatus, Tone> = {
  idle: 'neutral',
  moving: 'info',
  pickingUp: 'good',
  carrying: 'good',
  droppingOff: 'good',
  charging: 'warn',
  queued: 'info',
  blocked: 'warn',
  broken: 'bad',
};

/** Held up long enough to flag on the map: a few seconds stuck in traffic, or a long wait for a lane. */
export function forkliftHeldUp(f: Forklift): boolean {
  return (f.status === 'blocked' && f.blockedFor > 6) || (f.status === 'queued' && f.blockedFor > 45);
}

export const TRACTOR_STATUS_LABEL: Record<TractorStatus, string> = {
  parked: 'In its bay',
  driving: 'Driving',
  assisting: 'Guiding a truck in',
  waiting: 'Waiting by the docks',
  returning: 'Returning to bay',
  yielding: 'Giving way',
};

export const TRACTOR_STATUS_TONE: Record<TractorStatus, Tone> = {
  parked: 'neutral',
  driving: 'info',
  assisting: 'good',
  waiting: 'neutral',
  returning: 'info',
  yielding: 'warn',
};

/** Short status words for tables. */
export const TRACTOR_STATUS_SHORT: Record<TractorStatus, string> = {
  parked: 'In bay',
  driving: 'Driving',
  assisting: 'Guiding',
  waiting: 'Waiting',
  returning: 'To bay',
  yielding: 'Giving way',
};

/** A spot in a few characters: 'Bay', 'Docks 1–2', 'Dock 1'. */
export function tractorSpotShort(s: GameState, spot: string | null): string {
  if (!spot) return 'Yard';
  if (spot === 'bay') return 'Bay';
  const k = Number(spot.slice(1));
  const has = (n: number) => !!s.docks[`D${n}`];
  if (has(k) && has(k + 1)) return `Docks ${k}–${k + 1}`;
  if (has(k)) return `Dock ${k}`;
  if (has(k + 1)) return `Dock ${k + 1}`;
  return 'Docks';
}

/** Where a yard-tractor spot is, in words ('bay' or a gap between docks). */
export function tractorSpotText(s: GameState, spot: string | null): string {
  if (!spot) return '';
  if (spot === 'bay') return 'in its bay';
  const k = Number(spot.slice(1));
  const has = (n: number) => !!s.docks[`D${n}`];
  if (has(k) && has(k + 1)) return `between Docks ${k} and ${k + 1}`;
  if (has(k)) return `beside Dock ${k}`;
  if (has(k + 1)) return `beside Dock ${k + 1}`;
  return 'by the docks';
}

/** One line on what YT-1 is doing right now. */
export function tractorActivity(s: GameState, y: YardTractor): string {
  const truck = y.truckId ? s.trucks[y.truckId] : undefined;
  const dock = y.dockId ? `Dock ${y.dockId.slice(1)}` : '';
  switch (y.status) {
    case 'parked':
      return 'Parked in its bay east of the docks. It drives out when trucks are on their way to the docks.';
    case 'assisting':
      return `Guiding ${truck?.id ?? 'a truck'} onto ${dock || 'the dock'}: it reverses 60% faster.`;
    case 'waiting':
      return y.manual ? `Waiting ${tractorSpotText(s, y.at)}, as ordered.` : `Waiting ${tractorSpotText(s, y.at)} for the next truck.`;
    case 'returning':
      return 'Heading back to its bay: the yard is quiet.';
    case 'yielding':
      return 'Stopped to give way to a truck.';
    default:
      if (truck && dock) return `On the way to ${dock} to guide ${truck.id} in.`;
      if (y.dest && y.dest !== 'bay') return `Moving to wait ${tractorSpotText(s, y.dest)}.`;
      return 'Driving across the yard.';
  }
}

export const DOCK_STATUS_LABEL: Record<DockStatus, string> = {
  available: 'Available',
  reserved: 'Booked',
  occupied: 'Occupied',
  offline: 'Offline',
};

export const SHIPMENT_STATUS_LABEL: Record<ShipmentStatus, string> = {
  orderConfirmed: 'Order confirmed',
  picked: 'Picked',
  loading: 'Loading',
  loaded: 'Loaded',
  inTransit: 'In transit',
  arriving: 'Arriving',
  unloading: 'Unloading',
  delivered: 'Delivered',
  delayed: 'Delayed',
  cancelled: 'Cancelled',
};

/** An outbound load whose truck has pulled out of its dock (or left the site): only the road trip is left. */
export function onItsWay(s: GameState, sh: Shipment): boolean {
  if (sh.type !== 'outbound') return false;
  if (sh.status === 'inTransit') return true;
  const t = sh.truckId ? s.trucks[sh.truckId] : undefined;
  return t?.status === 'leaving';
}

/**
 * When an outbound load whose truck is driving out of the yard will reach the customer. It is allowed the same
 * time to reach the road (EXIT_ALLOWANCE from pulling out) as its leave-by time allows, so a truck that pulled out
 * after that time stays Delayed instead of briefly reading on time until the drive out runs past the allowance.
 */
function leavingArrival(s: GameState, sh: Shipment): number {
  const t = sh.truckId ? s.trucks[sh.truckId] : undefined;
  const out = t?.status === 'leaving' ? t.statusSince : s.time;
  return Math.max(s.time, out + EXIT_ALLOWANCE) + sh.transitTime;
}

/**
 * Is a shipment running late? An outbound load still at the site is once its leave-by time has passed (the
 * deadline is at the customer, a road trip away); once its truck is on its way, when it will reach the customer
 * after the deadline. An inbound delivery is once past its deadline. A collection never is: it has no deadline to miss.
 */
export function runningLate(s: GameState, sh: Shipment): boolean {
  if (sh.status === 'delivered' || sh.status === 'cancelled' || sh.collection) return false;
  if (sh.type === 'inbound') return s.time > sh.deadline;
  if (sh.status === 'inTransit') return sh.deliverAt > sh.deadline;
  if (onItsWay(s, sh)) return leavingArrival(s, sh) > sh.deadline;
  return s.time > leaveBy(sh);
}

export function shipmentTone(sh: Shipment, s: GameState): Tone {
  if (sh.status === 'cancelled') return 'neutral';
  if (sh.status === 'delivered') return sh.late ? 'warn' : 'good';
  if (runningLate(s, sh)) return 'bad';
  if (sh.short > 0) return 'warn';
  if (sh.status === 'loading' || sh.status === 'unloading') return 'good';
  return 'info';
}

/** Display status: lifecycle status, or "Delayed" once it is running late (an outbound load past its leave-by time). */
export function shipmentStatusText(sh: Shipment, s: GameState): string {
  if (runningLate(s, sh)) return 'Delayed';
  return SHIPMENT_STATUS_LABEL[sh.status];
}

export interface ShipmentClock {
  /** "Leave by" while an outbound load is still at the site, "Due at customer" once it is on its way, "Deadline" inbound. */
  label: string;
  /** "39 min left", "6 min late"; once finished, "was late" or ''. */
  countdown: string;
  /** The time and the countdown: "09:31 · 39 min left". */
  text: string;
  /** Game minutes left before that time (negative once past; Infinity for a collection, which has none). */
  left: number;
  late: boolean;
  /** An outbound load still at the site: its delivery deadline and the drive there, for a second line ('' otherwise). */
  due: string;
  /** An outbound load on its way: when it reaches the customer, the time its lateness is counted to (null otherwise). */
  eta: number | null;
}

/** Minutes since the shift start on the clock clockString shows, so two times' difference is the one a player reads off them. */
const clockMinute = (t: number): number => Math.floor((SHIFT_START_HOUR * 3600 + t * GAME_SECONDS_PER_SIM_SECOND) / 60);

/**
 * What a shipment's countdown runs to. An outbound load counts down to its leave-by time while it is at the
 * site: counting to its delivery deadline would add the whole road trip (35-75 min) to the time it has.
 */
export function shipmentClock(s: GameState, sh: Shipment): ShipmentClock {
  const outbound = sh.type === 'outbound';
  const done = sh.status === 'delivered' || sh.status === 'cancelled';
  if (sh.collection) return { label: 'Deadline', countdown: '', text: 'None: a collection', left: Infinity, late: false, due: '', eta: null };
  const atSite = outbound && !done && !onItsWay(s, sh);
  const until = atSite ? leaveBy(sh) : sh.deadline;
  const label = atSite ? 'Leave by' : outbound ? 'Due at customer' : 'Deadline';
  const due = atSite ? `${clockString(sh.deadline)} · ${fmtDuration(gameMinutes(sh.transitTime))} drive` : '';
  const left = Math.round(gameMinutes(until - s.time));
  const late = runningLate(s, sh);
  // on its way: how late it will reach the customer (fixed once on the road), not how long ago the deadline was
  const onWay = outbound && !atSite && !done;
  const arrives = onWay ? (sh.status === 'inTransit' ? Math.max(sh.deliverAt, s.time) : leavingArrival(s, sh)) : s.time;
  const countdown = done ? (sh.late ? 'was late' : '') : late ? `${fmtDuration(Math.max(1, clockMinute(arrives) - clockMinute(until)))} late` : `${fmtDuration(left)} left`;
  return { label, countdown, text: [clockString(until), countdown].filter(Boolean).join(' · '), left, late, due, eta: onWay ? arrives : null };
}

/** Effective dock status for tables (adds loading/unloading/docking detail). */
export function dockActivity(s: GameState, dockId: string): { label: string; tone: Tone; progress: number | null; truck: Truck | null } {
  const d = s.docks[dockId];
  if (!d) return { label: '—', tone: 'neutral', progress: null, truck: null };
  const t = d.truckId ? s.trucks[d.truckId] ?? null : null;
  if (d.status === 'offline') return { label: 'Offline', tone: 'bad', progress: null, truck: t };
  if (!t) return { label: d.queue.length ? `Available · ${d.queue.length} queued` : 'Available', tone: 'neutral', progress: null, truck: null };
  if (t.status === 'movingToDock' || t.status === 'approaching' || t.status === 'waitingAtGate' || t.status === 'queued')
    return { label: 'Booked', tone: 'info', progress: null, truck: t };
  if (t.status === 'docking') return { label: 'Docking', tone: 'info', progress: null, truck: t };
  const p = truckProgress({ s }, t);
  if (t.status === 'waiting') return { label: 'Waiting', tone: 'warn', progress: p, truck: t };
  if (t.status === 'loading' || t.status === 'unloading') return { label: TRUCK_STATUS_LABEL[t.status], tone: 'good', progress: p, truck: t };
  return { label: TRUCK_STATUS_LABEL[t.status], tone: TRUCK_STATUS_TONE[t.status], progress: null, truck: t };
}

export function truckCargoText(s: GameState, t: Truck): string {
  const sh = s.shipments[t.shipmentId];
  if (!sh) return plural(t.cargo.length, 'pallet');
  if (t.direction === 'inbound') return `${sh.totalPallets - t.cargo.length}/${sh.totalPallets}`;
  return `${t.cargo.length}/${sh.totalPallets}`;
}

/** Short activity line for a truck: "Unloading 3/8 at Dock 2". */
export function truckActivity(s: GameState, t: Truck): string {
  const dock = t.assignedDock ? (s.docks[t.assignedDock] ? dockName(s.docks[t.assignedDock]!) : `Dock ${t.assignedDock.slice(1)}`) : '';
  switch (t.status) {
    case 'scheduled':
      return `Arrives ${clockString(t.eta)} (${fmtRelative(t.eta - s.time)})`;
    case 'delayed':
      return `Delayed ${t.delayMinutes} min, now ${clockString(t.eta)}`;
    case 'approaching':
      return t.note || 'On the road to the gate';
    case 'waitingAtGate':
      return t.note || 'At the gate';
    case 'queued':
      return t.note || 'Waiting in staging';
    case 'movingToDock':
      return `Heading to ${dock}`;
    case 'docking':
      return `Reversing onto ${dock}`;
    case 'loading':
    case 'unloading':
      // at a conveyor door the dock crew lifts the load onto the conveyor
      if (t.status === 'unloading' && t.assignedDock && s.docks[t.assignedDock]?.conveyor === 'fitted') return `Unloading ${truckCargoText(s, t)} onto the conveyor at ${dock}`;
      return `${TRUCK_STATUS_LABEL[t.status]} ${truckCargoText(s, t)} at ${dock}`;
    case 'waiting':
      return `${t.note || 'Waiting'} · ${dock}`;
    case 'leaving':
      return t.note || 'Leaving the site';
    case 'inTransit':
      return `On the way to ${t.destination}`;
    default:
      return TRUCK_STATUS_LABEL[t.status];
  }
}

/** "Unloading TRK-2481 at Dock 2" style line for a forklift. */
export function forkliftActivity(s: GameState, f: Forklift, L?: SiteLayout): string {
  if (f.status === 'broken') return `${inService(s, f) ? 'In service' : 'Broken down'}, back ${fmtRelative(f.brokenUntil - s.time)}`;
  const step = f.steps[f.stepIndex];
  if (step?.op === 'charge') return `Charging at ${step.chargerId}`;
  if (!f.taskId) {
    // the charger is booked as it sets off: plugged in only once it gets there
    const plug = f.steps.find((x, i) => i >= f.stepIndex && x.op === 'charge');
    if (plug?.op === 'charge') return `Heading to charger ${plug.chargerId}`;
    if (f.chargerId) return `Parked at charger ${f.chargerId}`;
    if (f.chargeAfterJob) return 'Waiting for a free charger';
    if (f.steps.length) return 'Repositioning';
    return f.manual ? 'Holding position' : 'Waiting for work';
  }
  const task = s.tasks[f.taskId];
  if (!task) return 'Working';
  if (f.waitingFor) {
    const z = f.waitingFor;
    const where = z.startsWith('dock:') ? `Dock ${z.slice(6)}` : z.startsWith('aisle:') ? `aisle ${z.slice(7)}` : z;
    return `Waiting for ${where} to clear`;
  }
  const dock = task.dockId ? `Dock ${task.dockId.slice(1)}` : '';
  switch (task.type) {
    case 'unload':
      return `Unloading ${task.truckId ?? ''} at ${dock}`;
    case 'load':
      return `Loading ${task.truckId ?? ''} at ${dock}`;
    case 'pick': {
      const sh = task.shipmentId ? s.shipments[task.shipmentId] : undefined;
      return `Picking for ${sh?.id ?? 'order'}${f.carried ? ' → staging' : ''}`;
    }
    case 'putaway':
      return 'Putting stock away';
    case 'recount':
      return 'Recounting a rack slot';
    case 'move': {
      if (f.steps[f.stepIndex]?.op === 'hold') return 'Holding a pallet: awaiting orders';
      const dest = task.destSlot && L ? L.slots[task.destSlot]?.label : '';
      if (s.slotting?.move?.taskId === task.id) return `Re-slotting${dest ? ` to ${dest}` : ''} (quiet time)`;
      return dest ? `Moving pallet to ${dest}` : 'Moving a pallet';
    }
    default:
      return 'Working';
  }
}

export function entityLabel(s: GameState, ref: EntityRef): string {
  switch (ref.kind) {
    case 'dock':
      return s.docks[ref.id] ? dockName(s.docks[ref.id]!) : `Dock ${ref.id.slice(1)}`;
    case 'stall':
      return `Staging bay ${Number(ref.id) + 1}`;
    case 'charger':
      return `Charger ${ref.id}`;
    case 'tractor':
      return `Yard tractor ${ref.id}`;
    case 'staff':
      return s.staff?.[ref.id]?.name ?? ref.id;
    case 'warehouse':
      return s.siteName;
    case 'gate':
      return 'Site gate';
    case 'slot':
      return ref.id;
    default:
      return ref.id;
  }
}

/** World position used to focus the camera on an entity. */
export function entityWorldPos(s: GameState, L: SiteLayout, ref: EntityRef): { x: number; y: number; z: number } | null {
  switch (ref.kind) {
    case 'truck': {
      const t = s.trucks[ref.id];
      if (!t || !t.spawned) return null;
      const c = truckCenter(t);
      return { x: c.x, y: 0, z: c.z };
    }
    case 'forklift': {
      const f = s.forklifts[ref.id];
      return f ? { x: f.x, y: FLOOR_Y, z: f.z } : null;
    }
    case 'pallet': {
      const p = s.pallets[ref.id];
      if (!p) return null;
      const wp = palletWorldPos(s, L, p);
      if (!wp.visible && p.loc.kind === 'truck') {
        const t = s.trucks[p.loc.truckId];
        if (t?.spawned) {
          const c = truckCenter(t);
          return { x: c.x, y: 0, z: c.z };
        }
        return null;
      }
      return { x: wp.x, y: wp.y, z: wp.z };
    }
    case 'dock':
      return { x: dockX(ref.id), y: 0, z: dockWallZ(ref.id) + dockDir(ref.id) * 3 };
    case 'slot': {
      const d = L.slots[ref.id];
      return d ? { x: d.x, y: d.y, z: d.z } : null;
    }
    case 'stall': {
      const x = STALL_XS[Number(ref.id)];
      return x === undefined ? null : { x, y: 0, z: (STALL_Z.north + STALL_Z.south) / 2 };
    }
    case 'charger': {
      const c = L.chargers.find((k) => k.id === ref.id);
      return c ? { x: c.x, y: FLOOR_Y, z: c.z } : null;
    }
    case 'tractor': {
      const y = s.yard?.tractor;
      if (!y) return null;
      return { x: (y.pts[0]!.x + y.pts[1]!.x) / 2, y: 0, z: (y.pts[0]!.z + y.pts[1]!.z) / 2 };
    }
    case 'staff': {
      const m = s.staff?.[ref.id];
      if (!m || m.status === 'offsite') return null;
      return { x: m.x, y: m.indoor ? FLOOR_Y : 0, z: m.z };
    }
    case 'warehouse':
      return { x: (L.building.x0 + L.building.x1) / 2, y: 0, z: (L.building.z0 + L.building.z1) / 2 };
    case 'gate':
      return { x: LANES.spine.x, y: 0, z: LANES.gateZ };
    case 'shipment': {
      const sh = s.shipments[ref.id];
      if (sh?.truckId) return entityWorldPos(s, L, { kind: 'truck', id: sh.truckId });
      return null;
    }
    default:
      return null;
  }
}

/** Is the entity inside the warehouse (needs the cutaway to be seen)? */
export function isInterior(s: GameState, L: SiteLayout, ref: EntityRef | null): boolean {
  if (!ref) return false;
  if (ref.kind === 'forklift' || ref.kind === 'slot' || ref.kind === 'charger') return true;
  if (ref.kind === 'staff') return !!s.staff?.[ref.id]?.indoor;
  if (ref.kind === 'pallet') {
    const p = s.pallets[ref.id];
    return !!p && (p.loc.kind === 'slot' || p.loc.kind === 'forklift' || p.loc.kind === 'staff' || p.loc.kind === 'conveyor');
  }
  void L;
  return false;
}

export function palletTitle(s: GameState, id: string): string {
  const p = s.pallets[id];
  return p ? `${product(p.sku).name}` : id;
}

export function carrierName(id: string): string {
  return carrier(id).name;
}

export function minutesLeft(s: GameState, simTime: number): number {
  return Math.round(gameMinutes(simTime - s.time));
}

export const INTERIOR_Z = INTERIOR.crossZ;
