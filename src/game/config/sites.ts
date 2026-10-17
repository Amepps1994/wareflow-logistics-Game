/**
 * The WareFlow network: four sites on the same site plan, each with its own
 * starting fixtures, fleet, stock, customer mix, traffic and scenery. Each
 * opens bigger than the last (a small unit, a warehouse, then two
 * distribution centres) and needs a higher level and reputation to open.
 * Upgrades add to a site's fixtures up to what the building can hold at its
 * size (config/warehouse.ts), and at most 5 docks, 8 rack lines, 3 chargers
 * and one cold room.
 */
import type { UpgradeId } from '../../types/game';
import { UPGRADE_BY_ID, type UpgradeDef } from './upgrades';
import { MAX_SIZE, SIZES, siteSize, sizeDef, type SizeDef, type SizedSite, type WarehouseSize } from './warehouse';

export type SiteId = 'southfield' | 'riverside' | 'eastport' | 'regional';
export type Scenery = 'city' | 'river' | 'harbour' | 'interstate';

export interface SiteFixtures {
  docks: number;
  rackFaces: number;
  chargers: number;
  coldRoom: boolean;
  /** Sort lanes in the east hall (the sorting area: bought as an upgrade, or built in with a building put up since it came). */
  sortingArea?: boolean;
}

export interface SiteDef {
  id: SiteId;
  code: string;
  name: string;
  short: string;
  address: string;
  /** Network level needed to open the site. */
  unlockLevel: number;
  /** Company reputation needed to open it (Southfield's is the career's start). */
  minReputation: number;
  /** One-off cost of opening it (lease, fit-out, hiring). */
  openCost: number;
  /** Its size and fixtures when it opens (a new career starts Southfield as a small unit). */
  size: WarehouseSize;
  start: SiteFixtures;
  /**
   * The fixtures it had before warehouse sizes: a site saved then (no `building` record) keeps them, takes every
   * truck and grows only with upgrades.
   */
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
    minReputation: 0,
    openCost: 0,
    size: 1,
    start: { docks: 2, rackFaces: 3, chargers: 2, coldRoom: false },
    fixtures: { docks: 3, rackFaces: 5, chargers: 2, coldRoom: false },
    forklifts: 2,
    stock: { 'BX-M': 240, 'WTR-24': 260, 'GLV-N': 320, 'PLC-40': 120, 'TPE-48': 288, 'HLM-Y': 48, 'MAIL-B': 72, 'PCL-M': 120 },
    demand: {},
    volume: 1,
    scenery: 'city',
    pitch: 'Where the company started: a small van unit for packaging, drinks, safety gear and the post.',
    counters: { truck: 2490, shipment: 78466, pallet: 1000, lot: 870 },
  },
  {
    id: 'riverside',
    code: 'WH-02',
    name: 'Riverside Hub',
    short: 'Riverside Hub',
    address: '12 Riverside Dr',
    unlockLevel: 2,
    minReputation: 65,
    openCost: 30000,
    size: 2,
    start: { docks: 4, rackFaces: 6, chargers: 2, coldRoom: false },
    fixtures: { docks: 4, rackFaces: 6, chargers: 2, coldRoom: false },
    forklifts: 3,
    stock: { 'ELC-T': 192, 'MCH-P': 96, 'BX-M': 300, 'TPE-48': 576, 'GLV-N': 240, 'WTR-24': 208 },
    demand: { 'ELC-T': 2.6, 'MCH-P': 2.6, 'TPE-48': 1.2, 'BX-M': 0.8, 'WTR-24': 0.6, 'GLV-N': 0.6, 'PLC-40': 0.6, 'HLM-Y': 0.6 },
    volume: 0.9,
    scenery: 'river',
    pitch: 'A quayside warehouse for electronics and machine parts: vans and lorries, four docks, six rack lines, three forklifts.',
    counters: { truck: 5100, shipment: 81200, pallet: 20000, lot: 3100 },
  },
  {
    id: 'eastport',
    code: 'WH-03',
    name: 'Eastport Cold Chain',
    short: 'Eastport',
    address: '7 Harbor Way',
    unlockLevel: 3,
    minReputation: 75,
    openCost: 45000,
    size: 3,
    start: { docks: 4, rackFaces: 6, chargers: 3, coldRoom: true },
    fixtures: { docks: 3, rackFaces: 5, chargers: 3, coldRoom: true },
    forklifts: 3,
    stock: { 'PEA-F': 600, 'WTR-24': 364, 'BX-M': 240, 'PLC-40': 160 },
    demand: { 'PEA-F': 3, 'WTR-24': 1.6, 'BX-M': 0.6, 'PLC-40': 0.6, 'GLV-N': 0.5, 'TPE-48': 0.5, 'HLM-Y': 0.4, 'ELC-T': 0.4, 'MCH-P': 0.3 },
    volume: 0.95,
    scenery: 'harbour',
    pitch: 'A harbour distribution centre with a 16-position cold room for frozen food: artics welcome, four docks, three chargers.',
    counters: { truck: 7300, shipment: 84500, pallet: 40000, lot: 5200 },
  },
  {
    id: 'regional',
    code: 'WH-04',
    name: 'Regional Distribution Center',
    short: 'Regional DC',
    address: '480 Interstate Blvd',
    unlockLevel: 4,
    minReputation: 82,
    openCost: 70000,
    size: 3,
    start: { docks: 5, rackFaces: 8, chargers: 3, coldRoom: true },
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
    pitch: 'The biggest distribution centre on the network: five docks, eight rack lines, a cold room and hazardous goods.',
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

/** The docks and rack lines a site's building has at a size before upgrades: what it opened with, plus what each growth built. */
export function sizedBase(siteId: string, size: WarehouseSize): { docks: number; rackFaces: number } {
  const def = siteDef(siteId);
  let docks = def.start.docks;
  let rackFaces = def.start.rackFaces;
  for (const k of SIZES) {
    if (k.size <= def.size || k.size > size) continue;
    docks += k.adds.docks;
    rackFaces += k.adds.rackFaces;
  }
  const cap = sizeDef(size);
  return { docks: Math.min(cap.maxDocks, docks), rackFaces: Math.min(cap.maxRackFaces, rackFaces) };
}

/** The most docks and rack lines a site can have now, upgrades included. */
function caps(s: SizedSite): { docks: number; rackFaces: number } {
  if (!s.building) return { docks: FIXTURE_LIMITS.docks, rackFaces: FIXTURE_LIMITS.rackFaces };
  const def = sizeDef(s.building.size);
  return { docks: Math.min(FIXTURE_LIMITS.docks, def.maxDocks), rackFaces: Math.min(FIXTURE_LIMITS.rackFaces, def.maxRackFaces) };
}

/**
 * Docks, rack lines, chargers, cold room and sorting area before upgrades: the building's size, or (from before sizes)
 * what the site opened with. A building put up since the sorting area was built in has one from the start.
 */
export function baseFixtures(s: SizedSite): SiteFixtures {
  const def = siteDef(s.siteId);
  if (!s.building) return def.fixtures;
  return { ...sizedBase(s.siteId, s.building.size), chargers: def.start.chargers, coldRoom: def.start.coldRoom, sortingArea: !!s.building.sorting };
}

/** Fixtures in place at a site once its size and upgrades are counted. */
export function effectiveFixtures(s: SizedSite): SiteFixtures {
  const base = baseFixtures(s);
  const cap = caps(s);
  const { upgrades } = s;
  return {
    docks: Math.min(cap.docks, base.docks + (upgrades.extraDock ?? 0)),
    rackFaces: Math.min(cap.rackFaces, base.rackFaces + (upgrades.expandedStorage ?? 0)),
    chargers: Math.min(FIXTURE_LIMITS.chargers, Math.max(base.chargers, (upgrades.fastCharger ?? 0) > 0 ? 3 : 2)),
    coldRoom: base.coldRoom || (upgrades.coldRoom ?? 0) > 0,
    sortingArea: !!base.sortingArea || (upgrades.sortingArea ?? 0) > 0,
  };
}

/**
 * How many levels of an upgrade a site can take at its size: fixtures it already has use up the room for docks and
 * racks, and a staged upgrade (the site office, say) only reaches the levels its building size allows.
 */
export function upgradeLimit(def: UpgradeDef, s: SizedSite): number {
  const base = baseFixtures(s);
  const cap = caps(s);
  switch (def.id) {
    case 'extraDock':
      return Math.max(0, Math.min(def.maxLevel, cap.docks - base.docks));
    case 'expandedStorage':
      return Math.max(0, Math.min(def.maxLevel, cap.rackFaces - base.rackFaces));
    case 'coldRoom':
      return base.coldRoom ? 0 : def.maxLevel;
    case 'sortingArea':
      return base.sortingArea ? 0 : def.maxLevel;
    default: {
      if (!def.requiresSize) return def.maxLevel;
      const size = siteSize(s);
      return Math.min(def.maxLevel, def.requiresSize.filter((k) => k <= size).length);
    }
  }
}

/**
 * The building has no room for (more of) this upgrade at its size, but growing would: room to buy more docks or
 * rack lines (or the ones the growth itself builds), or the next stage of a staged upgrade.
 */
export function needsBiggerSize(def: UpgradeDef, s: SizedSite): boolean {
  if (!s.building || s.building.size >= MAX_SIZE) return false;
  if ((s.upgrades[def.id] ?? 0) < upgradeLimit(def, s)) return false;
  const bigger: SizedSite = { ...s, building: { ...s.building, size: MAX_SIZE } };
  if (def.requiresSize) return upgradeLimit(def, bigger) > upgradeLimit(def, s);
  if (def.id !== 'extraDock' && def.id !== 'expandedStorage') return false;
  const now = effectiveFixtures(s);
  const grown = effectiveFixtures(bigger);
  return def.id === 'extraDock' ? grown.docks > now.docks : grown.rackFaces > now.rackFaces;
}

/** The size a staged upgrade's next level needs, when the site is smaller than that; null otherwise. */
export function sizeForNextLevel(def: UpgradeDef, s: SizedSite): SizeDef | null {
  const need = def.requiresSize?.[s.upgrades[def.id] ?? 0];
  return need !== undefined && need > siteSize(s) ? sizeDef(need) : null;
}

/** Whether a site can still buy another level of an upgrade. */
export function canBuyUpgrade(s: SizedSite, id: UpgradeId): boolean {
  return (s.upgrades[id] ?? 0) < upgradeLimit(UPGRADE_BY_ID[id], s);
}

/**
 * The card's effect line for the next level at a site. Docks, rack faces and
 * chargers are named from what the building already has: Riverside's first
 * extra dock is Dock 5, and a site with three chargers gets no "third charger".
 */
export function upgradeEffectText(def: UpgradeDef, nextLevel: number, s: SizedSite): string {
  const base = baseFixtures(s);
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
