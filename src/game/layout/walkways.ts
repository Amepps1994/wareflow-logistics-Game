/**
 * Walkways for staff on foot: a small pedestrian graph, separate from the
 * forklift lanes.
 *
 * Outside, a footpath runs from the staff car park (in front of the office,
 * layout/carPark.ts) north beside the truck road to the personnel door in the
 * warehouse's east wall, and a branch leads south past the car park's rows to
 * the gate booth and on to the pavement outside the gate, where people who
 * found the car park full leave their cars. Inside, people come in by
 * the break area (tables and lockers by the door) and use a walkway along the
 * back of the dock staging area. Spurs lead between the staging lanes to a
 * spot beside each dock door (where a dock checker stands), across the main
 * aisle to the forklift parking spots, and up the west wall to the chargers.
 * At the parcel hub a walk up the east wall leads to a second corridor behind
 * the inbound doors in the north wall, with a spur to the checker's spot at
 * each of them, and the sort benches end at the repack bench's stand.
 * Where a walkway crosses a forklift lane, walkers give way (staffSystem).
 *
 * The break area and the staff door sit at the building's east wall, so at the
 * hub (a longer building) they stand further east: everything placed by the
 * east wall is offset by `breakDx(L)` from the classic coordinates.
 */
import type { Vec2 } from '../../types/game';
import { AISLE_XS, BUILDING, HUB, INTERIOR, LANES, SORT_STAND_Z, rackFacesOf, type DockDef, type SiteLayout } from './siteLayout';
import { AISLES, ROAD } from './carPark';

/** Fixed points on the walkways (the classic building's; see the helpers below for a layout's own). */
export const WALK = {
  /** The footpath's junction by the car park's first row, where a walk in from a bay joins the path. */
  car: AISLES.car,
  /** The office block's door, on its south face by the car park: office staff go in here and work at their desks. */
  officeDoor: { x: 36.5, z: 22.7 },
  /** Personnel door in the east wall: outside and inside. */
  doorOut: { x: BUILDING.x1 + 0.9, z: -16.6 },
  doorIn: { x: BUILDING.x1 - 1.0, z: -16.6 },
  /** The break area just inside the door. */
  breakArea: { x0: -2.4, x1: BUILDING.x1 - BUILDING.wall, z0: -22.2, z1: -17.4 },
  /** Walkway behind the staging lanes (between the last staging row and the main aisle). */
  corridorZ: -22.6,
  /** Spot beside a dock door: this far east of the door centre, just inside the wall. */
  checkerDx: 2.6,
  checkerZ: BUILDING.z1 - 0.9,
  /** Gate booth: inside at the window, and by the entry barrier. */
  gateSlots: [
    { x: LANES.spine.x + 8, z: LANES.gateZ - 0.6 },
    { x: LANES.spine.x + 5.6, z: LANES.gateZ - 1.6 },
  ] as Vec2[],
  /** The sort benches: where a sorter stands, along the north edge of the sorting area, one stand per sort bay. */
  sortStandZ: SORT_STAND_Z,
  /** The hub's second corridor, behind the inbound doors in the north wall (z), and the walk up the east wall to it (x from the wall). */
  northCorridorDz: 6.4,
  eastWalkDx: 1.0,
};

/** How far east of the classic building's east wall a layout's stands: 0 for it, the hub's extra length for the hub. */
export function breakDx(L: Pick<SiteLayout, 'building'>): number {
  return L.building.x1 - BUILDING.x1;
}

/** The staff door in a layout's east wall, just outside and just inside. */
export function staffDoor(L: Pick<SiteLayout, 'building'>): { out: Vec2; in: Vec2 } {
  const dx = breakDx(L);
  return { out: { x: WALK.doorOut.x + dx, z: WALK.doorOut.z }, in: { x: WALK.doorIn.x + dx, z: WALK.doorIn.z } };
}

/** The break area by a layout's staff door. */
export function breakAreaOf(L: Pick<SiteLayout, 'building'>): { x0: number; x1: number; z0: number; z1: number } {
  const dx = breakDx(L);
  return { x0: WALK.breakArea.x0 + dx, x1: WALK.breakArea.x1 + dx, z0: WALK.breakArea.z0, z1: WALK.breakArea.z1 };
}

/** Where a sorter stands to work lane bay `b` of the sorting area (the north edge, facing the lanes). */
export function sortStand(L: Pick<SiteLayout, 'sortStands'>, b: number): Vec2 {
  const xs = L.sortStands;
  if (!xs.length) return { x: INTERIOR.sortBayXs[0]!, z: SORT_STAND_Z };
  return xs[((b % xs.length) + xs.length) % xs.length]!;
}

/**
 * Seats and standing spots in the break area (people idling there use them in turn): the first eight as built,
 * four more with the breakroom (at the counter and by the window), four more again with the welfare suite (the
 * sofa along the south side). Only the first BREAK_SEATS[level] are in use (config/welfare.ts). The classic
 * building's coordinates: `breakSlotAt` places them by a layout's east wall.
 */
export const BREAK_SLOTS: Vec2[] = [
  { x: -1.75, z: -18.5 },
  { x: -0.25, z: -18.5 },
  { x: -1.75, z: -20.4 },
  { x: -0.25, z: -20.4 },
  { x: -2.0, z: -21.6 },
  { x: -0.9, z: -21.7 },
  { x: -2.0, z: -17.8 },
  { x: -0.6, z: -17.8 },
  { x: 0.75, z: -20.7 },
  { x: 0.75, z: -18.9 },
  { x: 0.3, z: -21.7 },
  { x: -1.3, z: -21.0 },
  { x: 0.25, z: -17.75 },
  { x: -1.3, z: -17.75 },
  { x: 1.1, z: -19.8 },
  { x: -0.95, z: -19.0 },
];

/** Break slot `i` (wrapping) in a layout's break area. */
export function breakSlotAt(L: Pick<SiteLayout, 'building'>, i: number): Vec2 {
  const slot = BREAK_SLOTS[((i % BREAK_SLOTS.length) + BREAK_SLOTS.length) % BREAK_SLOTS.length]!;
  return { x: slot.x + breakDx(L), z: slot.z };
}

/** The table in the middle of the break area (render and footprint; the classic coordinates, see breakDx). */
export const BREAK_TABLE = { x: -1.0, z: -19.45, w: 2.2, d: 0.62 };

/**
 * The break slots that are seats, by their index in BREAK_SLOTS, with the way someone sits on them (heading) and
 * the seat's height above the warehouse floor: the benches either side of the table face it, the welfare
 * suite's sofa (slots 12 and 13, in use only with that level) faces the room. The other slots are standing spots.
 */
export const BREAK_SEATS: Readonly<Record<number, { heading: number; y: number }>> = {
  0: { heading: -Math.PI / 2, y: 0.46 },
  1: { heading: -Math.PI / 2, y: 0.46 },
  2: { heading: Math.PI / 2, y: 0.46 },
  3: { heading: Math.PI / 2, y: 0.46 },
  12: { heading: -Math.PI / 2, y: 0.42 },
  13: { heading: -Math.PI / 2, y: 0.42 },
};

export interface WalkGraph {
  nodes: Record<string, Vec2>;
  adj: Record<string, string[]>;
  indoor: Set<string>;
}

const cache = new Map<string, WalkGraph>();

/** Where a dock checker stands: beside the door, just inside the wall it is in. */
export function checkerSpot(d: Pick<DockDef, 'x' | 'side' | 'wallZ'>): Vec2 {
  return { x: d.x + WALK.checkerDx, z: d.side === 'north' ? d.wallZ + 0.9 : WALK.checkerZ };
}

/** Where an operator stands to climb onto a forklift parked in a park spot, or plugged in at a charger. */
export function parkSide(parkX: number): Vec2 {
  return { x: parkX + 1.25, z: INTERIOR.parkZ };
}

export function chargerSide(chargerZ: number): Vec2 {
  return { x: INTERIOR.chargerX + 0.3, z: chargerZ - 1.3 };
}

/** Lane between the westmost rack face and the charger lane, used to walk to the chargers. */
const CHARGER_WALK_X = -40.0;

/** The footpath down the east of the yard: beside the entrance lane at the classic building, east of the hub's longer building. */
export function footpathX(L: Pick<SiteLayout, 'building'>): number {
  return Math.max(31.6, L.building.x1 + 1.5);
}

/** The pedestrian graph for a site layout. */
export function walkGraph(L: SiteLayout): WalkGraph {
  const hit = cache.get(L.signature);
  if (hit) return hit;
  const nodes: Record<string, Vec2> = {};
  const adj: Record<string, string[]> = {};
  const indoor = new Set<string>();
  const add = (id: string, p: Vec2, inside: boolean) => {
    nodes[id] = { x: p.x, z: p.z };
    adj[id] ??= [];
    if (inside) indoor.add(id);
    return id;
  };
  const link = (a: string, b: string) => {
    if (!adj[a]!.includes(b)) adj[a]!.push(b);
    if (!adj[b]!.includes(a)) adj[b]!.push(a);
  };
  const door = staffDoor(L);

  // --- outside -----------------------------------------------------------------
  const pathX = footpathX(L);
  add('car', WALK.car, false);
  add('o1', { x: pathX, z: WALK.car.z }, false);
  // the north car park's aisle joins the footpath part way up
  add('o3', { x: pathX, z: AISLES.N.z }, false);
  add('o2', { x: pathX, z: door.out.z }, false);
  add('doorOut', door.out, false);
  link('car', 'o1');
  link('o1', 'o3');
  link('o3', 'o2');
  link('o2', 'doorOut');
  add('aisleN', AISLES.N, false);
  link('o3', 'aisleN');
  add('officeDoor', WALK.officeDoor, false);
  link('car', 'officeDoor');
  // south past the car park's second row to the gate, and on through the gate to the pavement outside
  const gy = LANES.gateZ - 4.4;
  add('aisleB', AISLES.B, false);
  add('g1', { x: WALK.car.x, z: gy }, false);
  add('g2', { x: WALK.gateSlots[0]!.x, z: gy }, false);
  add('g3', { x: WALK.gateSlots[1]!.x, z: gy }, false);
  add('gateDoor', { x: WALK.gateSlots[0]!.x, z: LANES.gateZ - 2.8 }, false);
  add('gate0', WALK.gateSlots[0]!, false);
  add('gate1', WALK.gateSlots[1]!, false);
  add('aisleC', AISLES.C, false);
  add('gateSide', { x: 31.0, z: LANES.gateZ - 3.0 }, false);
  add('gateIn', { x: 31.0, z: LANES.gateZ + 2.6 }, false);
  add('roadPark', ROAD.stand, false);
  link('car', 'aisleB');
  link('aisleB', 'g1');
  link('g1', 'g2');
  link('g1', 'g3');
  link('g2', 'gateDoor');
  link('gateDoor', 'gate0');
  link('g3', 'gate1');
  link('g2', 'aisleC');
  link('g2', 'gateSide');
  link('gateSide', 'gateIn');
  link('gateIn', 'roadPark');

  // --- inside ------------------------------------------------------------------
  add('doorIn', door.in, true);
  link('doorOut', 'doorIn');
  const spineX = door.in.x;
  add('brk', { x: spineX, z: -19.6 }, true);
  link('doorIn', 'brk');
  BREAK_SLOTS.forEach((_, i) => {
    add(`seat${i}`, breakSlotAt(L, i), true);
    link('brk', `seat${i}`);
  });
  // corridor: a chain of nodes ordered by x along the back of the staging area
  const cz = WALK.corridorZ;
  const xs = new Set<number>([spineX]);
  const southDocks = L.docks.filter((d) => d.side === 'south');
  const dockXs = southDocks.map((d) => d.x);
  for (const dx of dockXs) xs.add(dx + 4);
  if (dockXs.length) xs.add(dockXs[0]! - 4);
  const parkXs = L.hub ? HUB.parkXs : INTERIOR.parkXs;
  for (const px of parkXs) if (px + 1.25 < spineX - 0.3) xs.add(px + 1.25);
  if (L.chargers.length) xs.add(CHARGER_WALK_X);
  const sorted = [...xs].sort((a, b) => b - a); // east to west
  const cid = (x: number) => `c:${x.toFixed(2)}`;
  sorted.forEach((x, i) => {
    add(cid(x), { x, z: cz }, true);
    if (i > 0) link(cid(sorted[i - 1]!), cid(x));
  });
  link('brk', cid(spineX));
  // dock checker spots: up the gap east of each door's staging lane, then along the wall
  for (const d of southDocks) {
    const gapX = d.x + 4;
    const top = add(`dk:${d.id}:top`, { x: gapX, z: WALK.checkerZ }, true);
    link(cid(gapX), top);
    const spot = add(`dk:${d.id}`, checkerSpot(d), true);
    link(top, spot);
  }
  // forklift parking spots, across the main aisle
  for (const px of parkXs) {
    const side = parkSide(px);
    const id = add(`pk:${px.toFixed(2)}`, side, true);
    const from = side.x < spineX - 0.3 ? cid(side.x) : cid(spineX);
    link(from, id);
  }
  const nearestPk = (p: Vec2) => {
    let best = '';
    let bd = Infinity;
    for (const [id, n] of Object.entries(nodes)) {
      if (!id.startsWith('pk:')) continue;
      const d = Math.hypot(n.x - p.x, n.z - p.z);
      if (d < bd) {
        bd = d;
        best = id;
      }
    }
    return best;
  };
  // the sort benches, south of the parking row: a chain of stands reached from the nearest parking spur at each end
  // (at the hub, lane by lane: each lane's stands, and the repack bench's stand on from the last)
  if (L.sortingArea && L.sortStands.length) {
    const stands = L.sortStands;
    stands.forEach((p, b) => {
      add(`srt${b}`, p, true);
      if (b > 0) link(`srt${b - 1}`, `srt${b}`);
    });
    const west = nearestPk(stands[0]!);
    const east = nearestPk(stands[stands.length - 1]!);
    if (west) link(west, 'srt0');
    if (east) link(east, `srt${stands.length - 1}`);
    if (L.repack) {
      add('rpk', L.repack.stand, true);
      link(`srt${stands.length - 1}`, 'rpk');
      const near = nearestPk(L.repack.stand);
      if (near) link(near, 'rpk');
    }
  }
  // the hub's holding rows: across the cross aisle at each aisle's mouth, then down the aisle, a spot at every position
  if (L.hub && L.rackFaces > 0) {
    const aisles = [...new Set(rackFacesOf(true, L.rackFaces).map((f) => f.aisle))].sort((p, q) => p - q);
    // the mouths in a chain along the north edge of the cross aisle, joined to the parking spur nearest the bank at
    // the east end: the sorters' way from the bank to the rows
    let east = '';
    for (const a of aisles) {
      const id = add(`am:A${a + 1}`, { x: AISLE_XS[a]!, z: HUB.rowBays[0]! + 1.5 }, true);
      if (east) link(east, id);
      east = id;
    }
    if (east) {
      const near = nearestPk(nodes[east]!);
      if (near) link(near, east);
    }
    for (const a of aisles) {
      const ax = AISLE_XS[a]!;
      // the corridor's nearest node west of the spine
      let from = cid(spineX);
      let bd = Infinity;
      for (const x of sorted) {
        const d = Math.abs(x - ax);
        if (d < bd) {
          bd = d;
          from = cid(x);
        }
      }
      let prev = `am:A${a + 1}`;
      link(from, prev);
      HUB.rowBays.forEach((bz, b) => {
        const n = add(`w:A${a + 1}:b${b}`, { x: ax, z: bz }, true);
        link(prev, n);
        prev = n;
      });
    }
  }
  // chargers along the west wall
  if (L.chargers.length) {
    let prev = cid(CHARGER_WALK_X);
    for (const c of L.chargers) {
      const side = chargerSide(c.z);
      const lane = add(`cw:${c.id}`, { x: CHARGER_WALK_X, z: side.z }, true);
      link(prev, lane);
      prev = lane;
      const at = add(`ch:${c.id}`, side, true);
      link(lane, at);
    }
  }
  // the hub's inbound doors: up the east wall from the break area to a corridor behind the north wall, then west
  // along it with a spur to the checker's spot at each door
  const northDocks = L.docks.filter((d) => d.side === 'north');
  if (northDocks.length) {
    const ex = L.building.x1 - WALK.eastWalkDx;
    const nz = L.building.z0 + WALK.northCorridorDz;
    const up = add('ne', { x: ex, z: nz }, true);
    link(cid(spineX), up);
    const nid = (x: number) => `n:${x.toFixed(2)}`;
    const nxs = [...new Set([ex, ...northDocks.map((d) => d.x + 4)])].sort((a, b) => b - a);
    let prev = up;
    for (const x of nxs) {
      if (Math.abs(x - ex) < 1e-6) continue;
      const n = add(nid(x), { x, z: nz }, true);
      link(prev, n);
      prev = n;
    }
    for (const d of northDocks) {
      const spot = add(`dk:${d.id}`, checkerSpot(d), true);
      link(nid(d.x + 4), spot);
    }
  }
  const g = { nodes, adj, indoor };
  cache.set(L.signature, g);
  return g;
}

/** Nearest node to a point, on the same side of the warehouse wall. */
export function nearestWalkNode(g: WalkGraph, p: Vec2, inside: boolean): string {
  let best = '';
  let bd = Infinity;
  for (const [id, n] of Object.entries(g.nodes)) {
    if (g.indoor.has(id) !== inside) continue;
    const d = (n.x - p.x) ** 2 + (n.z - p.z) ** 2;
    if (d < bd) {
      bd = d;
      best = id;
    }
  }
  return best;
}

/** Shortest node path (Dijkstra; the graph is tiny). */
function shortest(g: WalkGraph, from: string, to: string): string[] | null {
  if (from === to) return [from];
  const dist: Record<string, number> = { [from]: 0 };
  const prev: Record<string, string> = {};
  const open = new Set([from]);
  const done = new Set<string>();
  while (open.size) {
    let cur = '';
    let cd = Infinity;
    for (const id of open) {
      if (dist[id]! < cd) {
        cd = dist[id]!;
        cur = id;
      }
    }
    open.delete(cur);
    if (cur === to) break;
    done.add(cur);
    const a = g.nodes[cur]!;
    for (const nb of g.adj[cur] ?? []) {
      if (done.has(nb)) continue;
      const b = g.nodes[nb]!;
      const nd = cd + Math.hypot(a.x - b.x, a.z - b.z);
      if (nd < (dist[nb] ?? Infinity)) {
        dist[nb] = nd;
        prev[nb] = cur;
        open.add(nb);
      }
    }
  }
  if (dist[to] === undefined) return null;
  const ids = [to];
  while (ids[0] !== from) ids.unshift(prev[ids[0]!]!);
  return ids;
}

/**
 * Waypoints from a point (indoors or out) to a walkway node, and optionally
 * on to an exact spot near that node. The first waypoint is the nearest
 * walkway node unless the walker is already standing on it.
 */
export function walkRoute(g: WalkGraph, from: Vec2, inside: boolean, toNode: string, finalSpot?: Vec2): Vec2[] {
  const start = nearestWalkNode(g, from, inside);
  const ids = shortest(g, start, toNode) ?? [start];
  const out: Vec2[] = ids.map((id) => ({ ...g.nodes[id]! }));
  if (out.length > 1 && Math.hypot(out[0]!.x - from.x, out[0]!.z - from.z) < 0.4) out.shift();
  // skip a first node that lies behind us on the way to the second one
  if (out.length > 1) {
    const a = out[0]!;
    const b = out[1]!;
    const ab = Math.hypot(b.x - a.x, b.z - a.z);
    const fb = Math.hypot(b.x - from.x, b.z - from.z);
    const fa = Math.hypot(a.x - from.x, a.z - from.z);
    if (fb < ab && fa < 3) out.shift();
  }
  if (finalSpot) out.push({ ...finalSpot });
  return out;
}

/** The walkway node nearest to an indoor spot (for spots that are not nodes themselves). */
export function nodeNear(g: WalkGraph, p: Vec2): string {
  return nearestWalkNode(g, p, true);
}

