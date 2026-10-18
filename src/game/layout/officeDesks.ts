/**
 * The site office block (render/layers/site.ts draws it) and the rooms of
 * its ground floor, laid out the way a parcel hub's or a distribution
 * centre's site office is: a reception by the door with visitor chairs, a
 * corridor up the middle, open-plan desk pods either side of it, the
 * operations manager's glass-walled office in the corner looking out over
 * the yard, the IT room with its server racks, a meeting room with a
 * whiteboard, and a kitchenette. Office staff walk in through the door,
 * along the corridor to their own desk (StaffMember.post.slot) and sit at it
 * for the day; the desks are filled in order as the office level allows
 * (config/office officeDesks), each role preferring the room that is its own.
 *
 * Coordinates are world metres (x east, z south); the block's door is on its
 * south face, by the staff car park, and the warehouse lies to its west.
 */
import type { OfficeRole, Vec2 } from '../../types/game';

/** The office block's footprint and height; its ground floor is at y = floorY, the first floor at upperY. */
export const OFFICE_BLOCK = { x0: 33, x1: 45, z0: 4, z1: 22, height: 7.2, floorY: 0.2, upperY: 3.4 };

/** The corridor up the middle of the ground floor, from the reception to the north rooms. */
export const OFFICE_CORRIDOR = { x: 38.7, z0: 6.4, z1: 20.4 };

/** Just inside the door, where a walk in or out of the block starts. */
export const OFFICE_DOOR_IN: Vec2 = { x: 36.5, z: 21.3 };

/** The rooms of the ground floor (x0..x1, z0..z1), for the partitions and the furniture. */
export const OFFICE_ROOMS = {
  /** The lobby by the door: reception counter, visitor chairs. */
  reception: { x0: 33.25, x1: 38.0, z0: 18.6, z1: 21.75 },
  /** The operations manager's office, in the north-west corner, its window on the yard. */
  manager: { x0: 33.25, x1: 37.9, z0: 4.25, z1: 8.6 },
  /** The IT room, north-east: server racks and the technicians' desk. */
  it: { x0: 39.6, x1: 44.75, z0: 4.25, z1: 8.6 },
  /** The meeting room, east of the corridor. */
  meeting: { x0: 40.4, x1: 44.75, z0: 9.2, z1: 13.4 },
  /** The kitchenette, south-east by the reception. */
  kitchen: { x0: 40.4, x1: 44.75, z0: 18.6, z1: 21.75 },
};

export interface OfficeDesk extends Vec2 {
  /** The way the person at it faces: their screen is in front of them. */
  heading: number;
  /** The room it stands in: a pod of the open plan, the manager's office or the IT room. */
  room: 'pod' | 'manager' | 'it';
  /** The role the desk is meant for (a pod desk suits any office role). */
  role?: OfficeRole;
}

const E = 0;
const S = Math.PI / 2;
const W = Math.PI;

/**
 * The desks in the order they are filled as the office grows: the pod by the reception (the corner the first level
 * rents), the rest of that pod, then the manager's office, the IT room and the east pod. Facing pairs share a
 * divider; people face east or west in the pods.
 */
export const OFFICE_DESKS: OfficeDesk[] = [
  { x: 34.4, z: 17.0, heading: E, room: 'pod' },
  { x: 36.9, z: 17.0, heading: W, room: 'pod' },
  { x: 34.4, z: 15.2, heading: E, room: 'pod' },
  { x: 36.9, z: 15.2, heading: W, room: 'pod' },
  { x: 35.0, z: 6.5, heading: S, room: 'manager', role: 'manager' },
  { x: 43.2, z: 6.8, heading: W, room: 'it', role: 'it' },
  { x: 41.1, z: 16.2, heading: E, room: 'pod' },
];

/** The desk a slot stands for (slots past the last desk share them, which the office levels never need). */
export function officeDesk(slot: number): OfficeDesk {
  return OFFICE_DESKS[((slot % OFFICE_DESKS.length) + OFFICE_DESKS.length) % OFFICE_DESKS.length]!;
}

/**
 * The desk someone in `role` takes among the `desks` the office has, given the slots already `taken`: the room that
 * is the role's own when the office has reached it, else the first free pod desk, else any free one; -1 with none.
 */
export function pickDesk(role: OfficeRole, desks: number, taken: ReadonlySet<number>): number {
  const n = Math.min(desks, OFFICE_DESKS.length);
  const free = (i: number) => i < n && !taken.has(i);
  const own = OFFICE_DESKS.findIndex((d) => d.role === role);
  if (own >= 0 && free(own)) return own;
  for (let i = 0; i < n; i++) if (free(i) && OFFICE_DESKS[i]!.room === 'pod') return i;
  for (let i = 0; i < n; i++) if (free(i)) return i;
  return -1;
}

/**
 * The way from just inside the door to a desk: up the corridor to the desk's row, then across to it (the manager's
 * office and the IT room open off the corridor's north end). Reversed, it is the way out.
 */
export function deskRoute(desk: OfficeDesk): Vec2[] {
  const c = OFFICE_CORRIDOR;
  const out: Vec2[] = [{ x: c.x, z: c.z1 }];
  if (desk.room === 'pod') {
    out.push({ x: c.x, z: desk.z });
    out.push({ x: desk.x, z: desk.z });
  } else {
    out.push({ x: c.x, z: c.z0 });
    out.push({ x: desk.room === 'manager' ? OFFICE_ROOMS.manager.x1 - 0.5 : OFFICE_ROOMS.it.x0 + 0.5, z: desk.z });
    out.push({ x: desk.x, z: desk.z });
  }
  return out;
}

/** Is a point inside the office block (on its ground floor)? */
export function inOfficeBlock(p: Vec2): boolean {
  const b = OFFICE_BLOCK;
  return p.x > b.x0 && p.x < b.x1 && p.z > b.z0 && p.z < b.z1;
}
