/**
 * New game: Southfield at 08:00 on day 1.
 *
 * A new career (`start: 'unit'`) opens in the small unit: two van doors, three
 * rack lines and two forklifts, with vans in the yard (config/warehouse.ts).
 * The classic opening (the default) is the acceptance-test scenario, the
 * building as it was before warehouse sizes:
 *  - Cash $25,000, three docks: Dock 1 occupied, Docks 2 and 3 available
 *  - FL-01 idle, FL-02 loading Dock 1
 *  - TRK-2481 (Atlas Freight, inbound, 8 pallets) arriving at the gate
 *  - TRK-2206 loading at Dock 1, TRK-2489 waiting in staging
 *  - one inbound and one outbound shipment live immediately
 * Both play the same scene with the same trucks, scaled to the building: in
 * the unit the trucks are vans, TRK-2481 brings 5 pallets and TRK-2489's order
 * is staged at Dock 1.
 */
import type { Dock, GameState, TruckKind } from '../../types/game';
import { SAVE, START_CASH, START_REPUTATION, EVENTS, TICK, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { TRUCK_SPECS } from '../config/vehicles';
import { getLayout, INTERIOR, STALL_XS, DOCK_XS, HEADINGS, forkliftDocks, forkliftHomeZone, type SiteLayout } from '../layout/siteLayout';
import { dockedChain, roadToGate, stallChain } from '../layout/truckRoutes';
import { createForklift, createPallet, createShipment, createTask, createTruck } from '../entities/factories';
import { makeContext } from './context';
import { makeMotion, setTruckStatus, waitingForDockNote } from '../systems/truckSystem';
import { DOCK_LANE, startTask } from '../systems/taskSystem';
import { refreshActiveSkus, TUTORIAL_TRUCK } from '../systems/progressionSystem';
import { emptySlotting } from '../systems/slottingSystem';
import { crewAtPosts, emptyStaffing } from '../systems/staffSystem';
import { STAFF } from '../config/staff';
import { nextRandom } from './rng';
import { product } from '../../data/products';
import { XP_CURVE } from '../config/levels';
import { computeInventory, slotAccepts, spend } from './helpers';
import { siteDef, type SiteId } from '../config/sites';
import { contractBooking, scheduleInbound, scheduleOutbound } from '../systems/scheduleSystem';
import { adoptShipments, emptyContracts, signStarters } from '../systems/contractSystem';
import { emptyOfficeLedger } from '../systems/officeEffects';
import { emptyWeather } from '../systems/weatherSystem';
import { emptySafety } from '../systems/safetySystem';
import { emptyAppointments } from '../systems/appointments';
import { emptyTraffic } from '../systems/trafficMeter';
import { emptyMaintenance } from '../systems/maintenance';
import { NOT_SET } from '../../utils/format';
import { newHubBuilding } from '../config/warehouse';
import { openWithConveyors } from '../systems/conveyorSystem';

export interface NewGameOptions {
  tutorial: boolean;
  seed?: number;
  /** 'unit': a new career's small van unit; 'classic' (the default): the three-dock building from before warehouse sizes. */
  start?: 'unit' | 'classic';
}

const min = (m: number) => m * SIM_SECONDS_PER_GAME_MINUTE;

export function emptyState(seed: number, siteId: SiteId = 'southfield'): GameState {
  const site = siteDef(siteId);
  return {
    schema: SAVE.version,
    seed,
    rng: seed,
    time: 0,
    tick: 0,
    day: 1,
    siteId: site.id,
    siteName: site.name,
    docks: {},
    trucks: {},
    forklifts: {},
    pallets: {},
    slots: {},
    tasks: {},
    shipments: {},
    chargers: {},
    stalls: STALL_XS.map(() => null),
    gate: { entryOpen: 0, exitOpen: 0, entryTruck: null },
    locks: {},
    lockQueue: {},
    economy: {
      cash: START_CASH,
      revenueToday: 0,
      costsToday: 0,
      penaltiesToday: 0,
      revenueTotal: 0,
      costsTotal: 0,
      penaltiesTotal: 0,
      feesToday: 0,
      feesTotal: 0,
      wagesPaidToday: 0,
      costAccumulator: 0,
      ledger: [],
      days: [],
    },
    metrics: {
      onTimeWindow: [],
      onTimeAtDayStart: 1,
      stockAtDayStart: 0,
      turnaroundSamples: [],
      waitSamples: [],
      dockBusy: 0,
      dockTotal: 0,
      forkliftBusy: 0,
      forkliftTotal: 0,
      completedToday: 0,
      lateToday: 0,
      putawayToday: 0,
      outboundTrucksToday: 0,
      inboundTrucksToday: 0,
      moveStamps: [],
      series: [],
      lastSampleAt: 0,
      shrinkToday: 0,
      travelToday: 0,
      travelMovesToday: 0,
      travelYesterday: 0,
      travelMovesYesterday: 0,
      delayToday: {},
      lateByCause: {},
      repToday: {},
      sortedToday: 0,
      xpToday: 0,
    },
    progress: { level: 1, xp: 0, xpCurve: XP_CURVE.version, shipmentsCompleted: 0, goals: [], devToolsUsed: false },
    reputation: START_REPUTATION,
    upgrades: {},
    events: [],
    notifications: [],
    scheduler: { nextEventAt: EVENTS.firstAfter, lastEventKinds: [], surge: 0 },
    counters: { ...site.counters, task: 0, event: 0, notification: 0 },
    tutorial: { active: false, step: 0, done: false, offered: false },
    settings: { autopilot: true, taskPolicy: 'balanced', chargeThreshold: 20, forkliftsPerDoor: DOCK_LANE.comfortable },
    activeSkus: [],
    gameOver: false,
    lastCapacityAlert: -1000,
    lowStockAlerted: [],
    lastQueueAlert: -1000,
    yardJamSince: NOT_SET,
    cashWarnedAt: -1,
    slotting: emptySlotting(),
    yard: { tractor: null },
    staff: {},
    staffing: emptyStaffing(),
    contracts: emptyContracts(),
    office: emptyOfficeLedger(),
    carPark: { overflowToday: 0 },
    weather: emptyWeather(),
    safety: emptySafety(),
    appointments: emptyAppointments(),
    traffic: emptyTraffic(),
    maintenance: emptyMaintenance(seed),
  };
}

/** Make sure every dock, slot and charger in the current layout has state. */
export function syncLayoutState(s: GameState): SiteLayout {
  const L = getLayout(s);
  for (const id of Object.keys(L.slots)) s.slots[id] ??= { palletId: null, reservedBy: null };
  // a new door at a site whose deliveries ride conveyors loads orders, like the site's other forklift doors; at the
  // hub every door is built for one kind of truck: the south wall's load orders, the north wall's are conveyor doors
  const split = L.hub || Object.values(s.docks).some((d) => d.conveyor);
  for (const d of L.docks) {
    if (s.docks[d.id]) continue;
    const dock: Dock = {
      id: d.id,
      number: d.number,
      status: 'available',
      truckId: null,
      queue: [],
      mode: d.side === 'north' ? 'inbound' : split ? 'outbound' : 'any',
      offlineUntil: 0,
      faultEventId: null,
      trucksToday: 0,
      busyTime: 0,
      door: 0,
    };
    if (L.hub) dock.side = d.side;
    if (d.side === 'north') {
      dock.conveyor = 'fitted';
      dock.beltAt = s.time;
    }
    s.docks[d.id] = dock;
  }
  for (const c of L.chargers) s.chargers[c.id] ??= { id: c.id, forkliftId: null, sessionsToday: 0, energyToday: 0 };
  refreshActiveSkus(s);
  return L;
}

/**
 * Spread starting stock over the racks: general racks in a shuffled order
 * that favours low levels, then the cold room and hazard cage, each pallet in
 * the first free slot that accepts its product (deterministic per seed).
 */
function seedStock(s: GameState, L: SiteLayout, stock: Record<string, number>): void {
  const general = L.rackSlotIds.filter((id) => L.slots[id]!.zone === 'general');
  const order = general
    .map((id) => ({ id, k: nextRandom(s) + L.slots[id]!.level * 0.55 }))
    .sort((a, b) => a.k - b.k)
    .map((x) => x.id);
  const pool = [...order, ...L.rackSlotIds.filter((id) => L.slots[id]!.zone !== 'general')];
  for (const [sku, units] of Object.entries(stock)) {
    let left = units;
    const per = product(sku).unitsPerPallet;
    for (const slotId of pool) {
      if (left <= 0) break;
      if (s.slots[slotId]!.palletId || !slotAccepts(L.slots[slotId]!, sku)) continue;
      const u = Math.min(per, left);
      const p = createPallet(s, sku, { kind: 'slot', slotId }, u);
      p.receivedAt = s.time - min(60 * 24 * nextRandom(s));
      s.slots[slotId]!.palletId = p.id;
      left -= u;
    }
  }
}

export function createInitialState(opts: NewGameOptions): GameState {
  const seed = opts.seed ?? 20481;
  const unit = opts.start === 'unit';
  const s = emptyState(seed);
  // the small unit plays under the warehouse sizes, as a parcel hub: its sort hall, two van doors for the orders and
  // an inbound conveyor door in the north wall (the classic building keeps its old fixtures)
  if (unit) s.building = newHubBuilding(1);
  s.tutorial = { active: opts.tutorial, step: 0, done: false, offered: true };
  s.settings.autopilot = !opts.tutorial;
  // Southfield's two opening clients; their own trucks start about 16 min in
  signStarters(s, 'southfield');
  const L = syncLayoutState(s);
  s.lowStockAlerted = []; // decided below, once the starting stock is in place
  const ctx = makeContext(s, [], TICK);
  // the opening scene's trucks: vans at the small unit
  const kind: TruckKind = unit ? 'van' : 'box';
  const spec = TRUCK_SPECS[kind];

  // Demo inventory from the brief (the unit's is smaller, to fit its racks).
  seedStock(s, L, unit ? siteDef('southfield').stock : { 'BX-M': 334, 'WTR-24': 364, 'GLV-N': 405, 'PLC-40': 208 });

  // Rolling on-time record: 54 of the last 56 shipments on time (96.4%); the unit's is younger, 22 of 23.
  const record = unit ? { n: 23, late: [9] } : { n: 56, late: [17, 41] };
  s.metrics.onTimeWindow = Array.from({ length: record.n }, (_, k) => !record.late.includes(k));
  s.metrics.onTimeAtDayStart = (record.n - record.late.length) / record.n;
  s.metrics.turnaroundSamples = [34, 41, 29, 38, 45, 36];
  s.metrics.waitSamples = [6, 12, 4, 9, 15, 7];

  // --- Forklifts --------------------------------------------------------------
  const park0 = L.parkSpots[0]!;
  const fl1 = createForklift(s, 1, park0.x, park0.z, HEADINGS.north);
  fl1.parked = Math.abs(INTERIOR.crossZ - park0.z);
  fl1.parkedAt = `P:${park0.x}`;
  fl1.battery = 82;
  fl1.efficiency = 0.68;
  fl1.homeZone = forkliftHomeZone(forkliftDocks(L).length, 1);
  const fl2 = createForklift(s, 2, DOCK_XS[0]!, -20.2, HEADINGS.south);
  fl2.battery = 61;
  fl2.efficiency = 0.72;
  fl2.homeZone = forkliftHomeZone(forkliftDocks(L).length, 2);
  fl2.movesToday = 14;
  fl1.movesToday = 9;

  // --- TRK-2206: outbound, loading at Dock 1 (5 of 6 pallets on board; the unit's van 3 of 4) -----------
  const lines2206 = unit
    ? [
        { sku: 'WTR-24', pallets: 3 },
        { sku: 'PLC-40', pallets: 1 },
      ]
    : [
        { sku: 'WTR-24', pallets: 4 },
        { sku: 'PLC-40', pallets: 2 },
      ];
  const n2206 = lines2206.reduce((a, l) => a + l.pallets, 0);
  const sh2206 = createShipment(s, {
    id: 'SHP-78442',
    type: 'outbound',
    carrierId: 'northline',
    customer: 'Riverside Hub',
    origin: s.siteName,
    destination: 'Riverside Hub',
    lines: lines2206,
    eta: -min(14),
    deadline: min(55) + min(40),
    priority: 'standard',
    revenue: n2206 * 72,
    penalty: Math.round(n2206 * 72 * 0.45),
    transitTime: min(40),
  });
  sh2206.steps.confirmed = -min(62);
  sh2206.steps.picked = -min(18);
  sh2206.status = 'loading';
  sh2206.released = true;
  sh2206.plannedDock = 'D1';
  sh2206.dockId = 'D1';
  sh2206.picked = n2206;
  const t2206 = createTruck(s, {
    id: 'TRK-2206',
    carrierId: 'northline',
    driver: 'Luis Ortega',
    plate: 'NLH-4471',
    kind,
    direction: 'outbound',
    shipmentId: sh2206.id,
    origin: s.siteName,
    destination: 'Riverside Hub',
    eta: -min(14),
    spawnAt: -1,
    deadline: sh2206.deadline,
    fromSide: -1,
    exitSide: 1,
    pts: dockedChain(spec, DOCK_XS[0]!),
  });
  sh2206.truckId = t2206.id;
  t2206.spawned = true;
  t2206.checkedIn = true;
  t2206.assignedDock = 'D1';
  t2206.gateInAt = -min(16);
  t2206.dockedAt = -min(11);
  t2206.doors = 1;
  t2206.goal = { kind: 'dock', dockId: 'D1' };
  setTruckStatus(t2206, 'loading', 0);
  t2206.note = 'Loading';
  // everything aboard but the last PLC-40, which FL-02 is bringing from the staging lane
  const loadSkus = lines2206.flatMap((l) => Array.from({ length: l.pallets }, () => l.sku)).slice(0, -1);
  for (const sku of loadSkus) {
    const p = createPallet(s, sku, { kind: 'truck', truckId: t2206.id });
    p.shipmentId = sh2206.id;
    t2206.cargo.push(p.id);
    sh2206.palletIds.push(p.id);
  }
  sh2206.loaded = loadSkus.length;
  const staged = createPallet(s, 'PLC-40', { kind: 'slot', slotId: 'S-D1-3' });
  staged.shipmentId = sh2206.id;
  s.slots['S-D1-3']!.palletId = staged.id;
  sh2206.palletIds.push(staged.id);
  s.docks.D1!.status = 'occupied';
  s.docks.D1!.truckId = t2206.id;
  s.docks.D1!.door = 1;
  s.docks.D1!.trucksToday = 1;
  // FL-02 is mid-way through loading the last pallet
  const loadTask = createTask(s, 'load', { kind: 'slot', slotId: 'S-D1-3' }, { kind: 'truck', truckId: t2206.id }, {
    palletId: staged.id,
    truckId: t2206.id,
    shipmentId: sh2206.id,
    dockId: 'D1',
    priority: 62,
  });
  // FL-02 is already inside Dock 1's lane, so it holds that lane's lock.
  s.locks['dock:D1'] = fl2.id;
  fl2.locks = ['dock:D1'];
  startTask(ctx, fl2, loadTask);

  // --- TRK-2481: inbound, 8 pallets (the unit's van: the post, 3 cages of parcels and 2 of mail), arriving at the gate ---
  const lines2481 = unit
    ? [
        { sku: 'PCL-M', pallets: 3 },
        { sku: 'MAIL-B', pallets: 2 },
      ]
    : [
        { sku: 'BX-M', pallets: 5 },
        { sku: 'HLM-Y', pallets: 3 },
      ];
  const n2481 = lines2481.reduce((a, l) => a + l.pallets, 0);
  const from2481 = unit ? 'Larkspur Post' : 'Kingsport Packaging';
  const sh2481 = createShipment(s, {
    id: 'SHP-78466',
    type: 'inbound',
    carrierId: 'atlas',
    customer: from2481,
    origin: from2481,
    destination: s.siteName,
    lines: lines2481,
    eta: 9,
    deadline: 9 + min(80),
    priority: 'standard',
    revenue: n2481 * 48,
    penalty: Math.round(n2481 * 48 * 0.35),
    transitTime: 0,
  });
  sh2481.steps.confirmed = -min(95);
  sh2481.steps.recorded = -min(95);
  sh2481.steps.picked = -min(70);
  sh2481.steps.loaded = -min(52);
  sh2481.steps.transit = -min(48);
  sh2481.status = 'arriving';
  const startX = -58;
  const roadZ = 60.75;
  const chain = [{ x: startX, z: roadZ }];
  let cx = startX;
  for (const l of spec.links) {
    cx -= l;
    chain.push({ x: cx, z: roadZ });
  }
  const t2481 = createTruck(s, {
    id: TUTORIAL_TRUCK,
    carrierId: 'atlas',
    driver: 'Maya Okafor',
    plate: 'ATF-2481',
    kind,
    direction: 'inbound',
    shipmentId: sh2481.id,
    origin: from2481,
    destination: s.siteName,
    eta: 9,
    spawnAt: 0,
    deadline: sh2481.deadline,
    fromSide: -1,
    exitSide: -1,
    pts: chain,
  });
  t2481.capacity = spec.capacity[1];
  t2481.spawned = true;
  t2481.speed = 9;
  t2481.tutorial = opts.tutorial;
  t2481.motion = makeMotion(roadToGate(spec, -1, chain[0]!), false, 'gateStop');
  setTruckStatus(t2481, 'approaching', 0);
  t2481.note = 'On the road to the gate';
  sh2481.truckId = t2481.id;
  for (const line of sh2481.lines) {
    for (let k = 0; k < line.pallets; k++) {
      const p = createPallet(s, line.sku, { kind: 'truck', truckId: t2481.id });
      p.shipmentId = sh2481.id;
      t2481.cargo.push(p.id);
      sh2481.palletIds.push(p.id);
    }
  }

  // --- TRK-2489: outbound, waiting in staging; its order is staged at Dock 3 (the unit's at Dock 1) -----------
  const stageDock = unit ? 'D1' : 'D3';
  const lines2489 = unit
    ? [
        { sku: 'GLV-N', pallets: 2 },
        { sku: 'BX-M', pallets: 2 },
      ]
    : [
        { sku: 'GLV-N', pallets: 3 },
        { sku: 'BX-M', pallets: 2 },
      ];
  const n2489 = lines2489.reduce((a, l) => a + l.pallets, 0);
  const sh2489 = createShipment(s, {
    id: 'SHP-78450',
    type: 'outbound',
    carrierId: 'wareflow',
    customer: 'Oakridge Market',
    origin: s.siteName,
    destination: 'Oakridge',
    lines: lines2489,
    eta: -min(6),
    deadline: min(48) + min(55),
    priority: 'express',
    revenue: Math.round(n2489 * 72 * 1.35),
    penalty: Math.round(n2489 * 72 * 1.35 * 0.45),
    transitTime: min(55),
  });
  sh2489.steps.confirmed = -min(44);
  sh2489.steps.picked = -min(9);
  sh2489.status = 'picked';
  sh2489.released = true;
  sh2489.plannedDock = stageDock;
  sh2489.picked = n2489;
  const stall = 1;
  const t2489 = createTruck(s, {
    id: 'TRK-2489',
    carrierId: 'wareflow',
    driver: 'Kenji Mori',
    plate: 'WFL-2489',
    kind,
    direction: 'outbound',
    shipmentId: sh2489.id,
    origin: s.siteName,
    destination: 'Oakridge',
    eta: -min(6),
    spawnAt: -1,
    deadline: sh2489.deadline,
    fromSide: 1,
    exitSide: 1,
    pts: stallChain(spec, stall),
  });
  sh2489.truckId = t2489.id;
  t2489.spawned = true;
  t2489.checkedIn = true;
  t2489.stall = stall;
  s.stalls[stall] = t2489.id;
  t2489.gateInAt = -min(7);
  t2489.waitStartAt = -min(6);
  t2489.goal = { kind: 'stall', stall };
  setTruckStatus(t2489, 'queued', -min(6));
  t2489.note = waitingForDockNote(s);
  // at Dock 1 the order keeps clear of TRK-2206's last pallet (S-D1-3)
  const stageIds = unit ? ['S-D1-0', 'S-D1-1', 'S-D1-2', 'S-D1-4'] : ['S-D3-0', 'S-D3-1', 'S-D3-2', 'S-D3-3', 'S-D3-4'];
  const stageSkus = lines2489.flatMap((l) => Array.from({ length: l.pallets }, () => l.sku));
  stageIds.forEach((sid, k) => {
    const p = createPallet(s, stageSkus[k]!, { kind: 'slot', slotId: sid });
    p.shipmentId = sh2489.id;
    s.slots[sid]!.palletId = p.id;
    sh2489.palletIds.push(p.id);
  });

  // --- Two earlier outbound loads still on the road (revenue lands soon) ----------------
  const inTransit = [
    { id: 'SHP-78431', customer: 'Sunvale Grocers', place: 'Sunvale', pallets: unit ? 4 : 6, sku: 'WTR-24', deliverIn: 9, carrier: 'wareflow' },
    { id: 'SHP-78437', customer: 'Clearwater Clinic', place: 'Clearwater', pallets: unit ? 3 : 4, sku: 'GLV-N', deliverIn: 26, carrier: 'meridian' },
  ];
  for (const o of inTransit) {
    const sh = createShipment(s, {
      id: o.id,
      type: 'outbound',
      carrierId: o.carrier,
      customer: o.customer,
      origin: s.siteName,
      destination: o.place,
      lines: [{ sku: o.sku, pallets: o.pallets }],
      eta: -min(80),
      deadline: min(o.deliverIn + 15),
      priority: 'standard',
      revenue: o.pallets * 72,
      penalty: Math.round(o.pallets * 72 * 0.45),
      transitTime: min(45),
    });
    sh.status = 'inTransit';
    sh.released = true;
    sh.picked = o.pallets;
    sh.loaded = o.pallets;
    sh.steps = { confirmed: -min(150), picked: -min(95), loaded: -min(52), transit: -min(45 - o.deliverIn), delivered: null };
    sh.deliverAt = min(o.deliverIn);
    sh.dockId = 'D2';
  }

  s.metrics.stockAtDayStart = Object.values(s.pallets)
    .filter((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack')
    .reduce((a, p) => a + p.recordedUnits, 0);
  // SKUs that start below their reorder point are listed once in the bell
  // (no pop-up at t=0); the live alert fires again only after they recover.
  const inv0 = computeInventory(s, L);
  for (const sku of s.activeSkus) {
    const pr = product(sku);
    if ((inv0[sku]?.quantity ?? 0) < pr.reorderThreshold) {
      s.lowStockAlerted.push(sku);
      s.notifications.unshift({
        id: `N-0-${sku}`,
        t: 0,
        severity: 'warning',
        title: `Low stock: ${pr.name}`,
        body: `${inv0[sku]?.quantity ?? 0} units in storage (reorder point ${pr.reorderThreshold}). Reorder from the Inventory list.`,
        entity: null,
        read: false,
      });
    }
  }
  s.notifications.unshift({
    id: 'N-0',
    t: 0,
    severity: 'info',
    title: 'Shift started',
    body: unit
      ? `${s.siteName}: a small parcel hub with 2 van doors for the orders, an inbound conveyor door, 2 forklifts and ${s.metrics.stockAtDayStart.toLocaleString('en-US')} units in stock. Grow it to take lorries, then artics.`
      : `${s.siteName}: 3 docks, 2 forklifts, ${s.metrics.stockAtDayStart.toLocaleString('en-US')} units in stock.`,
    entity: null,
    read: false,
  });
  // the opening shipments belong to the starter clients
  adoptShipments(s);
  // a dock checker for every door, and a sorter on every shift; deliveries ride the conveyor from the inbound door
  if (unit) {
    s.staffing = emptyStaffing(L.docks.length);
    withSorters(s);
    openWithConveyors(s, 1);
  }
  // the day shift's crew at their posts: FL-01 and FL-02 keep their operators
  crewAtPosts(s, L, true);
  return s;
}

export interface SiteOpening {
  seed: number;
  /** Network clock: a new site starts in step with the others. */
  time: number;
  tick: number;
  day: number;
  cash: number;
  reputation: number;
  progress: GameState['progress'];
  /** Operating preferences carried over from the site the player is running. */
  settings?: Partial<GameState['settings']>;
}

/**
 * A newly opened site (Riverside, Eastport, Regional): its fixtures, fleet and
 * stock from the site catalogue, the first contracts already booked so the
 * yard comes alive within minutes, and the opening cost on its ledger.
 */
/**
 * The small unit as a career started between 1.7 and the parcel hub has it: the classic building with its sorting
 * area, a conveyor at Dock 2 and Dock 1 loading orders. A new career opens as a hub (its inbound door in the north
 * wall); this turns a fresh unit back into the older one, for the tests of that building and the peaks suite's A/B.
 */
export function toClassicUnit(s: GameState): GameState {
  s.building = { size: 1, expansions: 0, sorting: true };
  for (const id of Object.keys(s.docks)) if (id.startsWith('N')) delete s.docks[id];
  for (const d of Object.values(s.docks)) {
    delete d.side;
    delete d.conveyor;
    delete d.beltAt;
    d.mode = 'outbound';
  }
  const d2 = s.docks.D2!;
  d2.conveyor = 'fitted';
  d2.mode = 'inbound';
  d2.beltAt = s.time;
  for (const m of Object.values(s.staff ?? {})) if (m.post?.kind === 'dock' && !s.docks[m.post.id]) m.post = null;
  return s;
}

export function createSiteState(siteId: SiteId, o: SiteOpening): GameState {
  const site = siteDef(siteId);
  const s = emptyState(o.seed, siteId);
  // a site opened now opens at its size as a parcel hub, with the fixtures that size gives it, its sort hall and its
  // inbound conveyor doors
  s.building = newHubBuilding(site.size);
  s.time = o.time;
  s.tick = o.tick;
  s.day = o.day;
  s.progress = o.progress;
  s.reputation = o.reputation;
  s.economy.cash = o.cash;
  s.settings = { ...s.settings, autopilot: true, ...o.settings };
  s.scheduler.nextEventAt = o.time + EVENTS.firstAfter;
  s.contracts = emptyContracts(o.time);
  const starters = signStarters(s, siteId);
  s.lastCapacityAlert = o.time - 1000;
  s.lastQueueAlert = o.time - 1000;
  s.metrics.lastSampleAt = o.time;
  const L = syncLayoutState(s);
  // (a classic building would get its conveyors here, at the docks nearest the sorting area; the hub's inbound
  // doors come with theirs, so the first order is planned at a door the forklifts load at)
  openWithConveyors(s, L.docks.length >= 4 ? 2 : 1);
  s.lowStockAlerted = [];
  const ctx = makeContext(s, [], TICK);

  seedStock(s, L, site.stock);

  // forklifts parked along the cross aisle, charged and ready
  for (let i = 0; i < site.forklifts; i++) {
    const spot = L.parkSpots[i % L.parkSpots.length]!;
    const f = createForklift(s, i + 1, spot.x, spot.z, HEADINGS.north);
    f.parked = Math.abs(INTERIOR.crossZ - spot.z);
    f.parkedAt = `P:${spot.x}`;
    f.battery = 78 + Math.round(nextRandom(s) * 20);
    f.homeZone = forkliftHomeZone(forkliftDocks(L).length, i + 1);
    f.idleSince = o.time;
  }

  // the opening clients' first trucks: a delivery due shortly and an order to pick
  const first = starters[0];
  if (first) {
    scheduleInbound(ctx, { booking: contractBooking(first), etaMinutes: 4 });
    scheduleOutbound(ctx, { booking: contractBooking(starters[1] ?? first), etaMinutes: 10 });
  }

  if (site.openCost > 0) spend(ctx, site.openCost, `Opened ${site.short}`, 'purchase');
  s.metrics.stockAtDayStart = Object.values(s.pallets)
    .filter((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack')
    .reduce((a, p) => a + p.recordedUnits, 0);
  const inv0 = computeInventory(s, L);
  for (const sku of s.activeSkus) if ((inv0[sku]?.quantity ?? 0) < product(sku).reorderThreshold) s.lowStockAlerted.push(sku);
  s.notifications.unshift({
    id: 'N-0',
    t: o.time,
    severity: 'success',
    title: `${site.name} is open`,
    body: `${L.docks.length} docks, ${site.forklifts} forklifts, ${s.metrics.stockAtDayStart.toLocaleString('en-US')} units in stock. The yard autopilot is on.`,
    entity: null,
    read: false,
  });
  // a dock checker for every door and a sorter on every shift; the crew of the shift on the clock is already at work
  s.staffing = emptyStaffing(L.docks.length);
  withSorters(s);
  crewAtPosts(s, L);
  return s;
}

/**
 * A sorter on every shift, for a site that opens with its sorting area; two at a parcel hub, where the sorters scan
 * at the chute bank and push the cages to the holding rows (one scans while the other is away with a cage).
 */
function withSorters(s: GameState): void {
  const n = hubSorters(s);
  for (const shift of Object.values(s.staffing.roster.counts)) shift.sorter = Math.max(n, shift.sorter);
}

/**
 * Sorters a shift a site opens with: one; at a hub two more than its size (three at the unit, four at a warehouse
 * and at a distribution centre: they push the cages as well as scan them), with room under the most a shift can
 * have for the player to add one.
 */
export function hubSorters(s: GameState): number {
  return s.building?.hub ? Math.min(STAFF.maxSorters - 1, 2 + s.building.size) : 1;
}
