/**
 * ForkliftSystem — executes compiled steps, moves forklifts, handles zone
 * locks, battery drain/charging, pallet transfers and idle behaviour.
 */
import type { Forklift, ForkliftStatus, ForkliftStep, GameState, Task, Vec2 } from '../../types/game';
import { ECONOMY, FORKLIFT, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { product } from '../../data/products';
import { INTERIOR } from '../layout/siteLayout';
import type { SimContext } from '../simulation/context';
import { forkliftBaseSpeed } from '../simulation/context';
import { findStageSlot, notify, palletWorldPos } from '../simulation/helpers';
import { chooseStorageSlot, recordDemand } from './slottingSystem';
import { angleDiff, approachAngle, clamp } from '../../utils/math';
import { LOOK_AHEAD, canWaitHere, cancelTask, chargeSteps, compileDropSteps, dropLocks, forkliftAvailable, giveWaySteps, leaveCharger, leaveQueue, parkSteps, queueSpotSteps } from './taskSystem';
import { canWork, checkerAt, crewed, doorPace, operatorPace } from './staffSystem';
import { STAFF } from '../config/staff';

export function forkliftSystem(ctx: SimContext): void {
  const { s, dt } = ctx;
  const all = Object.values(s.forklifts);
  for (const f of all) {
    f.totalTime += dt;
    if (f.brokenUntil > s.time) {
      f.status = 'broken';
      f.speed = 0;
      continue;
    }
    if (f.status === 'broken') {
      f.status = 'idle';
      notify(ctx, 'success', `${f.id} repaired`, 'Back in service.', { kind: 'forklift', id: f.id }, false);
    }
    execute(ctx, f, all);
    // battery
    const moving = f.speed > 0.05;
    const step = f.steps[f.stepIndex];
    const lifting = step?.op === 'fork';
    const drain = (moving ? FORKLIFT.drainMove : lifting ? FORKLIFT.drainLift : FORKLIFT.drainIdle) * ctx.mods.batteryDrain * operatorPace(s, f).drain;
    // charging, or plugged in at a charger after a charge: no drain
    const plugged = !!f.chargerId && !f.steps.length && atCharger(ctx, f);
    if (step?.op !== 'charge' && !plugged) f.battery = clamp(f.battery - drain * dt, 0, 100);
    f.status = deriveStatus(ctx, f);
    const busy = f.status !== 'idle' && f.status !== 'charging' && f.status !== 'broken';
    if (busy) f.busyTime += dt;
    // efficiency: busy share with a ~5 game-minute memory, scaled by battery health
    const k = 1 - Math.exp(-dt / (SIM_SECONDS_PER_GAME_MINUTE * 5));
    f.efficiency += ((busy ? 1 : 0) * (0.75 + 0.25 * (f.battery / 100)) - f.efficiency) * k;
  }
  if (s.tick % 10 === 0) idleBehaviour(ctx, all);
}

function execute(ctx: SimContext, f: Forklift, all: Forklift[]): void {
  // a queue place is kept only while the forklift is actually at that lane's acquire step
  const now = f.steps[f.stepIndex];
  if (f.waitingFor && !(now?.op === 'acquire' && now.zone === f.waitingFor)) leaveQueue(ctx.s, f);
  if (now?.op !== 'drive') f.blockedBy = null;
  // nobody aboard: it only finishes charging
  if (!crewed(ctx.s, f) && f.steps[f.stepIndex]?.op !== 'charge') {
    f.speed = 0;
    return;
  }
  let guard = 0;
  while (f.stepIndex < f.steps.length && guard++ < 6) {
    const step = f.steps[f.stepIndex]!;
    const r = runStep(ctx, f, step, all);
    if (r === 'wait') return;
    f.stepIndex++;
    f.stepProgress = 0;
    if (r === 'doneYield') return;
  }
  if (f.steps.length && f.stepIndex >= f.steps.length) {
    f.steps = [];
    f.stepIndex = 0;
    f.stepProgress = 0;
    f.speed = 0;
    if (!f.taskId && !f.chargerId) f.idleSince = ctx.s.time;
  }
}

type StepResult = 'wait' | 'done' | 'doneYield';

/** The truck door a forklift is working at: its steps run into a paperwork step before it drives off. */
function doorAt(f: Forklift): string | null {
  for (let i = f.stepIndex; i < f.steps.length && i < f.stepIndex + 8; i++) {
    const st = f.steps[i]!;
    if (st.op === 'paperwork') return st.dockId;
    if (st.op === 'drive' || st.op === 'acquire' || st.op === 'release' || st.op === 'finish') return null;
  }
  return null;
}

/** Duration multiplier for fork work: upgrades and storage, the operator's skill and, at a truck door, its dock checker's. */
function handlingFor(ctx: SimContext, f: Forklift): number {
  const door = doorAt(f);
  return ctx.mods.handling / (operatorPace(ctx.s, f).handling * (door ? doorPace(ctx.s, door) : 1));
}

function runStep(ctx: SimContext, f: Forklift, step: ForkliftStep, all: Forklift[]): StepResult {
  const { s, dt, mods } = ctx;
  switch (step.op) {
    case 'drive':
      return runDrive(ctx, f, step.path, all);
    case 'turn': {
      f.speed = 0;
      f.heading = approachAngle(f.heading, step.heading, FORKLIFT.turnRate * operatorPace(s, f).drive * dt);
      return Math.abs(angleDiff(f.heading, step.heading)) < 0.01 ? 'doneYield' : 'wait';
    }
    case 'advance': {
      const total = Math.abs(step.dist);
      const v = FORKLIFT.advanceSpeed / handlingFor(ctx, f);
      const d = Math.min(v * dt, total - f.stepProgress);
      const sign = Math.sign(step.dist);
      f.x += Math.cos(f.heading) * d * sign;
      f.z += Math.sin(f.heading) * d * sign;
      f.stepProgress += d;
      f.speed = v * 0.5;
      if (f.stepProgress >= total - 1e-4) {
        f.parked += step.dist;
        if (Math.abs(f.parked) < 0.02) f.parked = 0;
        f.speed = 0;
        return 'doneYield';
      }
      return 'wait';
    }
    case 'fork': {
      const v = FORKLIFT.forkSpeed / handlingFor(ctx, f);
      const diff = step.height - f.fork;
      const d = Math.sign(diff) * Math.min(Math.abs(diff), v * dt);
      f.fork += d;
      f.speed = 0;
      return Math.abs(step.height - f.fork) < 0.004 ? 'doneYield' : 'wait';
    }
    case 'acquire': {
      const zone = step.zone;
      if (tryLock(s, f, zone)) {
        f.waitingFor = null;
        f.blockedFor = 0;
        return 'done';
      }
      // not a place to stand and wait (in a lane mouth, or on the way out of the lane it waits for): move up first
      if (!f.waitingFor && !canWaitHere(ctx, f, f.stepIndex)) {
        const steps = queueSpotSteps(ctx, f, f.stepIndex);
        if (steps) {
          s.lockQueue[zone] = (s.lockQueue[zone] ?? []).filter((id) => id !== f.id);
          f.steps = steps;
          f.stepIndex = 0;
          f.stepProgress = 0;
          return 'wait';
        }
      }
      f.waitingFor = zone;
      f.speed = 0;
      f.blockedFor += dt;
      // waiting inside another lane: back out to the cross aisle rather than keep a lane shut
      if (f.locks.length && (waitsOnItself(s, f, zone) || (f.blockedFor > FORKLIFT.giveWayAfter && othersWaitFor(s, f)))) {
        const steps = giveWaySteps(ctx, f, f.stepIndex);
        if (steps) {
          leaveQueue(s, f);
          f.steps = steps;
          f.stepIndex = 0;
          f.stepProgress = 0;
          f.blockedFor = 0;
        }
      }
      return 'wait';
    }
    case 'release': {
      if (s.locks[step.zone] === f.id) delete s.locks[step.zone];
      f.locks = f.locks.filter((z) => z !== step.zone);
      return 'done';
    }
    case 'pick': {
      f.speed = 0;
      f.stepProgress += dt;
      if (f.stepProgress < FORKLIFT.transferTime * handlingFor(ctx, f)) return 'wait';
      doPick(ctx, f);
      return 'doneYield';
    }
    case 'drop': {
      f.speed = 0;
      f.stepProgress += dt;
      if (f.stepProgress < FORKLIFT.transferTime * handlingFor(ctx, f)) return 'wait';
      doDrop(ctx, f);
      return 'doneYield';
    }
    case 'scan': {
      f.speed = 0;
      f.stepProgress += dt;
      if (f.stepProgress < step.seconds * handlingFor(ctx, f)) return 'wait';
      doScan(ctx, f);
      return 'doneYield';
    }
    case 'charge': {
      f.speed = 0;
      const c = s.chargers[step.chargerId];
      if (c) {
        c.forkliftId = f.id;
        f.chargerId = c.id;
      }
      const target = f.chargeTarget || FORKLIFT.chargeTarget;
      const add = FORKLIFT.chargeRate * mods.chargeRate * dt;
      const before = f.battery;
      f.battery = Math.min(100, f.battery + add);
      const gained = f.battery - before;
      if (c) c.energyToday += gained * 0.24;
      s.economy.costAccumulator += gained * ECONOMY.energyPerPercent;
      if (f.battery >= target) {
        if (c) c.sessionsToday++;
        f.chargeTarget = 0;
        // stays plugged in at the charger until work arrives
        return 'doneYield';
      }
      return 'wait';
    }
    case 'hold': {
      f.speed = 0;
      const task = f.taskId ? s.tasks[f.taskId] : undefined;
      const p = f.carried ? s.pallets[f.carried] : undefined;
      if (!task || !p) return 'done';
      if (task.destSlot || task.to.kind === 'truck') {
        f.steps = compileDropSteps(ctx, f, task);
        f.stepIndex = 0;
        f.stepProgress = 0;
        return 'wait';
      }
      if (s.time >= step.until) {
        // nobody gave an order: put the pallet away automatically
        const slot = chooseStorageSlot(ctx, p.sku, f.x, f.z) ?? findStageSlot(ctx, ctx.L.docks[0]!.id);
        if (slot) {
          s.slots[slot]!.reservedBy = task.id;
          task.destSlot = slot;
        } else step.until = s.time + 10;
      }
      return 'wait';
    }
    case 'finish': {
      finishTask(ctx, f);
      return 'doneYield';
    }
    case 'paperwork': {
      // a dock checker at the door signs for the pallet; otherwise the operator does it
      f.speed = 0;
      if (checkerAt(s, step.dockId)) return 'done';
      f.stepProgress += dt;
      return f.stepProgress >= STAFF.paperworkSeconds ? 'doneYield' : 'wait';
    }
    default:
      return 'done';
  }
}

function runDrive(ctx: SimContext, f: Forklift, path: { x: number; z: number }[], all: Forklift[]): StepResult {
  const { s, dt, mods } = ctx;
  if (f.stepProgress === 0) {
    const d0 = Math.hypot(path[0]!.x - f.x, path[0]!.z - f.z);
    f.stepProgress = d0 < 0.3 ? 1 : 0.5; // 0.5 marks "heading for path[0] first"
  }
  let i = f.stepProgress === 0.5 ? 0 : Math.floor(f.stepProgress);
  if (i >= path.length) return 'done';
  const target = path[i]!;
  const dx = target.x - f.x;
  const dz = target.z - f.z;
  const d = Math.hypot(dx, dz);
  if (d < 0.04) {
    i++;
    f.stepProgress = i;
    return i >= path.length ? 'done' : 'wait';
  }
  const desired = Math.atan2(dz, dx);
  const diff = angleDiff(f.heading, desired);
  // a skilled operator (or a lead foot) is quicker everywhere: on the straight, round corners and in turns
  const pace = operatorPace(s, f).drive;
  const turnStep = FORKLIFT.turnRate * pace * dt;
  if (Math.abs(diff) > 0.85) {
    // pivot on the spot before driving off
    f.heading = approachAngle(f.heading, desired, turnStep * 1.15);
    f.speed = Math.max(0, f.speed - 6 * dt);
    return 'wait';
  }
  f.heading = approachAngle(f.heading, desired, turnStep);
  let vmax = forkliftBaseSpeed(!!f.carried) * mods.forkliftSpeed * pace * (f.battery < FORKLIFT.criticalBattery ? FORKLIFT.limpFactor : 1);
  vmax *= 1 - Math.min(0.6, Math.abs(diff) * 0.7);
  // slow before a sharp corner at the next waypoint, and at the end of the path
  // (unless the route carries straight on: past a lane it hands on, or into one that is free)
  const next = path[i + 1] ?? (i === path.length - 1 ? carriesOn(ctx, f, d) : null);
  if (next) {
    const turn = Math.abs(angleDiff(desired, Math.atan2(next.z - target.z, next.x - target.x)));
    if (turn > 0.5) vmax = Math.min(vmax, (1.1 + d * 1.2) * pace);
  } else vmax = Math.min(vmax, (Math.sqrt(2 * 2.4 * d) + 0.25) * pace);
  const o = s.time >= f.ghostUntil ? trafficAhead(f, lookAhead(s, f, path, i), all) : null;
  if (o) {
    // following a forklift that is driving away: keep its pace instead of stopping
    const driving = o.steps[o.stepIndex]?.op === 'drive' && o.speed > 0.05;
    const away = driving ? o.speed * Math.cos(angleDiff(f.heading, o.heading)) : 0;
    if (away > 0.3) vmax = Math.min(vmax, away);
    else {
      f.speed = 0;
      f.blockedFor += dt;
      f.blockedBy = o.id;
      const why = holdUp(s, f, o);
      // Deadlock breaker of last resort: pass through only when the way will not clear by
      // itself. A queue for the same lane, or a line behind someone still on the move, will.
      if (f.blockedFor > FORKLIFT.ghostAfter) {
        if (why === 'deadlock' || why === 'stuck' || f.blockedFor > FORKLIFT.ghostAfter * 10) {
          f.ghostUntil = s.time + 2.2;
          f.blockedFor = 0;
        }
      }
      return 'wait';
    }
  }
  f.blockedFor = 0;
  f.blockedBy = null;
  f.speed = f.speed < vmax ? Math.min(vmax, f.speed + 3.2 * dt) : Math.max(vmax, f.speed - 6 * dt);
  const step = Math.min(f.speed * dt, d);
  f.x += (dx / d) * step;
  f.z += (dz / d) * step;
  f.distanceToday += step;
  if (step >= d - 1e-5) {
    i++;
    f.stepProgress = i;
    if (i >= path.length) return 'done';
  }
  return 'wait';
}

/**
 * The stretch of route in front of the forklift, about LOOK_AHEAD long:
 * round the next corner and on into the next drive when the route carries on
 * through a lane it hands on or already holds.
 */
function lookAhead(s: GameState, f: Forklift, path: Vec2[], i: number): Vec2[] {
  const out: Vec2[] = [{ x: f.x, z: f.z }];
  let len = 0;
  const add = (pts: Vec2[]) => {
    for (const p of pts) {
      const last = out[out.length - 1]!;
      len += Math.hypot(p.x - last.x, p.z - last.z);
      out.push(p);
      if (len >= LOOK_AHEAD) return true;
    }
    return false;
  };
  if (add(path.slice(i))) return out;
  for (let k = f.stepIndex + 1; k < f.steps.length; k++) {
    const st = f.steps[k]!;
    if (st.op === 'release' || (st.op === 'acquire' && s.locks[st.zone] === f.id)) continue;
    if (st.op !== 'drive' || add(st.path)) break;
  }
  return out;
}

/** The nearest forklift standing on (or driving along) the route ahead, if any. */
function trafficAhead(f: Forklift, ahead: Vec2[], all: Forklift[]): Forklift | null {
  let best: Forklift | null = null;
  let bestAlong = Infinity;
  for (const o of all) {
    if (o === f) continue;
    if (Math.abs(o.x - f.x) > LOOK_AHEAD + 2 || Math.abs(o.z - f.z) > LOOK_AHEAD + 2) continue;
    let s0 = 0;
    for (let k = 1; k < ahead.length && s0 < LOOK_AHEAD; k++) {
      const a = ahead[k - 1]!;
      const b = ahead[k]!;
      const len = Math.hypot(b.x - a.x, b.z - a.z);
      if (len < 1e-6) continue;
      const ux = (b.x - a.x) / len;
      const uz = (b.z - a.z) / len;
      const t = clamp((o.x - a.x) * ux + (o.z - a.z) * uz, 0, len);
      const along = s0 + t;
      if (along > 0.3 && along <= LOOK_AHEAD && along < bestAlong && Math.hypot(o.x - a.x - ux * t, o.z - a.z - uz * t) < 1.2) {
        bestAlong = along;
        best = o;
      }
      s0 += len;
    }
  }
  return best;
}

/** The next lane this forklift's route queues for (from its current step on), if any. */
function nextLane(f: Forklift): string | null {
  for (let k = f.stepIndex; k < f.steps.length; k++) {
    const st = f.steps[k]!;
    if (st.op === 'acquire' && !f.locks.includes(st.zone)) return st.zone;
    if (st.op !== 'drive' && st.op !== 'release' && st.op !== 'acquire') return null;
  }
  return null;
}

/**
 * What the line of forklifts in front of `f` (starting with `o`) is held up
 * by: a ring of forklifts each blocking the next ('deadlock'), a forklift that
 * will not move off by itself, parked, broken down, uncrewed or queueing for
 * another lane ('stuck'), the lane `f` queues for too ('queue'), or one still
 * driving or working that will clear the way ('moving').
 */
function holdUp(s: GameState, f: Forklift, o: Forklift): 'deadlock' | 'stuck' | 'queue' | 'moving' {
  const lane = nextLane(f);
  const seen = new Set<string>([f.id]);
  let cur: Forklift | undefined = o;
  for (let k = 0; cur && k < 16; k++) {
    if (seen.has(cur.id)) return 'deadlock';
    seen.add(cur.id);
    if (cur.brokenUntil > s.time || !cur.steps.length || !crewed(s, cur)) return 'stuck';
    const op = cur.steps[cur.stepIndex]?.op;
    if (op === 'hold') return 'stuck';
    if (op === 'acquire' && cur.waitingFor) return cur.waitingFor === lane ? 'queue' : 'stuck';
    if (op !== 'drive' || cur.speed > 0.05 || !cur.blockedBy) return 'moving';
    cur = s.forklifts[cur.blockedBy];
  }
  return cur ? 'deadlock' : 'moving';
}

/** Take the lane's lock if it is free and nobody is ahead in its queue (stale places are dropped). */
function tryLock(s: GameState, f: Forklift, zone: string): boolean {
  const holder = s.locks[zone];
  if (holder === f.id) return claim(s, f, zone);
  if (holder && !s.forklifts[holder]) delete s.locks[zone]; // stale holder (forklift removed)
  const q = (s.lockQueue[zone] = (s.lockQueue[zone] ?? []).filter((id) => id === f.id || s.forklifts[id]?.waitingFor === zone));
  if (!q.includes(f.id)) q.push(f.id);
  if (s.locks[zone] || q[0] !== f.id) return false;
  return claim(s, f, zone);
}

function claim(s: GameState, f: Forklift, zone: string): boolean {
  s.locks[zone] = f.id;
  const q = s.lockQueue[zone];
  if (q) s.lockQueue[zone] = q.filter((id) => id !== f.id);
  if (!f.locks.includes(zone)) f.locks.push(zone);
  return true;
}

/** Could `f` take the lane's lock right now without waiting? */
function lockFree(s: GameState, f: Forklift, zone: string): boolean {
  const holder = s.locks[zone];
  if (holder === f.id) return true;
  if (holder && s.forklifts[holder]) return false;
  const q = (s.lockQueue[zone] ?? []).filter((id) => s.forklifts[id]?.waitingFor === zone && id !== f.id);
  return q.length === 0;
}

/** Does the chain of forklifts holding the lane `zone` (each waiting for the next) lead back to `f`? */
function waitsOnItself(s: GameState, f: Forklift, zone: string): boolean {
  let z: string | null = zone;
  const seen = new Set<string>();
  for (let k = 0; z && k < 12; k++) {
    const h: string | undefined = s.locks[z];
    if (!h) return false;
    if (h === f.id) return true;
    if (seen.has(h)) return false;
    seen.add(h);
    z = s.forklifts[h]?.waitingFor ?? null;
  }
  return false;
}

/** Is anyone queueing for a lane `f` holds? */
function othersWaitFor(s: GameState, f: Forklift): boolean {
  return f.locks.some((z) => (s.lockQueue[z] ?? []).some((id) => id !== f.id && s.forklifts[id]?.waitingFor === z));
}

/**
 * At the end of a drive, where the route carries on: past a lane it hands on
 * and into one it can take now, the next drive's first waypoint (so the
 * forklift does not brake to a stop in between). A free lane ahead is claimed
 * as the forklift closes in, so nobody else takes it at the last moment.
 */
function carriesOn(ctx: SimContext, f: Forklift, remaining: number): Vec2 | null {
  const { s } = ctx;
  const end = (f.steps[f.stepIndex] as { path: Vec2[] }).path.at(-1)!;
  for (let k = f.stepIndex + 1; k < f.steps.length; k++) {
    const st = f.steps[k]!;
    if (st.op === 'release') continue;
    if (st.op === 'acquire') {
      if (!lockFree(s, f, st.zone)) return null;
      const brake = (f.speed * f.speed) / (2 * 2.4) + 1;
      if (remaining > brake) return null;
      tryLock(s, f, st.zone);
      if (s.locks[st.zone] !== f.id) return null;
      continue;
    }
    if (st.op !== 'drive') return null;
    return st.path.find((p) => Math.hypot(p.x - end.x, p.z - end.z) > 0.05) ?? null;
  }
  return null;
}

// ---------------------------------------------------------------------------
// Transfers
// ---------------------------------------------------------------------------

function doPick(ctx: SimContext, f: Forklift): void {
  const { s, L } = ctx;
  const task = f.taskId ? s.tasks[f.taskId] : undefined;
  if (!task) return;
  if (task.from.kind === 'truck') {
    const t = s.trucks[task.from.truckId];
    if (!t) return;
    let pid = task.palletId && t.cargo.includes(task.palletId) ? task.palletId : null;
    if (!pid) pid = t.cargo[t.cargo.length - 1] ?? null;
    if (!pid) return;
    t.cargo = t.cargo.filter((x) => x !== pid);
    const p = s.pallets[pid]!;
    p.loc = { kind: 'forklift', forkliftId: f.id };
    p.taskId = task.id;
    task.palletId = pid;
    f.carried = pid;
    t.lastProgressAt = s.time;
    const sh = s.shipments[t.shipmentId];
    if (sh && sh.type === 'inbound') sh.picked++;
  } else if (task.from.kind === 'slot') {
    const st = s.slots[task.from.slotId];
    const pid = st?.palletId;
    if (!st || !pid) return;
    st.palletId = null;
    const p = s.pallets[pid]!;
    p.loc = { kind: 'forklift', forkliftId: f.id };
    p.taskId = task.id;
    f.carried = pid;
    const def = L.slots[task.from.slotId];
    const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
    if (def?.kind === 'rack' && sh?.type === 'outbound' && task.type === 'pick') {
      sh.picked++;
      recordDemand(s, p.sku); // slotting: every outbound pick counts towards the product's demand
    }
  }
  const pos = { x: f.x + Math.cos(f.heading) * FORKLIFT.reach, z: f.z + Math.sin(f.heading) * FORKLIFT.reach };
  ctx.fx.push({ type: 'sound', id: 'loadClunk', x: pos.x, z: pos.z });
}

export function doDrop(ctx: SimContext, f: Forklift): void {
  const { s, L } = ctx;
  const task = f.taskId ? s.tasks[f.taskId] : undefined;
  const pid = f.carried;
  if (!task || !pid) return;
  const p = s.pallets[pid];
  if (!p) {
    f.carried = null;
    return;
  }
  if (task.destSlot) {
    const st = s.slots[task.destSlot]!;
    st.palletId = pid;
    if (st.reservedBy === task.id) st.reservedBy = null;
    p.loc = { kind: 'slot', slotId: task.destSlot };
    const def = L.slots[task.destSlot];
    if (def?.kind === 'rack') {
      const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
      if (sh?.type === 'inbound') {
        sh.loaded++;
        p.shipmentId = null;
      }
      if (task.type === 'unload' || task.type === 'putaway') {
        s.metrics.putawayToday++;
        p.receivedAt = s.time;
        const pr = product(p.sku);
        ctx.fx.push({ type: 'float', x: def.x, y: def.y + 1.6, z: def.z, text: `+${p.recordedUnits} ${pr.name}`, tone: 'info' });
      }
    }
  } else if (task.to.kind === 'truck') {
    const t = s.trucks[task.to.truckId];
    if (t) {
      t.cargo.push(pid);
      p.loc = { kind: 'truck', truckId: t.id };
      t.lastProgressAt = s.time;
      const sh = s.shipments[t.shipmentId];
      if (sh && sh.type === 'outbound') {
        sh.loaded++;
        if (sh.status === 'orderConfirmed' || sh.status === 'picked') sh.status = 'loading';
        if (p.damaged) sh.damagedShipped++;
      }
    }
  }
  p.taskId = null;
  f.carried = null;
  f.movesToday++;
  s.metrics.moveStamps.push(s.time);
  const wp = palletWorldPos(s, L, p);
  ctx.fx.push({ type: 'sound', id: 'loadClunk', x: wp.x, z: wp.z });
}

function doScan(ctx: SimContext, f: Forklift): void {
  const { s } = ctx;
  const task = f.taskId ? s.tasks[f.taskId] : undefined;
  if (!task?.palletId) return;
  const p = s.pallets[task.palletId];
  if (!p) return;
  const diff = p.recordedUnits - p.units;
  p.recordedUnits = p.units;
  if (diff !== 0) {
    s.metrics.shrinkToday += diff;
    notify(ctx, 'info', `Recount done: ${p.id}`, `${product(p.sku).name}: records corrected by ${diff > 0 ? '−' : '+'}${Math.abs(diff)} units.`, { kind: 'pallet', id: p.id });
  }
  p.taskId = null;
}

export function finishTask(ctx: SimContext, f: Forklift): void {
  const { s } = ctx;
  const task: Task | undefined = f.taskId ? s.tasks[f.taskId] : undefined;
  if (task) {
    if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
    task.status = 'done';
    delete s.tasks[task.id];
  }
  if (f.carried) {
    // Destination vanished mid-task (truck left early): set the pallet down in the nearest free staging slot.
    const p = s.pallets[f.carried];
    if (p) {
      p.taskId = null;
      let best: string | null = null;
      let bd = Infinity;
      for (const d of ctx.L.docks) {
        for (const sid of d.stageSlots) {
          const st = s.slots[sid];
          if (!st || st.palletId || st.reservedBy) continue;
          const def = ctx.L.slots[sid]!;
          const dd = Math.abs(def.x - f.x) + Math.abs(def.z - f.z);
          if (dd < bd) {
            bd = dd;
            best = sid;
          }
        }
      }
      if (best) {
        s.slots[best]!.palletId = p.id;
        p.loc = { kind: 'slot', slotId: best };
        if (p.shipmentId && s.shipments[p.shipmentId]?.status === 'inTransit') p.shipmentId = null;
      }
    }
    f.carried = null;
  }
  f.taskId = null;
  f.manual = false;
  f.idleSince = s.time;
}

// ---------------------------------------------------------------------------
// Status & idle behaviour
// ---------------------------------------------------------------------------

function deriveStatus(_ctx: SimContext, f: Forklift): ForkliftStatus {
  const step = f.steps[f.stepIndex];
  if (step?.op === 'charge') return 'charging';
  if (f.waitingFor) return 'queued';
  if (f.blockedFor > 0.6) return 'blocked';
  if (!f.steps.length) return 'idle';
  if (!f.taskId) return 'moving';
  // where are we relative to the pick and drop steps?
  let pickIdx = -1;
  let dropIdx = -1;
  for (let i = 0; i < f.steps.length; i++) {
    const op = f.steps[i]!.op;
    if ((op === 'pick' || op === 'scan') && pickIdx < 0) pickIdx = i;
    if (op === 'drop') dropIdx = i;
  }
  const i = f.stepIndex;
  const isDrive = step?.op === 'drive' || step?.op === 'acquire' || step?.op === 'release';
  if (f.carried) {
    if (dropIdx >= 0 && i >= dropIdx - 3 && !isDrive) return 'droppingOff';
    return 'carrying';
  }
  if (pickIdx >= 0 && i <= pickIdx && !isDrive) return 'pickingUp';
  if (pickIdx >= 0 && i > pickIdx && i <= pickIdx + 3 && !isDrive && dropIdx < 0) return 'pickingUp';
  if (dropIdx >= 0 && i > dropIdx && !isDrive) return 'droppingOff';
  return 'moving';
}

function idleBehaviour(ctx: SimContext, all: Forklift[]): void {
  const { s, L } = ctx;
  for (const f of all) {
    if (f.brokenUntil > s.time || f.taskId || f.steps.length) continue;
    // A charger reservation with no charge under way (a breakdown or an order cut the trip
    // short, or it sat plugged in a long while): carry on charging, or go back to a charger.
    if (f.chargerId && f.battery < FORKLIFT.chargeTarget - 6) {
      if (atCharger(ctx, f)) {
        f.steps = [{ op: 'charge', chargerId: f.chargerId }];
        f.stepIndex = 0;
        f.stepProgress = 0;
        continue;
      }
      leaveCharger(s, f);
    }
    // nobody aboard: it stays where it is
    if (!crewed(s, f)) continue;
    // a driver whose shift is over just parks it for the next crew
    const onShift = canWork(s, f);
    // Low battery: head for a charger (or wait for one to free up).
    const threshold = s.settings.chargeThreshold;
    if (onShift && !f.chargerId && f.battery < threshold) {
      const c = freeCharger(ctx);
      if (c) {
        sendToCharger(ctx, f, c);
        continue;
      }
    }
    // Smart dispatch tops up batteries during lulls.
    if (onShift && !f.chargerId && ctx.mods.smart && f.battery < 45) {
      const pending = Object.values(s.tasks).filter((t) => t.status === 'pending').length;
      const idleCount = all.filter((o) => forkliftAvailable(s, o)).length;
      if (pending === 0 && idleCount > 1) {
        const c = freeCharger(ctx);
        if (c) {
          sendToCharger(ctx, f, c);
          continue;
        }
      }
    }
    // Park when idle for a moment (not when already parked or plugged in).
    if (!f.chargerId && !f.parkedAt && s.time - f.idleSince > 1.5) {
      const taken = new Set(all.filter((o) => o !== f && o.parkedAt).map((o) => o.parkedAt));
      let best: { x: number; z: number; node: string } | null = null;
      let bd = Infinity;
      L.parkSpots.forEach((p) => {
        if (taken.has(`P:${p.x}`)) return;
        const d = Math.abs(p.x - f.x) + Math.abs(p.z - f.z);
        if (d < bd) {
          bd = d;
          best = p;
        }
      });
      if (best) {
        const spot = best as { x: number; z: number; node: string };
        f.steps = parkSteps(ctx, f, spot);
        f.stepIndex = 0;
        f.stepProgress = 0;
        f.parkedAt = `P:${spot.x}`;
      }
    }
  }
  // forklifts leaving their parking spot clear the reservation
  for (const f of all) {
    if (f.parkedAt && f.taskId) f.parkedAt = null;
    if (f.chargerId && f.taskId) leaveCharger(s, f);
  }
}

/** Is the forklift standing in its reserved charging bay? */
function atCharger(ctx: SimContext, f: Forklift): boolean {
  const c = f.chargerId ? ctx.L.chargers.find((k) => k.id === f.chargerId) : undefined;
  return !!c && Math.hypot(f.x - c.x, f.z - c.z) < 1.8;
}

export function freeCharger(ctx: SimContext): string | null {
  const { s, L } = ctx;
  for (const c of L.chargers) {
    const st = s.chargers[c.id];
    if (st && !st.forkliftId) return c.id;
  }
  return null;
}

export function sendToCharger(ctx: SimContext, f: Forklift, chargerId: string, target = FORKLIFT.chargeTarget): boolean {
  const { s } = ctx;
  const st = s.chargers[chargerId];
  if (!st || (st.forkliftId && st.forkliftId !== f.id)) return false;
  if (f.taskId) {
    const task = s.tasks[f.taskId];
    if (task && !f.carried) {
      cancelTaskBack(ctx, f, task);
    } else return false;
  }
  st.forkliftId = f.id;
  f.chargerId = chargerId;
  f.chargeTarget = target;
  f.parkedAt = null;
  f.steps = chargeSteps(ctx, f, chargerId);
  f.stepIndex = 0;
  f.stepProgress = 0;
  return true;
}

/** Put an un-started task back in the queue (forklift not carrying anything). */
export function cancelTaskBack(ctx: SimContext, f: Forklift, task: Task): void {
  const { s } = ctx;
  task.status = 'pending';
  task.forkliftId = null;
  if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
  task.destSlot = null;
  if (task.type === 'pick' && task.to.kind === 'truck' && task.shipmentId) task.to = { kind: 'outbound', shipmentId: task.shipmentId };
  if (task.manual) cancelTask(s, task);
  f.taskId = null;
  dropLocks(ctx, f);
}

export const DOCK_DOOR_Z = INTERIOR.doorNodeZ;
