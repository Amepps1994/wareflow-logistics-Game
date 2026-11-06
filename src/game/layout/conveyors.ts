/**
 * The inbound conveyors: roller lines that carry deliveries from the dock doors
 * to the sorting area, the way a parcel hub runs (no forklift at the door).
 *
 * Each conveyor dock has a feeder: a boom reaches into the trailer, the line
 * runs flat for a metre inside the door (a scan arch over it), then climbs up
 * the dock lane to an overhead run above the walkway behind the staging
 * lanes. The overhead runs of every conveyor dock join one line that flows
 * towards the sorting area's spur, crosses the cross aisle high above the
 * forklifts, and turns east over the sort lane, where a chute drops each
 * cage or pallet into the sort lane it was given. Sorters scan it there and a
 * forklift puts it away (staffSystem, inventorySystem).
 *
 * At the parcel hub the conveyor doors are in the north wall, over the sort
 * hall: their feeders climb to an overhead run behind that wall, and the line
 * comes south from it over the sort lanes (two of them, side by side), no
 * cross aisle to cross. The classic building's doors are all in the south wall.
 *
 * The line is a small tree of segments: a feeder per dock, a trunk piece from
 * each dock's junction to the next one towards the sorting area (west of the
 * spur and east of it), and the root over the sort lane. A consignment moves
 * along a segment and on to the next at its end, keeping its distance from the
 * one ahead; where two segments join it waits its turn (conveyorSystem).
 * Positions are world metres (x east, z south, y up).
 */
import type { DockSide } from '../../types/game';
import { BUILDING, DOCK_WALL_Z, FLOOR_Y, HUB, INTERIOR, type SiteLayout } from './siteLayout';

export interface Vec3 {
  x: number;
  y: number;
  z: number;
}

/** Conveyor geometry and tuning. Units: metres, sim seconds. */
export const CONVEYOR = {
  /** Height of the rollers at the door (a cage's base comes off the trailer floor onto them), overhead, and over the sort lane. */
  doorY: FLOOR_Y + 0.62,
  highY: FLOOR_Y + 4.5,
  sortY: FLOOR_Y + 3.6,
  /** The feeder starts just inside the door and runs flat to here, then climbs to the overhead run (the south wall's doors; the north wall's mirror them). */
  startZ: DOCK_WALL_Z - 0.45,
  flatZ: DOCK_WALL_Z - 2.0,
  climbZ: -21.4,
  /** The overhead run, east–west above the walkway behind the staging lanes. */
  highZ: -22.5,
  /** Where every line goes into the sorting area: over its spur, then east above its lane (the classic building's; a layout's own come from its sort hall). */
  rootX: INTERIOR.sortSpurX,
  sortZ: INTERIOR.sortLaneZ,
  endX: INTERIOR.sortBayXs[INTERIOR.sortBayXs.length - 1]! + 0.9,
  /** Width of the roller bed. */
  width: 0.78,
  /** How far the boom reaches into a docked trailer. */
  boom: 2.6,
  /** Belt speed (m per sim second) and the room each cage or pallet takes on it. */
  speed: 2.2,
  gap: 1.9,
  /** Sim seconds the dock crew takes to lift one cage or pallet onto the boom: a rookie dock checker (the driver alone takes `noCrew` times as long). */
  unloadSeconds: 3,
  noCrew: 2.2,
  /** Fitting a conveyor to another dock (the sorting area comes with its first). */
  fitCost: 6000,
};

/** A door's feeder geometry in z, by the wall it is in: where it starts inside the door, runs flat to, climbs to and joins the overhead run. */
export function feederZs(side: DockSide): { startZ: number; flatZ: number; climbZ: number; highZ: number } {
  if (side === 'north') {
    const z0 = HUB.building.z0;
    return { startZ: z0 + 0.45, flatZ: z0 + 2.0, climbZ: z0 + 7.4, highZ: z0 + 8.5 };
  }
  return { startZ: CONVEYOR.startZ, flatZ: CONVEYOR.flatZ, climbZ: CONVEYOR.climbZ, highZ: CONVEYOR.highZ };
}

export interface ConveyorSegment {
  id: string;
  /** Polyline the consignments follow, and the arc length at each point. */
  pts: Vec3[];
  cum: number[];
  length: number;
  /** The segment a consignment moves on to at the end; null for the root, which it leaves by a chute. */
  next: string | null;
  /** The dock whose feeder this is, if it is one. */
  dock: string | null;
}

export interface ConveyorNet {
  key: string;
  segments: Record<string, ConveyorSegment>;
  /** The feeder of each conveyor dock. */
  feeder: Record<string, string>;
  /** Segments downstream first: the root, then the pieces nearest it, then what feeds them. */
  order: string[];
  /** Segments feeding into each segment. */
  inputs: Record<string, string[]>;
  /** Arc length along the root where each sort lane's chute leaves the line. */
  chutes: Record<string, number>;
  /** Arc length along the root by which a consignment must know its sort lane (it waits here for one). */
  decideAt: number;
  /**
   * The hub's loop sorter: the return leg (segment LOOP) from the end of the run over the chutes back round to the
   * start of that run, where it comes onto the root again at `entersAt` (arc length along the root). Null elsewhere.
   */
  loop: { entersAt: number } | null;
  /** The conveyor docks, west to east. */
  docks: string[];
}

export const ROOT = 'R';
/** The hub loop sorter's return leg (sorterLoopPoints). */
export const LOOP = 'LOOP';

/**
 * The hub's loop sorter's return leg: from the east end of the run over the chutes, round a half circle at that end
 * (a little higher), back west along the bank's north side, and round a half circle at the west end down onto the run
 * where it starts (the root's fourth point). `root` is the root's points.
 */
export function sorterLoopPoints(root: Vec3[], laneZ: number): Vec3[] {
  const start = root[3]!;
  const end = root[root.length - 1]!;
  const r = 1.3;
  const zc = laneZ - r;
  const y0 = end.y;
  const ry = y0 + 0.2;
  const n = 12;
  const pts: Vec3[] = [{ x: end.x, y: y0, z: laneZ }];
  for (let k = 1; k <= n; k++) {
    const f = (k / n) * Math.PI;
    pts.push({ x: end.x + r * Math.sin(f), y: y0 + (ry - y0) * (k / n), z: zc + r * Math.cos(f) });
  }
  for (let k = 0; k <= n; k++) {
    const f = (k / n) * Math.PI;
    pts.push({ x: start.x - r * Math.sin(f), y: ry + (y0 - ry) * (k / n), z: zc - r * Math.cos(f) });
  }
  pts[pts.length - 1] = { x: start.x, y: start.y, z: start.z };
  return pts;
}

function polyline(id: string, pts: Vec3[], next: string | null, dock: string | null = null): ConveyorSegment {
  const cum = [0];
  for (let i = 1; i < pts.length; i++) {
    const a = pts[i - 1]!;
    const b = pts[i]!;
    cum.push(cum[i - 1]! + Math.hypot(b.x - a.x, b.y - a.y, b.z - a.z));
  }
  return { id, pts, cum, length: cum[cum.length - 1]!, next, dock };
}

/** The point `s` metres along a segment, and the direction it runs there (yaw about y, pitch up). */
export function pointAt(seg: ConveyorSegment, s: number): Vec3 & { yaw: number; pitch: number } {
  const d = Math.max(0, Math.min(seg.length, s));
  let k = 1;
  while (k < seg.cum.length - 1 && seg.cum[k]! < d) k++;
  const a = seg.pts[k - 1]!;
  const b = seg.pts[k]!;
  const len = seg.cum[k]! - seg.cum[k - 1]!;
  const t = len > 1e-9 ? (d - seg.cum[k - 1]!) / len : 0;
  const dx = b.x - a.x;
  const dy = b.y - a.y;
  const dz = b.z - a.z;
  return {
    x: a.x + dx * t,
    y: a.y + dy * t,
    z: a.z + dz * t,
    yaw: Math.atan2(dz, dx),
    pitch: Math.atan2(dy, Math.hypot(dx, dz)),
  };
}

/** The feeder of a dock at `x` in wall `side`: along the boom's end inside the door, flat to the scan arch, up to the overhead run. */
function feederPoints(x: number, side: DockSide): Vec3[] {
  const c = CONVEYOR;
  const z = feederZs(side);
  return [
    { x, y: c.doorY, z: z.startZ },
    { x, y: c.doorY, z: z.flatZ },
    { x, y: c.highY, z: z.climbZ },
    { x, y: c.highY, z: z.highZ },
  ];
}

/** Where a layout's line goes into its sorting area: over the first lane's spur, then east above the lanes to past the last bay. */
function sortRun(L: SiteLayout): { rootX: number; sortZ: number; endX: number } {
  const sort = L.sort;
  if (!sort) return { rootX: CONVEYOR.rootX, sortZ: CONVEYOR.sortZ, endX: CONVEYOR.endX };
  const first = sort.lanes[0]!;
  const last = sort.lanes[sort.lanes.length - 1]!;
  return { rootX: first.spurX, sortZ: sort.laneZ, endX: last.bayXs[last.bayXs.length - 1]! + 0.9 };
}

/**
 * The root: from the overhead run over the spur, across the cross aisle (the classic building) or down from the run
 * behind the north wall (the hub), then down a little and east above the sort lane.
 */
function rootPoints(L: SiteLayout, highZ: number): Vec3[] {
  const c = CONVEYOR;
  const run = sortRun(L);
  const towards = highZ < run.sortZ ? 1 : -1;
  return [
    { x: run.rootX, y: c.highY, z: highZ },
    { x: run.rootX, y: c.highY, z: run.sortZ - towards * 1.2 },
    { x: run.rootX + 0.6, y: c.sortY + 0.35, z: run.sortZ },
    { x: run.rootX + 1.0, y: c.sortY, z: run.sortZ },
    { x: run.endX, y: c.sortY, z: run.sortZ },
  ];
}

const cache = new Map<string, ConveyorNet>();

/**
 * The conveyor line for a site whose docks `docks` (ids) have a conveyor fitted, or null with none (or without a
 * sorting area to run to). Cached per layout and dock list. The docks of one wall feed one overhead run; a layout's
 * conveyor doors are all in one wall (the hub's north wall, the classic south wall).
 */
export function conveyorNet(L: SiteLayout, docks: string[]): ConveyorNet | null {
  if (!L.sortingArea || !docks.length) return null;
  const defs = L.docks.filter((d) => docks.includes(d.id)).sort((a, b) => a.x - b.x);
  if (!defs.length) return null;
  const key = `${L.signature}|${defs.map((d) => d.id).join(',')}`;
  const hit = cache.get(key);
  if (hit) return hit;
  const c = CONVEYOR;
  const side = defs[0]!.side;
  const highZ = feederZs(side).highZ;
  const run = sortRun(L);
  const segments: Record<string, ConveyorSegment> = {};
  const feeder: Record<string, string> = {};
  const inputs: Record<string, string[]> = {};
  const add = (seg: ConveyorSegment) => {
    segments[seg.id] = seg;
    inputs[seg.id] ??= [];
    if (seg.next) (inputs[seg.next] ??= []).push(seg.id);
  };
  add(polyline(ROOT, rootPoints(L, highZ), null));
  // the docks either side of the spur, each side flowing towards it; a dock right by the spur feeds the root itself
  const near = (x: number) => Math.abs(x - run.rootX) < 0.75;
  const west = defs.filter((d) => !near(d.x) && d.x < run.rootX);
  const east = defs.filter((d) => !near(d.x) && d.x > run.rootX).reverse();
  for (const group of [west, east]) {
    group.forEach((d, i) => {
      const nextDock = group[i + 1];
      const trunk = `T:${d.id}`;
      const toX = nextDock ? nextDock.x : run.rootX;
      add(polyline(trunk, [{ x: d.x, y: c.highY, z: highZ }, { x: toX, y: c.highY, z: highZ }], nextDock ? `T:${nextDock.id}` : ROOT));
      const f = `F:${d.id}`;
      add(polyline(f, feederPoints(d.x, d.side), trunk, d.id));
      feeder[d.id] = f;
    });
  }
  for (const d of defs.filter((k) => near(k.x))) {
    const f = `F:${d.id}`;
    const pts = feederPoints(d.x, d.side);
    pts.push({ x: run.rootX, y: c.highY, z: highZ });
    add(polyline(f, pts, ROOT, d.id));
    feeder[d.id] = f;
  }
  // downstream first: walk up from the root
  const order: string[] = [];
  const queue = [ROOT];
  while (queue.length) {
    const id = queue.shift()!;
    order.push(id);
    for (const up of inputs[id] ?? []) queue.push(up);
  }
  // the chutes: where the root passes over each sort lane's bay
  const root = segments[ROOT]!;
  /** Arc length along the root's east-running part (from its third point) where it passes over `x`. */
  const along = (x: number) => {
    for (let k = 3; k < root.pts.length; k++) {
      const a = root.pts[k - 1]!;
      const b = root.pts[k]!;
      if (x > b.x && k < root.pts.length - 1) continue;
      const t = Math.max(0, Math.min(1, (x - a.x) / Math.max(1e-6, b.x - a.x)));
      return root.cum[k - 1]! + t * (root.cum[k]! - root.cum[k - 1]!);
    }
    return root.length;
  };
  const chutes: Record<string, number> = {};
  for (const id of L.sortSlotIds) chutes[id] = along(L.slots[id]!.x);
  const decideAt = root.cum[2]! - 0.05;
  // the hub's loop sorter: what finds no free chute goes round again (conveyorSystem)
  let loop: ConveyorNet['loop'] = null;
  if (L.hub && L.sort && root.pts.length >= 5) {
    segments[LOOP] = polyline(LOOP, sorterLoopPoints(root.pts, L.sort.laneZ), null);
    order.push(LOOP);
    loop = { entersAt: root.cum[3]! };
  }
  const net: ConveyorNet = { key, segments, feeder, order, inputs, chutes, decideAt, loop, docks: defs.map((d) => d.id) };
  if (cache.size > 32) cache.clear();
  cache.set(key, net);
  return net;
}

/** The docks of a site that have a conveyor fitted (working), by id. */
export function conveyorDocks(docks: Record<string, { id: string; conveyor?: string }>): string[] {
  return Object.values(docks)
    .filter((d) => d.conveyor === 'fitted')
    .map((d) => d.id)
    .sort();
}

/** The world point where a chute drops into a sort lane: over the lane's far half, a little above a cage's top. */
export function chuteFoot(L: SiteLayout, slotId: string): Vec3 {
  const def = L.slots[slotId]!;
  const laneZ = L.sort?.laneZ ?? CONVEYOR.sortZ;
  const toward = Math.sign(def.z - laneZ) || 1;
  return { x: def.x, y: FLOOR_Y + 1.95, z: def.z + toward * 0.15 };
}

/** The building's roof underside, for the hangers of the overhead runs. */
export const ROOF_Y = BUILDING.height - 0.3;
