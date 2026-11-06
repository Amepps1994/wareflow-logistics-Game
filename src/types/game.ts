/**
 * WareFlow core data model.
 *
 * The whole simulation is one plain, JSON-serialisable `GameState` object.
 * Systems mutate it in place on every fixed tick; React never owns it. Nothing
 * in here may hold class instances, functions or Three.js objects, so a save
 * is simply `JSON.stringify(state)`.
 */

export interface Vec2 {
  x: number;
  z: number;
}

// ---------------------------------------------------------------------------
// Products & inventory
// ---------------------------------------------------------------------------

export type StorageType = 'general' | 'fragile' | 'cold' | 'hazard' | 'oversize';

/** Visual style of a pallet load; picks the instanced mesh it is drawn with (mail and parcels come in roll cages). */
export type LoadStyle = 'cartons' | 'crates' | 'wrapped' | 'drums' | 'frozen' | 'helmets' | 'machinery' | 'fragile' | 'mailbags' | 'parcels';

/**
 * What a delivery or an order is made of, as the client sees it: sacks of mail, parcels, or goods (pallets of a
 * product). Each product is one of them; mail and parcels travel in roll cages, a cage to a pallet position.
 */
export type Freight = 'mail' | 'parcels' | 'goods';

export interface Product {
  sku: string;
  name: string;
  category: string;
  freight: Freight;
  /** Units on a full pallet. */
  unitsPerPallet: number;
  /** Kilograms per unit. */
  unitWeight: number;
  /** Dollar value of one unit (used for shrinkage / damage write-offs). */
  unitValue: number;
  storage: StorageType;
  /** Low-stock threshold in units. */
  reorderThreshold: number;
  style: LoadStyle;
  /** Network level at which contracts for this product start to appear. */
  unlockLevel: number;
}

/** Derived per-SKU inventory view (computed from pallets, never stored). */
export interface InventoryEntry {
  sku: string;
  /** System (recorded) units in storage — what the WMS believes. */
  quantity: number;
  /** Physical units actually in storage. */
  physical: number;
  /** Pallets in rack storage. */
  pallets: number;
  /** Pallets in storage already allocated to outbound orders. */
  reserved: number;
  /** Units on inbound trucks that have not been put away yet. */
  incoming: number;
  /** Units picked/staged for outbound but not loaded yet. */
  staged: number;
}

// ---------------------------------------------------------------------------
// Pallets & storage
// ---------------------------------------------------------------------------

export type PalletLocation =
  | { kind: 'truck'; truckId: string }
  | { kind: 'slot'; slotId: string }
  | { kind: 'forklift'; forkliftId: string }
  /** A roll cage pushed by a member of staff (a hub's sorter, from the chute bank to a holding row or the repack bench). */
  | { kind: 'staff'; memberId: string }
  /**
   * On an inbound conveyor (layout/conveyors.ts): on segment `seg`, `s` metres along it (`ps` where it was last tick,
   * for drawing), unloaded at dock `dockId`. `lane` is the sort lane it has been given once it reaches the sorting
   * area (reserved for it), and `held` how long it has stood at the end of its segment waiting to join the next.
   */
  | { kind: 'conveyor'; dockId: string; seg: string; s: number; ps: number; lane: string | null; held: number };

export interface Pallet {
  id: string;
  sku: string;
  /** Physical units on the pallet. */
  units: number;
  /** Units the system has on record (differs after shrinkage until recounted). */
  recordedUnits: number;
  lot: string;
  receivedAt: number;
  loc: PalletLocation;
  /** Outbound shipment this pallet is allocated to (or inbound it arrived on). */
  shipmentId: string | null;
  /** Task currently responsible for moving this pallet. */
  taskId: string | null;
  damaged: boolean;
  /** Visual variation seed (0..1). */
  variant: number;
  /** Scanned, checked and labelled in the sorting area: its records are right and it is put away by demand (staffSystem). */
  sorted?: boolean;
  /** Repacked at the hub's repack bench after arriving damaged: sound again, no claim on delivery (staffSystem). */
  repacked?: boolean;
}

/**
 * A rack position, a staging position by a dock door, a lane in the sorting area (deliveries wait there to be
 * scanned), a position on the parcel hub's repack bench (a damaged cage is repacked there) or one in its holding strip
 * (a sorted cage waits there for its van's door).
 */
export type SlotKind = 'rack' | 'stage' | 'sort' | 'repack' | 'hold';
export type SlotZone = 'general' | 'cold' | 'hazard';

/** Dynamic occupancy for a storage location; geometry lives in the layout. */
export interface SlotState {
  palletId: string | null;
  /** Task that has reserved this slot as its destination. */
  reservedBy: string | null;
}

// ---------------------------------------------------------------------------
// Vehicles
// ---------------------------------------------------------------------------

export type TruckKind = 'van' | 'box' | 'semi';

export type TruckStatus =
  | 'scheduled' // booked, still off the map
  | 'delayed' // booked and running late, off the map
  | 'approaching' // on the public road heading for the gate
  | 'waitingAtGate'
  | 'queued' // parked in staging waiting for a dock (or, at a hub, on the north dock lane for the inbound door it is queued for)
  | 'movingToDock'
  | 'docking' // reversing onto the dock
  | 'loading'
  | 'unloading'
  | 'waiting' // docked but blocked (no stock, storage full, held)
  | 'leaving'
  | 'inTransit' // left the site with an outbound load
  | 'completed';

export type TruckDirection = 'inbound' | 'outbound';

/** Where the truck is going right now (drives the route builder). */
export type TruckGoal =
  | { kind: 'none' }
  | { kind: 'gate' }
  | { kind: 'dock'; dockId: string }
  | { kind: 'stall'; stall: number }
  | { kind: 'exit' };

export interface TruckMotion {
  /** Polyline the lead point follows. */
  path: Vec2[];
  /** Cumulative lengths for `path`. */
  cum: number[];
  /** Distance of the lead point along the path. */
  s: number;
  /** When true the rear of the vehicle leads (reversing). */
  reverse: boolean;
  /** What happens when the end of the path is reached. */
  onArrive: 'gateStop' | 'stallPark' | 'dockApproach' | 'docked' | 'exitGate' | 'despawn' | 'none';
  /** Stop before this distance along the path (exit gate check), or -1. */
  holdAt: number;
  /** True while the alignment assist should pull the chain onto the dock axis. */
  docking: boolean;
  /** Dock axis used by the docking assist. */
  dockX: number;
}

export interface Truck {
  id: string;
  carrierId: string;
  driver: string;
  plate: string;
  kind: TruckKind;
  direction: TruckDirection;
  shipmentId: string;
  origin: string;
  destination: string;
  /** Pallet ids on board, in loading order. */
  cargo: string[];
  capacity: number;
  /** Booked arrival at the gate (sim seconds). */
  eta: number;
  /** Sim time when it should appear on the road. */
  spawnAt: number;
  /** Hard deadline for its shipment's handling at this site. */
  deadline: number;
  assignedDock: string | null;
  /** Dock it has just pulled out of: held until the truck is clear of the door's approach, so the next truck cannot box it in. */
  clearingDock: string | null;
  stall: number | null;
  status: TruckStatus;
  statusSince: number;
  /** Arrival delay in game minutes (traffic etc.). */
  delayMinutes: number;
  /** Game minutes lost on the road to rain, fog or snow (systems/weatherSystem.ts); missing on a truck from before weather. */
  weatherMinutes?: number;
  /** 0..100 vehicle condition (cosmetic + damage risk). */
  condition: number;
  priority: boolean;
  hold: boolean;
  /** Player instructed this truck explicitly (autopilot leaves it alone). */
  manual: boolean;
  spawned: boolean;
  checkedIn: boolean;
  /** Road side it arrives from / leaves towards (-1 west, 1 east). */
  fromSide: -1 | 1;
  exitSide: -1 | 1;
  goal: TruckGoal;
  /** Chain points: [front axle, (fifth wheel), rear axle]. */
  pts: Vec2[];
  prevPts: Vec2[];
  motion: TruckMotion | null;
  speed: number;
  /** Seconds this truck has been stopped by traffic. */
  blockedFor: number;
  /** Ignore traffic until this sim time (deadlock breaker). */
  ghostUntil: number;
  /** Vehicle currently stopping this truck (traffic cycle detection). */
  blockedBy?: string | null;
  /** While ghosting, the one vehicle this truck may pass through. */
  ghostOf?: string | null;
  /** Start time of the current timed wait (gate check-out etc.). */
  timer: number;
  /** Sim time when it passed the entry gate, or -1. */
  gateInAt: number;
  dockedAt: number;
  /** Time it first started waiting for a dock, or -1. */
  waitStartAt: number;
  /** Accumulated waiting time (s) for metrics. */
  waitTotal: number;
  /** Time the current dock operation progressed last (for stall detection). */
  lastProgressAt: number;
  /** Detention cost already charged for this truck. */
  detentionCharged: number;
  /** Rear door animation 0 (closed) .. 1 (open). */
  doors: number;
  /** Livery variant chosen at creation. */
  livery: number;
  /** Notes shown in the detail panel (why it waits etc.). */
  note: string;
  /** Why it is held at the door while its status is 'waiting'. */
  waitCause: DelayCause | null;
  /** Tutorial focus truck: autopilot must not touch it. */
  tutorial: boolean;
  /** The player was told that this truck, under their orders and short of stock, has missed its departure. */
  missedDepartureNoticed?: boolean;
  /** Its booked arrival was moved in the Dock schedule (systems/appointments.ts); missing while it keeps its first booking. */
  appointment?: TruckAppointment;
}

/**
 * A booked arrival the site moved before the truck set off (systems/appointments.ts): the first booking, so the move
 * can be undone, and what the changes took from the day's allowance or cost. The deadline never moves with it.
 */
export interface TruckAppointment {
  /** Booked arrival at the gate, and the time it was to set off on the public road, before the first change. */
  bookedEta: number;
  bookedSpawnAt: number;
  /** Changes made to this booking, and the sim time of the last. */
  changes: number;
  changedAt: number;
  /** Changes it took from the day's free allowance (given back if it is undone), and carrier fees paid for the rest. */
  free: number;
  fees: number;
  /** Game day of the free changes (an undo on a later day gives back nothing). */
  day: number;
}

/** The site's rebookings today (systems/appointments.ts); missing in a save from before the Dock schedule. */
export interface AppointmentBook {
  /** Game day the counts are for: a new day starts them again. */
  day: number;
  /** Changes made within the day's free allowance, and charged ones. */
  free: number;
  charged: number;
  /** Carrier fees paid today. */
  fees: number;
  /** Arrivals moved later and earlier today (undone ones taken off). */
  later: number;
  earlier: number;
}

export type ForkliftStatus =
  | 'idle'
  | 'moving'
  | 'pickingUp'
  | 'carrying'
  | 'droppingOff'
  | 'charging'
  /** Waiting its turn for a one-forklift lane (a dock, an aisle) that another forklift is using. */
  | 'queued'
  /** Held up by traffic on the move. */
  | 'blocked'
  | 'broken';

/** One primitive step of a forklift job. The task system compiles tasks into these. */
export type ForkliftStep =
  | {
      op: 'drive';
      path: Vec2[];
      /** Pulling forward from where it stood idle, out of the way of a forklift held up behind it (one holding position for the player keeps its hold through a breakdown then). */
      makeWay?: true;
    }
  | { op: 'turn'; heading: number }
  | { op: 'advance'; dist: number }
  | { op: 'fork'; height: number }
  | {
      op: 'acquire';
      zone: string;
      wait: Vec2;
      /** Waits inside the lane it is leaving (no room to queue on the cross aisle between the two). */
      hold?: boolean;
      /** Waits where it stands before setting off (parked, plugged in or already on the cross aisle). */
      start?: boolean;
      /** Already moved to a good spot to wait: wait here whatever. */
      settled?: boolean;
      /** Destination node of the route this step belongs to, and how many of its steps follow this one. */
      to?: string;
      rest?: number;
    }
  | { op: 'release'; zone: string }
  | { op: 'pick' }
  | { op: 'drop' }
  | { op: 'charge'; chargerId: string }
  | { op: 'scan'; seconds: number }
  /** Manual control: wait with a pallet on the forks for the player's next order. */
  | { op: 'hold'; until: number }
  /** Work out the rest of the current job again from where the forklift now stands (after it pulled out of someone's way). */
  | { op: 'replan' }
  | { op: 'finish' }
  /** At a truck door: the operator checks and signs for the pallet unless a dock checker is there. */
  | { op: 'paperwork'; dockId: string };

/**
 * The right of way through one junction box on the cross aisle: which of its
 * two lanes (cells: 1 the north lane, 2 the south one) the forklift's route
 * uses, and its direction when it drives straight along one lane (+1 east,
 * -1 west; 0 for a turn, which takes both).
 */
export interface JunctionHold {
  box: string;
  cells: number;
  dir: number;
  /** Its body has been inside the box (it lets go once the body is out again). */
  entered: boolean;
  /** Sim time it was given the box. */
  at: number;
}

/** A forklift stopped short of a junction box, waiting for the box to clear (first come, first served). */
export interface JunctionWait {
  box: string;
  cells: number;
  dir: number;
  since: number;
}

export interface Forklift {
  id: string;
  operator: string;
  model: string;
  x: number;
  z: number;
  heading: number;
  prevX: number;
  prevZ: number;
  prevHeading: number;
  /** Fork height above the floor (m). */
  fork: number;
  prevFork: number;
  status: ForkliftStatus;
  taskId: string | null;
  /** 0..100 */
  battery: number;
  /** Pallets it can carry at once. */
  capacity: number;
  carried: string | null;
  /** Rolling efficiency score 0..1 (busy share × speed). */
  efficiency: number;
  homeZone: string;
  steps: ForkliftStep[];
  /** Progress inside the current step (path index, distance, timer…). */
  stepIndex: number;
  stepProgress: number;
  /** Zone locks currently held. */
  locks: string[];
  /** Zone it is queueing for, if any. */
  waitingFor: string | null;
  blockedFor: number;
  /** Ghost through traffic until this sim time (deadlock breaker). */
  ghostUntil: number;
  /** Forklift standing in its way while it is stopped by traffic. */
  blockedBy?: string | null;
  /** Junction boxes on the cross aisle it has the right of way through (see junctions.ts). */
  junctions?: JunctionHold[];
  /** The junction box it is waiting to drive into, if any. */
  junctionWait?: JunctionWait | null;
  /** Seconds it has stood still mid-drive (whatever it was waiting for); only moving resets it. */
  stalledFor?: number;
  /** Broken down in a lane mouth on the cross aisle: it limps forward to the next clear spot before it stops (see breakDown). */
  pullOver?: boolean;
  speed: number;
  brokenUntil: number;
  chargerId: string | null;
  /** Player asked it to charge to this level. */
  chargeTarget: number;
  movesToday: number;
  busyTime: number;
  totalTime: number;
  distanceToday: number;
  /**
   * Player has taken direct control; autopilot will not assign work. A manual job ends it; after a "drive here"
   * order it holds position until the player resumes automatic work (or it leaves to charge, has nowhere to pull
   * forward to for traffic, or is parked at a shift change with no relief).
   */
  manual: boolean;
  /** Where on the cross aisle (x) a "drive here" order sent it, to carry on to if it has to make way on the way. */
  holdX?: number | null;
  /** Where it is parked (park spot index or charger id), if anywhere. */
  parkedAt: string | null;
  /** A charge the player ordered while it was carrying: it goes once the pallet is down, to the charger named here or (true) to any free one. */
  chargeAfterJob: string | boolean;
  /** Distance it advanced off its lane node into the parking/charger spot. */
  parked: number;
  /** Sim time it became idle (for parking). */
  idleSince: number;
  /** Staff member aboard and driving it; a forklift without one stays parked. */
  driverId: string | null;
  /** The truck it has just loaded a pallet onto: it keeps loading that truck while it has cages ready (taskSystem). */
  loadingTruck?: string | null;
  /** In service until this sim time (it is off the floor as a broken one is; systems/maintenance.ts). */
  serviceUntil?: number;
  /** Sim time its last service ended: faults are caught for SERVICE.coverHours after it. */
  servicedAt?: number;
  /** A service booked for tonight: it starts from this sim time, once the forklift is free. */
  serviceAt?: number;
}

// ---------------------------------------------------------------------------
// Docks, chargers, yard
// ---------------------------------------------------------------------------

export type DockStatus = 'available' | 'reserved' | 'occupied' | 'offline';
export type DockMode = 'any' | 'inbound' | 'outbound';

/**
 * A dock's inbound conveyor (layout/conveyors.ts): 'fitting' while the fitters wait for the door to clear (no new
 * trucks are sent there meanwhile), 'fitted' once it carries deliveries to the sorting area. A conveyor dock takes
 * deliveries only: its lane is the conveyor's, so no forklift works it.
 */
export type DockConveyor = 'fitting' | 'fitted';

/** Which wall a parcel hub's door is in: the outbound doors face the yard (south), the inbound doors the north yard. */
export type DockSide = 'south' | 'north';

export interface Dock {
  id: string;
  number: number;
  /** The wall it is in, at a parcel hub (layout/siteLayout.ts); missing on a dock of the classic building (all in the south wall). */
  side?: DockSide;
  status: DockStatus;
  /** Its inbound conveyor, if one is fitted (or being fitted); missing on a dock without one. */
  conveyor?: DockConveyor;
  /** Sim time the dock crew can lift the next cage or pallet off the truck onto the conveyor. */
  beltAt?: number;
  /** Truck docked at or heading to this dock. */
  truckId: string | null;
  /** Trucks waiting for this specific dock. */
  queue: string[];
  mode: DockMode;
  offlineUntil: number;
  /** Event id of an open fault, if any. */
  faultEventId: string | null;
  trucksToday: number;
  busyTime: number;
  /** Door animation target 0..1. */
  door: number;
}

export interface Charger {
  id: string;
  forkliftId: string | null;
  sessionsToday: number;
  energyToday: number;
}

export interface GateState {
  entryOpen: number;
  exitOpen: number;
  /** Truck currently at the entry barrier. */
  entryTruck: string | null;
}

// ---------------------------------------------------------------------------
// Tasks & shipments
// ---------------------------------------------------------------------------

export type TaskType = 'unload' | 'putaway' | 'pick' | 'load' | 'move' | 'recount';
export type TaskStatus = 'pending' | 'active' | 'done' | 'cancelled';

export type TaskEndpoint =
  | { kind: 'truck'; truckId: string }
  | { kind: 'slot'; slotId: string }
  /** Resolve to a compatible rack slot when the forklift picks up. */
  | { kind: 'storage' }
  /** Resolve to the outbound truck (if docked) or its dock staging. */
  | { kind: 'outbound'; shipmentId: string };

export interface Task {
  id: string;
  type: TaskType;
  status: TaskStatus;
  priority: number;
  palletId: string | null;
  shipmentId: string | null;
  truckId: string | null;
  dockId: string | null;
  from: TaskEndpoint;
  to: TaskEndpoint;
  forkliftId: string | null;
  createdAt: number;
  startedAt: number;
  /** Destination slot reserved for the drop. */
  destSlot: string | null;
  manual: boolean;
  blockedReason: string;
  /**
   * The lane holding this job back in the list while it cannot take another forklift: full (one inside and one on
   * its way), or shut by a forklift broken down in it (taskSystem's LANE_ADMIT). Absent when nothing holds it back,
   * and in saves from before it (judged afresh within a fifth of a second of loading).
   */
  heldBy?: string;
}

export type ShipmentType = 'inbound' | 'outbound';
export type ShipmentStatus =
  | 'orderConfirmed'
  | 'picked'
  | 'loading'
  | 'loaded'
  | 'inTransit'
  | 'arriving'
  | 'unloading'
  | 'delivered'
  | 'delayed'
  | 'cancelled';
export type Priority = 'standard' | 'express' | 'rush';

/**
 * Why a shipment's truck lost time (see delaySystem): late on the road, at the
 * gate, waiting for a dock (none free) or for a dock assignment (one stands
 * free), held up in yard traffic, or at the door waiting for a forklift, for
 * its picks, for stock, for rack space or for a dock repair, or with its jobs held back for a full lane.
 */
export type DelayCause = 'road' | 'weather' | 'gate' | 'dock' | 'assign' | 'traffic' | 'forklift' | 'lanes' | 'picking' | 'stock' | 'storage' | 'fault' | 'sorting';

/**
 * What moved reputation: shipments on time and late, loads short of the order, trucks queued on the public road,
 * damaged goods shipped, rush orders declined, clients lost (walked away or cancelled) and trucks turned away (a delivery
 * refused, an order sent off empty).
 */
export type ReputationCause = 'onTime' | 'late' | 'short' | 'road' | 'damaged' | 'declined' | 'clients' | 'refused' | 'safety';

export interface ShipmentLine {
  sku: string;
  pallets: number;
}

/**
 * When a shipment passed each step of the inbound or outbound flow (ui-model/logisticsSteps.ts lays them out):
 *
 * - inbound: the purchase order (`confirmed`), its order, invoice and receipt recorded (`recorded`), the supplier's
 *   notice that it has shipped (`transit`; `picked` and `loaded` are the supplier's own; logistics coordinators book
 *   it in from that notice, Shipment.advised), its arrival at the gate (`arrived`) and receiving: off the truck,
 *   checked and on its way to storage (`delivered`);
 * - outbound: the customer's order (`confirmed`), order processing: checked and its stock allocated (`processed`),
 *   replenishment: every pallet of it found in stock (`replenished`), picking (`picked`), packing, staging and loading
 *   (`loaded`), and shipping with its documents (`transit`), then delivery at the customer (`delivered`).
 *
 * The four newer steps are missing on shipments from before them.
 */
export interface ShipmentSteps {
  confirmed: number | null;
  picked: number | null;
  loaded: number | null;
  transit: number | null;
  delivered: number | null;
  recorded?: number | null;
  arrived?: number | null;
  processed?: number | null;
  replenished?: number | null;
}

export interface Shipment {
  id: string;
  type: ShipmentType;
  carrierId: string;
  customer: string;
  origin: string;
  destination: string;
  lines: ShipmentLine[];
  totalPallets: number;
  /** Outbound: pallets picked from storage. Inbound: pallets off the truck. */
  picked: number;
  /** Outbound: pallets loaded on the truck. Inbound: pallets put away. */
  loaded: number;
  /** Pallets that could not be allocated (stock-out). */
  short: number;
  eta: number;
  deadline: number;
  status: ShipmentStatus;
  priority: Priority;
  truckId: string | null;
  dockId: string | null;
  /** Dock where outbound pallets are being staged. */
  plannedDock: string | null;
  revenue: number;
  penalty: number;
  createdAt: number;
  steps: ShipmentSteps;
  /** Outbound: sim seconds between departure and delivery. */
  transitTime: number;
  deliverAt: number;
  late: boolean;
  revenueEarned: number;
  penaltyCharged: number;
  /** Pallet ids on this shipment (outbound allocations / inbound cargo). */
  palletIds: string[];
  /** Picking/loading released (outbound). */
  released: boolean;
  /** Damaged pallets that were shipped anyway (claims on delivery). */
  damagedShipped: number;
  /** Time lost per cause (sim seconds) on the way in and on site. */
  delays: Partial<Record<DelayCause, number>>;
  /** Client contract this shipment belongs to (null for one-off loads). */
  contractId: string | null;
  /** Outbound: it left with its shipping documents and tracking for the customer (logistics coordinators), who pays more for it. */
  tracking?: boolean;
  /**
   * Inbound: logistics coordinators booked it in from the supplier's shipping notice, so it checks in quicker and the
   * yard autopilot sends it to a door the moment it is in.
   */
  advised?: boolean;
  /** Inbound: pallets of it cross-docked straight to an order from the sort lanes (never in the racks). */
  crossDocked?: number;
  /** Inbound: every pallet off it has reached the racks or gone to an order (its dock-to-stock time is booked). */
  stocked?: boolean;
  /**
   * Outbound: a client who has gone collecting its leftover stock. It pays a handling fee, has no deadline to
   * miss, and stays out of the on-time record, the client's service level, XP and the shipment counts.
   */
  collection: boolean;
}

// ---------------------------------------------------------------------------
// Economy, metrics, events, progression
// ---------------------------------------------------------------------------

/** 'fee' is a one-off spend by decision (training, repairs, cancellation and reorder fees): it counts in the day's costs and in the fees as well. */
export type LedgerKind = 'revenue' | 'cost' | 'fee' | 'penalty' | 'purchase';

export interface LedgerEntry {
  t: number;
  kind: LedgerKind;
  amount: number;
  label: string;
}

export interface DayRecord {
  day: number;
  revenue: number;
  costs: number;
  penalties: number;
  shipments: number;
  late: number;
  /** Time lost that day by cause (sim seconds). */
  delays?: Partial<Record<DelayCause, number>>;
  /** XP the site's shipments earned that day; missing on days saved before it was kept. */
  xp?: number;
}

export interface Economy {
  cash: number;
  revenueToday: number;
  costsToday: number;
  penaltiesToday: number;
  revenueTotal: number;
  costsTotal: number;
  penaltiesTotal: number;
  /** One-off fees, repairs and training paid today (already part of `costsToday`). */
  feesToday: number;
  /** One-off fees, repairs and training since the site opened (already part of `costsTotal`). */
  feesTotal: number;
  /** Staff wages booked today (already part of `costsToday`; the staff's own `wagesToday` also counts what is not booked yet). */
  wagesPaidToday: number;
  /** Accumulated fractional operating cost not yet booked. */
  costAccumulator: number;
  ledger: LedgerEntry[];
  days: DayRecord[];
}

export interface MetricSample {
  t: number;
  stock: number;
  onTime: number;
  dockUtil: number;
  cash: number;
  throughput: number;
  queue: number;
}

export interface Metrics {
  /** Rolling on-time outcomes, newest last (true = on time). */
  onTimeWindow: boolean[];
  onTimeAtDayStart: number;
  stockAtDayStart: number;
  turnaroundSamples: number[];
  waitSamples: number[];
  dockBusy: number;
  dockTotal: number;
  forkliftBusy: number;
  forkliftTotal: number;
  completedToday: number;
  lateToday: number;
  putawayToday: number;
  outboundTrucksToday: number;
  inboundTrucksToday: number;
  /** Sim timestamps of pallet moves completed recently (for throughput/hour). */
  moveStamps: number[];
  series: MetricSample[];
  lastSampleAt: number;
  /** Units written off or found during recounts today. */
  shrinkToday: number;
  /** Slotting: metres driven for completed put-away, pick and move jobs today, and how many there were. */
  travelToday: number;
  travelMovesToday: number;
  /** The same for the previous day (shown for comparison). */
  travelYesterday: number;
  travelMovesYesterday: number;
  /** Time lost today by cause (sim seconds, over every truck) and today's late shipments by main cause. */
  delayToday: Partial<Record<DelayCause, number>>;
  lateByCause: Partial<Record<DelayCause, number>>;
  /** Reputation gained (+) and lost (−) today by cause; missing in a save from before it was kept. */
  repToday?: Partial<Record<ReputationCause, number>>;
  /** Pallets scanned in the sorting area today; missing in a save from before it. */
  sortedToday?: number;
  /**
   * Forklift seconds today with work in hand (crewed, not broken down, with a job or a trip to make), and those spent
   * waiting for a lane or held up in traffic: how congested the fleet is. Missing in a save from before them.
   */
  forkliftWorkToday?: number;
  forkliftWaitToday?: number;
  /** Cages and pallets the conveyors carried from the docks to the sorting area today; missing in a save from before them. */
  conveyedToday?: number;
  /** Damaged cages repacked at the hub's repack bench today; missing before the hub. */
  repackedToday?: number;
  /** Cages the hub's sorters pushed from the bank to the holding rows (and the repack bench) today. */
  pushedToday?: number;
  /** Sorted cages and pallets sent straight from the sort lanes to an order today (cross-docked); missing in a save from before it. */
  crossDockedToday?: number;
  /** Shipments finished today on time, in full and undamaged (perfect orders); missing in a save from before it was kept. */
  perfectToday?: number;
  /** Recent deliveries' dock-to-stock times (game minutes from the gate to the last pallet stocked), newest last. */
  dockToStockSamples?: number[];
  /** XP this site's shipments earned today; missing in a save from before it was kept. */
  xpToday?: number;
}

export type EventKind =
  | 'rushOrder'
  | 'forkliftBreakdown'
  | 'trafficDelay'
  | 'dockFault'
  | 'inventoryMismatch'
  | 'earlyArrival'
  | 'peakSurge'
  | 'damagedPallet';

export interface EventOption {
  id: string;
  label: string;
  tone: 'primary' | 'neutral' | 'danger';
  hint: string;
  /** What choosing it costs, when it is not free (refused past the credit line). */
  cost?: number;
}

export interface EntityRef {
  kind: EntityKind;
  id: string;
}

export interface GameEvent {
  id: string;
  kind: EventKind;
  title: string;
  message: string;
  severity: 'info' | 'warning' | 'critical';
  createdAt: number;
  expiresAt: number;
  options: EventOption[];
  defaultOption: string;
  resolved: boolean;
  chosen: string | null;
  entity: EntityRef | null;
  data: {
    truckId?: string;
    forkliftId?: string;
    dockId?: string;
    sku?: string;
    units?: number;
    palletId?: string;
    shipmentId?: string;
    amount?: number;
    minutes?: number;
  };
}

export type NotificationSeverity = 'info' | 'success' | 'warning' | 'critical';

/** Where a notification's button goes: the Contracts tab, or the goals list. */
export type NotificationLink = 'contracts' | 'goals' | 'upgrades' | 'staff' | 'performance';

export interface GameNotification {
  id: string;
  t: number;
  severity: NotificationSeverity;
  title: string;
  body: string;
  entity: EntityRef | null;
  link?: NotificationLink;
  read: boolean;
}

export type UpgradeId =
  | 'extraDock'
  | 'inboundDock'
  | 'expandedStorage'
  | 'automatedSorting'
  | 'improvedYard'
  | 'fastCharger'
  | 'opsSoftware'
  | 'coldRoom'
  | 'buyForklift'
  | 'forkliftSpeed'
  | 'forkliftBattery'
  | 'yardTractor'
  | 'trainingCentre'
  /** The site office: desks for the office roles (config/office.ts). */
  | 'siteOffice'
  /** Sort lanes and scan benches in the east hall: deliveries are scanned before they are put away. */
  | 'sortingArea'
  /** More bays in the staff car park (layout/carPark.ts). */
  | 'carPark'
  /** A proper staff breakroom, then a welfare suite (config/welfare.ts). */
  | 'breakroom'
  /** Guard rails and marked walkways between people and forklifts (config/safety.ts). */
  | 'pedestrianBarriers'
  /** Forklift and pedestrian safety training for every crew (config/safety.ts). */
  | 'safetyTraining';

/**
 * What a day's target asks for (config/daily.ts): enough shipments with most on time, a punctual day (nearly all on
 * time over fewer shipments), or a net result for the day.
 */
export type DailyKind = 'shipments' | 'punctual' | 'profit';

/** The day's target (config/daily.ts): shipments to complete by midnight, enough of them on time, or a net result, for a reward. */
export interface DailyTarget {
  /** The day it is for. */
  day: number;
  /** What it asks for; missing on a target from before kinds, which asks for shipments. */
  kind?: DailyKind;
  /** Shipments to complete (none for a profit target). */
  shipments: number;
  /** On-time share needed (0..1; none for a profit target). */
  onTime: number;
  /** A profit target's net result for the day (revenue less costs and penalties), in dollars. */
  net?: number;
  reward: number;
  /** Days met in a row before this one, and the best run so far. */
  streak: number;
  best: number;
}

export interface Progress {
  level: number;
  xp: number;
  /** The level curve the XP was earned under (config/levels XP_CURVE.version); missing in a save from 1.5.2 or before, which is version 1. */
  xpCurve?: number;
  shipmentsCompleted: number;
  /** Today's target; missing until the first is set (after the guided shift, in a save from before targets). */
  daily?: DailyTarget;
  /** Career goals already met (ids from config/goals); missing in a save from before goals. */
  goals?: string[];
  /** Goals a career from before goals had already met when it was first loaded: counted as done, never paid. */
  goalsCarried?: string[];
  /** The peak season's notices (config/peak.ts): the calendar years it was announced for, began in and was reported on; missing before the first. */
  peak?: { announcedYear?: number; startedYear?: number; reportedYear?: number };
  /** Achievements earned (config/achievements.ts ids), with when; missing until the first check. */
  achievements?: { id: string; at: number; day: number }[];
  /** What the shipment system counts for the achievements: on-time shipments by night and in each kind of weather. */
  tally?: { night: number; rain: number; fog: number; snow: number; heat: number };
  /** A debug command (the developer tools) has changed this career: for good, so achievements and leaderboards can leave it out. */
  devToolsUsed: boolean;
}

/**
 * A site's building under the warehouse sizes (config/warehouse.ts): 1 small unit (vans), 2 warehouse (lorries),
 * 3 distribution centre (artics). Missing on a site saved before sizes, which keeps the fixtures it had.
 */
export interface BuildingState {
  size: 1 | 2 | 3;
  /** Times the player has grown this building. */
  expansions: number;
  /**
   * It came with a sorting area and its conveyors (a career or site started since they were built in); missing on
   * one from before, which buys the sorting area as an upgrade.
   */
  sorting?: boolean;
  /**
   * A parcel hub (layout/siteLayout.ts HUB): deliveries come in at conveyor doors in the north wall and ride to the
   * sort hall in the middle, the vans load at the doors in the south wall. Missing on a building from before the hub
   * came (the classic layout, every door in the south wall).
   */
  hub?: boolean;
}

export interface TutorialState {
  active: boolean;
  step: number;
  done: boolean;
  /** The title screen offered the guided shift (New game and Quick start alike); false on saves from before. */
  offered: boolean;
}

export type TaskPolicy = 'balanced' | 'inbound' | 'outbound';

export interface SimSettings {
  autopilot: boolean;
  taskPolicy: TaskPolicy;
  /** Forklifts head to a charger automatically below this battery level. */
  chargeThreshold: number;
  /**
   * Forklifts on one dock door's work at once (taskSystem DOCK_LANE): 2, a relay with one at the door while the other
   * carries the pallet to the racks and back, or 1, which leaves the door idle between trips but keeps the cross aisle
   * calmer. Missing in a save from before the setting: 2.
   */
  forkliftsPerDoor: number;
}

export interface Counters {
  truck: number;
  shipment: number;
  pallet: number;
  task: number;
  event: number;
  notification: number;
  lot: number;
}

export interface Scheduler {
  nextEventAt: number;
  lastEventKinds: EventKind[];
  /** Outstanding extra inbound trucks from a peak surge. */
  surge: number;
}

export type EntityKind =
  | 'truck'
  | 'forklift'
  | 'pallet'
  | 'dock'
  | 'slot'
  | 'stall'
  | 'charger'
  | 'warehouse'
  | 'gate'
  | 'shipment'
  | 'site'
  /** YT-1, the yard tractor (upgrade). */
  | 'tractor'
  /** A member of staff (operator, dock checker, gate clerk). */
  | 'staff';

export interface GameState {
  schema: number;
  seed: number;
  rng: number;
  /** Sim seconds since the save began. */
  time: number;
  tick: number;
  day: number;
  siteId: string;
  siteName: string;
  docks: Record<string, Dock>;
  trucks: Record<string, Truck>;
  forklifts: Record<string, Forklift>;
  pallets: Record<string, Pallet>;
  slots: Record<string, SlotState>;
  tasks: Record<string, Task>;
  shipments: Record<string, Shipment>;
  chargers: Record<string, Charger>;
  /** Staging stall occupancy (truck id per stall). */
  stalls: (string | null)[];
  gate: GateState;
  /** Zone locks for narrow forklift areas: zone -> forklift id. */
  locks: Record<string, string>;
  /** FIFO waiting lists per zone. */
  lockQueue: Record<string, string[]>;
  economy: Economy;
  metrics: Metrics;
  progress: Progress;
  reputation: number;
  upgrades: Partial<Record<UpgradeId, number>>;
  /** The building's size (vans, lorries, artics); missing on a site from before sizes. */
  building?: BuildingState | null;
  events: GameEvent[];
  notifications: GameNotification[];
  scheduler: Scheduler;
  counters: Counters;
  tutorial: TutorialState;
  settings: SimSettings;
  /** Ids of products whose contracts are active at this level. */
  activeSkus: string[];
  gameOver: boolean;
  /** Last time a "storage nearly full" alert fired. */
  lastCapacityAlert: number;
  /** SKUs currently flagged as low stock (alert sent). */
  lowStockAlerted: string[];
  /** Last time a road-queue warning fired. */
  lastQueueAlert: number;
  /**
   * Since when every door an outbound truck could use has held a delivery that cannot unload, with every staging bay
   * full and an outbound truck waiting to load (NOT_SET while it has not).
   */
  yardJamSince: number;
  /** Last time the low-cash warning fired; -1 until it has. */
  cashWarnedAt: number;
  /** Storage strategy (slotting): where put-aways go, product demand, re-slotting. */
  slotting: SlottingState;
  /** The yard tractor, once bought. */
  yard: YardState;
  /** Everyone on this site's payroll by id (ST-001…), on duty or at home. */
  staff: Record<string, StaffMember>;
  /** Shift roster and wage bookkeeping. */
  staffing: Staffing;
  /** Client contracts (where the work comes from) and open offers. */
  contracts: ContractBook;
  /** What the site office did for the business today (config/office.ts); missing in a save from before the office. */
  office: OfficeLedger;
  /** The staff car park (layout/carPark.ts); missing in a save from before it. */
  carPark: CarParkState;
  /** The site's weather, planned a day ahead (systems/weatherSystem.ts); missing in a save from before weather. */
  weather: WeatherState;
  /** Near misses and accidents between people on foot and forklifts (systems/safetySystem.ts); missing in a save from before. */
  safety: SafetyState;
  /** Booked arrivals moved in the Dock schedule today (systems/appointments.ts); missing in a save from before it. */
  appointments: AppointmentBook;
  /** Forklift traffic by zone over the last hours, for the heat map (systems/trafficMeter.ts); missing in a save from before it. */
  traffic: TrafficRecord;
  /** Forklift services and the faults they caught (systems/maintenance.ts); missing in a save from before them. */
  maintenance: MaintenanceRecord;
}

/** The forklift service record: its own random stream (the faults it catches) and a short log. */
export interface MaintenanceRecord {
  /** State of the service's own random stream (seeded from the game's seed on first use). */
  rng: number;
  /** Newest last. */
  log: MaintenanceEntry[];
}

export interface MaintenanceEntry {
  at: number;
  forkliftId: string;
  /** A service booked, done, called off, or a fault caught by one. */
  kind: 'booked' | 'serviced' | 'cancelled' | 'caught';
  /** Dollars paid (a service). */
  cost: number;
}

/**
 * What the forklift lanes went through, in ten-game-minute buckets (systems/trafficMeter.ts): per zone, the sim seconds
 * it was held by a forklift, forklift-seconds spent queueing for it, job-seconds held back by it, and the forklifts that
 * went in. Passive: read once a sim second, never read by the simulation.
 */
export interface TrafficRecord {
  /** Oldest first; the last is the bucket filling now. */
  buckets: TrafficBucket[];
  /** The forklift holding each locked zone at the last reading (to count the ones that went in). */
  holders: Record<string, string>;
}

export interface TrafficBucket {
  /** Bucket number: sim time / TRAFFIC.bucketSeconds, floored. */
  at: number;
  /** Sim seconds read into it. */
  secs: number;
  /** Per zone id: [held, queued, jobs held back, went in]. */
  zones: Record<string, [number, number, number, number]>;
}

export interface SafetyState {
  nearMissesToday: number;
  /** Near misses and accidents since the site opened. */
  nearMisses: number;
  accidents: number;
  /** Game days with an accident, newest last (the last few). */
  accidentDays: number[];
  /** Sim time of the last accident, or -1. */
  lastAccidentAt: number;
}

export interface CarParkState {
  /** People who found the car park full today and parked on the public road. */
  overflowToday: number;
}

// ---------------------------------------------------------------------------
// Weather
// ---------------------------------------------------------------------------

export type WeatherKind = 'clear' | 'overcast' | 'rain' | 'fog' | 'snow' | 'heat';

/** One spell of weather: sim times, and how hard it comes (0..1; its effects scale with it). */
export interface WeatherSpell {
  kind: WeatherKind;
  from: number;
  to: number;
  intensity: number;
}

export interface WeatherState {
  /** Yesterday's, today's and tomorrow's spells in time order, with no gaps between midnight and midnight. */
  spells: WeatherSpell[];
  /** The last game day the spells cover. */
  plannedToDay: number;
  /** Today's midday temperature, °C. */
  tempC: number;
  /** The kind under way, as last announced. */
  current: WeatherKind;
}

// ---------------------------------------------------------------------------
// The site office
// ---------------------------------------------------------------------------

/**
 * What the office staff did today, for the Performance tab: penalties, claims and detention the accountant
 * disputed, running costs they cut, and stock records the IT technician put right from the system.
 */
export interface OfficeLedger {
  disputedToday: number;
  costSavedToday: number;
  recordsFixedToday: number;
  /** What customers paid today for the tracking the logistics coordinators sent with their orders (dollars); missing in a save from before them. */
  trackingToday?: number;
  /** Deliveries booked in today from their suppliers' shipping notices (logistics coordinators); missing in a save from before them. */
  advisedToday?: number;
  /** Sim time of the next records check by IT. */
  nextReconcileAt: number;
}

// ---------------------------------------------------------------------------
// Yard tractor
// ---------------------------------------------------------------------------

export type TractorStatus =
  | 'parked' // in its bay
  | 'driving' // on the way to a dock
  | 'assisting' // beside a dock while a truck reverses onto it
  | 'waiting' // beside a dock, nothing to do
  | 'returning' // on the way back to its bay
  | 'yielding'; // stopped for a truck

/** One stretch of driving: the lead point (front axle, or rear axle when reversing) follows `path`. */
export interface TractorLeg {
  /** The plan step this leg carries out. */
  kind: TractorPlanStep['kind'];
  path: Vec2[];
  cum: number[];
  reverse: boolean;
}

/** What a planned leg is for; paths are built when the leg starts, from where the tractor really is. */
export type TractorPlanStep =
  | { kind: 'backOut'; dir: 1 | -1 }
  | { kind: 'driveTo'; to: string }
  | { kind: 'backOff'; metres: number }
  /** Getting out of a truck's way along a path worked out on the spot (lead axle; reversing or not). */
  | { kind: 'escape'; path: Vec2[]; reverse: boolean };

export interface YardTractor {
  id: string;
  status: TractorStatus;
  /** [front axle, rear axle]. */
  pts: Vec2[];
  prevPts: Vec2[];
  speed: number;
  /** Remaining plan; the first entry is under way when `leg` is set. */
  plan: TractorPlanStep[];
  leg: TractorLeg | null;
  /** Distance of the lead point along the current leg. */
  s: number;
  /** Spot it is parked at ('bay' or a dock gap 'G0'…'G5'), or null while driving. */
  at: string | null;
  /** Spot it is heading for. */
  dest: string | null;
  /** Dock and truck it is helping (or on its way to help). */
  dockId: string | null;
  truckId: string | null;
  /** Sent by the player: stays at that dock until a truck needs it elsewhere. */
  manual: boolean;
  /** Sim time since which no truck has needed it. */
  quietSince: number;
  blockedFor: number;
  ghostUntil: number;
  /** Recent front-axle positions, newest last (for backing off the way it came). */
  trail: Vec2[];
  /** Trucks helped onto a dock today, and the reversing time saved (sim seconds). */
  helpedToday: number;
  savedToday: number;
  /** Trucks already counted today. */
  helped: string[];
}

export interface YardState {
  tractor: YardTractor | null;
}

// ---------------------------------------------------------------------------
// Storage strategy (slotting)
// ---------------------------------------------------------------------------

/** Where put-aways go: the nearest free slot, by demand class, or next to the same product. */
export type SlottingStrategy = 'nearest' | 'demand' | 'grouped';

/** Demand class: A fast movers (half of all picks), B, C slow movers. */
export type DemandClass = 'A' | 'B' | 'C';

/** A forklift job measured for the travel-per-move metric. */
export interface SlottingTrip {
  forkliftId: string;
  type: TaskType;
  /** The forklift's distanceToday and movesToday when the job started, and the day. */
  odo: number;
  moves: number;
  day: number;
}

/** The re-slot move in progress. */
export interface ReslotMove {
  taskId: string;
  palletId: string;
  from: string;
  to: string;
  /** 'forward': a fast mover brought nearer the docks; 'back': a slow mover moved out of prime space. */
  kind: 'forward' | 'back';
}

export interface SlottingState {
  strategy: SlottingStrategy;
  /** Completed outbound picks per SKU, decaying with a half-life of a few game hours. */
  demand: Record<string, number>;
  lastDecayAt: number;
  /** Demand has been seeded from the site's customer mix and stock. */
  seeded: boolean;
  /** Re-slot move under way (one at a time). */
  move: ReslotMove | null;
  /** Sim time the last re-slot move ended (cooldown before the next). */
  lastMoveAt: number;
  /** Re-slot moves completed today and the metres driven for them. */
  movesToday: number;
  reslotTravelToday: number;
  /** Day the daily counters belong to. */
  day: number;
  /** Jobs being measured for the travel metric, by task id. */
  trips: Record<string, SlottingTrip>;
}

/** Transient effects the simulation emits for the UI/audio (not saved). */
export type SimEffect =
  | { type: 'toast'; severity: NotificationSeverity; title: string; body?: string; entity?: EntityRef | null; link?: NotificationLink; /** Set when it comes from a site that is not on screen. */ siteId?: string }
  | { type: 'float'; x: number; y: number; z: number; text: string; tone: 'good' | 'bad' | 'info' }
  | { type: 'sound'; id: SoundId; x?: number; z?: number }
  | { type: 'pulse'; entity: EntityRef };

export type SoundId =
  | 'engineIdle'
  | 'reverseBeep'
  | 'forklift'
  | 'loadClunk'
  | 'chime'
  | 'click'
  | 'success'
  | 'warning'
  | 'cash'
  /** A dock's roll-up door starting to open or close. */
  | 'dockDoor'
  /** A forklift's mast lifting. */
  | 'forkLift'
  /** A sorter's scanner reading a pallet's label, and the label printer. */
  | 'scan'
  /** A pallet landing on a rack's wire deck. */
  | 'rackClunk'
  /** A forklift's motor failing. */
  | 'breakdown';

// ---------------------------------------------------------------------------
// Staff & shifts
// ---------------------------------------------------------------------------

/** The floor: forklift operator (orange vest), dock checker (lime), gate clerk (blue) or sorter (yellow). They work the three shifts. */
export type FloorRole = 'operator' | 'checker' | 'clerk' | 'sorter';

/**
 * The site office (config/office.ts): the operations manager, logistics coordinators, accountants, IT technicians and
 * account managers. They work the day shift at a desk in the office building and each does something for the whole
 * business.
 */
export type OfficeRole = 'manager' | 'logistics' | 'accountant' | 'it' | 'sales';

export type StaffRole = FloorRole | OfficeRole;

/** Day 06–14, evening 14–22, night 22–06. */
export type ShiftId = 'day' | 'evening' | 'night';

/** A personal strength each member of staff has for life (see TRAITS in config/staff.ts). */
export type StaffTraitId =
  | 'leadFoot'
  | 'steadyHands'
  | 'ecoDriver'
  | 'quickCounter'
  | 'fastTypist'
  | 'nightOwl'
  | 'quickLearner'
  | 'briskWalker'
  | 'veteran'
  /** Office staff: their work goes further. */
  | 'organiser'
  /** Sorters: scan and label pallets faster. */
  | 'sharpEye';

export type StaffStatus =
  | 'offsite' // at home, off the clock
  | 'arriving' // walking in from the car park
  | 'walking' // on site, walking to a post
  | 'waiting' // beside a forklift, waiting to take it over
  | 'boarding' // climbing onto a forklift
  | 'working' // at the post: driving, checking at a dock door, at the gate booth
  | 'idle' // on site with nothing to do right now (break area)
  | 'handover' // operator finishing the job in hand before handing the forklift over
  | 'alighting' // climbing off a forklift at the end of a shift
  | 'leaving'; // walking out to the car park

/** Where a member of staff is heading or working. */
export type StaffPost =
  | { kind: 'forklift'; id: string }
  | { kind: 'dock'; id: string }
  | { kind: 'gate'; slot: number }
  | { kind: 'break'; slot: number }
  /** A desk in the site office (office roles): its number in the office block (layout/officeDesks.ts). */
  | { kind: 'office'; slot: number }
  /** A stand at the sort benches, by lane `slot` of the sorting area (sorters). */
  | { kind: 'sort'; slot: number }
  /** The stand at the hub's repack bench (a sorter repacking a damaged cage). */
  | { kind: 'repack' };

export interface StaffMember {
  id: string;
  name: string;
  role: StaffRole;
  shift: ShiftId;
  status: StaffStatus;
  x: number;
  z: number;
  heading: number;
  prevX: number;
  prevZ: number;
  prevHeading: number;
  /** Waypoints still ahead on the current walk (empty when standing). */
  path: Vec2[];
  /** Walking speed right now (0 while standing). */
  speed: number;
  /** Metres walked (drives the walk animation). */
  stride: number;
  post: StaffPost | null;
  /** Inside the warehouse. */
  indoor: boolean;
  /** Start of the current timed beat (boarding, alighting). */
  /** The cage this member is pushing (a hub's sorter) and the position it goes to (staffSystem porter). */
  pushing?: string | null;
  pushTo?: string | null;
  /** The rest of the cage train behind it, each with its position. */
  train?: { id: string; to: string }[];
  /** Scanned cages still at their chutes, waiting for this sorter's train to be pushed. */
  gathered?: string[];
  timer: number;
  /** Vehicle they stopped for, while it passes. */
  yieldTo: string | null;
  /** When they last stopped to give way (sim time). A stop with the forklift already close is a near miss (safetySystem). */
  yieldSince?: number;
  /** Sim seconds stopped for traffic (they step through after a while). */
  blockedFor: number;
  /** Sim time they arrived on site for this visit, or -1 when at home. */
  onSiteSince: number;
  /**
   * Taken off the roster: goes home at the end of this visit (or stays at
   * home) and is brought back first if the shift grows again within a day
   * (STAFF.rehireHours), then struck off.
   */
  dismissed: boolean;
  /** Sim time they were taken off the roster (-1 while on it). */
  dismissedAt: number;
  /** Their personal strength, fixed when they are hired. */
  trait: StaffTraitId;
  /** Game hours worked at their post: sets their skill level (rookie, skilled, expert), training adds to it. */
  xp: number;
  /** A sorter: the pallet they are scanning in the sorting area, if any. */
  sorting?: string | null;
  /** Where their car is this visit: a bay of the car park (layout/carPark.ts), -1 on the public road; absent at home. */
  bay?: number;
  /** Taken on from an agency for the peak season (config/peak.ts): paid a premium, let go when it is over. */
  agency?: boolean;
  /** Sim time of their last near miss with a forklift (systems/safetySystem.ts). */
  nearMissAt?: number;
  /** Off work after an accident until this sim time. */
  injuredUntil?: number;
}

export interface StaffRoster {
  /** Crew every forklift on every shift (operator counts follow the fleet). */
  autoCrew: boolean;
  /** People per shift and floor role (operator counts apply while autoCrew is off). */
  counts: Record<ShiftId, Record<FloorRole, number>>;
}

export interface Staffing {
  roster: StaffRoster;
  /** Desks filled in the site office, per office role (they work the day shift); missing in a save from before the office. */
  office: Record<OfficeRole, number>;
  /** Agency crews taken on for the peak season (config/peak.ts): each adds a sorter to every shift, the first a second gate clerk; missing in a save from before the peak. */
  agency?: number;
  /** Last staff number handed out (ST-001…). */
  seq: number;
  wagesToday: number;
  wagesTotal: number;
  /** Wages accrued but not booked on the ledger yet. */
  wageAccumulator: number;
  /** Day number `wagesToday` belongs to. */
  wageDay: number;
  /** Hours worked on site today, everyone together (labour hours, for the moves per labour hour); missing in a save from before it. */
  hoursToday?: number;
}

// ---------------------------------------------------------------------------
// Client contracts
// ---------------------------------------------------------------------------

/** What a client contract asks for and pays. Fixed for a term; a renewal can change it. */
export interface ContractTerms {
  /** Deliveries (inbound trucks) and orders (outbound trucks) per day, on average. */
  inPerDay: number;
  outPerDay: number;
  /** Pallets per truck. */
  pallets: [number, number];
  truckKinds: TruckKind[];
  /** Share of orders that are express (tighter deadline, better pay). */
  expressShare: number;
  /** Game minutes from a delivery's booked arrival until it must be unloaded. */
  unloadWindow: number;
  /**
   * Game minutes from an order's booked pickup until its loaded truck must be out of the gate; it must pull out of
   * the dock EXIT_ALLOWANCE sooner (its leave-by time).
   */
  loadWindow: number;
  /** Dollars per pallet received and per pallet shipped (express orders pay more). */
  rateIn: number;
  rateOut: number;
  /** On-time share the client expects over its recent shipments (0..1). */
  sla: number;
  termDays: number;
  /**
   * Off-peak deliveries agreed (systems/offPeak.ts): the client's deliveries avoid the rush hours, booked at the other
   * hours instead, for OFF_PEAK.discount less a pallet. Missing: any time, as offered.
   */
  offPeak?: boolean;
}

export type ContractStatus = 'active' | 'ended' | 'terminated' | 'cancelled';

export interface Contract {
  /** CT-101… */
  id: string;
  client: string;
  /** Short line of business ("Retail", "Frozen food"…). */
  category: string;
  skus: string[];
  /** Places its orders go to (see DESTINATIONS). */
  destinations: string[];
  terms: ContractTerms;
  status: ContractStatus;
  signedAt: number;
  /** The current term ends here (sim time). */
  endsAt: number;
  endedAt: number;
  /** When its next delivery and next order are booked. */
  nextInAt: number;
  nextOutAt: number;
  /** Recent outcomes, newest last (true = on time): the service level the client judges. */
  record: boolean[];
  shipments: number;
  onTime: number;
  revenue: number;
  penalties: number;
  /** Sim time of an open service warning, or -1 in good standing. */
  warnedAt: number;
  /** Outcomes since the warning (it ends the contract if the service is still poor after a few more). */
  sinceWarning: number;
  /** A renewal offer has been made for the current term. */
  renewalOffered: boolean;
  /** Signed before the player took over (the site's opening clients). */
  starter: boolean;
  /** An off-peak change agreed and waiting for the next midnight, when it takes effect (systems/offPeak.ts). */
  offPeakChange?: { on: boolean; at: number };
}

export interface ContractOffer {
  /** OF-12… */
  id: string;
  client: string;
  category: string;
  skus: string[];
  destinations: string[];
  terms: ContractTerms;
  /** Size class (1 small … 4 largest), from the network level when it was made. */
  tier: number;
  expiresAt: number;
  /** Renewing this contract (accepting extends it with these terms). */
  renewalOf: string | null;
}

export interface ContractBook {
  active: Record<string, Contract>;
  offers: ContractOffer[];
  /** Ended, terminated or cancelled contracts, newest first (a few kept for the panel). */
  past: Contract[];
  nextOfferAt: number;
  /** Last contract and offer numbers handed out. */
  seq: number;
  offerSeq: number;
}
