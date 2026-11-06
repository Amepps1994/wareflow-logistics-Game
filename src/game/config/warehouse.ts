/**
 * Warehouse sizes. A new career starts in a small unit at Southfield whose
 * doors only take vans. Growing the building (Upgrades tab → Warehouse size,
 * once the company has the network level and the reputation for it) adds a
 * dock and rack lines and lets bigger trucks in: lorries at Warehouse size,
 * artics at Distribution centre size. The bigger contract offers need the
 * bigger building too. Sites opened later start bigger (config/sites).
 *
 * A site saved before sizes existed has no `building` record: it keeps the
 * fixtures it was built with, takes every kind of truck and counts as a
 * distribution centre.
 */
import type { BuildingState, TruckKind, UpgradeId } from '../../types/game';
import { TRUCK_SPECS } from './vehicles';
import { levelBlocker, reputationBlocker } from '../ui-model/blockers';

export type WarehouseSize = 1 | 2 | 3;

export interface SizeDef {
  size: WarehouseSize;
  name: string;
  /** The trucks its doors and yard take. */
  trucks: TruckKind[];
  /** The most docks and rack lines the building can hold at this size, upgrades included. */
  maxDocks: number;
  maxRackFaces: number;
  /** The largest contract size class offered here (the network level caps it as well). */
  maxTier: number;
  /** Running the building (lights, heat, rent), dollars per game hour. */
  facilityPerHour: number;
  /** Growing into this size: what it builds on top of the last size. */
  adds: { docks: number; rackFaces: number };
  /**
   * The parcel hub at this size (layout/siteLayout.ts HUB): the most outbound doors (south wall) and inbound conveyor
   * doors (north wall) the building holds, upgrades included, and what growing into it builds of each.
   */
  hub: { maxDocks: number; maxInDocks: number; adds: { docks: number; inDocks: number } };
  requiresLevel: number;
  requiresReputation: number;
  cost: number;
  /** One line on what the size means for the player. */
  blurb: string;
}

export const SIZES: SizeDef[] = [
  {
    size: 1,
    name: 'Small unit',
    trucks: ['van'],
    maxDocks: 2,
    maxRackFaces: 4,
    maxTier: 1,
    facilityPerHour: 16,
    adds: { docks: 0, rackFaces: 0 },
    hub: { maxDocks: 2, maxInDocks: 1, adds: { docks: 0, inDocks: 0 } },
    requiresLevel: 1,
    requiresReputation: 0,
    cost: 0,
    blurb: 'Two van doors and a few rack lines: small clients, small loads.',
  },
  {
    size: 2,
    name: 'Warehouse',
    trucks: ['van', 'box'],
    maxDocks: 4,
    maxRackFaces: 6,
    maxTier: 2,
    facilityPerHour: 27,
    adds: { docks: 1, rackFaces: 2 },
    hub: { maxDocks: 4, maxInDocks: 2, adds: { docks: 1, inDocks: 1 } },
    requiresLevel: 2,
    requiresReputation: 65,
    cost: 24000,
    blurb: 'Lorry-height doors, a third dock and two more rack lines. Medium contracts come to a warehouse.',
  },
  {
    size: 3,
    name: 'Distribution centre',
    trucks: ['van', 'box', 'semi'],
    maxDocks: 5,
    maxRackFaces: 8,
    maxTier: 4,
    facilityPerHour: 38,
    adds: { docks: 1, rackFaces: 1 },
    hub: { maxDocks: 5, maxInDocks: 4, adds: { docks: 1, inDocks: 1 } },
    requiresLevel: 3,
    requiresReputation: 75,
    cost: 48000,
    blurb: 'A yard and doors built for artics, another dock and rack line. Large and major contracts come to a distribution centre.',
  },
];

export const MAX_SIZE: WarehouseSize = 3;

export function sizeDef(size: number): SizeDef {
  return SIZES[Math.max(0, Math.min(SIZES.length - 1, Math.round(size) - 1))]!;
}

export function isWarehouseSize(v: unknown): v is WarehouseSize {
  return v === 1 || v === 2 || v === 3;
}

/** What a site's size is read from: its state (a save from before sizes has no `building`). */
export interface SizedSite {
  siteId: string;
  upgrades: Partial<Record<UpgradeId, number>>;
  building?: BuildingState | null;
}

/** The site's size; a site from before sizes counts as a distribution centre. */
export function siteSize(s: SizedSite): WarehouseSize {
  return s.building ? s.building.size : MAX_SIZE;
}

/** Is the site a parcel hub (inbound conveyor doors in the north wall, the vans loading at the south wall)? A site from before the hub is not. */
export function isHub(s: SizedSite): boolean {
  return !!s.building?.hub;
}

/** The trucks a site takes. */
export function siteTrucks(s: SizedSite): TruckKind[] {
  return s.building ? sizeDef(s.building.size).trucks : ['van', 'box', 'semi'];
}

/** The largest contract size class a site is offered at this network level. */
export function siteTier(s: SizedSite, level: number): number {
  return Math.max(1, Math.min(level, s.building ? sizeDef(s.building.size).maxTier : 4));
}

/** The next size up, or null at the largest (and for a site from before sizes). */
export function nextSize(s: SizedSite): SizeDef | null {
  if (!s.building || s.building.size >= MAX_SIZE) return null;
  return sizeDef(s.building.size + 1);
}

/** Why the site's building cannot grow to its next size now (cash aside), in the words used everywhere else; null when it can. */
export function growBlocker(s: SizedSite, level: number, reputation: number): string | null {
  if (!s.building) return 'This site was built before warehouse sizes: it already takes every truck.';
  const next = nextSize(s);
  if (!next) return 'Already a distribution centre, the largest size.';
  return levelBlocker(level, next.requiresLevel) ?? reputationBlocker(reputation, next.requiresReputation);
}

/** Dollars per game hour to run the building. */
export function facilityPerHour(s: SizedSite, legacy: number): number {
  return s.building ? sizeDef(s.building.size).facilityPerHour : legacy;
}

/** The largest load (pallets) any truck the site takes can carry. */
export function maxLoad(kinds: TruckKind[]): number {
  return Math.max(...kinds.map((k) => TRUCK_SPECS[k].capacity[1]));
}

/**
 * A client's truck kinds and load sizes, cut down to what the site takes: kinds it cannot take are dropped (the
 * largest it does take stands in when none is left) and loads no bigger than its largest truck carries.
 */
export function fitToSite(kinds: TruckKind[], pallets: [number, number], allowed: TruckKind[]): { truckKinds: TruckKind[]; pallets: [number, number] } {
  let fit = kinds.filter((k) => allowed.includes(k));
  if (!fit.length) {
    const biggest = [...allowed].sort((a, b) => TRUCK_SPECS[b].capacity[1] - TRUCK_SPECS[a].capacity[1])[0] ?? 'van';
    fit = [biggest];
  }
  const most = maxLoad(fit);
  const hi = Math.min(pallets[1], most);
  const lo = Math.min(pallets[0], hi);
  return { truckKinds: fit, pallets: [lo, hi] };
}

/** The trucks a site takes, in words: "vans and lorries". */
export function sizeNames(kinds: TruckKind[]): string {
  const names = kinds.map((k) => TRUCK_KIND_NAME[k].many);
  return names.length > 1 ? `${names.slice(0, -1).join(', ')} and ${names[names.length - 1]}` : (names[0] ?? '');
}

/** What the game calls each kind of truck (one, many). */
export const TRUCK_KIND_NAME: Record<TruckKind, { one: string; many: string }> = {
  van: { one: 'Van', many: 'vans' },
  box: { one: 'Lorry', many: 'lorries' },
  semi: { one: 'Artic', many: 'artics' },
};

/** The state of a fresh building under the size rules. */
export function newBuilding(size: WarehouseSize): BuildingState {
  return { size, expansions: 0 };
}

/** A new career's or a newly opened site's building: a parcel hub with its sort hall and conveyors built in. */
export function newHubBuilding(size: WarehouseSize): BuildingState {
  return { size, expansions: 0, sorting: true, hub: true };
}
