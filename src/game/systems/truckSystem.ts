/**
 * TruckSystem — spawning, driving, gate check-in, staging, docking and exit.
 *
 * Vehicle model: each truck is a chain of axle points. The lead point (front
 * axle going forward, rear axle when reversing) follows a route polyline; every
 * other point is dragged behind its neighbour at a fixed link length (a
 * tractrix). That gives believable off-tracking for rigid trucks and
 * articulated semis without a physics engine. A small alignment assist pulls
 * the chain straight on final approaches so trucks finish square to docks and
 * stalls even though the yard is much tighter than a real one.
 */
import type { Truck, TruckStatus, Vec2, YardTractor } from '../../types/game';
import { TRUCK, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import type { TruckSpec } from '../config/vehicles';
import { LANES, STALL_XS, dockX } from '../layout/siteLayout';
import * as routes from '../layout/truckRoutes';
import type { SimContext } from '../simulation/context';
import { isOnSite, notify, specOf } from '../simulation/helpers';
import { clamp, cumulative, dist, lerp, norm, sampleAt, segSegDist, smoothstep, sub, turnAhead } from '../../utils/math';
import { NOT_SET, isSet } from '../../utils/format';
import { TRACTOR, tractorAssisting, tractorBody } from './yardSystem';
import { gateFactor } from './staffSystem';

export function setTruckStatus(t: Truck, status: TruckStatus, now: number): void {
  if (t.status !== status) {
    t.status = status;
    t.statusSince = now;
  }
}

export function makeMotion(path: Vec2[], reverse: boolean, onArrive: NonNullable<Truck['motion']>['onArrive']): NonNullable<Truck['motion']> {
  return { path, cum: cumulative(path), s: 0, reverse, onArrive, holdAt: -1, docking: false, dockX: 0 };
}

// ---------------------------------------------------------------------------
// Public helpers used by commands and the dock system
// ---------------------------------------------------------------------------

/** Is the truck parked somewhere it can be given a new destination? */
export function truckAtRest(t: Truck): 'gate' | 'stall' | 'dock' | null {
  if (t.motion) return null;
  if (t.status === 'waitingAtGate') return t.checkedIn ? 'gate' : null;
  if (t.status === 'queued' && t.stall !== null) return 'stall';
  if (t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting') return 'dock';
  return null;
}

/** Start driving towards the reserved dock from the gate or a stall. */
export function dispatchToDock(ctx: SimContext, t: Truck): boolean {
  const { s } = ctx;
  const dockId = t.assignedDock;
  if (!dockId) return false;
  const d = s.docks[dockId];
  if (!d || d.status === 'offline' || (d.truckId && d.truckId !== t.id)) return false;
  const rest = truckAtRest(t);
  if (rest !== 'gate' && rest !== 'stall') return false;
  const spec = specOf(t);
  const dx = dockX(dockId);
  d.truckId = t.id;
  d.status = 'reserved';
  d.queue = d.queue.filter((q) => q !== t.id);
  let path: Vec2[];
  if (rest === 'gate') {
    path = routes.gateToDock(spec, t.pts[0]!, dx).path;
    if (s.gate.entryTruck === t.id) s.gate.entryTruck = null;
  } else {
    path = routes.stallToDock(spec, t.stall!, t.pts[0]!, dx).path;
    releaseStall(ctx, t);
  }
  t.motion = makeMotion(path, false, 'dockApproach');
  t.motion.dockX = dx;
  t.goal = { kind: 'dock', dockId };
  setTruckStatus(t, 'movingToDock', s.time);
  t.note = `Heading to Dock ${d.number}`;
  if (isSet(t.waitStartAt)) {
    t.waitTotal += s.time - t.waitStartAt;
    t.waitStartAt = NOT_SET;
  }
  return true;
}

export function releaseStall(ctx: SimContext, t: Truck): void {
  if (t.stall !== null && ctx.s.stalls[t.stall] === t.id) ctx.s.stalls[t.stall] = null;
  t.stall = null;
}

export function freeStall(ctx: SimContext, preferX?: number): number | null {
  const { s } = ctx;
  let best: number | null = null;
  let bd = Infinity;
  for (let i = 0; i < s.stalls.length; i++) {
    if (s.stalls[i]) continue;
    const d = preferX === undefined ? i : Math.abs(STALL_XS[i]! - preferX);
    if (d < bd) {
      bd = d;
      best = i;
    }
  }
  return best;
}

/** Send a truck from the gate (or a dock) into a staging stall. */
export function sendToStall(ctx: SimContext, t: Truck): boolean {
  const { s } = ctx;
  const rest = truckAtRest(t);
  if (rest !== 'gate' && rest !== 'dock') return false;
  const preferX = t.assignedDock ? dockX(t.assignedDock) : undefined;
  const stall = freeStall(ctx, preferX);
  if (stall === null) return false;
  s.stalls[stall] = t.id;
  t.stall = stall;
  const spec = specOf(t);
  if (rest === 'gate') {
    t.motion = makeMotion(routes.gateToStall(spec, t.pts[0]!, stall), false, 'stallPark');
    if (s.gate.entryTruck === t.id) s.gate.entryTruck = null;
  } else {
    t.motion = makeMotion(routes.dockToStall(spec, t.pts[0]!, stall), false, 'stallPark');
    undock(ctx, t);
  }
  t.goal = { kind: 'stall', stall };
  setTruckStatus(t, 'queued', s.time);
  t.note = `Heading to staging bay ${stall + 1}`;
  if (!isSet(t.waitStartAt)) t.waitStartAt = s.time;
  return true;
}

/** Free the dock a truck is leaving. */
export function undock(ctx: SimContext, t: Truck): void {
  const { s } = ctx;
  if (t.assignedDock) {
    const d = s.docks[t.assignedDock];
    if (d && d.truckId === t.id) {
      d.truckId = null;
      if (d.status !== 'offline') d.status = 'available';
    }
  }
  t.assignedDock = null;
  t.dockedAt = NOT_SET;
}

/** Leave the site from wherever the truck rests. */
export function sendToExit(ctx: SimContext, t: Truck): boolean {
  const { s } = ctx;
  const rest = truckAtRest(t);
  const spec = specOf(t);
  if (rest === 'gate') {
    t.motion = makeMotion(routes.gateToExitGate(spec, t.pts[0]!), false, 'exitGate');
    if (s.gate.entryTruck === t.id) s.gate.entryTruck = null;
  } else if (rest === 'stall') {
    t.motion = makeMotion(routes.stallToExitGate(spec, t.stall!, t.pts[0]!), false, 'exitGate');
    releaseStall(ctx, t);
  } else if (rest === 'dock') {
    t.motion = makeMotion(routes.dockToExitGate(spec, t.pts[0]!), false, 'exitGate');
    undock(ctx, t);
  } else return false;
  // a truck that was queued for a dock gives up its place
  for (const d of Object.values(s.docks)) d.queue = d.queue.filter((q) => q !== t.id);
  if (t.assignedDock) {
    const d = s.docks[t.assignedDock];
    if (d && d.truckId === t.id) {
      d.truckId = null;
      if (d.status !== 'offline') d.status = 'available';
    }
    t.assignedDock = null;
  }
  t.goal = { kind: 'exit' };
  setTruckStatus(t, 'leaving', s.time);
  t.note = 'Leaving the site';
  if (isSet(t.waitStartAt)) {
    t.waitTotal += s.time - t.waitStartAt;
    t.waitStartAt = NOT_SET;
  }
  return true;
}

// ---------------------------------------------------------------------------
// System
// ---------------------------------------------------------------------------

export function truckSystem(ctx: SimContext): void {
  const { s } = ctx;
  const trucks = Object.values(s.trucks);
  for (const t of trucks) {
    // trucks enter at the end of the public road one at a time: a truck due
    // while the entry point is still occupied waits off-map (the road queue)
    if ((t.status === 'scheduled' || t.status === 'delayed') && s.time >= t.spawnAt && spawnPointClear(ctx, t)) spawn(ctx, t);
  }
  const live = trucks.filter((t) => t.spawned);
  for (const t of live) {
    if (!s.trucks[t.id]) continue; // despawned this tick
    if (t.motion) drive(ctx, t, live);
    else idleLogic(ctx, t);
  }
  updateBarriers(ctx, live);
}

/** Is the road entry for this truck free of other vehicles? */
function spawnPointClear(ctx: SimContext, t: Truck): boolean {
  const chain = routes.roadSpawnChain(specOf(t), t.fromSide);
  const head = chain[0]!;
  const tail = chain[chain.length - 1]!;
  const clearance = TRUCK.spawnClearance;
  for (const o of Object.values(ctx.s.trucks)) {
    if (!o.spawned || o === t) continue;
    for (const p of o.pts) {
      if (dist(p, head) < clearance || dist(p, tail) < clearance) return false;
    }
  }
  return true;
}

function spawn(ctx: SimContext, t: Truck): void {
  const { s } = ctx;
  const spec = specOf(t);
  t.spawned = true;
  t.pts = routes.roadSpawnChain(spec, t.fromSide);
  t.prevPts = t.pts.map((p) => ({ ...p }));
  t.motion = makeMotion(routes.roadToGate(spec, t.fromSide, t.pts[0]!), false, 'gateStop');
  t.speed = TRUCK.roadSpeed * 0.85;
  setTruckStatus(t, 'approaching', s.time);
  t.note = 'On the road to the gate';
  const sh = s.shipments[t.shipmentId];
  if (sh && sh.type === 'inbound' && sh.status === 'inTransit') sh.status = 'arriving';
}

function idleLogic(ctx: SimContext, t: Truck): void {
  const { s, mods } = ctx;
  switch (t.status) {
    case 'waitingAtGate': {
      if (!t.checkedIn) {
        t.note = 'Checking in at the gate';
        if (s.time - t.statusSince >= TRUCK.checkInTime * mods.checkIn * gateFactor(s)) {
          t.checkedIn = true;
          t.gateInAt = s.time;
          t.timer = s.time;
          if (!isSet(t.waitStartAt)) t.waitStartAt = s.time;
          ctx.fx.push({ type: 'sound', id: 'click' });
        }
        return;
      }
      if (t.assignedDock && !t.hold) {
        const d = s.docks[t.assignedDock];
        if (d && d.status !== 'offline' && (!d.truckId || d.truckId === t.id)) {
          dispatchToDock(ctx, t);
          return;
        }
        // its dock is busy: wait in staging instead of blocking the gate
        if (sendToStall(ctx, t)) return;
      }
      if (t.tutorial) {
        t.note = 'Waiting for your dock assignment';
        return;
      }
      const waited = s.time - t.timer;
      if (t.hold || waited >= TRUCK.gateDecisionWindow) {
        if (sendToStall(ctx, t)) return;
        t.note = 'Staging is full: waiting at the gate';
      } else {
        t.note = 'Checked in, waiting for a dock';
      }
      return;
    }
    case 'queued': {
      if (t.stall === null) return;
      if (t.assignedDock && !t.hold) {
        const d = s.docks[t.assignedDock];
        if (d && d.status !== 'offline' && (!d.truckId || d.truckId === t.id)) {
          dispatchToDock(ctx, t);
          return;
        }
        t.note = d?.status === 'offline' ? `Dock ${d.number} is offline` : `Queued for Dock ${d?.number ?? '?'}`;
      } else {
        t.note = t.hold ? 'On hold in staging' : 'Waiting for a free dock';
      }
      return;
    }
    case 'leaving': {
      // stopped at the exit barrier for check-out
      if (s.time - t.timer >= TRUCK.exitCheckTime * gateFactor(s)) leaveSite(ctx, t);
      return;
    }
    default:
      return;
  }
}

function leaveSite(ctx: SimContext, t: Truck): void {
  const { s } = ctx;
  if (isSet(t.gateInAt)) {
    const minutes = ((s.time - t.gateInAt) / SIM_SECONDS_PER_GAME_MINUTE);
    s.metrics.turnaroundSamples.push(minutes);
    if (s.metrics.turnaroundSamples.length > 24) s.metrics.turnaroundSamples.shift();
    s.metrics.waitSamples.push(t.waitTotal / SIM_SECONDS_PER_GAME_MINUTE);
    if (s.metrics.waitSamples.length > 24) s.metrics.waitSamples.shift();
  }
  if (t.direction === 'outbound') s.metrics.outboundTrucksToday++;
  else s.metrics.inboundTrucksToday++;
  const sh = s.shipments[t.shipmentId];
  if (sh && sh.type === 'outbound' && sh.status !== 'delivered' && sh.status !== 'cancelled') {
    sh.status = 'inTransit';
    sh.steps.transit = s.time;
    if (sh.steps.loaded === null) sh.steps.loaded = s.time;
    sh.deliverAt = s.time + sh.transitTime;
  }
  t.motion = makeMotion(routes.exitToRoad(t.pts[0]!, t.exitSide), false, 'despawn');
  t.note = t.direction === 'outbound' ? `On the way to ${t.destination}` : 'Returning to the carrier';
  if (t.direction === 'outbound') setTruckStatus(t, 'inTransit', s.time);
}

function despawn(ctx: SimContext, t: Truck): void {
  const { s } = ctx;
  for (const pid of t.cargo) delete s.pallets[pid];
  t.cargo = [];
  for (const d of Object.values(s.docks)) {
    d.queue = d.queue.filter((q) => q !== t.id);
    if (d.truckId === t.id) {
      d.truckId = null;
      if (d.status !== 'offline') d.status = 'available';
    }
  }
  if (t.stall !== null && s.stalls[t.stall] === t.id) s.stalls[t.stall] = null;
  if (s.gate.entryTruck === t.id) s.gate.entryTruck = null;
  delete s.trucks[t.id];
}

function arrive(ctx: SimContext, t: Truck): void {
  const { s } = ctx;
  const m = t.motion!;
  const spec = specOf(t);
  t.motion = null;
  t.speed = 0;
  switch (m.onArrive) {
    case 'gateStop':
      setTruckStatus(t, 'waitingAtGate', s.time);
      s.gate.entryTruck = t.id;
      t.note = 'Checking in at the gate';
      break;
    case 'stallPark':
      if (t.stall !== null) t.pts = routes.stallChain(spec, t.stall);
      setTruckStatus(t, 'queued', s.time);
      if (!isSet(t.waitStartAt)) t.waitStartAt = s.time;
      break;
    case 'dockApproach': {
      const n = t.pts.length;
      const rear = t.pts[n - 1]!;
      const backward = norm(sub(rear, t.pts[n - 2]!));
      const path = routes.reverseIntoDock(spec, rear, backward, m.dockX);
      t.motion = makeMotion(path, true, 'docked');
      t.motion.docking = true;
      t.motion.dockX = m.dockX;
      setTruckStatus(t, 'docking', s.time);
      t.note = `Reversing onto Dock ${t.assignedDock?.slice(1) ?? ''}`;
      ctx.fx.push({ type: 'sound', id: 'reverseBeep', x: rear.x, z: rear.z });
      break;
    }
    case 'docked': {
      t.pts = routes.dockedChain(spec, m.dockX);
      t.dockedAt = s.time;
      t.lastProgressAt = s.time;
      setTruckStatus(t, t.direction === 'inbound' ? 'unloading' : 'loading', s.time);
      const d = t.assignedDock ? s.docks[t.assignedDock] : undefined;
      if (d) {
        if (d.status !== 'offline') d.status = 'occupied';
        d.trucksToday++;
      }
      const sh = s.shipments[t.shipmentId];
      if (sh) {
        sh.dockId = t.assignedDock;
        if (sh.type === 'inbound') sh.status = 'unloading';
      }
      t.note = t.direction === 'inbound' ? 'Docked, waiting for forklifts' : 'Docked, loading';
      ctx.fx.push({ type: 'sound', id: 'loadClunk', x: m.dockX, z: -13 });
      break;
    }
    case 'exitGate':
      t.timer = s.time;
      t.note = 'Checking out';
      break;
    case 'despawn':
      despawn(ctx, t);
      break;
    default:
      break;
  }
}

// ---------------------------------------------------------------------------
// Driving
// ---------------------------------------------------------------------------

function drive(ctx: SimContext, t: Truck, all: Truck[]): void {
  const { s, dt, mods } = ctx;
  const m = t.motion!;
  const spec = specOf(t);
  const total = m.cum[m.cum.length - 1]!;
  const remaining = Math.max(0, total - m.s);
  const lead = m.reverse ? t.pts[t.pts.length - 1]! : t.pts[0]!;
  const onRoad = lead.z > LANES.road.z - LANES.road.half - 1.5;

  // YT-1 standing beside the door guides a reversing truck in faster (and it gets going sooner)
  const assist = m.reverse && t.status === 'docking' && tractorAssisting(s, t.assignedDock) ? TRACTOR.assist : 1;
  let vmax = m.reverse ? TRUCK.reverseSpeed * mods.docking * assist : onRoad ? TRUCK.roadSpeed : TRUCK.yardSpeed * mods.yardSpeed;
  if (!m.reverse) {
    const turn = turnAhead(m.path, m.cum, m.s, 10);
    vmax = Math.min(vmax, lerp(vmax, 2.6, clamp(turn / (Math.PI / 2), 0, 1)));
  }
  const ghostOf = s.time < t.ghostUntil ? t.ghostOf ?? null : null;
  const hit = obstacleAhead(t, spec, m, all, ghostOf, s.yard?.tractor ?? null);
  const obstacle = hit ? hit.d : Infinity;
  const endStop = Math.sqrt(2 * TRUCK.decel * remaining) + 0.4;
  const obsStop = obstacle === Infinity ? Infinity : Math.sqrt(2 * TRUCK.decel * Math.max(0, obstacle - TRUCK.followGap));
  const target = Math.min(vmax, endStop, obsStop);
  if (t.speed < target) t.speed = Math.min(target, t.speed + TRUCK.accel * assist * dt);
  else t.speed = Math.max(target, t.speed - TRUCK.decel * 1.6 * dt);

  if (hit && obsStop < 0.2 && remaining > 0.3) {
    t.blockedFor += dt;
    t.blockedBy = hit.id;
    // Deadlock breaker: after a while a blocked truck may pass through the
    // vehicle in its way. In single-file lines (gate approach, exit) trucks
    // wait their turn, unless the blockers form a cycle (two queues merging),
    // in which case exactly one truck of the cycle goes first. The yard
    // tractor normally backs off first (yardSystem); this is the last resort.
    if (t.blockedFor > TRUCK.ghostAfter && (!hit.truck || !singleFile(t, hit.truck) || cycleLeader(s, t))) {
      t.ghostUntil = s.time + 4;
      t.ghostOf = hit.id;
      t.blockedFor = 0;
      t.blockedBy = null;
    }
  } else {
    t.blockedFor = 0;
    t.blockedBy = null;
  }

  const ds = Math.min(t.speed * dt, remaining);
  m.s += ds;
  moveChain(t, spec, m, ds);
  if (m.s >= total - 1e-3) arrive(ctx, t);
}

/** Position the lead point on the path and drag the rest of the chain. */
function moveChain(t: Truck, spec: TruckSpec, m: NonNullable<Truck['motion']>, ds: number): void {
  const smp = sampleAt(m.path, m.cum, m.s);
  const n = t.pts.length;
  const links = spec.links;
  const total = m.cum[m.cum.length - 1]!;
  const kappa = m.reverse ? 2.2 : 0.7;
  if (!m.reverse) {
    t.pts[0] = smp.p;
    let dir = smp.t;
    for (let i = 1; i < n; i++) {
      t.pts[i] = drag(t.pts[i - 1]!, t.pts[i]!, links[i - 1]!, dir, kappa, ds);
      dir = norm(sub(t.pts[i - 1]!, t.pts[i]!));
    }
  } else {
    t.pts[n - 1] = smp.p;
    let dir = smp.t; // direction of travel of the rear
    for (let i = n - 2; i >= 0; i--) {
      t.pts[i] = drag(t.pts[i + 1]!, t.pts[i]!, links[i]!, dir, kappa, ds);
      dir = norm(sub(t.pts[i + 1]!, t.pts[i]!));
    }
  }
  // Final-approach assist: pull the trailing points onto the straight line behind the lead.
  const remaining = total - m.s;
  if (remaining < 9) {
    const end = sampleAt(m.path, m.cum, total);
    const w = m.docking ? smoothstep(9, 0, remaining) * 0.35 : smoothstep(9, 0, remaining) * 0.12;
    if (w > 0) {
      const leadIdx = m.reverse ? n - 1 : 0;
      const step = m.reverse ? -1 : 1;
      let acc = 0;
      for (let k = 1; k < n; k++) {
        const idx = leadIdx + step * k;
        acc += links[m.reverse ? idx : idx - 1]!;
        const ideal = { x: t.pts[leadIdx]!.x - end.t.x * acc, z: t.pts[leadIdx]!.z - end.t.z * acc };
        const p = t.pts[idx]!;
        t.pts[idx] = { x: p.x + (ideal.x - p.x) * w, z: p.z + (ideal.z - p.z) * w };
      }
    }
  }
}

/**
 * Drag `follower` behind `leader` at distance `len`. `leaderDir` is the
 * leader's direction of travel; `kappa` adds alignment beyond the plain
 * tractrix so trailers straighten out a little faster than physics would.
 */
function drag(leader: Vec2, follower: Vec2, len: number, leaderDir: Vec2, kappa: number, ds: number): Vec2 {
  let ux = follower.x - leader.x;
  let uz = follower.z - leader.z;
  const d = Math.hypot(ux, uz) || 1e-6;
  ux /= d;
  uz /= d;
  const k = 1 - Math.exp((-kappa * ds) / len);
  ux = ux + (-leaderDir.x - ux) * k;
  uz = uz + (-leaderDir.z - uz) * k;
  const l = Math.hypot(ux, uz) || 1e-6;
  return { x: leader.x + (ux / l) * len, z: leader.z + (uz / l) * len };
}

/** Body segments (bumper to bumper) of a truck for collision tests. */
export function truckBody(t: Truck): Vec2[] {
  const spec = specOf(t);
  const n = t.pts.length;
  const f = t.pts[0]!;
  const f2 = t.pts[1]!;
  const r = t.pts[n - 1]!;
  const r2 = t.pts[n - 2]!;
  const fd = norm(sub(f, f2));
  const rd = norm(sub(r, r2));
  const front = { x: f.x + fd.x * spec.frontOverhang, z: f.z + fd.z * spec.frontOverhang };
  const rear = { x: r.x + rd.x * spec.rearOverhang, z: r.z + rd.z * spec.rearOverhang };
  return [front, ...t.pts.slice(1, n - 1), rear];
}

/** Is `t` part of a blocking cycle, and the one (lowest id) that should break it? */
function cycleLeader(s: SimContext['s'], t: Truck): boolean {
  const ids: string[] = [t.id];
  let cur = t.blockedBy ?? null;
  for (let k = 0; k < 16 && cur; k++) {
    if (cur === t.id) return ids.every((id) => id >= t.id);
    ids.push(cur);
    cur = s.trucks[cur]?.blockedBy ?? null;
  }
  return false;
}

/** Both trucks are in the same one-way queue (road → gate, or check-out → road). */
function singleFile(t: Truck, by: Truck): boolean {
  const gateLine = (x: Truck) => x.status === 'approaching' || x.status === 'waitingAtGate';
  const exitLine = (x: Truck) => x.status === 'leaving' || x.status === 'inTransit';
  return (gateLine(t) && gateLine(by)) || (exitLine(t) && exitLine(by));
}

/** Distance along our path to the first other vehicle in the way, and which one (`truck` is null for the yard tractor). */
function obstacleAhead(
  t: Truck,
  spec: TruckSpec,
  m: NonNullable<Truck['motion']>,
  all: Truck[],
  ignore: string | null,
  tractor: YardTractor | null,
): { d: number; id: string; truck: Truck | null } | null {
  const lookahead = Math.min(28, (t.speed * t.speed) / (2 * TRUCK.decel) + 9);
  const leadOffset = m.reverse ? spec.rearOverhang : spec.frontOverhang;
  const lead = m.reverse ? t.pts[t.pts.length - 1]! : t.pts[0]!;
  const others: { body: Vec2[]; half: number; id: string; truck: Truck | null }[] = [];
  for (const o of all) {
    if (o === t || !o.spawned || !o.pts.length || o.id === ignore) continue;
    if (Math.abs(o.pts[0]!.x - lead.x) > 50 || Math.abs(o.pts[0]!.z - lead.z) > 50) continue;
    others.push({ body: truckBody(o), half: specOf(o).width / 2, id: o.id, truck: o });
  }
  if (tractor && tractor.id !== ignore && Math.abs(tractor.pts[0]!.x - lead.x) < 40 && Math.abs(tractor.pts[0]!.z - lead.z) < 40) {
    others.push({ body: tractorBody(tractor), half: TRACTOR.width / 2, id: tractor.id, truck: null });
  }
  if (!others.length) return null;
  const myHalf = spec.width / 2;
  const total = m.cum[m.cum.length - 1]!;
  for (let d = 0; d <= lookahead; d += 1.1) {
    if (m.s + d > total + leadOffset) break;
    const smp = sampleAt(m.path, m.cum, m.s + d);
    const p = { x: smp.p.x + smp.t.x * leadOffset, z: smp.p.z + smp.t.z * leadOffset };
    const q = { x: smp.p.x + smp.t.x * (leadOffset - 1.2), z: smp.p.z + smp.t.z * (leadOffset - 1.2) };
    for (const o of others) {
      for (let i = 1; i < o.body.length; i++) {
        if (segSegDist(q, p, o.body[i - 1]!, o.body[i]!) < myHalf + o.half + 0.25) return { d, id: o.id, truck: o.truck };
      }
    }
  }
  return null;
}

function updateBarriers(ctx: SimContext, live: Truck[]): void {
  const { s, dt } = ctx;
  let entry = false;
  let exit = false;
  for (const t of live) {
    const f = t.pts[0]!;
    if (Math.abs(f.x - LANES.spine.north) < 2.5 && f.z > LANES.gateZ - 22 && f.z < LANES.gateZ + 6 && t.checkedIn && t.motion) entry = true;
    if (t.status === 'leaving' || t.status === 'inTransit') {
      const tail = t.pts[t.pts.length - 1]!;
      const near = (p: Vec2) => Math.abs(p.x - LANES.spine.south) < 3 && Math.abs(p.z - LANES.gateZ) < 9;
      if ((near(f) || near(tail)) && (t.motion?.onArrive === 'despawn' || s.time - t.timer > TRUCK.exitCheckTime * gateFactor(s) * 0.5)) exit = true;
    }
  }
  const rate = dt * 1.8;
  s.gate.entryOpen = clamp(s.gate.entryOpen + (entry ? rate : -rate), 0, 1);
  s.gate.exitOpen = clamp(s.gate.exitOpen + (exit ? rate : -rate), 0, 1);
}

/** Trucks on site that are waiting (gate, staging or a blocked dock). */
export function waitingTrucks(trucks: Truck[]): Truck[] {
  return trucks.filter((t) => isOnSite(t) && (t.status === 'waitingAtGate' || t.status === 'queued' || t.status === 'waiting'));
}

export function truckProgress(ctx: { s: SimContext['s'] }, t: Truck): number {
  const sh = ctx.s.shipments[t.shipmentId];
  if (!sh || sh.totalPallets === 0) return 0;
  if (t.direction === 'inbound') return clamp((sh.totalPallets - t.cargo.length) / sh.totalPallets, 0, 1);
  return clamp(t.cargo.length / sh.totalPallets, 0, 1);
}

/** Remaining driving distance on the current route (for ETA readouts). */
export function routeRemaining(t: Truck): number {
  if (!t.motion) return 0;
  return Math.max(0, t.motion.cum[t.motion.cum.length - 1]! - t.motion.s);
}

export { dist, notify };
