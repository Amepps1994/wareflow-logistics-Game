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
import type { Dock, GameState, Truck, TruckStatus, Vec2, YardTractor } from '../../types/game';
import { TRUCK, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import type { TruckSpec } from '../config/vehicles';
import { HUB, LANES, STALL_XS, dockDir, dockName, dockWallZ, dockX } from '../layout/siteLayout';
import * as routes from '../layout/truckRoutes';
import type { SimContext } from '../simulation/context';
import { isDockedStatus, isOnSite, notify, specOf } from '../simulation/helpers';
import { boxGap, chainBoxes, clamp, cumulative, dist, dragFollower, lerp, norm, sampleAt, segSegDist, smoothstep, sub, turnAhead } from '../../utils/math';
import { NOT_SET, isSet } from '../../utils/format';
import { TRACTOR, tractorAssisting, tractorBody, tractorBox } from './yardSystem';
import { gateFactor } from './staffSystem';
import { addDelay } from './delaySystem';
import { officeEffects } from './officeEffects';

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

/** What a truck in staging with no dock yet is told: with the autopilot off (the guided shift, or by choice) only the player can send it to one. */
export function waitingForDockNote(s: GameState, t?: Truck): string {
  if (!s.settings.autopilot) return 'Waiting for your dock assignment';
  // held back by the autopilot (dockSystem): the racks could not take its load while an outbound truck waits
  return t?.waitCause === 'storage' ? 'Storage too full to unload: free doors go to outbound trucks first' : 'Waiting for a free dock';
}

/**
 * Is the truck parked somewhere it can be given a new destination? 'approach': standing on the north dock lane at the
 * reverse start of a hub's inbound door, waiting for the truck at it to leave (followerMayGo).
 */
export function truckAtRest(t: Truck): 'gate' | 'stall' | 'dock' | 'approach' | null {
  if (t.motion) return null;
  if (t.status === 'waitingAtGate') return t.checkedIn ? 'gate' : null;
  if (t.status === 'queued' && t.stall !== null) return 'stall';
  if (t.status === 'queued' && t.goal.kind === 'dock' && dockDir(t.goal.dockId) < 0) return 'approach';
  if (t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting') return 'dock';
  return null;
}

/**
 * A hub's inbound doors are a ring road away: a delivery queued first for one sets off while the door is still
 * another truck's, drives round and waits on the north dock lane at the door's reverse start, and backs in the
 * moment the door is handed on to it, as trucks queue at a real hub; the door no longer stands idle for the drive
 * round. It sets off once the truck before it has reached the north yard (or is at the door), so it arrives a few
 * minutes behind and never overtakes it to the reverse start. Only the eastmost inbound door takes a follower: a
 * truck waiting at a door's reverse start stands across the approach to every door east of it.
 */
export function followerMayGo(s: GameState, d: Dock, t: Truck): boolean {
  if (!laneQueueDoor(s, d) || !d.truckId || d.truckId === t.id || d.queue[0] !== t.id) return false;
  const holder = s.trucks[d.truckId];
  return !holder || holder.status !== 'movingToDock' || holder.pts[0]!.z < HUB.northApron.z1;
}

/** An inbound door at a hub that can take a follower now: a truck has it and nobody is queued for it yet. */
export function northLaneQueue(s: GameState, d: Dock): boolean {
  return laneQueueDoor(s, d) && !!d.truckId && d.queue.length === 0;
}

/** The inbound door whose reverse start is east of every other's: the one a truck may queue at on the north lane. */
function laneQueueDoor(s: GameState, d: Dock): boolean {
  if (d.side !== 'north' || d.status === 'offline') return false;
  const x = dockX(d.id);
  return !Object.values(s.docks).some((o) => o.side === 'north' && o.id !== d.id && dockX(o.id) > x);
}

/**
 * Start driving towards the reserved dock from the gate or a stall. To a hub's inbound door another truck is still
 * unloading at, with this one first in its queue, the truck sets off anyway and waits on the north dock lane
 * (followerMayGo); from that wait it backs in once the door is its.
 */
export function dispatchToDock(ctx: SimContext, t: Truck): boolean {
  const { s } = ctx;
  const dockId = t.assignedDock;
  if (!dockId) return false;
  const d = s.docks[dockId];
  if (!d || d.status === 'offline') return false;
  const rest = truckAtRest(t);
  if (rest === 'approach') {
    if (d.truckId !== t.id) return false;
    startReverse(ctx, t);
    return true;
  }
  if (rest !== 'gate' && rest !== 'stall') return false;
  const follower = !!d.truckId && d.truckId !== t.id;
  if (follower && !followerMayGo(s, d, t)) return false;
  const spec = specOf(t);
  const dx = dockX(dockId);
  const dir = dockDir(dockId);
  if (!follower) {
    d.truckId = t.id;
    d.status = 'reserved';
    d.queue = d.queue.filter((q) => q !== t.id);
  }
  let path: Vec2[];
  if (rest === 'gate') {
    path = routes.gateToDock(spec, t.pts[0]!, dx, dir).path;
    if (s.gate.entryTruck === t.id) s.gate.entryTruck = null;
  } else {
    path = routes.stallToDock(spec, t.stall!, t.pts[0]!, dx, dir).path;
    releaseStall(ctx, t);
  }
  t.motion = makeMotion(path, false, 'dockApproach');
  t.motion.dockX = dx;
  t.goal = { kind: 'dock', dockId };
  setTruckStatus(t, 'movingToDock', s.time);
  t.note = follower ? `Heading round to queue for ${dockName(d)}` : `Heading to ${dockName(d)}`;
  if (isSet(t.waitStartAt)) {
    t.waitTotal += s.time - t.waitStartAt;
    t.waitStartAt = NOT_SET;
  }
  return true;
}

/** From the end of the approach (or the wait there on the north dock lane), reverse onto the door. */
function startReverse(ctx: SimContext, t: Truck): void {
  const { s } = ctx;
  const spec = specOf(t);
  const dockId = t.assignedDock!;
  const n = t.pts.length;
  const rear = t.pts[n - 1]!;
  const backward = norm(sub(rear, t.pts[n - 2]!));
  const dx = dockX(dockId);
  const path = routes.reverseIntoDock(spec, rear, backward, dx, dockDir(dockId));
  t.motion = makeMotion(path, true, 'docked');
  t.motion.docking = true;
  t.motion.dockX = dx;
  setTruckStatus(t, 'docking', s.time);
  const d = s.docks[dockId];
  t.note = `Reversing onto ${d ? dockName(d) : 'the dock'}`;
  if (isSet(t.waitStartAt)) {
    t.waitTotal += s.time - t.waitStartAt;
    t.waitStartAt = NOT_SET;
  }
  ctx.fx.push({ type: 'sound', id: 'reverseBeep', x: rear.x, z: rear.z });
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
    t.motion = makeMotion(routes.dockToStall(spec, t.pts[0]!, stall, t.assignedDock ? dockDir(t.assignedDock) : 1), false, 'stallPark');
    pullOut(ctx, t);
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

/**
 * Pull out of a dock. The dock stays held (reserved) until the truck is clear
 * of the door's approach (releaseClearedDock): handing it over at once let
 * the next truck pull up across the way out and box the leaving one in.
 */
function pullOut(ctx: SimContext, t: Truck): void {
  const d = t.assignedDock ? ctx.s.docks[t.assignedDock] : undefined;
  if (d && d.truckId === t.id) {
    t.clearingDock = d.id;
    if (d.status !== 'offline') d.status = 'reserved';
  }
  t.assignedDock = null;
  t.dockedAt = NOT_SET;
}

/** Room a truck pulling out leaves along the lane before its dock is handed on (m), and the longest it may hold it (sim s). */
const CLEAR_OF_DOCK = { metres: 13, maxHold: 90 };

/**
 * Hand a dock on once the truck that pulled out of it is clear of its approach (heading east along the dock lane, or
 * gone; from a north door, heading west along the north dock lane).
 */
function releaseClearedDock(s: SimContext['s'], t: Truck): void {
  if (!t.clearingDock) return;
  const x = dockX(t.clearingDock);
  const north = dockDir(t.clearingDock) < 0;
  const away = (p: Vec2) => (north ? p.x < x - CLEAR_OF_DOCK.metres || p.z < HUB.northLane.west - 3 : p.x > x + CLEAR_OF_DOCK.metres || p.z > LANES.dock.east + 3);
  const clear = !t.spawned || t.pts.every(away) || s.time - t.statusSince > CLEAR_OF_DOCK.maxHold;
  if (!clear) return;
  const d = s.docks[t.clearingDock];
  if (d && d.truckId === t.id) {
    d.truckId = null;
    if (d.status !== 'offline') d.status = 'available';
  }
  t.clearingDock = null;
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
    t.motion = makeMotion(routes.dockToExitGate(spec, t.pts[0]!, t.assignedDock ? dockDir(t.assignedDock) : 1), false, 'exitGate');
    pullOut(ctx, t);
  } else if (rest === 'approach') {
    // from the wait on the north dock lane: on along it and round to the exit
    t.motion = makeMotion(routes.dockToExitGate(spec, t.pts[0]!, -1), false, 'exitGate');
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
    if (t.clearingDock) releaseClearedDock(s, t);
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
        // a delivery whose shipping notice the office booked in ahead checks in quicker
        const advised = t.direction === 'inbound' && s.shipments[t.shipmentId]?.advised ? mods.advisedCheckIn : 1;
        if (s.time - t.statusSince >= TRUCK.checkInTime * mods.checkIn * advised * gateFactor(s)) {
          t.checkedIn = true;
          t.gateInAt = s.time;
          t.timer = s.time;
          // a delivery's arrival (and its paperwork, for one booked before it was kept)
          const ship = s.shipments[t.shipmentId];
          if (ship?.type === 'inbound') {
            ship.steps.arrived ??= s.time;
            ship.steps.recorded ??= ship.steps.confirmed ?? s.time;
          }
          if (!isSet(t.waitStartAt)) t.waitStartAt = s.time;
          // time it lost on the public road (traffic events), and to the weather
          if (t.delayMinutes > 0) addDelay(s, t, 'road', t.delayMinutes * SIM_SECONDS_PER_GAME_MINUTE);
          if (t.weatherMinutes) addDelay(s, t, 'weather', t.weatherMinutes * SIM_SECONDS_PER_GAME_MINUTE);
          ctx.fx.push({ type: 'sound', id: 'click' });
        }
        return;
      }
      if (t.assignedDock && !t.hold) {
        const d = s.docks[t.assignedDock];
        if (d && d.status !== 'offline' && (!d.truckId || d.truckId === t.id || followerMayGo(s, d, t))) {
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
      if (t.stall === null) {
        // waiting on the north dock lane for a hub's inbound door: back in once it is this truck's
        if (truckAtRest(t) === 'approach' && t.assignedDock) {
          const d = s.docks[t.assignedDock];
          if (d && d.status !== 'offline' && d.truckId === t.id) dispatchToDock(ctx, t);
          else t.note = d ? `Waiting on the north lane for ${dockName(d)}` : 'Waiting on the north lane';
        }
        return;
      }
      if (t.assignedDock && !t.hold) {
        const d = s.docks[t.assignedDock];
        if (d && d.status !== 'offline' && (!d.truckId || d.truckId === t.id || followerMayGo(s, d, t))) {
          dispatchToDock(ctx, t);
          return;
        }
        t.note = d?.status === 'offline' ? `${dockName(d)} is offline` : d ? `Queued for ${dockName(d)}` : 'Queued for a dock';
      } else {
        t.note = t.hold ? 'On hold in staging' : waitingForDockNote(s, t);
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
    // shipping and documenting: logistics coordinators send its documents and tracking to the customer
    if (officeEffects(s).advised && !sh.collection) sh.tracking = true;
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
      const d = t.assignedDock ? s.docks[t.assignedDock] : undefined;
      if (d && d.truckId && d.truckId !== t.id) {
        const holder = s.trucks[d.truckId];
        const settled = !!holder && (holder.status === 'docking' || isDockedStatus(holder) || holder.clearingDock === d.id || holder.status === 'leaving');
        if (holder && !settled) {
          // a follower here before the door's own truck (which would otherwise wait behind it for ever): the door is
          // its, and the other backs in after it
          d.queue = [holder.id, ...d.queue.filter((q) => q !== t.id && q !== holder.id)];
        } else {
          // the door is still another truck's: wait here on the north dock lane for it (followerMayGo)
          setTruckStatus(t, 'queued', s.time);
          t.note = `Waiting on the north lane for ${dockName(d)}`;
          if (!isSet(t.waitStartAt)) t.waitStartAt = s.time;
          break;
        }
      }
      if (d && d.truckId !== t.id) {
        d.truckId = t.id;
        if (d.status !== 'offline') d.status = 'reserved';
        d.queue = d.queue.filter((q) => q !== t.id);
      }
      startReverse(ctx, t);
      break;
    }
    case 'docked': {
      t.pts = routes.dockedChain(spec, m.dockX, t.assignedDock ? dockDir(t.assignedDock) : 1);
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
      ctx.fx.push({ type: 'sound', id: 'loadClunk', x: m.dockX, z: t.assignedDock ? dockWallZ(t.assignedDock) + dockDir(t.assignedDock) : -13 });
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
  let vmax = m.reverse ? TRUCK.reverseSpeed * mods.docking * assist : onRoad ? TRUCK.roadSpeed * mods.roadSpeed : TRUCK.yardSpeed * mods.yardSpeed;
  if (!m.reverse) {
    const turn = turnAhead(m.path, m.cum, m.s, 10);
    vmax = Math.min(vmax, lerp(vmax, 2.6, clamp(turn / (Math.PI / 2), 0, 1)));
  }
  const ghostOf = s.time < t.ghostUntil ? t.ghostOf ?? null : null;
  const tractor = s.yard?.tractor ?? null;
  let hit = obstacleAhead(t, spec, m, all, ghostOf, tractor);
  if (tractor && ghostOf !== tractor.id) {
    const reach = Math.min(16, (t.speed * t.speed) / (2 * TRUCK.decel) + TRUCK.followGap + 4);
    const d = tractorInSweep(t, tractor, reach);
    if (d < (hit?.d ?? Infinity)) hit = { d, id: tractor.id, truck: null };
  }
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
  advanceChain(t.pts, spec, m, m.s, ds);
  if (m.s >= total - 1e-3) arrive(ctx, t);
}

/** Put the lead point at distance `at` along the path (having moved `ds`) and drag the rest of the chain `pts` behind it. */
function advanceChain(pts: Vec2[], spec: TruckSpec, m: NonNullable<Truck['motion']>, at: number, ds: number): void {
  const smp = sampleAt(m.path, m.cum, at);
  const n = pts.length;
  const links = spec.links;
  const total = m.cum[m.cum.length - 1]!;
  const kappa = m.reverse ? 2.2 : 0.7;
  if (!m.reverse) {
    pts[0] = smp.p;
    let dir = smp.t;
    for (let i = 1; i < n; i++) {
      pts[i] = dragFollower(pts[i - 1]!, pts[i]!, links[i - 1]!, dir, kappa, ds);
      dir = norm(sub(pts[i - 1]!, pts[i]!));
    }
  } else {
    pts[n - 1] = smp.p;
    let dir = smp.t; // direction of travel of the rear
    for (let i = n - 2; i >= 0; i--) {
      pts[i] = dragFollower(pts[i + 1]!, pts[i]!, links[i]!, dir, kappa, ds);
      dir = norm(sub(pts[i + 1]!, pts[i]!));
    }
  }
  // Final-approach assist: pull the trailing points onto the straight line behind the lead.
  const remaining = total - at;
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
        const ideal = { x: pts[leadIdx]!.x - end.t.x * acc, z: pts[leadIdx]!.z - end.t.z * acc };
        const p = pts[idx]!;
        pts[idx] = { x: p.x + (ideal.x - p.x) * w, z: p.z + (ideal.z - p.z) * w };
      }
    }
  }
}

/** Step used to predict a truck's motion: about one tick's travel at yard speed, as drive() moves it. */
const SWEEP_SUBSTEP = 0.15;

/**
 * The outlines (bumper to bumper) the truck will have over the next `metres`
 * of its path, one every `every` metres, with the trailer's swing on turns —
 * its motion replayed on a copy, exactly as drive() will move it.
 */
export function truckSweep(t: Truck, metres: number, every = 0.5): { d: number; body: Vec2[] }[] {
  const m = t.motion;
  if (!m) return [];
  const spec = specOf(t);
  const total = m.cum[m.cum.length - 1]!;
  const ghost: Truck = { ...t, pts: t.pts.map((p) => ({ ...p })) };
  const out: { d: number; body: Vec2[] }[] = [];
  let at = m.s;
  let d = 0;
  let mark = every;
  while (d < metres - 1e-9 && at < total - 1e-9) {
    const ds = Math.min(SWEEP_SUBSTEP, total - at, metres - d);
    at += ds;
    d += ds;
    advanceChain(ghost.pts, spec, m, at, ds);
    if (d >= mark - 1e-9 || at >= total - 1e-9 || d >= metres - 1e-9) {
      out.push({ d, body: truckBody(ghost) });
      mark = d + every;
    }
  }
  return out;
}

/** Clearance a truck keeps from YT-1's body, trailer swing included (m). */
const TRACTOR_CLEARANCE = 0.08;

/**
 * Distance along its path the truck can go before any part of it — the
 * trailer swinging out on a turn included — would touch YT-1, or Infinity.
 * (obstacleAhead only looks along the path of the lead axle.)
 */
function tractorInSweep(t: Truck, tractor: YardTractor | null, metres: number): number {
  if (!tractor) return Infinity;
  const lead = t.pts[0]!;
  if (Math.abs(tractor.pts[0]!.x - lead.x) > 32 || Math.abs(tractor.pts[0]!.z - lead.z) > 32) return Infinity;
  const yt = tractorBox(tractor);
  const half = specOf(t).width / 2;
  const touching = (body: Vec2[]) => chainBoxes(body, half).some((b) => boxGap(b, yt) < TRACTOR_CLEARANCE);
  // already touching (YT-1 passing through): leave that to the deadlock rules
  if (touching(truckBody(t))) return Infinity;
  for (const step of truckSweep(t, metres)) if (touching(step.body)) return Math.max(0, step.d - 0.5);
  return Infinity;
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

/**
 * Both trucks are in the same one-way queue (road → gate, or check-out → road), or the one in the way is backing
 * onto the door both are for (a follower on a hub's north lane waits for it to clear the lane).
 */
function singleFile(t: Truck, by: Truck): boolean {
  const gateLine = (x: Truck) => x.status === 'approaching' || x.status === 'waitingAtGate';
  const exitLine = (x: Truck) => x.status === 'leaving' || x.status === 'inTransit';
  const sameDoor = t.goal.kind === 'dock' && by.goal.kind === 'dock' && t.goal.dockId === by.goal.dockId && by.status === 'docking';
  return (gateLine(t) && gateLine(by)) || (exitLine(t) && exitLine(by)) || sameDoor;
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
