/**
 * Overtaking on the cross aisle.
 *
 * A forklift standing still in a lane of the cross aisle (queueing for a dock
 * or an aisle of its own, broken down, without a driver, or idle) used to hold
 * up everyone behind it until they gave up and drove through it. Now the one
 * behind pulls out into the oncoming lane, drives past and pulls back in, the
 * way drivers do: only when the oncoming lane is clear well ahead, nobody is
 * about to come out of a side lane into it, and every junction box on the way
 * can be had (taken for the whole pass, so traffic turning there waits).
 */
import type { Forklift, Vec2 } from '../../types/game';
import { FORKLIFT } from '../config/balance';
import { INTERIOR } from '../layout/siteLayout';
import type { SimContext } from '../simulation/context';
import { boxBlocker, bodyReach, passages, takeBoxes } from './junctions';
import { crewed } from './staffSystem';

/** Sideways distance over which a forklift changes lane (it drives at most about 40° off the aisle). */
const LANE_CHANGE = 2.0;
/** Most forklifts passed in one go. */
const MAX_LINE = 3;

/** Which lane of the cross aisle a point is in: +1 the eastbound lane (nearer the docks), -1 the westbound one, 0 neither. */
function laneAt(p: Vec2): number {
  const dz = p.z - INTERIOR.crossZ;
  if (Math.abs(Math.abs(dz) - FORKLIFT.laneOffset) > 0.35) return 0;
  return dz > 0 ? 1 : -1;
}

/** The lane a forklift is lined up in (see laneAt). */
function laneOf(f: Forklift): number {
  return laneAt(f);
}

/**
 * Will this forklift stay where it is for a while (so passing it is worth it)? Queueing for a
 * lane, broken down, without a driver, idle, holding a pallet for orders, or itself held up.
 */
function staysPut(ctx: SimContext, o: Forklift): boolean {
  if (o.speed > 0.05) return false;
  if (o.brokenUntil > ctx.s.time || !crewed(ctx.s, o) || !o.steps.length) return true;
  const op = o.steps[o.stepIndex]?.op;
  return op === 'acquire' || op === 'hold' || (op === 'drive' && o.blockedFor > 0.8);
}

/** The x-extent of a forklift's body along the aisle in direction `dir`: [rearmost, foremost] in dir·x. */
function extent(o: Forklift, dir: number): [number, number] {
  const { front, rear } = bodyReach(o);
  const c = Math.cos(o.heading);
  const a = (o.x + c * front) * dir;
  const b = (o.x - c * rear) * dir;
  const w = Math.abs(Math.sin(o.heading)) * 0.6;
  return [Math.min(a, b) - w, Math.max(a, b) + w];
}

/**
 * Try to pass `o` (and any forklifts standing close in front of it in the same lane). On success
 * the forklift's current drive is replaced by the pass and the junction boxes on it are taken.
 * `path` is the current drive's path and `i` the index of the point it is heading for.
 */
export function tryOvertake(ctx: SimContext, f: Forklift, path: Vec2[], i: number, o: Forklift, all: Forklift[]): boolean {
  const { s, L } = ctx;
  // the lane its route runs along from here (it may still be turning into it, coming out of a side lane)
  const next = path[i];
  const after = path[i + 1];
  if (!next) return false;
  const lane = laneAt(next) && after && laneAt(after) === laneAt(next) && Math.abs(after.z - next.z) < 0.3 ? laneAt(next) : laneOf(f) && laneAt(next) === laneOf(f) ? laneOf(f) : 0;
  if (!lane || laneOf(o) !== lane) return false;
  const dir = lane; // the eastbound lane is the one nearer the docks
  if (Math.cos(f.heading) * dir < 0.3 || (o.x - f.x) * dir < 0.3) return false;
  if (!staysPut(ctx, o)) return false;
  const zOwn = INTERIOR.crossZ + lane * FORKLIFT.laneOffset;
  const zOpp = INTERIOR.crossZ - lane * FORKLIFT.laneOffset;
  const fu = f.x * dir;

  // the line of forklifts standing in front
  const line = [o];
  let far = extent(o, dir)[1];
  for (let added = true; added && line.length < MAX_LINE; ) {
    added = false;
    for (const g of all) {
      if (g === f || line.includes(g) || laneOf(g) !== lane) continue;
      const [rear, front] = extent(g, dir);
      if (rear < far - 0.2 || rear > far + FORKLIFT.followGap + 0.8) continue;
      if (!staysPut(ctx, g)) return false; // one moving off just ahead: follow it instead
      line.push(g);
      far = Math.max(far, front);
      added = true;
    }
  }
  if (far - fu > 16) return false;

  const uOut = fu + LANE_CHANGE;
  const uBack = Math.max(far + 0.8, uOut + 0.3);
  // the planned route from here: how far it carries on along this lane, and where it turns off
  const rest = path.slice(i);
  let j = 0;
  while (j < rest.length && Math.abs(rest[j]!.z - zOwn) < 0.3 && rest[j]!.x * dir >= fu - 0.6) j++;
  const lastInLane = j > 0 ? rest[j - 1]! : null;
  if (!lastInLane) return false;
  let tail: Vec2[];
  let uEnd: number;
  if (lastInLane.x * dir >= uBack + LANE_CHANGE + 0.3) {
    // pull back in past the line, then on as planned
    uEnd = uBack + LANE_CHANGE;
    tail = [{ x: uEnd * dir, z: zOwn }, ...rest.slice(0, j).filter((p) => p.x * dir > uEnd + 0.05), ...rest.slice(j)];
  } else if (j < rest.length && lastInLane.x * dir >= uBack + 0.3) {
    // its turn off the aisle comes right after the line: it turns in from the oncoming lane
    uEnd = lastInLane.x * dir;
    tail = [{ x: lastInLane.x, z: zOpp }, ...rest.slice(j)];
  } else return false;
  const pass: Vec2[] = [{ x: f.x, z: f.z }, { x: uOut * dir, z: zOpp }, { x: uBack * dir, z: zOpp }, ...tail];

  // the oncoming lane: clear along the pass, nobody coming the other way in time to meet it, and
  // nobody about to come out of a side lane onto it
  const reach = (uEnd - fu) * 1.2 + 8;
  for (const g of all) {
    if (g === f || line.includes(g)) continue;
    const gu = g.x * dir;
    const dz = g.z - INTERIOR.crossZ;
    if (Math.abs(g.z - zOpp) < 1.3 && gu > fu - 1.5 && gu < uEnd + 2) return false;
    if (Math.abs(g.z - zOpp) < 0.6 && gu >= uEnd + 2 && gu < uEnd + reach && !(Math.cos(g.heading) * dir > 0.5 && g.speed > 0.3)) return false;
    if (Math.abs(dz) > 1.3 && Math.abs(dz) < 6 && gu > fu - 2 && gu < uEnd + 6 && g.steps[g.stepIndex]?.op === 'drive' && g.speed > 0.05 && Math.sin(g.heading) * Math.sign(-dz) > 0.5) return false;
  }
  // every junction box on the way, taken now for the whole pass
  let len = 0;
  for (let k = 1; k < pass.length; k++) len += Math.hypot(pass[k]!.x - pass[k - 1]!.x, pass[k]!.z - pass[k - 1]!.z);
  const along = Math.min(len, uEnd - fu + 0.5);
  const boxes = passages(L, pass, along).filter((p) => p.dIn <= along);
  if (boxes.length && boxBlocker(s, f, boxes, pass)) return false;
  takeBoxes(s, f, boxes);
  f.steps = [...f.steps];
  f.steps[f.stepIndex] = { op: 'drive', path: pass };
  f.stepProgress = 1;
  f.blockedFor = 0;
  f.blockedBy = null;
  return true;
}
