/**
 * What a dock door's machinery shows, from the simulation's own state and nothing else: the leveller in the floor
 * inside the door (its deck, and the lip that swings out onto a trailer's floor), the shelter's curtains round the
 * opening, and the loading-bay lamp on its swing arm. A pure mapping, read every frame by the warehouse layer
 * (layers/warehouse.ts): no state of its own, no clock, nothing saved, so a pause holds the picture exactly and the
 * same sim state at 1x or 8x draws the same pose.
 *
 *  - No truck, or one on its way (the dock reserved): the leveller lies flat with its lip hanging in its keepers
 *    under the dock edge, the curtains hang free, the lamp is folded against the wall and dark.
 *  - A trailer reversing in: the curtains give as its rear comes into the shelter (from its real position).
 *  - Docked (being loaded, unloaded or held at the door): as the door rolls up (the dock's own door state), the deck
 *    lifts a little, the lip swings out onto the trailer's floor and the deck settles back level; the lamp swings
 *    out over the threshold and lights once the door is up. The trailer's floor can be above the warehouse floor or
 *    below it (a van's is 35 cm down): the lip slopes to it, and the deck stays level, so a forklift on it never
 *    rides above or through it.
 *  - Pulling away: the lip drops back into its keepers as soon as the trailer's rear leaves the bumpers (no bridge
 *    left over the gap), and the lamp folds back with the closing door.
 *  - Shut for a fault: with no truck, everything stowed and dark, as for a free door; the bollard's red signal says
 *    why (no colour of its own here). A truck held at a faulty door keeps the lip on its floor (it is still there),
 *    but the lamp stays dark: a door out of order shows no work under way.
 *
 * The simulation has no separate phase for the lip or the lamp: both follow the door, which opens only for a docked
 * truck and closes once it has gone, so nothing here can show a door at work that is not.
 */
import type { Dock, Truck, TruckKind } from '../../types/game';
import { FLOOR_Y } from '../layout/siteLayout';
import { LOAD_SPACE } from './models/vehicles';

/** The leveller, the shelter and the lamp's dimensions (m), shared with the geometry that draws them. */
export const DOCK_GEAR = {
  /** The deck, in its pit just inside the door, hinged at its back edge (DOCK_WALL_Z - deck.d). */
  deck: { w: 2.2, d: 2.0, t: 0.06 },
  /** The lip along the deck's front edge: hanging straight down when stowed. */
  lip: { w: 2.0, l: 0.55, t: 0.035 },
  /** How high the deck's front edge lifts while the lip swings out (m). */
  lift: 0.14,
  /** The shelter's front face, this far out from the wall; a docked trailer's rear stands `docked` out from it. */
  shelter: { front: 0.85, docked: 0.3 },
  /** The lamp's post, west of the door just inside the wall, and its arm. */
  lamp: { dx: -2.12, dz: -0.28, postH: 2.0, arm: 0.95, parked: Math.PI * 0.94, out: Math.PI * 0.18 },
};

export type DockPhase = 'clear' | 'expected' | 'reversing' | 'docked' | 'departing' | 'fault' | 'fitting';

export interface DockPose {
  phase: DockPhase;
  /** The lip: 0 hanging in its keepers, 1 out and resting on the trailer's floor. */
  lip: number;
  /** Where the lip's tip comes to rest, below (-) or above (+) the warehouse floor: the trailer's floor (m). */
  lipDrop: number;
  /** How far the deck's front edge stands above the floor (m): a lift while the lip moves, level otherwise. */
  deck: number;
  /** The curtains: 0 hanging free, 1 pressed against a trailer backed up to the bumpers. */
  seal: number;
  /** The trailer in the shelter (its half-width and roof height), pressing the curtains; null with none. */
  trailer: { halfWidth: number; roof: number } | null;
  /** The lamp's arm: 0 folded against the wall, 1 swung out over the threshold. */
  lamp: number;
  /** The lamp is lit (out, with the door up). */
  lampLit: boolean;
}

const smooth = (a: number, b: number, x: number): number => {
  const t = Math.min(1, Math.max(0, (x - a) / (b - a)));
  return t * t * (3 - 2 * t);
};

const STOWED: Omit<DockPose, 'phase'> = { lip: 0, lipDrop: 0, deck: 0, seal: 0, trailer: null, lamp: 0, lampLit: false };

/** The trailer's floor and roof for a kind of truck, and its half-width (from the models). */
function body(kind: TruckKind, width: number): { bed: number; roof: number; halfWidth: number } {
  const ls = LOAD_SPACE[kind];
  return { bed: ls.bed, roof: ls.roof, halfWidth: width / 2 };
}

/**
 * The machinery's pose for a dock and the truck at it (the dock's own, or the one pulling out of it), given how far
 * that truck's rear stands out from where a docked trailer's rear stands (`rearGap`, m: 0 docked, more as it pulls
 * away or before it has backed in; null if its rear is not lined up with this door at all) and its width.
 */
export function dockPose(dock: Pick<Dock, 'id' | 'status' | 'door' | 'conveyor' | 'truckId'>, truck: Pick<Truck, 'id' | 'kind' | 'status' | 'assignedDock'> | undefined, rearGap: number | null, width = 2.5): DockPose {
  const fault = dock.status === 'offline';
  if (!truck) return { phase: fault ? 'fault' : dock.conveyor === 'fitting' ? 'fitting' : 'clear', ...STOWED };
  const b = body(truck.kind, width);
  const reach = DOCK_GEAR.shelter.front - DOCK_GEAR.shelter.docked;
  const inShelter = rearGap !== null && rearGap < reach;
  const seal = inShelter ? Math.min(1, Math.max(0, 1 - rearGap / reach)) : 0;
  const trailer = inShelter ? { halfWidth: b.halfWidth, roof: b.roof } : null;
  const lipDrop = b.bed - FLOOR_Y;
  const atBumpers = rearGap !== null && rearGap <= 0.03;
  const docked = truck.assignedDock === dock.id && dock.truckId === truck.id && (truck.status === 'loading' || truck.status === 'unloading' || truck.status === 'waiting');
  const open = Math.min(1, Math.max(0, dock.door));
  if (docked) {
    const lip = atBumpers ? smooth(0.55, 0.9, open) : 0;
    // the deck lifts while the lip swings out and settles back level once it rests on the trailer's floor
    const deck = DOCK_GEAR.lift * Math.sin(Math.PI * smooth(0.35, 0.95, open));
    const lamp = smooth(0.6, 1, open);
    return { phase: fault ? 'fault' : 'docked', lip, lipDrop, deck, seal, trailer, lamp, lampLit: !fault && lamp > 0.98 };
  }
  if (truck.status === 'leaving' || truck.status === 'inTransit' || truck.status === 'completed') {
    // pulling out: the lip drops the moment the trailer's rear leaves the bumpers; the deck lifts to let it fold
    // and settles as the door comes down; the lamp folds back with the door
    const lip = atBumpers ? smooth(0.85, 1, open) : 0;
    const deck = DOCK_GEAR.lift * Math.sin(Math.PI * smooth(0.4, 0.98, open));
    const lamp = smooth(0.6, 1, open);
    return { phase: 'departing', lip, lipDrop, deck, seal, trailer, lamp, lampLit: false };
  }
  return { phase: truck.status === 'docking' ? 'reversing' : fault ? 'fault' : 'expected', ...STOWED, seal, trailer };
}

/**
 * How far a truck's rear stands out from a docked trailer's rear at door `dockX` (m), from its chain points (front
 * axle first; the last is its rear axle) and the overhang behind that axle; null when the rear is not lined up with
 * the door (more than half a metre off its middle, or facing away from the wall).
 */
export function rearGapAt(pts: readonly { x: number; z: number }[], rearOverhang: number, dockX: number, dockWallZ: number, dir: 1 | -1 = 1): number | null {
  const n = pts.length;
  if (n < 2) return null;
  const a = pts[n - 1]!;
  const b = pts[n - 2]!;
  const len = Math.hypot(a.x - b.x, a.z - b.z) || 1;
  // the rear axle, and on from it away from the axle ahead, by the overhang: the rear's middle
  const rx = a.x + ((a.x - b.x) / len) * rearOverhang;
  const rz = a.z + ((a.z - b.z) / len) * rearOverhang;
  // (`dir` says which way the yard lies from the wall: +1 south of it, -1 north of it, the hub's inbound doors)
  if (Math.abs(rx - dockX) > 0.5 || (dir * (a.z - b.z)) / len > -0.7) return null;
  return Math.max(0, dir * (rz - dockWallZ) - DOCK_GEAR.shelter.docked);
}
