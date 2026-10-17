/**
 * The office block (render/layers/site.ts draws it) and its desks: an open-plan ground floor where the office staff
 * work at their desks, seen through its windows and, with the cutaway, from above. The desks are filled in this order
 * as people come in (the first two are the corner by the door that the first office level rents); each person keeps
 * theirs for the day (StaffMember.post.slot).
 */
import type { Vec2 } from '../../types/game';

/** The office block's footprint (x east, z south) and height; its ground floor is at y = OFFICE_BLOCK.floorY. */
export const OFFICE_BLOCK = { x0: 33, x1: 45, z0: 4, z1: 22, height: 7.2, floorY: 0.2, upperY: 3.4 };

export interface OfficeDesk extends Vec2 {
  /** The way the person at it faces: their screen is in front of them. */
  heading: number;
}

/** Where each desk's chair is; people face west, their screens towards the door side of the room. */
export const OFFICE_DESKS: OfficeDesk[] = [
  { x: 36.6, z: 19.4, heading: Math.PI },
  { x: 36.6, z: 17.4, heading: Math.PI },
  { x: 40.4, z: 19.4, heading: Math.PI },
  { x: 40.4, z: 17.4, heading: Math.PI },
  { x: 36.6, z: 13.2, heading: Math.PI },
  { x: 40.4, z: 13.2, heading: Math.PI },
  { x: 36.6, z: 11.2, heading: Math.PI },
];

/** The desk a slot stands for (slots past the last desk share them, which the office levels never need). */
export function officeDesk(slot: number): OfficeDesk {
  return OFFICE_DESKS[((slot % OFFICE_DESKS.length) + OFFICE_DESKS.length) % OFFICE_DESKS.length]!;
}
