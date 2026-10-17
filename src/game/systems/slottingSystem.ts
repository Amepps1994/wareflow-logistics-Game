/**
 * SlottingSystem — where put-aways go, and keeping fast movers handy.
 *
 * Strategies (per site, `s.slotting.strategy`):
 * - nearest: the nearest free rack slot, as a simple warehouse would (the
 *   original behaviour, kept exactly).
 * - demand: every outbound pick adds to its product's demand, an exponentially
 *   decaying sum (half-life a few game hours). Products are ranked into
 *   classes: A are the fast movers that together make up half of all picks, B
 *   take the total to 80%, the rest are C. The racks, cheapest handling cost
 *   first, are split into A, B and C zones sized by each class's share of the
 *   stock. A put-away still goes to a nearby free slot, but bent towards its
 *   class zone (a few metres of detour are worth it) and, for fast movers,
 *   towards the ground level. When the floor is quiet an idle forklift
 *   re-slots one misplaced pallet at a time: a fast mover stuck at the back is
 *   brought forward, a slow mover hogging prime space is moved back.
 * - grouped: next to pallets of the same product (same rack face, the same or
 *   a neighbouring bay); otherwise the nearest free slot.
 *
 * Handling cost per slot comes from layout/slotCost.ts. The system also
 * measures "travel per pallet move": metres a forklift drives for each
 * completed unload, put-away, pick or move, which is what good slotting
 * reduces. Re-slot moves happen in idle time and are counted separately.
 */
import type { DemandClass, Forklift, GameState, SlottingState, SlotZone, TaskType } from '../../types/game';
import { SLOTTING } from '../config/balance';
import { demandWeight } from '../config/sites';
import type { SiteLayout } from '../layout/siteLayout';
import { slotCosts } from '../layout/slotCost';
import type { SimContext } from '../simulation/context';
import { findStorageSlot, slotAccepts, slotFree } from '../simulation/helpers';
import { createTask } from '../entities/factories';
import { cancelTask, forkliftAvailable } from './taskSystem';
import { officeEffects } from './officeEffects';

/** Forklift jobs counted in the travel-per-move metric. */
const MEASURED: ReadonlySet<TaskType> = new Set<TaskType>(['unload', 'putaway', 'pick', 'move']);
/** Jobs that mean the floor is busy (no re-slotting then). */
const REAL_WORK: ReadonlySet<TaskType> = new Set<TaskType>(['unload', 'putaway', 'pick', 'load']);

export function emptySlotting(day = 1): SlottingState {
  return {
    strategy: 'nearest',
    demand: {},
    lastDecayAt: 0,
    seeded: false,
    move: null,
    lastMoveAt: -1e9,
    movesToday: 0,
    reslotTravelToday: 0,
    day,
    trips: {},
  };
}

// ---------------------------------------------------------------------------
// Demand
// ---------------------------------------------------------------------------

/** One completed outbound pick of `sku`. */
export function recordDemand(s: GameState, sku: string): void {
  s.slotting.demand[sku] = (s.slotting.demand[sku] ?? 0) + 1;
}

/** Picks per game hour that a demand value corresponds to (steady state of the decaying sum). */
export function demandPerHour(demand: number): number {
  return (demand * Math.LN2 * 360) / SLOTTING.halfLife;
}

/**
 * Seed demand from the site's customer mix and the stock on the shelves, the
 * way outbound orders choose products, so the classes mean something before
 * the first picks come in.
 */
export function seedDemand(s: GameState, L: SiteLayout): void {
  const pallets: Record<string, number> = {};
  for (const p of Object.values(s.pallets)) {
    if (p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack') pallets[p.sku] = (pallets[p.sku] ?? 0) + 1;
  }
  const weights = s.activeSkus.map((sku) => ({ sku, w: demandWeight(s.siteId, sku) * ((pallets[sku] ?? 0) + 1) }));
  const total = weights.reduce((a, x) => a + x.w, 0);
  for (const { sku, w } of weights) {
    if (total > 0 && s.slotting.demand[sku] === undefined) s.slotting.demand[sku] = Math.round((w / total) * SLOTTING.seedTotal * 100) / 100;
  }
  s.slotting.seeded = true;
}

/**
 * Demand classes for every active product (and any product with demand):
 * sorted by demand, A while the running share before the product is under
 * 50%, B while under 80%, then C. Products nobody orders are C.
 */
export function demandClasses(s: GameState): Record<string, DemandClass> {
  const out: Record<string, DemandClass> = {};
  const skus = new Set([...s.activeSkus, ...Object.keys(s.slotting.demand)]);
  const ranked = [...skus].map((sku) => ({ sku, d: s.slotting.demand[sku] ?? 0 })).sort((a, b) => b.d - a.d || a.sku.localeCompare(b.sku));
  const total = ranked.reduce((a, x) => a + x.d, 0);
  let before = 0;
  for (const { sku, d } of ranked) {
    if (d <= 0 || total <= 0) out[sku] = 'C';
    else {
      const share = before / total;
      out[sku] = share < SLOTTING.aShare ? 'A' : share < SLOTTING.bShare ? 'B' : 'C';
    }
    before += d;
  }
  return out;
}

function decay(s: GameState): void {
  const sl = s.slotting;
  const elapsed = s.time - sl.lastDecayAt;
  if (elapsed < 6) return; // once per game minute is plenty
  const k = Math.pow(0.5, elapsed / SLOTTING.halfLife);
  for (const sku of Object.keys(sl.demand)) {
    const v = sl.demand[sku]! * k;
    if (v < 0.01) delete sl.demand[sku];
    else sl.demand[sku] = v;
  }
  sl.lastDecayAt = s.time;
}

// ---------------------------------------------------------------------------
// Choosing a storage slot
// ---------------------------------------------------------------------------

/** No class zone is smaller than this share of a storage zone. */
const MIN_ZONE_SHARE = 0.12;

/**
 * Metres of extra travel a put-away accepts to keep to its class zone: an A
 * pallet outside the front zone, or a C pallet taking prime space, is worth
 * this much detour (per zone of mismatch). Pallets are never sent across the
 * building just to reach their zone.
 */
export const ZONE_PULL = 4;
/** How much a class minds lifting (metres per rack level): fast movers stay low. */
const LEVEL_COST: Record<DemandClass, number> = { A: 7, B: 5, C: 3 };
const RANK: Record<DemandClass, number> = { A: 0, B: 1, C: 2 };

/**
 * Class zones: each storage zone's rack slots, cheapest first, are divided
 * between A, B and C in proportion to how many pallets of each class are in
 * stock (A at the front, C at the back). Fast movers then cycle through the
 * prime slots while slow movers wait further back.
 */
export function classZones(s: GameState, L: SiteLayout, classes = demandClasses(s)): Record<string, DemandClass> {
  const table = slotCosts(L);
  const out: Record<string, DemandClass> = {};
  for (const zone of ['general', 'cold', 'hazard'] as SlotZone[]) {
    const order = table.order[zone];
    if (!order.length) continue;
    const count: Record<DemandClass, number> = { A: 1, B: 1, C: 1 };
    for (const id of order) {
      const pid = s.slots[id]?.palletId;
      const p = pid ? s.pallets[pid] : undefined;
      if (p) count[classes[p.sku] ?? 'C']++;
    }
    const total = count.A + count.B + count.C;
    const share = (c: DemandClass) => Math.max(MIN_ZONE_SHARE, count[c] / total);
    const norm = share('A') + share('B') + share('C');
    const aEnd = Math.round((order.length * share('A')) / norm);
    const bEnd = aEnd + Math.round((order.length * share('B')) / norm);
    order.forEach((id, i) => (out[id] = i < aEnd ? 'A' : i < bEnd ? 'B' : 'C'));
  }
  return out;
}

/** Detour (m) a pallet of class `cls` accepts to avoid a slot in `zone`. */
export function zoneMismatch(cls: DemandClass, zone: DemandClass): number {
  const d = RANK[zone] - RANK[cls];
  // fast movers pushed back, or slow movers taking the front: both cost; slow movers forward is worse
  return d > 0 ? d * ZONE_PULL : -d * ZONE_PULL * 1.5;
}

/** Free rack slots that can take `sku`. */
function freeEligible(ctx: SimContext, sku: string): string[] {
  const { s, L } = ctx;
  return L.rackSlotIds.filter((id) => slotFree(s, id) && slotAccepts(L.slots[id]!, sku));
}

/**
 * Storage slot for a pallet of `sku` under the site's strategy. `near` is
 * where the forklift will pick the pallet up. A pallet the sorting area has
 * scanned and labelled (`sorted`) carries its class on the label, so it goes
 * by demand even where the strategy is the plain nearest slot.
 */
export function chooseStorageSlot(ctx: SimContext, sku: string, nearX: number, nearZ: number, sorted = false): string | null {
  const { s, L } = ctx;
  const strategy = s.slotting?.strategy ?? 'nearest';
  if (strategy === 'nearest' && !sorted) return findStorageSlot(ctx, sku, nearX, nearZ);
  if (strategy === 'grouped') {
    const g = groupedSlot(ctx, sku, freeEligible(ctx, sku), nearX, nearZ);
    return g ?? findStorageSlot(ctx, sku, nearX, nearZ);
  }
  // demand: the nearest free slot, bent towards the product's class zone and level
  const classes = demandClasses(s);
  const zones = classZones(s, L, classes);
  const cls = classes[sku] ?? 'C';
  let best: string | null = null;
  let bestScore = Infinity;
  for (const id of L.rackSlotIds) {
    if (!slotFree(s, id)) continue;
    const def = L.slots[id]!;
    if (!slotAccepts(def, sku)) continue;
    const score = Math.abs(def.x - nearX) + Math.abs(def.z - nearZ) + def.level * LEVEL_COST[cls] + zoneMismatch(cls, zones[id] ?? 'C');
    if (score < bestScore) {
      bestScore = score;
      best = id;
    }
  }
  return best;
}

/** Rack slots next to `id`: the same face (or cold/hazard group), same or neighbouring bay. */
export function neighbours(L: SiteLayout, id: string): string[] {
  const def = L.slots[id];
  if (!def || def.kind !== 'rack') return [];
  const out: string[] = [];
  for (const other of L.rackSlotIds) {
    if (other === id) continue;
    const o = L.slots[other]!;
    if (o.zone === def.zone && o.group === def.group && Math.abs(o.bay - def.bay) <= 1) out.push(other);
  }
  return out;
}

function groupedSlot(ctx: SimContext, sku: string, free: string[], nearX: number, nearZ: number): string | null {
  const { s, L } = ctx;
  let best: string | null = null;
  let bestScore = -Infinity;
  for (const id of free) {
    let same = 0;
    for (const n of neighbours(L, id)) {
      const pid = s.slots[n]?.palletId;
      if (pid && s.pallets[pid]?.sku === sku) same++;
    }
    if (!same) continue;
    const def = L.slots[id]!;
    const d = Math.abs(def.x - nearX) + Math.abs(def.z - nearZ);
    const score = same * 100 - d - def.level * 5;
    if (score > bestScore) {
      bestScore = score;
      best = id;
    }
  }
  return best;
}

// ---------------------------------------------------------------------------
// Re-slotting (demand strategy only)
// ---------------------------------------------------------------------------

/** Is the floor quiet: no real work queued or running, and a forklift free? */
export function floorQuiet(s: GameState): boolean {
  for (const t of Object.values(s.tasks)) if (REAL_WORK.has(t.type) && (t.status === 'pending' || t.status === 'active')) return false;
  return Object.values(s.forklifts).some((f) => forkliftAvailable(s, f));
}

interface Candidate {
  palletId: string;
  from: string;
  to: string;
  kind: 'forward' | 'back';
  gain: number;
}

/**
 * The most useful single re-slot right now, if any: an A pallet outside the
 * A zone while an A slot is free (brought forward), or a C pallet inside the
 * A zone while a slot further back is free (moved back). Forward moves come
 * first; the biggest handling-cost change wins.
 */
export function findReslot(ctx: SimContext): Candidate | null {
  const { s, L } = ctx;
  const table = slotCosts(L);
  const classes = demandClasses(s);
  const zones = classZones(s, L, classes);
  let best: Candidate | null = null;
  for (const zone of ['general', 'cold', 'hazard'] as SlotZone[]) {
    const order = table.order[zone];
    for (const from of order) {
      const pid = s.slots[from]?.palletId;
      if (!pid || s.slots[from]!.reservedBy) continue;
      const p = s.pallets[pid];
      if (!p || p.taskId || p.shipmentId || p.damaged) continue; // never touch order, moving or damaged pallets
      const cls = classes[p.sku] ?? 'C';
      if (cls === 'A' && zones[from] !== 'A') {
        // the cheapest free A slot
        const to = order.find((id) => zones[id] === 'A' && slotFree(s, id) && slotAccepts(L.slots[id]!, p.sku));
        if (!to) continue;
        const gain = table.cost[from]! - table.cost[to]!;
        if (gain >= SLOTTING.reslotMinGain && (!best || best.kind === 'back' || gain > best.gain)) best = { palletId: pid, from, to, kind: 'forward', gain };
      } else if (cls === 'C' && zones[from] === 'A' && (!best || best.kind === 'back')) {
        // the cheapest free C slot (or B, if the back is full)
        const to =
          order.find((id) => zones[id] === 'C' && slotFree(s, id) && slotAccepts(L.slots[id]!, p.sku)) ??
          order.find((id) => zones[id] === 'B' && slotFree(s, id) && slotAccepts(L.slots[id]!, p.sku));
        if (!to) continue;
        const gain = table.cost[to]! - table.cost[from]!;
        if (gain >= SLOTTING.reslotMinGain && (!best || gain > best.gain)) best = { palletId: pid, from, to, kind: 'back', gain };
      }
    }
  }
  return best;
}

function reslot(ctx: SimContext): void {
  const { s } = ctx;
  const sl = s.slotting;
  // follow the move in progress
  if (sl.move) {
    const task = s.tasks[sl.move.taskId];
    const p = s.pallets[sl.move.palletId];
    if (!task) {
      if (p && p.loc.kind === 'slot' && p.loc.slotId === sl.move.to) sl.movesToday++;
      sl.move = null;
      sl.lastMoveAt = s.time;
      return;
    }
    // real work turned up before a forklift took the job, or the destination was taken: drop it
    const st = s.slots[sl.move.to];
    if (task.status === 'pending' && (!floorQuiet(s) || !st || st.palletId || (st.reservedBy && st.reservedBy !== task.id) || sl.strategy !== 'demand')) {
      cancelTask(s, task);
      sl.move = null;
      sl.lastMoveAt = s.time;
    }
    return;
  }
  if (sl.strategy !== 'demand') return;
  // logistics coordinators keep the pick face replenished: fast movers brought forward sooner
  if (s.time - sl.lastMoveAt < SLOTTING.reslotCooldown * officeEffects(s).replenish) return;
  if (!floorQuiet(s)) return;
  const c = findReslot(ctx);
  if (!c) return;
  const task = createTask(s, 'move', { kind: 'slot', slotId: c.from }, { kind: 'slot', slotId: c.to }, {
    palletId: c.palletId,
    destSlot: c.to,
    priority: SLOTTING.reslotPriority,
  });
  s.slots[c.to]!.reservedBy = task.id; // hold the space so a put-away can't take it first
  sl.move = { taskId: task.id, palletId: c.palletId, from: c.from, to: c.to, kind: c.kind };
}

/** Is this task the re-slot move? (for panels and labels) */
export function isReslotTask(s: GameState, taskId: string | null): boolean {
  return !!taskId && s.slotting?.move?.taskId === taskId;
}

// ---------------------------------------------------------------------------
// Travel per pallet move
// ---------------------------------------------------------------------------

/** Start measuring a forklift job (called when a forklift takes it). */
export function noteTripStart(s: GameState, f: Forklift, taskId: string, type: TaskType): void {
  if (!MEASURED.has(type)) return;
  s.slotting.trips[taskId] = { forkliftId: f.id, type, odo: f.distanceToday, moves: f.movesToday, day: s.day };
}

function trackTrips(s: GameState): void {
  const sl = s.slotting;
  // jobs started by player orders (dispatched jobs are noted when they start)
  for (const f of Object.values(s.forklifts)) {
    const task = f.taskId ? s.tasks[f.taskId] : undefined;
    if (task && task.status === 'active' && task.forkliftId === f.id && !sl.trips[task.id] && MEASURED.has(task.type)) noteTripStart(s, f, task.id, task.type);
  }
  for (const [id, trip] of Object.entries(sl.trips)) {
    const task = s.tasks[id];
    if (task && task.status === 'active' && task.forkliftId === trip.forkliftId) continue;
    delete sl.trips[id];
    if (task) continue; // put back in the queue: measured afresh when someone takes it
    const f = s.forklifts[trip.forkliftId];
    if (!f || trip.day !== s.day || f.movesToday <= trip.moves) continue; // cancelled, or across midnight
    const metres = Math.max(0, f.distanceToday - trip.odo);
    if (sl.move?.taskId === id) {
      // re-slots use idle time; they are reported on their own, not in the per-move figure
      sl.reslotTravelToday += metres;
      continue;
    }
    s.metrics.travelToday += metres;
    s.metrics.travelMovesToday++;
  }
}

/** Metres per completed pallet move today (null before the first move). */
export function travelPerMove(s: GameState): { today: number | null; yesterday: number | null } {
  const m = s.metrics;
  return {
    today: m.travelMovesToday ? m.travelToday / m.travelMovesToday : null,
    yesterday: m.travelMovesYesterday ? m.travelYesterday / m.travelMovesYesterday : null,
  };
}

// ---------------------------------------------------------------------------

export function slottingSystem(ctx: SimContext): void {
  const { s, L } = ctx;
  s.slotting ??= emptySlotting(s.day);
  if (!s.slotting.seeded) seedDemand(s, L);
  decay(s);
  trackTrips(s);
  if (s.tick % 15 === 0) reslot(ctx);
}
