/**
 * The WareFlow site plan, shared by every site in the network.
 *
 * World axes: +x east, +z south (towards the default camera), +y up. One unit
 * is one metre. The warehouse floor sits at dock height (FLOOR_Y) so trailers
 * and the floor line up at the dock doors.
 *
 * Geometry that depends on a site's fixtures (docks, rack faces, chargers,
 * cold room: what the site opened with plus its upgrades) is produced by
 * `getLayout(state)`, cached per fixture signature.
 */
import type { SlotKind, SlotZone, Vec2 } from '../../types/game';
import { effectiveFixtures, type SiteFixtures } from '../config/sites';
import { sizeDef, type SizedSite } from '../config/warehouse';

export const FLOOR_Y = 1.2;

export const BUILDING = { x0: -46, x1: 2, z0: -46, z1: -14, height: 7.5, wall: 0.4 };
export const DOCK_WALL_Z = BUILDING.z1;
export const DOCK_XS = [-38, -30, -22, -14, -6];
export const BASE_DOCKS = 3;
export const DOOR_WIDTH = 3.6;
export const DOOR_HEIGHT = 3.9;

export const SITE = { x0: -62, x1: 46, z0: -54, z1: 48 };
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

export interface SiteLayout {
  signature: string;
  docks: DockDef[];
  slots: Record<string, SlotDef>;
  rackSlotIds: string[];
  /** The sort lanes of the sorting area (empty without one), west to east, the north row then the south. */
  sortSlotIds: string[];
  nodes: Record<string, NavNode>;
  adj: Record<string, { to: string; cost: number }[]>;
  chargers: ChargerDef[];
  parkSpots: { x: number; z: number; node: string }[];
  rackFaces: number;
  coldRoom: boolean;
  sortingArea: boolean;
  capacity: number;
}

const HEADING = { east: 0, south: Math.PI / 2, west: Math.PI, north: -Math.PI / 2 };
export const HEADINGS = HEADING;

/** What a layout is built from: the site (its opening fixtures), its building's size and its upgrades. */
export type LayoutKey = SizedSite;

function fixtureSignature(f: SiteFixtures): string {
  return [f.docks, f.rackFaces, f.chargers, f.coldRoom ? 1 : 0, f.sortingArea ? 1 : 0].join('.');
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

function buildLayout(fixtures: SiteFixtures, signature: string): SiteLayout {
  const dockCount = Math.min(DOCK_XS.length, fixtures.docks);
  const faceCount = Math.min(RACK_FACES.length, fixtures.rackFaces);
  const coldRoom = fixtures.coldRoom;
  const sortingArea = !!fixtures.sortingArea;
  const chargerCount = Math.min(INTERIOR.chargerZs.length, fixtures.chargers);

  const nodes: Record<string, NavNode> = {};
  const adj: Record<string, { to: string; cost: number }[]> = {};
  const slots: Record<string, SlotDef> = {};
  const rackSlotIds: string[] = [];
  const sortSlotIds: string[] = [];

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
  crossXs.add(BUILDING.x1 - 1.8);
  for (let i = 0; i < dockCount; i++) crossXs.add(DOCK_XS[i]!);
  const usedAisles = new Set<number>();
  for (let f = 0; f < faceCount; f++) usedAisles.add(RACK_FACES[f]!.aisle);
  for (const a of usedAisles) crossXs.add(AISLE_XS[a]!);
  for (const px of INTERIOR.parkXs) crossXs.add(px);
  crossXs.add(INTERIOR.chargerLaneX);
  if (coldRoom) crossXs.add(INTERIOR.coldDoor.x);
  if (sortingArea) crossXs.add(INTERIOR.sortSpurX);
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
    docks.push({ id, number: i + 1, x: dx, doorNode: door, entryNode: entry, stageSlots });
  }

  // --- rack aisles & slots -------------------------------------------------------
  for (const a of usedAisles) {
    const ax = AISLE_XS[a]!;
    const zone = `aisle:A${a + 1}`;
    const entry = nearestCross(ax);
    let prev = entry;
    INTERIOR.rackBays.forEach((bz, b) => {
      const n = addNode(`A${a + 1}:b${b}`, ax, bz, zone, entry);
      link(prev, n);
      prev = n;
    });
  }
  for (let f = 0; f < faceCount; f++) {
    const face = RACK_FACES[f]!;
    const ax = AISLE_XS[face.aisle]!;
    INTERIOR.rackBays.forEach((bz, b) => {
      INTERIOR.rackLevels.forEach((ly, l) => {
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
          label: `Rack ${f + 1} · bay ${b + 1} · level ${l + 1}`,
          group: f,
          bay: b,
        };
        rackSlotIds.push(sid);
      });
    });
  }

  // --- cold room (upgrade) -------------------------------------------------------
  if (coldRoom) {
    const entry = nearestCross(INTERIOR.coldDoor.x);
    const zone = 'cold';
    const door = addNode('cold:door', INTERIOR.coldDoor.x, INTERIOR.coldDoor.z, zone, entry);
    link(entry, door);
    const doorLane = addNode('cold:lane', INTERIOR.coldDoor.x, INTERIOR.coldLaneZ, zone, entry);
    link(door, doorLane);
    const chain = [{ id: doorLane, x: INTERIOR.coldDoor.x }];
    for (const bx of INTERIOR.coldBayXs) {
      const id = `cold:b${bx.toFixed(1)}`;
      addNode(id, bx, INTERIOR.coldLaneZ, zone, entry);
      chain.push({ id, x: bx });
    }
    chain.sort((p, q) => p.x - q.x);
    for (let i = 1; i < chain.length; i++) link(chain[i - 1]!.id, chain[i]!.id);
    INTERIOR.coldBayXs.forEach((bx, b) => {
      [0.12, 1.72].forEach((ly, l) => {
        const sid = `C-${b + 1}-${l + 1}`;
        slots[sid] = {
          id: sid,
          kind: 'rack',
          zone: 'cold',
          x: bx,
          y: FLOOR_Y + ly,
          z: INTERIOR.coldSlotZ,
          level: l,
          node: `cold:b${bx.toFixed(1)}`,
          heading: HEADING.north,
          advance: Math.abs(INTERIOR.coldSlotZ - INTERIOR.coldLaneZ) - 1.45,
          dockId: null,
          label: `Cold room · bay ${b + 1} · level ${l + 1}`,
          group: 100,
          bay: b,
        };
        rackSlotIds.push(sid);
      });
    });
  }

  // --- sorting area (upgrade) ----------------------------------------------------------
  // A spur south from the cross aisle, then a lane east with a sort lane either side at each bay: one forklift at
  // a time, like the cold room. Deliveries are dropped here, scanned by the sorters, and put away from here.
  if (sortingArea) {
    const entry = nearestCross(INTERIOR.sortSpurX);
    const zone = 'sort';
    const lz = INTERIOR.sortLaneZ;
    let prev = addNode('sort:spur', INTERIOR.sortSpurX, lz, zone, entry);
    link(entry, prev);
    INTERIOR.sortBayXs.forEach((bx, b) => {
      const n = addNode(`sort:b${b}`, bx, lz, zone, entry);
      link(prev, n);
      prev = n;
    });
    (['north', 'south'] as const).forEach((side, r) => {
      const sz = INTERIOR.sortSlotZ[side];
      INTERIOR.sortBayXs.forEach((bx, b) => {
        const n = b + 1 + r * INTERIOR.sortBayXs.length;
        const sid = `SRT-${n}`;
        slots[sid] = {
          id: sid,
          kind: 'sort',
          zone: 'general',
          x: bx,
          y: FLOOR_Y,
          z: sz,
          level: 0,
          node: `sort:b${b}`,
          heading: side === 'north' ? HEADING.north : HEADING.south,
          advance: Math.abs(sz - lz) - 1.45,
          dockId: null,
          label: `Sorting area · lane ${n}`,
          group: 300,
          bay: b,
        };
        sortSlotIds.push(sid);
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
  const parkSpots = INTERIOR.parkXs
    .map((px) => {
      const node = nearestCross(px);
      return { x: nodes[node]!.x, z: INTERIOR.parkZ, node };
    })
    .filter((p) => !coldRoom || Math.abs(p.x - INTERIOR.coldDoor.x) > 1.8);

  const capacity = rackSlotIds.filter((id) => slots[id]!.zone === 'general').length;

  return {
    signature,
    docks,
    slots,
    rackSlotIds,
    sortSlotIds,
    nodes,
    adj,
    chargers,
    parkSpots,
    rackFaces: faceCount,
    coldRoom,
    sortingArea,
    capacity,
  };
}

/**
 * Where the company's part of the building ends (x). A distribution centre (and a site from before warehouse
 * sizes) has the whole building; a smaller size has the west end, room for the docks and rack lines that size can
 * hold, and the rest of the building stands empty, to let, until the site grows into it.
 */
export function ownedEdge(s: SizedSite): number {
  if (!s.building || s.building.size >= 3) return BUILDING.x1;
  const def = sizeDef(s.building.size);
  const dockEdge = DOCK_XS[Math.min(DOCK_XS.length, def.maxDocks) - 1]! + DOOR_WIDTH / 2 + 2.4;
  const faceEdge = RACK_FACES[Math.min(RACK_FACES.length, def.maxRackFaces) - 1]!.x + 1.6;
  return Math.min(BUILDING.x1, Math.max(dockEdge, faceEdge));
}

/** Pallet position when it sits at the back of a docked trailer. */
export function truckPalletPos(dockX: number): Vec2 {
  return { x: dockX, z: INTERIOR.truckPalletZ };
}

export function dockX(dockId: string): number {
  const n = Number(dockId.slice(1));
  return DOCK_XS[n - 1] ?? 0;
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
