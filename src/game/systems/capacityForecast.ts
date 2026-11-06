/**
 * Capacity forecast: how close a site's signed contracts (plus an offer or a renewal being weighed, or with an
 * upgrade or a crew change in mind) bring each of its real limits at the busiest hour of each shift, and which one
 * gives first. It extends the 1.12 workload estimate (contractSystem.workload: forklifts and doors) with the limits
 * the simulation actually runs into at grown sites:
 *
 *  - the sorting area: one forklift in it at a time (taskSystem's lane locks), going in once to drop a delivery a
 *    forklift unloaded and once to take each sorted pallet out to the racks;
 *  - the sorters: each scans, checks and labels a pallet in STAFF.sortSeconds (twice as fast with automated sorting);
 *  - each door's lane: one forklift at a time, for every pallet unloaded, staged and loaded there;
 *  - the crews: the forklifts crewed on each shift, so a short evening or night crew shows at its own rush;
 *  - the chargers: the energy the work takes against what the chargers put back;
 *  - the racks: today's fill plus the stock a new client keeps on site (COVER_HOURS of its orders);
 *  - the door queues: how long a truck is likely to wait for a door at the rush, each direction at the doors it may
 *    use (systems/dockQueue.ts): one or two doors a direction queue well below full use, as trucks arrive in bunches.
 *
 * Demand comes from the contracts' terms alone (no random draw), so the same site always gets the same forecast.
 * The lane and sorter figures use times measured in the simulation (CAPACITY, from scripts/workload-audit.ts); every
 * figure is an estimate of normal conditions and says which. Breakdowns, weather and staff off sick are not
 * predicted: they come back as risk notes. Pure: it reads the state and changes nothing (no RNG, no new entities).
 */
import type { ContractTerms, GameState, ShiftId, UpgradeId } from '../../types/game';
import { CAPACITY, COVER_HOURS, PEAK_LOAD, RATE_MEAN, WORKLOAD, inboundPallets, loadMinutes, outboundPallets, rateAt, unloadMinutes } from '../config/contracts';
import { STAFF, SHIFTS } from '../config/staff';
import { FORKLIFT, STORAGE } from '../config/balance';
import { canBuyUpgrade, effectiveFixtures, FIXTURE_LIMITS } from '../config/sites';
import { product } from '../../data/products';
import { getLayout } from '../layout/siteLayout';
import { storageCounts } from '../simulation/helpers';
import { wanted } from './staffSystem';
import { DOOR_QUEUE, doorQueues, type DirectionQueue } from './dockQueue';

// ---------------------------------------------------------------------------------------------------------------
// Types

export type CapacityId = 'forklifts' | 'docks' | 'sorting' | 'sorters' | 'doorLanes' | 'charging' | 'storage';

/** How a figure is known: from a model calibrated on the simulation, a rougher estimate, or not at all. */
export type Confidence = 'modelled' | 'estimated' | 'unknown';

export type CapacityStatus = 'room' | 'stretched' | 'overloaded' | 'unknown';

export interface CapacityDimension {
  id: CapacityId;
  /** False where the site has no such limit (no sorting area: no sorting figure, rather than 0%). */
  applicable: boolean;
  /** Share of the limit used at the busiest hour of the tightest shift (1 = flat out); null when not applicable. */
  utilisation: number | null;
  confidence: Confidence;
  /** The shift whose rush it is tightest in (for the crew-dependent limits). */
  shift?: ShiftId;
  /** Demand and capacity at that hour, in the dimension's unit (see UNITS). */
  demandPerHour?: number;
  capacityPerHour?: number;
  /** The lane it is tightest in ('sort', 'dock:D2'). */
  zone?: string;
  /** The doors only: the direction whose doors give first, where one does before the doors as a whole (a hub's separate inbound and loading doors). */
  side?: 'inbound' | 'outbound';
  /** Nobody or nothing to do the work (no operators on a shift, no sorters): utilisation is shown as overloaded. */
  noSupply?: boolean;
  /**
   * The doors only: each direction's likely wait for a door at the rush (an estimate, apart from the utilisation:
   * a door in use half the rush can still keep trucks waiting when they come in bunches).
   */
  queue?: DirectionQueue[];
}

export interface CapacityForecast {
  /** The largest utilisation among the limits that apply (null with no contracts and no change to weigh). */
  overall: number | null;
  bottleneck: CapacityId | null;
  status: CapacityStatus;
  dimensions: CapacityDimension[];
  /** Pallets an hour at the busiest hour (both shifts' rush hours bring the same). */
  pallets: { inPerHour: number; outPerHour: number; conveyedShare: number };
  /** Facts the figures rest on, as ids the view turns into words. */
  assumptions: Assumption[];
  /** Things that can still go wrong that the figures do not include. */
  risks: Risk[];
}

export type Assumption = 'rushHours' | 'steadyStock' | 'evenDoors' | 'crewRoster' | 'autoCrew' | 'measuredLanes' | 'doorQueues';

export type Risk =
  | { kind: 'shiftShort'; shift: ShiftId; operators: number; forklifts: number }
  | { kind: 'noSorters'; shift: ShiftId }
  | { kind: 'chargeThreshold'; threshold: number }
  | { kind: 'breakdowns' }
  | { kind: 'racksNearFull'; fill: number }
  /** The cold room or the hazard cage is full: its goods' deliveries wait for room (nothing else does). */
  | { kind: 'zoneFull'; zone: 'cold' | 'hazard' }
  /** One door takes every delivery (or every order): trucks queue behind each other in the rush below the mark too. */
  | { kind: 'oneDoor'; direction: 'inbound' | 'outbound' }
  /** Trucks of one direction are likely to wait for a door at the rush (the door queue's medium or high risk). */
  | { kind: 'doorQueue'; direction: 'inbound' | 'outbound'; minutes: number; doors: number; risk: 'medium' | 'high'; cause: 'doors' | 'bunching'; shared: boolean };

/** What the forecast weighs on top of the site as it is. */
export interface ForecastChange {
  /** An offer: its terms and products. */
  add?: { terms: ContractTerms; skus?: string[] } | null;
  /** A renewal: these terms in place of contract `contractId`'s. */
  replace?: { contractId: string; terms: ContractTerms } | null;
  /** One more level of an upgrade. */
  upgrade?: UpgradeId | null;
  /** Crew changes: operators or sorters added (or taken off) on a shift. */
  crew?: { shift: ShiftId; role: 'operator' | 'sorter'; delta: number }[];
}

// ---------------------------------------------------------------------------------------------------------------
// Demand: from the contracts' terms

export interface Demand {
  /** Pallets an hour at the day's average. */
  inPallets: number;
  outPallets: number;
  /** Truck minutes at the doors a day, inbound and outbound (the 1.12 estimate's figures). */
  inDockMinutes: number;
  outDockMinutes: number;
  /** Deliveries and orders a day (trucks). */
  inTrucks: number;
  outTrucks: number;
  /** Share of the deliveries that can come at the rush: clients on off-peak deliveries send none then (systems/offPeak). */
  inRushShare: number;
  /** Stock the clients keep on site, by rack zone (pallets), for the contracts in `extraStock` only (see below). */
  extraStock: Record<'general' | 'cold' | 'hazard', number>;
  contracts: number;
}

/** The terms a forecast counts: the active contracts', with a renewal's in place and an offer's added. */
function termsFor(s: GameState, change?: ForecastChange): ContractTerms[] {
  const out: ContractTerms[] = [];
  for (const c of Object.values(s.contracts.active)) {
    if (c.status !== 'active') continue;
    out.push(change?.replace && change.replace.contractId === c.id ? change.replace.terms : c.terms);
  }
  if (change?.add) out.push(change.add.terms);
  return out;
}

/** Pallets a delivery brings in steady state: what the orders take (smaller loads, the same number of trucks). */
function steadyIn(t: ContractTerms): number {
  return Math.min(inboundPallets(t), (t.outPerDay * outboundPallets(t)) / Math.max(0.1, t.inPerDay));
}

/** Stock a client keeps on site at these terms (pallets): COVER_HOURS of its orders. */
export function coverStock(t: ContractTerms): number {
  return (t.outPerDay * outboundPallets(t) * COVER_HOURS) / 24;
}

function rackZoneOf(sku: string): 'general' | 'cold' | 'hazard' {
  const st = product(sku).storage;
  return st === 'cold' || st === 'hazard' ? st : 'general';
}

export function demandOf(s: GameState, sup: Supply, change?: ForecastChange): Demand {
  const terms = termsFor(s, change);
  let inPallets = 0;
  let outPallets = 0;
  let inDockMinutes = 0;
  let outDockMinutes = 0;
  let inTrucks = 0;
  let outTrucks = 0;
  let inRush = 0;
  const inPerPallet = sup.conveyedShare * WORKLOAD.conveyorPerPallet + (1 - sup.conveyedShare) * WORKLOAD.dockPerPallet;
  for (const t of terms) {
    const pOut = outboundPallets(t);
    const pIn = steadyIn(t);
    inPallets += (t.inPerDay * pIn) / 24;
    outPallets += (t.outPerDay * pOut) / 24;
    inDockMinutes += t.inPerDay * unloadMinutes(!!s.building?.hub, pIn, inPerPallet);
    outDockMinutes += t.outPerDay * loadMinutes(!!s.building?.hub, pOut);
    inTrucks += t.inPerDay;
    outTrucks += t.outPerDay;
    if (!t.offPeak) inRush += t.inPerDay;
  }
  // the stock an offer's client will keep (and, for a renewal, the change in it), by the zone its products need
  const extraStock = { general: 0, cold: 0, hazard: 0 };
  if (change?.add) {
    const skus = change.add.skus?.length ? change.add.skus : ['?'];
    const each = coverStock(change.add.terms) / skus.length;
    for (const sku of skus) extraStock[sku === '?' ? 'general' : rackZoneOf(sku)] += each;
  }
  if (change?.replace) {
    const c = s.contracts.active[change.replace.contractId];
    if (c) {
      const each = (coverStock(change.replace.terms) - coverStock(c.terms)) / Math.max(1, c.skus.length);
      for (const sku of c.skus.length ? c.skus : ['?']) extraStock[sku === '?' ? 'general' : rackZoneOf(sku)] += each;
    }
  }
  return { inPallets, outPallets, inDockMinutes, outDockMinutes, inTrucks, outTrucks, inRushShare: inTrucks > 0 ? inRush / inTrucks : 1, extraStock, contracts: terms.length };
}

// ---------------------------------------------------------------------------------------------------------------
// Supply: what the site has to do the work with

export interface Supply {
  /** A parcel hub: its sorters push the cages from the chute bank to the holding rows, no forklift put-away. */
  hub: boolean;
  forklifts: number;
  /** Forklifts crewed on each shift. */
  crew: Record<ShiftId, number>;
  autoCrew: boolean;
  docks: number;
  /** Doors a forklift unloads deliveries at, doors a conveyor unloads them at, doors orders load at. */
  inForkliftDoors: number;
  conveyorDoors: number;
  outDoors: number;
  /** Doors open to both directions (counted in inForkliftDoors and outDoors). */
  bothDoors: number;
  /** Share of deliveries that ride a conveyor (the 1.12 estimate's rule: conveyor doors and doors open to both, in proportion). */
  conveyedShare: number;
  sortingArea: boolean;
  sorters: Record<ShiftId, number>;
  /** Pallets a sorter scans in a game hour on average, at this site's crews and kit. */
  sortRate: number;
  /** The 1.12 estimate's forklift speed factor (speed kit and automated sorting). */
  speed: number;
  /** A lane visit's length against a forklift without the speed kit (about half a visit is driving). */
  laneVisit: number;
  chargers: number;
  /** Battery % a charger puts back per sim second; % a pallet move uses. */
  chargeRate: number;
  energyPerMove: number;
  chargeThreshold: number;
  /** Rack positions, used and free, by zone. */
  racks: Record<'general' | 'cold' | 'hazard', { used: number; capacity: number }>;
}

const SHIFT_IDS: ShiftId[] = ['day', 'evening', 'night'];

/** The speed kit's effect on a lane visit: the driving half of it is quicker (the sim's +12% a level), the lifting is not. */
function laneVisitFactor(speedLevel: number): number {
  return 0.5 + 0.5 / (1 + 0.12 * speedLevel);
}

export function supplyOf(s: GameState): Supply {
  const fx = effectiveFixtures(s);
  const docks = Object.values(s.docks);
  const belts = docks.filter((d) => d.conveyor === 'fitted').length;
  const both = docks.filter((d) => !d.conveyor && d.mode === 'any').length;
  const forklifts = Object.keys(s.forklifts).length;
  const autoCrew = s.staffing.roster.autoCrew;
  const crew = {} as Record<ShiftId, number>;
  const sorters = {} as Record<ShiftId, number>;
  for (const sh of SHIFT_IDS) {
    crew[sh] = autoCrew ? forklifts : Math.min(forklifts, wanted(s, sh, 'operator'));
    sorters[sh] = fx.sortingArea ? wanted(s, sh, 'sorter') : 0;
  }
  const L = getLayout(s);
  const zone = (z: 'general' | 'cold' | 'hazard') => {
    const c = storageCounts(s, L, z);
    return { used: c.used + c.reserved, capacity: c.capacity };
  };
  return {
    forklifts,
    crew,
    autoCrew,
    docks: fx.docks + (fx.inDocks ?? 0),
    inForkliftDoors: docks.filter((d) => !d.conveyor && d.mode !== 'outbound').length,
    conveyorDoors: belts,
    outDoors: docks.filter((d) => !d.conveyor && d.mode !== 'inbound').length,
    bothDoors: both,
    conveyedShare: belts ? belts / (belts + both) : 0,
    sortingArea: !!fx.sortingArea,
    hub: !!s.building?.hub,
    sorters,
    sortRate: (s.building?.hub ? CAPACITY.hubSorterPerHour : CAPACITY.sorterPerHour) * ((s.upgrades.automatedSorting ?? 0) > 0 ? 2 : 1),
    speed: (1 + 0.04 * (s.upgrades.forkliftSpeed ?? 0)) * ((s.upgrades.automatedSorting ?? 0) > 0 ? 1.05 : 1),
    laneVisit: laneVisitFactor(s.upgrades.forkliftSpeed ?? 0),
    chargers: fx.chargers,
    chargeRate: FORKLIFT.chargeRate * (1 + 0.6 * (s.upgrades.fastCharger ?? 0)),
    energyPerMove: CAPACITY.energyPerMove * ((s.upgrades.forkliftBattery ?? 0) > 0 ? 0.65 : 1),
    chargeThreshold: s.settings.chargeThreshold,
    racks: { general: zone('general'), cold: zone('cold'), hazard: zone('hazard') },
  };
}

/**
 * The site with one more level of an upgrade, or a crew change, as far as the forecast is concerned (a copy; the
 * state is not touched). Upgrades the forecast does not model come back unchanged (see `upgradeModelled`).
 */
export function applyChange(s: GameState, sup: Supply, change?: ForecastChange): Supply {
  const out: Supply = { ...sup, crew: { ...sup.crew }, sorters: { ...sup.sorters }, racks: { ...sup.racks } };
  const id = change?.upgrade;
  if (id) {
    const lvl = s.upgrades[id] ?? 0;
    switch (id) {
      case 'buyForklift':
        out.forklifts++;
        // a new forklift is crewed only where every forklift is crewed; a roster set by hand needs another operator
        if (out.autoCrew) for (const sh of SHIFT_IDS) out.crew[sh]++;
        break;
      case 'extraDock':
        out.docks++;
        // at a hub the new door loads orders only; the classic building's is open to both
        if (s.building?.hub) out.outDoors++;
        else {
          out.inForkliftDoors++;
          out.outDoors++;
          out.bothDoors++;
        }
        out.conveyedShare = out.conveyorDoors ? out.conveyorDoors / (out.conveyorDoors + out.bothDoors) : 0;
        break;
      case 'inboundDock':
        out.docks++;
        out.conveyorDoors++;
        out.conveyedShare = out.conveyorDoors ? out.conveyorDoors / (out.conveyorDoors + out.bothDoors) : 0;
        break;
      case 'forkliftSpeed':
        out.speed *= (1 + 0.04 * (lvl + 1)) / (1 + 0.04 * lvl);
        out.laneVisit = laneVisitFactor(lvl + 1);
        break;
      case 'automatedSorting':
        if (lvl === 0) {
          out.speed *= 1.05;
          out.sortRate *= 2;
        }
        break;
      case 'fastCharger':
        out.chargeRate = FORKLIFT.chargeRate * (1 + 0.6 * (lvl + 1));
        out.chargers = Math.min(FIXTURE_LIMITS.chargers, Math.max(out.chargers, 3));
        break;
      case 'forkliftBattery':
        if (lvl === 0) out.energyPerMove *= 0.65;
        break;
      case 'sortingArea':
        if (!out.sortingArea) {
          out.sortingArea = true;
          // the purchase puts a sorter on every shift that has none
          for (const sh of SHIFT_IDS) out.sorters[sh] = Math.max(1, out.sorters[sh]);
        }
        break;
      case 'expandedStorage': {
        // another rack line: as many positions as an average line of the general racks now
        const fx = effectiveFixtures(s);
        const per = fx.rackFaces > 0 ? out.racks.general.capacity / fx.rackFaces : 0;
        out.racks.general = { ...out.racks.general, capacity: out.racks.general.capacity + Math.round(per) };
        break;
      }
      default:
        break;
    }
  }
  for (const c of change?.crew ?? []) {
    if (c.role === 'operator') out.crew[c.shift] = Math.max(0, Math.min(out.forklifts, out.crew[c.shift] + c.delta));
    else if (out.sortingArea) out.sorters[c.shift] = Math.max(0, Math.min(STAFF.maxSorters, out.sorters[c.shift] + c.delta));
  }
  return out;
}

/** Upgrades whose effect the forecast models (the others change nothing it measures, and the view says so). */
export const FORECAST_UPGRADES: UpgradeId[] = ['buyForklift', 'extraDock', 'inboundDock', 'forkliftSpeed', 'automatedSorting', 'fastCharger', 'forkliftBattery', 'sortingArea', 'expandedStorage'];

/**
 * The door the Contracts tab offers for a door shortage: at a hub, an inbound door when the deliveries' doors give
 * first (the queue's direction, or the share), otherwise another loading dock; the classic building's dock is open to
 * both directions, so it is always that.
 */
export function doorRemedy(s: GameState, docks: CapacityDimension | undefined): UpgradeId {
  if (!s.building?.hub || !docks) return 'extraDock';
  const q = (docks.queue ?? []).filter((x) => x.risk === 'high').sort((a, b) => b.waitMinutes - a.waitMinutes)[0];
  const inbound = q ? q.direction === 'inbound' : docks.side === 'inbound';
  return inbound && canBuyUpgrade(s, 'inboundDock') ? 'inboundDock' : 'extraDock';
}

export function upgradeModelled(id: UpgradeId): boolean {
  return FORECAST_UPGRADES.includes(id);
}

// ---------------------------------------------------------------------------------------------------------------
// The busiest hour of each shift

/** Load at a shift's busiest hour relative to the day's average (the rush hours for day and evening). */
export function shiftPeak(shift: ShiftId): number {
  const def = SHIFTS.find((x) => x.id === shift)!;
  let top = 0;
  for (let q = 0; q < 24 * 4; q++) {
    const h = q / 4;
    const inShift = def.start < def.end ? h >= def.start && h < def.end : h >= def.start || h < def.end;
    if (inShift) top = Math.max(top, rateAt(h));
  }
  return top / RATE_MEAN;
}

const HOUR = CAPACITY.simSecondsPerHour;
/** Rack fill from which the racks can be named the bottleneck (put-aways slow from STORAGE.nearFull). */
const STORAGE_MARK = 0.85;
/** Utilisation shown for a limit with no supply at all (nobody to do the work). */
const NO_SUPPLY = 9.99;

const ratio = (demand: number, capacity: number): { u: number; none: boolean } => {
  if (demand <= 0) return { u: 0, none: false };
  if (!(capacity > 0)) return { u: NO_SUPPLY, none: true };
  const u = demand / capacity;
  return { u: Number.isFinite(u) ? Math.min(NO_SUPPLY, u) : NO_SUPPLY, none: false };
};

// ---------------------------------------------------------------------------------------------------------------
// The forecast

export function forecastFrom(d: Demand, sup: Supply, opts: { threshold?: number } = {}): CapacityForecast {
  const dims: CapacityDimension[] = [];
  const conveyed = sup.sortingArea ? sup.conveyedShare : 0;
  // forklift moves per pallet: unloaded by a forklift into a sort lane and put away from it (two), or put away
  // straight from a conveyor's sort lane (one) or unloaded straight to the racks (one); an order is picked to its
  // staging lane and loaded (WORKLOAD.outboundMoves)
  // (at the hub the sorters push every cage from the chute bank to a holding row: no forklift move until the pick)
  const inMoves = sup.hub ? 0 : conveyed + (1 - conveyed) * (sup.sortingArea ? WORKLOAD.sortedInboundMoves : 1);
  const movesAvg = d.inPallets * inMoves + d.outPallets * WORKLOAD.outboundMoves;
  const any = d.contracts > 0;

  // forklifts, on each shift's crew at its busiest hour
  {
    let worst: CapacityDimension | null = null;
    for (const sh of SHIFT_IDS) {
      const demand = movesAvg * shiftPeak(sh);
      const n = sup.crew[sh];
      const cap = n > 0 ? WORKLOAD.movesPerHour * Math.pow(n, WORKLOAD.fleetExponent) * sup.speed : 0;
      const r = ratio(demand, cap);
      if (!worst || r.u > worst.utilisation!) worst = { id: 'forklifts', applicable: true, utilisation: r.u, confidence: 'modelled', shift: sh, demandPerHour: demand, capacityPerHour: cap, noSupply: r.none };
    }
    dims.push(worst!);
  }

  // doors (the 1.12 estimate's model: all doors, and each direction at the doors it may use), at the rush
  {
    const day = 24 * 60 * WORKLOAD.dockUsable;
    const takesIn = sup.inForkliftDoors + sup.conveyorDoors;
    // deliveries at the rush: none from clients on off-peak deliveries
    const inRushMinutes = d.inDockMinutes * d.inRushShare;
    const shares = [
      (inRushMinutes + d.outDockMinutes) / (Math.max(1, sup.docks) * day),
      inRushMinutes ? inRushMinutes / (Math.max(1, takesIn) * day) : 0,
      d.outDockMinutes ? d.outDockMinutes / (Math.max(1, sup.outDoors) * day) : 0,
    ];
    const u = Math.max(...shares) * PEAK_LOAD;
    const side = shares[1]! > shares[0]! && shares[1]! >= shares[2]! ? 'inbound' : shares[2]! > shares[0]! ? 'outbound' : undefined;
    const noDoor = (d.inDockMinutes > 0 && takesIn === 0) || (d.outDockMinutes > 0 && sup.outDoors === 0);
    // the door queues at the rush: each direction at the doors it may use (a conveyor door takes deliveries only)
    const perHour = (perDay: number) => (perDay * PEAK_LOAD) / 24;
    const queue = doorQueues(
      { inOnly: sup.conveyorDoors + sup.inForkliftDoors - sup.bothDoors, outOnly: sup.outDoors - sup.bothDoors, both: sup.bothDoors },
      { trucksPerHour: perHour(d.inTrucks * d.inRushShare), minutesPerTruck: d.inTrucks > 0 ? (d.inDockMinutes / d.inTrucks) * DOOR_QUEUE.inScale : 0 },
      { trucksPerHour: perHour(d.outTrucks), minutesPerTruck: d.outTrucks > 0 ? (d.outDockMinutes / d.outTrucks) * DOOR_QUEUE.outScale : 0 },
      DOOR_QUEUE,
    );
    dims.push({ id: 'docks', applicable: true, utilisation: noDoor ? NO_SUPPLY : Math.min(NO_SUPPLY, u), confidence: 'modelled', noSupply: noDoor, queue, side });
  }

  // the sorting area's lane: one forklift at a time (the classic building's: at the hub no forklift goes into the sort
  // hall, the sorters push every cage from the chute bank to a holding row, so the sorters are the limit there)
  if (sup.sortingArea && !sup.hub) {
    const perHour = (k: number) => k * PEAK_LOAD;
    const drops = perHour(d.inPallets * (1 - conveyed));
    const takes = perHour(d.inPallets);
    const busy = (drops * CAPACITY.sortDropSeconds + takes * CAPACITY.sortTakeSeconds) * sup.laneVisit;
    const r = ratio(busy, HOUR * CAPACITY.laneUsable);
    dims.push({ id: 'sorting', applicable: true, utilisation: r.u, confidence: 'modelled', zone: 'sort', demandPerHour: drops + takes, capacityPerHour: busy > 0 ? ((drops + takes) / busy) * HOUR * CAPACITY.laneUsable : undefined });
  } else {
    dims.push({ id: 'sorting', applicable: false, utilisation: null, confidence: 'modelled' });
  }
  // the sorters, on each shift's roster at its busiest hour
  if (sup.sortingArea) {
    let worst: CapacityDimension | null = null;
    for (const sh of SHIFT_IDS) {
      const demand = d.inPallets * shiftPeak(sh);
      const cap = sup.sorters[sh] * sup.sortRate;
      // with nobody at the benches the classic building's lanes are cleared unsorted (inventorySystem): not a limit on
      // the flow; at the hub the cages wait at the chutes for a sorter, so a shift with none has no supply
      const r = sup.sorters[sh] > 0 ? ratio(demand, cap) : sup.hub ? ratio(demand, 0) : { u: 0, none: false };
      if (!worst || r.u > worst.utilisation!) worst = { id: 'sorters', applicable: true, utilisation: r.u, confidence: 'estimated', shift: sh, demandPerHour: demand, capacityPerHour: cap, noSupply: r.none };
    }
    dims.push(worst!);
  } else {
    dims.push({ id: 'sorters', applicable: false, utilisation: null, confidence: 'modelled' });
  }

  // the busiest door's lane: deliveries unloaded by forklift at the doors that take them, orders staged and loaded
  // at the doors that load them, spread evenly (the yard autopilot sends each truck to the first free door)
  {
    const inEach = sup.inForkliftDoors > 0 ? (d.inPallets * (1 - conveyed) * PEAK_LOAD) / sup.inForkliftDoors : 0;
    const outEach = sup.outDoors > 0 ? (d.outPallets * PEAK_LOAD) / sup.outDoors : 0;
    // a door open to both takes its share of each
    const both = sup.bothDoors > 0 ? inEach + outEach : 0;
    const inOnly = sup.inForkliftDoors - sup.bothDoors > 0 ? inEach : 0;
    const outOnly = sup.outDoors - sup.bothDoors > 0 ? outEach : 0;
    const visits = (inPal: number, outPal: number) => (inPal * CAPACITY.doorInSeconds + outPal * CAPACITY.doorOutSeconds * CAPACITY.doorOutVisits) * sup.laneVisit;
    const busiest = Math.max(sup.bothDoors > 0 ? visits(inEach, outEach) : 0, visits(inOnly, 0), visits(0, outOnly)) * CAPACITY.doorSkew;
    const r = ratio(busiest, HOUR * CAPACITY.laneUsable);
    dims.push({ id: 'doorLanes', applicable: sup.docks > 0, utilisation: r.u, confidence: 'estimated', demandPerHour: both || inOnly || outOnly });
  }

  // chargers: the energy the day's work takes against what the chargers put back (over the day: batteries carry
  // the rush on what they took in the quiet hours)
  {
    const need = movesAvg * sup.energyPerMove;
    const give = sup.chargers * sup.chargeRate * HOUR * CAPACITY.chargerUsable;
    const r = ratio(need, give);
    dims.push({ id: 'charging', applicable: sup.forklifts > 0, utilisation: sup.forklifts > 0 ? r.u : null, confidence: 'estimated', demandPerHour: need, capacityPerHour: give, noSupply: r.none });
  }

  // racks: the general racks' fill today plus the stock an offer's client keeps; the cold room and the hazard cage
  // only for an offer whose goods need them (suppliers send no more of those than there is room for, so a full cage
  // holds up nothing else: a risk note, not the site's status)
  {
    const g = sup.racks.general;
    let worst = g.capacity > 0 ? (g.used + Math.max(0, d.extraStock.general)) / g.capacity : 0;
    for (const z of ['cold', 'hazard'] as const) {
      const extra = d.extraStock[z];
      if (extra <= 0.5) continue;
      const r = sup.racks[z];
      worst = Math.max(worst, r.capacity > 0 ? (r.used + extra) / r.capacity : NO_SUPPLY);
    }
    const anyRacks = g.capacity > 0 || worst > 0;
    dims.push({ id: 'storage', applicable: anyRacks, utilisation: anyRacks ? Math.min(NO_SUPPLY, worst) : null, confidence: 'modelled', noSupply: worst >= NO_SUPPLY });
  }

  // the overall figure and the bottleneck: the largest of the limits that apply (not the rough ones alone when a
  // modelled one is close: an estimate names the bottleneck only when it is clearly the tightest; the racks only
  // once they are nearly full, as their fill is no flow limit before that)
  const live = dims.filter((x) => x.applicable && x.utilisation !== null);
  const rank = (x: CapacityDimension) => (x.id === 'storage' && x.utilisation! < STORAGE_MARK ? 0 : x.utilisation! * (x.confidence === 'estimated' ? CAPACITY.estimateWeight : 1));
  let top: CapacityDimension | null = null;
  for (const x of live) if (!top || rank(x) > rank(top)) top = x;
  const overall = any && top ? Math.max(...live.map((x) => x.utilisation!)) : null;
  let status: CapacityStatus = overall === null ? 'unknown' : overall >= 1 ? 'overloaded' : overall >= 0.85 ? 'stretched' : 'room';
  // a door queue with a high risk: trucks are likely to wait for a door at the rush although every limit is under the
  // mark (one or two doors a direction, trucks in bunches). The site is stretched, and the doors are what gives first
  // unless another limit is already at the mark (then that one is, and the queue is a risk note)
  const docks = dims.find((x) => x.id === 'docks')!;
  const queued = (docks.queue ?? []).filter((q) => q.risk === 'high');
  if (any && queued.length && status === 'room') {
    status = 'stretched';
    top = docks;
  }
  const assumptions: Assumption[] = ['rushHours', 'steadyStock', 'evenDoors', sup.autoCrew ? 'autoCrew' : 'crewRoster', 'measuredLanes', 'doorQueues'];
  const risks: Risk[] = [];
  if (!sup.autoCrew) {
    const most = Math.max(...SHIFT_IDS.map((sh) => sup.crew[sh]));
    for (const sh of SHIFT_IDS) if (sup.crew[sh] < Math.min(most, sup.forklifts)) risks.push({ kind: 'shiftShort', shift: sh, operators: sup.crew[sh], forklifts: sup.forklifts });
  }
  if (sup.sortingArea) for (const sh of SHIFT_IDS) if (sup.sorters[sh] === 0 && d.inPallets > 0) risks.push({ kind: 'noSorters', shift: sh });
  if ((opts.threshold ?? sup.chargeThreshold) >= CAPACITY.highThreshold) risks.push({ kind: 'chargeThreshold', threshold: opts.threshold ?? sup.chargeThreshold });
  const g = sup.racks.general;
  const fill = g.capacity > 0 ? g.used / g.capacity : 0;
  if (fill > STORAGE.nearFull) risks.push({ kind: 'racksNearFull', fill });
  for (const z of ['cold', 'hazard'] as const) if (sup.racks[z].capacity > 0 && sup.racks[z].used >= sup.racks[z].capacity * 0.95) risks.push({ kind: 'zoneFull', zone: z });
  // the door queues worth a note (medium or high). They replace 1.13's one-door note, which came wherever one door
  // took every delivery or order however few trucks came (a false alarm in 14% of the audit's quiet rushes)
  for (const q of docks.queue ?? []) {
    if (q.risk !== 'low') risks.push({ kind: 'doorQueue', direction: q.direction, minutes: q.waitMinutes, doors: q.doors, risk: q.risk, cause: q.cause === 'none' ? 'bunching' : q.cause, shared: q.shared });
  }
  risks.push({ kind: 'breakdowns' });
  return {
    overall,
    bottleneck: any && top ? top.id : null,
    status,
    dimensions: dims,
    pallets: { inPerHour: d.inPallets * PEAK_LOAD, outPerHour: d.outPallets * PEAK_LOAD, conveyedShare: conveyed },
    assumptions,
    risks,
  };
}

/** The site's capacity forecast, with an offer, a renewal, an upgrade or a crew change weighed in. */
export function capacityForecast(s: GameState, change?: ForecastChange): CapacityForecast {
  const sup = applyChange(s, supplyOf(s), change);
  return forecastFrom(demandOf(s, sup, change), sup);
}
