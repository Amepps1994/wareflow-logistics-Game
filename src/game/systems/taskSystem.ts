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
import type { Forklift, ForkliftStep, GameState, Shipment, Task, TaskType, Truck, Vec2 } from '../../types/game';
import { FORKLIFT } from '../config/balance';
import { FLOOR_Y, HEADINGS, INTERIOR, dockX, type SiteLayout } from '../layout/siteLayout';
import { findPath, isLockedZone, nearestNode, nodesToPolyline } from '../pathfinding/navGraph';
import type { SimContext } from '../simulation/context';
import { findStageSlot, isDockedStatus, slotFree } from '../simulation/helpers';
import { chooseStorageSlot, noteTripStart } from './slottingSystem';
import { canWork } from './staffSystem';
import { gameMinutes, isSet } from '../../utils/format';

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
  return p;
}

// ---------------------------------------------------------------------------
// Dispatch
// ---------------------------------------------------------------------------

/**
 * Priority used for dispatch: the stored priority plus live urgency. Picks for
 * a truck that is already on a dock jump ahead (it is burning dock time);
 * operations software also weighs how close the deadline is.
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
  if (ctx.mods.smart && sh) {
    const left = sh.deadline - s.time;
    p += Math.max(0, Math.min(25, (600 - left) / 24));
  }
  return p;
}

/** Priority a docked truck's jobs gain per game minute at the door, up to a cap. */
export const DOCKED_AGING = { perMinute: 0.5, max: 20 };

export function forkliftAvailable(s: GameState, f: Forklift): boolean {
  if (f.brokenUntil > s.time || f.taskId || f.manual) return false;
  // nobody aboard (or the driver's shift is over): it takes no new work
  if (!canWork(s, f)) return false;
  if (f.battery <= FORKLIFT.criticalBattery) return false;
  // charging forklifts stay put unless nearly full
  if (f.chargerId && f.battery < Math.min(f.chargeTarget || FORKLIFT.chargeTarget, 90)) return false;
  // below the charge threshold it goes to charge rather than start another job, if a charger is free
  if (!f.chargerId && f.battery < s.settings.chargeThreshold && Object.values(s.chargers).some((c) => !c.forkliftId)) return false;
  // parking manoeuvres can be interrupted only on the open floor
  if (f.steps.length && (f.locks.length || f.waitingFor)) return false;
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
      const slot = chooseStorageSlot(ctx, pallet.sku, dx, INTERIOR.crossZ);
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
      const slot = chooseStorageSlot(ctx, pallet.sku, def?.x ?? 0, INTERIOR.crossZ);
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
      const stage = findStageSlot(ctx, dock);
      if (!stage) {
        task.blockedReason = 'Staging lanes are full';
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
  // drop stale tasks whose pallet vanished (truck left etc.)
  for (const task of Object.values(s.tasks)) {
    if (task.status === 'pending' && task.palletId && !s.pallets[task.palletId]) {
      if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
      delete s.tasks[task.id];
    }
  }
  if (s.tick % 6 !== 0) return;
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
    if (!assignable(ctx, task)) continue;
    const pick = pickupPoint(s, ctx.L, task);
    if (!pick) continue;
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
  }
}

/**
 * A dock lane takes one forklift at a time: two working the same door keep it
 * busy (one inside, one on its way), a third would only queue at the junction.
 * So from the second forklift on, further work at that door ranks lower and
 * spare forklifts serve another truck instead.
 */
export const DOCK_LANE = { comfortable: 2, penalty: 14 };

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
  f.taskId = task.id;
  if (f.chargerId) leaveCharger(s, f);
  noteTripStart(s, f, task.id, task.type);
  const steps = compileTaskSteps(ctx, f, task);
  f.steps = steps;
  f.stepIndex = 0;
  f.stepProgress = 0;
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
 * Drive steps between two graph nodes, inserting zone lock acquire/release
 * steps at zone boundaries. Forklifts queue for a locked zone a couple of
 * metres before its junction so they do not block the junction itself.
 */
export function routeSteps(ctx: SimContext, _f: Forklift, fromNode: string, toNode: string, held: Set<string>): ForkliftStep[] {
  const { L } = ctx;
  const ids = findPath(L, fromNode, toNode);
  if (!ids) return [];
  const steps: ForkliftStep[] = [];
  let seg: string[] = [ids[0]!];
  const flush = (endAt?: Vec2) => {
    if (seg.length < 2 && !endAt) {
      seg = seg.slice(-1);
      return;
    }
    const poly = nodesToPolyline(L, seg, FORKLIFT.laneOffset);
    if (endAt) poly.push(endAt);
    if (poly.length >= 2) steps.push({ op: 'drive', path: poly });
    seg = seg.slice(-1);
  };
  for (let i = 1; i < ids.length; i++) {
    const a = L.nodes[ids[i - 1]!]!;
    const b = L.nodes[ids[i]!]!;
    const za = a.zone;
    const zb = b.zone;
    if (zb !== za && isLockedZone(zb) && !held.has(zb)) {
      // entering a locked zone: stop short of the junction and queue
      const prevNode = i >= 2 ? L.nodes[ids[i - 2]!] : undefined;
      let wait: Vec2 = { x: a.x, z: a.z };
      if (prevNode && prevNode.zone === 'main') {
        const dx = a.x - prevNode.x;
        const dz = a.z - prevNode.z;
        const l = Math.hypot(dx, dz);
        if (l > 3.2) {
          const ux = dx / l;
          const uz = dz / l;
          wait = { x: a.x - ux * 2.6 - uz * FORKLIFT.laneOffset, z: a.z - uz * 2.6 + ux * FORKLIFT.laneOffset };
          seg.pop();
          flush(wait);
          seg = [ids[i - 1]!];
          steps.push({ op: 'acquire', zone: zb, wait });
          held.add(zb);
          seg.push(ids[i]!);
          continue;
        }
      }
      flush();
      steps.push({ op: 'acquire', zone: zb, wait });
      held.add(zb);
      seg.push(ids[i]!);
      continue;
    }
    seg.push(ids[i]!);
    if (za !== zb && isLockedZone(za) && held.has(za)) {
      flush();
      steps.push({ op: 'release', zone: za });
      held.delete(za);
    }
  }
  flush();
  return steps;
}

/** Steps that leave any locked zone the forklift is standing in. */
function exitZoneSteps(ctx: SimContext, f: Forklift, node: string, held: Set<string>): ForkliftStep[] {
  const n = ctx.L.nodes[node];
  if (!n || !isLockedZone(n.zone) || !n.entry) return [];
  return routeSteps(ctx, f, node, n.entry, held);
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
  if (f.parked > 0.01) steps.push({ op: 'advance', dist: -f.parked });
  const start = currentNode(ctx.L, f);
  const from = workPointFrom(ctx, task);
  if (!from) return [{ op: 'finish' }];
  steps.push(...routeSteps(ctx, f, start, from.node, held));
  if (task.type === 'recount') {
    steps.push(...workSteps(from, 'scan'));
    steps.push(...exitZoneSteps(ctx, f, from.node, held));
    steps.push({ op: 'finish' });
    return steps;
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
  return steps;
}

/** Steps from wherever the forklift is (carrying a pallet) to the task's destination. */
export function compileDropSteps(ctx: SimContext, f: Forklift, task: Task): ForkliftStep[] {
  const held = new Set(f.locks);
  const steps: ForkliftStep[] = [];
  if (f.parked > 0.01) steps.push({ op: 'advance', dist: -f.parked });
  const to = workPointTo(ctx, task);
  if (!to) return [{ op: 'finish' }];
  steps.push(...routeSteps(ctx, f, currentNode(ctx.L, f), to.node, held));
  steps.push(...workSteps(to, 'drop'));
  steps.push(...exitZoneSteps(ctx, f, to.node, held));
  steps.push({ op: 'finish' });
  return steps;
}

/** Pick-up-and-hold steps for a manual "Pick up" order. */
export function compileHoldSteps(ctx: SimContext, f: Forklift, task: Task, holdUntil: number): ForkliftStep[] {
  const held = new Set(f.locks);
  const steps: ForkliftStep[] = [];
  if (f.parked > 0.01) steps.push({ op: 'advance', dist: -f.parked });
  const from = workPointFrom(ctx, task);
  if (!from) return [{ op: 'finish' }];
  steps.push(...routeSteps(ctx, f, currentNode(ctx.L, f), from.node, held));
  steps.push(...workSteps(from, 'pick'));
  steps.push({ op: 'hold', until: holdUntil });
  return steps;
}

/** Steps to drive to a charger and plug in. */
export function chargeSteps(ctx: SimContext, f: Forklift, chargerId: string): ForkliftStep[] {
  const c = ctx.L.chargers.find((x) => x.id === chargerId);
  if (!c) return [];
  const held = new Set(f.locks);
  const steps: ForkliftStep[] = [];
  if (f.parked > 0.01) steps.push({ op: 'advance', dist: -f.parked });
  steps.push(...routeSteps(ctx, f, currentNode(ctx.L, f), c.node, held));
  steps.push({ op: 'turn', heading: c.heading }, { op: 'fork', height: 0.05 }, { op: 'advance', dist: c.advance }, { op: 'charge', chargerId });
  return steps;
}

/** Steps to park in an idle spot facing the racks. */
export function parkSteps(ctx: SimContext, f: Forklift, spot: { x: number; z: number; node: string }): ForkliftStep[] {
  const held = new Set(f.locks);
  const steps: ForkliftStep[] = [];
  if (f.parked > 0.01) steps.push({ op: 'advance', dist: -f.parked });
  steps.push(...routeSteps(ctx, f, currentNode(ctx.L, f), spot.node, held));
  const node = ctx.L.nodes[spot.node]!;
  steps.push({ op: 'turn', heading: HEADINGS.north }, { op: 'fork', height: 0.05 }, { op: 'advance', dist: Math.abs(node.z - spot.z) }, { op: 'finish' });
  return steps;
}

/** Steps for a player "move here" order on open floor. */
export function moveSteps(ctx: SimContext, f: Forklift, node: string): ForkliftStep[] {
  const held = new Set(f.locks);
  const steps: ForkliftStep[] = [];
  if (f.parked > 0.01) steps.push({ op: 'advance', dist: -f.parked });
  steps.push(...routeSteps(ctx, f, currentNode(ctx.L, f), node, held));
  steps.push(...exitZoneSteps(ctx, f, node, held));
  steps.push({ op: 'finish' });
  return steps;
}

export function cancelTask(s: GameState, task: Task): void {
  if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
  const p = task.palletId ? s.pallets[task.palletId] : undefined;
  if (p && p.taskId === task.id) p.taskId = null;
  delete s.tasks[task.id];
}

export { slotFree };
