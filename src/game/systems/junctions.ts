/**
 * Junction boxes: right of way where the side lanes meet the cross aisle.
 *
 * A forklift turning into or out of a dock lane, rack aisle, the charging
 * lane or the cold room sweeps across both lanes of the cross aisle, and
 * forklifts driving along the aisle used to meet it there from the side,
 * each waiting for the other, until one drove through the other. Now every
 * junction (lanes whose mouths touch share one) is a box with two cells, one
 * per lane of the cross aisle: north (westbound, the rack side) and south
 * (eastbound, the dock side). A forklift is given the cells its route uses
 * before its body reaches the box, and lets go of the box once its body is
 * out again. Forklifts driving straight along the same lane in the same
 * direction share a cell (they simply follow one another); any other two
 * moves that use a cell (a turn takes both, and so does an overtake in the
 * oncoming lane) take turns, first come first served.
 *
 * A forklift that cannot have the box, or would have to stop inside it
 * because the way beyond is blocked, stops short of it. So nobody stands in a
 * junction waiting, and a forklift coming out of a lane always has room to.
 */
import type { Forklift, GameState, JunctionHold, Vec2 } from '../../types/game';
import { FORKLIFT } from '../config/balance';
import { INTERIOR, type SiteLayout } from '../layout/siteLayout';
import { mouths } from '../pathfinding/navGraph';

export const CELL_NORTH = 1;
export const CELL_SOUTH = 2;
export const CELL_BOTH = 3;

/** How far a box reaches either side of the cross aisle's centre line: both lanes, and a body's half-width. */
export const BOX_DEPTH = FORKLIFT.laneOffset + 0.6;
/** Half the width of a forklift's body, for overlap tests. */
const HALF_WIDTH = 0.55;
/** Deceleration used to stop short of a box (m/s²), as for the end of a route. */
const BRAKE = 2.4;
/** How much route ahead a driving forklift checks for boxes (forkliftSystem passes this much). */
export const GATE_SIGHT = 22;

/** For the traffic check: why each forklift last stopped short of a box. */
export const gateNotes = new WeakMap<Forklift, string>();

export interface JunctionBox {
  id: string;
  x0: number;
  x1: number;
}

const boxCache = new WeakMap<SiteLayout, JunctionBox[]>();

/** The junction boxes of a layout, west to east (lane mouths closer than a body's width share one). */
export function junctionBoxes(L: SiteLayout): JunctionBox[] {
  let out = boxCache.get(L);
  if (out) return out;
  out = [];
  for (const m of mouths(L)) {
    const x0 = m.x - FORKLIFT.mouthHalf;
    const x1 = m.x + FORKLIFT.mouthHalf;
    const last = out[out.length - 1];
    if (last && x0 <= last.x1 + 0.3) {
      last.x1 = Math.max(last.x1, x1);
      continue;
    }
    out.push({ id: `J${m.x.toFixed(1)}`, x0, x1 });
  }
  boxCache.set(L, out);
  return out;
}

function boxById(L: SiteLayout, id: string): JunctionBox | undefined {
  return junctionBoxes(L).find((b) => b.id === id);
}

function inside(b: JunctionBox, x: number, z: number): boolean {
  return x >= b.x0 && x <= b.x1 && Math.abs(z - INTERIOR.crossZ) <= BOX_DEPTH;
}

/** How far a forklift's body reaches ahead of its position (forks, and any load) and behind it (counterweight). */
export function bodyReach(f: Forklift): { front: number; rear: number } {
  return { front: f.carried ? FORKLIFT.bodyFront : FORKLIFT.bodyFront - 0.5, rear: FORKLIFT.bodyRear };
}

/** Does any part of the forklift's body overlap the box (oriented body against the box, separating axes)? */
export function bodyInBox(f: Forklift, b: JunctionBox): boolean {
  const { front, rear } = bodyReach(f);
  const c = Math.cos(f.heading);
  const sn = Math.sin(f.heading);
  const corners = [
    [front, HALF_WIDTH],
    [front, -HALF_WIDTH],
    [-rear, -HALF_WIDTH],
    [-rear, HALF_WIDTH],
  ].map(([a, w]) => ({ x: f.x + c * a! - sn * w!, z: f.z + sn * a! + c * w! }));
  const z0 = INTERIOR.crossZ - BOX_DEPTH;
  const z1 = INTERIOR.crossZ + BOX_DEPTH;
  if (Math.max(...corners.map((p) => p.x)) <= b.x0 || Math.min(...corners.map((p) => p.x)) >= b.x1) return false;
  if (Math.max(...corners.map((p) => p.z)) <= z0 || Math.min(...corners.map((p) => p.z)) >= z1) return false;
  // the body's own axes: along it (rear to front) and across it
  const rect = [
    { x: b.x0, z: z0 },
    { x: b.x1, z: z0 },
    { x: b.x1, z: z1 },
    { x: b.x0, z: z1 },
  ];
  const along = rect.map((p) => (p.x - f.x) * c + (p.z - f.z) * sn);
  if (Math.max(...along) <= -rear || Math.min(...along) >= front) return false;
  const across = rect.map((p) => -(p.x - f.x) * sn + (p.z - f.z) * c);
  if (Math.max(...across) <= -HALF_WIDTH || Math.min(...across) >= HALF_WIDTH) return false;
  return true;
}

/** The cells a standing forklift's body takes up: its lane, or both when it is not lined up with the aisle. */
function cellsTaken(f: Forklift): number {
  if (Math.abs(Math.cos(f.heading)) < 0.9) return CELL_BOTH;
  const dz = f.z - INTERIOR.crossZ;
  return dz < -0.3 ? CELL_NORTH : dz > 0.3 ? CELL_SOUTH : CELL_BOTH;
}

/** One junction box on a stretch of route: the cells it needs and where the centre enters and leaves it. */
export interface Passage {
  box: JunctionBox;
  cells: number;
  /** +1/-1: straight along one lane eastwards/westwards; 0: a turn (both cells). */
  dir: number;
  /** Arc length where the forklift's centre enters / leaves the box (Infinity: the route ends inside it). */
  dIn: number;
  dOut: number;
}

/** Point at arc length `d` along a polyline. */
export function pointAlong(path: Vec2[], d: number): Vec2 {
  let acc = 0;
  for (let k = 1; k < path.length; k++) {
    const a = path[k - 1]!;
    const b = path[k]!;
    const len = Math.hypot(b.x - a.x, b.z - a.z);
    if (acc + len >= d) {
      const t = len > 1e-9 ? (d - acc) / len : 0;
      return { x: a.x + (b.x - a.x) * t, z: a.z + (b.z - a.z) * t };
    }
    acc += len;
  }
  return path[path.length - 1]!;
}

/** The junction boxes a route passes through within `maxLen`, in order. */
export function passages(L: SiteLayout, path: Vec2[], maxLen: number): Passage[] {
  const boxes = junctionBoxes(L);
  const out: Passage[] = [];
  if (!boxes.length || path.length < 2) return out;
  let run: { box: JunctionBox; dIn: number; zMin: number; zMax: number; cells: number; east: boolean; west: boolean; across: boolean } | null = null;
  const close = (dOut: number) => {
    const r = run!;
    // straight along one lane: no sideways movement inside the box, however short the stretch
    const straight = dOut !== Infinity && r.zMax - r.zMin < 0.4 && !r.across && r.east !== r.west && (r.cells === CELL_NORTH || r.cells === CELL_SOUTH);
    out.push({ box: r.box, cells: straight ? r.cells : CELL_BOTH, dir: straight ? (r.east ? 1 : -1) : 0, dIn: r.dIn, dOut });
    run = null;
  };
  /** A point of the route at arc length `d`, on a segment heading `ux` along the aisle. */
  const visit = (p: Vec2, d: number, ux: number) => {
    const b = run && inside(run.box, p.x, p.z) ? run.box : boxes.find((x) => inside(x, p.x, p.z));
    if (run && b !== run.box) close(d);
    if (!b) return;
    if (!run) run = { box: b, dIn: d, zMin: p.z, zMax: p.z, cells: 0, east: false, west: false, across: false };
    run.zMin = Math.min(run.zMin, p.z);
    run.zMax = Math.max(run.zMax, p.z);
    if (Math.abs(ux) < 0.95) run.across = true;
    else if (ux > 0) run.east = true;
    else run.west = true;
    const dz = p.z - INTERIOR.crossZ;
    run.cells |= dz < -0.3 ? CELL_NORTH : dz > 0.3 ? CELL_SOUTH : CELL_BOTH;
  };
  let d = 0;
  for (let k = 1; k < path.length && d <= maxLen; k++) {
    const a = path[k - 1]!;
    const b = path[k]!;
    const len = Math.hypot(b.x - a.x, b.z - a.z);
    if (len < 1e-6) continue;
    const ux = (b.x - a.x) / len;
    if (d === 0) visit(a, 0, ux);
    const n = Math.max(1, Math.ceil(len / 0.2));
    for (let j = 1; j <= n; j++) visit({ x: a.x + ((b.x - a.x) * j) / n, z: a.z + ((b.z - a.z) * j) / n }, d + (len * j) / n, ux);
    d += len;
  }
  if (run) close(d > maxLen ? d : Infinity);
  return out;
}

/** Do two moves through a box get in each other's way? Only straight moves along the same lane, the same way, share. */
function conflicts(aCells: number, aDir: number, bCells: number, bDir: number): boolean {
  if (!(aCells & bCells)) return false;
  return !(aDir !== 0 && aDir === bDir && aCells === bCells);
}

/**
 * Does `f`'s body, driving `path` from arc length `from` to `to`, come close to the body of `o` where
 * it stands? (The centre line swept, against o's body axis, with both half-widths and a margin.)
 */
function sweepHits(path: Vec2[], from: number, to: number, o: Forklift): boolean {
  const { front, rear } = bodyReach(o);
  const c = Math.cos(o.heading);
  const sn = Math.sin(o.heading);
  const ax = o.x - c * rear;
  const az = o.z - sn * rear;
  const len = front + rear;
  const clear = HALF_WIDTH * 2 + 0.15;
  for (let d = Math.max(0, from); d <= to; d += 0.25) {
    const p = pointAlong(path, d);
    const t = Math.max(0, Math.min(len, (p.x - ax) * c + (p.z - az) * sn));
    if (Math.hypot(p.x - ax - c * t, p.z - az - sn * t) < clear) return true;
  }
  return false;
}

/** Stopped and not about to move off: held up, at work, or idle. */
function standing(o: Forklift): boolean {
  return o.speed < 0.05 && (o.blockedFor > 0.5 || o.steps[o.stepIndex]?.op !== 'drive');
}

/**
 * Who stands in the way of `f` taking these boxes now: a forklift with a conflicting right of way,
 * one standing in the box, or one that asked first. A forklift standing still in a box only keeps
 * out those whose way through would touch it: the others may go round it, which is how a forklift
 * stopped in a box (its way on blocked) lets the one it waits for get by.
 */
export function boxBlocker(s: GameState, f: Forklift, want: Passage[], path: Vec2[], alreadyIn: 'centre' | 'body' | null = null): string | null {
  const { front, rear } = bodyReach(f);
  for (const p of want) {
    const mine = f.junctionWait?.box === p.box.id ? f.junctionWait.since : s.time;
    const sweepTo = p.dOut === Infinity ? p.dIn + front + rear + 2 : p.dOut + rear + front;
    const inWay = (o: Forklift) => !standing(o) || sweepHits(path, p.dIn - front - rear, sweepTo, o);
    for (const o of Object.values(s.forklifts)) {
      if (o === f) continue;
      const h = o.junctions?.find((x) => x.box === p.box.id);
      if (alreadyIn) {
        if (!h || !conflicts(h.cells, h.dir, p.cells, p.dir)) continue;
        // in the box already: it gives way to one driving through across its way
        if (!standing(o) && sweepHits(path, 0, sweepTo, o)) return o.id;
        // only its nose in the box: the holder keeps it
        if (alreadyIn === 'body') return o.id;
        continue;
      }
      if (h) {
        if (conflicts(h.cells, h.dir, p.cells, p.dir) && inWay(o)) return o.id;
        continue;
      }
      // in the box without the right of way (it stopped there before it had to ask, broke down, or drove through a jam)
      if (inside(p.box, o.x, o.z) && cellsTaken(o) & p.cells && inWay(o)) return o.id;
      const w = o.junctionWait;
      if (w && w.box === p.box.id && conflicts(w.cells, w.dir, p.cells, p.dir) && (w.since < mine || (w.since === mine && o.id < f.id))) return o.id;
    }
  }
  return null;
}

function holds(f: Forklift, p: Passage): JunctionHold | undefined {
  return f.junctions?.find((h) => h.box === p.box.id);
}

/** Already has the right of way this move needs: the same straight pass, or these cells for any move. */
function covered(f: Forklift, p: Passage): boolean {
  const h = holds(f, p);
  if (!h) return false;
  if (h.dir === 0 && (h.cells & p.cells) === p.cells) return true;
  return h.cells === p.cells && h.dir === p.dir;
}

/** Give `f` the right of way through these boxes. */
export function takeBoxes(s: GameState, f: Forklift, ps: Passage[]): void {
  f.junctions ??= [];
  for (const p of ps) {
    const h = holds(f, p);
    if (h) {
      h.cells |= p.cells;
      h.dir = h.cells === p.cells && h.dir === p.dir ? h.dir : 0;
    } else f.junctions.push({ box: p.box.id, cells: p.cells, dir: p.dir, entered: false, at: s.time });
  }
  f.junctionWait = null;
}

/** Is `q` within a body's width of `path` between arc lengths `from` and `to`? */
function nearPath(path: Vec2[], from: number, to: number, q: Vec2): boolean {
  let acc = 0;
  for (let k = 1; k < path.length && acc <= to; k++) {
    const a = path[k - 1]!;
    const b = path[k]!;
    const len = Math.hypot(b.x - a.x, b.z - a.z);
    if (len > 1e-6) {
      const ux = (b.x - a.x) / len;
      const uz = (b.z - a.z) / len;
      const t = Math.max(0, Math.min(len, (q.x - a.x) * ux + (q.z - a.z) * uz));
      const along = acc + t;
      if (along >= from && along <= to && Math.hypot(q.x - a.x - ux * t, q.z - a.z - uz * t) < 1.2) return true;
    }
    acc += len;
  }
  return false;
}

/**
 * A forklift in the way along `path` between arc lengths `from` and `to`: one stopped or slowing
 * there, or one whose drive ends there (it is about to stop), within a body's width of the route.
 */
function standingOn(s: GameState, f: Forklift, path: Vec2[], from: number, to: number): Forklift | null {
  for (const o of Object.values(s.forklifts)) {
    if (o === f) continue;
    if (Math.abs(o.x - f.x) > to + 6 || Math.abs(o.z - f.z) > to + 6) continue;
    if (o.speed <= 1.2 && nearPath(path, from, to, o)) return o;
    // ahead on the route and about to pull up in the zone
    const st = o.steps[o.stepIndex];
    if (st?.op === 'drive' && o.steps[o.stepIndex + 1]?.op !== 'drive' && nearPath(path, 0.3, to, o) && nearPath(path, from, to, st.path[st.path.length - 1]!)) return o;
  }
  return null;
}

/**
 * Right of way through the junction boxes ahead of a driving forklift. `ahead` is its route from
 * where it stands. Boxes it will reach soon are asked for (several at once where it could not stop
 * between them); when one cannot be had, the result says how far it may still drive (to stop short
 * of the box) and who it waits for. Null: carry on.
 */
export function junctionGate(s: GameState, L: SiteLayout, f: Forklift, ahead: Vec2[], force = false): { stop: number; by: string | null } | null {
  const { front, rear } = bodyReach(f);
  const reach = (f.speed * f.speed) / (2 * BRAKE) + front + 1.0;
  const ps = passages(L, ahead, reach + front + rear + 14);
  if (force) {
    // breaking a jam: it drives on regardless, but others still see it has the boxes
    const near = ps.filter((p) => p.dIn - front <= reach && !covered(f, p));
    if (near.length) takeBoxes(s, f, near);
    return null;
  }
  // Already in a box (its plans changed there, or it turned round with its nose in one): it carries
  // on through whatever it needs, since stopping would only shut the box, unless the box is held by
  // someone else who is not waiting on it, or someone is driving through across its way.
  const here = ps.filter((p) => !covered(f, p) && (p.dIn < 0.05 || bodyInBox(f, p.box)));
  if (here.length) {
    const by = boxBlocker(s, f, here, ahead, inside(here[0]!.box, f.x, f.z) ? 'centre' : 'body');
    if (by) {
      gateNotes.set(f, `in ${here[0]!.box.id}, gives way to ${by}`);
      return { stop: 0, by };
    }
    takeBoxes(s, f, here);
  }
  // where the route really ends (it stops there), if within sight
  let routeLen = 0;
  for (let j = 1; j < ahead.length; j++) routeLen += Math.hypot(ahead[j]!.x - ahead[j - 1]!.x, ahead[j]!.z - ahead[j - 1]!.z);
  const ends = routeLen < GATE_SIGHT - 0.01;
  let k = 0;
  while (k < ps.length) {
    const first = ps[k]!;
    if (first.dIn - front > reach) break;
    // boxes it could not stop between (no room for its body in the gap): asked for together
    const chain = [first];
    while (k + chain.length < ps.length) {
      const q = ps[k + chain.length]!;
      if (q.dIn - chain[chain.length - 1]!.dOut >= front + rear + 0.2) break;
      chain.push(q);
    }
    k += chain.length;
    const need = chain.filter((p) => !covered(f, p));
    if (!need.length) continue;
    const stop = Math.max(0, need[0]!.dIn - front - 0.15);
    // room to clear the last box: nobody standing where the body will be once it is through
    // (or, where the route stops soon after, where it stops)
    const last = chain[chain.length - 1]!;
    if (last.dOut !== Infinity) {
      let to = last.dOut + rear + front + 0.6;
      if (ends && routeLen < to + front) to = routeLen + front + 0.6;
      const o = standingOn(s, f, ahead, last.dIn, to);
      if (o) {
        gateNotes.set(f, `no room past ${last.box.id} (${o.id})`);
        return { stop, by: o.id };
      }
    }
    const by = boxBlocker(s, f, need, ahead);
    if (by) {
      const b = s.forklifts[by];
      gateNotes.set(f, `waits for ${need.map((p) => `${p.box.id}:${p.cells}/${p.dir}`).join('+')} (${by}: ${b?.junctions?.map((h) => `${h.box}:${h.cells}/${h.dir}`).join('+') ?? ''} ${b?.junctionWait ? `waiting ${b.junctionWait.box}` : ''})`);
      // its place in line for the box, once it is about to stop for it
      const p = need[0]!;
      if (stop < 1.5) {
        if (f.junctionWait?.box !== p.box.id) f.junctionWait = { box: p.box.id, cells: p.cells, dir: p.dir, since: s.time };
        else {
          f.junctionWait.cells = p.cells;
          f.junctionWait.dir = p.dir;
        }
      }
      return { stop, by };
    }
    takeBoxes(s, f, need);
  }
  return null;
}

/**
 * Once a tick for every forklift: let go of the boxes its body has left (or never reached: it was
 * held up before getting there, or its plans changed), and forget a wait it no longer has.
 */
export function settleJunctions(s: GameState, L: SiteLayout, f: Forklift): void {
  const op = f.steps[f.stepIndex]?.op;
  if (f.junctionWait && op !== 'drive') f.junctionWait = null;
  if (!f.junctions?.length) return;
  f.junctions = f.junctions.filter((h) => {
    const b = boxById(L, h.box);
    if (!b) return false;
    if (bodyInBox(f, b)) {
      h.entered = true;
      return true;
    }
    if (h.entered) return false;
    return (op === 'drive' || op === 'advance' || op === 'turn') && !(f.speed < 0.05 && f.blockedFor > 1.5) && s.time - h.at < 20;
  });
}

/** A rectangle along a heading: from `rear` behind (x, z) to `front` ahead, `half` to either side. */
interface Footprint {
  x: number;
  z: number;
  heading: number;
  front: number;
  rear: number;
  half: number;
}

function footprintOf(f: Forklift, grow = 0): Footprint {
  const { front, rear } = bodyReach(f);
  return { x: f.x, z: f.z, heading: f.heading, front: front + grow, rear: rear + grow, half: HALF_WIDTH + grow };
}

function cornersOf(r: Footprint): Vec2[] {
  const c = Math.cos(r.heading);
  const sn = Math.sin(r.heading);
  return [
    [r.front, r.half],
    [r.front, -r.half],
    [-r.rear, -r.half],
    [-r.rear, r.half],
  ].map(([a, w]) => ({ x: r.x + c * a! - sn * w!, z: r.z + sn * a! + c * w! }));
}

/** Do two footprints overlap (separating axes)? */
function footprintsMeet(a: Footprint, b: Footprint): boolean {
  const pa = cornersOf(a);
  const pb = cornersOf(b);
  for (const r of [a, b]) {
    for (const [ux, uz] of [
      [Math.cos(r.heading), Math.sin(r.heading)],
      [-Math.sin(r.heading), Math.cos(r.heading)],
    ] as const) {
      const ia = pa.map((p) => p.x * ux + p.z * uz);
      const ib = pb.map((p) => p.x * ux + p.z * uz);
      if (Math.max(...ia) <= Math.min(...ib) || Math.max(...ib) <= Math.min(...ia)) return false;
    }
  }
  return true;
}

/**
 * Before a forklift turns on the spot on the cross aisle: the junction boxes its body swings into,
 * taken if they can be had. Returns the forklift it must wait for, or null when it may turn.
 */
export function pivotBlocker(s: GameState, L: SiteLayout, f: Forklift): string | null {
  const { front, rear } = bodyReach(f);
  const r = Math.max(front, rear) + 0.2;
  const z0 = INTERIOR.crossZ - BOX_DEPTH;
  const z1 = INTERIOR.crossZ + BOX_DEPTH;
  const need: Passage[] = junctionBoxes(L)
    .filter((b) => f.x + r > b.x0 && f.x - r < b.x1 && f.z + r > z0 && f.z - r < z1)
    .filter((b) => !f.junctions?.some((h) => h.box === b.id && h.cells === CELL_BOTH))
    .map((b) => ({ box: b, cells: CELL_BOTH, dir: 0, dIn: 0, dOut: Infinity }));
  if (!need.length) return null;
  const by = boxBlocker(s, f, need, [
    { x: f.x, z: f.z },
    { x: f.x + 0.1, z: f.z },
  ]);
  if (by) return by;
  takeBoxes(s, f, need);
  return null;
}

/** How far a forklift's body reaches back from its centre against the direction (ux, uz): its rear, or its side when it stands across. */
export function bodyBack(o: Forklift, ux: number, uz: number): number {
  const { front, rear } = bodyReach(o);
  const c = Math.cos(o.heading);
  const sn = Math.sin(o.heading);
  let back = 0;
  for (const [a, w] of [
    [front, HALF_WIDTH],
    [front, -HALF_WIDTH],
    [-rear, HALF_WIDTH],
    [-rear, -HALF_WIDTH],
  ] as const) back = Math.max(back, -((c * a - sn * w) * ux + (sn * a + c * w) * uz));
  return back;
}

/** Do two forklifts' bodies overlap where they stand? */
export function bodiesOverlap(a: Forklift, b: Forklift): boolean {
  if (Math.abs(a.x - b.x) > 5 || Math.abs(a.z - b.z) > 5) return false;
  return footprintsMeet(footprintOf(a), footprintOf(b));
}

/** Is a forklift standing where this one's body would sweep backing `dist` out of its bay? */
export function bayExitBlocked(s: GameState, f: Forklift, dist: number): boolean {
  const { front, rear } = bodyReach(f);
  const sweep: Footprint = { x: f.x, z: f.z, heading: f.heading, front: Math.max(front, front + dist), rear: Math.max(rear, rear - dist), half: HALF_WIDTH + 0.15 };
  const here = footprintOf(f);
  // (one already overlapping it where it stands cannot be waited out)
  return Object.values(s.forklifts).some((o) => o !== f && o.speed < 0.05 && footprintsMeet(sweep, footprintOf(o)) && !footprintsMeet(here, footprintOf(o)));
}

/**
 * Before a straight manoeuvre that crosses the cross aisle without driving (backing out of a
 * parking bay, or pulling into one): it looks both ways. Returns the forklift it waits for, one
 * standing where its body will sweep or one coming along the aisle towards it, or null when clear.
 * A junction box it would reach is taken like any other.
 */
export function manoeuvreBlocker(s: GameState, L: SiteLayout, f: Forklift, dist: number): string | null {
  const { front, rear } = bodyReach(f);
  const sweep: Footprint = { x: f.x, z: f.z, heading: f.heading, front: Math.max(front, front + dist), rear: Math.max(rear, rear - dist), half: HALF_WIDTH + 0.15 };
  const ends = cornersOf(sweep);
  const zLo = Math.min(...ends.map((p) => p.z));
  const zHi = Math.max(...ends.map((p) => p.z));
  if (zHi < INTERIOR.crossZ - BOX_DEPTH || zLo > INTERIOR.crossZ + BOX_DEPTH) return null; // not onto the aisle
  const xLo = Math.min(...ends.map((p) => p.x));
  const xHi = Math.max(...ends.map((p) => p.x));
  const here = footprintOf(f);
  for (const o of Object.values(s.forklifts)) {
    if (o === f || Math.abs(o.x - f.x) > 14 || Math.abs(o.z - f.z) > 14) continue;
    // (one already overlapping it where it stands cannot be waited out)
    if (footprintsMeet(sweep, footprintOf(o)) && !footprintsMeet(here, footprintOf(o))) return o.id;
    // coming along the cross aisle towards the sweep, close enough to arrive while it is under way
    if (o.speed > 0.1 && Math.abs(o.z - INTERIOR.crossZ) < BOX_DEPTH) {
      const toward = o.x < xLo ? Math.cos(o.heading) > 0.3 : o.x > xHi ? Math.cos(o.heading) < -0.3 : true;
      const gap = o.x < xLo ? xLo - o.x : o.x > xHi ? o.x - xHi : 0;
      if (toward && gap < 2.5 + o.speed * 2.2) return o.id;
    }
  }
  const to = { x: f.x + Math.cos(f.heading) * dist, z: f.z + Math.sin(f.heading) * dist };
  const end = { ...f, x: to.x, z: to.z };
  const need: Passage[] = junctionBoxes(L)
    .filter((b) => bodyInBox(end, b) && !f.junctions?.some((h) => h.box === b.id && h.cells === CELL_BOTH))
    .map((b) => ({ box: b, cells: CELL_BOTH, dir: 0, dIn: 0, dOut: Infinity }));
  if (!need.length) return null;
  const by = boxBlocker(s, f, need, [{ x: f.x, z: f.z }, to]);
  if (by) return by;
  takeBoxes(s, f, need);
  return null;
}

/** The stretch of cross aisle between the junction boxes either side of `x`. */
export function stretchAround(L: SiteLayout, x: number): { x0: number; x1: number } {
  let x0 = -Infinity;
  let x1 = Infinity;
  for (const b of junctionBoxes(L)) {
    if (b.x1 <= x) x0 = Math.max(x0, b.x1);
    if (b.x0 >= x) x1 = Math.min(x1, b.x0);
  }
  return { x0, x1 };
}

/** Is the forklift's body in any junction box? */
export function inAnyBox(L: SiteLayout, f: Forklift): boolean {
  return junctionBoxes(L).some((b) => bodyInBox(f, b));
}
