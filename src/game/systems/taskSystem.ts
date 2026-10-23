/**
 * TaskSystem — the forklift work queue.
 *
 * Tasks are created by the dock, shipment and inventory systems (unload, load,
 * pick, put-away) or by the player (move, recount). Every few ticks pending
 * tasks are matched to available forklifts: highest priority first, and for
 * each task the nearest suitable forklift wins. Destinations that need a slot
 * (storage, staging) are reserved at assignment time so two forklifts never
 * race for the same space. The task is then compiled into primitive forklift
 * steps (drive / turn / fork / advance / pick / drop / locks) that the
 * ForkliftSystem executes.
 */
import type { Forklift, ForkliftStep, GameState, Pallet, Shipment, Task, TaskType, Truck, Vec2 } from '../../types/game';
import { FORKLIFT } from '../config/balance';
import { FLOOR_Y, HEADINGS, INTERIOR, dockX, getLayout, type NavNode, type SiteLayout } from '../layout/siteLayout';
import { bodiesOverlap, inAnyBox } from './junctions';
import { findPath, isLockedZone, lanePoints, mainEntry, mouths, nearestNode, pathLength } from '../pathfinding/navGraph';
import type { SimContext } from '../simulation/context';
import { findHoldSlot, findSortSlot, findStageSlot, isDockedStatus, isOnSite, leaveBy, slotFree } from '../simulation/helpers';
import { chooseStorageSlot, noteTripStart } from './slottingSystem';
import { canWork } from './staffSystem';
import { clockString, gameMinutes, isSet } from '../../utils/format';

// ---------------------------------------------------------------------------
// Priorities
// ---------------------------------------------------------------------------

const BASE_PRIORITY: Record<TaskType, number> = {
  load: 62,
  unload: 58,
  pick: 48,
  putaway: 42,
  move: 70,
  recount: 30,
};

export function taskPriority(s: GameState, type: TaskType, truck: Truck | null, sh: Shipment | null): number {
  let p = BASE_PRIORITY[type];
  const policy = s.settings.taskPolicy;
  const inbound = type === 'unload' || type === 'putaway';
  const outbound = type === 'pick' || type === 'load';
  if (policy === 'inbound' && inbound) p += 18;
  if (policy === 'outbound' && outbound) p += 18;
  if (sh?.priority === 'rush') p += 30;
  else if (sh?.priority === 'express') p += 10;
  if (truck?.priority) p += 40;
  // a collection has no deadline: its picks wait behind every order and put-away until its truck is at the door
  if (type === 'pick' && sh?.collection) p -= 25;
  return p;
}

// ---------------------------------------------------------------------------
// Dispatch
// ---------------------------------------------------------------------------

/**
 * Priority used for dispatch: the stored priority plus live urgency. Picks for
 * a truck that is already on a dock jump ahead (it is burning dock time);
 * a planned order (operations software, or logistics coordinators in the
 * office) also weighs how close its deadline is (for an outbound load, its
 * leave-by time).
 */
export function effectivePriority(ctx: SimContext, task: Task): number {
  const { s } = ctx;
  let p = task.priority;
  const sh = task.shipmentId ? s.shipments[task.shipmentId] : undefined;
  if (task.type === 'pick' && sh?.truckId) {
    const t = s.trucks[sh.truckId];
    if (t && (isDockedStatus(t) || t.status === 'docking' || t.status === 'movingToDock')) p += 22;
  }
  // the longer a truck has stood at its door, the more its work counts (no truck is starved)
  const truck = task.truckId ? s.trucks[task.truckId] : undefined;
  if (truck && isDockedStatus(truck) && isSet(truck.dockedAt)) p += Math.min(DOCKED_AGING.max, gameMinutes(s.time - truck.dockedAt) * DOCKED_AGING.perMinute);
  if (ctx.mods.planned && sh) {
    // an outbound load must be done by its leave-by time, a road trip before the customer's deadline
    const left = leaveBy(sh) - s.time;
    p += Math.max(0, Math.min(25, (600 - left) / 24));
  }
  return p;
}

/** Priority a docked truck's jobs gain per game minute at the door, up to a cap. */
export const DOCKED_AGING = { perMinute: 0.5, max: 20 };

export function forkliftAvailable(s: GameState, f: Forklift): boolean {
  if (f.brokenUntil > s.time || f.taskId || f.manual) return false;
  // a charge the player ordered comes before the next job
  if (f.chargeAfterJob) return false;
  // nobody aboard (or the driver's shift is over): it takes no new work
  if (!canWork(s, f)) return false;
  if (f.battery <= FORKLIFT.criticalBattery) return false;
  // charging forklifts stay put unless nearly full
  if (f.chargerId && f.battery < Math.min(f.chargeTarget || FORKLIFT.chargeTarget, 90)) return false;
  // below the charge threshold it goes to charge rather than start another job, if a charger is free
  if (!f.chargerId && f.battery < s.settings.chargeThreshold && Object.values(s.chargers).some((c) => !c.forkliftId)) return false;
  // parking manoeuvres can be interrupted only on the open floor
  if (f.steps.length && (f.locks.length || f.waitingFor)) return false;
  // still driving out of a junction, breaking a jam, or not yet clear of a forklift it drove through:
  // the next job starts once it is clear (a new route would have it turn round where it stands)
  if (f.steps.length && (inAnyBox(getLayout(s), f) || s.time < f.ghostUntil + 1.5 || Object.values(s.forklifts).some((o) => o !== f && bodiesOverlap(f, o)))) return false;
  return true;
}

function pickupPoint(s: GameState, L: SiteLayout, task: Task): Vec2 | null {
  if (task.from.kind === 'truck') {
    const t = s.trucks[task.from.truckId];
    if (!t?.assignedDock) return null;
    return { x: dockX(t.assignedDock), z: INTERIOR.doorNodeZ };
  }
  if (task.from.kind === 'slot') {
    const def = L.slots[task.from.slotId];
    return def ? { x: def.x, z: def.z } : null;
  }
  return null;
}

/** Is the job's pallet still where the job picks it up (on its truck, or in its slot)? */
function atPickup(task: Task, p: Pallet): boolean {
  if (task.from.kind === 'truck') return p.loc.kind === 'truck' && p.loc.truckId === task.from.truckId;
  if (task.from.kind === 'slot') return p.loc.kind === 'slot' && p.loc.slotId === task.from.slotId;
  return true;
}

/** Can this task start right now? Sets `blockedReason` when it cannot. */
function assignable(ctx: SimContext, task: Task): boolean {
  const { s, L } = ctx;
  task.blockedReason = '';
  const pallet = task.palletId ? s.pallets[task.palletId] : undefined;
  if (task.palletId && !pallet) return false;
  if (task.dockId && s.docks[task.dockId]?.status === 'offline') {
    task.blockedReason = `Dock ${s.docks[task.dockId]!.number} is offline`;
    return false;
  }
  switch (task.type) {
    case 'unload': {
      const t = task.truckId ? s.trucks[task.truckId] : undefined;
      if (!t || !isDockedStatus(t) || !pallet || pallet.loc.kind !== 'truck') return false;
      return true;
    }
    case 'load': {
      const t = task.truckId ? s.trucks[task.truckId] : undefined;
      if (!t || !isDockedStatus(t)) return false;
      return !!pallet && pallet.loc.kind === 'slot';
    }
    case 'pick':
    case 'putaway':
    case 'move':
    case 'recount':
      return !!pallet && pallet.loc.kind === 'slot' && !!L.slots[pallet.loc.slotId];
    default:
      return false;
  }
}

/** Reserve the drop location. Returns false (with a reason) when there is nowhere to go. */
function resolveDestination(ctx: SimContext, task: Task): boolean {
  const { s, L } = ctx;
  const pallet = task.palletId ? s.pallets[task.palletId] : undefined;
  if (!pallet) return false;
  const reserve = (slotId: string) => {
    s.slots[slotId]!.reservedBy = task.id;
    task.destSlot = slotId;
  };
  switch (task.type) {
    case 'unload': {
      const dx = task.dockId ? dockX(task.dockId) : 0;
      // with a sorting area a delivery goes into a sort lane first, to be scanned (a full area falls back to the racks)
      if (L.sortingArea && !pallet.sorted) {
        const lane = findSortSlot(ctx, dx);
        if (lane) {
          reserve(lane);
          return true;
        }
      }
      const slot = chooseStorageSlot(ctx, pallet.sku, dx, INTERIOR.crossZ, pallet.sorted);
      if (slot) {
        reserve(slot);
        return true;
      }
      const stage = task.dockId ? findStageSlot(ctx, task.dockId) : null;
      if (stage) {
        reserve(stage);
        return true;
      }
      task.blockedReason = 'Storage full: nowhere to put pallets';
      return false;
    }
    case 'putaway': {
      const def = pallet.loc.kind === 'slot' ? L.slots[pallet.loc.slotId] : undefined;
      const slot = chooseStorageSlot(ctx, pallet.sku, def?.x ?? 0, INTERIOR.crossZ, pallet.sorted);
      if (!slot) {
        task.blockedReason = 'Storage full';
        return false;
      }
      reserve(slot);
      return true;
    }
    case 'pick': {
      const sh = task.shipmentId ? s.shipments[task.shipmentId] : undefined;
      if (!sh) return false;
      const t = sh.truckId ? s.trucks[sh.truckId] : undefined;
      if (t && isDockedStatus(t) && t.assignedDock && s.docks[t.assignedDock]?.status !== 'offline') {
        task.to = { kind: 'truck', truckId: t.id };
        task.truckId = t.id;
        task.dockId = t.assignedDock;
        task.destSlot = null;
        return true;
      }
      const dock = sh.plannedDock ?? L.docks[0]!.id;
      // staged in its door's lane, where the loads are short hops once the truck docks; at the hub an order whose
      // truck is not on site yet overflows into the holding strip when its door's lane is full (its loads go straight
      // from there onto the truck once it docks), so a full lane never stops the picking
      const stage = findStageSlot(ctx, dock) ?? (L.holdSlotIds.length && (!t || !isOnSite(t)) ? findHoldSlot(ctx, dockX(dock)) : null);
      if (!stage) {
        task.blockedReason = L.holdSlotIds.length ? 'Staging lanes and the holding strip are full' : 'Staging lanes are full';
        return false;
      }
      task.to = { kind: 'outbound', shipmentId: sh.id };
      reserve(stage);
      return true;
    }
    case 'load':
      return true;
    case 'move': {
      if (task.destSlot) {
        const st = s.slots[task.destSlot];
        if (!st || st.palletId || (st.reservedBy && st.reservedBy !== task.id)) {
          task.blockedReason = 'Destination is occupied';
          return false;
        }
        st.reservedBy = task.id;
        return true;
      }
      if (task.to.kind === 'truck') return true;
      return false;
    }
    case 'recount':
      return true;
    default:
      return false;
  }
}

export function taskSystem(ctx: SimContext): void {
  const { s } = ctx;
  // drop stale tasks whose pallet vanished (truck left etc.), or has already gone where the job would take it from
  // (a forklift that broke down on its way out of a lane after setting the pallet down put its finished job back in
  // the list, where it waited for ever: an unload for a truck long gone, its pallet in the racks)
  for (const task of Object.values(s.tasks)) {
    if (task.status !== 'pending' || !task.palletId) continue;
    const p = s.pallets[task.palletId];
    if (!p) {
      if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
      delete s.tasks[task.id];
    } else if (p.loc.kind !== 'forklift' && !atPickup(task, p)) cancelTask(s, task);
  }
  if (s.tick % 6 !== 0) return;
  // Forklifts in each lane or with it still ahead of them, and the jobs a full or shut lane holds back (LANE_ADMIT),
  // judged every round whether or not a forklift is free, so the job list and the dock panels say why a job waits.
  const claims = laneClaims(s);
  for (const t of Object.values(s.tasks)) {
    if (t.status !== 'pending') continue;
    const pick = pickupPoint(s, ctx.L, t);
    if (pick) holdBack(ctx, claims, t, pick);
  }
  const available = Object.values(s.forklifts).filter((f) => forkliftAvailable(s, f));
  if (!available.length) return;
  // forklifts already working each dock lane (see DOCK_LANE)
  const atDock: Record<string, number> = {};
  for (const t of Object.values(s.tasks)) {
    if (t.status !== 'active') continue;
    const d = laneOf(s, t);
    if (d) atDock[d] = (atDock[d] ?? 0) + 1;
  }
  const queue = Object.values(s.tasks)
    .filter((t) => t.status === 'pending')
    .map((t) => ({ t, p: effectivePriority(ctx, t), d: laneOf(s, t) }));
  // A forklift that has started loading a truck keeps loading it: its next job is that truck's next cage that is
  // ready at the door, ahead of everything else, until the truck is loaded or nothing more is ready for it. (It
  // is at the door already, so it takes no more of the lane than it has; a lane shut by a breakdown still holds it.)
  for (const f of [...available]) {
    if (!f.loadingTruck) continue;
    const t = s.trucks[f.loadingTruck];
    if (!t || !isDockedStatus(t) || !t.assignedDock) {
      f.loadingTruck = null;
      continue;
    }
    let best: (typeof queue)[number] | null = null;
    for (const q of queue) {
      if (q.t.type !== 'load' || q.t.to.kind !== 'truck' || q.t.to.truckId !== t.id) continue;
      if (q.t.manual && q.t.forkliftId && q.t.forkliftId !== f.id) continue;
      if (!assignable(ctx, q.t) || !pickupPoint(s, ctx.L, q.t)) continue;
      if (!best || q.p > best.p || (q.p === best.p && q.t.createdAt < best.t.createdAt)) best = q;
    }
    if (!best || !resolveDestination(ctx, best.t)) {
      f.loadingTruck = null;
      continue;
    }
    startTask(ctx, f, best.t);
    available.splice(available.indexOf(f), 1);
    queue.splice(queue.indexOf(best), 1);
    const lane = laneOf(s, best.t);
    if (lane) atDock[lane] = (atDock[lane] ?? 0) + 1;
    for (const z of plannedLanes(f)) claims[z] = (claims[z] ?? 0) + 1;
  }
  const rank = (x: (typeof queue)[number]) => x.p - (x.d ? lanePenalty(atDock[x.d] ?? 0) : 0);
  while (available.length && queue.length) {
    let bi = 0;
    for (let i = 1; i < queue.length; i++) {
      const a = queue[i]!;
      const b = queue[bi]!;
      const diff = rank(a) - rank(b);
      if (diff > 0 || (diff === 0 && a.t.createdAt < b.t.createdAt)) bi = i;
    }
    const { t: task, d: lane } = queue.splice(bi, 1)[0]!;
    // a door with its forklifts on its work already (one inside, one on the way, or one alone by the setting) takes no
    // more for now: a third would only stand on the cross aisle, where there is seldom room to wait near the door
    if (lane && (atDock[lane] ?? 0) >= forkliftsPerDoor(s)) continue;
    if (!assignable(ctx, task)) continue;
    const pick = pickupPoint(s, ctx.L, task);
    if (!pick) continue;
    // A lane already taken by as many forklifts as it can take (one inside and one on its way or queueing for it), or
    // shut by a breakdown, admits no more work for now: another forklift would only queue on the cross aisle in
    // everyone's way, so the job waits here instead and the forklift takes other work. (Judged again here: the jobs
    // started this round count. A player's own order goes as soon as its lane has room to queue.)
    if (holdBack(ctx, claims, task, pick)) continue;
    // nearest suitable forklift (smart dispatch also weighs battery)
    let best: Forklift | null = null;
    let bestScore = Infinity;
    for (const f of available) {
      if (task.manual && task.forkliftId && task.forkliftId !== f.id) continue;
      let score = Math.abs(f.x - pick.x) + Math.abs(f.z - pick.z);
      if (ctx.mods.smart) score += (100 - f.battery) * 0.35;
      if (f.chargerId) score += 25;
      if (score < bestScore) {
        bestScore = score;
        best = f;
      }
    }
    if (!best) continue;
    if (!resolveDestination(ctx, task)) continue;
    startTask(ctx, best, task);
    available.splice(available.indexOf(best), 1);
    if (lane) atDock[lane] = (atDock[lane] ?? 0) + 1;
    for (const z of plannedLanes(best)) claims[z] = (claims[z] ?? 0) + 1;
  }
}

/**
 * Is the lane a job's pick-up point lies in full: one forklift inside and one queueing for it? A
 * third would only stand on the cross aisle in everyone's way, so dispatch holds the job back.
 */
function laneBusy(ctx: SimContext, pick: Vec2): boolean {
  const { s, L } = ctx;
  const zone = nearestNode(L, pick.x, pick.z).zone;
  if (!isLockedZone(zone) || !s.locks[zone]) return false;
  return (s.lockQueue[zone] ?? []).some((id) => s.forklifts[id]?.waitingFor === zone);
}

/**
 * Forklifts a lane admits work for at once: the one inside it and one on its way or queueing at its mouth.
 * The cross aisle has room to wait clear of the lane mouths for about one forklift per lane (fewer at the
 * biggest sites, where the junctions are 1-6 m apart), so a third sent there only stands in the way.
 */
export const LANE_ADMIT = 2;

/**
 * A test switch, never changed by the game: `ownDoorRule: false` brings back 1.10.0's admission, which counted a
 * docked truck's own work at its door against LANE_ADMIT with every other errand to that lane (the cause of 1.10's
 * evening reputation collapse at a grown site). The multi-day regression suite (scripts/peaks.ts
 * `--reintroduce=v1.10-admission`) and tests/peaks.test.ts turn it off to prove they still catch that collapse.
 */
export const ADMISSION = { ownDoorRule: true };

/** Lanes a forklift's plan still has to queue for (not those it holds), once each. */
export function plannedLanes(f: Forklift): string[] {
  const out: string[] = [];
  for (let k = f.stepIndex; k < f.steps.length; k++) {
    const st = f.steps[k]!;
    if (st.op === 'acquire' && !f.locks.includes(st.zone) && !out.includes(st.zone)) out.push(st.zone);
  }
  return out;
}

/** For every lane: the forklift inside it (if any) and those with it still ahead in their plans. */
export function laneClaims(s: GameState): Record<string, number> {
  const out: Record<string, number> = {};
  for (const [z, id] of Object.entries(s.locks)) if (s.forklifts[id]) out[z] = 1;
  for (const f of Object.values(s.forklifts)) for (const z of plannedLanes(f)) out[z] = (out[z] ?? 0) + 1;
  return out;
}

/**
 * Hold a job back in the list while a lane it needs cannot take another forklift (see LANE_ADMIT), saying why, and
 * let it go (forgetting the reason) once it can. True while it is held. A player's own order is held only while its
 * lane has a forklift inside and another queueing, as before.
 */
function holdBack(ctx: SimContext, claims: Record<string, number>, task: Task, pick: Vec2): boolean {
  if (task.manual) return laneBusy(ctx, pick);
  const full = crowdedLane(ctx, claims, task, pick);
  if (full) {
    task.heldBy = full.zone;
    task.blockedReason = full.why;
    return true;
  }
  if (task.heldBy) {
    delete task.heldBy;
    task.blockedReason = '';
  }
  return false;
}

/**
 * The lane a job would have to queue for that cannot take it yet, and why: shut by a forklift broken down inside it,
 * or already taken by as many forklifts as it admits (its truck's own door: one inside and one queueing). Where the job
 * picks up, or (an unload into the sorting area) the sorting area it would take the pallet to. Null when it can go.
 */
function crowdedLane(ctx: SimContext, claims: Record<string, number>, task: Task, pick: Vec2): { zone: string; why: string } | null {
  const { s, L } = ctx;
  const check = (zone: string) => {
    const holderId = s.locks[zone];
    const holder = holderId ? s.forklifts[holderId] : undefined;
    if (holder && holder.brokenUntil > s.time + BROKEN_LANE_WAIT) {
      return { zone, why: `${laneLabel(zone)} is shut: ${holder.id} has broken down in it (back in service at ${clockString(holder.brokenUntil)})` };
    }
    const n = claims[zone] ?? 0;
    // A truck's own work at the door it stands at keeps 1.9's rule there (as a player's order does): held only while one
    // forklift is inside and another queueing. Counted against LANE_ADMIT with every errand to that lane, it stood
    // behind picks for later orders and put-aways out of the staging lane; at a grown site's evening peak the trucks
    // stood at their doors, the next found none free, and reputation fell from about 80 to under 40 in an evening.
    if (ADMISSION.ownDoorRule && zone === ownDoorLane(s, task)) {
      const queued = !!s.locks[zone] && (s.lockQueue[zone] ?? []).some((id) => s.forklifts[id]?.waitingFor === zone);
      return queued ? { zone, why: `${laneLabel(zone)} has a forklift in it and another queueing: the job starts when one is through` } : null;
    }
    if (n >= LANE_ADMIT) return { zone, why: `${laneLabel(zone)} has ${n} forklifts in it or on their way, all it takes at once: the job starts when one is through` };
    return null;
  };
  const zone = nearestNode(L, pick.x, pick.z).zone;
  const here = isLockedZone(zone) ? check(zone) : null;
  if (here) return here;
  // a delivery goes to a sort lane first (resolveDestination), when there is one free
  const pallet = task.palletId ? s.pallets[task.palletId] : undefined;
  if (task.type === 'unload' && L.sortingArea && pallet && !pallet.sorted) return check('sort');
  return null;
}

/** The lane of the door where the truck a job serves stands (its load or unload, or a pick going onto it), if it does. */
function ownDoorLane(s: GameState, task: Task): string | null {
  const sh = task.shipmentId ? s.shipments[task.shipmentId] : undefined;
  const id = task.truckId ?? (task.type === 'pick' ? sh?.truckId : null);
  const t = id ? s.trucks[id] : undefined;
  return t && isDockedStatus(t) && t.assignedDock ? `dock:${t.assignedDock}` : null;
}

/** The lane holding an automatic job back now, and why, as dispatch judges it with these claims (null: it may go). */
export function laneHold(ctx: SimContext, claims: Record<string, number>, task: Task): { zone: string; why: string } | null {
  const pick = pickupPoint(ctx.s, ctx.L, task);
  return pick ? crowdedLane(ctx, claims, task, pick) : null;
}

/** Seconds of a repair still to run for which a lane with a broken-down forklift in it counts as shut. */
export const BROKEN_LANE_WAIT = 6;

/** "Dock 2's lane", "Aisle 3", "The sorting area". */
function laneLabel(zone: string): string {
  if (zone === 'sort') return 'The sorting area';
  if (zone === 'sort2') return "The sorting area's east lane";
  if (zone === 'hold') return 'The holding strip';
  // as the forklift panel names them (ui-model/waiting's laneTitle)
  if (zone.startsWith('dock:')) return `Dock ${zone.slice(6)}'s lane`;
  if (zone.startsWith('aisle:')) return `Aisle ${zone.slice(7)}`;
  if (zone === 'cold') return 'The cold room';
  if (zone === 'hazard') return 'The hazard cage';
  return 'Its lane';
}

/**
 * A dock lane takes one forklift at a time: two working the same door keep it
 * busy (one inside, one on its way), a third would only queue at the junction.
 * So from the second forklift on, further work at that door ranks lower and
 * spare forklifts serve another truck instead.
 */
export const DOCK_LANE = { comfortable: 2, penalty: 14 };

/** Forklifts a door takes on its work at once: the site's setting (1 or 2), two for a save from before it. */
export function forkliftsPerDoor(s: GameState): number {
  const n = s.settings.forkliftsPerDoor;
  return n === 1 ? 1 : DOCK_LANE.comfortable;
}

/** Priority lost by a job at a door that `working` forklifts are already serving. */
export function lanePenalty(working: number): number {
  return Math.max(0, working - DOCK_LANE.comfortable + 1) * DOCK_LANE.penalty;
}

/** The dock lane a task works in (a truck door or a staging lane), if any. */
export function laneOf(s: GameState, task: Task): string | null {
  if (task.dockId) return task.dockId;
  if (task.type === 'pick' && task.shipmentId) return s.shipments[task.shipmentId]?.plannedDock ?? null;
  return null;
}

export function startTask(ctx: SimContext, f: Forklift, task: Task): void {
  const { s } = ctx;
  task.status = 'active';
  task.forkliftId = f.id;
  task.startedAt = s.time;
  task.blockedReason = '';
  delete task.heldBy;
  f.taskId = task.id;
  if (f.chargerId) leaveCharger(s, f);
  noteTripStart(s, f, task.id, task.type);
  const steps = compileTaskSteps(ctx, f, task);
  f.steps = steps;
  f.stepIndex = 0;
  f.stepProgress = 0;
}

/** Leave whatever lane queue the forklift is in. */
export function leaveQueue(s: GameState, f: Forklift): void {
  if (!f.waitingFor) return;
  s.lockQueue[f.waitingFor] = (s.lockQueue[f.waitingFor] ?? []).filter((x) => x !== f.id);
  f.waitingFor = null;
}

/**
 * A forklift's plans were cut short (a new order, a breakdown): it leaves any
 * lane queue and hands on its locks, except the lane it is standing in. That
 * one it keeps until it has driven out, or the next forklift would meet it
 * head-on inside.
 */
export function dropLocks(ctx: SimContext, f: Forklift): void {
  const { s, L } = ctx;
  const here = L.nodes[currentNode(L, f)]?.zone;
  for (const z of f.locks) if (z !== here && s.locks[z] === f.id) delete s.locks[z];
  f.locks = f.locks.filter((z) => z === here && s.locks[z] === f.id);
  leaveQueue(s, f);
}

export function leaveCharger(s: GameState, f: Forklift): void {
  if (f.chargerId) {
    const c = s.chargers[f.chargerId];
    if (c && c.forkliftId === f.id) c.forkliftId = null;
  }
  f.chargerId = null;
  f.chargeTarget = 0;
}

// ---------------------------------------------------------------------------
// Step compiler
// ---------------------------------------------------------------------------

interface WorkPoint {
  node: string;
  heading: number;
  advance: number;
  fork: number;
  /** At a truck door: the pallet is checked and signed for here. */
  dockId?: string;
}

function workPointFrom(ctx: SimContext, task: Task): WorkPoint | null {
  const { s, L } = ctx;
  if (task.from.kind === 'truck') {
    const t = s.trucks[task.from.truckId];
    if (!t?.assignedDock) return null;
    const dock = L.docks.find((d) => d.id === t.assignedDock);
    if (!dock) return null;
    return { node: dock.doorNode, heading: HEADINGS.south, advance: INTERIOR.truckPalletZ - FORKLIFT.reach - INTERIOR.doorNodeZ, fork: 0.08, dockId: dock.id };
  }
  if (task.from.kind === 'slot') {
    const def = L.slots[task.from.slotId];
    if (!def) return null;
    return { node: def.node, heading: def.heading, advance: def.advance, fork: def.y - FLOOR_Y };
  }
  return null;
}

function workPointTo(ctx: SimContext, task: Task): WorkPoint | null {
  const { s, L } = ctx;
  if (task.destSlot) {
    const def = L.slots[task.destSlot];
    if (!def) return null;
    return { node: def.node, heading: def.heading, advance: def.advance, fork: def.y - FLOOR_Y + 0.04 };
  }
  if (task.to.kind === 'truck') {
    const t = s.trucks[task.to.truckId];
    if (!t?.assignedDock) return null;
    const dock = L.docks.find((d) => d.id === t.assignedDock);
    if (!dock) return null;
    return { node: dock.doorNode, heading: HEADINGS.south, advance: INTERIOR.truckPalletZ - FORKLIFT.reach - INTERIOR.doorNodeZ, fork: 0.1, dockId: dock.id };
  }
  return null;
}

/** Node the forklift is effectively standing on (after backing out of a spot). */
export function currentNode(L: SiteLayout, f: Forklift): string {
  return nearestNode(L, f.x - Math.cos(f.heading) * f.parked, f.z - Math.sin(f.heading) * f.parked).id;
}

/**
 * Where a route out of the forklift's position starts. Standing on the cross
 * aisle between two junctions, it sets off towards whichever of them makes
 * the shorter trip instead of first doubling back to the nearer one.
 */
function departure(ctx: SimContext, f: Forklift, toNode: string): { node: string; startAt?: Vec2 } {
  const { L } = ctx;
  const node = currentNode(L, f);
  if (f.parked > 0.01 || Math.abs(f.z - INTERIOR.crossZ) > 1.3) return { node };
  let west: NavNode | null = null;
  let east: NavNode | null = null;
  for (const n of Object.values(L.nodes)) {
    if (n.zone !== 'main') continue;
    if (n.x <= f.x && (!west || n.x > west.x)) west = n;
    if (n.x >= f.x && (!east || n.x < east.x)) east = n;
  }
  if (!west || !east || west === east || Math.min(f.x - west.x, east.x - f.x) < 0.3) return { node };
  let best = node;
  let bestCost = Infinity;
  for (const n of [west, east]) {
    const ids = findPath(L, n.id, toNode);
    if (!ids) continue;
    const cost = Math.abs(f.x - n.x) + pathLength(L, ids);
    if (cost < bestCost) {
      bestCost = cost;
      best = n.id;
    }
  }
  return { node: best, startAt: { x: f.x, z: f.z } };
}

/**
 * Does a forklift standing at `x` on the cross aisle, facing `dir` (+1 east, -1 west), keep clear of every lane mouth
 * (by `slack` more at each end of its body; less when negative)?
 */
function clearOfMouths(L: SiteLayout, x: number, dir: number, slack = 0): boolean {
  const a = x - dir * (FORKLIFT.bodyRear + slack);
  const b = x + dir * (FORKLIFT.bodyFront + slack);
  const lo = Math.min(a, b);
  const hi = Math.max(a, b);
  return mouths(L).every((m) => hi <= m.x - FORKLIFT.mouthHalf || lo >= m.x + FORKLIFT.mouthHalf);
}

/** Cross-aisle node coordinates west to east. */
function mainXs(L: SiteLayout): number[] {
  return Object.values(L.nodes)
    .filter((n) => n.zone === 'main')
    .map((n) => n.x)
    .sort((a, b) => a - b);
}

/**
 * The nearest place on the cross aisle, driving from `fromX` in direction
 * `dir`, where a forklift can stop without standing in any lane mouth (by
 * `slack` to spare), and the cross-aisle nodes just beyond it and just before it.
 */
export function clearSpot(L: SiteLayout, fromX: number, dir: number, slack = 0): { x: number; beyond: string; before: string } | null {
  const xs = mainXs(L);
  const min = xs[0]! + FORKLIFT.bodyRear;
  const max = xs[xs.length - 1]! - FORKLIFT.bodyRear;
  for (let o = FORKLIFT.releaseClear; o < 24; o += 0.1) {
    const x = fromX + dir * o;
    if (x < min || x > max) return null;
    if (!clearOfMouths(L, x, dir, slack)) continue;
    const beyond = dir > 0 ? xs.find((v) => v >= x) : [...xs].reverse().find((v) => v <= x);
    const before = dir > 0 ? [...xs].reverse().find((v) => v < x) : xs.find((v) => v > x);
    if (beyond === undefined || before === undefined) return null;
    const id = (v: number) => Object.values(L.nodes).find((n) => n.zone === 'main' && n.x === v)!.id;
    return { x, beyond: id(beyond), before: id(before) };
  }
  return null;
}

/**
 * Where a forklift standing at `x` on the cross aisle, facing `dir`, pulls
 * forward to when it is in someone's way (the next spot clear of the lane
 * mouths ahead, with the margin a held forklift keeps: it may stop a little
 * short), or null at the end of the line.
 */
export function moveOnSpot(L: SiteLayout, x: number, dir: number): { x: number; beyond: string; before: string } | null {
  return clearSpot(L, x + dir * 0.5, dir, HOLD_MARGIN);
}

interface RouteOptions {
  /** The forklift's own position when it is not standing on the start node. */
  startAt?: Vec2;
  /** End on the cross aisle at this x instead of at the last node. */
  endX?: number;
}

/** A point of a route polyline, with the index of the path node it belongs to (-1: the start position). */
interface RoutePoint extends Vec2 {
  n: number;
}

/** A polyline with arc lengths, for cutting a route into drive steps at chosen distances. */
class Route {
  readonly s: number[] = [0];
  constructor(readonly pts: RoutePoint[]) {
    for (let k = 1; k < pts.length; k++) this.s.push(this.s[k - 1]! + Math.hypot(pts[k]!.x - pts[k - 1]!.x, pts[k]!.z - pts[k - 1]!.z));
  }
  get length(): number {
    return this.s[this.s.length - 1]!;
  }
  /** Segment containing arc length `d` (the earlier one at a vertex). */
  seg(d: number): number {
    for (let k = 1; k < this.s.length; k++) if (d <= this.s[k]! + 1e-9) return k - 1;
    return Math.max(0, this.s.length - 2);
  }
  at(d: number): Vec2 {
    if (this.pts.length < 2) return { x: this.pts[0]!.x, z: this.pts[0]!.z };
    const k = this.seg(d);
    const a = this.pts[k]!;
    const b = this.pts[k + 1]!;
    const len = this.s[k + 1]! - this.s[k]!;
    const t = len > 1e-9 ? Math.min(1, Math.max(0, (d - this.s[k]!) / len)) : 0;
    return { x: a.x + (b.x - a.x) * t, z: a.z + (b.z - a.z) * t };
  }
  slice(d0: number, d1: number): Vec2[] {
    const out: Vec2[] = [this.at(d0)];
    for (let k = 0; k < this.pts.length; k++) if (this.s[k]! > d0 + 1e-6 && this.s[k]! < d1 - 1e-6) out.push({ x: this.pts[k]!.x, z: this.pts[k]!.z });
    out.push(this.at(d1));
    return out.filter((p, i) => i === 0 || Math.hypot(p.x - out[i - 1]!.x, p.z - out[i - 1]!.z) > 0.01);
  }
}

/**
 * Drive steps between two graph nodes, with zone lock acquire/release steps.
 *
 * Only one forklift at a time may be inside a dock lane, rack aisle, cold
 * room or hazard cage, so a forklift heading into one queues for it first.
 * Where it queues decides whether traffic flows:
 * - On the cross aisle, it stops at the nearest point of its approach lane
 *   where its whole body is clear of every lane mouth. Waiting in a mouth
 *   (the old spot, right at the junction) shut in the very forklift it was
 *   waiting for, and the two stood nose to nose until one drove through the other.
 * - Crossing straight from one lane into the one opposite (an aisle and the
 *   dock in front of it), there is no such room between them, so it waits
 *   inside the lane it is leaving and keeps that lane's lock meanwhile. Two
 *   forklifts each waiting for the other's lane are sorted out by the
 *   forklift system (one backs out to the cross aisle, see giveWay).
 * - With no room at all (it starts right by the junction), it waits where it is.
 * A lane it leaves is handed on once it is `releaseClear` from the junction,
 * not the moment it reaches the cross aisle, so the next forklift does not
 * turn in on top of it.
 */
export function routeSteps(ctx: SimContext, _f: Forklift, fromNode: string, toNode: string, held: Set<string>, opts: RouteOptions = {}): ForkliftStep[] {
  const { L } = ctx;
  const ids = findPath(L, fromNode, toNode);
  if (!ids) return [];
  const zoneOf = (n: number) => L.nodes[ids[Math.max(0, n)]!]!.zone;
  let pts: RoutePoint[] = lanePoints(L, ids, FORKLIFT.laneOffset).map((p, n) => ({ ...p, n }));
  if (opts.startAt && Math.hypot(opts.startAt.x - pts[0]!.x, opts.startAt.z - pts[0]!.z) > 0.3) pts.unshift({ x: opts.startAt.x, z: opts.startAt.z, n: -1 });
  if (opts.endX !== undefined) pts = cutAt(pts, zoneOf, opts.endX);
  pts = changeLaneAtStart(pts, zoneOf);
  const route = new Route(pts);
  const where = (n: number) => pts.findIndex((p) => p.n === n);
  const onMain = (k: number) => zoneOf(pts[k]!.n) === 'main' && zoneOf(pts[k + 1]!.n) === 'main';

  const events: { d: number; order: number; step: ForkliftStep }[] = [];
  const holding = new Set(held);
  // stopped inside a lane it does not hold (a player's order cut a job short): claim it before moving
  const z0 = zoneOf(0);
  if (isLockedZone(z0) && !holding.has(z0)) {
    events.push({ d: 0, order: 1, step: { op: 'acquire', zone: z0, wait: { x: pts[0]!.x, z: pts[0]!.z }, start: true } });
    holding.add(z0);
  }
  /** Arc length where the open floor of the current stretch begins. */
  let openFrom = 0;
  /** The held lane this route most recently left, and the point inside it where it could wait. */
  let left: { zone: string; inside: number } | null = null;
  for (let i = 1; i < ids.length; i++) {
    const za = zoneOf(i - 1);
    const zb = zoneOf(i);
    if (za === zb) continue;
    const ka = where(i - 1);
    const kb = where(i);
    if (ka < 0 || kb < 0) break; // cut off by endX
    if (isLockedZone(za) && holding.has(za)) {
      const j = L.nodes[ids[i]!]!;
      let d = route.s[kb]!;
      while (d < route.length && Math.hypot(route.at(d).x - j.x, route.at(d).z - j.z) < FORKLIFT.releaseClear) d = Math.min(route.length, d + 0.1);
      events.push({ d, order: 0, step: { op: 'release', zone: za } });
      holding.delete(za);
      left = { zone: za, inside: route.s[ka]! };
      openFrom = d;
    }
    if (isLockedZone(zb) && !holding.has(zb)) {
      let wait: { d: number; hold?: boolean; start?: boolean } | null = null;
      for (let d = route.s[ka]!; d >= openFrom - 1e-6; d -= 0.1) {
        const k = route.seg(d);
        if (!onMain(k)) continue;
        const a = pts[k]!;
        const b = pts[k + 1]!;
        if (Math.abs(b.z - a.z) > 0.3 || Math.abs(b.x - a.x) < 0.2) continue;
        if (!clearOfMouths(L, route.at(d).x, Math.sign(b.x - a.x))) continue;
        wait = { d };
        break;
      }
      if (!wait && left) wait = { d: left.inside, hold: true };
      if (!wait) wait = { d: 0, start: true };
      const p = route.at(wait.d);
      const step: ForkliftStep = { op: 'acquire', zone: zb, wait: { x: p.x, z: p.z } };
      if (wait.hold) step.hold = true;
      if (wait.start) step.start = true;
      events.push({ d: wait.d, order: 1, step });
      holding.add(zb);
    }
  }
  events.sort((a, b) => a.d - b.d || a.order - b.order);

  const steps: ForkliftStep[] = [];
  let cur = 0;
  const drive = (to: number) => {
    if (to <= cur + 1e-3) return;
    const path = route.slice(cur, to);
    if (path.length >= 2) steps.push({ op: 'drive', path });
    cur = to;
  };
  for (const ev of events) {
    drive(ev.d);
    steps.push(ev.step);
  }
  drive(route.length);
  steps.forEach((st, i) => {
    if (st.op !== 'acquire') return;
    st.to = toNode;
    st.rest = steps.length - 1 - i;
  });
  held.clear();
  for (const z of holding) held.add(z);
  return steps;
}

/**
 * Setting off along the cross aisle from the wrong lane (it stopped facing
 * the other way): cross over to the right lane where it stands rather than
 * cutting across further on, perhaps right in a lane mouth.
 */
function changeLaneAtStart(pts: RoutePoint[], zoneOf: (n: number) => string): RoutePoint[] {
  const start = pts[0]!;
  const first = pts[1];
  if (start.n !== -1 || !first || zoneOf(0) !== 'main' || Math.abs(start.z - INTERIOR.crossZ) > 1.3) return pts;
  if (Math.abs(first.z - start.z) < 0.3 || Math.abs(first.z - INTERIOR.crossZ) < 0.3) return pts;
  // the lane `first` is on runs in this direction
  const dir = Math.sign(first.z - INTERIOR.crossZ);
  const x = start.x + dir * 1.0;
  if ((first.x - x) * dir < 0.3) return pts;
  return [start, { x, z: first.z, n: -1 }, ...pts.slice(1)];
}

/** Shorten (or lengthen) a route so it ends on the cross aisle at `x`. */
function cutAt(pts: RoutePoint[], zoneOf: (n: number) => string, x: number): RoutePoint[] {
  for (let k = pts.length - 2; k >= 0; k--) {
    const a = pts[k]!;
    const b = pts[k + 1]!;
    if (zoneOf(a.n) !== 'main' || zoneOf(b.n) !== 'main') continue;
    if ((x - a.x) * (x - b.x) > 1e-9 || Math.abs(b.x - a.x) < 1e-6) continue;
    const t = (x - a.x) / (b.x - a.x);
    return [...pts.slice(0, k + 1), { x, z: a.z + (b.z - a.z) * t, n: a.n }];
  }
  const last = pts[pts.length - 1]!;
  return [...pts, { x, z: last.z, n: last.n }];
}

/**
 * Steps that leave the locked zone the forklift is standing in and pull up
 * on the cross aisle clear of every lane mouth, so it never idles where it
 * blocks a lane.
 */
function exitZoneSteps(ctx: SimContext, f: Forklift, node: string, held: Set<string>): ForkliftStep[] {
  const { L } = ctx;
  const n = L.nodes[node];
  if (!n || !isLockedZone(n.zone)) return [];
  const entry = mainEntry(L, node);
  if (!entry) return [];
  const ex = L.nodes[entry]!.x;
  const spots = [clearSpot(L, ex, 1), clearSpot(L, ex, -1)].filter((p) => !!p);
  spots.sort((a, b) => Math.abs(a.x - ex) - Math.abs(b.x - ex));
  const spot = spots[0];
  if (!spot) return routeSteps(ctx, f, node, entry, held);
  return routeSteps(ctx, f, node, spot.beyond, held, { endX: spot.x });
}

/** The job is done once the forklift is out of the lane: the drive to a clear spot can be cut short by the next job. */
function finishOnceClear(steps: ForkliftStep[]): ForkliftStep[] {
  const last = steps.length - 1;
  if (steps[last]?.op !== 'finish') return steps;
  let k = last - 1;
  while (k >= 0 && steps[k]!.op === 'drive') k--;
  if (k < 0 || k === last - 1 || steps[k]!.op !== 'release') return steps;
  return [...steps.slice(0, k + 1), { op: 'finish' }, ...steps.slice(k + 1, last)];
}

/**
 * Back out of a parking or charging spot, then route. Out of a charging bay, a forklift that must
 * first wait for a lane waits in the bay. Out of a parking bay it backs out first and queues on the
 * cross aisle like everyone else: waiting in the bay with the lane taken, it could be shut in by
 * the forklift queueing for that very lane in front of it.
 */
function setOff(ctx: SimContext, f: Forklift, toNode: string, held: Set<string>, opts: RouteOptions = {}): ForkliftStep[] {
  const dep = departure(ctx, f, toNode);
  const route = routeSteps(ctx, f, dep.node, toNode, held, dep.startAt ? { ...opts, startAt: dep.startAt } : opts);
  if (f.parked <= 0.01) return route;
  const first = route[0];
  const out: ForkliftStep = { op: 'advance', dist: -f.parked };
  const chargingBay = ctx.L.nodes[dep.node]?.zone !== 'main';
  return chargingBay && first?.op === 'acquire' && first.start ? [first, out, ...route.slice(1)] : [out, ...route];
}

function workSteps(wp: WorkPoint, action: 'pick' | 'drop' | 'scan'): ForkliftStep[] {
  const out: ForkliftStep[] = [{ op: 'turn', heading: wp.heading }, { op: 'fork', height: wp.fork }];
  if (Math.abs(wp.advance) > 0.02) out.push({ op: 'advance', dist: wp.advance });
  if (action === 'scan') out.push({ op: 'scan', seconds: 2.5 });
  else out.push({ op: action });
  if (action === 'pick') out.push({ op: 'fork', height: wp.fork + 0.12 });
  if (Math.abs(wp.advance) > 0.02) out.push({ op: 'advance', dist: -wp.advance });
  // at a truck door the pallet is signed for (quick with a dock checker there)
  if (wp.dockId && action !== 'scan') out.push({ op: 'paperwork', dockId: wp.dockId });
  out.push({ op: 'fork', height: FORKLIFT.travelForkHeight });
  return out;
}

export function compileTaskSteps(ctx: SimContext, f: Forklift, task: Task): ForkliftStep[] {
  const steps: ForkliftStep[] = [];
  const held = new Set(f.locks);
  const from = workPointFrom(ctx, task);
  if (!from) return [{ op: 'finish' }];
  steps.push(...setOff(ctx, f, from.node, held));
  if (task.type === 'recount') {
    steps.push(...workSteps(from, 'scan'));
    steps.push(...exitZoneSteps(ctx, f, from.node, held));
    steps.push({ op: 'finish' });
    return finishOnceClear(steps);
  }
  steps.push(...workSteps(from, 'pick'));
  const to = workPointTo(ctx, task);
  if (!to) {
    steps.push({ op: 'finish' });
    return steps;
  }
  steps.push(...routeSteps(ctx, f, from.node, to.node, held));
  steps.push(...workSteps(to, 'drop'));
  steps.push(...exitZoneSteps(ctx, f, to.node, held));
  steps.push({ op: 'finish' });
  return finishOnceClear(steps);
}

/** Steps from wherever the forklift is (carrying a pallet) to the task's destination. */
export function compileDropSteps(ctx: SimContext, f: Forklift, task: Task): ForkliftStep[] {
  const held = new Set(f.locks);
  const to = workPointTo(ctx, task);
  if (!to) return [{ op: 'finish' }];
  const steps = setOff(ctx, f, to.node, held);
  // a pallet still up at beam height (re-planned mid-pick) comes down to travel height before the first drive
  if (f.fork > FORKLIFT.travelForkHeight + 0.05) {
    const k = steps.findIndex((x) => x.op === 'drive');
    steps.splice(k < 0 ? steps.length : k, 0, { op: 'fork', height: FORKLIFT.travelForkHeight });
  }
  steps.push(...workSteps(to, 'drop'));
  steps.push(...exitZoneSteps(ctx, f, to.node, held));
  steps.push({ op: 'finish' });
  return finishOnceClear(steps);
}

/** Pick-up-and-hold steps for a manual "Pick up" order. */
export function compileHoldSteps(ctx: SimContext, f: Forklift, task: Task, holdUntil: number): ForkliftStep[] {
  const held = new Set(f.locks);
  const from = workPointFrom(ctx, task);
  if (!from) return [{ op: 'finish' }];
  const steps = setOff(ctx, f, from.node, held);
  steps.push(...workSteps(from, 'pick'));
  steps.push({ op: 'hold', until: holdUntil });
  return steps;
}

/** Steps to drive to a charger and plug in. */
export function chargeSteps(ctx: SimContext, f: Forklift, chargerId: string): ForkliftStep[] {
  const c = ctx.L.chargers.find((x) => x.id === chargerId);
  if (!c) return [];
  const held = new Set(f.locks);
  const steps = setOff(ctx, f, c.node, held);
  steps.push({ op: 'turn', heading: c.heading }, { op: 'fork', height: 0.05 }, { op: 'advance', dist: c.advance }, { op: 'charge', chargerId });
  return steps;
}

/**
 * Steps to park in an idle spot facing the racks. It pulls in from wherever its route leaves it on
 * the cross aisle (one lane or the other), all the way into the bay: measuring from the aisle's
 * centre line left forklifts that came along the dock-side lane with their tails in the other lane.
 */
export function parkSteps(ctx: SimContext, f: Forklift, spot: { x: number; z: number; node: string }): ForkliftStep[] {
  const held = new Set(f.locks);
  const steps = setOff(ctx, f, spot.node, held);
  let endZ = f.z;
  for (const st of steps) {
    if (st.op === 'drive') endZ = st.path[st.path.length - 1]!.z;
    else if (st.op === 'advance') endZ += Math.sin(f.heading) * st.dist;
  }
  steps.push({ op: 'turn', heading: HEADINGS.north }, { op: 'fork', height: 0.05 }, { op: 'advance', dist: Math.abs(endZ - spot.z) }, { op: 'finish' });
  return steps;
}

/** Room a forklift sent to wait on the cross aisle keeps from every lane mouth, beyond its body (it stops up to 4 cm short). */
const HOLD_MARGIN = 0.05;
/** Shortest run along the cross aisle for a forklift that has to turn onto it (out of a bay or a lane, or turning round), so it ends up square to the aisle. */
const HOLD_RUN = 2;
/** How far (m) from where the player sent it a forklift holding position still counts as there: about a lane's width. */
export const HOLD_NEAR = 6;

/** The way the forklift faces along the cross aisle (+1 east, -1 west) when it stands square in it, else 0. */
function aisleFacing(f: Forklift): number {
  const c = Math.cos(f.heading);
  if (f.parked > 0.01 || Math.abs(f.z - INTERIOR.crossZ) > 1.3 || Math.abs(c) < 0.7) return 0;
  return Math.sign(c);
}

/**
 * Where a player's "drive here" order takes the forklift: the point on the
 * cross aisle nearest `x` where it can wait facing the way it arrives (`dir`),
 * its body clear of every lane mouth and with a clear spot ahead to pull
 * forward to when it is in someone's way. A forklift may not wait inside a
 * lane (one at a time goes in) or in a junction, so beside a dock lane, rack
 * aisle or the cold room is as close as it gets, and towards either end of
 * the aisle it stops short. Nor where another forklift holds or is heading to
 * hold (`taken`, see heldSpots). Null if there is nowhere.
 */
export function holdSpot(L: SiteLayout, f: Forklift, x: number, taken: { x: number; dir: number }[] = []): { x: number; dir: number } | null {
  const xs = mainXs(L);
  const node = L.nodes[currentNode(L, f)]!;
  const facing = aisleFacing(f);
  // where it sets off along the cross aisle: where it stands, or the junction of the lane or bay it comes out of
  const from = facing ? f.x : L.nodes[mainEntry(L, node.id) ?? node.id]!.x;
  const lo = xs[0]! + FORKLIFT.bodyRear;
  const hi = xs[xs.length - 1]! - FORKLIFT.bodyRear;
  const tx = Math.min(hi, Math.max(lo, x));
  // outwards from the point asked for; of two as near, the one it reaches sooner
  for (let k = 0; k * 0.1 <= hi - lo; k++) {
    let best: { x: number; dir: number; run: number } | null = null;
    for (const c of k ? [tx - k * 0.1, tx + k * 0.1] : [tx]) {
      if (c < lo || c > hi) continue;
      const d = c - from;
      // straight on the way it faces (or staying put), else turning onto the aisle with room to straighten up
      const straightOn = facing !== 0 && (Math.abs(d) < 0.3 || Math.sign(d) === facing);
      if (!straightOn && Math.abs(d) < HOLD_RUN) continue;
      const dir = straightOn ? facing : Math.sign(d);
      // clear of the lane mouths, and with room ahead to pull forward when it is in someone's way
      if (!clearOfMouths(L, c, dir, HOLD_MARGIN) || !moveOnSpot(L, c, dir)) continue;
      // not where another forklift holds (or is heading to hold) in the same lane
      if (taken.some((t) => t.dir === dir && Math.abs(t.x - c) < FORKLIFT.bodyFront + FORKLIFT.bodyRear + 0.5)) continue;
      if (!best || Math.abs(d) < best.run) best = { x: c, dir, run: Math.abs(d) };
    }
    if (best) return { x: best.x, dir: best.dir };
  }
  return null;
}

/**
 * Can a forklift wait where it stands for the player: on the cross aisle,
 * square to it and clear of every lane mouth (give or take where it stopped)?
 */
export function canHoldHere(L: SiteLayout, f: Forklift): boolean {
  const dir = aisleFacing(f);
  return dir !== 0 && clearOfMouths(L, f.x, dir, -0.2);
}

/**
 * Sent somewhere by a player's "drive here" order: holding position there (or
 * on its way) until resumed. A manual job is not this: its forklift parks when
 * it has nothing to do, as before.
 */
export function holdingPosition(f: Forklift): boolean {
  return f.manual && typeof f.holdX === 'number';
}

/** Where the other forklifts holding position for the player stand, or are heading to (and the lane: +1 east, -1 west). */
export function heldSpots(s: GameState, f: Forklift): { x: number; dir: number }[] {
  const out: { x: number; dir: number }[] = [];
  for (const o of Object.values(s.forklifts)) {
    if (o === f || !holdingPosition(o)) continue;
    const last = [...o.steps].reverse().find((st) => st.op === 'drive');
    const p = last?.op === 'drive' ? last.path[last.path.length - 1]! : { x: o.x, z: o.z };
    out.push({ x: p.x, dir: Math.sign(p.z - INTERIOR.crossZ) || 1 });
  }
  return out;
}

/**
 * Steps for a player's "drive here" order: to the spot on the cross aisle
 * that `holdSpot` chose, pulling up in the lane for the way it arrives. It
 * has no finish step: the forklift stays under the player's orders, holding
 * position, until it is told to resume automatic work.
 */
export function moveSteps(ctx: SimContext, f: Forklift, spot: { x: number; dir: number }): ForkliftStep[] {
  const { L } = ctx;
  if (aisleFacing(f) === spot.dir && Math.abs(f.x - spot.x) < 0.3) return []; // already there
  const xs = mainXs(L);
  const beyond = spot.dir > 0 ? xs.find((v) => v >= spot.x) : [...xs].reverse().find((v) => v <= spot.x);
  const node = Object.values(L.nodes).find((n) => n.zone === 'main' && n.x === beyond);
  if (!node) return [];
  const held = new Set(f.locks);
  const steps = setOff(ctx, f, node.id, held, { endX: spot.x });
  // square in its lane at the end (not part way across, when it set off from the other lane)
  for (let k = steps.length - 1; k >= 0; k--) {
    const st = steps[k]!;
    if (st.op !== 'drive') continue;
    st.path[st.path.length - 1] = { x: spot.x, z: INTERIOR.crossZ + spot.dir * FORKLIFT.laneOffset };
    break;
  }
  return steps;
}

/** How far ahead along its route a forklift looks for traffic (see forkliftSystem). */
export const LOOK_AHEAD = FORKLIFT.followGap + 1.2;

/**
 * Could a forklift standing at `x` on the cross aisle, facing `dir`, wait
 * there for the lane entered at `jx`? Its body must be clear of every lane
 * mouth, and facing away from the lane it must stand beyond where the lane's
 * last user hands it on and looks ahead, or that forklift could never get by
 * to hand it on.
 */
function queueSpotOk(L: SiteLayout, x: number, dir: number, jx: number): boolean {
  if (!clearOfMouths(L, x, dir)) return false;
  const away = dir * (x - jx) > 0;
  return !away || Math.abs(x - jx) >= FORKLIFT.releaseClear + LOOK_AHEAD + 0.3;
}

/** The cross-aisle junction of the lane a route ends in. */
function junctionX(L: SiteLayout, node: string): number | null {
  const e = mainEntry(L, node);
  return e ? L.nodes[e]!.x : null;
}

/** May the forklift wait where it stands for the lane its acquire step at `at` asks for? */
export function canWaitHere(ctx: SimContext, f: Forklift, at: number): boolean {
  const { L } = ctx;
  const step = f.steps[at];
  if (step?.op !== 'acquire' || !step.start || step.settled || step.to === undefined) return true;
  // tucked into a parking or charging bay, or not on the cross aisle at all
  if (f.parked > 0.01 || Math.abs(f.z - INTERIOR.crossZ) > 1.3) return true;
  const jx = junctionX(L, step.to);
  if (jx === null) return true;
  const c = Math.cos(f.heading);
  return Math.abs(c) >= 0.7 && queueSpotOk(L, f.x, Math.sign(c), jx);
}

/**
 * The forklift has to wait for a lane but stands where it would be in the
 * way: it pulls up at the nearest good spot on the cross aisle (turning round
 * to face the lane when that is closer), queues there, then carries on with
 * the rest of its job.
 */
export function queueSpotSteps(ctx: SimContext, f: Forklift, at: number, avoid?: { x0: number; x1: number }): ForkliftStep[] | null {
  const { L } = ctx;
  const step = f.steps[at];
  if (step?.op !== 'acquire' || step.to === undefined || step.rest === undefined) return null;
  const jx = junctionX(L, step.to);
  if (jx === null) return null;
  const xs = mainXs(L);
  const facing = Math.sign(Math.cos(f.heading)) || 1;
  // spots other forklifts already stand on (in that lane) are taken
  const others = Object.values(ctx.s.forklifts).filter((o) => o !== f && Math.abs(o.z - INTERIOR.crossZ) < 1.4);
  const taken = (x: number, dir: number) =>
    others.some((o) => Math.sign(o.z - INTERIOR.crossZ) === dir && Math.abs(o.x - x) < FORKLIFT.bodyFront + FORKLIFT.bodyRear + 0.4);
  let best: { x: number; dir: number; cost: number } | null = null;
  for (const dir of [1, -1]) {
    for (let x = xs[0]! + FORKLIFT.bodyRear; x <= xs[xs.length - 1]! - FORKLIFT.bodyRear; x += 0.1) {
      if (!queueSpotOk(L, x, dir, jx) || taken(x, dir) || (avoid && x > avoid.x0 && x < avoid.x1)) continue;
      // reached facing `dir`: from behind it, or by turning round in front of it
      const behind = dir * (x - f.x) >= 0;
      const cost = Math.abs(x - f.x) + Math.abs(x - jx) + (dir === facing && behind ? 0 : 4);
      if (!best || cost < best.cost) best = { x, dir, cost };
    }
  }
  if (!best) return null;
  const z = INTERIOR.crossZ + best.dir * FORKLIFT.laneOffset;
  const spot = { x: best.x, z };
  // arrive along the lane, so it stands square to it
  const lead = { x: best.x - best.dir * 1.2, z };
  const path: Vec2[] = [{ x: f.x, z: f.z }];
  if (Math.hypot(lead.x - f.x, lead.z - f.z) > 0.3 && (best.dir * (best.x - f.x) < 1.2 || Math.abs(f.z - z) > 0.3)) path.push(lead);
  path.push(spot);
  const toward = Math.sign(jx - best.x) || best.dir;
  const startNode = Object.values(L.nodes)
    .filter((n) => n.zone === 'main' && toward * (n.x - best.x) >= 0)
    .sort((a, b) => Math.abs(a.x - best.x) - Math.abs(b.x - best.x))[0];
  if (!startNode) return null;
  const held = new Set(f.locks);
  const route = routeSteps(ctx, f, startNode.id, step.to, held, { startAt: spot });
  const first = route[0];
  if (first?.op === 'acquire' && first.start) first.settled = true;
  return [{ op: 'drive', path }, ...route, ...f.steps.slice(at + step.rest + 1)];
}

/**
 * A forklift waiting inside one lane for another gives way: it drives out to
 * the cross aisle, clear of both lanes' mouths, hands its lane on and queues
 * there instead, then carries on with the rest of its job. Returns false when
 * there is nowhere to go.
 */
export function giveWaySteps(ctx: SimContext, f: Forklift, at: number): ForkliftStep[] | null {
  const { L } = ctx;
  const step = f.steps[at];
  if (step?.op !== 'acquire' || step.to === undefined || step.rest === undefined) return null;
  const here = currentNode(L, f);
  const j1 = mainEntry(L, here);
  const j2 = mainEntry(L, step.to);
  if (!j1 || !j2) return null;
  const x1 = L.nodes[j1]!.x;
  const x2 = L.nodes[j2]!.x;
  const away = x1 === x2 ? (x1 < -20 ? 1 : -1) : Math.sign(x1 - x2);
  const spot = clearSpot(L, x1, away) ?? clearSpot(L, x1, -away);
  if (!spot) return null;
  const held = new Set(f.locks);
  const out = routeSteps(ctx, f, here, spot.beyond, held, { endX: spot.x });
  let end: Vec2 | undefined;
  for (const x of out) if (x.op === 'drive') end = x.path[x.path.length - 1];
  if (!end) return null;
  const back = routeSteps(ctx, f, spot.before, step.to, held, { startAt: end });
  return [...out, ...back, ...f.steps.slice(at + step.rest + 1)];
}

export function cancelTask(s: GameState, task: Task): void {
  if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
  const p = task.palletId ? s.pallets[task.palletId] : undefined;
  if (p && p.taskId === task.id) p.taskId = null;
  delete s.tasks[task.id];
}

export { slotFree };
