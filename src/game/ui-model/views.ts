/**
 * View models for HUD panels: plain data derived from GameState. Components
 * call these through `useSim(...)` so they only re-render when a value changes.
 */
import type { ContractOffer, DelayCause, EntityRef, GameState, ReputationCause, Shipment, Truck, UpgradeId, StaffMember } from '../../types/game';
import { PRODUCTS, product } from '../../data/products';
import { carrier } from '../../data/carriers';
import { forkliftWait, laneTitle } from './waiting';
import { dockName, getLayout } from '../layout/siteLayout';
import { computeInventory, dockRepairing, inboundFor, inventoryAccuracy, isOnSite, leaveBy, sortLaneCounts, stockOnHand, storageCounts } from '../simulation/helpers';
import { average, dockUtilization, forkliftUtilization, onTimeRate, throughputPerHour } from '../systems/metricsSystem';
import { checkerAt, clerksAtGate, dockNeedsChecker, parkedOnRoad, sortersOnDuty, uncrewedForklifts } from '../systems/staffSystem';
import { truckProgress } from '../systems/truckSystem';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_STEP } from '../config/tutorial';
import { clockString, gameMinutes, fmtDuration, fmtMoney, isSet, plural } from '../../utils/format';
import { canBuyUpgrade, siteDef } from '../config/sites';
import { DOCK_REPAIR } from '../config/balance';
import { SAFETY } from '../config/safety';
import { siteSafety } from '../systems/safetySystem';
import { SLA } from '../config/contracts';
import { collecting, inStarterTerm, onTimeShare } from '../systems/contractSystem';
import { fleetCongestion, shipmentDelayText, shipmentLostText } from './delays';
import {
  FORKLIFT_STATUS_TONE,
  TRUCK_STATUS_LABEL,
  TRUCK_STATUS_TONE,
  dockActivity,
  forkliftActivity,
  forkliftStatusLabel,
  onItsWay,
  runningLate,
  shipmentClock,
  shipmentStatusText,
  shipmentTone,
  type Tone,
} from './describe';
import { conveyorDockFor } from '../systems/conveyorSystem';
import { capacityForecast } from '../systems/capacityForecast';
import { bunchedArrivals } from './schedule';
import { inService } from '../systems/maintenance';
import { LIMIT_LABEL, capacityView, conveyorDoorTip, offerCapacity, spareConveyorDock } from './capacity';
import { remaining } from './contracts';
import { CONVEYOR } from '../layout/conveyors';

export interface Kpis {
  stock: number;
  stockDelta: number;
  stockPallets: number;
  trucksOnSite: number;
  trucksActive: number;
  trucksWaiting: number;
  onTime: number;
  onTimeDelta: number;
  activeShipments: number;
  inboundShipments: number;
  outboundShipments: number;
  late: number;
}

export function kpis(s: GameState): Kpis {
  const L = getLayout(s);
  const stock = stockOnHand(s, L);
  let pallets = 0;
  for (const p of Object.values(s.pallets)) if (p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack') pallets++;
  let onSite = 0;
  let waiting = 0;
  for (const t of Object.values(s.trucks)) {
    if (!isOnSite(t)) continue;
    onSite++;
    if (t.status === 'waitingAtGate' || t.status === 'queued' || t.status === 'waiting') waiting++;
  }
  let active = 0;
  let inbound = 0;
  let outbound = 0;
  let late = 0;
  for (const sh of Object.values(s.shipments)) {
    if (sh.status === 'delivered' || sh.status === 'cancelled') continue;
    active++;
    if (sh.type === 'inbound') inbound++;
    else outbound++;
    if (runningLate(s, sh)) late++;
  }
  const rate = onTimeRate(s) * 100;
  return {
    stock,
    stockDelta: stock - s.metrics.stockAtDayStart,
    stockPallets: pallets,
    trucksOnSite: onSite,
    trucksActive: onSite - waiting,
    trucksWaiting: waiting,
    onTime: Math.round(rate * 10) / 10,
    onTimeDelta: Math.round((rate - s.metrics.onTimeAtDayStart * 100) * 10) / 10,
    activeShipments: active,
    inboundShipments: inbound,
    outboundShipments: outbound,
    late,
  };
}

export interface WarehouseSummary {
  status: string;
  statusTone: Tone;
  docked: number;
  arriving: number;
  staged: number;
  docksBusy: number;
  docksTotal: number;
  docksOffline: number;
  stallsUsed: number;
  stallsTotal: number;
  outboundToday: number;
  inboundToday: number;
  putawayToday: number;
  used: number;
  capacity: number;
  utilization: number;
  stockUnits: number;
  /** The cold room and hazard cage, positions taken or spoken for (capacity 0 where the site has none). */
  coldUsed: number;
  coldCapacity: number;
  hazardUsed: number;
  hazardCapacity: number;
}

const ZONE_LABEL = { cold: 'Cold room', hazard: 'Hazard cage' } as const;
const ZONE_GOODS = { cold: 'frozen', hazard: 'hazardous' } as const;

/**
 * A special zone (cold room, hazard cage): how full it is and how many of its
 * pallets are stuck because it has no room. The general racks' numbers never
 * show this, so the Overview would otherwise say "Operational" at 11%.
 */
function zoneState(s: GameState, L: ReturnType<typeof getLayout>, zone: 'cold' | 'hazard'): { taken: number; capacity: number; full: boolean; waiting: number } {
  const c = storageCounts(s, L, zone);
  const taken = c.used + c.reserved;
  let waiting = 0;
  if (c.capacity) {
    for (const k of Object.values(s.tasks)) {
      if (k.status !== 'pending' || !k.palletId || !/storage full/i.test(k.blockedReason)) continue;
      const p = s.pallets[k.palletId];
      if (p && product(p.sku).storage === zone) waiting++;
    }
  }
  return { taken, capacity: c.capacity, full: c.capacity > 0 && taken >= c.capacity, waiting };
}

export function warehouseSummary(s: GameState): WarehouseSummary {
  const L = getLayout(s);
  const c = storageCounts(s, L);
  const cold = zoneState(s, L, 'cold');
  const hazard = zoneState(s, L, 'hazard');
  let docked = 0;
  let arriving = 0;
  for (const t of Object.values(s.trucks)) {
    if (t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting') docked++;
    if (t.status === 'approaching' || t.status === 'waitingAtGate' || t.status === 'movingToDock' || t.status === 'docking') arriving++;
  }
  const docks = Object.values(s.docks);
  const busy = docks.filter((d) => d.truckId).length;
  const offline = docks.filter((d) => d.status === 'offline').length;
  const stallsUsed = s.stalls.filter(Boolean).length;
  const util = c.capacity ? c.used / c.capacity : 0;
  const waiting = Object.values(s.trucks).filter((t) => isOnSite(t) && (t.status === 'waitingAtGate' || t.status === 'queued')).length;
  let status = 'Operational';
  let tone: Tone = 'good';
  if (util >= 0.99) {
    status = 'Storage full';
    tone = 'bad';
  } else if (cold.full && cold.waiting) {
    status = 'Cold room full';
    tone = 'bad';
  } else if (hazard.full && hazard.waiting) {
    status = 'Hazard cage full';
    tone = 'bad';
  } else if (offline > 0) {
    status = 'Dock offline';
    tone = 'warn';
  } else if (util >= 0.9) {
    status = 'Nearly full';
    tone = 'warn';
  } else if (cold.full || hazard.full) {
    status = cold.full ? 'Cold room full' : 'Hazard cage full';
    tone = 'warn';
  } else if (waiting >= 4) {
    status = 'Congested';
    tone = 'warn';
  }
  return {
    status,
    statusTone: tone,
    docked,
    arriving,
    staged: stallsUsed,
    docksBusy: busy,
    docksTotal: docks.length,
    docksOffline: offline,
    stallsUsed,
    stallsTotal: s.stalls.length,
    outboundToday: s.metrics.outboundTrucksToday,
    inboundToday: s.metrics.inboundTrucksToday,
    putawayToday: s.metrics.putawayToday,
    used: c.used,
    capacity: c.capacity,
    utilization: util,
    stockUnits: stockOnHand(s, L),
    coldUsed: cold.taken,
    coldCapacity: cold.capacity,
    hazardUsed: hazard.taken,
    hazardCapacity: hazard.capacity,
  };
}

export interface InventoryRow {
  sku: string;
  name: string;
  qty: number;
  pallets: number;
  incoming: number;
  staged: number;
  reserved: number;
  status: string;
  tone: Tone;
  storage: string;
  /** A current client orders it, so it can be reordered. */
  active: boolean;
  /** Stock nobody orders any more: whether its collection is booked yet ('' for a product a client orders). */
  note: string;
}

export function inventoryRows(s: GameState): InventoryRow[] {
  const L = getLayout(s);
  const inv = computeInventory(s, L);
  const rows: InventoryRow[] = [];
  const collected = new Set(Object.values(s.shipments).flatMap((sh) => (collecting(sh) ? sh.lines.map((l) => l.sku) : [])));
  for (const p of PRODUCTS) {
    const e = inv[p.sku];
    if (!e) continue;
    const active = s.activeSkus.includes(p.sku);
    if (!active && e.quantity === 0 && e.incoming === 0) continue;
    const low = e.quantity < p.reorderThreshold;
    let status = e.quantity === 0 ? 'Out of stock' : low ? 'Low stock' : 'In stock';
    let tone: Tone = e.quantity === 0 ? 'bad' : low ? 'warn' : 'good';
    if (!active) {
      // stock left from a client who has gone: nobody orders it and a reorder would be refused
      status = 'No client';
      tone = 'neutral';
    } else if (low && (inboundFor(s, p.sku) || e.quantity + e.incoming >= p.reorderThreshold)) {
      // a truck already brings some (the reorder command refuses a second one while it is on the way), or
      // pallets already unloaded into the staging lanes cover the shortfall: a red "reorder" here would be a dead click
      status = 'Arriving';
      tone = 'info';
    }
    rows.push({
      sku: p.sku,
      name: p.name,
      qty: e.quantity,
      pallets: e.pallets,
      incoming: e.incoming,
      staged: e.staged,
      reserved: e.reserved,
      status,
      tone,
      storage: p.storage,
      active,
      // the client who stocked it collects it (contractSystem)
      note: active ? '' : collected.has(p.sku) ? 'Collection booked' : 'Awaiting collection',
    });
  }
  return rows;
}

export interface ForkliftRow {
  id: string;
  status: string;
  tone: Tone;
  activity: string;
  battery: number;
  efficiency: number;
  operator: string;
}

export function forkliftRows(s: GameState): ForkliftRow[] {
  const L = getLayout(s);
  return Object.values(s.forklifts)
    .sort((a, b) => a.id.localeCompare(b.id))
    .map((f) => ({
      id: f.id,
      status: forkliftStatusLabel(s, f),
      tone: FORKLIFT_STATUS_TONE[f.status],
      activity: forkliftActivity(s, f, L),
      battery: Math.round(f.battery),
      efficiency: Math.round(f.efficiency * 100),
      operator: f.operator,
    }));
}

/** "Dock 2", or at a hub's north wall "Inbound door 1": the door's name wherever a view names it, from its own record. */
export function doorName(s: GameState, dockId: string | null | undefined): string {
  if (!dockId) return '';
  const d = s.docks[dockId];
  return d ? dockName(d) : `Dock ${dockId.slice(1)}`;
}

export interface DockRow {
  id: string;
  number: number;
  /** "Dock 2", "Inbound door 1". */
  name: string;
  label: string;
  tone: Tone;
  progress: number | null;
  truckId: string | null;
  carrier: string;
  queue: number;
  mode: string;
  cargo: string;
}

export function dockRows(s: GameState): DockRow[] {
  return Object.values(s.docks)
    .sort((a, b) => a.number - b.number)
    .map((d) => {
      const a = dockActivity(s, d.id);
      const t = a.truck;
      const sh = t ? s.shipments[t.shipmentId] : undefined;
      return {
        id: d.id,
        number: d.number,
        name: dockName(d),
        label: a.label,
        tone: a.tone,
        progress: a.progress === null ? null : Math.round(a.progress * 100) / 100,
        truckId: t?.id ?? null,
        carrier: t ? carrier(t.carrierId).name : '',
        queue: d.queue.length,
        mode: d.mode,
        cargo: t && sh ? (t.direction === 'inbound' ? `${sh.totalPallets - t.cargo.length}/${sh.totalPallets}` : `${t.cargo.length}/${sh.totalPallets}`) : '',
      };
    });
}

export interface TruckRow {
  id: string;
  carrier: string;
  status: string;
  tone: Tone;
  where: string;
  direction: 'inbound' | 'outbound';
  progress: number | null;
  eta: string;
  sort: number;
}

const STATUS_ORDER: Record<string, number> = {
  loading: 0,
  unloading: 0,
  waiting: 1,
  docking: 2,
  movingToDock: 3,
  waitingAtGate: 4,
  queued: 5,
  approaching: 6,
  leaving: 7,
  scheduled: 8,
  delayed: 8,
  inTransit: 9,
  completed: 10,
};

export function truckRows(s: GameState): TruckRow[] {
  const rows: TruckRow[] = [];
  for (const t of Object.values(s.trucks)) {
    if (t.status === 'inTransit' && !t.spawned) continue;
    const dock = doorName(s, t.assignedDock);
    let where: string;
    let eta = '';
    switch (t.status) {
      case 'scheduled':
      case 'delayed':
        where = `To ${siteDef(s.siteId).short}`;
        eta = `${Math.max(0, Math.round(gameMinutes(t.eta - s.time)))} min`;
        break;
      case 'approaching':
        where = 'On the road';
        eta = 'arriving';
        break;
      case 'waitingAtGate':
        where = 'At the gate';
        eta = waitText(s, t);
        break;
      case 'queued':
        where = t.stall !== null ? `Staging bay ${t.stall + 1}` : t.goal.kind === 'dock' ? 'North dock lane' : 'To staging';
        eta = waitText(s, t);
        break;
      case 'leaving':
        where = t.direction === 'outbound' ? `To ${t.destination}` : 'To exit gate';
        break;
      case 'inTransit':
        where = `To ${t.destination}`;
        break;
      default:
        where = dock || '—';
    }
    const docked = t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting';
    rows.push({
      id: t.id,
      carrier: carrier(t.carrierId).name,
      status: t.status === 'scheduled' ? 'En route' : TRUCK_STATUS_LABEL[t.status],
      tone: TRUCK_STATUS_TONE[t.status],
      where,
      direction: t.direction,
      progress: docked ? Math.round(truckProgress({ s }, t) * 100) / 100 : null,
      eta,
      sort: (STATUS_ORDER[t.status] ?? 9) * 1e6 + t.eta,
    });
  }
  return rows.sort((a, b) => a.sort - b.sort);
}

function waitText(s: GameState, t: Truck): string {
  const since = isSet(t.waitStartAt) ? t.waitStartAt : t.statusSince;
  return `waiting ${fmtDuration(gameMinutes(s.time - since))}`;
}

export interface TimelineStep {
  key: string;
  label: string;
  time: string;
  state: 'done' | 'current' | 'pending';
  /** What the step is, in the logistics flow's words (the timeline's tooltip). */
  hint: string;
}

/** What each step of the inbound and outbound flows is (the steps of image 2 of the brief). */
const STEP_HINT: Record<string, string> = {
  'in:order': 'Purchasing and sourcing: the client ordered the goods from its supplier',
  'in:recorded': 'Recording and receipts: the purchase order, invoice and receipt are on record',
  'in:notice': 'Real-time information: the supplier sent word that the goods have shipped',
  'in:arrived': 'Load arrival: the truck reached the gate',
  'in:received': 'Receiving: unloaded, checked and sent to storage',
  'out:order': 'Customer order: the customer placed the order',
  'out:processed': 'Order processing: the order was checked and its stock allocated',
  'out:replenished': 'Replenishment: every pallet of it is in stock and on hand to pick',
  'out:picked': 'Picking: forklifts picked it to the staging lane at its door',
  'out:loaded': 'Packing, staging and loading: packed, staged and loaded onto the truck',
  'out:shipped': 'Shipping and documenting: the truck left and the customer has the paperwork',
  'out:delivered': 'Delivered at the customer',
};

export interface TrackingView {
  id: string;
  /** Code of the site the shipment belongs to (WH-01…). */
  siteCode: string;
  type: 'inbound' | 'outbound';
  status: string;
  tone: Tone;
  route: string;
  truckId: string | null;
  carrier: string;
  steps: TimelineStep[];
  detail: string;
  priority: string;
  pallets: string;
  late: boolean;
  /** Time lost and its main causes, or ''. */
  lost: string;
  /** Time lost in all ("31 min"), or ''. */
  lostTotal: string;
}

/**
 * The shipment's steps, as the logistics flow runs them (image 2 of the brief, ShipmentSteps):
 * - inbound: Purchase order → Recorded (order, invoice and receipt) → Shipped (the supplier's notice) → Arrival →
 *   Receiving (off the truck, checked, on to storage);
 * - outbound: Customer order → Processed (checked, stock allocated) → Replenished (all of it in stock) → Picked →
 *   Packed and loaded → Shipped (with its documents and tracking) → Delivered at the customer.
 * A step that a later one has passed counts as done even without a time (a shipment from before the step was kept).
 */
export function trackingView(s: GameState, sh: Shipment): TrackingView {
  const t = (x: number | null | undefined) => (x === null || x === undefined ? '' : clockString(x));
  const st = sh.steps;
  const cur = sh.status;
  const truck = sh.truckId ? s.trucks[sh.truckId] : undefined;
  const clock = shipmentClock(s, sh);
  const at = (prefix: string, x: number) => `${prefix} ${clockString(x)}`;
  const step = (key: string, label: string, time: string, done: boolean): TimelineStep => ({
    key,
    label,
    time,
    state: done ? 'done' : 'pending',
    hint: STEP_HINT[`${sh.type === 'inbound' ? 'in' : 'out'}:${key}`] ?? '',
  });
  let steps: TimelineStep[];
  if (sh.type === 'inbound') {
    // where it is once it has arrived: at the gate, in the yard, at its door
    const arrivedAt = st.arrived ?? (truck && isSet(truck.gateInAt) ? truck.gateInAt : null);
    const arrivedLabel =
      arrivedAt === null
        ? 'Arrival'
        : truck?.status === 'waitingAtGate'
          ? 'At the gate'
          : truck && (truck.status === 'queued' || truck.status === 'movingToDock' || truck.status === 'docking')
            ? 'In the yard'
            : 'Arrived';
    const arrivedTime = arrivedAt !== null ? t(arrivedAt) : cur === 'cancelled' ? '' : at('ETA', Math.max(s.time, truck?.eta ?? sh.eta));
    const conveyor = !!truck?.assignedDock && s.docks[truck.assignedDock]?.conveyor === 'fitted';
    const receivedLabel =
      cur === 'unloading' ? `${conveyor ? 'On the belt' : 'Unloading'} ${sh.picked}/${sh.totalPallets}` : cur === 'delivered' ? 'Received' : cur === 'cancelled' ? 'Turned away' : 'Receiving';
    const receivedTime =
      st.delivered !== null ? t(st.delivered) : cur === 'cancelled' ? '' : cur === 'unloading' && truck && isSet(truck.dockedAt) ? at('since', truck.dockedAt) : at('by', sh.deadline);
    steps = [
      step('order', 'Ordered', t(st.confirmed), true),
      step('recorded', 'Recorded', t(st.recorded), (st.recorded ?? null) !== null),
      step('notice', sh.advised ? 'Booked in' : 'Shipped', t(st.transit), st.transit !== null),
      step('arrived', arrivedLabel, arrivedTime, arrivedAt !== null),
      step('received', receivedLabel, receivedTime, st.delivered !== null),
    ];
  } else {
    const loadedLabel = cur === 'loading' || (cur === 'picked' && sh.loaded > 0) ? `Loading ${sh.loaded}/${sh.totalPallets}` : 'Loaded';
    const pickedLabel = st.picked === null && sh.released ? `Picking ${Math.min(sh.picked, sh.totalPallets)}/${sh.totalPallets}` : 'Picked';
    const replenishedLabel = (st.replenished ?? null) === null && sh.released && sh.short > 0 ? `${sh.short} short` : 'In stock';
    // an outbound load still at the site has its leave-by and due times to go by: an ETA from the time now would leave
    // out the loading and the drive out of the yard still to come. Once on its way, its ETA is the one it is judged by.
    // One turned away has no times to come (its ETA would be the time now).
    let deliverTime: string;
    if (cur === 'cancelled') deliverTime = '';
    else deliverTime = clock.eta !== null ? at('ETA', clock.eta) : sh.collection ? '' : at('due', sh.deadline);
    const loadedTime = !sh.collection && cur !== 'cancelled' ? at('by', leaveBy(sh)) : '';
    steps = [
      step('order', 'Ordered', t(st.confirmed), true),
      step('processed', 'Processed', t(st.processed), (st.processed ?? null) !== null || sh.released),
      step('replenished', replenishedLabel, t(st.replenished), (st.replenished ?? null) !== null),
      step('picked', pickedLabel, t(st.picked), st.picked !== null),
      step('loaded', loadedLabel, st.loaded !== null ? t(st.loaded) : loadedTime, st.loaded !== null),
      step('shipped', sh.tracking ? 'Tracked' : 'Shipped', t(st.transit), st.transit !== null),
      step('delivered', cur === 'cancelled' ? 'Cancelled' : 'Delivered', st.delivered !== null ? t(st.delivered) : deliverTime, st.delivered !== null),
    ];
  }
  // a step a later one has passed is done, with or without its own time
  for (let i = steps.length - 1, later = false; i >= 0; i--) {
    if (later && steps[i]!.state !== 'done') steps[i]!.state = 'done';
    if (steps[i]!.state === 'done') later = true;
  }
  // the first step not yet done is the one in progress
  if (sh.status !== 'delivered' && sh.status !== 'cancelled') {
    const first = steps.findIndex((x) => x.state === 'pending');
    if (first >= 0) steps[first]!.state = 'current';
  }
  let detail: string;
  if (sh.status === 'delivered') detail = `Delivered ${clockString(st.delivered ?? s.time)}${sh.late ? ' (late)' : ''}`;
  else if (sh.status === 'cancelled') detail = 'Cancelled';
  else {
    const away = onItsWay(s, sh);
    const where = sh.dockId ?? sh.plannedDock;
    const dockText = away ? '' : truck?.assignedDock ? doorName(s, truck.assignedDock) : where ? doorName(s, where) : '';
    // an outbound load at the site counts down to when it must leave, not to delivery at the customer; once on its
    // way, to delivery, labelled so the countdown does not seem to jump at pull-out. A collection has no deadline.
    const when = sh.collection ? 'no deadline' : clock.due ? `leave by ${clock.text}` : away ? `due ${clock.text}` : clock.countdown;
    detail = [dockText, when].filter(Boolean).join(' · ');
  }
  return {
    id: sh.id,
    type: sh.type,
    status: shipmentStatusText(sh, s),
    tone: shipmentTone(sh, s),
    route: sh.type === 'inbound' ? `${sh.origin} → ${siteDef(s.siteId).short}` : `${siteDef(s.siteId).short} → ${sh.destination}`,
    siteCode: siteDef(s.siteId).code,
    truckId: sh.truckId,
    carrier: carrier(sh.carrierId).name,
    steps,
    detail,
    priority: sh.priority,
    pallets: `${sh.type === 'inbound' ? sh.picked : sh.loaded}/${sh.totalPallets} pallets`,
    late: runningLate(s, sh),
    lost: shipmentDelayText(sh),
    lostTotal: shipmentLostText(sh),
  };
}

export interface PerfView {
  onTime: number;
  turnaround: number;
  dockUtil: number;
  accuracy: number;
  warehouseUtil: number;
  forkliftUtil: number;
  avgWait: number;
  completed: number;
  late: number;
  revenueToday: number;
  costsToday: number;
  /** Staff wages booked today (part of costsToday). */
  wagesToday: number;
  /** One-off fees, repairs and training paid today (part of costsToday): the rest is running costs. */
  feesToday: number;
  penaltiesToday: number;
  throughput: number;
  reputation: number;
  /** Dock-to-stock: game minutes from a delivery's arrival at the gate to its last pallet stocked (recent average; null before one). */
  dockToStock: number | null;
  /** Perfect orders today (on time, in full, undamaged) as a share of those finished, or null with none finished yet. */
  perfectRate: number | null;
  /** Pallet moves today (forklift moves, conveyed and sorted) per hour of labour on site (null before anyone has worked). */
  movesPerLabourHour: number | null;
  /** Sorted cages and pallets sent straight to an order from the sort lanes today. */
  crossDocked: number;
}

export function perfView(s: GameState): PerfView {
  const m = s.metrics;
  const moves = Object.values(s.forklifts).reduce((a, f) => a + f.movesToday, 0) + (m.conveyedToday ?? 0) + (m.sortedToday ?? 0);
  const hours = s.staffing.hoursToday ?? 0;
  const L = getLayout(s);
  const c = storageCounts(s, L);
  return {
    onTime: Math.round(onTimeRate(s) * 1000) / 10,
    turnaround: Math.round(average(s.metrics.turnaroundSamples)),
    dockUtil: Math.round(dockUtilization(s) * 100),
    accuracy: Math.round(inventoryAccuracy(s) * 10) / 10,
    warehouseUtil: c.capacity ? Math.round((c.used / c.capacity) * 100) : 0,
    forkliftUtil: Math.round(forkliftUtilization(s) * 100),
    avgWait: Math.round(average(s.metrics.waitSamples)),
    completed: s.metrics.completedToday,
    late: s.metrics.lateToday,
    revenueToday: Math.round(s.economy.revenueToday),
    costsToday: Math.round(s.economy.costsToday),
    // the wages on the books, not those still accruing, so the running costs left over never go down as the clock runs
    wagesToday: Math.round(s.economy.wagesPaidToday),
    feesToday: Math.round(s.economy.feesToday),
    penaltiesToday: Math.round(s.economy.penaltiesToday),
    throughput: throughputPerHour(s),
    reputation: Math.round(s.reputation),
    dockToStock: m.dockToStockSamples?.length ? Math.round(average(m.dockToStockSamples)) : null,
    perfectRate: m.completedToday ? Math.round(((m.perfectToday ?? 0) / m.completedToday) * 100) : null,
    movesPerLabourHour: hours >= 0.25 ? Math.round((moves / hours) * 10) / 10 : null,
    crossDocked: m.crossDockedToday ?? 0,
  };
}

export interface TripSummary {
  shipmentId: string;
  inbound: boolean;
  /** Where the load came from and went to. */
  from: string;
  to: string;
  /** Pallets that came off (inbound) or went on (outbound), of the load. */
  moved: number;
  total: number;
  /** How it ended, in a few words, and its tone. */
  outcome: string;
  tone: Tone;
  /** Paid and charged for it (0 until an order is delivered). */
  earned: number;
  charged: number;
  /** Time it lost and why ('' when none). */
  lost: string;
}

/**
 * What became of a truck that has left the site, from its shipment (the yard keeps the last ones done for a while):
 * where the load came from and went, what it carried, whether it made its deadline and what it earned. Null once the
 * shipment has gone too.
 */
export function tripSummary(s: GameState, truckId: string): TripSummary | null {
  const sh = Object.values(s.shipments).find((x) => x.truckId === truckId);
  if (!sh) return null;
  const inbound = sh.type === 'inbound';
  const moved = inbound ? sh.picked : sh.loaded;
  const part = moved < sh.totalPallets;
  let outcome: string;
  let tone: Tone;
  if (sh.status === 'cancelled') [outcome, tone] = [inbound ? 'Turned away at the gate' : 'Order called off', 'bad'];
  else if (sh.status !== 'delivered') [outcome, tone] = [`On its way · due at ${sh.destination} ${clockString(sh.deadline)}`, 'info'];
  else if (sh.collection) [outcome, tone] = ['Collected by the client', 'neutral'];
  else if (sh.late) [outcome, tone] = [`Delivered ${Math.round(gameMinutes((sh.steps.delivered ?? sh.deadline) - sh.deadline))} min late`, 'bad'];
  else if (part) [outcome, tone] = [inbound ? 'Part unloaded, the rest sent back' : 'Delivered on time, short of the order', 'warn'];
  else [outcome, tone] = ['Delivered on time', 'good'];
  return {
    shipmentId: sh.id,
    inbound,
    from: inbound ? sh.origin : s.siteName,
    to: inbound ? s.siteName : sh.destination,
    moved,
    total: sh.totalPallets,
    outcome,
    tone,
    earned: sh.revenueEarned,
    charged: sh.penaltyCharged,
    lost: shipmentDelayText(sh),
  };
}

/** What each cause of a reputation change is called on the Performance tab. */
export const REPUTATION_CAUSE_LABEL: Record<ReputationCause, string> = {
  safety: 'Accidents on the floor',
  onTime: 'Shipments on time',
  late: 'Late shipments',
  short: 'Loads short of the order',
  road: 'Trucks queued on the road',
  damaged: 'Damaged goods shipped',
  declined: 'Rush orders declined',
  clients: 'Clients lost',
  refused: 'Trucks turned away',
};

/** What moved reputation today at this site, biggest first (changes under 0.1 left out), rounded to tenths. */
export function reputationToday(s: GameState): { cause: ReputationCause; label: string; change: number }[] {
  return (Object.entries(s.metrics.repToday ?? {}) as [ReputationCause, number][])
    .map(([cause, n]) => ({ cause, label: REPUTATION_CAUSE_LABEL[cause], change: Math.round(n * 10) / 10 }))
    .filter((r) => Math.abs(r.change) >= 0.1)
    .sort((a, b) => Math.abs(b.change) - Math.abs(a.change));
}

/**
 * Shipments worth showing in pickers: active first, then the six most recently
 * finished. `keep` (the tracked shipment) stays listed once it is older than
 * those, so the tracker's counter and arrows always have it to work from.
 */
export function shipmentList(s: GameState, keep: string | null = null): { id: string; label: string; tone: Tone; type: 'inbound' | 'outbound' }[] {
  const active = activeShipments(s);
  const done = Object.values(s.shipments)
    .filter((x) => x.status === 'delivered' || x.status === 'cancelled')
    .sort((a, b) => finishedAt(b) - finishedAt(a))
    .filter((x, i) => i < 6 || x.id === keep);
  return [...active, ...done].map((x) => ({
    id: x.id,
    label: `${x.id} · ${x.type === 'inbound' ? `from ${x.origin}` : `to ${x.destination}`}`,
    tone: shipmentTone(x, s),
    type: x.type,
  }));
}

/** Shipments under way (not delivered or turned away), the one expected first first. */
function activeShipments(s: GameState): Shipment[] {
  return Object.values(s.shipments)
    .filter((x) => x.status !== 'delivered' && x.status !== 'cancelled')
    .sort((a, b) => a.eta - b.eta);
}

// a cancelled shipment has no delivered time; its ETA is close to when it was turned away
const finishedAt = (x: Shipment) => x.steps.delivered ?? x.eta;

/** Game minutes a finished shipment the player did not pick stays on the tracker before it moves on. */
export const TRACK_LINGER_MINUTES = 5;

/**
 * Where the tracker moves on to from shipment `id` when the player did not pick it: once it has been delivered or
 * turned away for TRACK_LINGER_MINUTES, the shipment under way expected first. Null while it is still under way or
 * just finished, or when nothing else is.
 */
export function nextTracked(s: GameState, id: string | null): string | null {
  const sh = id ? s.shipments[id] : undefined;
  if (!sh || (sh.status !== 'delivered' && sh.status !== 'cancelled')) return null;
  if (gameMinutes(s.time - finishedAt(sh)) < TRACK_LINGER_MINUTES) return null;
  return activeShipments(s)[0]?.id ?? null;
}

export function productName(sku: string): string {
  return product(sku).name;
}

export interface Bottleneck {
  id: string;
  tone: Tone;
  title: string;
  detail: string;
  entity: EntityRef | null;
  /** Upgrade that would help, if any. */
  upgrade?: UpgradeId;
  /** Fixed in the Staff tab (crew, checkers, clerks). */
  staff?: boolean;
  /** Dealt with in the Contracts tab (an unhappy client, offers waiting). */
  contracts?: boolean;
  /** Dealt with in the Dock schedule (booked arrivals bunched at the doors). */
  schedule?: boolean;
}

/** The tab where an issue is dealt with, if any. */
export function bottleneckTab(b: Bottleneck): 'staff' | 'contracts' | 'upgrades' | 'schedule' | null {
  return b.staff ? 'staff' : b.contracts ? 'contracts' : b.schedule ? 'schedule' : b.upgrade ? 'upgrades' : null;
}

/**
 * What is currently slowing the warehouse down, most severe first. Everything
 * here is read from live state (queues, batteries, storage, stock-outs).
 */
export function bottlenecks(s: GameState): Bottleneck[] {
  const out: Bottleneck[] = [];
  const L = getLayout(s);
  // an upgrade is only worth pointing at where the site can still buy it
  const buyable = (id: UpgradeId): UpgradeId | undefined => (canBuyUpgrade(s, id) ? id : undefined);
  // docks offline
  for (const d of Object.values(s.docks)) {
    if (d.status !== 'offline') continue;
    const repairing = dockRepairing(s, d);
    out.push({
      id: `off:${d.id}`,
      tone: 'bad',
      title: `${dockName(d)} is offline`,
      detail: repairing ? `Back ${clockString(d.offlineUntil)}.` : `Back ${clockString(d.offlineUntil)}, or repair it now for ${fmtMoney(DOCK_REPAIR.cost)}.`,
      entity: { kind: 'dock', id: d.id },
    });
  }
  // late shipments: an outbound load is once its leave-by time has passed, not only once the customer's deadline has;
  // a collection has no deadline to miss (no penalty, no reputation)
  const late = Object.values(s.shipments).filter((x) => runningLate(s, x));
  if (late.length) {
    const first = late.sort((a, b) => leaveBy(a) - leaveBy(b))[0]!;
    out.push({
      id: 'late',
      tone: 'bad',
      title: late.length === 1 ? `#${first.id} is late` : `${late.length} shipments are late`,
      detail: 'Late shipments pay penalties and cost reputation.',
      entity: first.truckId && s.trucks[first.truckId] ? { kind: 'truck', id: first.truckId } : { kind: 'shipment', id: first.id },
    });
  }
  // trucks waiting for a dock; the guided shift's trucks wait their turn until the tutorial reaches the outbound step
  const holdTutorialTrucks = s.tutorial.active && s.tutorial.step < TUTORIAL_STEP.load;
  const waiting = Object.values(s.trucks).filter(
    (t) =>
      isOnSite(t) &&
      !t.assignedDock &&
      (t.status === 'waitingAtGate' || t.status === 'queued') &&
      !(holdTutorialTrucks && (t.tutorial || t.id === TUTORIAL_OUTBOUND_TRUCK)),
  );
  if (waiting.length) {
    const longest = waiting.reduce((a, b) => ((isSet(a.waitStartAt) ? a.waitStartAt : a.statusSince) <= (isSet(b.waitStartAt) ? b.waitStartAt : b.statusSince) ? a : b));
    const since = isSet(longest.waitStartAt) ? longest.waitStartAt : longest.statusSince;
    const min = Math.round(gameMinutes(s.time - since));
    const inboundMost = waiting.filter((t) => t.direction === 'inbound').length * 2 > waiting.length;
    const moreDocks = waiting.length >= 3 ? buyable(s.building?.hub && inboundMost ? 'inboundDock' : 'extraDock') : undefined;
    // a door one of them may use stands free: assign it; otherwise every such door is taken and they go to the next free
    const free = waiting.some((t) => Object.values(s.docks).some((d) => !d.truckId && d.status === 'available' && d.conveyor !== 'fitting' && (d.mode === 'any' || d.mode === t.direction)));
    // order trucks queueing while a second conveyor door stands free: one taken out loads orders too (never at a hub)
    const belt = !free && waiting.some((t) => t.direction === 'outbound') ? spareConveyorDock(s) : undefined;
    const tip = belt && !belt.truckId ? ` ${conveyorDoorTip(belt)}` : '';
    const what = free ? `Assign a dock${moreDocks ? ' or add another one' : ''}.` : `Every door they may use is taken: they go to the next one free${moreDocks ? ', and another door adds one' : ''}.${tip}`;
    out.push({
      id: 'yard',
      tone: waiting.length >= 3 || min >= 25 ? 'warn' : 'info',
      title: waiting.length === 1 ? `${longest.id} is waiting for a dock` : `${waiting.length} trucks waiting for a dock`,
      detail: `Longest wait ${fmtDuration(min)}. ${yardWhy(s, waiting)}${what}`,
      entity: { kind: 'truck', id: longest.id },
      upgrade: moreDocks,
    });
  }
  // booked trucks the door timeline expects to queue, when the Dock schedule could spread them with today's free changes
  const bunched = bunchedArrivals(s);
  if (bunched) out.push({ id: 'bunched', tone: 'info', title: bunched.title, detail: bunched.detail, entity: null, schedule: true });
  // docked trucks that cannot progress
  for (const t of Object.values(s.trucks)) {
    if (t.status !== 'waiting' || !t.assignedDock) continue;
    out.push({ id: `stuck:${t.id}`, tone: 'warn', title: `${t.id} stuck at ${doorName(s, t.assignedDock)}`, detail: t.note || 'Waiting', entity: { kind: 'truck', id: t.id } });
  }
  // people and forklifts crossing paths
  const safety = siteSafety(s);
  if (safety.nearMissesToday >= SAFETY.warnMisses || safety.accidentsRecent > 0) {
    const n = safety.nearMissesToday;
    out.push({
      id: 'safety',
      tone: safety.accidentsRecent > 0 ? 'bad' : 'warn',
      title: safety.accidentsRecent > 0 ? `Accident on the floor: safety ${safety.score}/100` : `${n} near miss${n === 1 ? '' : 'es'} on the floor today`,
      detail: 'People on foot and forklifts are crossing paths. Pedestrian barriers keep them apart; safety training makes an accident less likely.',
      entity: { kind: 'warehouse', id: 'site' },
      upgrade: buyable('pedestrianBarriers') ?? buyable('safetyTraining'),
    });
  }
  // storage
  const c = storageCounts(s, L);
  const util = c.capacity ? c.used / c.capacity : 0;
  if (util >= 0.88) {
    out.push({
      id: 'storage',
      tone: util >= 0.97 ? 'bad' : 'warn',
      title: `Racks ${Math.round(util * 100)}% full`,
      detail: util >= 0.97 ? 'Inbound unloading stops when there is nowhere to put pallets.' : 'Inbound pallets will soon have nowhere to go.',
      entity: { kind: 'warehouse', id: 'site' },
      upgrade: buyable('expandedStorage'),
    });
  }
  // the cold room and hazard cage fill up on their own, out of sight of the general racks' numbers
  for (const zone of ['cold', 'hazard'] as const) {
    const z = zoneState(s, L, zone);
    if (!z.full) continue;
    out.push({
      id: `zone:${zone}`,
      tone: z.waiting ? 'bad' : 'warn',
      title: `${ZONE_LABEL[zone]} full`,
      detail: `${z.taken}/${z.capacity} positions taken. ${z.waiting ? `${z.waiting} ${ZONE_GOODS[zone]} pallet${z.waiting === 1 ? '' : 's'} waiting with nowhere to go.` : `The next ${ZONE_GOODS[zone]} delivery has nowhere to go.`}`,
      entity: { kind: 'warehouse', id: 'site' },
    });
  }
  // short orders
  for (const sh of Object.values(s.shipments)) {
    if (sh.type !== 'outbound' || sh.short <= 0 || sh.status === 'delivered' || sh.status === 'cancelled' || sh.collection) continue;
    out.push({ id: `short:${sh.id}`, tone: 'warn', title: `#${sh.id} short ${sh.short} pallet${sh.short === 1 ? '' : 's'}`, detail: 'Not enough stock to fill the order. Reorder the product or ship it partial.', entity: { kind: 'shipment', id: sh.id } });
  }
  // forklifts
  for (const f of Object.values(s.forklifts)) {
    const broken = f.brokenUntil > s.time;
    // a forklift off the floor for a service it was sent to is no problem to flag (systems/maintenance)
    if (broken && !inService(s, f)) out.push({ id: `broken:${f.id}`, tone: 'bad', title: `${f.id} broken down`, detail: `Back in service ${clockString(f.brokenUntil)}.`, entity: { kind: 'forklift', id: f.id } });
    else if (f.battery < 20 && !f.chargerId) out.push({ id: `bat:${f.id}`, tone: 'warn', title: `${f.id} battery ${Math.round(f.battery)}%`, detail: 'Send it to a charger before it runs flat.', entity: { kind: 'forklift', id: f.id }, upgrade: buyable('fastCharger') });
    if (!broken && f.status !== 'charging' && f.blockedFor > 20) {
      // why, in the same words as its panel: the lane it queues for, the junction, a breakdown or a held forklift ahead
      const w = forkliftWait(s, f);
      out.push({
        id: `blocked:${f.id}`,
        tone: 'warn',
        title: w ? `${f.id}: ${w.title.charAt(0).toLowerCase()}${w.title.slice(1)}` : `${f.id} is blocked`,
        detail: w ? [w.detail, w.action].filter(Boolean).join(' ') : `Held up for ${Math.round(f.blockedFor)} s; it drives on once the way ahead clears.`,
        entity: { kind: 'forklift', id: f.id },
      });
    }
  }
  // the fleet waiting on itself: lanes and junctions are the limit, not the number of forklifts
  const jam = fleetCongestion(s);
  if (jam.congested) {
    out.push({
      id: 'traffic',
      tone: jam.share >= 0.4 ? 'warn' : 'info',
      title: `Forklift traffic: ${Math.round(jam.share * 100)}% of working time spent waiting`,
      detail:
        s.settings.forkliftsPerDoor !== 1
          ? 'Forklifts are queueing for lanes and each other. Another forklift would add to it; One forklift per door (Settings, Operations) or another dock spreads them out.'
          : 'Forklifts are queueing for lanes and each other. Another forklift would add to it; another dock gives them more lanes.',
      entity: null,
      upgrade: buyable('extraDock'),
    });
  }
  // crew: forklifts nobody drives, docks without a checker, the gate on self-service
  const coming = (p: (m: StaffMember) => boolean) => Object.values(s.staff ?? {}).some((m) => m.status !== 'offsite' && m.status !== 'leaving' && p(m));
  for (const f of uncrewedForklifts(s)) {
    out.push({ id: `crew:${f.id}`, tone: 'warn', title: `${f.id} has no operator`, detail: 'A forklift with nobody aboard stays parked. Add an operator for this shift.', entity: { kind: 'forklift', id: f.id }, staff: true });
  }
  for (const d of Object.values(s.docks)) {
    if (!dockNeedsChecker(s, d.id) || checkerAt(s, d.id) || coming((m) => m.post?.kind === 'dock' && m.post.id === d.id)) continue;
    const detail = d.conveyor ? 'The driver lifts the load onto the conveyor alone, at about half the pace.' : 'Unloading and loading are slower: the operator signs for every pallet.';
    out.push({ id: `chk:${d.id}`, tone: 'info', title: `No dock checker at ${dockName(d)}`, detail, entity: { kind: 'dock', id: d.id }, staff: true });
  }
  if (s.staff && clerksAtGate(s) === 0 && !coming((m) => m.role === 'clerk')) {
    out.push({ id: 'kiosk', tone: 'info', title: 'Gate on self-service', detail: 'With no gate clerk, check-in takes 2.5 times as long.', entity: { kind: 'gate', id: 'gate' }, staff: true });
  }
  if (s.staff) {
    const onRoad = parkedOnRoad(s);
    if (onRoad > 0) {
      out.push({
        id: 'carpark',
        tone: 'warn',
        title: `Car park full: ${onRoad} parked on the road`,
        detail: 'They walk in through the gate and reach their posts later. More bays: Upgrades → Site → Staff car park.',
        entity: null,
        upgrade: buyable('carPark'),
      });
    }
  }
  if (s.staff && L.sortingArea && sortersOnDuty(s) === 0 && !coming((m) => m.role === 'sorter')) {
    const lanes = sortLaneCounts(s, L);
    if (lanes.unsorted > 0) {
      const n = lanes.unsorted;
      // at the hub nobody else clears the chutes: the cages wait there and the line backs up to the inbound doors
      out.push({
        id: 'sorters',
        tone: 'warn',
        title: L.hub ? 'Nobody in the sort hall' : 'Nobody at the sort benches',
        detail: L.hub
          ? `${n} cage${n === 1 ? ' waits' : 's wait'} at the chutes unscanned, and nothing reaches the holding rows. Add a sorter for this shift.`
          : `${n} pallet${n === 1 ? '' : 's'} in the sort lanes go into the racks unscanned. Add a sorter for this shift.`,
        entity: { kind: 'slot', id: L.sortSlotIds[0]! },
        staff: true,
      });
    }
  }
  const fu = forkliftUtilization(s);
  const pending = Object.values(s.tasks).filter((k) => k.status === 'pending');
  // jobs a full (or shut) lane holds back are not waiting for a forklift: another forklift would only wait too
  const held = pending.filter((k) => k.heldBy);
  const pendingTasks = pending.length - held.length;
  if (fu >= 0.85 && pendingTasks >= 4) {
    out.push({ id: 'fleet', tone: 'warn', title: `Forklifts ${Math.round(fu * 100)}% busy`, detail: `${pendingTasks} jobs waiting for a free forklift.`, entity: null, upgrade: buyable('buyForklift') });
  }
  if (held.length >= HELD_NOTICE) {
    const by: Record<string, number> = {};
    for (const k of held) by[k.heldBy!] = (by[k.heldBy!] ?? 0) + 1;
    const [lane, n] = Object.entries(by).sort((a, b) => b[1] - a[1] || (a[0] < b[0] ? -1 : 1))[0]!;
    const holderId = s.locks[lane];
    const holder = holderId ? s.forklifts[holderId] : undefined;
    const broken = !!holder && holder.brokenUntil > s.time;
    const dock = lane === 'sort' ? conveyorDockFor(s) : null;
    out.push({
      id: 'lanes',
      tone: broken ? 'warn' : 'info',
      title: `${held.length} jobs wait for a lane`,
      detail: broken
        ? `${n} for ${laneTitle(lane)}, shut until ${holder.id} is repaired (its breakdown card). The forklifts take other work meanwhile.`
        : `${n} for ${laneTitle(lane)}, which has all the forklifts it takes. They wait in the list rather than queue on the cross aisle, and the forklifts take other work: another forklift would only wait too.${dock ? ` A conveyor at Dock ${dock.number} (its panel) takes deliveries to the sort lanes without a forklift.` : ''}`,
      entity: holder ? { kind: 'forklift', id: holder.id } : null,
    });
  }
  // a sorting area with no conveyor yet (bought before conveyors came with it): every delivery takes two forklift trips
  if (L.sortingArea && !Object.values(s.docks).some((d) => d.conveyor)) {
    const dock = conveyorDockFor(s);
    if (dock) {
      out.push({
        id: 'conveyor',
        tone: 'info',
        title: `Fit a conveyor at Dock ${dock.number}`,
        detail: `Deliveries there would ride a conveyor straight to the sorting area, one forklift trip instead of two. ${fmtMoney(CONVEYOR.fitCost)}, from the dock's panel.`,
        entity: { kind: 'dock', id: dock.id },
      });
    }
  }
  out.push(...capacityIssue(s));
  out.push(...clientIssues(s));
  const order: Record<Tone, number> = { bad: 0, warn: 1, info: 2, accent: 3, neutral: 4, good: 5 };
  return out.sort((a, b) => order[a.tone] - order[b.tone]).slice(0, 6);
}

/** What a truck held at a door is waiting for, as Needs attention puts it. */
const HELD_FOR: Partial<Record<DelayCause, string>> = {
  stock: 'stock',
  forklift: 'a forklift',
  storage: 'rack space',
  picking: 'its picks',
  lanes: 'a lane',
  sorting: 'the conveyor to clear',
  fault: 'a repair',
};

/**
 * Why trucks wait for a door, from the doors themselves: each direction's waiting trucks against the doors it may use,
 * the doors shut for a fault, and the doors held by a truck that is itself waiting (for stock, a forklift…), which
 * no extra door would fix. "2 orders for 1 order door (Dock 1's truck waits for stock). " or ''.
 */
export function yardWhy(s: GameState, waiting: Truck[]): string {
  const parts: string[] = [];
  for (const dir of ['outbound', 'inbound'] as const) {
    const n = waiting.filter((t) => t.direction === dir).length;
    if (!n) continue;
    const may = Object.values(s.docks).filter((d) => d.conveyor !== 'fitting' && (d.mode === 'any' || d.mode === dir));
    const open = may.filter((d) => d.status !== 'offline');
    const notes: string[] = [];
    const shut = may.length - open.length;
    if (shut) notes.push(`${shut} shut for a fault`);
    for (const d of open) {
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      if (t?.status === 'waiting' && t.assignedDock === d.id && t.waitCause) notes.push(`${dockName(d)}'s truck waits for ${HELD_FOR[t.waitCause] ?? 'its work'}`);
    }
    const what = dir === 'inbound' ? plural(n, 'delivery', 'deliveries') : plural(n, 'order');
    parts.push(`${what} for ${may.length} ${dir === 'inbound' ? 'delivery' : 'order'} door${may.length === 1 ? '' : 's'}${notes.length ? ` (${notes.join(', ')})` : ''}`);
  }
  return parts.length ? `${parts.join('; ')}. ` : '';
}

/** Jobs held back by full or shut lanes before Needs attention lists them (fewer come and go in the normal run of work). */
export const HELD_NOTICE = 3;

/**
 * The rush-hour forecast over capacity: the limit that gives first, why and what would help (the Contracts tab's words),
 * pointing at its place in the warehouse.
 */
function capacityIssue(s: GameState): Bottleneck[] {
  const f = capacityForecast(s);
  if (!f.bottleneck) return [];
  const d = f.dimensions.find((x) => x.id === f.bottleneck)!;
  // a door queue with a high risk names the doors below the mark too: trucks are likely to wait at the rush
  const q = d.id === 'docks' ? (d.queue ?? []).filter((x) => x.risk === 'high').sort((a, b) => b.waitMinutes - a.waitMinutes)[0] : undefined;
  if (f.status !== 'overloaded' && !(q && f.status === 'stretched')) return [];
  const v = capacityView(s, f);
  const L = getLayout(s);
  // the doors the queue is for (a conveyor door only takes deliveries)
  const firstDock = q
    ? (Object.values(s.docks).find((x) => (q.direction === 'inbound' ? x.conveyor === 'fitted' || (!x.conveyor && x.mode !== 'outbound') : !x.conveyor && x.mode !== 'inbound')) ?? Object.values(s.docks)[0])
    : Object.values(s.docks)[0];
  if (q && f.status !== 'overloaded') {
    const upgrade = v.actions.find((a) => a.kind === 'upgrade');
    return [
      {
        id: 'capacity',
        tone: 'info',
        title: `Rush-hour forecast: trucks likely to queue for the ${q.shared ? 'doors' : q.direction === 'inbound' ? 'delivery door' : 'order door'}${!q.shared && q.doors > 1 ? 's' : ''}`,
        detail: [v.why, v.advice].filter(Boolean).join(' '),
        entity: firstDock ? { kind: 'dock', id: firstDock.id } : null,
        upgrade: upgrade?.kind === 'upgrade' ? upgrade.id : undefined,
      },
    ];
  }
  const charger = Object.keys(s.chargers)[0];
  const entity: EntityRef | null =
    d.id === 'sorting' || d.id === 'sorters'
      ? L.sortSlotIds[0]
        ? { kind: 'slot', id: L.sortSlotIds[0] }
        : null
      : (d.id === 'docks' || d.id === 'doorLanes') && firstDock
        ? { kind: 'dock', id: firstDock.id }
        : d.id === 'charging' && charger
          ? { kind: 'charger', id: charger }
          : d.id === 'storage'
            ? { kind: 'warehouse', id: 'site' }
            : null;
  const upgrade = v.actions.find((a) => a.kind === 'upgrade');
  return [
    {
      id: 'capacity',
      tone: 'warn',
      title: `Rush-hour forecast: ${LIMIT_LABEL[d.id]} ${Math.round((d.utilisation ?? 0) * 100)}%`,
      detail: [v.why, v.advice].filter(Boolean).join(' '),
      entity,
      upgrade: upgrade?.kind === 'upgrade' ? upgrade.id : undefined,
      staff: v.actions.some((a) => a.kind === 'staff') && !upgrade,
    },
  ];
}

/** Clients unhappy with the service, and contract offers waiting for an answer. */
function clientIssues(s: GameState): Bottleneck[] {
  const out: Bottleneck[] = [];
  for (const c of Object.values(s.contracts.active)) {
    if (c.status !== 'active' || c.warnedAt < 0) continue;
    const left = Math.max(0, SLA.grace - c.sinceWarning);
    // an opening client in its first term stays to its end: what is at stake is the renewal
    const then = inStarterTerm(s, c) ? 'Put it right, or they will not renew.' : `${left} more shipment${left === 1 ? '' : 's'} to put it right, or they leave.`;
    out.push({
      id: `sla:${c.id}`,
      tone: 'bad',
      title: `${c.client} is unhappy with the service`,
      detail: `${Math.round(onTimeShare(c) * 100)}% on time against ${Math.round(c.terms.sla * 100)}% agreed. ${then}`,
      entity: null,
      contracts: true,
    });
  }
  const offers = [...s.contracts.offers].sort((a, b) => a.expiresAt - b.expiresAt);
  const first = offers[0];
  if (first) {
    const renewal = offers.length === 1 && first.renewalOf;
    out.push({
      id: 'offers',
      tone: 'info',
      title: offers.length > 1 ? `${offers.length} contract offers waiting` : renewal ? `${first.client} would like to renew` : `Contract offer from ${first.client}`,
      detail: `${offers.length > 1 ? 'The first expires' : 'Expires'} in ${remaining(first.expiresAt - s.time)}.${offerLine(s, first)} Weigh the extra work in the Contracts tab.`,
      entity: null,
      contracts: true,
    });
  }
  return out;
}

/** " If accepted: Sorting area 109%, likely the bottleneck." (the Contracts tab's estimate), or ''. */
function offerLine(s: GameState, o: ContractOffer): string {
  const c = o.renewalOf ? s.contracts.active[o.renewalOf] : undefined;
  const w = offerCapacity(s, c ? { replace: { contractId: c.id, terms: o.terms } } : { add: { terms: o.terms, skus: o.skus } });
  return w.summary ? ` ${c ? 'Renewed' : 'If accepted'}, rush-hour estimate: ${w.summary}` : '';
}

/** Recent ledger lines for the economy panel. */
export function ledgerRows(s: GameState, n = 6): { t: string; label: string; amount: number; kind: string }[] {
  return s.economy.ledger
    .slice(-n)
    .reverse()
    .map((e) => ({ t: clockString(e.t), label: e.label, amount: Math.round(e.amount), kind: e.kind }));
}
