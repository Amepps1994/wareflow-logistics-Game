/**
 * What a site's real limits did, game hour by game hour, for the workload audit (scripts/workload-audit.ts): how much
 * of each hour every one-forklift lane (the sorting area, each door's lane, each rack aisle, the cold room, the
 * hazard cage) had a forklift in it, how many forklifts went in and how long each stayed (by the job it was on), the
 * pallets that came off and went onto trucks (by forklift or by conveyor), what the fleet was doing, the chargers,
 * the doors, the sort lanes and sorters, why waiting jobs waited, and the truck time the game itself put down to
 * each delay cause. Read only: it looks at the state once a sim second and changes nothing.
 */
import type { Simulation } from '../../src/game/simulation/Simulation';
import { getLayout } from '../../src/game/layout/siteLayout';
import { isDockedStatus } from '../../src/game/simulation/helpers';
import { crewed, sortersOnDuty } from '../../src/game/systems/staffSystem';
import { forkliftsPerDoor, laneOf } from '../../src/game/systems/taskSystem';
import { rateAt } from '../../src/game/config/contracts';
import { hourOf } from '../../src/utils/format';
import type { DelayCause, Forklift, GameState, Task, TaskType, Truck } from '../../src/types/game';

/** A lane's kind: 'sort', 'door', 'aisle', 'cold', 'hazard'. */
export type LaneKind = 'sort' | 'door' | 'aisle' | 'cold' | 'hazard';

export function laneKind(zone: string): LaneKind | null {
  if (zone === 'sort') return 'sort';
  if (zone.startsWith('dock:')) return 'door';
  if (zone.startsWith('aisle:')) return 'aisle';
  if (zone === 'cold') return 'cold';
  if (zone === 'hazard') return 'hazard';
  return null;
}

export type FleetState = 'working' | 'idle' | 'parking' | 'charging' | 'uncrewed' | 'broken' | 'player';

/** One game hour at one site. Times are sim seconds (a game hour is 360). */
export interface HourRow {
  day: number;
  hour: number;
  /** Booking rate this hour relative to normal hours (contracts.rateAt). */
  rate: number;
  secs: number;
  forklifts: number;
  docks: number;
  /** Seconds each lane had a forklift in it (summed over the lanes of a kind), and the busiest single lane of the kind. */
  busy: Partial<Record<LaneKind, number>>;
  busiest: Partial<Record<LaneKind, { zone: string; secs: number }>>;
  /** Lanes of each kind the site has. */
  lanes: Partial<Record<LaneKind, number>>;
  /** Seconds with a forklift queueing for a lane of the kind (any lane). */
  queued: Partial<Record<LaneKind, number>>;
  /** Forklifts that went into a lane of the kind, by the job they were on ('none': parking or charging). */
  entries: Partial<Record<LaneKind, Partial<Record<TaskType | 'none', number>>>>;
  /** Stays that ended this hour: total seconds and count, by kind and job. */
  holds: Partial<Record<LaneKind, Partial<Record<TaskType | 'none', { secs: number; n: number }>>>>;
  /** Pallets off trucks by forklift and by conveyor, onto trucks, and jobs finished, by type. */
  palletsIn: number;
  palletsConveyed: number;
  palletsOut: number;
  /** Pallets a sorter finished scanning this hour. */
  palletsSorted: number;
  tasksDone: Partial<Record<TaskType, number>>;
  /** Forklift-seconds by what the forklift was doing. */
  fleet: Partial<Record<FleetState, number>>;
  /** Charger-seconds in use, and forklift-seconds spent below the charge threshold with every charger taken. */
  chargerBusy: number;
  chargers: number;
  chargeWait: number;
  /** Door-seconds with a truck at the door, and with a truck booked on it (from being sent there until it pulls away). */
  dockBusy: number;
  doorHeld: number;
  /** Seconds with every door that takes deliveries (orders) booked or shut. */
  inDoorsFull: number;
  outDoorsFull: number;
  /** Door bookings that ended this hour: sim seconds a truck held its door, by direction, with its pallets and whether a conveyor unloaded it. */
  doorHolds: { dir: string; pallets: number; conveyor: boolean; secs: number; waiting?: number }[];
  /** Seconds with every sort lane taken (a pallet in it or one on its way), sorters on duty and unsorted pallets (summed per second). */
  sortFull: number;
  sortSlots: number;
  sorters: number;
  unsorted: number;
  /** Job-seconds in the list, by why the job waited. */
  pending: Record<string, number>;
  /** Truck sim-seconds the game put down to each delay cause this hour, and shipments that went late. */
  delays: Partial<Record<DelayCause, number>>;
  late: number;
  /** Trucks waiting for a door, by direction (the door forecast's calibration: scripts/door-queue.mjs). */
  doorQueue?: Record<'inbound' | 'outbound', DoorQueueHour>;
  /** Anything the caller wants beside it (the forecasts at the start of the hour). */
  extra?: Record<string, unknown>;
}

/**
 * One direction's door queue in a game hour. A truck waits for a door from checking in at the gate (or from a staging
 * bay it was sent to) until it is sent to one that is free: the time the game books as 'dock' or 'assign'.
 */
export interface DoorQueueHour {
  /** Trucks that reached the gate, in each quarter of the hour. */
  arrivals: number[];
  /** Truck-seconds waiting for a door, and the longest queue. */
  waitSecs: number;
  maxQueue: number;
  /** Truck-seconds stopped on the public road on the way to the gate. */
  roadSecs: number;
  /** Doors this direction may use and that are not shut (summed per second: divide by secs). */
  doorSecs: number;
  /** Each truck that got a door this hour: its wait from the gate (sim seconds, 0 for one that drove straight in). */
  waits: number[];
}

const blankQueue = (): DoorQueueHour => ({ arrivals: [0, 0, 0, 0], waitSecs: 0, maxQueue: 0, roadSecs: 0, doorSecs: 0, waits: [] });

/** Waiting for a door: checked in at the gate, or parked in a staging bay, without a free door to drive to. */
function waitsForDoor(t: Truck): boolean {
  if (!t.spawned) return false;
  if (t.status === 'queued') return true;
  return t.status === 'waitingAtGate' && t.checkedIn && !t.assignedDock;
}

function blankRow(s: GameState, rateHour: number): HourRow {
  return {
    day: s.day,
    hour: Math.floor(rateHour),
    rate: rateAt(rateHour),
    secs: 0,
    forklifts: Object.keys(s.forklifts).length,
    docks: Object.keys(s.docks).length,
    busy: {},
    busiest: {},
    lanes: {},
    queued: {},
    entries: {},
    holds: {},
    palletsIn: 0,
    palletsConveyed: 0,
    palletsOut: 0,
    palletsSorted: 0,
    tasksDone: {},
    fleet: {},
    chargerBusy: 0,
    chargers: Object.keys(s.chargers).length,
    chargeWait: 0,
    dockBusy: 0,
    doorHeld: 0,
    inDoorsFull: 0,
    outDoorsFull: 0,
    doorHolds: [],
    sortFull: 0,
    sortSlots: 0,
    sorters: 0,
    unsorted: 0,
    pending: {},
    delays: {},
    late: 0,
    doorQueue: { inbound: blankQueue(), outbound: blankQueue() },
  };
}

function fleetState(s: GameState, f: Forklift): FleetState {
  if (f.brokenUntil > s.time) return 'broken';
  if (f.manual) return 'player';
  if (!crewed(s, f)) return 'uncrewed';
  if (f.chargerId || f.steps[f.stepIndex]?.op === 'charge') return 'charging';
  if (f.taskId) return 'working';
  if (f.steps.length) return 'parking';
  return 'idle';
}

/** Why a job in the list has not started (as scripts/traffic.ts sorts them). */
function pendingCause(s: GameState, t: Task, atDoor: Record<string, number>): string {
  if (t.heldBy) return /shut/.test(t.blockedReason) ? 'lane shut' : t.heldBy === 'sort' ? 'held: sorting area' : t.heldBy.startsWith('dock:') ? 'held: door lane' : 'held: aisle';
  if (t.blockedReason) {
    if (/offline/i.test(t.blockedReason)) return 'dock offline';
    if (/staging/i.test(t.blockedReason)) return 'staging full';
    if (/storage/i.test(t.blockedReason)) return 'storage full';
    return 'blocked: other';
  }
  const lane = laneOf(s, t);
  if (lane && (atDoor[lane] ?? 0) >= forkliftsPerDoor(s)) return 'door has its forklifts';
  if ((t.type === 'load' || t.type === 'unload') && !(t.truckId && s.trucks[t.truckId] && isDockedStatus(s.trucks[t.truckId]!))) return 'truck not at door';
  return 'waiting for a forklift';
}

const add = <K extends string>(o: Partial<Record<K, number>>, k: K, n = 1) => {
  o[k] = (o[k] ?? 0) + n;
};

/** Watches one site; call `second()` once a sim second (before or after the tick, always the same). */
export class WorkloadProbe {
  readonly rows: HourRow[] = [];
  private row: HourRow | null = null;
  private zoneBusy: Record<string, number> = {};
  /** The forklift in each lane now, when it went in and on what job. */
  private holders = new Map<string, { id: string; since: number; job: TaskType | 'none' }>();
  private palletLoc = new Map<string, string>();
  private palletSorted = new Map<string, boolean>();
  private activeTasks = new Map<string, TaskType>();
  private lastDelays: Partial<Record<DelayCause, number>> = {};
  private lastLate = 0;
  private lastDay = -1;
  private doorTruck = new Map<string, { truck: string; since: number; dir: string; pallets: number; conveyor: boolean; waiting: number }>();
  /** Trucks seen at the gate, and each one's wait for a door so far (until it is sent to one). */
  private arrived = new Set<string>();
  private truckWait = new Map<string, number>();

  constructor(
    readonly sim: Simulation,
    /** Called at the start of each game hour: what to keep beside the hour (the forecasts). */
    readonly atHour?: (s: GameState) => Record<string, unknown>,
  ) {}

  second(): void {
    const s = this.sim.state;
    const L = getLayout(s);
    const h = hourOf(s.time);
    if (!this.row || Math.floor(h) !== this.row.hour || s.day !== this.row.day) {
      this.close();
      this.row = blankRow(s, h);
      for (const z of new Set(Object.values(L.nodes).map((n) => n.zone))) {
        const k = laneKind(z);
        if (k) add(this.row.lanes, k);
      }
      if (this.atHour) this.row.extra = this.atHour(s);
    }
    const r = this.row;
    r.secs++;
    // lanes
    for (const [zone, id] of Object.entries(s.locks)) {
      const k = laneKind(zone);
      if (!k || !s.forklifts[id]) continue;
      add(r.busy, k);
      this.zoneBusy[zone] = (this.zoneBusy[zone] ?? 0) + 1;
    }
    for (const [zone, q] of Object.entries(s.lockQueue)) {
      const k = laneKind(zone);
      if (k && q.some((id) => s.forklifts[id]?.waitingFor === zone)) add(r.queued, k);
    }
    const seen = new Set<string>();
    for (const [zone, id] of Object.entries(s.locks)) {
      const k = laneKind(zone);
      if (!k || !s.forklifts[id]) continue;
      seen.add(zone);
      const was = this.holders.get(zone);
      if (was && was.id === id) continue;
      if (was) this.endHold(zone, was, s.time);
      const f = s.forklifts[id];
      const job = (f.taskId && s.tasks[f.taskId]?.type) || 'none';
      this.holders.set(zone, { id, since: s.time, job });
      const e = (r.entries[k] ??= {});
      add(e, job);
    }
    for (const [zone, was] of [...this.holders]) if (!seen.has(zone)) this.endHold(zone, was, s.time);
    // pallets on and off trucks
    for (const p of Object.values(s.pallets)) {
      const now = p.loc.kind;
      const before = this.palletLoc.get(p.id);
      if (before === 'truck' && now === 'forklift') r.palletsIn++;
      else if (before === 'truck' && now === 'conveyor') r.palletsConveyed++;
      else if (before === 'forklift' && now === 'truck') r.palletsOut++;
      this.palletLoc.set(p.id, now);
      if (p.sorted && this.palletSorted.get(p.id) === false) r.palletsSorted++;
      this.palletSorted.set(p.id, !!p.sorted);
    }
    if (s.tick % 3000 === 0) for (const id of [...this.palletLoc.keys()])
        if (!s.pallets[id]) {
          this.palletLoc.delete(id);
          this.palletSorted.delete(id);
        }
    // jobs finished (gone from the list after being under way)
    for (const [id, type] of [...this.activeTasks]) {
      const t = s.tasks[id];
      if (!t) {
        add(r.tasksDone, type);
        this.activeTasks.delete(id);
      }
    }
    for (const t of Object.values(s.tasks)) if (t.status === 'active') this.activeTasks.set(t.id, t.type);
    // the fleet and the chargers
    const freeCharger = Object.values(s.chargers).some((c) => !c.forkliftId);
    for (const f of Object.values(s.forklifts)) {
      add(r.fleet, fleetState(s, f));
      if (!freeCharger && !f.chargerId && f.battery < s.settings.chargeThreshold && f.brokenUntil <= s.time) r.chargeWait++;
    }
    for (const c of Object.values(s.chargers)) if (c.forkliftId) r.chargerBusy++;
    // doors
    for (const t of Object.values(s.trucks)) if (t.assignedDock && isDockedStatus(t)) r.dockBusy++;
    let inFree = false;
    let outFree = false;
    for (const d of Object.values(s.docks)) {
      const free = d.status === 'available' && !d.truckId && d.queue.length === 0 && d.conveyor !== 'fitting';
      if (free && (d.mode === 'any' || d.mode === 'inbound')) inFree = true;
      if (free && (d.mode === 'any' || d.mode === 'outbound')) outFree = true;
      if (d.truckId) r.doorHeld++;
      const was = this.doorTruck.get(d.id);
      if (was && was.truck !== d.truckId) {
        r.doorHolds.push({ dir: was.dir, pallets: was.pallets, conveyor: was.conveyor, secs: s.time - was.since, waiting: was.waiting });
        this.doorTruck.delete(d.id);
      }
      if (d.truckId && !this.doorTruck.has(d.id)) {
        const tr = s.trucks[d.truckId];
        const sh = tr ? s.shipments[tr.shipmentId] : undefined;
        if (tr) this.doorTruck.set(d.id, { truck: tr.id, since: s.time, dir: tr.direction, pallets: sh?.totalPallets ?? tr.cargo.length, conveyor: d.conveyor === 'fitted', waiting: 0 });
      }
      // seconds the truck stood at the door with its work held up (stock, a forklift, rack space, a full lane)
      const held = d.truckId ? this.doorTruck.get(d.id) : undefined;
      if (held && s.trucks[held.truck]?.status === 'waiting') {
        held.waiting++;
      }
    }
    if (!inFree) r.inDoorsFull++;
    if (!outFree) r.outDoorsFull++;
    // the door queues: arrivals at the gate by quarter hour, trucks waiting for a door and how long each waited
    const q = r.doorQueue!;
    const bin = Math.min(3, Math.floor((h - Math.floor(h)) * 4));
    const queued = { inbound: 0, outbound: 0 };
    for (const t of Object.values(s.trucks)) {
      if (!t.spawned) continue;
      const dq = q[t.direction];
      if (!this.arrived.has(t.id) && t.status !== 'approaching' && t.status !== 'scheduled' && t.status !== 'delayed') {
        this.arrived.add(t.id);
        dq.arrivals[bin]!++;
        this.truckWait.set(t.id, 0);
      }
      if (waitsForDoor(t)) {
        dq.waitSecs++;
        queued[t.direction]++;
        if (this.truckWait.has(t.id)) this.truckWait.set(t.id, this.truckWait.get(t.id)! + 1);
      } else if (this.truckWait.has(t.id) && (t.status === 'movingToDock' || t.status === 'docking' || isDockedStatus(t))) {
        dq.waits.push(this.truckWait.get(t.id)!);
        this.truckWait.delete(t.id);
      }
      if (t.status === 'approaching' && t.speed <= 0.3 && t.blockedFor >= 0.5) dq.roadSecs++;
    }
    for (const dir of ['inbound', 'outbound'] as const) q[dir].maxQueue = Math.max(q[dir].maxQueue, queued[dir]);
    for (const d of Object.values(s.docks)) {
      if (d.status === 'offline' || d.conveyor === 'fitting') continue;
      if (d.mode === 'any' || d.mode === 'inbound') q.inbound.doorSecs++;
      if (d.mode === 'any' || d.mode === 'outbound') q.outbound.doorSecs++;
    }
    if (s.tick % 3000 === 0) for (const id of [...this.arrived]) if (!s.trucks[id]) {
        this.arrived.delete(id);
        this.truckWait.delete(id);
      }
    // the sorting area
    if (L.sortSlotIds.length) {
      r.sortSlots = L.sortSlotIds.length;
      let taken = 0;
      for (const sid of L.sortSlotIds) {
        const sl = s.slots[sid];
        if (!sl) continue;
        if (sl.palletId || sl.reservedBy) taken++;
        const p = sl.palletId ? s.pallets[sl.palletId] : undefined;
        if (p && !p.sorted) r.unsorted++;
      }
      if (taken >= L.sortSlotIds.length) r.sortFull++;
      r.sorters += sortersOnDuty(s);
    }
    // the job list
    const atDoor: Record<string, number> = {};
    for (const t of Object.values(s.tasks)) {
      if (t.status !== 'active') continue;
      const d = laneOf(s, t);
      if (d) atDoor[d] = (atDoor[d] ?? 0) + 1;
    }
    for (const t of Object.values(s.tasks)) if (t.status === 'pending') r.pending[pendingCause(s, t, atDoor)] = (r.pending[pendingCause(s, t, atDoor)] ?? 0) + 1;
    // the game's own delay record (it resets at midnight)
    if (s.day !== this.lastDay) {
      this.lastDelays = {};
      this.lastLate = 0;
      this.lastDay = s.day;
    }
    const today = s.metrics.delayToday ?? {};
    for (const [k, v] of Object.entries(today)) {
      const d = (v ?? 0) - (this.lastDelays[k as DelayCause] ?? 0);
      if (d > 0) add(r.delays, k as DelayCause, d);
    }
    this.lastDelays = { ...today };
    if (s.metrics.lateToday > this.lastLate) r.late += s.metrics.lateToday - this.lastLate;
    this.lastLate = s.metrics.lateToday;
  }

  private endHold(zone: string, was: { id: string; since: number; job: TaskType | 'none' }, now: number): void {
    this.holders.delete(zone);
    const k = laneKind(zone);
    if (!k || !this.row) return;
    const h = ((this.row.holds[k] ??= {})[was.job] ??= { secs: 0, n: 0 });
    h.secs += now - was.since;
    h.n++;
  }

  /** Close the hour in hand (call once more at the end of the run). */
  close(): void {
    const r = this.row;
    if (!r) return;
    for (const [zone, secs] of Object.entries(this.zoneBusy)) {
      const k = laneKind(zone)!;
      const b = r.busiest[k];
      if (!b || secs > b.secs) r.busiest[k] = { zone, secs };
    }
    this.zoneBusy = {};
    if (r.secs > 0) this.rows.push(r);
    this.row = null;
  }
}
