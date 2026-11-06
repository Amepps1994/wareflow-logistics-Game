/**
 * Yard routes for trucks. Every builder returns the polyline followed by the
 * truck's lead point: the front axle when driving forward, the rear axle when
 * reversing onto a dock. Traffic keeps to the right; lanes are axis aligned,
 * so routes are written as corner lists and rounded with fillets.
 *
 * The docks in the south wall are reached from the dock lane in front of them
 * (`dir` +1: the yard lies at greater z). The parcel hub's inbound doors are in
 * the north wall (`dir` -1): trucks drive west along the dock lane, north up
 * the connector lane round the west end of the building and east along the
 * north dock lane, reverse in from it, and leave the same way round.
 */
import type { Vec2 } from '../../types/game';
import { bezier, clamp, dist, filletPath, norm } from '../../utils/math';
import type { TruckSpec } from '../config/vehicles';
import { DOCK_WALL_Z, HUB, LANES, STALL_XS, STALL_Z } from './siteLayout';

const R = 7.5;
/** How far past the dock centre the rear axle stops before reversing. */
const REVERSE_OFFSET = 4.5;
const LANE_MIN_X = LANES.dock.x0 + 2;
const LANE_MAX_X = LANES.dock.x1 - 2;
/** The north dock lane's room for a reverse start. */
const NORTH_MIN_X = HUB.northLane.x0 + 2;
const NORTH_MAX_X = HUB.northLane.x1 - 2;

/** Which side of the building a door's yard lies: +1 the south wall's (the yard), -1 the north wall's (the hub's north yard). */
export type YardDir = 1 | -1;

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

/** Rear axle target when docked: just off the wall, on the yard's side of it. */
export function dockLeadZ(spec: TruckSpec, dir: YardDir = 1): number {
  return dir > 0 ? DOCK_WALL_Z + 0.3 + spec.rearOverhang : HUB.building.z0 - 0.3 - spec.rearOverhang;
}

/** Chain points of a truck parked flush against a dock (front axle first). */
export function dockedChain(spec: TruckSpec, dockX: number, dir: YardDir = 1): Vec2[] {
  const pts: Vec2[] = [];
  let z = dockLeadZ(spec, dir) + dir * chain(spec);
  pts.push({ x: dockX, z });
  for (const l of spec.links) {
    z -= dir * l;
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

function approachValid(spec: TruckSpec, dockX: number, approach: Approach, dir: YardDir = 1): boolean {
  const fx = frontStop(spec, dockX, approach);
  return dir > 0 ? fx >= LANE_MIN_X && fx <= LANE_MAX_X : fx >= NORTH_MIN_X && fx <= NORTH_MAX_X;
}

/**
 * The way round to the north yard from the dock lane's westbound lane: north up the connector and east along the
 * north dock lane (its eastbound lane, nearer the building), to the reverse start east of the door.
 */
function northApproach(spec: TruckSpec, dockX: number): Vec2[] {
  return [
    { x: LANES.connector.north, z: LANES.dock.west },
    { x: LANES.connector.north, z: HUB.northLane.east },
    { x: frontStop(spec, dockX, 'east'), z: HUB.northLane.east },
  ];
}

/** The way back from the north yard: west along the north dock lane, south down the connector, east along the dock lane to the spine. */
function northReturn(): Vec2[] {
  return [
    { x: LANES.connector.south, z: HUB.northLane.west },
    { x: LANES.connector.south, z: LANES.dock.east },
    { x: LANES.spine.south, z: LANES.dock.east },
  ];
}

/** From the gate barrier (heading north) to the reverse start for a dock. */
export function gateToDock(spec: TruckSpec, from: Vec2, dockX: number, dir: YardDir = 1): { path: Vec2[]; approach: Approach } {
  if (dir < 0) {
    // an inbound door in the north wall: round the west end of the building to the north yard
    return { approach: 'east', path: filletPath([from, { x: LANES.spine.north, z: LANES.dock.west }, ...northApproach(spec, dockX)], R) };
  }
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
export function stallToDock(spec: TruckSpec, stall: number, from: Vec2, dockX: number, dir: YardDir = 1): { path: Vec2[]; approach: Approach } {
  const sx = STALL_XS[stall]!;
  if (dir < 0) {
    // north up to the dock lane, west along it and round to the north yard
    return { approach: 'east', path: filletPath([from, { x: sx, z: LANES.dock.west }, ...northApproach(spec, dockX)], R) };
  }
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
export function reverseIntoDock(spec: TruckSpec, rear: Vec2, backward: Vec2, dockX: number, dir: YardDir = 1): Vec2[] {
  const target = { x: dockX, z: dockLeadZ(spec, dir) };
  const d = dist(rear, target);
  const b = norm(backward);
  const k1 = clamp(d * 0.3, 2.5, 6);
  const k2 = clamp(d * 0.45, 5, 9);
  const p1 = { x: rear.x + b.x * k1, z: rear.z + b.z * k1 };
  const p2 = { x: dockX, z: target.z + dir * k2 };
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
export function dockToExitGate(spec: TruckSpec, from: Vec2, dir: YardDir = 1): Vec2[] {
  if (dir < 0) {
    // off a north door: onto the north dock lane heading west, round the west end and along the dock lane to the spine
    return filletPath([from, { x: from.x, z: HUB.northLane.west }, ...northReturn(), { x: LANES.spine.south, z: exitStopZ(spec) }], 6.5);
  }
  return filletPath(
    [from, { x: from.x, z: LANES.dock.east }, { x: LANES.spine.south, z: LANES.dock.east }, { x: LANES.spine.south, z: exitStopZ(spec) }],
    6.5,
  );
}

/** Pull forward off a dock into a staging stall. */
export function dockToStall(spec: TruckSpec, from: Vec2, stall: number, dir: YardDir = 1): Vec2[] {
  const sx = STALL_XS[stall]!;
  if (dir < 0) {
    return filletPath(
      [from, { x: from.x, z: HUB.northLane.west }, ...northReturn(), { x: LANES.spine.south, z: LANES.aisle.west }, { x: sx, z: LANES.aisle.west }, { x: sx, z: stallFrontZ(spec) }],
      6.5,
    );
  }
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
