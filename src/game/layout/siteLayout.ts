/**
 * The WareFlow site plan, shared by every site in the network.
 *
 * World axes: +x east, +z south (towards the default camera), +y up. One unit
 * is one metre. The warehouse floor sits at dock height (FLOOR_Y) so trailers
 * and the floor line up at the dock doors.
 *
 * Two buildings stand on the plan: the classic one (every dock door in the
 * south wall, the racks north of the cross aisle, the sorting area in the
 * east hall) and, for every career and site started since, the parcel hub
 * (HUB): a longer, deeper shed whose inbound conveyor doors are in the north
 * wall and whose outbound doors face the yard, with the sort hall, the repack
 * bench and the holding strip between them. Both hang their lanes off one
 * east–west cross aisle, so the forklifts drive both the same way; the
 * inbound side of the hub has no forklift lanes at all (its deliveries ride
 * the conveyors). A site keeps the building it was started with.
 *
 * Geometry that depends on a site's fixtures (docks, rack faces, chargers,
 * cold room: what the site opened with plus its upgrades) is produced by
 * `getLayout(state)`, cached per fixture signature.
 */
import type { DockSide, SlotKind, SlotZone, Vec2 } from '../../types/game';
import { effectiveFixtures, type SiteFixtures } from '../config/sites';
import { isHub, sizeDef, type SizedSite } from '../config/warehouse';

export const FLOOR_Y = 1.2;

/** The classic building, and the parcel hub's (x0..x1, z0..z1; the south wall at z1 faces the yard). */
export interface BuildingBox {
  x0: number;
  x1: number;
  z0: number;
  z1: number;
  height: number;
  wall: number;
}

export const BUILDING: BuildingBox = { x0: -46, x1: 2, z0: -46, z1: -14, height: 7.5, wall: 0.4 };
export const DOCK_WALL_Z = BUILDING.z1;
/** The dock doors in the south wall, Dock 1 at the west; a parcel hub's outbound doors stand in the same bays. */
export const DOCK_XS = [-38, -30, -22, -14, -6];
/** The parcel hub's inbound conveyor doors, in the north wall above the sort hall: Inbound door 1 at the west. */
export const NORTH_DOCK_XS = [-14, -6, 2, 10];
export const BASE_DOCKS = 3;
export const DOOR_WIDTH = 3.6;
export const DOOR_HEIGHT = 3.9;

/** The site's fence (x0..x1, z0..z1); the gate is in the south fence. */
export interface SiteBox {
  x0: number;
  x1: number;
  z0: number;
  z1: number;
}

export const SITE: SiteBox = { x0: -62, x1: 46, z0: -54, z1: 48 };
export const GATE_OPENING = { x0: 20.5, x1: 31.5 };

/** Truck lane geometry (centre lines and right-hand lanes). */
export const LANES = {
  laneOffset: 2.25,
  road: { z: 58, west: 55.25, east: 60.75, x0: -160, x1: 160, half: 6.5 },
  spine: { x: 26, north: 28.25, south: 23.75 },
  dock: { z: 8, west: 5.75, east: 10.25, x0: -56, x1: 26, half: 4.5 },
  aisle: { z: 36, west: 33.75, east: 38.25, x0: -56, x1: 26, half: 4.5 },
  connector: { x: -56, north: -53.75, south: -58.25 },
  gateZ: 44,
};

export const STALL_XS = [-42, -35, -28, -21, -14, -7];
export const STALL_Z = { north: 16, south: 31.6 };

export const APRON = { z0: DOCK_WALL_Z, z1: 3.2 };

/** Interior forklift geometry. */
export const INTERIOR = {
  crossZ: -24.2,
  doorNodeZ: -15.5,
  truckPalletZ: -12.95,
  stageRows: [-16.45, -18.0, -19.55, -21.1],
  stageDx: 2.3,
  rackBays: [-27.9, -29.5, -31.1, -32.7, -34.3, -35.9, -37.5, -39.1, -40.7, -42.3],
  rackLevels: [0.12, 1.72],
  rackDepth: 1.3,
  bayLength: 1.6,
  parkZ: -27.5,
  parkXs: [-12.6, -10.1, -7.6, -5.1, -2.6, -0.1],
  /** Charging bays and the hazard cage line the west wall. */
  chargerLaneX: -41.2,
  chargerX: -43.7,
  chargerZs: [-27.6, -30.2, -32.8],
  coldDoor: { x: -5.2, z: -35.2 },
  coldLaneZ: -40.2,
  coldBayXs: [-12.4, -10.8, -9.2, -7.6, -6.0, -4.0, -2.4, -0.8],
  coldSlotZ: -43.5,
  coldRoom: { x0: -14.2, x1: 1.6 },
  hazardSlots: [
    { x: -43.9, z: -38.8 },
    { x: -43.9, z: -40.4 },
    { x: -43.9, z: -42.0 },
    { x: -43.9, z: -43.6 },
  ],
  /**
   * The sorting area (upgrade), in the east hall between the forklift parking row and the cold-room wall: a spur
   * off the cross aisle, a lane running east with four sort lanes either side of it (eight pallet positions), and
   * the sort benches along its north edge where the sorters stand (layout/walkways).
   */
  sortSpurX: -14.4,
  sortLaneZ: -32.0,
  sortBayXs: [-13.2, -11.6, -10.0, -8.4],
  sortSlotZ: { north: -30.3, south: -33.7 },
};

/** Where the sorters stand: along the north edge of the sort lanes, one stand per sort bay. */
export const SORT_STAND_Z = -29.3;

/**
 * The parcel hub (every career and site started since it came). Longer and deeper than the classic building, with:
 *
 *  - the outbound doors in the south wall, in the classic docks' bays (DOCK_XS), with their staging lanes: the vans
 *    and lorries load there, in view of the yard, the truck park and the gate;
 *  - the inbound conveyor doors in the north wall (NORTH_DOCK_XS), over the sort hall, reached by a ring road round the
 *    west end of the building to the north yard: no forklift works them, the dock crew lifts the cages onto the booms;
 *  - the sort hall in the middle: two sort lanes side by side (sixteen lanes, each with its own entry from the cross
 *    aisle), the sort benches along their north edge, and the repack bench at the east end of the second lane;
 *  - the holding strip south of the cross aisle at its east end: a lane with sixteen positions where sorted cages
 *    wait for their van's door;
 *  - the cold room at the east end of the middle band, the forklift parking row by the sort benches, the break area
 *    and the staff door at the east wall.
 *
 * The west end (chargers, hazard cage, rack aisles) is the classic one.
 */
export const HUB = {
  building: { x0: -46, x1: 36, z0: -54, z1: -14, height: 7.5, wall: 0.4 },
  site: { x0: -62, x1: 46, z0: -88, z1: 48 },
  /** The north yard: the apron behind the inbound doors, and the dock lane the inbound trucks reverse in from (`east`: the lane driven heading east, nearer the building). */
  northApron: { z0: -54, z1: -71.2 },
  northLane: { z: -76, east: -73.75, west: -78.25, x0: -56, x1: 34, half: 4.5 },
  /** The pallet at the back of a docked trailer, inside an inbound door. */
  truckPalletZ: -54 - 1.05,
  cold: {
    door: { x: 18, z: -35.2 },
    laneZ: -40.2,
    bayXs: [15.6, 17.2, 18.8, 20.4, 22.0, 24.0, 25.6, 27.2],
    slotZ: -43.5,
    room: { x0: 14, x1: 29.8, z0: -44.2 },
  },
  /**
   * The chute bank: the sorter line runs east at `laneZ` (a loop sorter: its return leg runs back overhead), a slide
   * chute drops from it to a roll cage at the foot of each, in one row at `slotZ.north`, and the sorters stand on the
   * walkway south of the cages (SORT_STAND_Z). No forklift works the bank: the sorters push the cages from here.
   */
  sort: {
    laneZ: -33.5,
    slotZ: { north: -30.3, south: -36.7 },
    lanes: [{ zone: 'sort', spurX: -14.0, bayXs: [-12.8, -11.2, -9.6, -8.0, -6.4, -4.8, -3.2, -1.6, 0.0, 1.6, 3.2, 4.8, 6.4, 8.0, 9.6, 11.2] }],
  },
  /** The repack bench: two positions on from the bank's last chute, the sorter's stand south of them. */
  repack: { zone: 'sort', xs: [12.8, 14.4], z: -30.3, stand: { x: 13.6, z: SORT_STAND_Z } },
  /**
   * The holding rows, the hub's storage in place of the classic racks: roll cages on the floor either side of each
   * aisle at the west end (the rack faces' aisles), sixteen positions a row, one level. Sorters push the cages here
   * from the bank; the forklifts take them from here to the vans.
   */
  rowBays: [-27.9, -29.5, -31.1, -32.7, -34.3, -35.9, -37.5, -39.1, -40.7, -42.3, -43.9, -45.5, -47.1, -48.7, -50.3, -51.9],
  /** The forklift parking row by the sort benches: five bays, as the classic distribution centre with its cold room has. */
  parkXs: [-12.6, -10.1, -7.6, -5.1, 1.0],
};

/**
 * Rack faces from west to east. Each face is a single-deep rack line running
 * north–south, picked from the aisle `aisle`; `side` says whether the rack is
 * east (+1) or west (-1) of that aisle. The first five are built at the
 * start, behind docks 1–3; expansions add faces to the east.
 */
export const RACK_FACES: { x: number; aisle: number; side: 1 | -1 }[] = [
  { x: -38.75, aisle: 0, side: -1 },
  { x: -34.05, aisle: 0, side: 1 },
  { x: -32.75, aisle: 1, side: -1 },
  { x: -28.05, aisle: 1, side: 1 },
  { x: -26.75, aisle: 2, side: -1 },
  { x: -22.05, aisle: 2, side: 1 },
  { x: -20.75, aisle: 3, side: -1 },
  { x: -16.05, aisle: 3, side: 1 },
];
export const AISLE_XS = [-36.4, -30.4, -24.4, -18.4];
export const BASE_RACK_FACES = 5;

/**
 * The rack faces a site has, in the order they are built: the classic building fills its aisles from the west wall;
 * the hub's holding rows start nearest the chute bank, at the east end of the west band, so the sorters' pushes stay
 * short, and grow west from there.
 */
export function rackFacesOf(hub: boolean, n: number): { x: number; aisle: number; side: 1 | -1 }[] {
  const k = Math.max(0, Math.min(RACK_FACES.length, n));
  return hub ? [...RACK_FACES].reverse().slice(0, k) : RACK_FACES.slice(0, k);
}

export interface SlotDef {
  id: string;
  kind: SlotKind;
  zone: SlotZone;
  x: number;
  y: number;
  z: number;
  level: number;
  /** Nav node the forklift turns at. */
  node: string;
  /** Heading the forklift faces when working the slot. */
  heading: number;
  /** Distance to advance from the node to the working pose. */
  advance: number;
  dockId: string | null;
  label: string;
  /** Rack face index / dock index for grouping in the renderer. */
  group: number;
  bay: number;
}

export interface NavNode {
  id: string;
  x: number;
  z: number;
  /** 'main' for the shared cross aisle, otherwise a lockable zone id. */
  zone: string;
  /** Entry node on the main aisle for zone nodes. */
  entry: string | null;
}

export interface DockDef {
  id: string;
  number: number;
  x: number;
  /** The wall the door is in: the south wall faces the yard; a parcel hub's inbound doors are in the north wall. */
  side: DockSide;
  /** The wall's z (the door's threshold). */
  wallZ: number;
  /** Forklift nodes of its lane (an inbound conveyor door has no lane: the nearest cross-aisle node stands in). */
  doorNode: string;
  entryNode: string;
  stageSlots: string[];
}

export interface ChargerDef {
  id: string;
  x: number;
  z: number;
  node: string;
  heading: number;
  advance: number;
}

/** The cold room's geometry at a site (the classic east hall's, or the hub's at the east end). */
export interface ColdGeom {
  door: Vec2;
  laneZ: number;
  bayXs: number[];
  slotZ: number;
  room: { x0: number; x1: number; z0: number };
}

/** One sort lane: its lockable zone, the spur off the cross aisle and the bays (a sort lane either side of each). */
export interface SortLaneGeom {
  zone: string;
  spurX: number;
  bayXs: number[];
}

export interface SortGeom {
  laneZ: number;
  slotZ: { north: number; south: number };
  lanes: SortLaneGeom[];
}

export interface HoldGeom {
  spurX: number;
  laneZ: number;
  bayXs: number[];
  slotZ: { north: number; south: number };
}

export interface SiteLayout {
  signature: string;
  /** A parcel hub (HUB), or the classic building. */
  hub: boolean;
  building: BuildingBox;
  site: SiteBox;
  /** Every door: the south wall's first (Dock 1 up), then a hub's inbound doors in the north wall. */
  docks: DockDef[];
  slots: Record<string, SlotDef>;
  rackSlotIds: string[];
  /** The sort lanes of the sorting area (empty without one), lane by lane, west to east, the north row then the south. */
  sortSlotIds: string[];
  /** Where the sorters stand at the benches, one stand per sort bay (the slots' `bay` indexes it). */
  sortStands: Vec2[];
  /** The hub's repack bench positions and its holding strip (empty at the classic building). */
  repackSlotIds: string[];
  holdSlotIds: string[];
  nodes: Record<string, NavNode>;
  adj: Record<string, { to: string; cost: number }[]>;
  chargers: ChargerDef[];
  parkSpots: { x: number; z: number; node: string }[];
  rackFaces: number;
  coldRoom: boolean;
  sortingArea: boolean;
  cold: ColdGeom | null;
  sort: SortGeom | null;
  hold: HoldGeom | null;
  repack: { stand: Vec2 } | null;
  capacity: number;
}

const HEADING = { east: 0, south: Math.PI / 2, west: Math.PI, north: -Math.PI / 2 };
export const HEADINGS = HEADING;

/** What a layout is built from: the site (its opening fixtures), its building's size and its upgrades. */
export type LayoutKey = SizedSite;

function fixtureSignature(f: SiteFixtures): string {
  const base = [f.docks, f.rackFaces, f.chargers, f.coldRoom ? 1 : 0, f.sortingArea ? 1 : 0].join('.');
  return f.hub ? `${base}.H${f.inDocks ?? 0}` : base;
}

const cache = new Map<string, SiteLayout>();

/** Layout for a site in its current state (several sites may share one). */
export function getLayout(key: LayoutKey): SiteLayout {
  const fixtures = effectiveFixtures(key);
  const sig = fixtureSignature(fixtures);
  let L = cache.get(sig);
  if (!L) {
    if (cache.size > 32) cache.clear();
    L = buildLayout(fixtures, sig);
    cache.set(sig, L);
  }
  return L;
}

/** The classic building's cold room and sorting area, as INTERIOR lays them out. */
const CLASSIC_COLD: ColdGeom = {
  door: INTERIOR.coldDoor,
  laneZ: INTERIOR.coldLaneZ,
  bayXs: INTERIOR.coldBayXs,
  slotZ: INTERIOR.coldSlotZ,
  room: { x0: INTERIOR.coldRoom.x0, x1: INTERIOR.coldRoom.x1, z0: BUILDING.z0 + 0.4 },
};
const CLASSIC_SORT: SortGeom = {
  laneZ: INTERIOR.sortLaneZ,
  slotZ: INTERIOR.sortSlotZ,
  lanes: [{ zone: 'sort', spurX: INTERIOR.sortSpurX, bayXs: INTERIOR.sortBayXs }],
};

function buildLayout(fixtures: SiteFixtures, signature: string): SiteLayout {
  const hub = !!fixtures.hub;
  const building = hub ? HUB.building : BUILDING;
  const site = hub ? HUB.site : SITE;
  const dockCount = Math.min(DOCK_XS.length, fixtures.docks);
  const inDockCount = hub ? Math.min(NORTH_DOCK_XS.length, fixtures.inDocks ?? 0) : 0;
  const faceCount = Math.min(RACK_FACES.length, fixtures.rackFaces);
  const faces = rackFacesOf(hub, faceCount);
  const coldRoom = fixtures.coldRoom;
  const sortingArea = !!fixtures.sortingArea;
  const chargerCount = Math.min(INTERIOR.chargerZs.length, fixtures.chargers);
  const cold: ColdGeom | null = coldRoom ? (hub ? HUB.cold : CLASSIC_COLD) : null;
  const sort: SortGeom | null = sortingArea ? (hub ? HUB.sort : CLASSIC_SORT) : null;
  // (the hub's holding strip of the first cut gave way to the holding rows: nothing to lay out here now)
  const hold = null as HoldGeom | null;
  const parkXs = hub ? HUB.parkXs : INTERIOR.parkXs;

  const nodes: Record<string, NavNode> = {};
  const adj: Record<string, { to: string; cost: number }[]> = {};
  const slots: Record<string, SlotDef> = {};
  const rackSlotIds: string[] = [];
  const sortSlotIds: string[] = [];
  const sortStands: Vec2[] = [];
  const repackSlotIds: string[] = [];
  const holdSlotIds: string[] = [];

  const addNode = (id: string, x: number, z: number, zone = 'main', entry: string | null = null) => {
    nodes[id] = { id, x, z, zone, entry };
    adj[id] = adj[id] ?? [];
    return id;
  };
  const link = (a: string, b: string) => {
    const na = nodes[a]!;
    const nb = nodes[b]!;
    const cost = Math.hypot(na.x - nb.x, na.z - nb.z);
    adj[a]!.push({ to: b, cost });
    adj[b]!.push({ to: a, cost });
  };

  // --- main cross aisle: a chain of nodes ordered by x -----------------------
  const crossXs = new Set<number>();
  const cz = INTERIOR.crossZ;
  crossXs.add(-44.2);
  crossXs.add(building.x1 - 1.8);
  for (let i = 0; i < dockCount; i++) crossXs.add(DOCK_XS[i]!);
  const usedAisles = new Set<number>();
  for (const face of faces) usedAisles.add(face.aisle);
  for (const a of usedAisles) crossXs.add(AISLE_XS[a]!);
  for (const px of parkXs) crossXs.add(px);
  crossXs.add(INTERIOR.chargerLaneX);
  if (cold) crossXs.add(cold.door.x);
  if (sort) for (const lane of sort.lanes) crossXs.add(lane.spurX);
  if (hold) crossXs.add(hold.spurX);
  const sortedX = [...crossXs].sort((a, b) => a - b);
  // Merge x positions closer than 0.6 m to avoid degenerate edges.
  const mergedX: number[] = [];
  for (const x of sortedX) {
    if (mergedX.length && Math.abs(mergedX[mergedX.length - 1]! - x) < 0.6) continue;
    mergedX.push(x);
  }
  const crossId = (x: number) => `X:${x.toFixed(2)}`;
  const nearestCross = (x: number) => {
    let best = mergedX[0]!;
    for (const m of mergedX) if (Math.abs(m - x) < Math.abs(best - x)) best = m;
    return crossId(best);
  };
  mergedX.forEach((x, i) => {
    addNode(crossId(x), x, cz);
    if (i > 0) link(crossId(mergedX[i - 1]!), crossId(x));
  });

  // --- docks -------------------------------------------------------------------
  const docks: DockDef[] = [];
  for (let i = 0; i < dockCount; i++) {
    const dx = DOCK_XS[i]!;
    const id = `D${i + 1}`;
    const zone = `dock:${id}`;
    const entry = nearestCross(dx);
    const door = addNode(`${id}:door`, dx, INTERIOR.doorNodeZ, zone, entry);
    // door → row0 → … → row3 → cross-aisle entry (rows are ordered away from the wall)
    let prev = door;
    const rowNodes: string[] = [];
    INTERIOR.stageRows.forEach((rz, r) => {
      const n = addNode(`${id}:row${r}`, dx, rz, zone, entry);
      rowNodes.push(n);
      link(prev, n);
      prev = n;
    });
    link(prev, entry);
    const stageSlots: string[] = [];
    INTERIOR.stageRows.forEach((rz, r) => {
      for (const side of [-1, 1] as const) {
        const sid = `S-${id}-${r * 2 + (side > 0 ? 1 : 0)}`;
        const node = rowNodes[r]!;
        const sx = dx + side * INTERIOR.stageDx;
        const nodeX = dx;
        slots[sid] = {
          id: sid,
          kind: 'stage',
          zone: 'general',
          x: sx,
          y: FLOOR_Y,
          z: rz,
          level: 0,
          node,
          heading: side > 0 ? HEADING.east : HEADING.west,
          advance: Math.abs(sx - nodeX) - 1.45,
          dockId: id,
          label: `Dock ${i + 1} staging ${r * 2 + (side > 0 ? 2 : 1)}`,
          group: i,
          bay: r,
        };
        stageSlots.push(sid);
      }
    });
    docks.push({ id, number: i + 1, x: dx, side: 'south', wallZ: building.z1, doorNode: door, entryNode: entry, stageSlots });
  }
  // the hub's inbound doors in the north wall: conveyor doors with no forklift lane (the nearest cross-aisle node
  // stands in for one, so a door reads like any other to code that asks where it is)
  for (let i = 0; i < inDockCount; i++) {
    const dx = NORTH_DOCK_XS[i]!;
    const entry = nearestCross(dx);
    docks.push({ id: `N${i + 1}`, number: i + 1, x: dx, side: 'north', wallZ: building.z0, doorNode: entry, entryNode: entry, stageSlots: [] });
  }

  // --- rack aisles & slots (the hub's holding rows: cages on the floor, one level, longer rows) ---------------
  const rackBays = hub ? HUB.rowBays : INTERIOR.rackBays;
  const rackLevels = hub ? INTERIOR.rackLevels.slice(0, 1) : INTERIOR.rackLevels;
  for (const a of usedAisles) {
    const ax = AISLE_XS[a]!;
    const zone = `aisle:A${a + 1}`;
    const entry = nearestCross(ax);
    let prev = entry;
    rackBays.forEach((bz, b) => {
      const n = addNode(`A${a + 1}:b${b}`, ax, bz, zone, entry);
      link(prev, n);
      prev = n;
    });
  }
  for (let f = 0; f < faceCount; f++) {
    const face = faces[f]!;
    const ax = AISLE_XS[face.aisle]!;
    rackBays.forEach((bz, b) => {
      rackLevels.forEach((ly, l) => {
        const sid = `R-${f + 1}-${b + 1}-${l + 1}`;
        slots[sid] = {
          id: sid,
          kind: 'rack',
          zone: 'general',
          x: face.x,
          y: FLOOR_Y + ly,
          z: bz,
          level: l,
          node: `A${face.aisle + 1}:b${b}`,
          heading: face.side > 0 ? HEADING.east : HEADING.west,
          advance: Math.abs(face.x - ax) - 1.45,
          dockId: null,
          label: hub ? `Holding row ${f + 1} · position ${b + 1}` : `Rack ${f + 1} · bay ${b + 1} · level ${l + 1}`,
          group: f,
          bay: b,
        };
        rackSlotIds.push(sid);
      });
    });
  }

  // --- cold room (upgrade) -------------------------------------------------------
  if (cold) {
    const entry = nearestCross(cold.door.x);
    const zone = 'cold';
    const door = addNode('cold:door', cold.door.x, cold.door.z, zone, entry);
    link(entry, door);
    const doorLane = addNode('cold:lane', cold.door.x, cold.laneZ, zone, entry);
    link(door, doorLane);
    const chain = [{ id: doorLane, x: cold.door.x }];
    for (const bx of cold.bayXs) {
      const id = `cold:b${bx.toFixed(1)}`;
      addNode(id, bx, cold.laneZ, zone, entry);
      chain.push({ id, x: bx });
    }
    chain.sort((p, q) => p.x - q.x);
    for (let i = 1; i < chain.length; i++) link(chain[i - 1]!.id, chain[i]!.id);
    cold.bayXs.forEach((bx, b) => {
      [0.12, 1.72].forEach((ly, l) => {
        const sid = `C-${b + 1}-${l + 1}`;
        slots[sid] = {
          id: sid,
          kind: 'rack',
          zone: 'cold',
          x: bx,
          y: FLOOR_Y + ly,
          z: cold.slotZ,
          level: l,
          node: `cold:b${bx.toFixed(1)}`,
          heading: HEADING.north,
          advance: Math.abs(cold.slotZ - cold.laneZ) - 1.45,
          dockId: null,
          label: `Cold room · bay ${b + 1} · level ${l + 1}`,
          group: 100,
          bay: b,
        };
        rackSlotIds.push(sid);
      });
    });
  }

  // --- sorting area (upgrade; two lanes at the hub) ------------------------------------------------
  // Each lane: a spur south from the cross aisle, then a lane east with a sort lane either side at each bay: one
  // forklift at a time, like the cold room. Deliveries are dropped here, scanned by the sorters, and put away from here.
  if (sort) {
    let n = 0;
    sort.lanes.forEach((lane, k) => {
      // the hub's chute bank is the sorters' ground: its nodes place the cages and chutes, and no forklift's path
      // reaches them (no entry from the cross aisle, so no mouth and no lane lock either)
      const entry = hub ? null : nearestCross(lane.spurX);
      const lz = sort.laneZ;
      const spurId = k === 0 ? 'sort:spur' : `${lane.zone}:spur`;
      let prev = addNode(spurId, lane.spurX, lz, lane.zone, entry);
      if (entry) link(entry, prev);
      const bay0 = sortStands.length;
      lane.bayXs.forEach((bx, b) => {
        const node = addNode(`${lane.zone}:b${b}`, bx, lz, lane.zone, entry);
        link(prev, node);
        prev = node;
        sortStands.push({ x: bx, z: SORT_STAND_Z });
      });
      (hub ? (['north'] as const) : (['north', 'south'] as const)).forEach((side) => {
        const sz = sort.slotZ[side];
        lane.bayXs.forEach((bx, b) => {
          n++;
          const sid = `SRT-${n}`;
          slots[sid] = {
            id: sid,
            kind: 'sort',
            zone: 'general',
            x: bx,
            y: FLOOR_Y,
            z: sz,
            level: 0,
            node: `${lane.zone}:b${b}`,
            heading: side === 'north' ? HEADING.north : HEADING.south,
            advance: Math.abs(sz - lz) - 1.45,
            dockId: null,
            label: `Sorting area · lane ${n}`,
            group: 300,
            bay: bay0 + b,
          };
          sortSlotIds.push(sid);
        });
      });
      // the hub's repack bench, on from the second lane's last bay
      if (hub && lane.zone === HUB.repack.zone) {
        HUB.repack.xs.forEach((bx, b) => {
          const node = addNode(`${lane.zone}:b${lane.bayXs.length + b}`, bx, lz, lane.zone, entry);
          link(prev, node);
          prev = node;
          const sid = `RPK-${b + 1}`;
          slots[sid] = {
            id: sid,
            kind: 'repack',
            zone: 'general',
            x: bx,
            y: FLOOR_Y,
            z: HUB.repack.z,
            level: 0,
            node,
            heading: HEADING.north,
            advance: Math.abs(HUB.repack.z - lz) - 1.45,
            dockId: null,
            label: `Repack bench · position ${b + 1}`,
            group: 310,
            bay: b,
          };
          repackSlotIds.push(sid);
        });
      }
    });
  }

  // --- the holding strip (hub) --------------------------------------------------------------
  // A spur south off the cross aisle, then a lane east with a holding position either side at each bay, where sorted
  // cages wait for their van's door (one forklift at a time, like a sort lane).
  if (hold) {
    const entry = nearestCross(hold.spurX);
    const zone = 'hold';
    const lz = hold.laneZ;
    let prev = addNode('hold:spur', hold.spurX, lz, zone, entry);
    link(entry, prev);
    hold.bayXs.forEach((bx, b) => {
      const n = addNode(`hold:b${b}`, bx, lz, zone, entry);
      link(prev, n);
      prev = n;
    });
    (['north', 'south'] as const).forEach((side, r) => {
      const sz = hold.slotZ[side];
      hold.bayXs.forEach((bx, b) => {
        const n = b + 1 + r * hold.bayXs.length;
        const sid = `HLD-${n}`;
        slots[sid] = {
          id: sid,
          kind: 'hold',
          zone: 'general',
          x: bx,
          y: FLOOR_Y,
          z: sz,
          level: 0,
          node: `hold:b${b}`,
          heading: side === 'north' ? HEADING.north : HEADING.south,
          advance: Math.abs(sz - lz) - 1.45,
          dockId: null,
          label: `Holding strip · position ${n}`,
          group: 320,
          bay: b,
        };
        holdSlotIds.push(sid);
      });
    });
  }

  // --- chargers ------------------------------------------------------------------------
  const chargers: ChargerDef[] = [];
  let chargeLaneEnd: string;
  {
    const entry = nearestCross(INTERIOR.chargerLaneX);
    let prev = entry;
    for (let i = 0; i < chargerCount; i++) {
      const cz2 = INTERIOR.chargerZs[i]!;
      const n = addNode(`C${i + 1}:lane`, INTERIOR.chargerLaneX, cz2, 'chargelane', entry);
      link(prev, n);
      prev = n;
      chargers.push({
        id: `C${i + 1}`,
        x: INTERIOR.chargerX,
        z: cz2,
        node: n,
        heading: INTERIOR.chargerX < INTERIOR.chargerLaneX ? HEADING.west : HEADING.east,
        advance: Math.abs(INTERIOR.chargerX - INTERIOR.chargerLaneX) - 0.2,
      });
    }
    chargeLaneEnd = prev;
  }

  // --- hazard cage ---------------------------------------------------------------
  {
    const entry = chargeLaneEnd;
    const zone = 'hazard';
    let prev = entry;
    INTERIOR.hazardSlots.forEach((hs, i) => {
      const n = addNode(`haz:${i}`, INTERIOR.chargerLaneX, hs.z, zone, entry);
      link(prev, n);
      prev = n;
      const sid = `H-${i + 1}`;
      slots[sid] = {
        id: sid,
        kind: 'rack',
        zone: 'hazard',
        x: hs.x,
        y: FLOOR_Y + 0.02,
        z: hs.z,
        level: 0,
        node: n,
        heading: hs.x < INTERIOR.chargerLaneX ? HEADING.west : HEADING.east,
        advance: Math.abs(hs.x - INTERIOR.chargerLaneX) - 1.45,
        dockId: null,
        label: `Hazard cage · position ${i + 1}`,
        group: 200,
        bay: i,
      };
      rackSlotIds.push(sid);
    });
  }

  // --- parking spots (idle forklifts) ----------------------------------------------------
  // (not in the cold room's doorway: a forklift parked there would shut the cold room)
  const parkSpots = parkXs
    .map((px) => {
      const node = nearestCross(px);
      return { x: nodes[node]!.x, z: INTERIOR.parkZ, node };
    })
    .filter((p) => !cold || Math.abs(p.x - cold.door.x) > 1.8);

  const capacity = rackSlotIds.filter((id) => slots[id]!.zone === 'general').length;

  return {
    signature,
    hub,
    building,
    site,
    docks,
    slots,
    rackSlotIds,
    sortSlotIds,
    sortStands,
    repackSlotIds,
    holdSlotIds,
    nodes,
    adj,
    chargers,
    parkSpots,
    rackFaces: faceCount,
    coldRoom,
    sortingArea,
    cold,
    sort,
    hold,
    repack: repackSlotIds.length ? { stand: HUB.repack.stand } : null,
    capacity,
  };
}

/**
 * Where the company's part of the building ends (x). A distribution centre (and a site from before warehouse
 * sizes, and a parcel hub, which is laid out whole) has the whole building; a smaller classic size has the west end,
 * room for the docks and rack lines that size can hold, and the rest of the building stands empty until the site
 * grows into it.
 */
export function ownedEdge(s: SizedSite): number {
  if (isHub(s)) return HUB.building.x1;
  if (!s.building || s.building.size >= 3) return BUILDING.x1;
  const def = sizeDef(s.building.size);
  const dockEdge = DOCK_XS[Math.min(DOCK_XS.length, def.maxDocks) - 1]! + DOOR_WIDTH / 2 + 2.4;
  const faceEdge = RACK_FACES[Math.min(RACK_FACES.length, def.maxRackFaces) - 1]!.x + 1.6;
  return Math.min(BUILDING.x1, Math.max(dockEdge, faceEdge));
}

/** The building a site stands in (the parcel hub's, or the classic one). */
export function buildingOf(s: SizedSite): BuildingBox {
  return isHub(s) ? HUB.building : BUILDING;
}

/** The wall a door is in, from its id: `N…` the north wall (a hub's inbound doors), `D…` the south wall. */
export function dockSide(dockId: string): DockSide {
  return dockId.startsWith('N') ? 'north' : 'south';
}

/** +1 for a door in the south wall (the yard lies at greater z), -1 for one in the north wall. */
export function dockDir(dockId: string): 1 | -1 {
  return dockSide(dockId) === 'north' ? -1 : 1;
}

/** The threshold of a door: the wall it is in. */
export function dockWallZ(dockId: string): number {
  return dockSide(dockId) === 'north' ? HUB.building.z0 : DOCK_WALL_Z;
}

/** Pallet position when it sits at the back of a docked trailer. */
export function truckPalletPos(dockId: string): Vec2 {
  return { x: dockX(dockId), z: dockSide(dockId) === 'north' ? HUB.truckPalletZ : INTERIOR.truckPalletZ };
}

export function dockX(dockId: string): number {
  const n = Number(dockId.slice(1));
  return (dockSide(dockId) === 'north' ? NORTH_DOCK_XS : DOCK_XS)[n - 1] ?? 0;
}

/** What a door is called: "Dock 2", or at a hub's north wall "Inbound door 2". */
export function dockName(d: { number: number; side?: DockSide }): string {
  return d.side === 'north' ? `Inbound door ${d.number}` : `Dock ${d.number}`;
}

/**
 * The docks a forklift is based at, for its panel: all of them at a site with three or fewer, else the west or the
 * east half in turn (forklift `n`, from 1), sharing the middle dock.
 */
export function forkliftHomeZone(docks: number, n: number): string {
  if (docks <= 1) return 'Dock 1';
  if (docks <= 3) return `Docks 1–${docks}`;
  const half = Math.ceil(docks / 2);
  return n % 2 ? `Docks 1–${half}` : `Docks ${half}–${docks}`;
}

/** The doors the forklifts work (the south wall's; a hub's inbound doors are conveyor doors). */
export function forkliftDocks(L: SiteLayout): DockDef[] {
  return L.docks.filter((d) => d.side === 'south');
}
