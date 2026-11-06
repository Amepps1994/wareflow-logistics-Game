/**
 * ForkliftSystem — executes compiled steps, moves forklifts, handles zone
 * locks, battery drain/charging, pallet transfers and idle behaviour.
 */
import type { Forklift, ForkliftStatus, ForkliftStep, GameState, Task, Vec2, Shipment } from '../../types/game';
import { ECONOMY, FORKLIFT, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { product } from '../../data/products';
import { INTERIOR } from '../layout/siteLayout';
import type { SimContext } from '../simulation/context';
import { forkliftBaseSpeed } from '../simulation/context';
import { findStageSlot, isDockedStatus, notify, palletWorldPos, record } from '../simulation/helpers';
import { chooseStorageSlot, recordDemand } from './slottingSystem';
import { angleDiff, approachAngle, clamp } from '../../utils/math';
import { fmtDuration, gameMinutes } from '../../utils/format';
import { BROKEN_LANE_WAIT, HOLD_NEAR, canHoldHere, canWaitHere, cancelTask, chargeSteps, clearSpot, compileDropSteps, compileHoldSteps, compileTaskSteps, dropLocks, forkliftAvailable, giveWaySteps, heldSpots, holdSpot, holdingPosition, leaveCharger, leaveQueue, moveOnSpot, moveSteps, parkSteps, queueSpotSteps } from './taskSystem';
import { canWork, checkerAt, crewed, doorPace, operatorPace } from './staffSystem';
import { STAFF } from '../config/staff';
import { GATE_SIGHT, bayExitBlocked, bodiesOverlap, bodyBack, bodyReach, junctionGate, manoeuvreBlocker, pivotBlocker, settleJunctions, stretchAround } from './junctions';
import { tryOvertake } from './overtaking';

/**
 * Development and test hook, off (null) in the game: told whenever a forklift
 * breaks a jam by driving through the one in its way (see runDrive), with
 * what held the line up.
 */
export const trafficTrace: { ghost: ((f: Forklift, o: Forklift, why: string) => void) | null } = { ghost: null };

export function forkliftSystem(ctx: SimContext): void {
  const { s, dt } = ctx;
  const all = Object.values(s.forklifts);
  for (const f of all) {
    f.totalTime += dt;
    if (f.brokenUntil > s.time) {
      f.status = 'broken';
      // limping out of a lane mouth to stop clear of it (breakDown); held up on the way, it stops where it is
      if (f.pullOver && f.steps.length) {
        execute(ctx, f, all);
        if (!f.steps.length || f.blockedFor > 4) endPullOver(f);
      } else f.speed = 0;
      settleJunctions(s, ctx.L, f);
      continue;
    }
    if (f.pullOver) endPullOver(f);
    if (f.status === 'broken') {
      f.status = 'idle';
      // back from a service (systems/maintenance) or a repair
      if (f.serviceUntil !== undefined && f.serviceUntil === f.brokenUntil) record(ctx, 'success', `${f.id} serviced`, 'Back on the floor: for two days about half of its faults are caught before they stop it.', { kind: 'forklift', id: f.id });
      else record(ctx, 'success', `${f.id} repaired`, 'Back in service.', { kind: 'forklift', id: f.id });
    }
    const wasAt = { x: f.x, z: f.z, h: f.heading, op: f.steps[f.stepIndex]?.op };
    execute(ctx, f, all);
    settleJunctions(s, ctx.L, f);
    // the watchdog's clock: standing still in the middle of a drive, whatever the reason
    const moved = Math.hypot(f.x - wasAt.x, f.z - wasAt.z) > 0.02 || Math.abs(angleDiff(f.heading, wasAt.h)) > 0.005;
    f.stalledFor = wasAt.op === 'drive' && f.steps[f.stepIndex]?.op === 'drive' && !moved ? (f.stalledFor ?? 0) + dt : 0;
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
    // congestion: of the time with work in hand, how much went on waiting for lanes and each other
    if (busy) {
      s.metrics.forkliftWorkToday = (s.metrics.forkliftWorkToday ?? 0) + dt;
      if (f.status === 'queued' || f.status === 'blocked') s.metrics.forkliftWaitToday = (s.metrics.forkliftWaitToday ?? 0) + dt;
    }
    // efficiency: busy share with a ~5 game-minute memory, scaled by battery health
    const k = 1 - Math.exp(-dt / (SIM_SECONDS_PER_GAME_MINUTE * 5));
    f.efficiency += ((busy ? 1 : 0) * (0.75 + 0.25 * (f.battery / 100)) - f.efficiency) * k;
  }
  if (s.tick % 10 === 0) idleBehaviour(ctx, all);
}

/** A broken-down forklift's limp out of a lane mouth is over: it stands still where it got to. */
function endPullOver(f: Forklift): void {
  f.pullOver = false;
  f.steps = [];
  f.stepIndex = 0;
  f.stepProgress = 0;
  f.speed = 0;
  f.blockedFor = 0;
  f.blockedBy = null;
}

function execute(ctx: SimContext, f: Forklift, all: Forklift[]): void {
  // a queue place is kept only while the forklift is actually at that lane's acquire step
  const now = f.steps[f.stepIndex];
  if (f.waitingFor && !(now?.op === 'acquire' && now.zone === f.waitingFor)) leaveQueue(ctx.s, f);
  if (now?.op !== 'drive' && now?.op !== 'advance') f.blockedBy = null;
  // nobody aboard: it only finishes charging, and a charge that ends with nobody aboard still clears its finished
  // steps (left listed, the next operator would wait beside it for good, and it would keep the charger)
  if (!crewed(ctx.s, f) && f.steps[f.stepIndex]?.op !== 'charge') {
    f.speed = 0;
    if (f.steps.length && f.stepIndex >= f.steps.length) clearSteps(ctx, f);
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
  if (f.steps.length && f.stepIndex >= f.steps.length) clearSteps(ctx, f);
}

/** Every step done: the forklift stands where it ended up. */
function clearSteps(ctx: SimContext, f: Forklift): void {
  f.steps = [];
  f.stepIndex = 0;
  f.stepProgress = 0;
  f.speed = 0;
  if (!f.taskId && !f.chargerId) f.idleSince = ctx.s.time;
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
      if (f.stepProgress === 0) {
        // backing out of a parking bay onto the cross aisle (or pulling in across it): look both ways first
        const by = f.blockedFor < BAY_PATIENCE ? manoeuvreBlocker(s, ctx.L, f, step.dist) : null;
        if (by) {
          f.speed = 0;
          f.blockedFor += dt;
          f.blockedBy = by;
          // It took a lane while waiting in its bay, and now someone stands across its way out (perhaps
          // queueing for that very lane): it hands the lane back and waits again, so that one can go.
          const before = f.steps[f.stepIndex - 1];
          if (f.blockedFor > 2 && f.parked > 0.01 && before?.op === 'acquire' && before.start && s.locks[before.zone] === f.id && bayExitBlocked(s, f, step.dist)) {
            delete s.locks[before.zone];
            f.locks = f.locks.filter((z) => z !== before.zone);
            f.stepIndex--;
            f.blockedFor = 0;
          }
          return 'wait';
        }
        f.blockedFor = 0;
        f.blockedBy = null;
      }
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
      // the hydraulics whine while the mast rises (twice a second at most; the sound's own cooldown spaces it further)
      if (diff > 0.05 && s.tick % 15 === 0) ctx.fx.push({ type: 'sound', id: 'forkLift', x: f.x, z: f.z });
      f.fork += d;
      f.speed = 0;
      return Math.abs(step.height - f.fork) < 0.004 ? 'doneYield' : 'wait';
    }
    case 'acquire': {
      const zone = step.zone;
      // Waiting in a parking bay with a forklift standing across its way out: it does not take the
      // lane yet (that forklift may well be queueing for the same lane, and would never move).
      const out = step.start && f.parked > 0.01 ? f.steps[f.stepIndex + 1] : undefined;
      if (out?.op === 'advance' && out.dist < 0 && bayExitBlocked(s, f, out.dist)) {
        leaveQueue(s, f);
        f.speed = 0;
        f.blockedFor += dt;
        return 'wait';
      }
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
      // The lane is shut by a forklift broken down inside it: with no pallet aboard it hands the job back (the job
      // waits in the list, saying why: see taskSystem) and takes other work meanwhile rather than stand in line
      // until the repair is done. One carrying a pallet into that lane waits for it.
      const holderId = s.locks[zone];
      const holder = holderId ? s.forklifts[holderId] : undefined;
      const job = f.taskId ? s.tasks[f.taskId] : undefined;
      if (holder && holder.brokenUntil > s.time + BROKEN_LANE_WAIT && !f.carried && job && !job.manual && !f.manual && f.blockedFor > 1) {
        cancelTaskBack(ctx, f, job);
        clearSteps(ctx, f);
        f.blockedFor = 0;
        return 'wait';
      }
      // carrying a pallet to be stored in a lane shut by a breakdown: it is stored somewhere else rather than wait for the repair
      if (holder && holder.brokenUntil > s.time + BROKEN_LANE_WAIT && f.carried && job && !job.manual && !f.manual && f.blockedFor > 1) {
        const steps = storeElsewhere(ctx, f, job, zone);
        if (steps) {
          leaveQueue(s, f);
          f.steps = steps;
          f.stepIndex = 0;
          f.stepProgress = 0;
          f.blockedFor = 0;
          return 'wait';
        }
      }
      // Waiting on the cross aisle where a forklift with a lane (going into it or coming out) cannot get
      // by: it moves along and waits off this stretch of aisle rather than shut that one in (the lane
      // it waits for may well be waiting on that very forklift).
      if (!step.hold && f.parked <= 0.01 && Math.abs(f.z - INTERIOR.crossZ) < 1.3 && f.blockedFor > 1.5) {
        if (all.some((h) => h !== f && h.blockedBy === f.id && h.speed < 0.05 && h.blockedFor > 1 && h.locks.length > 0)) {
          const steps = queueSpotSteps(ctx, f, f.stepIndex, stretchAround(ctx.L, f.x));
          if (steps) {
            leaveQueue(s, f);
            f.steps = steps;
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.blockedFor = 0;
            return 'wait';
          }
        }
      }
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
      if (f.stepProgress < step.seconds * handlingFor(ctx, f) * mods.scanPace) return 'wait';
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
        // nobody gave an order: put the pallet away automatically, and say where
        const slot = chooseStorageSlot(ctx, p.sku, f.x, f.z) ?? findStageSlot(ctx, ctx.L.docks[0]!.id);
        if (slot) {
          s.slots[slot]!.reservedBy = task.id;
          task.destSlot = slot;
          const waited = fmtDuration(gameMinutes(s.time - task.startedAt));
          const where = task.from.kind === 'slot' && task.from.slotId === slot ? 'returning it to' : 'storing it at';
          notify(ctx, 'info', `${f.id} is putting ${p.id} away`, `No order came for it in ${waited}, so it is ${where} ${ctx.L.slots[slot]!.label} and going back to automatic work.`, { kind: 'pallet', id: p.id });
        } else step.until = s.time + 10;
      }
      return 'wait';
    }
    case 'finish': {
      finishTask(ctx, f);
      return 'doneYield';
    }
    case 'replan': {
      f.steps = recompile(ctx, f);
      f.stepIndex = 0;
      f.stepProgress = 0;
      return 'wait';
    }
    case 'paperwork': {
      // a dock checker at the door signs for the pallet; otherwise the operator does it (quicker with IT's scanners)
      f.speed = 0;
      if (checkerAt(s, step.dockId)) return 'done';
      f.stepProgress += dt;
      return f.stepProgress >= STAFF.paperworkSeconds * mods.scanPace ? 'doneYield' : 'wait';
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
    // Pivot on the spot before driving off. From a standstill on the cross aisle, not while a forklift
    // stands where it is turning to (the lane it would cross into) or within the sweep of its body.
    // One that is waiting on this very forklift to move: it pulls forward out of the way first.
    // Nor into a junction box its body would swing into while someone else has the right of way there.
    if (f.speed < 0.05 && Math.abs(f.z - INTERIOR.crossZ) < 1.3 && f.blockedFor < PIVOT_PATIENCE && (f.stalledFor ?? 0) < FORKLIFT.watchdog) {
      const stopped = (g: Forklift) => g.speed < 0.05 && (g.blockedFor > 0.5 || standsStill(s, g));
      const near = (g: Forklift) => Math.hypot(g.x - f.x, g.z - f.z) < 1.9 || Math.hypot(g.x - target.x, g.z - target.z) < FORKLIFT.bodyFront + FORKLIFT.bodyRear - 0.4;
      const o = all.find((g) => g !== f && stopped(g) && near(g)) ?? s.forklifts[pivotBlocker(s, ctx.L, f) ?? ''];
      if (o) {
        if (all.some((g) => g !== f && g.blockedBy === f.id && g.speed < 0.05 && behind(f, g))) {
          const steps = moveOnSteps(ctx, f);
          if (steps) {
            f.steps = steps;
            f.stepIndex = 0;
            f.stepProgress = 0;
            f.blockedFor = 0;
            f.blockedBy = null;
            return 'wait';
          }
        }
        f.blockedFor += dt;
        f.blockedBy = o.id;
        return 'wait';
      }
    }
    f.heading = approachAngle(f.heading, desired, turnStep * 1.15);
    f.speed = Math.max(0, f.speed - 6 * dt);
    return 'wait';
  }
  f.heading = approachAngle(f.heading, desired, turnStep);
  let vmax = forkliftBaseSpeed(!!f.carried) * mods.forkliftSpeed * pace * (f.battery < FORKLIFT.criticalBattery || f.pullOver ? FORKLIFT.limpFactor : 1);
  vmax *= 1 - Math.min(0.6, Math.abs(diff) * 0.7);
  // slow before a sharp corner at the next waypoint, and at the end of the path
  // (unless the route carries straight on: past a lane it hands on, or into one that is free)
  const next = path[i + 1] ?? (i === path.length - 1 ? carriesOn(ctx, f, d) : null);
  if (next) {
    const turn = Math.abs(angleDiff(desired, Math.atan2(next.z - target.z, next.x - target.x)));
    if (turn > 0.5) vmax = Math.min(vmax, (1.1 + d * 1.2) * pace);
  } else vmax = Math.min(vmax, (Math.sqrt(2 * 2.4 * d) + 0.25) * pace);
  const ghosting = s.time < f.ghostUntil;
  // right of way through the junction boxes ahead: it stops short of one it cannot have yet
  const gate = junctionGate(s, ctx.L, f, lookAhead(s, f, path, i, GATE_SIGHT), ghosting);
  if (gate) vmax = Math.min(vmax, Math.sqrt(2 * 2.4 * gate.stop));
  // (breaking a jam, it drives through the traffic in front of it)
  const ahead = trafficAhead(f, lookAhead(s, f, path, i, FOLLOW_SIGHT), all);
  let o = ahead?.o ?? null;
  const last = path[path.length - 1]!;
  if (o && ghosting) o = null;
  /** Held up on the very spot this drive ends at, mid-move (turning round there, say): it moves off within its own patience. */
  const heldOnEnd = (g: Forklift) => g.speed < 0.05 && g.blockedFor > 0.5 && !standsStill(s, g) && Math.hypot(g.x - last.x, g.z - last.z) < FORKLIFT.bodyFront + FORKLIFT.bodyRear;
  // still inside the forklift it drove through when the time was up: it carries on until it is clear
  if (o && !ghosting && s.time < f.ghostUntil + 2 && bodiesOverlap(f, o)) o = null;
  let blocker: Forklift | null = null;
  if (o && ahead) {
    // the room between its forks (or load) and the other's body: centre to centre less both bodies' reach (the
    // follow gap used to be measured centre to centre, shorter than two bodies, so followers ran inside leaders)
    const gap = ahead.along - bodyReach(f).front - bodyBack(o, ahead.ux, ahead.uz);
    // following a forklift that is driving on along the route: keep its pace instead of stopping
    const driving = o.steps[o.stepIndex]?.op === 'drive' && o.speed > 0.05;
    const away = driving ? o.speed * (Math.cos(o.heading) * ahead.ux + Math.sin(o.heading) * ahead.uz) : 0;
    if (away > 0.3) {
      // closer than it should be (it cut in right behind, or the leader turned in front of it): slower than the
      // leader until the room is back; further back, it may close up, braking in time to match its pace
      vmax = Math.min(vmax, followSpeed(gap, away));
    } else if (gap > STOP_GAP + 0.05) {
      // one standing ahead, not yet close: it brakes to stop with room to spare
      vmax = Math.min(vmax, Math.sqrt(2 * 2.4 * (gap - STOP_GAP)));
    } else {
      blocker = o;
      // held up short of the box by traffic: it is not waiting at the box, so it keeps no place in line for it
      f.junctionWait = null;
    }
  }
  if (!blocker && gate && gate.stop < 0.05 && gate.by) blocker = s.forklifts[gate.by] ?? null;
  if (blocker) {
    f.speed = 0;
    f.blockedFor += dt;
    f.blockedBy = blocker.id;
    // Heading for a spot to queue for a lane, and a forklift already stands on it (queueing too, or
    // idle): it picks another spot rather than pull up behind, where it might stand in a junction.
    const nxt = f.steps[f.stepIndex + 1];
    const end = last;
    // a forklift standing on the spot this drive ends at (queueing, idle, broken down): go somewhere else
    const atEnd = standsStill(s, blocker) && Math.hypot(blocker.x - end.x, blocker.z - end.z) < FORKLIFT.bodyFront + FORKLIFT.bodyRear;
    // (one holding position for the player moves up for a forklift waiting behind it: it waits for that)
    if (atEnd && nxt?.op === 'acquire' && !nxt.start && !nxt.hold && !(makesWay(s, blocker) && behind(blocker, f))) {
      const steps = queueSpotSteps(ctx, f, f.stepIndex + 1);
      if (steps) {
        f.steps = steps;
        f.stepIndex = 0;
        f.stepProgress = 0;
        f.blockedFor = 0;
        f.blockedBy = null;
        return 'wait';
      }
    }
    // On its way to hold position for the player, and a forklift already stands on that spot: it holds at
    // the next place free of it instead, with the margin and the room to pull forward a hold needs. (One in
    // the other lane, in its way only as it crosses over, leaves the spot free: it would pick the same again.)
    const now = f.steps[f.stepIndex];
    const onSpot = Math.abs(blocker.z - end.z) < FORKLIFT.laneOffset;
    if (atEnd && onSpot && !nxt && holdingPosition(f) && !(now?.op === 'drive' && now.makeWay)) {
      const spot = holdSpot(ctx.L, f, f.holdX!, [...heldSpots(s, f), { x: blocker.x, dir: Math.sign(blocker.z - INTERIOR.crossZ) || 1 }]);
      const steps = spot ? moveSteps(ctx, f, spot) : [];
      if (steps.length) {
        f.steps = steps;
        f.stepIndex = 0;
        f.stepProgress = 0;
        f.blockedFor = 0;
        f.blockedBy = null;
        return 'wait';
      }
    }
    // Driving out of a lane to pull up clear of it, and a forklift already stands on that spot: it
    // pulls up at the next clear spot beyond instead (or waits where it is, out of the junction).
    if (atEnd && !nxt && Math.abs(end.z - INTERIOR.crossZ) < 1.3 && Math.abs(blocker.z - INTERIOR.crossZ) < 1.3) {
      const dir = Math.sign(end.x - f.x) || Math.sign(Math.cos(f.heading)) || 1;
      const spot = clearSpot(ctx.L, blocker.x + dir * (FORKLIFT.bodyFront + FORKLIFT.bodyRear), dir);
      if (spot && (spot.x - end.x) * dir > 0.5) {
        path.push({ x: spot.x, z: end.z });
        return 'wait';
      }
    }
    const why = holdUp(s, f, blocker);
    // stuck behind one standing still in its lane (not queueing for the same lane): pull out and pass when the way is clear
    if (why !== 'queue' && f.blockedFor > FORKLIFT.passAfter && f.stepProgress !== 0.5 && tryOvertake(ctx, f, path, i, blocker, all)) return 'wait';
    // one held up on the very spot this drive ends at (turning round there, say) moves off within its own patience:
    // breaking the jam now would only mean driving through it and coming to rest inside it, so this one gives it
    // that long first (then the rules below apply as ever)
    if (heldOnEnd(blocker) && f.blockedFor < PIVOT_PATIENCE + 2) return 'wait';
    // Deadlock breaker of last resort: drive through only when the way will not clear by itself
    // (a ring of forklifts each waiting for the next), or after a long wait behind one that will
    // not move off (broken down, nobody aboard) and cannot be passed. A queue for the same lane,
    // or a line behind someone still at work, clears by itself; a very long one is timed out.
    // The watchdog: however the rules above come out, a forklift that has not moved for a long while
    // drives on, so that no knot of forklifts can hold the warehouse up for good.
    if (f.blockedFor > jamLimit(s, f, blocker) || (f.stalledFor ?? 0) > FORKLIFT.watchdog) breakJam(s, f, blocker);
    return 'wait';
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
 * The stretch of route in front of the forklift, about `reach` long:
 * round the next corner and on into the next drive when the route carries on
 * through a lane it hands on or already holds.
 */
function lookAhead(s: GameState, f: Forklift, path: Vec2[], i: number, reach: number): Vec2[] {
  const out: Vec2[] = [{ x: f.x, z: f.z }];
  let len = 0;
  const add = (pts: Vec2[]) => {
    for (const p of pts) {
      const last = out[out.length - 1]!;
      len += Math.hypot(p.x - last.x, p.z - last.z);
      out.push(p);
      if (len >= reach) return true;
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

/** The nearest forklift standing on (or driving along) the route ahead, if any, the route's direction where it is, and how far along it is. */
function trafficAhead(f: Forklift, ahead: Vec2[], all: Forklift[]): { o: Forklift; ux: number; uz: number; along: number } | null {
  let best: { o: Forklift; ux: number; uz: number; along: number } | null = null;
  let bestAlong = Infinity;
  for (const o of all) {
    if (o === f) continue;
    if (Math.abs(o.x - f.x) > FOLLOW_SIGHT + 2 || Math.abs(o.z - f.z) > FOLLOW_SIGHT + 2) continue;
    let s0 = 0;
    for (let k = 1; k < ahead.length && s0 < FOLLOW_SIGHT; k++) {
      const a = ahead[k - 1]!;
      const b = ahead[k]!;
      const len = Math.hypot(b.x - a.x, b.z - a.z);
      if (len < 1e-6) continue;
      const ux = (b.x - a.x) / len;
      const uz = (b.z - a.z) / len;
      const t = clamp((o.x - a.x) * ux + (o.z - a.z) * uz, 0, len);
      const along = s0 + t;
      if (along > 0.3 && along <= FOLLOW_SIGHT && along < bestAlong && Math.hypot(o.x - a.x - ux * t, o.z - a.z - uz * t) < 1.2) {
        bestAlong = along;
        best = { o, ux, uz, along };
      }
      s0 += len;
    }
  }
  return best;
}

/** The rest of the forklift's current job, planned afresh from where it stands. */
function recompile(ctx: SimContext, f: Forklift): ForkliftStep[] {
  const { s, L } = ctx;
  const task = f.taskId ? s.tasks[f.taskId] : undefined;
  if (task) {
    if (f.carried) {
      if (!task.destSlot && task.to.kind !== 'truck') return [{ op: 'hold', until: s.time + 40 }];
      return compileDropSteps(ctx, f, task);
    }
    if (task.manual && f.manual) return compileHoldSteps(ctx, f, task, s.time + 40);
    return compileTaskSteps(ctx, f, task);
  }
  if (f.chargerId) return chargeSteps(ctx, f, f.chargerId);
  const spot = f.parkedAt ? L.parkSpots.find((p) => `P:${p.x}` === f.parkedAt) : undefined;
  if (spot) return parkSteps(ctx, f, spot);
  // on its way to where the player sent it: on from here
  const hold = holdingPosition(f) ? holdSpot(L, f, f.holdX!, heldSpots(s, f)) : null;
  if (hold) return moveSteps(ctx, f, hold);
  return [];
}

/**
 * Steps that take a forklift standing on the cross aisle forward, the way it faces, to the next spot
 * clear of every lane mouth (out of the way of whoever waits behind it), and then plan on from there.
 */
function moveOnSteps(ctx: SimContext, f: Forklift): ForkliftStep[] | null {
  const c = Math.cos(f.heading);
  if (Math.abs(c) < 0.7 || Math.abs(f.z - INTERIOR.crossZ) > 1.3) return null;
  const dir = Math.sign(c);
  const z = INTERIOR.crossZ + dir * FORKLIFT.laneOffset;
  // the next clear spot that nobody stands on: it used to head for the spot a forklift queueing for a lane already
  // stood on, and, once it had driven through the one in its way, came to rest inside it
  let spot = moveOnSpot(ctx.L, f.x, dir);
  for (let k = 0; spot && k < 4 && spotTaken(ctx.s, f, spot.x, z); k++) spot = moveOnSpot(ctx.L, spot.x, dir);
  if (!spot || (spot.x - f.x) * dir < 1.5) return null;
  return [{ op: 'drive', path: [{ x: f.x, z: f.z }, { x: spot.x, z }] }, { op: 'replan' }];
}

/**
 * A pallet on its way into the racks (a put-away, or a delivery stored straight from the truck) whose rack slot lies in
 * `shut`, a lane a breakdown has shut: the slot is handed back and the pallet goes to the best free slot elsewhere, as
 * if that lane had no room. The new drop steps from where the forklift stands, or null when it must wait after all
 * (another kind of job, or no room anywhere else).
 */
function storeElsewhere(ctx: SimContext, f: Forklift, task: Task, shut: string): ForkliftStep[] | null {
  const { s, L } = ctx;
  const p = f.carried ? s.pallets[f.carried] : undefined;
  const old = task.destSlot;
  if (!p || !old || (task.type !== 'putaway' && task.type !== 'unload')) return null;
  const def = L.slots[old];
  if (!def || def.kind !== 'rack' || L.nodes[def.node]?.zone !== shut) return null;
  // the shut lane's free slots count as taken while the new slot is chosen
  const blocked: string[] = [];
  for (const id of L.rackSlotIds) {
    const st = s.slots[id];
    if (!st || st.reservedBy || st.palletId || L.nodes[L.slots[id]!.node]?.zone !== shut) continue;
    st.reservedBy = '-';
    blocked.push(id);
  }
  let slot: string | null;
  try {
    slot = chooseStorageSlot(ctx, p.sku, f.x, f.z, p.sorted);
  } finally {
    for (const id of blocked) s.slots[id]!.reservedBy = null;
  }
  if (!slot || slot === old) return null;
  if (s.slots[old]?.reservedBy === task.id) s.slots[old].reservedBy = null;
  s.slots[slot]!.reservedBy = task.id;
  task.destSlot = slot;
  return compileDropSteps(ctx, f, task);
}

/**
 * A forklift with no bay or charger to go to (more forklifts than places off the aisle) that stands where it should not
 * wait: inside a lane, holding it (its job was handed back there), so nobody else could get in; or on the cross aisle
 * on or right against another forklift in its lane (jobs out of the same lanes end at the same spot clear of their
 * mouths, so a second one came to rest inside the first, at Regional's east end of the aisle where the first cannot pull
 * forward). Steps to the nearest place it may stand by instead (as a player's "drive here" order picks one: clear of
 * the lane mouths, with room ahead to pull forward, not where another forklift stands or is heading), or null where it
 * stands is fine or there is nowhere. A lone forklift on the aisle stays where its job left it (moving those too made
 * forklifts stand in through traffic more: one holding up two or more others a third longer at Regional).
 */
export function standBySteps(ctx: SimContext, f: Forklift, all: Forklift[]): ForkliftStep[] | null {
  const { L } = ctx;
  if (f.parked > 0.01) return null;
  if (!f.locks.length) {
    if (Math.abs(f.z - INTERIOR.crossZ) > 1.3) return null;
    const dir = Math.sign(Math.cos(f.heading)) || 1;
    if (!spotTaken(ctx.s, f, f.x, INTERIOR.crossZ + dir * FORKLIFT.laneOffset)) return null;
  }
  const taken: { x: number; dir: number }[] = [...heldSpots(ctx.s, f)];
  for (const o of all) {
    if (o === f || o.parked > 0.01 || Math.abs(o.z - INTERIOR.crossZ) > 1.4) continue;
    // where it stands, and where a forklift on its way to stand by is heading
    const last = [...o.steps].reverse().find((st) => st.op === 'drive');
    const p = last?.op === 'drive' && !o.taskId ? last.path[last.path.length - 1]! : { x: o.x, z: o.z };
    taken.push({ x: p.x, dir: Math.sign(p.z - INTERIOR.crossZ) || 1 });
  }
  const spot = holdSpot(L, f, f.x, taken);
  if (!spot || (!f.locks.length && Math.abs(spot.x - f.x) < 0.3 && Math.abs(f.z - (INTERIOR.crossZ + spot.dir * FORKLIFT.laneOffset)) < 0.3)) return null;
  const steps = moveSteps(ctx, f, spot);
  return steps.length ? steps : null;
}

/** Is another forklift standing on this spot of the cross aisle? */
function spotTaken(s: GameState, f: Forklift, x: number, z: number): boolean {
  const reach = FORKLIFT.bodyFront + FORKLIFT.bodyRear + 0.3;
  return Object.values(s.forklifts).some((o) => o !== f && o.speed < 0.05 && Math.abs(o.z - z) < 1.0 && Math.abs(o.x - x) < reach);
}

/**
 * How far ahead a driving forklift looks for traffic on its route: room for both bodies (2.0 m of forks and load,
 * 1.3 m of counterweight), braking from full speed and a margin. It used to look 3.3 m ahead, centre to centre, so a
 * loaded follower came up inside the one in front before it saw it.
 */
const FOLLOW_SIGHT = 6.5;
/** Room a forklift leaves between its front and the body of one standing ahead when it stops behind it (m). */
const STOP_GAP = 0.3;

/** The pace to follow a leader moving away at `away` with `gap` metres between the bodies. */
function followSpeed(gap: number, away: number): number {
  if (gap <= 0.15) return 0;
  if (gap < 0.8) return (away * (gap - 0.15)) / 0.65;
  return away + Math.sqrt(2 * 2.4 * (gap - 0.8));
}

/** Seconds held up by `o` before the jam is broken: soon in a ring of forklifts, later behind one that will not move off. */
function jamLimit(s: GameState, f: Forklift, o: Forklift): number {
  const why = holdUp(s, f, o);
  return why === 'deadlock' ? FORKLIFT.ghostAfter : why === 'stuck' ? FORKLIFT.ghostAfter * 4 : FORKLIFT.ghostAfter * 25;
}

/**
 * Deadlock breaker of last resort: drive through `o` when the way will not clear by itself (a ring of forklifts
 * each waiting for the next), or after a long wait behind one that will not move off (broken down, nobody aboard)
 * and cannot be passed. The watchdog: however the rules come out, one that has not moved for a long while drives
 * on, so that no knot of forklifts can hold the warehouse up for good.
 */
function breakJam(s: GameState, f: Forklift, o: Forklift): void {
  if (trafficTrace.ghost) {
    const why = holdUp(s, f, o);
    const limit = jamLimit(s, f, o);
    const chain: string[] = [];
    holdUp(s, f, o, chain);
    const label = (f.stalledFor ?? 0) > FORKLIFT.watchdog && f.blockedFor <= limit ? 'watchdog' : why === 'deadlock' || why === 'stuck' ? why : `${why} (timed out)`;
    trafficTrace.ghost(f, o, `${label} [${f.id}→${chain.join('→')}]`);
  }
  f.stalledFor = 0;
  f.ghostUntil = s.time + 2.2;
  f.blockedFor = 0;
}

/** Seconds a forklift holds off turning round beside a stopped forklift before it turns anyway. */
const PIVOT_PATIENCE = 5;
/** Seconds a forklift waits in its bay for the aisle in front to clear before it backs out anyway. */
const BAY_PATIENCE = 12;


/** Is `g` behind `f` (on the side `f`'s tail points to)? */
function behind(f: Forklift, g: Forklift): boolean {
  return (g.x - f.x) * Math.cos(f.heading) + (g.z - f.z) * Math.sin(f.heading) < 0;
}

/** Stopped and staying stopped for now: queueing for a lane, idle, broken down or without a driver. */
function standsStill(s: GameState, o: Forklift): boolean {
  if (o.speed > 0.05) return false;
  if (!o.steps.length || o.brokenUntil > s.time || !crewed(s, o)) return true;
  const op = o.steps[o.stepIndex]?.op;
  return op === 'acquire' || op === 'hold';
}

/** Holding position for the player: it pulls forward (or gives up its place) for a forklift waiting behind it (see idleBehaviour). */
function makesWay(s: GameState, o: Forklift): boolean {
  return holdingPosition(o) && !o.taskId && !o.steps.length && o.brokenUntil <= s.time && crewed(s, o);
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
 * by: a ring of forklifts each waiting for the next ('deadlock'; a forklift
 * queueing for a lane waits for the one in it), a forklift that will not move
 * off by itself: parked, broken down, uncrewed or holding a pallet for orders
 * ('stuck'), the lane `f` queues for too ('queue'), or one still driving or
 * working that will clear the way ('moving').
 */
function holdUp(s: GameState, f: Forklift, o: Forklift, chain?: string[]): 'deadlock' | 'stuck' | 'queue' | 'moving' {
  const lane = nextLane(f);
  const seen = new Set<string>([f.id]);
  let cur: Forklift | undefined = o;
  for (let k = 0; cur && k < 16; k++) {
    chain?.push(cur.id);
    if (seen.has(cur.id)) return 'deadlock';
    seen.add(cur.id);
    if (cur.brokenUntil > s.time || !cur.steps.length || !crewed(s, cur)) return 'stuck';
    const op = cur.steps[cur.stepIndex]?.op;
    if (op === 'hold') return 'stuck';
    if (op === 'acquire' && cur.waitingFor) {
      if (cur.waitingFor === lane) return 'queue';
      // it goes once the forklift in that lane has come out
      const holder: string | undefined = s.locks[cur.waitingFor];
      if (!holder || !s.forklifts[holder]) return 'moving';
      cur = s.forklifts[holder];
      continue;
    }
    if ((op !== 'drive' && op !== 'advance') || cur.speed > 0.05 || !cur.blockedBy) return 'moving';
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
    // nothing comes off a truck that is no longer at this door (sent away mid-unload)
    if (!t || !isDockedStatus(t) || (task.dockId && t.assignedDock !== task.dockId)) return;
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
    // picked for an order, from the racks or cross-docked from a sort lane
    if ((def?.kind === 'rack' || def?.kind === 'sort' || def?.kind === 'repack') && sh?.type === 'outbound' && task.type === 'pick') {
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
      // an inbound tag, or one whose record is already gone, comes off: the pallet is plain stock now
      if (!sh || sh.type === 'inbound') {
        if (sh) {
          sh.loaded++;
          stockedInbound(s, sh);
        }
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
  // a pallet landing on a rack's wire deck rings differently from one set down on the floor or in a trailer
  const onRack = !!task.destSlot && L.slots[task.destSlot]?.kind === 'rack';
  ctx.fx.push({ type: 'sound', id: onRack ? 'rackClunk' : 'loadClunk', x: wp.x, z: wp.z });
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

/**
 * A delivery's dock-to-stock time, as a distribution centre measures it: from its arrival at the gate until the last
 * pallet off it is in the racks (or cross-docked to an order). Booked once, when the last one lands.
 */
export function stockedInbound(s: GameState, sh: Shipment): void {
  if (sh.stocked || (sh.status !== 'delivered' && sh.status !== 'cancelled')) return;
  if (sh.loaded + (sh.crossDocked ?? 0) < sh.picked) return;
  sh.stocked = true;
  const from = sh.steps.arrived ?? sh.steps.delivered ?? s.time;
  const list = (s.metrics.dockToStockSamples ??= []);
  list.push(gameMinutes(s.time - from));
  if (list.length > 24) list.shift();
}

export function finishTask(ctx: SimContext, f: Forklift): void {
  const { s } = ctx;
  const task: Task | undefined = f.taskId ? s.tasks[f.taskId] : undefined;
  if (task) {
    if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
    task.status = 'done';
    delete s.tasks[task.id];
    // a forklift that has loaded a cage onto a truck stays with that truck while it has more ready (taskSystem)
    f.loadingTruck = task.type === 'load' && task.to.kind === 'truck' && !f.carried ? task.to.truckId : null;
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

/** A player's order shows in the forklift's status at once, also while the game is paused (the tick re-derives it too). */
export function refreshStatus(ctx: SimContext, f: Forklift): void {
  if (f.brokenUntil <= ctx.s.time) f.status = deriveStatus(ctx, f);
}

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
    // idle on the cross aisle with a forklift held up behind it: it pulls forward out of the way (one holding
    // position for the player also for a forklift backing out of a parking bay across it, or pulling into one)
    const waiting = (g: Forklift) => behind(f, g) || (holdingPosition(f) && g.steps[g.stepIndex]?.op === 'advance');
    if (!f.chargerId && !f.parkedAt && crewed(s, f) && all.some((g) => g !== f && g.blockedBy === f.id && g.speed < 0.05 && waiting(g))) {
      const drive = moveOnSteps(ctx, f)?.[0];
      if (drive?.op === 'drive') {
        // Holding position for the player, and this would take it a long way from where it was sent (past the next
        // lanes): it gives the place up rather than creep off along the aisle, and still pulls forward to let that one by.
        const away = holdingPosition(f) ? Math.abs(drive.path[drive.path.length - 1]!.x - f.holdX!) : 0;
        if (away > HOLD_NEAR && away > Math.abs(f.x - f.holdX!)) {
          f.manual = false;
          f.holdX = null;
          notify(ctx, 'info', `${f.id} gave up its position`, 'It had to pull forward a long way from where you sent it to let traffic by, so it went back to automatic work.', { kind: 'forklift', id: f.id });
        }
        f.steps = [{ ...drive, makeWay: true }];
        f.stepIndex = 0;
        f.stepProgress = 0;
        continue;
      }
      // holding position for the player at the end of the line, with no room to pull forward: it gives up the
      // hold (and drives off to park or work, below) rather than shut that one in (one stopped short of a place
      // it may wait, by a breakdown as it pulled forward, moves on to one first: below)
      if (holdingPosition(f) && canHoldHere(L, f)) {
        f.manual = false;
        f.holdX = null;
        notify(ctx, 'info', `${f.id} gave up its position`, 'It stood in another forklift’s way with no room to pull forward, so it went back to automatic work.', { kind: 'forklift', id: f.id });
      }
    }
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
    // A charge ordered while it was carrying: go now the pallet is down, to the charger it was given unless that
    // one has been taken meanwhile (it waits, out of dispatch, until a charger is free).
    if (f.chargeAfterJob) {
      const chosen = typeof f.chargeAfterJob === 'string' && chargerOpen(ctx, f, f.chargeAfterJob) ? f.chargeAfterJob : null;
      const c = chosen ?? f.chargerId ?? freeCharger(ctx, f);
      if (c && sendToCharger(ctx, f, c, 100)) {
        f.chargeAfterJob = false;
        continue;
      }
    }
    // a driver whose shift is over just parks it for the next crew (unless it is holding position, below)
    const onShift = canWork(s, f);
    // Low battery: head for a charger (or wait for one to free up). One holding position for the player
    // goes too, so it never runs flat there; that ends the hold, and once charged it is back on automatic work.
    const threshold = s.settings.chargeThreshold;
    if (onShift && !f.chargerId && f.battery < threshold) {
      const c = freeCharger(ctx, f);
      if (c) {
        if (holdingPosition(f)) {
          f.manual = false;
          f.holdX = null;
          notify(ctx, 'info', `${f.id} left its position to charge`, `Battery at ${Math.round(f.battery)}%. Once charged it goes back to automatic work.`, { kind: 'forklift', id: f.id });
        }
        sendToCharger(ctx, f, c);
        continue;
      }
    }
    // Holding position where the player sent it: it stays put (making way, above, when it must) until resumed,
    // handed over where it stands at a change of crew (with no relief coming the driver parks it: see staffSystem).
    // Anywhere it may not wait (in a lane or a junction, where a breakdown as it pulled forward left it) it moves on to
    // the nearest place it may, if that is no further from where it was sent, or failing that goes back to automatic work.
    if (holdingPosition(f)) {
      if (canHoldHere(L, f)) continue;
      const spot = holdSpot(L, f, f.holdX!, heldSpots(s, f));
      const steps = spot && Math.abs(spot.x - f.holdX!) <= Math.max(HOLD_NEAR, Math.abs(f.x - f.holdX!)) ? moveSteps(ctx, f, spot) : [];
      if (steps.length) {
        f.steps = steps;
        f.stepIndex = 0;
        f.stepProgress = 0;
        continue;
      }
      f.manual = false;
      f.holdX = null;
      notify(ctx, 'info', `${f.id} gave up its position`, 'It had stopped where it may not wait, with nowhere near to move on to, so it went back to automatic work.', { kind: 'forklift', id: f.id });
    }
    // Smart dispatch tops up batteries during lulls.
    if (onShift && !f.chargerId && ctx.mods.smart && f.battery < 45) {
      const pending = Object.values(s.tasks).filter((t) => t.status === 'pending').length;
      const idleCount = all.filter((o) => forkliftAvailable(s, o)).length;
      if (pending === 0 && idleCount > 1) {
        const c = freeCharger(ctx, f);
        if (c) {
          sendToCharger(ctx, f, c);
          continue;
        }
      }
    }
    // Park when idle for a moment (not when already parked or plugged in).
    if (!f.chargerId && !f.parkedAt && s.time - f.idleSince > 1.5) {
      // a bay is taken while it is booked, or while a forklift is still in it (one called away gives
      // up its booking before it has backed out)
      const taken = new Set(all.filter((o) => o !== f && o.parkedAt).map((o) => o.parkedAt));
      const occupied = (p: { x: number; z: number }) => all.some((o) => o !== f && Math.abs(o.x - p.x) < 1.2 && Math.abs(o.z - p.z) < 2.2);
      let best: { x: number; z: number; node: string } | null = null;
      let bd = Infinity;
      L.parkSpots.forEach((p) => {
        if (taken.has(`P:${p.x}`) || occupied(p)) return;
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
      } else {
        // every bay taken (a big fleet): it plugs in at a free charger rather than stand on the cross aisle
        const c = onShift ? freeCharger(ctx, f) : null;
        if (c) sendToCharger(ctx, f, c);
        else {
          // no bay and no charger: it stands by on the cross aisle, but never on another forklift
          const steps = standBySteps(ctx, f, all);
          if (steps) {
            f.steps = steps;
            f.stepIndex = 0;
            f.stepProgress = 0;
          }
        }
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

/** The charger is open to this forklift: nobody booked on it or standing in its bay, or its own reservation. */
export function chargerOpen(ctx: SimContext, f: Forklift, chargerId: string): boolean {
  const st = ctx.s.chargers[chargerId];
  return !!st && (st.forkliftId === f.id || (!st.forkliftId && !bayTaken(ctx, chargerId, f)));
}

/**
 * Is another forklift standing in this charger's bay, booked or not? One can be left there without a booking (its
 * job or a breakdown let the charger go before it backed out, and then its driver went home), and the next one
 * sent to that charger used to drive into the bay on top of it.
 */
function bayTaken(ctx: SimContext, chargerId: string, except?: Forklift): boolean {
  const c = ctx.L.chargers.find((k) => k.id === chargerId);
  return !!c && Object.values(ctx.s.forklifts).some((o) => o !== except && Math.hypot(o.x - c.x, o.z - c.z) < 1.8);
}

export function freeCharger(ctx: SimContext, f?: Forklift): string | null {
  const { s, L } = ctx;
  for (const c of L.chargers) {
    const st = s.chargers[c.id];
    if (st && !st.forkliftId && !bayTaken(ctx, c.id, f)) return c.id;
  }
  return null;
}

export function sendToCharger(ctx: SimContext, f: Forklift, chargerId: string, target = FORKLIFT.chargeTarget): boolean {
  const { s } = ctx;
  const st = s.chargers[chargerId];
  if (!st || !chargerOpen(ctx, f, chargerId)) return false;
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
