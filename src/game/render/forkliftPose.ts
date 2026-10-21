/**
 * How a forklift's mast stands, from the simulation's own state: tilted back a few degrees while it carries a load
 * (as a driver tilts the forks back to hold the pallet), level while it picks one up or sets one down, and level
 * with nothing on the forks. The fork height is the simulation's own (Forklift.fork); only the tilt is the renderer's.
 *
 * The tilt moves at a set rate in sim time (not real time), so a pause holds it where it is, and 8x speed moves it
 * eight times faster, as it does everything else; it is not saved. The pallet on the forks tilts with the mast
 * about the same pivot (layers/pallets.ts), so it never leaves the forks.
 */
import type { Forklift } from '../../types/game';

/** The mast's pivot (the foot of its uprights, in the forklift's frame: x forward, y up) and its tilt back with a load (radians). */
export const MAST = { x: 0.7, y: 0.24, back: 0.07 };
/** How fast the mast tilts (radians per sim second). */
const RATE = 0.18;

/** The tilt the mast is heading for: back while carrying, level while picking up, setting down, broken down or empty. */
export function mastTarget(f: Pick<Forklift, 'carried' | 'status'>): number {
  if (!f.carried || f.status === 'pickingUp' || f.status === 'droppingOff' || f.status === 'broken') return 0;
  return MAST.back;
}

/** Each forklift's mast tilt as drawn, eased towards its target in sim time (vehicles layer); read by the pallet layer. */
export class MastTilts {
  private tilt = new Map<string, { a: number; t: number }>();

  /** Move forklift `f`'s tilt towards its target by the sim time since it was last moved, and return it. */
  advance(f: Pick<Forklift, 'id' | 'carried' | 'status'>, simTime: number): number {
    const target = mastTarget(f);
    const cur = this.tilt.get(f.id);
    if (!cur) {
      this.tilt.set(f.id, { a: target, t: simTime });
      return target;
    }
    const dt = Math.max(0, simTime - cur.t);
    const step = RATE * dt;
    cur.a = Math.abs(target - cur.a) <= step ? target : cur.a + Math.sign(target - cur.a) * step;
    cur.t = simTime;
    return cur.a;
  }

  /** The tilt as last drawn (0 for a forklift not seen yet). */
  of(id: string): number {
    return this.tilt.get(id)?.a ?? 0;
  }

  /** Forget the forklifts no longer on the site. */
  keep(ids: Set<string>): void {
    for (const id of this.tilt.keys()) if (!ids.has(id)) this.tilt.delete(id);
  }

  clear(): void {
    this.tilt.clear();
  }
}

/** The renderer's mast tilts (one site on screen at a time). */
export const mastTilts = new MastTilts();

/**
 * Where a point on the forks ends up with the mast tilted by `tilt`: `along` metres ahead of the forklift's middle and
 * `up` metres above the floor before the tilt; the same ahead and up after it.
 */
export function tiltedForkPoint(along: number, up: number, tilt: number): { along: number; up: number } {
  const dx = along - MAST.x;
  const dy = up - MAST.y;
  const c = Math.cos(tilt);
  const s = Math.sin(tilt);
  return { along: MAST.x + dx * c - dy * s, up: MAST.y + dx * s + dy * c };
}
