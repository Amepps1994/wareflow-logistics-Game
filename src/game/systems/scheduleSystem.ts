/**
 * ScheduleSystem — books the trucks that carry the site's work. Each active
 * client contract books deliveries and orders at its agreed daily rate (busier
 * in the rush hours, quieter at night), for its own products, windows and pay.
 * One-off loads (rush orders, surges, reorders, debug spawns) go through the
 * same booking code with spot terms from the network level.
 */
import type { Contract, GameState, InventoryEntry, Priority, ShipmentLine, TruckKind } from '../../types/game';
import { CARRIERS, DESTINATIONS, DRIVERS, SUPPLIERS } from '../../data/carriers';
import { PRODUCTS, product } from '../../data/products';
import type { SiteLayout } from '../layout/siteLayout';
import { ECONOMY } from '../config/balance';
import { COVER_HOURS, COVER_SKIP, RATE_MEAN, STANDARD, inboundPallets, outboundPallets, payForReputation, rateAt, tierDef } from '../config/contracts';
import { demandWeight, effectiveFixtures, siteDef } from '../config/sites';
import { peakPay, peakVolume } from '../config/peak';
import { TRUCK_SPECS } from '../config/vehicles';
import { fitToSite, siteTier, siteTrucks } from '../config/warehouse';
import { createPallet, createShipment, createTruck, randomPlate } from '../entities/factories';
import type { SimContext } from '../simulation/context';
import { computeInventory, storageCounts } from '../simulation/helpers';
import { chance, pick, rand, randInt, weightedPick } from '../simulation/rng';
import { clamp } from '../../utils/math';
import { hourOf, simSecondsFromGameMinutes } from '../../utils/format';
import { releaseOutbound } from './shipmentSystem';
import { officeEffects } from './officeEffects';
import { OFF_PEAK_RATE_MEAN, applyOffPeakChange, deferDelivery } from './offPeak';
import { OFF_PEAK } from '../config/appointments';

/** Sim seconds from spawning on the road to stopping at the barrier. */
export const ROAD_TRAVEL = { west: 22, east: 16 };

/** How shipments are booked: a contract's terms, or spot terms for one-off loads. */
export interface Booking {
  contractId: string | null;
  /** Named on outbound orders (spot orders take the destination's customer). */
  client: string | null;
  skus: string[];
  pallets: [number, number];
  truckKinds: TruckKind[];
  unloadWindow: number;
  loadWindow: number;
  rateIn: number;
  rateOut: number;
  expressShare: number;
  /** Where orders go (null: anywhere). */
  destinations: string[] | null;
  /** A client's stock target (pallets) and its order/delivery pallet ratio: deliveries follow its stock. */
  cover: { target: number; balance: number } | null;
}

export function contractBooking(c: Contract): Booking {
  const t = c.terms;
  const outPerDay = t.outPerDay * outboundPallets(t);
  const inPerDay = Math.max(0.1, t.inPerDay * inboundPallets(t));
  return {
    contractId: c.id,
    client: c.client,
    skus: c.skus,
    pallets: t.pallets,
    truckKinds: t.truckKinds,
    unloadWindow: t.unloadWindow,
    loadWindow: t.loadWindow,
    // off-peak deliveries agreed: the client pays that much less a pallet (systems/offPeak)
    rateIn: t.offPeak ? t.rateIn * (1 - OFF_PEAK.discount) : t.rateIn,
    rateOut: t.rateOut,
    expressShare: t.expressShare,
    destinations: c.destinations,
    cover: { target: Math.max(4, (outPerDay * COVER_HOURS) / 24), balance: outPerDay / inPerDay },
  };
}

/** Game minutes a window grows by for a load of `pallets` (big loads take longer at the door; see STANDARD.perPallet). */
export function loadAllowance(pallets: number): number {
  return Math.max(0, pallets - STANDARD.basePallets) * STANDARD.perPallet;
}

/** Pay multiplier from reputation for spot work and new offers. */
export function repMult(s: GameState): number {
  return payForReputation(s.reputation);
}

/** Terms for one-off loads: the network level's tier (as big as the building takes), today's reputation, any of the site's products. */
export function spotBooking(s: GameState): Booking {
  const tier = tierDef(siteTier(s, s.progress.level));
  const fit = fitToSite(tier.truckKinds, tier.pallets, siteTrucks(s));
  return {
    contractId: null,
    client: null,
    skus: s.activeSkus,
    pallets: fit.pallets,
    truckKinds: fit.truckKinds,
    unloadWindow: STANDARD.unloadWindow * tier.slack,
    loadWindow: STANDARD.loadWindow * tier.slack,
    rateIn: STANDARD.rateIn * tier.value * repMult(s),
    rateOut: STANDARD.rateOut * tier.value * repMult(s),
    expressShare: tier.expressShare,
    destinations: null,
    cover: null,
  };
}

/** The contract a product's spot load is billed to, when one stocks it. */
export function bookingForSku(s: GameState, sku: string): Booking {
  const c = Object.values(s.contracts.active).find((k) => k.status === 'active' && k.skus.includes(sku));
  return c ? contractBooking(c) : spotBooking(s);
}

export function scheduleSystem(ctx: SimContext): void {
  const { s } = ctx;
  // the guided shift is about its own trucks: with the autopilot off, client trucks would only queue and run late,
  // so the clients' flows start when it ends (restartStarterFlows)
  if (s.tutorial.active) return;
  // safety valve: a yard this full defers new bookings a little (they are not lost)
  const cap = 9 + effectiveFixtures(s).docks * 3;
  let busy = trafficLoad(s);
  for (const c of Object.values(s.contracts.active)) {
    if (c.status !== 'active') continue;
    // an off-peak agreement asked for takes effect at its midnight (systems/offPeak)
    if (c.offPeakChange) applyOffPeakChange(c, s.time);
    // the peak season brings more trucks: far more for the post and the parcel carriers (config/peak.ts)
    const volume = peakVolume(s.day, c.skus);
    if (s.time >= c.nextInAt) {
      // an off-peak client books no delivery that would come in the rush: it waits until after (no random draw)
      const wait = deferDelivery(c, s.time);
      if (wait !== null) c.nextInAt = wait;
      else {
        if (busy < cap && scheduleInbound(ctx, { booking: contractBooking(c), routine: true })) busy++;
        const mean = c.terms.offPeak ? OFF_PEAK_RATE_MEAN : RATE_MEAN;
        c.nextInAt = s.time + (busy < cap ? bookingInterval(s, c.terms.inPerDay * volume, mean) : simSecondsFromGameMinutes(10));
      }
    }
    if (s.time >= c.nextOutAt) {
      if (busy < cap && scheduleOutbound(ctx, { booking: contractBooking(c) })) busy++;
      c.nextOutAt = s.time + (busy < cap ? bookingInterval(s, c.terms.outPerDay * volume) : simSecondsFromGameMinutes(10));
    }
  }
  const sch = s.scheduler;
  if (sch.surge > 0 && s.tick % 30 === 0 && chance(s, 0.04)) {
    sch.surge--;
    scheduleInbound(ctx, { surge: true });
  }
}

function trafficLoad(s: GameState): number {
  let n = 0;
  for (const t of Object.values(s.trucks)) if (t.status !== 'inTransit' && t.status !== 'completed') n++;
  return n;
}

/** Sim seconds until the next booking for a flow of `perDay` trucks a day (rush hours busier, nights quieter: TRAFFIC). */
export function bookingInterval(s: GameState, perDay: number, mean = RATE_MEAN): number {
  const minutes = ((24 * 60) / Math.max(0.1, perDay)) * (mean / rateAt(hourOf(s.time)));
  return simSecondsFromGameMinutes(minutes * rand(s, 0.75, 1.25));
}

function storable(s: GameState, sku: string): boolean {
  const st = product(sku).storage;
  if (st === 'cold') return effectiveFixtures(s).coldRoom;
  return true;
}

/**
 * The truck for a load: one of the booking's kinds that the site takes and that carries it, else the biggest the
 * site takes (the load is cut to fit). A small unit only ever sees vans, whatever a client or a spot load asked for.
 */
function pickKind(s: GameState, kinds: TruckKind[], pallets: number): TruckKind {
  const allowed = siteTrucks(s);
  const usable = kinds.filter((k) => allowed.includes(k));
  const fitting = usable.filter((k) => TRUCK_SPECS[k].capacity[1] >= pallets);
  if (fitting.length) return pick(s, fitting);
  return [...allowed].sort((a, b) => TRUCK_SPECS[b].capacity[1] - TRUCK_SPECS[a].capacity[1])[0] ?? 'van';
}

/**
 * Pallet positions free for a product in the cold room or the hazard cage: the zone's capacity less what is in it and
 * what is on its way there (aboard a truck, in a staging or sort lane, on a forklift). Unbounded for the general racks.
 */
function zoneRoom(s: GameState, L: SiteLayout, inv: Record<string, InventoryEntry>, sku: string): number {
  const zone = product(sku).storage;
  if (zone !== 'cold' && zone !== 'hazard') return Infinity;
  const c = storageCounts(s, L, zone);
  let incoming = 0;
  for (const p of PRODUCTS) if (p.storage === zone) incoming += (inv[p.sku]?.incoming ?? 0) / p.unitsPerPallet;
  return c.capacity - c.used - Math.ceil(incoming - 1e-9);
}

/** The lines cut down to a truck's capacity, from the last line back. */
function trimLines(lines: ShipmentLine[], capacity: number): ShipmentLine[] {
  let over = lines.reduce((a, l) => a + l.pallets, 0) - capacity;
  const out = lines.map((l) => ({ ...l }));
  for (let k = out.length - 1; k >= 0 && over > 0; k--) {
    const cut = Math.min(over, out[k]!.pallets - (k === 0 ? 1 : 0));
    out[k]!.pallets -= cut;
    over -= cut;
  }
  return out.filter((l) => l.pallets > 0);
}

function splitLines(s: GameState, skus: string[], total: number): ShipmentLine[] {
  if (skus.length === 1 || total < 2) return [{ sku: skus[0]!, pallets: total }];
  const first = Math.max(1, Math.round(total * rand(s, 0.4, 0.7)));
  return [
    { sku: skus[0]!, pallets: first },
    { sku: skus[1]!, pallets: total - first },
  ];
}

export interface InboundOpts {
  booking?: Booking;
  /** A client's routine delivery: skipped when its stock is already well above its target. */
  routine?: boolean;
  surge?: boolean;
  sku?: string;
  pallets?: number;
  etaMinutes?: number;
  expedite?: boolean;
}

export function scheduleInbound(ctx: SimContext, opts: InboundOpts = {}): string | null {
  const { s, L } = ctx;
  const b = opts.booking ?? (opts.sku ? bookingForSku(s, opts.sku) : spotBooking(s));
  const inv = computeInventory(s, L);
  const skus = b.skus.filter((k) => storable(s, k));
  if (!skus.length && !opts.sku) return null;
  // suppliers ship more of what is running low
  const weight = (sku: string) => {
    const e = inv[sku];
    const pr = product(sku);
    const have = (e?.quantity ?? 0) + (e?.incoming ?? 0);
    return clamp(1.7 - have / (pr.reorderThreshold * 3.2), 0.12, 1.7) * demandWeight(s.siteId, sku);
  };
  const first = opts.sku ?? weightedPick(s, skus, weight);
  const chosen = [first];
  if (!opts.sku && skus.length > 1 && chance(s, 0.35)) {
    const other = weightedPick(s, skus.filter((k) => k !== first), weight);
    if (other) chosen.push(other);
  }
  let total = opts.pallets ?? randInt(s, b.pallets[0], b.pallets[1]);
  if (b.cover && opts.pallets === undefined) {
    // the client tops its stock up towards its target: bigger loads when low, smaller when it piles up
    const have = skus.reduce((a, k) => a + (inv[k]?.pallets ?? 0) + (inv[k]?.incoming ?? 0) / product(k).unitsPerPallet, 0);
    // well stocked (extra loads taken on, orders running slow): no delivery this time
    if (opts.routine && have >= b.cover.target * COVER_SKIP) return null;
    const factor = clamp(b.cover.balance * (2 - have / b.cover.target), 0.25, 1.5);
    total = Math.max(1, Math.round(total * factor));
  }
  let lines = splitLines(s, chosen, total);
  if (opts.pallets === undefined) {
    // a product kept in the cold room or the hazard cage: no more of it than the room there, or the pallets would
    // stand in the lanes until an order took some out (nothing of it until then; a load of something else still comes)
    lines = lines.map((l) => ({ ...l, pallets: Math.min(l.pallets, zoneRoom(s, L, inv, l.sku)) })).filter((l) => l.pallets > 0);
    if (!lines.length) return null;
    total = lines.reduce((a, l) => a + l.pallets, 0);
  }
  const kind = pickKind(s, b.truckKinds, total);
  lines = trimLines(lines, TRUCK_SPECS[kind].capacity[1]);
  total = lines.reduce((a, l) => a + l.pallets, 0);
  const side: -1 | 1 = chance(s, 0.55) ? -1 : 1;
  const carrierPool = CARRIERS.filter((c) => c.id !== 'wareflow');
  const carrier = pick(s, carrierPool);
  const supplierList = SUPPLIERS[product(first).category] ?? ['Generic Supply'];
  const supplier = pick(s, supplierList);
  const eta = s.time + simSecondsFromGameMinutes(opts.etaMinutes ?? randInt(s, 20, 34));
  const deadline = eta + simSecondsFromGameMinutes(b.unloadWindow + loadAllowance(total));
  let revenue = total * b.rateIn * peakPay(s.day);
  if (opts.surge) revenue *= 1.2;
  const sh = createShipment(s, {
    type: 'inbound',
    carrierId: carrier.id,
    customer: supplier,
    origin: supplier,
    destination: s.siteName,
    lines,
    eta,
    deadline,
    priority: 'standard',
    revenue: Math.round(revenue),
    penalty: Math.round(revenue * 0.35),
    transitTime: 0,
  });
  sh.contractId = b.contractId;
  // supplier-side milestones happened before the truck set off
  sh.steps.confirmed = s.time - simSecondsFromGameMinutes(randInt(s, 50, 90));
  sh.steps.picked = s.time - simSecondsFromGameMinutes(randInt(s, 25, 45));
  sh.steps.loaded = s.time - simSecondsFromGameMinutes(randInt(s, 8, 20));
  // its order, invoice and receipt are on record, and the supplier's shipping notice is in: logistics coordinators
  // book the delivery in from it, so it is expected at the gate
  sh.steps.recorded = sh.steps.confirmed;
  sh.steps.transit = s.time;
  if (officeEffects(s).advised) {
    sh.advised = true;
    if (s.office) s.office.advisedToday = (s.office.advisedToday ?? 0) + 1;
  }
  const spawnAt = Math.max(s.time, eta - (side < 0 ? ROAD_TRAVEL.west : ROAD_TRAVEL.east));
  const t = createTruck(s, {
    carrierId: carrier.id,
    driver: pick(s, DRIVERS),
    plate: randomPlate(s),
    kind,
    direction: 'inbound',
    shipmentId: sh.id,
    origin: supplier,
    destination: s.siteName,
    eta,
    spawnAt,
    deadline,
    fromSide: side,
    exitSide: chance(s, 0.5) ? -1 : 1,
    pts: [{ x: 0, z: 0 }],
  });
  sh.truckId = t.id;
  for (const line of lines) {
    for (let i = 0; i < line.pallets; i++) {
      const p = createPallet(s, line.sku, { kind: 'truck', truckId: t.id });
      p.shipmentId = sh.id;
      t.cargo.push(p.id);
      sh.palletIds.push(p.id);
    }
  }
  t.capacity = Math.max(t.capacity, t.cargo.length);
  return sh.id;
}

export interface OutboundOpts {
  booking?: Booking;
  priority?: Priority;
  sku?: string;
  pallets?: number;
  etaMinutes?: number;
  allowanceMinutes?: number;
  /** A client who has gone collecting its leftover stock: no late penalty, no on-time record (see Shipment.collection). */
  collection?: boolean;
}

export function scheduleOutbound(ctx: SimContext, opts: OutboundOpts = {}): string | null {
  const { s, L } = ctx;
  const b = opts.booking ?? (opts.sku ? bookingForSku(s, opts.sku) : spotBooking(s));
  const inv = computeInventory(s, L);
  const skus = b.skus.filter((k) => storable(s, k));
  if (!skus.length && !opts.sku) return null;
  const avail = (sku: string) => (inv[sku]?.pallets ?? 0) - (inv[sku]?.reserved ?? 0);
  const want = (sku: string) => demandWeight(s.siteId, sku);
  let total = opts.pallets ?? randInt(s, Math.max(2, b.pallets[0] - 1), Math.max(3, b.pallets[1] - 1));
  // Most orders are for products in stock; some chase products that are running out.
  const anyStock = skus.some((k) => avail(k) > 0);
  const chooseShort = !anyStock || chance(s, 0.12);
  const first =
    opts.sku ??
    (chooseShort ? weightedPick(s, skus, (k) => (1 / (1 + Math.max(0, avail(k)))) * want(k)) : weightedPick(s, skus, (k) => (Math.max(0, avail(k)) + 0.05) * want(k)));
  const chosen = [first];
  if (!opts.sku && chance(s, 0.4)) {
    const others = skus.filter((k) => k !== first && avail(k) > 0);
    if (others.length) chosen.push(weightedPick(s, others, (k) => avail(k) * want(k)));
  }
  if (!opts.pallets && !chooseShort) {
    const possible = chosen.reduce((a, k) => a + Math.max(0, avail(k)), 0);
    if (possible > 0) total = Math.max(1, Math.min(total, possible));
  }
  const kind = pickKind(s, b.truckKinds, total);
  total = Math.min(total, TRUCK_SPECS[kind].capacity[1]);
  const lines = splitLines(s, chosen, total);
  const own = siteDef(s.siteId);
  const notHere = (d: (typeof DESTINATIONS)[number]) => d.place !== own.short && d.customer !== own.name && d.place !== own.name;
  const listed = b.destinations ? DESTINATIONS.filter((d) => b.destinations!.includes(d.place) && notHere(d)) : [];
  const dest = pick(s, listed.length ? listed : DESTINATIONS.filter(notHere));
  const priority: Priority = opts.priority ?? (chance(s, b.expressShare) ? 'express' : 'standard');
  const prioMult = priority === 'rush' ? ECONOMY.rushMult : priority === 'express' ? ECONOMY.expressMult : 1;
  // an explicit allowance (a rush card) is the real window; a booking's own window is scaled by priority and grows with the load
  const allowance = opts.allowanceMinutes ?? b.loadWindow * (priority === 'express' ? STANDARD.expressWindow : priority === 'rush' ? STANDARD.rushWindow : 1) + loadAllowance(total);
  const eta = s.time + simSecondsFromGameMinutes(opts.etaMinutes ?? randInt(s, 24, 38));
  const transit = simSecondsFromGameMinutes(dest.transit);
  const deadline = eta + simSecondsFromGameMinutes(allowance) + transit;
  const revenue = Math.round(total * b.rateOut * prioMult * peakPay(s.day));
  const carrier = chance(s, 0.45) ? CARRIERS.find((c) => c.id === 'wareflow')! : pick(s, CARRIERS.filter((c) => c.id !== 'wareflow'));
  const sh = createShipment(s, {
    type: 'outbound',
    carrierId: carrier.id,
    customer: b.client ?? dest.customer,
    origin: s.siteName,
    destination: dest.place,
    lines,
    eta,
    deadline,
    priority,
    revenue,
    penalty: opts.collection ? 0 : Math.round(revenue * ECONOMY.latePenaltyShare),
    transitTime: transit,
  });
  sh.contractId = b.contractId;
  sh.collection = !!opts.collection;
  const side: -1 | 1 = chance(s, 0.5) ? -1 : 1;
  const spawnAt = Math.max(s.time, eta - (side < 0 ? ROAD_TRAVEL.west : ROAD_TRAVEL.east));
  const t = createTruck(s, {
    carrierId: carrier.id,
    driver: pick(s, DRIVERS),
    plate: randomPlate(s),
    kind,
    direction: 'outbound',
    shipmentId: sh.id,
    origin: s.siteName,
    destination: dest.place,
    eta,
    spawnAt,
    deadline,
    fromSide: side,
    exitSide: chance(s, 0.5) ? -1 : 1,
    pts: [{ x: 0, z: 0 }],
  });
  t.capacity = Math.max(TRUCK_SPECS[kind].capacity[1], total);
  sh.truckId = t.id;
  releaseOutbound(ctx, sh);
  return sh.id;
}
