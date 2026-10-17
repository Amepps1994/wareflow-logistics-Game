/**
 * The staff car park, south of the office block, and where people park when
 * it is full. Every member of staff drives in: a car stands in a bay while
 * they are on site, and at a shift change two crews' cars are there at once.
 * The car park grows with the Car park upgrade (config/upgrades):
 *
 * - from the start, row A in front of the office (6 bays) and row C beside
 *   the gatehouse (4 bays);
 * - level 1 adds row B, facing row A across an aisle (6 bays);
 * - level 2 adds the north car park, two rows between the office block and
 *   the dock lane (10 bays).
 *
 * With every bay taken, the next to arrive parks on the public road outside
 * the gate and walks in through it: a few minutes longer to their post, and
 * the day's welfare takes a knock (staffSystem). Units: metres.
 */
import type { Vec2 } from '../../types/game';
import type { WarehouseSize } from '../config/warehouse';

export type BayRow = 'A' | 'B' | 'C' | 'N1' | 'N2';

export interface Bay {
  /**
   * The bay's number, stored on the member of staff while they are on site. Every bay the car park can have is
   * numbered once (row by row, see BAY_ROWS), so a car stays in its bay when the car park grows.
   */
  id: number;
  row: BayRow;
  /** The car's centre and the way it faces (world yaw, 0 along +x). */
  x: number;
  z: number;
  heading: number;
  /** Where the driver stands beside the car, on the aisle. */
  front: Vec2;
}

export interface CarParkLevelDef {
  level: 1 | 2;
  name: string;
  /** Bays this level adds. */
  bays: number;
  cost: number;
  requiresSize: WarehouseSize;
  blurb: string;
}

export const CAR_PARK_LEVELS: CarParkLevelDef[] = [
  { level: 1, name: 'Second row', bays: 6, cost: 6000, requiresSize: 1, blurb: 'a second row facing the first across an aisle' },
  { level: 2, name: 'North car park', bays: 10, cost: 9000, requiresSize: 2, blurb: 'two rows between the office block and the dock lane' },
];

/** The car park's rows: where each row's cars stand and which way they face. */
const ROWS: Record<BayRow, { z: number; xs: number[]; heading: number; frontZ: number }> = {
  // in front of the office, facing north; the driver stands on the north side
  A: { z: 31.0, xs: [34.9, 36.9, 38.9, 40.9, 42.9, 44.9], heading: -Math.PI / 2, frontZ: 28.6 },
  // beside the gatehouse, facing north
  C: { z: 43.5, xs: [38.0, 40.0, 42.0, 44.0], heading: -Math.PI / 2, frontZ: 41.1 },
  // the second row, facing row A across the aisle
  B: { z: 36.6, xs: [34.9, 36.9, 38.9, 40.9, 42.9, 44.9], heading: Math.PI / 2, frontZ: 34.2 },
  // the north car park: two rows facing each other across an aisle
  N1: { z: -1.0, xs: [34.6, 36.7, 38.8, 40.9, 43.0], heading: Math.PI / 2, frontZ: -3.75 },
  N2: { z: -6.5, xs: [34.6, 36.7, 38.8, 40.9, 43.0], heading: -Math.PI / 2, frontZ: -3.75 },
};

/** The rows open at each car park level, in the order bays are taken. */
const ROWS_AT: BayRow[][] = [['A', 'C'], ['A', 'B', 'C'], ['A', 'B', 'C', 'N1', 'N2']];

/** Every row the car park can have, in the order its bays are numbered. */
const BAY_ROWS: BayRow[] = ['A', 'B', 'C', 'N1', 'N2'];

/** The number of each row's first bay. */
const FIRST_BAY = (() => {
  const out = {} as Record<BayRow, number>;
  let n = 0;
  for (const row of BAY_ROWS) {
    out[row] = n;
    n += ROWS[row].xs.length;
  }
  return out;
})();

/** Where a car stands in a bay (an aisle runs along the fronts). */
export const CAR = { length: 4.1, width: 1.8 };

const cache = new Map<number, Bay[]>();

/** The bays at a car park level (0 before any upgrade), nearest the warehouse first. */
export function carParkBays(level: number): Bay[] {
  const lvl = Math.max(0, Math.min(CAR_PARK_LEVELS.length, Math.round(level)));
  let bays = cache.get(lvl);
  if (!bays) {
    bays = [];
    for (const row of ROWS_AT[lvl]!) {
      const r = ROWS[row];
      r.xs.forEach((x, k) => bays!.push({ id: FIRST_BAY[row] + k, row, x, z: r.z, heading: r.heading, front: { x, z: r.frontZ } }));
    }
    cache.set(lvl, bays);
  }
  return bays;
}

/** A bay by its number at a car park level; undefined when the car park has no such bay. */
export function bayAt(level: number, id: number): Bay | undefined {
  return carParkBays(level).find((b) => b.id === id);
}

/**
 * The bay a car stood in under the numbering from before the car park kept its bay numbers (1.5.0): without the
 * second row, row C's bays were numbered straight after row A's.
 */
export function bayFromBefore(level: number, id: number): number {
  const c = ROWS.A.xs.length;
  return Math.round(level) <= 0 && id >= c && id < c + ROWS.C.xs.length ? FIRST_BAY.C + id - c : id;
}

/** How many bays the car park has at a level. */
export function carParkCapacity(level: number): number {
  return carParkBays(level).length;
}

/** The aisle fronts of each row, for the walkways: a walker joins the aisle here. */
export const AISLES = {
  /** Row A's fronts run to the footpath junction by the office. */
  car: { x: 33.0, z: 27.4 },
  B: { x: 33.0, z: ROWS.B.frontZ },
  C: { x: 36.6, z: ROWS.C.frontZ },
  N: { x: 33.6, z: ROWS.N1.frontZ },
};

/**
 * Parking on the public road outside the gate, when the car park is full: cars along the kerb east of the
 * entrance, and where their drivers stand on the pavement before walking in through the gate.
 */
export const ROAD = {
  /** Where the pavement meets the gate (the walkway node). */
  stand: { x: 33.5, z: 50.4 },
  carZ: 52.6,
  standZ: 50.4,
  xs: [35.0, 40.2, 45.4, 50.6, 55.8, 61.0],
  heading: 0,
};

/** The k-th car parked on the road (they wrap round once the kerb is full). */
export function roadSpot(k: number): { x: number; z: number; heading: number; front: Vec2 } {
  const x = ROAD.xs[((k % ROAD.xs.length) + ROAD.xs.length) % ROAD.xs.length]!;
  return { x, z: ROAD.carZ, heading: ROAD.heading, front: { x, z: ROAD.standZ } };
}
