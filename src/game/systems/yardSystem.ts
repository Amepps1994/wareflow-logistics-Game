/**
 * YardSystem — YT-1, the yard tractor (Yard tractor upgrade).
 *
 * A terminal tractor that helps trucks onto the docks. When a truck heads for
 * a dock, YT-1 drives to the gap beside that door and waits there; while it
 * stands there the truck reverses onto the dock 60% faster (the tractor's
 * driver guides it in). Between jobs it waits by the dock the next truck is
 * most likely to use; when the yard has been quiet for a few game minutes it
 * returns to its painted bay east of the building.
 *
 * Geometry (see layout/siteLayout.ts):
 * - Gaps G0…G5 lie between the dock doors (x = -42 + 8i). Dock k (x = -38 + 8k)
 *   has gaps k (west) and k + 1 (east). Parked in a gap nose to the wall, the
 *   tractor is 1.5 m clear of trucks docked either side.
 * - It moves along a strip of apron between the noses of docked trucks and the
 *   westbound dock lane. To leave a spot it reverses out, curving so it ends
 *   up facing the way it wants to go, drives along the strip and turns into
 *   the next gap (or its bay).
 * - It picks the gap on the side away from the truck's approach, because a
 *   reversing truck swings its cab out on the approach side.
 *
 * Traffic: YT-1 is a two-axle chain driven like the trucks. Trucks treat it as
 * an obstacle, their whole body included (a trailer swinging out on a turn
 * stops short of it: truckSystem.tractorInSweep). It gives way: it will not
 * drive into the area a moving truck is about to sweep (the truck's body and
 * path ahead, widened where the path turns or reverses, for trailer
 * off-tracking), and if a truck is held up by it, it gets out of the way by
 * the shortest route — carrying on along its leg, or going back the way it
 * came — that clears everything the truck will sweep (planEscape). As with
 * trucks, a blocked vehicle may finally pass through the other, so nothing
 * waits forever. Clearances use oriented rectangles, so driving along a row
 * of docked noses does not count as a collision.
 */
import type { Dock, GameState, TractorLeg, TractorPlanStep, Truck, Vec2, YardTractor } from '../../types/game';
import { TRUCK } from '../config/balance';
import { TRUCK_SPECS } from '../config/vehicles';
import { BUILDING, DOCK_XS, LANES, dockSide } from '../layout/siteLayout';
import * as routes from '../layout/truckRoutes';
import type { SimContext } from '../simulation/context';
import { boxGap, chainBoxes, clamp, cumulative, dist, dragFollower, filletPath, norm, sampleAt, sub, subPath, turnAhead, type Box } from '../../utils/math';
import { truckBody, truckProgress, truckSweep } from './truckSystem';

export const TRACTOR = {
  id: 'YT-1',
  wheelbase: 2.9,
  frontOverhang: 0.9,
  rearOverhang: 0.8,
  width: 2.4,
  speed: 4.4,
  reverseSpeed: 1.9,
  accel: 2.6,
  decel: 5,
  /** Reverse speed multiplier for a truck docking while YT-1 is beside the door. */
  assist: 1.6,
  /** Sim seconds with no truck on its way to a dock before it heads back to the bay (3 game minutes). */
  quietBeforeBay: 18,
  turnRadius: 3,
  /** Clearance it keeps from truck bodies. */
  margin: 0.3,
};

/** The strip of apron it drives along (between docked noses at z = 1 and lane traffic from z = 4.5). */
export const STRIP_Z = 2.75;
/** Front-axle z when parked nose to the wall in a gap, and in the bay. */
const GAP_FRONT_Z = -9.4;
const BAY = { x: 10, frontZ: -6 };
/** Statuses of trucks that still need a dock. */
const NEEDS_DOCK = new Set<Truck['status']>(['approaching', 'waitingAtGate', 'queued', 'movingToDock', 'docking']);

/** Gap spots between (and beside) the dock doors. */
export const GAPS: { id: string; x: number }[] = Array.from({ length: DOCK_XS.length + 1 }, (_, i) => ({ id: `G${i}`, x: DOCK_XS[0]! - 4 + 8 * i }));

export function spotX(spot: string): number {
  if (spot === 'bay') return BAY.x;
  return GAPS.find((g) => g.id === spot)?.x ?? BAY.x;
}

function spotFrontZ(spot: string): number {
  return spot === 'bay' ? BAY.frontZ : GAP_FRONT_Z;
}

/** The two gaps beside a dock: [west, east]. */
export function dockGaps(dockId: string): [string, string] {
  const k = Number(dockId.slice(1)) - 1;
  return [`G${k}`, `G${k + 1}`];
}

/** The gap a truck reversing onto `dockId` leaves clear: the one away from its approach. */
export function assistGap(dockId: string, approach: routes.Approach): string {
  const [west, east] = dockGaps(dockId);
  return approach === 'west' ? east : west;
}

/** Body outline of a tractor with its axles at f and r, bumper to bumper. */
function bodyOf(f: Vec2, r: Vec2): Vec2[] {
  const d = norm(sub(f, r));
  return [
    { x: f.x + d.x * TRACTOR.frontOverhang, z: f.z + d.z * TRACTOR.frontOverhang },
    { x: r.x - d.x * TRACTOR.rearOverhang, z: r.z - d.z * TRACTOR.rearOverhang },
  ];
}

/** Body outline of the tractor as a segment chain (bumper to bumper). */
export function tractorBody(y: YardTractor): Vec2[] {
  return bodyOf(y.pts[0]!, y.pts[1]!);
}

export function tractorBox(y: YardTractor): Box {
  return chainBoxes(tractorBody(y), TRACTOR.width / 2)[0]!;
}

export function truckBoxes(t: Truck, extra = 0): Box[] {
  return chainBoxes(truckBody(t), TRUCK_SPECS[t.kind].width / 2 + extra);
}

/** Parked chain (front axle first), facing north. */
function parkedChain(spot: string): Vec2[] {
  const x = spotX(spot);
  const fz = spotFrontZ(spot);
  return [
    { x, z: fz },
    { x, z: fz + TRACTOR.wheelbase },
  ];
}

export function createTractor(s: GameState): YardTractor {
  const pts = parkedChain('bay');
  return {
    id: TRACTOR.id,
    status: 'parked',
    pts,
    prevPts: pts.map((p) => ({ ...p })),
    speed: 0,
    plan: [],
    leg: null,
    s: 0,
    at: 'bay',
    dest: null,
    dockId: null,
    truckId: null,
    manual: false,
    quietSince: s.time,
    blockedFor: 0,
    ghostUntil: 0,
    trail: [],
    helpedToday: 0,
    savedToday: 0,
    helped: [],
  };
}

/** Park YT-1 straight away at a spot ('bay' or a gap), dropping any trip (tests and the debug panel). */
export function placeTractor(s: GameState, spot: string): void {
  const y = s.yard?.tractor;
  if (!y) return;
  y.pts = parkedChain(spot);
  y.prevPts = y.pts.map((p) => ({ ...p }));
  y.plan = [];
  y.leg = null;
  y.s = 0;
  y.speed = 0;
  y.at = spot;
  y.dest = null;
  y.trail = [];
  y.blockedFor = 0;
}

/** Put YT-1 in its bay if the site owns the upgrade and has no tractor yet. */
export function ensureTractor(s: GameState): void {
  s.yard ??= { tractor: null };
  if ((s.upgrades.yardTractor ?? 0) > 0 && !s.yard.tractor) s.yard.tractor = createTractor(s);
}

/** Is YT-1 standing beside this dock's door, ready to guide a truck in? */
export function tractorAssisting(s: GameState, dockId: string | null): boolean {
  const y = s.yard?.tractor;
  if (!y || !dockId || y.leg || y.plan.length || !y.at || y.at === 'bay') return false;
  return dockGaps(dockId).includes(y.at);
}

// ---------------------------------------------------------------------------
// Traffic
// ---------------------------------------------------------------------------

/** Extra room for a trailer cutting the corner (off-tracking) and the cab swinging out. */
const offTrack = (t: Truck) => (t.kind === 'semi' ? 2.2 : t.kind === 'box' ? 1.2 : 0.9);

/**
 * The area a moving truck will sweep soon: its body and the next 20 m of its
 * path, as rectangles. Straight driving claims the truck's width plus a
 * margin; where the path turns, and for any reversing, the claim widens by
 * the trailer's off-tracking.
 */
function truckClaim(t: Truck): Box[] | null {
  const m = t.motion;
  if (!m || !t.spawned) return null;
  const half = TRUCK_SPECS[t.kind].width / 2 + 0.4;
  const wide = half + offTrack(t);
  const total = m.cum[m.cum.length - 1]!;
  const out = truckBoxes(t, (m.reverse || turnAhead(m.path, m.cum, m.s, 8) > 0.3 ? wide : half) - TRUCK_SPECS[t.kind].width / 2);
  let prev = sampleAt(m.path, m.cum, m.s).p;
  for (let d = 2; d <= 20 && m.s + d <= total + 2; d += 2) {
    const at = Math.min(m.s + d, total);
    const p = sampleAt(m.path, m.cum, at).p;
    const turning = m.reverse || turnAhead(m.path, m.cum, Math.max(0, at - 4), 8) > 0.3;
    if (dist(p, prev) > 0.2) out.push(...chainBoxes([prev, p], turning ? wide : half));
    prev = p;
  }
  return out;
}

const AHEAD_STEP = 0.25;
const AHEAD_SUBSTEP = 0.1;

interface BodyAhead {
  d: number;
  box: Box;
  f: Vec2;
  r: Vec2;
}

/**
 * The body rectangles the tractor will occupy over the next `metres` of a
 * leg from distance `from` along it (every quarter metre), with the trailing
 * axle dragged as drive() drags it — so the swing of its tail on a turn is
 * included.
 */
function bodiesAlong(y: YardTractor, leg: TractorLeg, from: number, metres: number): BodyAhead[] {
  const total = leg.cum[leg.cum.length - 1]!;
  let f = { ...y.pts[0]! };
  let r = { ...y.pts[1]! };
  let at = from;
  const out: BodyAhead[] = [];
  for (let d = AHEAD_STEP; d <= metres + 1e-6 && at < total - 1e-6; d += AHEAD_STEP) {
    // drag in small steps, as drive() does tick by tick: coarse steps under-estimate the tail's swing
    const end = Math.min(at + AHEAD_STEP, total);
    while (at < end - 1e-9) {
      const ds = Math.min(AHEAD_SUBSTEP, end - at);
      at += ds;
      const smp = sampleAt(leg.path, leg.cum, at);
      if (!leg.reverse) {
        f = smp.p;
        r = dragFollower(f, r, TRACTOR.wheelbase, smp.t, 0.9, ds);
      } else {
        r = smp.p;
        f = dragFollower(r, f, TRACTOR.wheelbase, smp.t, 0.9, ds);
      }
    }
    out.push({ d, box: chainBoxes(bodyOf(f, r), TRACTOR.width / 2)[0]!, f, r });
  }
  return out;
}

/** The body rectangles over the next `metres` of the current leg. */
function bodiesAhead(y: YardTractor, metres: number): BodyAhead[] {
  return bodiesAlong(y, y.leg!, y.s, metres);
}

/**
 * Clearance YT-1 keeps from a truck: room to carry on for one on the move,
 * very little from one standing still (it may pass close by the noses of
 * docked trucks, or of one waiting for it to clear the way).
 */
function marginFor(t: Truck): number {
  return t.motion && t.speed > 0.3 ? TRACTOR.margin : 0.05;
}

/**
 * Distance along a stretch of bodies to the first truck it would come too
 * close to, or Infinity. Already closer than the margin to a truck, it may
 * still move, but never to within 2 cm of it (and, already that close, not
 * any closer), so small steps cannot add up to a scrape.
 */
function firstContact(y: YardTractor, trucks: Truck[], ahead: BodyAhead[]): number {
  if (!ahead.length) return Infinity;
  const lead = ahead[0]!.r;
  const now = tractorBox(y);
  const boxes: { box: Box; limit: number }[] = [];
  for (const t of trucks) {
    if (Math.abs(t.pts[0]!.x - lead.x) > 40 || Math.abs(t.pts[0]!.z - lead.z) > 40) continue;
    const margin = marginFor(t);
    for (const box of truckBoxes(t)) {
      const g = boxGap(now, box);
      boxes.push({ box, limit: g >= 0.02 ? Math.min(margin, Math.max(0.02, g - 0.01)) : g - 1e-6 });
    }
  }
  if (!boxes.length) return Infinity;
  for (const a of ahead) for (const b of boxes) if (boxGap(a.box, b.box) < b.limit) return a.d - AHEAD_STEP;
  return Infinity;
}

/** Distance along its leg to the first truck body its own body would come too close to, or Infinity. */
function obstacleAhead(y: YardTractor, trucks: Truck[], ahead: BodyAhead[]): number {
  return firstContact(y, trucks, ahead);
}

/**
 * Gap acceptance: would the next few metres take YT-1 into the area a moving
 * truck is about to sweep? It only refuses to *enter*: if it is already
 * inside a truck's area it keeps going, to get out of the way.
 */
function mustYield(y: YardTractor, trucks: Truck[], bodies: { d: number; box: Box }[]): boolean {
  const ahead = bodies.filter((b) => b.d <= 7).map((b) => b.box);
  if (!ahead.length) return false;
  const body = tractorBox(y);
  for (const t of trucks) {
    const claim = truckClaim(t);
    if (!claim) continue;
    if (claim.some((c) => boxGap(c, body) < 0)) continue; // already in its way: keep moving
    if (claim.some((c) => ahead.some((a) => boxGap(c, a) < 0))) return true;
  }
  return false;
}

// ---------------------------------------------------------------------------
// Planning
// ---------------------------------------------------------------------------

function legOf(kind: TractorPlanStep['kind'], path: Vec2[], reverse: boolean): TractorLeg {
  return { kind, path, cum: cumulative(path), reverse };
}

/** Build the path for the next plan step from where the tractor is now. */
function buildLeg(y: YardTractor, step: TractorPlanStep): TractorLeg | null {
  const R = TRACTOR.turnRadius;
  const front = y.pts[0]!;
  const rear = y.pts[1]!;
  switch (step.kind) {
    case 'backOut': {
      // rear axle reverses south out of the spot and curves to the -dir side,
      // so the tractor ends on the strip facing `dir`
      const x = rear.x;
      const path = filletPath(
        [
          { ...rear },
          { x, z: STRIP_Z },
          { x: x - step.dir * (R + 3.5), z: STRIP_Z },
        ],
        R,
      );
      return path.length >= 2 ? legOf('backOut', path, true) : null;
    }
    case 'driveTo': {
      const tx = spotX(step.to);
      const fz = spotFrontZ(step.to);
      const pts: Vec2[] = [{ ...front }];
      const h = stripHeading(y);
      if (h !== 0 && (tx - front.x) * h > 0 && Math.abs(front.z - STRIP_Z) > 0.05) {
        // already driving along the strip, a little off its line: merge back gently ahead
        // (squaring across to it would swing the tail sideways into a docked truck's nose)
        pts.push({ x: front.x + h * Math.min(4, Math.abs(tx - front.x) / 2), z: STRIP_Z });
      } else if (Math.abs(front.z - STRIP_Z) > 0.5) pts.push({ x: front.x, z: STRIP_Z });
      pts.push({ x: tx, z: STRIP_Z }, { x: tx, z: fz });
      const path = filletPath(pts, R);
      return path.length >= 2 ? legOf('driveTo', path, false) : null;
    }
    case 'backOff': {
      const { path, used } = trailBack(y, step.metres);
      if (used >= 0) y.trail = y.trail.slice(0, used);
      return legOf('backOff', path, true);
    }
    case 'escape': {
      // worked out a moment ago from where it stands (planEscape); drop the trail it reverses over
      if (step.reverse) y.trail = [];
      return step.path.length >= 2 ? legOf('escape', step.path, step.reverse) : null;
    }
  }
}

/**
 * Path for reversing `metres` the way it came, rear axle leading, and the
 * index of the oldest trail point used (-1 without a trail). The trail holds
 * past front-axle positions; the rear is about one wheelbase behind the
 * front, so the trail is skipped up to there and the older points followed.
 * With no trail (it has only just moved off) the path goes straight back.
 */
function trailBack(y: YardTractor, metres: number): { path: Vec2[]; used: number } {
  const [front, rear] = [y.pts[0]!, y.pts[1]!];
  const back: Vec2[] = [{ ...rear }];
  let fromFront = 0;
  let used = -1;
  let prev = front;
  for (let i = y.trail.length - 1; i >= 0; i--) {
    const p = y.trail[i]!;
    fromFront += dist(p, prev);
    prev = p;
    if (fromFront <= TRACTOR.wheelbase + 0.3) continue;
    back.push({ ...p });
    used = i;
    if (fromFront > TRACTOR.wheelbase + metres) break;
  }
  if (back.length < 2) {
    const d = norm(sub(rear, front));
    back.push({ x: rear.x + d.x * metres, z: rear.z + d.z * metres });
    used = -1;
  }
  return { path: back, used };
}

/** Which way along the strip it is facing (+1 east, -1 west), or 0 when it is not on the strip. */
function stripHeading(y: YardTractor): 1 | -1 | 0 {
  const [f, r] = [y.pts[0]!, y.pts[1]!];
  if (Math.abs(f.z - STRIP_Z) > 1.2 || Math.abs(r.z - STRIP_Z) > 1.2) return 0;
  return f.x >= r.x ? 1 : -1;
}

/** The first spot far enough ahead along the strip to turn into. */
function spotAhead(x: number, h: 1 | -1): string | null {
  const room = TRACTOR.turnRadius + 1;
  const spots = [...GAPS.map((g) => ({ id: g.id, x: g.x })), { id: 'bay', x: BAY.x }].filter((g) => (g.x - x) * h >= room);
  spots.sort((a, b) => (a.x - b.x) * h);
  return spots[0]?.id ?? null;
}

/**
 * Plan a trip from wherever the tractor is to `to`. Parked, it backs out
 * first. Moving, it never turns on the spot: a leg already turning into a
 * spot (or reversing) is finished first, and a destination behind it is
 * reached by turning round in the next gap ahead (see startLeg).
 */
function planTrip(y: YardTractor, to: string): void {
  y.dest = to;
  const dir: 1 | -1 = spotX(to) >= y.pts[0]!.x ? 1 : -1;
  if (y.at) {
    y.plan = [{ kind: 'backOut', dir }, { kind: 'driveTo', to }];
    y.leg = null;
    y.s = 0;
    return;
  }
  const leg = y.leg;
  // nose already dipping off the strip towards a spot: a fresh leg from there would swing the tail into a docked truck
  const turningIn = !!leg && !leg.reverse && y.pts[0]!.z < STRIP_Z - 0.5;
  if (leg && (leg.reverse || stripHeading(y) === 0 || turningIn)) {
    // finish this leg (reversing, or already turning into a spot), then go
    y.plan = leg.reverse ? [{ kind: 'driveTo', to }] : [{ kind: 'backOut', dir }, { kind: 'driveTo', to }];
    return;
  }
  y.plan = [{ kind: 'driveTo', to }];
  y.leg = null;
  y.s = 0;
}

/** Start the next planned leg; a destination behind it means turning round in a gap ahead first. */
function startLeg(y: YardTractor): void {
  let step = y.plan.shift()!;
  const next = y.plan[0];
  if (step.kind === 'driveTo' && !y.at) {
    const h = stripHeading(y);
    if (h === 0 && y.pts[0]!.z < y.pts[1]!.z - 0.5) {
      // nose towards the building, off the strip (it pulled back into a gap to let a truck by): back out first
      y.plan.unshift(step);
      step = { kind: 'backOut', dir: spotX(step.to) >= y.pts[1]!.x ? 1 : -1 };
    } else if (h !== 0 && (spotX(step.to) - y.pts[0]!.x) * h < TRACTOR.turnRadius + 1) {
      const turn = spotAhead(y.pts[0]!.x, h);
      if (turn) {
        y.plan.unshift({ kind: 'backOut', dir: h === 1 ? -1 : 1 }, step);
        step = { kind: 'driveTo', to: turn };
      }
    }
  } else if (step.kind === 'backOut' && next?.kind === 'driveTo') {
    // face the way the next leg goes
    step = { kind: 'backOut', dir: spotX(next.to) >= y.pts[1]!.x ? 1 : -1 };
  }
  y.leg = buildLeg(y, step);
  y.s = 0;
  if (y.leg) y.at = null;
  else if (!y.plan.length) arrive(y);
}

// ---------------------------------------------------------------------------
// Jobs
// ---------------------------------------------------------------------------

interface Job {
  truck: Truck;
  dockId: string;
  gap: string;
  /** Sim seconds until it starts reversing (0 once it has) and until it is on the dock. */
  start: number;
  end: number;
  /** Stretch of the strip (x from…to) the truck sweeps while it reverses. */
  sweep: [number, number];
}

/** Rough length of the reverse onto a dock (m). */
const REVERSE_LENGTH = 22;

/** Trucks on their way onto a dock, soonest first, with the gap YT-1 should use for each. */
function jobs(s: GameState): Job[] {
  const out: Job[] = [];
  for (const t of Object.values(s.trucks)) {
    if (!t.spawned || !t.assignedDock || !t.motion) continue;
    if (t.status !== 'movingToDock' && t.status !== 'docking') continue;
    // a hub's inbound doors are in the north wall, behind the building: YT-1 works the yard in front of it
    if (dockSide(t.assignedDock) === 'north') continue;
    const dx = DOCK_XS[Number(t.assignedDock.slice(1)) - 1];
    if (dx === undefined) continue;
    const m = t.motion;
    const remaining = m.cum[m.cum.length - 1]! - m.s;
    // approach side: where the rear axle starts its reverse (the reverse path's start), or
    // where the front stops at the end of the approach (west of the door when heading west)
    const ref = t.status === 'docking' ? m.path[0]! : m.path[m.path.length - 1]!;
    const gap = assistGap(t.assignedDock, ref.x < dx ? 'west' : 'east');
    const start = t.status === 'docking' ? 0 : remaining / (TRUCK.yardSpeed * 0.75);
    const end = t.status === 'docking' ? remaining / TRUCK.reverseSpeed : start + REVERSE_LENGTH / TRUCK.reverseSpeed;
    const fx = t.status === 'docking' ? t.pts[0]!.x : ref.x;
    out.push({ truck: t, dockId: t.assignedDock, gap, start, end, sweep: [Math.min(dx, fx) - 3, Math.max(dx, fx) + 3] });
  }
  return out.sort((a, b) => a.start - b.start);
}

/** Rough sim seconds for YT-1 to get to a spot from where it is. */
function travelTime(y: YardTractor, spot: string): number {
  if (y.at === spot) return 0;
  const dx = Math.abs(spotX(spot) - y.pts[0]!.x);
  return (y.at ? 7 : 1.5) + dx / (TRACTOR.speed * 0.85) + 4;
}

/**
 * Seconds the way along the strip to `spot` stays shut by trucks reversing
 * across it (it cannot pass a truck backing onto a dock), or 0.
 */
function routeBlockedFor(y: YardTractor, spot: string, list: Job[], except?: Job): number {
  const x0 = y.pts[0]!.x;
  const x1 = spotX(spot);
  const lo = Math.min(x0, x1);
  const hi = Math.max(x0, x1);
  const eta = travelTime(y, spot);
  let wait = 0;
  for (const j of list) {
    if (j === except && j.start > eta + 3) continue; // gets past before that truck starts backing up
    const crosses = j.sweep[0] < hi && j.sweep[1] > lo;
    if (!crosses) continue;
    if (j.start < eta + 3) wait = Math.max(wait, j.end);
  }
  return wait;
}

/** Is a truck in the yard (or on the road to it) still waiting for, or heading for, a dock? */
function yardBusy(s: GameState): boolean {
  for (const t of Object.values(s.trucks)) if (t.spawned && NEEDS_DOCK.has(t.status)) return true;
  return false;
}

/**
 * Where to wait for the next truck: beside the dock most likely to take it
 * (the one it is booked for, else the lowest-numbered free dock, else the dock
 * closest to finishing), on the side away from its approach.
 */
function waitingGap(ctx: SimContext): { dockId: string; gap: string } | null {
  const { s } = ctx;
  const docks = Object.values(s.docks)
    .filter((d) => d.status !== 'offline' && d.side !== 'north')
    .sort((a, b) => a.number - b.number);
  if (!docks.length) return null;
  // (at a hub the deliveries go round to the north wall, out of YT-1's reach: only the orders' trucks count here)
  const hub = Object.values(s.docks).some((d) => d.side === 'north');
  const resting = Object.values(s.trucks)
    .filter((t) => t.spawned && !t.motion && (t.status === 'waitingAtGate' || t.status === 'queued') && (!hub || t.direction === 'outbound'))
    .sort((a, b) => Number(!!b.assignedDock) - Number(!!a.assignedDock) || a.statusSince - b.statusSince);
  const next = resting[0];
  const fits = (d: Dock) => !next || d.mode === 'any' || d.mode === next.direction;
  let dock: Dock | undefined = next?.assignedDock ? s.docks[next.assignedDock] : undefined;
  dock ??= docks.find((d) => !d.truckId && d.status === 'available' && fits(d));
  if (!dock) {
    let best = -1;
    for (const d of docks) {
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      const p = t ? truckProgress(ctx, t) : 0;
      if (fits(d) && p > best) {
        best = p;
        dock = d;
      }
    }
  }
  if (!dock) return null;
  const dx = DOCK_XS[dock.number - 1];
  if (dx === undefined) return null;
  const spec = TRUCK_SPECS[next?.kind ?? 'box'];
  const approach =
    next && next.stall !== null && next.status === 'queued'
      ? routes.stallToDock(spec, next.stall, next.pts[0]!, dx).approach
      : routes.gateToDock(spec, { x: LANES.spine.north, z: LANES.gateZ }, dx).approach;
  return { dockId: dock.id, gap: assistGap(dock.id, approach) };
}

function chooseJob(ctx: SimContext, y: YardTractor): void {
  const { s } = ctx;
  const list = jobs(s);
  const busy = list.length > 0 || yardBusy(s);
  if (busy) y.quietSince = s.time;
  // jobs it can still reach before the truck is on the dock (without crossing a truck that is backing up)
  const useful = list.filter(
    (j) => dockGaps(j.dockId).includes(y.at ?? '') || (travelTime(y, j.gap) < j.end - 2 && routeBlockedFor(y, j.gap, list, j) === 0),
  );
  // beside a dock a truck is coming to: stay (moving now could cross its path)
  const here = useful.find((j) => y.at && dockGaps(j.dockId).includes(y.at));
  // on the way to help: carry on
  const going = useful.find((j) => y.dest && dockGaps(j.dockId).includes(y.dest));
  const job = here ?? going ?? useful[0];
  if (job) {
    y.dockId = job.dockId;
    y.truckId = job.truck.id;
    y.manual = false;
    if (job !== here && job !== going) planTrip(y, job.gap);
    return;
  }
  y.truckId = null;
  if (y.manual) return;
  if (busy) {
    // trucks on their way, nothing to do yet: wait by the dock the next one will probably use
    const next = list.length ? { dockId: list[0]!.dockId, gap: list[0]!.gap } : waitingGap(ctx);
    if (!next || y.at === next.gap || y.dest === next.gap) return;
    // already beside that dock on its other side, with nothing moving yet: good enough
    if (!list.length && y.at && dockGaps(next.dockId).includes(y.at)) return;
    // parked, and the way there is shut by a truck backing up: wait where it is
    if (y.at && routeBlockedFor(y, next.gap, list) > 0) return;
    y.dockId = null;
    planTrip(y, next.gap);
    return;
  }
  // quiet for a while: go home
  if (s.time - y.quietSince > TRACTOR.quietBeforeBay && y.at !== 'bay' && y.dest !== 'bay') {
    y.dockId = null;
    planTrip(y, 'bay');
  }
}

/** Player order: go and stand beside this dock. */
export function sendTractorTo(s: GameState, dockId: string): boolean {
  const y = s.yard?.tractor;
  if (!y || !s.docks[dockId]) return false;
  const [west, east] = dockGaps(dockId);
  const fx = y.pts[0]!.x;
  const gap = Math.abs(spotX(west) - fx) <= Math.abs(spotX(east) - fx) ? west : east;
  y.manual = true;
  y.dockId = dockId;
  y.quietSince = s.time;
  if (y.at !== gap && y.dest !== gap) planTrip(y, gap);
  return true;
}

/** Player order: back to the bay, and wait there until a truck needs it. */
export function returnTractor(s: GameState): boolean {
  const y = s.yard?.tractor;
  if (!y) return false;
  y.manual = true;
  y.dockId = null;
  y.truckId = null;
  y.quietSince = -1e9;
  if (y.at !== 'bay' && y.dest !== 'bay') planTrip(y, 'bay');
  return true;
}

// ---------------------------------------------------------------------------
// Driving
// ---------------------------------------------------------------------------

function drive(ctx: SimContext, y: YardTractor, trucks: Truck[]): void {
  const { s, dt } = ctx;
  const leg = y.leg!;
  const total = leg.cum[leg.cum.length - 1]!;
  const remaining = Math.max(0, total - y.s);
  const ghost = s.time < y.ghostUntil;
  const lookahead = Math.min(12, (y.speed * y.speed) / (2 * TRACTOR.decel) + 7.5);
  const bodies = ghost ? [] : bodiesAhead(y, lookahead);
  const yieldNow = !ghost && mustYield(y, trucks, bodies);
  const obstacle = ghost ? Infinity : obstacleAhead(y, trucks, bodies);
  let vmax = leg.reverse ? TRACTOR.reverseSpeed : TRACTOR.speed;
  const endStop = Math.sqrt(2 * TRACTOR.decel * remaining) + 0.3;
  const obsStop = obstacle === Infinity ? Infinity : Math.sqrt(2 * TRACTOR.decel * Math.max(0, obstacle - 0.6));
  if (!leg.reverse) {
    const turn = turnAhead(leg.path, leg.cum, y.s, 5);
    vmax = Math.min(vmax, TRACTOR.speed - (TRACTOR.speed - 2.2) * clamp(turn / (Math.PI / 2), 0, 1));
  }
  vmax = Math.min(vmax, endStop, obsStop);
  if (yieldNow) vmax = 0;
  if (y.speed < vmax) y.speed = Math.min(vmax, y.speed + TRACTOR.accel * dt);
  else y.speed = Math.max(vmax, y.speed - TRACTOR.decel * 1.6 * dt);
  const stuck = (yieldNow || obsStop < 0.2) && remaining > 0.3;
  if (stuck) {
    y.blockedFor += dt;
    y.status = 'yielding';
    if (y.blockedFor > 30) {
      // last-resort deadlock breaker, as for trucks (it normally backs off long before)
      y.ghostUntil = s.time + 4;
      y.blockedFor = 0;
    }
  } else y.blockedFor = 0;
  const ds = Math.min(y.speed * dt, remaining);
  y.s += ds;
  const smp = sampleAt(leg.path, leg.cum, y.s);
  if (!leg.reverse) {
    y.pts[0] = smp.p;
    y.pts[1] = dragFollower(y.pts[0], y.pts[1]!, TRACTOR.wheelbase, smp.t, 0.9, ds);
  } else {
    y.pts[1] = smp.p;
    y.pts[0] = dragFollower(y.pts[1], y.pts[0]!, TRACTOR.wheelbase, smp.t, 0.9, ds);
  }
  if (ds > 0.01 && !leg.reverse) {
    const last = y.trail[y.trail.length - 1];
    if (!last || dist(last, y.pts[0]) > 0.5) {
      y.trail.push({ ...y.pts[0] });
      if (y.trail.length > 40) y.trail.shift();
    }
  }
  if (y.s >= total - 1e-3) {
    y.leg = null;
    y.s = 0;
    y.speed = leg.reverse ? 0 : y.speed;
    if (!y.plan.length) arrive(y);
  }
}

function arrive(y: YardTractor): void {
  y.speed = 0;
  y.at = y.dest;
  y.dest = null;
  if (y.at) {
    // settle exactly into the spot so assists and the bay are tidy
    const chain = parkedChain(y.at);
    if (dist(chain[0]!, y.pts[0]!) < 1.2 && dist(chain[1]!, y.pts[1]!) < 1.6) y.pts = chain;
  }
  y.trail = [];
}

/** How far it looks for a way out of a truck's path (m), and the room it leaves the truck. */
const ESCAPE = { reach: 14, clearance: 0.35 };

interface Way {
  path: Vec2[];
  reverse: boolean;
}

/**
 * Ways out of a truck's path while on the move: carry on along the current
 * leg, or go back the way it came — reversing along its trail after driving
 * forward, or driving forward over its own tracks after reversing (back into
 * the gap it was leaving, say).
 */
function waysOut(y: YardTractor): Way[] {
  const out: Way[] = [];
  const leg = y.leg;
  if (leg) {
    const total = leg.cum[leg.cum.length - 1]!;
    if (total - y.s > 0.3) out.push({ path: subPath(leg.path, leg.cum, y.s, total), reverse: leg.reverse });
  }
  if (leg?.reverse) {
    // nose first over the ground the rear axle has just covered; the front is a wheelbase ahead of it
    const covered = subPath(leg.path, leg.cum, 0, y.s).reverse();
    const path: Vec2[] = [{ ...y.pts[0]! }];
    let acc = 0;
    for (let i = 1; i < covered.length; i++) {
      acc += dist(covered[i]!, covered[i - 1]!);
      if (acc > TRACTOR.wheelbase + 0.3) path.push({ ...covered[i]! });
    }
    if (path.length >= 2) out.push({ path, reverse: false });
  } else out.push({ path: trailBack(y, ESCAPE.reach).path, reverse: true });
  return out;
}

/**
 * A truck is waiting for YT-1 to clear its way: take the shortest way out
 * that gets clear of everything the truck will sweep, without touching
 * another vehicle, leaving the yard or driving into another moving truck's
 * area. Returns false when there is none (the old back-off is used then).
 */
function planEscape(y: YardTractor, held: Truck, trucks: Truck[]): boolean {
  const half = TRUCK_SPECS[held.kind].width / 2;
  const swept = [truckBody(held), ...truckSweep(held, 28).map((st) => st.body)].flatMap((body) => chainBoxes(body, half));
  const clear = (box: Box) => swept.every((b) => boxGap(b, box) > ESCAPE.clearance);
  const now = tractorBox(y);
  // areas of other moving trucks it is not already in: it must not drive into them on the way out
  const claims = trucks
    .filter((t) => t !== held)
    .map(truckClaim)
    .filter((c): c is Box[] => !!c && !c.some((b) => boxGap(b, now) < 0));
  const allowed = (b: BodyAhead) => inYard(b.f) && inYard(b.r) && !claims.some((c) => c.some((k) => boxGap(k, b.box) < 0));
  let best: { way: Way; end: number } | null = null;
  for (const way of waysOut(y)) {
    const leg = legOf('escape', way.path, way.reverse);
    const bodies = bodiesAlong(y, leg, 0, ESCAPE.reach);
    const contact = firstContact(y, trucks, bodies);
    for (let i = 0; i < bodies.length; i++) {
      const b = bodies[i]!;
      if (b.d > contact || !allowed(b)) break;
      if (!clear(b.box)) continue;
      // clear: go a step further if that is fine too, for a little room
      const next = bodies[i + 1];
      const end = next && next.d <= contact && allowed(next) ? next.d : b.d;
      if (end < (best?.end ?? Infinity)) best = { way, end };
      break;
    }
  }
  if (!best) return false;
  const leg = legOf('escape', best.way.path, best.way.reverse);
  y.plan = [
    { kind: 'escape', path: subPath(leg.path, leg.cum, 0, best.end), reverse: best.way.reverse },
    ...(y.dest ? ([{ kind: 'driveTo', to: y.dest }] as TractorPlanStep[]) : []),
  ];
  y.leg = null;
  y.s = 0;
  return true;
}

/** Parked in a gap and in a truck's way: move to the next gap away from it. */
function escapeGap(y: YardTractor, t: Truck): string | null {
  if (!y.at || y.at === 'bay') return null;
  const k = Number(y.at.slice(1));
  const lead = t.motion?.reverse ? t.pts[t.pts.length - 1]! : t.pts[0]!;
  const away = lead.x < spotX(y.at) ? k + 1 : k - 1;
  const alt = away >= 0 && away < GAPS.length ? away : k + (away < 0 ? 1 : -1);
  return `G${alt}`;
}

// ---------------------------------------------------------------------------

export function yardSystem(ctx: SimContext): void {
  const { s, dt } = ctx;
  ensureTractor(s);
  const y = s.yard.tractor;
  if (!y) return;
  for (let i = 0; i < y.pts.length; i++) {
    const p = y.prevPts[i];
    if (p) {
      p.x = y.pts[i]!.x;
      p.z = y.pts[i]!.z;
    } else y.prevPts[i] = { ...y.pts[i]! };
  }
  const trucks = Object.values(s.trucks).filter((t) => t.spawned && t.pts.length >= 2);
  // getting out of a truck's way (unless that has stalled too: then think again)
  const clearing = (k: TractorPlanStep['kind'] | undefined) => k === 'backOff' || k === 'escape';
  const backingOff = (clearing(y.leg?.kind) || y.plan.some((p) => clearing(p.kind))) && y.blockedFor < 3;

  if (s.tick % 15 === 0 && !backingOff) chooseJob(ctx, y);

  // a truck held up by YT-1 for a moment: get out of its way
  if (!backingOff && (!y.leg || y.status === 'yielding' || y.speed < 0.2)) {
    const held = trucks.find((t) => t.blockedBy === TRACTOR.id && t.blockedFor > 1.2);
    if (held && y.at === null) {
      if (!planEscape(y, held, trucks)) {
        y.plan = [{ kind: 'backOff', metres: 7 }, ...(y.dest ? ([{ kind: 'driveTo', to: y.dest }] as TractorPlanStep[]) : [])];
        y.leg = null;
        y.s = 0;
      }
    } else if (held && y.at && !y.leg) {
      const gap = escapeGap(y, held);
      if (gap) planTrip(y, gap);
    }
  }

  // start the next leg
  if (!y.leg && y.plan.length) startLeg(y);
  if (y.leg) drive(ctx, y, trucks);
  else y.speed = 0;

  // status for panels and labels
  const reversing = trucks.filter((t) => t.status === 'docking' && t.motion?.reverse && tractorAssisting(s, t.assignedDock));
  if (y.leg) {
    if (y.status !== 'yielding' || y.blockedFor === 0) y.status = y.dest === 'bay' ? 'returning' : 'driving';
  } else if (y.at === 'bay') y.status = 'parked';
  else if (y.at) {
    y.status = reversing.length ? 'assisting' : 'waiting';
    if (reversing[0]) {
      y.dockId = reversing[0].assignedDock;
      y.truckId = reversing[0].id;
    }
  }

  // count help given: trucks reversing onto a dock YT-1 stands beside
  for (const t of reversing) {
    y.savedToday += dt * (TRACTOR.assist - 1);
    if (!y.helped.includes(t.id)) {
      y.helped.push(t.id);
      y.helpedToday++;
      if (y.helped.length > 30) y.helped.shift();
    }
  }
}

/** Is a point inside the yard area YT-1 may use (sanity check for tests). */
export function inYard(p: Vec2): boolean {
  return p.x > LANES.dock.x0 - 6 && p.x < LANES.spine.x - 3 && p.z > BUILDING.z1 - 1 && p.z < LANES.dock.z;
}
