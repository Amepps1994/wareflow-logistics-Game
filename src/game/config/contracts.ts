/**
 * Client contracts: offer sizes by tier, how often offers come, the service
 * level clients expect, renewals, and each site's opening clients.
 * Units: game minutes and days, dollars, trucks per day.
 */
import type { TruckKind } from '../../types/game';
import type { SiteId } from './sites';

/** Pay multiplier from reputation for new offers and spot work (0.85 at 0, 1.15 at 100). */
export function payForReputation(reputation: number): number {
  return 0.85 + (reputation / 100) * 0.3;
}

/** Mean pallets on a delivery. */
export function inboundPallets(t: { pallets: [number, number] }): number {
  return (t.pallets[0] + t.pallets[1]) / 2;
}

/** Mean pallets on an order (orders run about a pallet smaller than deliveries, at least 2–3). */
export function outboundPallets(t: { pallets: [number, number] }): number {
  return (Math.max(2, t.pallets[0] - 1) + Math.max(3, t.pallets[1] - 1)) / 2;
}

/**
 * Stock each client keeps on site: this many hours of its orders. Deliveries
 * grow when its stock runs below that and shrink when it piles up (and are
 * skipped above COVER_SKIP times it), so the racks neither empty nor fill.
 */
export const COVER_HOURS = 8;

/** A client skips a routine delivery while it holds this many times its target (after extra loads were taken on, say). */
export const COVER_SKIP = 2;

export interface TierDef {
  tier: number;
  label: string;
  /** Deliveries or orders per day (each direction). */
  perDay: [number, number];
  pallets: [number, number];
  truckKinds: TruckKind[];
  /** Multiplier on the standard windows (below 1 is tighter). */
  slack: number;
  /** Multiplier on the standard pay per pallet. */
  value: number;
  expressShare: number;
  /**
   * On-time share the clients expect over their last SLA.window shipments. A
   * whole number of them (0.8 is 8 of 10): a share in between, like 0.82,
   * would show as 82% but ask for 9 of 10.
   */
  sla: number;
}

/** Offer tiers; the network level is the highest tier on offer. */
export const TIERS: TierDef[] = [
  { tier: 1, label: 'Small', perDay: [5, 9], pallets: [3, 7], truckKinds: ['van', 'box', 'box'], slack: 1.15, value: 1, expressShare: 0.16, sla: 0.8 },
  { tier: 2, label: 'Medium', perDay: [7, 12], pallets: [4, 9], truckKinds: ['van', 'box', 'box', 'semi'], slack: 1, value: 1.12, expressShare: 0.2, sla: 0.8 },
  { tier: 3, label: 'Large', perDay: [8, 14], pallets: [5, 11], truckKinds: ['box', 'box', 'semi'], slack: 0.92, value: 1.25, expressShare: 0.24, sla: 0.8 },
  { tier: 4, label: 'Major', perDay: [10, 16], pallets: [6, 14], truckKinds: ['box', 'semi', 'semi'], slack: 0.85, value: 1.4, expressShare: 0.28, sla: 0.8 },
];

export function tierDef(tier: number): TierDef {
  return TIERS[Math.max(0, Math.min(TIERS.length - 1, tier - 1))]!;
}

/** Standard terms before tier and client adjustments. */
export const STANDARD = {
  /** Game minutes to unload a delivery after its booked arrival. */
  unloadWindow: 75,
  /** Game minutes for an order's loaded truck to be out of the gate after its booked pickup (it leaves the dock EXIT_ALLOWANCE sooner). */
  loadWindow: 42,
  /**
   * Windows grow with the load: this many game minutes more for each pallet
   * over `basePallets`. A truck takes about 9 minutes to reach a door and
   * then 3–5 a pallet, so the bigger loads of the higher tiers would not fit
   * the tier's (tighter) base window otherwise. The tier and express
   * multipliers apply to the base window only.
   */
  perPallet: 4,
  basePallets: 4,
  /** Express orders get this share of the window, and pay this much more. */
  expressWindow: 0.75,
  expressPay: 1.35,
  /** Rush orders (decision cards) get this share of their allowance. */
  rushWindow: 0.65,
  rateIn: 48,
  rateOut: 72,
};

export const OFFERS = {
  /** First offer this long after the start (game minutes), then one every so often while fewer than `maxOpen` are open. */
  firstAfter: 90,
  every: [150, 270] as [number, number],
  /** How long an offer stays open (game minutes). */
  expires: [300, 480] as [number, number],
  maxOpen: 3,
  /** Term length in days. */
  termDays: [2, 4] as [number, number],
};

export const SLA = {
  /** Outcomes the client judges (the most recent ones). */
  window: 10,
  /** No judgement before this many outcomes. */
  minShipments: 8,
  /** Outcomes after a warning before a client still unhappy walks away. */
  grace: 8,
  /**
   * A site's opening clients judge nothing in their first this many game
   * minutes: a newly opened site needs its first hours to settle in, and the
   * misses then should not cost it the clients it opened with.
   */
  starterGrace: 720,
  /** Reputation lost when a client ends the contract over poor service, or when you cancel one. */
  terminatedRep: -6,
  cancelledRep: -4,
  /** Cancelling costs this share of a day's expected revenue (at least the minimum). */
  cancelFeeDays: 0.5,
  cancelFeeMin: 1000,
};

export const RENEWAL = {
  /** A client in good standing offers to renew this long before the term ends (game minutes). */
  lead: 240,
  /** Renewals ask for a little more work and pay a little more. */
  volume: 1.1,
  pay: 1.04,
};

/** A newly signed client's first delivery comes in this many game minutes; its first order once some stock is in. */
export const FIRST_DELIVERY: [number, number] = [12, 25];
export const FIRST_ORDER: [number, number] = [150, 210];

/**
 * Traffic over the day, relative to normal hours: the rush hours bring a
 * quarter more trucks, the night much fewer. Clients book their stated
 * trucks a day on average, so the rush hours run about 40% above the
 * day's average (PEAK_LOAD) — what the workload bars show.
 */
export const TRAFFIC = {
  rush: 1.25,
  night: 1 / 1.7,
  rushHours: [
    [9, 11.5],
    [14, 16.5],
  ] as [number, number][],
  /** Night from…to (wrapping midnight). */
  nightHours: [20, 6] as [number, number],
};

/** Booking rate at an hour of the day (0–24), relative to normal hours. */
export function rateAt(hour: number): number {
  if (TRAFFIC.rushHours.some(([a, b]) => hour >= a && hour < b)) return TRAFFIC.rush;
  if (hour >= TRAFFIC.nightHours[0] || hour < TRAFFIC.nightHours[1]) return TRAFFIC.night;
  return 1;
}

/** The day's average of rateAt (so a contract books its stated trucks per day). */
export const RATE_MEAN = Array.from({ length: 24 * 4 }, (_, i) => rateAt(i / 4)).reduce((a, r) => a + r, 0) / (24 * 4);

/** Load in the rush hours relative to the day's average. */
export const PEAK_LOAD = TRAFFIC.rush / RATE_MEAN;

/**
 * Workload estimate (shown when weighing an offer). Forklift capacity grows a
 * little less than the fleet: lanes and aisles take one forklift at a time.
 * Calibrated against saturated runs of the simulation.
 */
export const WORKLOAD = {
  movesPerHour: 14,
  fleetExponent: 0.62,
  /** Pallet moves per outbound pallet (pick to the staging lane, then load). */
  outboundMoves: 1.6,
  /** Pallet moves per inbound pallet at a site with a sorting area (unload into a sort lane, then put away from it). */
  sortedInboundMoves: 2,
  /** Dock minutes per truck: manoeuvres plus time per pallet at the door (a conveyor door unloads far quicker: no forklift trips). */
  dockBase: 6,
  dockPerPallet: 3.5,
  conveyorPerPallet: 0.8,
  /**
   * Door minutes per truck at a parcel hub, measured with the workload audit on the hub (scripts/workload-audit.ts,
   * "door held per truck", the grow career): an order loads at the loading doors under the rush's forklift traffic
   * (every delivery's cage is put away from the sort hall by forklift, so the loading doors are what gives), 7.5
   * minutes and 4.4 a pallet against the classic building's 6 and 3.5; a delivery holds its inbound door for the
   * drive round the ring road as well, 9.5 minutes a truck against 6.
   */
  hubLoadBase: 7.5,
  hubLoadPerPallet: 4.4,
  hubUnloadBase: 9.5,
  /** Share of the day a dock can realistically be in use. */
  dockUsable: 0.8,
};

/** The door minutes an order takes at a site: a hub's loading doors are weighed by the hub's own measurement. */
export function loadMinutes(hub: boolean, pallets: number): number {
  return hub ? WORKLOAD.hubLoadBase + pallets * WORKLOAD.hubLoadPerPallet : WORKLOAD.dockBase + pallets * WORKLOAD.dockPerPallet;
}

/** The door minutes a delivery takes at a site, at `perPallet` a pallet (by the share of conveyor doors): a hub's inbound door is held for the drive round too. */
export function unloadMinutes(hub: boolean, pallets: number, perPallet: number): number {
  return (hub ? WORKLOAD.hubUnloadBase : WORKLOAD.dockBase) + pallets * perPallet;
}

/**
 * The capacity forecast's figures for the limits the 1.12 estimate left out (systems/capacityForecast.ts): how long a
 * forklift stays in a one-forklift lane per visit (sim seconds, by job), how fast sorters scan, the energy a move
 * takes. Measured in the simulation with scripts/workload-audit.ts (docs/workload-forecast-calibration.md).
 */
export const CAPACITY = {
  /** Sim seconds in a game hour. */
  simSecondsPerHour: 360,
  /**
   * Share of an hour a one-forklift lane can be in use: the next forklift has to come in from the cross aisle, and
   * the lane admits no more than LANE_ADMIT at once (the sorting area's lane levels off at 70–78% in the busiest runs).
   */
  laneUsable: 0.75,
  /** In the sorting area: dropping a delivery into a sort lane, and taking a sorted pallet out to the racks (14–21 s measured). */
  sortDropSeconds: 17,
  sortTakeSeconds: 17,
  /** In a door's lane: per pallet unloaded, and per visit for an order, picked into staging and then loaded (12–16 s measured). */
  doorInSeconds: 14,
  doorOutSeconds: 13.5,
  doorOutVisits: 2,
  /** The busiest door against an even share. */
  doorSkew: 1.2,
  /** Pallets a sorter scans, checks and labels in a game hour, walking between the lanes included. */
  sorterPerHour: 60,
  /** A hub's sorter, who pushes each cage from the chute bank to a holding row as well: measured with the workload audit (8.4 an hour in the grow career, rows nearest the bank). */
  hubSorterPerHour: 9,
  /** Battery % a pallet move takes, driving there and back and the queueing on the way included (5–16 measured; 9 typical). */
  energyPerMove: 9,
  /** Share of an hour a charger is charging (the next forklift needs a moment to come in). */
  chargerUsable: 0.85,
  /** An estimate names the bottleneck over a modelled limit only when it is this much tighter (its figure is weighted by this). */
  estimateWeight: 0.9,
  /** Charging from this battery level or higher sends forklifts to the chargers often: a risk note. */
  highThreshold: 50,
};

export interface StarterDef {
  client: string;
  skus: string[];
  inPerDay: number;
  outPerDay: number;
}

/**
 * A new career's small unit at Southfield: two van clients for goods and the post (sacks of mail and parcels), sized
 * so the two doors and two forklifts run at about half their rush-hour capacity, with room to sign a client or two of
 * the player's own before it needs upgrades.
 */
export const UNIT_STARTERS: { tier: number; termDays: number; clients: StarterDef[] } = {
  tier: 1,
  termDays: 3,
  clients: [
    { client: 'Northgate Retail', skus: ['WTR-24', 'BX-M', 'PLC-40'], inPerDay: 8, outPerDay: 9 },
    { client: 'Metro Builders', skus: ['GLV-N', 'HLM-Y', 'TPE-48'], inPerDay: 7, outPerDay: 8 },
    { client: 'Larkspur Post', skus: ['MAIL-B', 'PCL-M'], inPerDay: 5, outPerDay: 5 },
  ],
};

/**
 * Each site's opening clients (tier-1 terms at Southfield, the site's own tier
 * elsewhere), sized so a newly opened site runs at about three quarters of
 * its rush-hour capacity: room for one more client before it needs upgrades.
 */
export const STARTERS: Record<SiteId, { tier: number; termDays: number; clients: StarterDef[] }> = {
  southfield: {
    tier: 1,
    termDays: 3,
    clients: [
      { client: 'Northgate Retail', skus: ['WTR-24', 'BX-M', 'PLC-40'], inPerDay: 12, outPerDay: 13 },
      { client: 'Metro Builders', skus: ['GLV-N', 'HLM-Y', 'TPE-48'], inPerDay: 11, outPerDay: 12 },
    ],
  },
  riverside: {
    tier: 2,
    termDays: 3,
    clients: [
      { client: 'Summit Electronics', skus: ['ELC-T', 'BX-M'], inPerDay: 9, outPerDay: 10 },
      { client: 'Lakeview Hardware', skus: ['MCH-P', 'TPE-48', 'GLV-N'], inPerDay: 8, outPerDay: 9 },
      { client: 'Oakridge Market', skus: ['WTR-24', 'TPE-48'], inPerDay: 5, outPerDay: 5 },
    ],
  },
  eastport: {
    tier: 3,
    termDays: 3,
    clients: [
      { client: 'Polar Farms', skus: ['PEA-F', 'WTR-24'], inPerDay: 9, outPerDay: 10 },
      { client: 'Sunvale Grocers', skus: ['WTR-24', 'BX-M', 'PLC-40'], inPerDay: 8, outPerDay: 9 },
    ],
  },
  regional: {
    tier: 4,
    termDays: 3,
    clients: [
      { client: 'Chemco Solutions', skus: ['SLV-H', 'PLC-40'], inPerDay: 3, outPerDay: 3 },
      { client: 'Kingsport Packaging', skus: ['BX-M', 'TPE-48', 'PLC-40'], inPerDay: 5, outPerDay: 5 },
      { client: 'Clearwater Clinic', skus: ['GLV-N', 'HLM-Y'], inPerDay: 4, outPerDay: 4 },
      { client: 'Brightline Components', skus: ['ELC-T', 'MCH-P'], inPerDay: 3, outPerDay: 3 },
      { client: 'Harbor & Co.', skus: ['PEA-F', 'WTR-24'], inPerDay: 3, outPerDay: 4 },
    ],
  },
};
