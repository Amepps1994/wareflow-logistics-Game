/**
 * ScheduleSystem — generates contracts (inbound deliveries and outbound
 * orders) and books the trucks that carry them. Volume, pallet counts, truck
 * types and deadlines scale with the network level, reputation and time of day.
 */
import type { GameState, Priority, ShipmentLine, TruckKind } from '../../types/game';
import { CARRIERS, DESTINATIONS, DRIVERS, SUPPLIERS } from '../../data/carriers';
import { PRODUCTS, product } from '../../data/products';
import { ECONOMY } from '../config/balance';
import { levelDef } from '../config/levels';
import { demandWeight, effectiveFixtures, siteDef } from '../config/sites';
import { TRUCK_SPECS } from '../config/vehicles';
import { createPallet, createShipment, createTruck, randomPlate } from '../entities/factories';
import type { SimContext } from '../simulation/context';
import { computeInventory } from '../simulation/helpers';
import { chance, pick, rand, randInt, weightedPick } from '../simulation/rng';
import { clamp } from '../../utils/math';
import { hourOf, simSecondsFromGameMinutes } from '../../utils/format';
import { releaseOutbound } from './shipmentSystem';

/** Sim seconds from spawning on the road to stopping at the barrier. */
export const ROAD_TRAVEL = { west: 22, east: 16 };

export function scheduleSystem(ctx: SimContext): void {
  const { s } = ctx;
  const sch = s.scheduler;
  if (s.tutorial.active && s.tutorial.step < 3) return; // keep the opening calm while learning
  const busy = trafficLoad(s);
  const lvl = levelDef(s.progress.level);
  const site = siteDef(s.siteId);
  const cap = 7 + s.progress.level * 2 + (site.fixtures.docks - 3) * 2;
  if (s.time >= sch.nextInboundAt) {
    if (busy < cap) scheduleInbound(ctx);
    sch.nextInboundAt = s.time + simSecondsFromGameMinutes(rand(s, ...lvl.inboundEvery) * pace(s) * site.volume);
  }
  if (s.time >= sch.nextOutboundAt) {
    if (busy < cap) scheduleOutbound(ctx);
    sch.nextOutboundAt = s.time + simSecondsFromGameMinutes(rand(s, ...lvl.outboundEvery) * pace(s) * site.volume);
  }
  if (sch.surge > 0 && s.tick % 30 === 0 && chance(s, 0.04)) {
    sch.surge--;
    scheduleInbound(ctx, { surge: true });
  }
}

function trafficLoad(s: GameState): number {
  return Object.values(s.trucks).filter((t) => t.status !== 'inTransit' && t.status !== 'completed').length;
}

/** Interval multiplier: rush hours are busier, nights quieter, reputation brings work. */
function pace(s: GameState): number {
  const h = hourOf(s.time);
  let f = 1;
  if ((h >= 9 && h < 11.5) || (h >= 14 && h < 16.5)) f = 0.8;
  else if (h >= 20 || h < 6) f = 1.7;
  const rep = clamp(1.25 - s.reputation / 200, 0.75, 1.3);
  return f * rep;
}

export function repMult(s: GameState): number {
  return 0.85 + (s.reputation / 100) * 0.3;
}

function storable(s: GameState, sku: string): boolean {
  const st = product(sku).storage;
  if (st === 'cold') return effectiveFixtures(s.siteId, s.upgrades).coldRoom;
  return true;
}

function pickKind(s: GameState, pallets: number): TruckKind {
  const lvl = levelDef(s.progress.level);
  const fitting = lvl.truckKinds.filter((k) => TRUCK_SPECS[k].capacity[1] >= pallets);
  return fitting.length ? pick(s, fitting) : 'semi';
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
  surge?: boolean;
  sku?: string;
  pallets?: number;
  etaMinutes?: number;
  expedite?: boolean;
}

export function scheduleInbound(ctx: SimContext, opts: InboundOpts = {}): string | null {
  const { s, L } = ctx;
  const lvl = levelDef(s.progress.level);
  const inv = computeInventory(s, L);
  const skus = s.activeSkus.filter((k) => storable(s, k));
  if (!skus.length) return null;
  // Suppliers ship more of what is running low.
  const weight = (sku: string) => {
    const e = inv[sku];
    const pr = product(sku);
    const have = (e?.quantity ?? 0) + (e?.incoming ?? 0);
    return clamp(1.7 - have / (pr.reorderThreshold * 3.2), 0.12, 1.7) * demandWeight(s.siteId, sku);
  };
  const first = opts.sku ?? weightedPick(s, skus, weight);
  const chosen = [first];
  if (!opts.sku && chance(s, 0.35)) {
    const other = weightedPick(s, skus.filter((k) => k !== first), weight);
    if (other) chosen.push(other);
  }
  let total = opts.pallets ?? randInt(s, lvl.pallets[0], lvl.pallets[1]);
  const kind = pickKind(s, total);
  total = Math.min(total, TRUCK_SPECS[kind].capacity[1]);
  const lines = splitLines(s, chosen, total);
  const side: -1 | 1 = chance(s, 0.55) ? -1 : 1;
  const carrierPool = CARRIERS.filter((c) => c.id !== 'wareflow');
  const carrier = pick(s, carrierPool);
  const supplierList = SUPPLIERS[product(first).category] ?? ['Generic Supply'];
  const supplier = pick(s, supplierList);
  const eta = s.time + simSecondsFromGameMinutes(opts.etaMinutes ?? randInt(s, 20, 34));
  const deadline = eta + simSecondsFromGameMinutes(75 * lvl.deadlineSlack);
  let revenue = total * ECONOMY.inboundPerPallet * lvl.valueMult * repMult(s);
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
  // supplier-side milestones happened before the truck set off
  sh.steps.confirmed = s.time - simSecondsFromGameMinutes(randInt(s, 50, 90));
  sh.steps.picked = s.time - simSecondsFromGameMinutes(randInt(s, 25, 45));
  sh.steps.loaded = s.time - simSecondsFromGameMinutes(randInt(s, 8, 20));
  sh.steps.transit = s.time;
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
  priority?: Priority;
  sku?: string;
  pallets?: number;
  etaMinutes?: number;
  allowanceMinutes?: number;
}

export function scheduleOutbound(ctx: SimContext, opts: OutboundOpts = {}): string | null {
  const { s, L } = ctx;
  const lvl = levelDef(s.progress.level);
  const inv = computeInventory(s, L);
  const skus = s.activeSkus.filter((k) => storable(s, k));
  if (!skus.length) return null;
  const avail = (sku: string) => (inv[sku]?.pallets ?? 0) - (inv[sku]?.reserved ?? 0);
  const want = (sku: string) => demandWeight(s.siteId, sku);
  let total = opts.pallets ?? randInt(s, Math.max(2, lvl.pallets[0] - 1), Math.max(3, lvl.pallets[1] - 1));
  // Most orders are for products in stock; some chase products that are running out.
  const chooseShort = chance(s, 0.12);
  const first =
    opts.sku ??
    (chooseShort ? weightedPick(s, skus, (k) => (1 / (1 + avail(k))) * want(k)) : weightedPick(s, skus, (k) => (Math.max(0, avail(k)) + 0.05) * want(k)));
  const chosen = [first];
  if (!opts.sku && chance(s, 0.4)) {
    const others = skus.filter((k) => k !== first && avail(k) > 0);
    if (others.length) chosen.push(weightedPick(s, others, (k) => avail(k) * want(k)));
  }
  if (!opts.pallets && !chooseShort) {
    const possible = chosen.reduce((a, k) => a + Math.max(0, avail(k)), 0);
    if (possible > 0) total = Math.max(1, Math.min(total, possible));
  }
  const kind = pickKind(s, total);
  total = Math.min(total, TRUCK_SPECS[kind].capacity[1]);
  const lines = splitLines(s, chosen, total);
  const own = siteDef(s.siteId);
  const dest = pick(s, DESTINATIONS.filter((d) => d.place !== own.short && d.customer !== own.name && d.place !== own.name));
  const priority: Priority = opts.priority ?? (chance(s, 0.18) ? 'express' : 'standard');
  const prioMult = priority === 'rush' ? ECONOMY.rushMult : priority === 'express' ? ECONOMY.expressMult : 1;
  const allowance = (opts.allowanceMinutes ?? 42) * lvl.deadlineSlack * (priority === 'express' ? 0.75 : priority === 'rush' ? 0.65 : 1);
  const eta = s.time + simSecondsFromGameMinutes(opts.etaMinutes ?? randInt(s, 24, 38));
  const transit = simSecondsFromGameMinutes(dest.transit);
  const deadline = eta + simSecondsFromGameMinutes(allowance) + transit;
  const revenue = Math.round(total * ECONOMY.outboundPerPallet * prioMult * lvl.valueMult * repMult(s));
  const carrier = chance(s, 0.45) ? CARRIERS.find((c) => c.id === 'wareflow')! : pick(s, CARRIERS.filter((c) => c.id !== 'wareflow'));
  const sh = createShipment(s, {
    type: 'outbound',
    carrierId: carrier.id,
    customer: dest.customer,
    origin: s.siteName,
    destination: dest.place,
    lines,
    eta,
    deadline,
    priority,
    revenue,
    penalty: Math.round(revenue * ECONOMY.latePenaltyShare),
    transitTime: transit,
  });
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

export const ALL_PRODUCTS = PRODUCTS;
