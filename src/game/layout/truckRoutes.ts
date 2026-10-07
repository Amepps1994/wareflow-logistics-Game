/**
 * Yard routes for trucks. Every builder returns the polyline followed by the
 * truck's lead point: the front axle when driving forward, the rear axle when
 * reversing onto a dock. Traffic keeps to the right; lanes are axis aligned,
 * so routes are written as corner lists and rounded with fillets.
 */
import type { Vec2 } from '../../types/game';
import { bezier, clamp, dist, filletPath, norm } from '../../utils/math';
import type { TruckSpec } from '../config/vehicles';
import { DOCK_WALL_Z, LANES, STALL_XS, STALL_Z } from './siteLayout';

const R = 7.5;
/** How far past the dock centre the rear axle stops before reversing. */
const REVERSE_OFFSET = 4.5;
const LANE_MIN_X = LANES.dock.x0 + 2;
const LANE_MAX_X = LANES.dock.x1 - 2;

const chain = (spec: TruckSpec) => spec.links.reduce((a, b) => a + b, 0);

export function gateStopZ(spec: TruckSpec): number {
  // heading north: the bumper is ahead (smaller z) of the front axle
  return LANES.gateZ + 0.7 + spec.frontOverhang;
}

export function exitStopZ(spec: TruckSpec): number {
  return LANES.gateZ - 0.7 - spec.frontOverhang;
}

export function stallFrontZ(spec: TruckSpec): number {
  return STALL_Z.north + spec.frontOverhang;
}

/** Rear axle target when docked. */
export function dockLeadZ(spec: TruckSpec): number {
  return DOCK_WALL_Z + 0.3 + spec.rearOverhang;
}

/** Chain points of a truck parked flush against a dock (front axle first). */
export function dockedChain(spec: TruckSpec, dockX: number): Vec2[] {
  const pts: Vec2[] = [];
  let z = dockLeadZ(spec) + chain(spec);
  pts.push({ x: dockX, z });
  for (const l of spec.links) {
    z -= l;
    pts.push({ x: dockX, z });
  }
  return pts;
}

/** Chain points of a truck parked in a staging stall, heading north. */
export function stallChain(spec: TruckSpec, stall: number): Vec2[] {
  const x = STALL_XS[stall]!;
  let z = stallFrontZ(spec);
  const pts: Vec2[] = [{ x, z }];
  for (const l of spec.links) {
    z += l;
    pts.push({ x, z });
  }
  return pts;
}

/** Chain points for a truck spawning on the public road. */
export function roadSpawnChain(spec: TruckSpec, side: -1 | 1): Vec2[] {
  const x0 = side < 0 ? LANES.road.x0 : LANES.road.x1;
  const z = side < 0 ? LANES.road.east : LANES.road.west;
  const back = side < 0 ? -1 : 1; // trailing direction
  let x = x0;
  const pts: Vec2[] = [{ x, z }];
  for (const l of spec.links) {
    x += back * l;
    pts.push({ x, z });
  }
  return pts;
}

export function roadToGate(spec: TruckSpec, side: -1 | 1, from: Vec2): Vec2[] {
  const laneZ = side < 0 ? LANES.road.east : LANES.road.west;
  return filletPath([from, { x: LANES.spine.north, z: laneZ }, { x: LANES.spine.north, z: gateStopZ(spec) }], R);
}

export type Approach = 'west' | 'east';

function frontStop(spec: TruckSpec, dockX: number, approach: Approach): number {
  return approach === 'west' ? dockX - REVERSE_OFFSET - chain(spec) : dockX + REVERSE_OFFSET + chain(spec);
}

function approachValid(spec: TruckSpec, dockX: number, approach: Approach): boolean {
  const fx = frontStop(spec, dockX, approach);
  return fx >= LANE_MIN_X && fx <= LANE_MAX_X;
}

/** From the gate barrier (heading north) to the reverse start for a dock. */
export function gateToDock(spec: TruckSpec, from: Vec2, dockX: number): { path: Vec2[]; approach: Approach } {
  if (approachValid(spec, dockX, 'west')) {
    return {
      approach: 'west',
      path: filletPath(
        [from, { x: LANES.spine.north, z: LANES.dock.west }, { x: frontStop(spec, dockX, 'west'), z: LANES.dock.west }],
        R,
      ),
    };
  }
  // Long vehicles for the westernmost docks loop round the yard and approach heading east.
  return {
    approach: 'east',
    path: filletPath(
      [
        from,
        { x: LANES.spine.north, z: LANES.aisle.west },
        { x: LANES.connector.north, z: LANES.aisle.west },
        { x: LANES.connector.north, z: LANES.dock.east },
        { x: frontStop(spec, dockX, 'east'), z: LANES.dock.east },
      ],
      R,
    ),
  };
}

/** From a staging stall (heading north) to the reverse start for a dock. */
export function stallToDock(spec: TruckSpec, stall: number, from: Vec2, dockX: number): { path: Vec2[]; approach: Approach } {
  const sx = STALL_XS[stall]!;
  const west = frontStop(spec, dockX, 'west');
  const east = frontStop(spec, dockX, 'east');
  const westOk = approachValid(spec, dockX, 'west') && west <= sx - 9;
  const eastOk = approachValid(spec, dockX, 'east') && east >= sx + 9;
  const useWest = westOk && (!eastOk || Math.abs(sx - west) <= Math.abs(east - sx));
  if (useWest) {
    return {
      approach: 'west',
      path: filletPath([from, { x: sx, z: LANES.dock.west }, { x: west, z: LANES.dock.west }], 6),
    };
  }
  if (eastOk) {
    return {
      approach: 'east',
      path: filletPath([from, { x: sx, z: LANES.dock.east }, { x: east, z: LANES.dock.east }], 5),
    };
  }
  // Fallback: go round the ring (east along the dock lane, down the spine, west along
  // the staging aisle, up the connector) and approach heading east.
  return {
    approach: 'east',
    path: filletPath(
      [
        from,
        { x: sx, z: LANES.dock.east },
        { x: LANES.spine.south, z: LANES.dock.east },
        { x: LANES.spine.south, z: LANES.aisle.west },
        { x: LANES.connector.north, z: LANES.aisle.west },
        { x: LANES.connector.north, z: LANES.dock.east },
        { x: east, z: LANES.dock.east },
      ],
      R,
    ),
  };
}

/**
 * Reverse path for the rear axle: leaves along the truck's current backward
 * direction and curves into the dock door, finishing straight.
 */
export function reverseIntoDock(spec: TruckSpec, rear: Vec2, backward: Vec2, dockX: number): Vec2[] {
  const target = { x: dockX, z: dockLeadZ(spec) };
  const d = dist(rear, target);
  const b = norm(backward);
  const k1 = clamp(d * 0.3, 2.5, 6);
  const k2 = clamp(d * 0.45, 5, 9);
  const p1 = { x: rear.x + b.x * k1, z: rear.z + b.z * k1 };
  const p2 = { x: dockX, z: target.z + k2 };
  return bezier(rear, p1, p2, target, 26);
}

/** From the gate to a staging stall. */
export function gateToStall(spec: TruckSpec, from: Vec2, stall: number): Vec2[] {
  const sx = STALL_XS[stall]!;
  return filletPath(
    [from, { x: LANES.spine.north, z: LANES.aisle.west }, { x: sx, z: LANES.aisle.west }, { x: sx, z: stallFrontZ(spec) }],
    R,
  );
}

/** Pull forward off a dock and head for the exit barrier. */
export function dockToExitGate(spec: TruckSpec, from: Vec2): Vec2[] {
  return filletPath(
    [from, { x: from.x, z: LANES.dock.east }, { x: LANES.spine.south, z: LANES.dock.east }, { x: LANES.spine.south, z: exitStopZ(spec) }],
    6.5,
  );
}

/** Pull forward off a dock into a staging stall. */
export function dockToStall(spec: TruckSpec, from: Vec2, stall: number): Vec2[] {
  const sx = STALL_XS[stall]!;
  return filletPath(
    [
      from,
      { x: from.x, z: LANES.dock.east },
      { x: LANES.spine.south, z: LANES.dock.east },
      { x: LANES.spine.south, z: LANES.aisle.west },
      { x: sx, z: LANES.aisle.west },
      { x: sx, z: stallFrontZ(spec) },
    ],
    6.5,
  );
}

/** Leave a stall for the exit barrier. */
export function stallToExitGate(spec: TruckSpec, stall: number, from: Vec2): Vec2[] {
  const sx = STALL_XS[stall]!;
  return filletPath(
    [from, { x: sx, z: LANES.dock.east }, { x: LANES.spine.south, z: LANES.dock.east }, { x: LANES.spine.south, z: exitStopZ(spec) }],
    5,
  );
}

/** Turn round from the entry barrier: loop the yard and come back to the exit barrier. */
export function gateToExitGate(spec: TruckSpec, from: Vec2): Vec2[] {
  return filletPath(
    [
      from,
      { x: LANES.spine.north, z: LANES.dock.west },
      { x: LANES.connector.south, z: LANES.dock.west },
      { x: LANES.connector.south, z: LANES.aisle.east },
      { x: LANES.spine.south, z: LANES.aisle.east },
      { x: LANES.spine.south, z: exitStopZ(spec) },
    ],
    R,
  );
}

/** From the exit barrier onto the public road and off the map. */
export function exitToRoad(from: Vec2, side: -1 | 1): Vec2[] {
  const laneZ = side < 0 ? LANES.road.west : LANES.road.east;
  const endX = side < 0 ? LANES.road.x0 - 10 : LANES.road.x1 + 10;
  return filletPath([from, { x: LANES.spine.south, z: laneZ }, { x: endX, z: laneZ }], R);
}

export { STALL_XS };
