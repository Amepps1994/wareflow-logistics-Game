/**
 * The WareFlow network: four sites on the same site plan, each with its own
 * starting fixtures, fleet, stock, customer mix, traffic and scenery.
 * Upgrades add to a site's fixtures up to what the building can hold
 * (5 docks, 8 rack lines, 3 chargers, one cold room).
 */
import type { UpgradeId } from '../../types/game';
import { UPGRADE_BY_ID, type UpgradeDef } from './upgrades';

export type SiteId = 'southfield' | 'riverside' | 'eastport' | 'regional';
export type Scenery = 'city' | 'river' | 'harbour' | 'interstate';

export interface SiteFixtures {
  docks: number;
  rackFaces: number;
  chargers: number;
  coldRoom: boolean;
}

export interface SiteDef {
  id: SiteId;
  code: string;
  name: string;
  short: string;
  address: string;
  /** Network level needed to open the site. */
  unlockLevel: number;
  /** One-off cost of opening it (lease, fit-out, hiring). */
  openCost: number;
  fixtures: SiteFixtures;
  forklifts: number;
  /** Units per SKU in the racks on opening day. */
  stock: Record<string, number>;
  /** Weight per SKU for what this site's customers order and suppliers send (default 1). */
  demand: Partial<Record<string, number>>;
  /** Multiplier on the time between contracts (below 1 is busier). */
  volume: number;
  scenery: Scenery;
  /** One line for the site menu. */
  pitch: string;
  /** Id ranges, so trucks and shipments read differently at each site. */
  counters: { truck: number; shipment: number; pallet: number; lot: number };
}

/** What the building can hold, whatever is bought. */
export const FIXTURE_LIMITS = { docks: 5, rackFaces: 8, chargers: 3 };

export const SITES: SiteDef[] = [
  {
    id: 'southfield',
    code: 'WH-01',
    name: 'Southfield Distribution Center',
    short: 'Southfield DC',
    address: '2200 Southfield Ave',
    unlockLevel: 1,
    openCost: 0,
    fixtures: { docks: 3, rackFaces: 5, chargers: 2, coldRoom: false },
    forklifts: 2,
    stock: { 'BX-M': 334, 'WTR-24': 364, 'GLV-N': 405, 'PLC-40': 208 },
    demand: {},
    volume: 1,
    scenery: 'city',
    pitch: 'The original depot: packaging, drinks and safety gear for the city.',
    counters: { truck: 2490, shipment: 78466, pallet: 1000, lot: 870 },
  },
  {
    id: 'riverside',
    code: 'WH-02',
    name: 'Riverside Hub',
    short: 'Riverside Hub',
    address: '12 Riverside Dr',
    unlockLevel: 2,
    openCost: 30000,
    fixtures: { docks: 4, rackFaces: 6, chargers: 2, coldRoom: false },
    forklifts: 3,
    stock: { 'ELC-T': 192, 'MCH-P': 96, 'BX-M': 300, 'TPE-48': 576, 'GLV-N': 240, 'WTR-24': 208 },
    demand: { 'ELC-T': 2.6, 'MCH-P': 2.6, 'TPE-48': 1.2, 'BX-M': 0.8, 'WTR-24': 0.6, 'GLV-N': 0.6, 'PLC-40': 0.6, 'HLM-Y': 0.6 },
    volume: 0.9,
    scenery: 'river',
    pitch: 'A quayside hub for electronics and machine parts. Four docks, six rack lines, three forklifts.',
    counters: { truck: 5100, shipment: 81200, pallet: 20000, lot: 3100 },
  },
  {
    id: 'eastport',
    code: 'WH-03',
    name: 'Eastport Cold Chain',
    short: 'Eastport',
    address: '7 Harbor Way',
    unlockLevel: 3,
    openCost: 45000,
    fixtures: { docks: 3, rackFaces: 5, chargers: 3, coldRoom: true },
    forklifts: 3,
    stock: { 'PEA-F': 600, 'WTR-24': 364, 'BX-M': 240, 'PLC-40': 160 },
    demand: { 'PEA-F': 3, 'WTR-24': 1.6, 'BX-M': 0.6, 'PLC-40': 0.6, 'GLV-N': 0.5, 'TPE-48': 0.5, 'HLM-Y': 0.4, 'ELC-T': 0.4, 'MCH-P': 0.3 },
    volume: 0.95,
    scenery: 'harbour',
    pitch: 'A harbour cold store: frozen food through a 16-position cold room, three chargers.',
    counters: { truck: 7300, shipment: 84500, pallet: 40000, lot: 5200 },
  },
  {
    id: 'regional',
    code: 'WH-04',
    name: 'Regional Distribution Center',
    short: 'Regional DC',
    address: '480 Interstate Blvd',
    unlockLevel: 4,
    openCost: 70000,
    fixtures: { docks: 5, rackFaces: 8, chargers: 3, coldRoom: true },
    forklifts: 4,
    stock: {
      'BX-M': 480,
      'WTR-24': 416,
      'GLV-N': 400,
      'PLC-40': 240,
      'TPE-48': 576,
      'HLM-Y': 192,
      'ELC-T': 144,
      'MCH-P': 72,
      'PEA-F': 360,
      'SLV-H': 108,
    },
    demand: { 'SLV-H': 2 },
    volume: 0.72,
    scenery: 'interstate',
    pitch: 'The biggest building on the network: five docks, eight rack lines and hazardous goods.',
    counters: { truck: 9400, shipment: 88800, pallet: 60000, lot: 7400 },
  },
];

export const SITE_BY_ID: Record<SiteId, SiteDef> = Object.fromEntries(SITES.map((s) => [s.id, s])) as Record<SiteId, SiteDef>;

export function siteDef(id: string): SiteDef {
  return SITE_BY_ID[id as SiteId] ?? SITES[0]!;
}

export function isSiteId(id: unknown): id is SiteId {
  return typeof id === 'string' && id in SITE_BY_ID;
}

/** Fixtures in place at a site once its upgrades are counted. */
export function effectiveFixtures(siteId: string, upgrades: Partial<Record<UpgradeId, number>>): SiteFixtures {
  const base = siteDef(siteId).fixtures;
  return {
    docks: Math.min(FIXTURE_LIMITS.docks, base.docks + (upgrades.extraDock ?? 0)),
    rackFaces: Math.min(FIXTURE_LIMITS.rackFaces, base.rackFaces + (upgrades.expandedStorage ?? 0)),
    chargers: Math.min(FIXTURE_LIMITS.chargers, Math.max(base.chargers, (upgrades.fastCharger ?? 0) > 0 ? 3 : 2)),
    coldRoom: base.coldRoom || (upgrades.coldRoom ?? 0) > 0,
  };
}

/** How many levels of an upgrade a site can take (fixtures it already has use up the room). */
export function upgradeLimit(def: UpgradeDef, siteId: string): number {
  const base = siteDef(siteId).fixtures;
  switch (def.id) {
    case 'extraDock':
      return Math.max(0, Math.min(def.maxLevel, FIXTURE_LIMITS.docks - base.docks));
    case 'expandedStorage':
      return Math.max(0, Math.min(def.maxLevel, FIXTURE_LIMITS.rackFaces - base.rackFaces));
    case 'coldRoom':
      return base.coldRoom ? 0 : def.maxLevel;
    default:
      return def.maxLevel;
  }
}

/** Whether a site can still buy another level of an upgrade. */
export function canBuyUpgrade(siteId: string, upgrades: Partial<Record<UpgradeId, number>>, id: UpgradeId): boolean {
  return (upgrades[id] ?? 0) < upgradeLimit(UPGRADE_BY_ID[id], siteId);
}

/**
 * The card's effect line for the next level at a site. Docks, rack faces and
 * chargers are named from what the building already has: Riverside's first
 * extra dock is Dock 5, and a site with three chargers gets no "third charger".
 */
export function upgradeEffectText(def: UpgradeDef, nextLevel: number, siteId: string): string {
  const base = siteDef(siteId).fixtures;
  switch (def.id) {
    case 'extraDock':
      return `Builds Dock ${base.docks + nextLevel}`;
    case 'expandedStorage':
      return `+${Math.round(100 / (base.rackFaces + nextLevel - 1))}% warehouse capacity`;
    case 'fastCharger':
      return nextLevel === 1 && base.chargers < FIXTURE_LIMITS.chargers ? 'Charging +60% and a third charger' : def.effect(nextLevel);
    default:
      return def.effect(nextLevel);
  }
}

/** Customer/supplier weight of a SKU at a site. */
export function demandWeight(siteId: string, sku: string): number {
  return siteDef(siteId).demand[sku] ?? 1;
}
