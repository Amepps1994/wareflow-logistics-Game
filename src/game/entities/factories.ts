/** Typed constructors and id helpers for simulation entities. */
import type {
  Forklift,
  GameState,
  Pallet,
  PalletLocation,
  Priority,
  Shipment,
  ShipmentLine,
  ShipmentType,
  Task,
  TaskEndpoint,
  TaskType,
  Truck,
  TruckDirection,
  TruckKind,
  Vec2,
} from '../../types/game';
import { FORKLIFT_MODELS, OPERATORS } from '../../data/carriers';
import { product } from '../../data/products';
import { TRUCK_SPECS } from '../config/vehicles';
import { nextRandom } from '../simulation/rng';
import { NOT_SET } from '../../utils/format';

export function nextTruckId(s: GameState): string {
  s.counters.truck += 1 + Math.floor(nextRandom(s) * 3);
  return `TRK-${s.counters.truck}`;
}
export function nextShipmentId(s: GameState): string {
  s.counters.shipment += 1 + Math.floor(nextRandom(s) * 4);
  return `SHP-${s.counters.shipment}`;
}
export function nextPalletId(s: GameState): string {
  s.counters.pallet += 1;
  return `PAL-${s.counters.pallet}`;
}
export function nextTaskId(s: GameState): string {
  s.counters.task += 1;
  return `T-${s.counters.task}`;
}
export function nextEventId(s: GameState): string {
  s.counters.event += 1;
  return `EV-${s.counters.event}`;
}
export function nextNotificationId(s: GameState): string {
  s.counters.notification += 1;
  return `N-${s.counters.notification}`;
}
export function nextLot(s: GameState): string {
  s.counters.lot += 1 + Math.floor(nextRandom(s) * 7);
  return `L${2600 + Math.floor(s.counters.lot / 1000)}-${String(s.counters.lot % 1000).padStart(3, '0')}`;
}

export function createPallet(s: GameState, sku: string, loc: PalletLocation, units?: number): Pallet {
  const id = nextPalletId(s);
  const u = units ?? product(sku).unitsPerPallet;
  const p: Pallet = {
    id,
    sku,
    units: u,
    recordedUnits: u,
    lot: nextLot(s),
    receivedAt: s.time,
    loc,
    shipmentId: null,
    taskId: null,
    damaged: false,
    variant: nextRandom(s),
  };
  s.pallets[id] = p;
  return p;
}

export interface ShipmentInit {
  id?: string;
  type: ShipmentType;
  carrierId: string;
  customer: string;
  origin: string;
  destination: string;
  lines: ShipmentLine[];
  eta: number;
  deadline: number;
  priority: Priority;
  revenue: number;
  penalty: number;
  transitTime: number;
}

export function createShipment(s: GameState, init: ShipmentInit): Shipment {
  const id = init.id ?? nextShipmentId(s);
  const total = init.lines.reduce((a, l) => a + l.pallets, 0);
  const sh: Shipment = {
    id,
    type: init.type,
    carrierId: init.carrierId,
    customer: init.customer,
    origin: init.origin,
    destination: init.destination,
    lines: init.lines,
    totalPallets: total,
    picked: 0,
    loaded: 0,
    short: 0,
    eta: init.eta,
    deadline: init.deadline,
    status: init.type === 'inbound' ? 'inTransit' : 'orderConfirmed',
    priority: init.priority,
    truckId: null,
    dockId: null,
    plannedDock: null,
    revenue: init.revenue,
    penalty: init.penalty,
    createdAt: s.time,
    steps: { confirmed: s.time, picked: null, loaded: null, transit: null, delivered: null },
    transitTime: init.transitTime,
    deliverAt: 0,
    late: false,
    revenueEarned: 0,
    penaltyCharged: 0,
    palletIds: [],
    released: false,
    damagedShipped: 0,
    delays: {},
    contractId: null,
    collection: false,
  };
  s.shipments[id] = sh;
  return sh;
}

export interface TruckInit {
  id?: string;
  carrierId: string;
  driver: string;
  plate: string;
  kind: TruckKind;
  direction: TruckDirection;
  shipmentId: string;
  origin: string;
  destination: string;
  eta: number;
  spawnAt: number;
  deadline: number;
  fromSide: -1 | 1;
  exitSide: -1 | 1;
  pts: Vec2[];
}

export function createTruck(s: GameState, init: TruckInit): Truck {
  const id = init.id ?? nextTruckId(s);
  const spec = TRUCK_SPECS[init.kind];
  const t: Truck = {
    id,
    carrierId: init.carrierId,
    driver: init.driver,
    plate: init.plate,
    kind: init.kind,
    direction: init.direction,
    shipmentId: init.shipmentId,
    origin: init.origin,
    destination: init.destination,
    cargo: [],
    capacity: spec.capacity[1],
    eta: init.eta,
    spawnAt: init.spawnAt,
    deadline: init.deadline,
    assignedDock: null,
    clearingDock: null,
    stall: null,
    status: 'scheduled',
    statusSince: s.time,
    delayMinutes: 0,
    condition: 70 + Math.floor(nextRandom(s) * 30),
    priority: false,
    hold: false,
    manual: false,
    spawned: false,
    checkedIn: false,
    fromSide: init.fromSide,
    exitSide: init.exitSide,
    goal: { kind: 'gate' },
    pts: init.pts.map((p) => ({ ...p })),
    prevPts: init.pts.map((p) => ({ ...p })),
    motion: null,
    speed: 0,
    blockedFor: 0,
    ghostUntil: 0,
    timer: 0,
    gateInAt: NOT_SET,
    dockedAt: NOT_SET,
    waitStartAt: NOT_SET,
    waitTotal: 0,
    lastProgressAt: s.time,
    detentionCharged: 0,
    doors: 0,
    livery: nextRandom(s),
    note: '',
    waitCause: null,
    tutorial: false,
  };
  s.trucks[id] = t;
  return t;
}

export function createTask(
  s: GameState,
  type: TaskType,
  from: TaskEndpoint,
  to: TaskEndpoint,
  opts: Partial<Pick<Task, 'palletId' | 'shipmentId' | 'truckId' | 'dockId' | 'priority' | 'manual' | 'destSlot'>> = {},
): Task {
  const id = nextTaskId(s);
  const task: Task = {
    id,
    type,
    status: 'pending',
    priority: opts.priority ?? 50,
    palletId: opts.palletId ?? null,
    shipmentId: opts.shipmentId ?? null,
    truckId: opts.truckId ?? null,
    dockId: opts.dockId ?? null,
    from,
    to,
    forkliftId: null,
    createdAt: s.time,
    startedAt: -1,
    destSlot: opts.destSlot ?? null,
    manual: opts.manual ?? false,
    blockedReason: '',
  };
  s.tasks[id] = task;
  if (task.palletId) {
    const p = s.pallets[task.palletId];
    if (p) p.taskId = id;
  }
  return task;
}

export function createForklift(s: GameState, index: number, x: number, z: number, heading: number): Forklift {
  const id = `FL-${String(index).padStart(2, '0')}`;
  const f: Forklift = {
    id,
    operator: OPERATORS[(index - 1) % OPERATORS.length]!,
    model: FORKLIFT_MODELS[(index - 1) % FORKLIFT_MODELS.length]!,
    x,
    z,
    heading,
    prevX: x,
    prevZ: z,
    prevHeading: heading,
    fork: 0.18,
    prevFork: 0.18,
    status: 'idle',
    taskId: null,
    battery: 100,
    capacity: 1,
    carried: null,
    efficiency: 0.6,
    homeZone: 'Dock area',
    steps: [],
    stepIndex: 0,
    stepProgress: 0,
    locks: [],
    waitingFor: null,
    blockedFor: 0,
    ghostUntil: 0,
    speed: 0,
    brokenUntil: 0,
    chargerId: null,
    chargeTarget: 0,
    movesToday: 0,
    busyTime: 0,
    totalTime: 0,
    distanceToday: 0,
    manual: false,
    parkedAt: null,
    chargeAfterJob: false,
    holdX: null,
    parked: 0,
    driverId: null,
    idleSince: 0,
  };
  s.forklifts[id] = f;
  return f;
}

export function randomPlate(s: GameState): string {
  const L = 'ABCDEFGHJKLMNPRSTUVWXYZ';
  const c = () => L[Math.floor(nextRandom(s) * L.length)]!;
  return `${c()}${c()}${c()}-${String(1000 + Math.floor(nextRandom(s) * 9000))}`;
}
