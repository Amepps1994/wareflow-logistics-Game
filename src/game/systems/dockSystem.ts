/**
 * DockSystem — runs each dock: creates unload/load work for the docked truck,
 * decides when it is finished, releases the dock to the next queued truck and
 * runs the yard autopilot that assigns waiting trucks to free docks.
 */
import type { DelayCause, Dock, GameState, Task, Truck } from '../../types/game';
import { createTask } from '../entities/factories';
import type { SimContext } from '../simulation/context';
import { adjustReputation, isDockedStatus, leaveBy, notify, record, slotAccepts, slotFree, truckCenter } from '../simulation/helpers';
import { deliverInbound } from './shipmentSystem';
import { northLaneQueue, sendToExit, sendToStall, setTruckStatus, truckAtRest } from './truckSystem';
import { cancelTask, taskPriority } from './taskSystem';
import { clamp } from '../../utils/math';
import { product } from '../../data/products';
import { NOT_SET, isSet, plural } from '../../utils/format';
import { TRUCK } from '../config/balance';
import { TUTORIAL_STEP } from '../config/tutorial';
import { dockName, dockWallZ } from '../layout/siteLayout';

/** One pass over the task list per tick, instead of one per docked truck. */
interface TaskScan {
  /** Trucks a forklift is working on right now. */
  activeTrucks: Set<string>;
  /** Shipments with work not finished yet. */
  liveShipments: Set<string>;
  /** Shipments with pick jobs (queued or under way). */
  pickingShipments: Set<string>;
  /** Queued jobs per truck. */
  pendingByTruck: Map<string, Task[]>;
}

function scanTasks(tasks: Iterable<Task>): TaskScan {
  const scan: TaskScan = { activeTrucks: new Set(), liveShipments: new Set(), pickingShipments: new Set(), pendingByTruck: new Map() };
  for (const k of tasks) noteTask(scan, k);
  return scan;
}

function noteTask(scan: TaskScan, k: Task): void {
  if (k.status === 'active' && k.truckId) scan.activeTrucks.add(k.truckId);
  if (k.shipmentId && k.status !== 'done') scan.liveShipments.add(k.shipmentId);
  if (k.shipmentId && k.type === 'pick') scan.pickingShipments.add(k.shipmentId);
  if (k.status === 'pending' && k.truckId) {
    const list = scan.pendingByTruck.get(k.truckId);
    if (list) list.push(k);
    else scan.pendingByTruck.set(k.truckId, [k]);
  }
}

export function dockSystem(ctx: SimContext): void {
  const { s, dt } = ctx;
  let scan: TaskScan | null = null;
  for (const d of Object.values(s.docks)) {
    if (d.status === 'offline' && d.offlineUntil > 0 && s.time >= d.offlineUntil) {
      d.offlineUntil = 0;
      d.faultEventId = null;
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      d.status = t ? (isDockedStatus(t) ? 'occupied' : 'reserved') : 'available';
      record(ctx, 'success', `${dockName(d)} back online`, 'The door fault has been repaired.', { kind: 'dock', id: d.id });
    }
    const t = d.truckId ? s.trucks[d.truckId] : undefined;
    if (d.truckId && !t) {
      d.truckId = null;
      if (d.status !== 'offline') d.status = 'available';
    }
    const docked = !!t && isDockedStatus(t) && t.assignedDock === d.id;
    const target = docked ? 1 : 0;
    const was = d.door;
    d.door = clamp(d.door + (target > d.door ? dt * 0.9 : -dt * 0.9), 0, 1);
    // the roll-up door is heard as it starts to open for a docked truck and as it starts to close after one
    if ((was <= 0 && d.door > 0) || (was >= 1 && d.door < 1)) {
      const at = ctx.L.docks.find((k) => k.id === d.id);
      if (at) ctx.fx.push({ type: 'sound', id: 'dockDoor', x: at.x, z: dockWallZ(d.id) });
    }
    if (t) t.doors = clamp(t.doors + (docked ? dt * 1.2 : -dt * 1.2), 0, 1);
    if (docked && t) {
      d.busyTime += dt;
      scan ??= scanTasks(Object.values(s.tasks));
      serviceDockedTruck(ctx, d, t, scan);
    }
    if (!d.truckId && d.status !== 'offline') {
      while (d.queue.length) {
        const q = s.trucks[d.queue[0]!];
        d.queue.shift();
        if (q && q.assignedDock === d.id && truckAtRest(q) !== 'dock' && q.status !== 'leaving') {
          d.truckId = q.id;
          d.status = 'reserved';
          break;
        }
      }
    }
  }
  if (s.tick % 15 === 0) yardAutopilot(ctx);
}

function serviceDockedTruck(ctx: SimContext, d: Dock, t: Truck, scan: TaskScan): void {
  const { s } = ctx;
  const sh = s.shipments[t.shipmentId];
  if (!sh) return;
  const offline = d.status === 'offline';
  // at a conveyor dock the dock crew unloads onto the conveyor (conveyorSystem): no forklift work at its door
  const belt = d.conveyor === 'fitted';
  if (t.direction === 'inbound') {
    if (!offline && !belt) {
      for (const pid of t.cargo) {
        const p = s.pallets[pid];
        if (p && !p.taskId) {
          const k = createTask(s, 'unload', { kind: 'truck', truckId: t.id }, { kind: 'storage' }, {
            palletId: pid,
            truckId: t.id,
            shipmentId: sh.id,
            dockId: d.id,
            priority: taskPriority(s, 'unload', t, sh),
          });
          noteTask(scan, k);
        }
      }
    }
    if (t.cargo.length === 0) {
      deliverInbound(ctx, sh, t);
      finishAtDock(ctx, t);
      return;
    }
  } else {
    if (!offline) {
      for (const pid of sh.palletIds) {
        const p = s.pallets[pid];
        if (!p || p.taskId || p.loc.kind !== 'slot') continue;
        const def = ctx.L.slots[p.loc.slotId];
        if (def?.kind !== 'stage' && def?.kind !== 'hold') continue;
        const k = createTask(s, 'load', { kind: 'slot', slotId: p.loc.slotId }, { kind: 'truck', truckId: t.id }, {
          palletId: pid,
          truckId: t.id,
          shipmentId: sh.id,
          dockId: d.id,
          priority: taskPriority(s, 'load', t, sh),
        });
        noteTask(scan, k);
      }
    }
    if (sh.loaded >= sh.totalPallets) {
      sh.status = 'loaded';
      if (sh.steps.loaded === null) sh.steps.loaded = s.time;
      if (sh.steps.picked === null) sh.steps.picked = s.time;
      finishAtDock(ctx, t);
      return;
    }
    if (sh.loaded > 0 && sh.status !== 'loading') sh.status = 'loading';
    // Autopilot gives up on stock-outs in the tick the order's leave-by time passes (so it is never shown late
    // before it goes), and what it sends still reaches the customer by the deadline. A truck under the
    // player's orders is theirs to dispatch, so they are told once that it is waiting.
    const inFlight = scan.liveShipments.has(sh.id);
    if (sh.short > 0 && !inFlight && s.time + ctx.dt > leaveBy(sh)) {
      if (s.settings.autopilot && !t.manual) {
        notify(ctx, 'warning', `${t.id} left part-loaded`, `${plural(sh.short, 'pallet')} short for ${sh.id}. Autopilot dispatched what was ready.`, { kind: 'truck', id: t.id });
        finishAtDock(ctx, t);
        return;
      }
      if (!t.missedDepartureNoticed) {
        t.missedDepartureNoticed = true;
        notify(
          ctx,
          'warning',
          `${t.id} has missed its departure`,
          `${plural(sh.short, 'pallet')} short for ${sh.id}, and the autopilot won't dispatch a truck you are handling. Dispatch it part-loaded or wait for stock.`,
          { kind: 'truck', id: t.id },
        );
      }
    }
  }
  // Waiting vs working status and the reason shown to the player.
  // (at a conveyor door each cage or pallet lifted onto the boom is progress: conveyorSystem)
  const working = scan.activeTrucks.has(t.id);
  if (working) t.lastProgressAt = Math.max(t.lastProgressAt, s.time - 1);
  const stalled = s.time - t.lastProgressAt > 18 && !working;
  if (offline) {
    setTruckStatus(t, 'waiting', s.time);
    t.note = `${dockName(d)} is offline`;
    t.waitCause = 'fault';
  } else if (stalled) {
    setTruckStatus(t, 'waiting', s.time);
    const why = waitReason(ctx, t, scan);
    t.note = why.note;
    t.waitCause = why.cause;
  } else {
    setTruckStatus(t, t.direction === 'inbound' ? 'unloading' : 'loading', s.time);
    t.note = t.direction === 'inbound' ? 'Unloading' : 'Loading';
    t.waitCause = null;
  }
}

/** What a blocked job's reason says about the cause. */
function causeOfBlock(reason: string): DelayCause {
  if (/offline/i.test(reason)) return 'fault';
  if (/storage/i.test(reason)) return 'storage';
  if (/staging/i.test(reason)) return 'picking';
  return 'forklift';
}

/** Why a docked truck is not being worked, for the player and the delay breakdown. */
function waitReason(ctx: SimContext, t: Truck, scan: TaskScan): { note: string; cause: DelayCause } {
  const { s } = ctx;
  const sh = s.shipments[t.shipmentId];
  // a conveyor door stops unloading only when the line has backed up to it: every sort lane is full
  if (t.direction === 'inbound' && t.assignedDock && s.docks[t.assignedDock]?.conveyor === 'fitted') {
    return { note: 'The conveyor has backed up to the door: every sort lane is full', cause: 'sorting' };
  }
  const tasks = scan.pendingByTruck.get(t.id) ?? [];
  const blocked = tasks.find((k) => k.blockedReason);
  if (blocked) return { note: blocked.blockedReason, cause: blocked.heldBy ? 'lanes' : causeOfBlock(blocked.blockedReason) };
  if (t.direction === 'outbound' && sh) {
    if (sh.short > 0) return { note: `Waiting for stock: ${plural(sh.short, 'pallet')} short`, cause: 'stock' };
    if (scan.pickingShipments.has(sh.id)) return { note: 'Waiting for picks', cause: 'picking' };
  }
  if (tasks.length) return { note: 'Waiting for a free forklift', cause: 'forklift' };
  return { note: 'Waiting', cause: t.direction === 'outbound' ? 'picking' : 'forklift' };
}

/** Truck is done at the dock: pull away and free the door. */
export function finishAtDock(ctx: SimContext, t: Truck): void {
  const { s } = ctx;
  const d = t.assignedDock ? s.docks[t.assignedDock] : undefined;
  // cancel any work still referencing this truck (e.g. partial departures)
  for (const k of Object.values(s.tasks)) {
    if (k.truckId === t.id && k.status === 'pending') {
      if (k.destSlot && s.slots[k.destSlot]?.reservedBy === k.id) s.slots[k.destSlot]!.reservedBy = null;
      const p = k.palletId ? s.pallets[k.palletId] : undefined;
      if (p && p.taskId === k.id) p.taskId = null;
      delete s.tasks[k.id];
    }
  }
  const c = truckCenter(t);
  ctx.fx.push({ type: 'pulse', entity: { kind: 'truck', id: t.id } });
  ctx.fx.push({ type: 'sound', id: 'success', x: c.x, z: c.z });
  sendToExit(ctx, t);
  if (d) d.door = Math.min(d.door, 1);
}

// ---------------------------------------------------------------------------
// Yard autopilot
// ---------------------------------------------------------------------------

function waitStart(t: Truck): number {
  return isSet(t.waitStartAt) ? t.waitStartAt : t.statusSince;
}

/** The rack zone a product is stored in (fragile and oversize goods use the general racks, on their low levels). */
function rackZone(sku: string): string {
  const st = product(sku).storage;
  return st === 'cold' || st === 'hazard' ? st : 'general';
}

/**
 * Room for this inbound truck's pallets: free rack slots that take its cargo (zone and level) and free staging
 * slots, less what the inbound trucks already at or heading for a door will take first. Their pallets use up this
 * truck's racks when they go to the same zone, and staging only once their own zone is full; a pallet whose
 * destination is already booked is not counted twice.
 */
export function storageRoom(ctx: SimContext, t: Truck): number {
  const { s, L } = ctx;
  const mine = new Set<string>();
  for (const pid of t.cargo) {
    const p = s.pallets[pid];
    if (p) mine.add(p.sku);
  }
  const zones = new Set([...mine].map(rackZone));
  const freeByZone: Record<string, number> = {};
  let room = 0;
  for (const id of L.rackSlotIds) {
    if (!slotFree(s, id)) continue;
    const def = L.slots[id]!;
    freeByZone[def.zone] = (freeByZone[def.zone] ?? 0) + 1;
    if ([...mine].some((sku) => slotAccepts(def, sku))) room++;
  }
  for (const d of L.docks) for (const sid of d.stageSlots) if (slotFree(s, sid)) room++;
  // a free sort lane takes a pallet off the truck too
  for (const sid of L.sortSlotIds) if (slotFree(s, sid)) room++;
  const ahead: Record<string, number> = {};
  for (const o of Object.values(s.trucks)) {
    if (o === t || o.direction !== 'inbound' || !o.assignedDock) continue;
    for (const pid of o.cargo) {
      const p = s.pallets[pid];
      if (!p || (p.taskId && s.tasks[p.taskId]?.destSlot)) continue;
      const z = rackZone(p.sku);
      ahead[z] = (ahead[z] ?? 0) + 1;
    }
  }
  for (const [z, n] of Object.entries(ahead)) room -= zones.has(z) ? n : Math.max(0, n - (freeByZone[z] ?? 0));
  return room;
}

/**
 * Every door an outbound truck could use holds an inbound truck, and an outbound truck with pallets to load waits:
 * one of those that cannot unload for lack of storage is parked in a staging bay. With every bay full too, and every
 * one of those doors stuck, the yard is jammed; once that has lasted TRUCK.jamSendAway seconds one delivery is sent
 * away, a part-unloaded one first (what came off is received) and the one with the fewest pallets left among those.
 */
function freeDoorForOutbound(ctx: SimContext, doors: Dock[]): boolean {
  const { s } = ctx;
  const blocked = (t: Truck) =>
    t.status === 'waiting' && t.waitCause === 'storage' && truckAtRest(t) === 'dock' && !Object.values(s.tasks).some((k) => k.truckId === t.id && k.status === 'active');
  const atDoors = doors.map((d) => s.trucks[d.truckId!]!);
  const stuck = atDoors
    // a door the player has queued another truck for would go to that one, not to the outbound truck
    .filter((t) => blocked(t) && !t.manual && !t.hold && !t.tutorial && s.docks[t.assignedDock!]!.queue.length === 0)
    .sort((a, b) => s.docks[a.assignedDock!]!.number - s.docks[b.assignedDock!]!.number);
  const t = stuck[0];
  const number = t ? s.docks[t.assignedDock!]!.number : 0;
  if (t && sendToStall(ctx, t)) {
    s.yardJamSince = NOT_SET;
    for (const k of Object.values(s.tasks)) if (k.truckId === t.id && k.status === 'pending') cancelTask(s, k);
    notify(
      ctx,
      'info',
      `${t.id} moved to staging bay ${(t.stall ?? 0) + 1}`,
      `Storage is full, so it could not unload at Dock ${number}; the door goes to an outbound truck, whose loading frees rack space.`,
      { kind: 'truck', id: t.id },
    );
    return true;
  }
  // an outbound truck at a door, even one that went offline under it, frees rack space as it loads
  const outboundAtDoor = Object.values(s.docks).some((d) => d.truckId && s.trucks[d.truckId]?.direction === 'outbound');
  if (!t || outboundAtDoor || !atDoors.every(blocked)) {
    s.yardJamSince = NOT_SET;
    return false;
  }
  if (!isSet(s.yardJamSince)) s.yardJamSince = s.time;
  if (s.time - s.yardJamSince < TRUCK.jamSendAway) return false;
  const picked = (o: Truck) => (s.shipments[o.shipmentId]?.picked ?? 0) > 0;
  const last = stuck.filter((o) => !o.priority).sort((a, b) => Number(picked(b)) - Number(picked(a)) || a.cargo.length - b.cargo.length)[0];
  const sh = last ? s.shipments[last.shipmentId] : undefined;
  if (!last || !sh) return false;
  s.yardJamSince = NOT_SET;
  notify(
    ctx,
    'warning',
    `${last.id} sent away with ${plural(last.cargo.length, 'pallet')}`,
    `Storage and every staging bay are full, so the autopilot freed Dock ${s.docks[last.assignedDock!]!.number} for an outbound truck. The rest of the delivery is refused and goes back to the supplier.`,
    { kind: 'truck', id: last.id },
  );
  if (sh.picked > 0) deliverInbound(ctx, sh, last);
  else if (sh.status !== 'delivered') {
    sh.status = 'cancelled';
    adjustReputation(s, -3, 'refused');
  }
  finishAtDock(ctx, last);
  return true;
}

/** An outbound truck whose whole order is picked and waiting for it: it can load the moment it has a door. */
function readyToLoad(s: GameState, t: Truck): boolean {
  const sh = s.shipments[t.shipmentId];
  return t.direction === 'outbound' && !!sh && sh.short === 0 && sh.picked >= sh.totalPallets;
}

/**
 * A yard manager's rule for the outbound doors: a truck standing at a door waiting for stock it cannot have yet (its
 * order short, nothing to load, its leave-by time still to come) gives the door up to a truck that is ready to load
 * when one waits in the yard with no other door it could use. It goes to a staging bay and comes back for a door
 * once its stock is in (or once its leave-by time has passed, when the autopilot sends it off with what it has).
 * Without this, one stock-out truck held the only outbound door for hours while picked orders queued behind it.
 */
function freeDoorForReady(ctx: SimContext): void {
  const { s } = ctx;
  const ready = Object.values(s.trucks).filter((t) => {
    if (t.assignedDock || t.hold || t.tutorial || !readyToLoad(s, t)) return false;
    const rest = truckAtRest(t);
    return rest === 'gate' || rest === 'stall';
  });
  if (!ready.length) return;
  const fits = (d: Dock, t: Truck) => d.status !== 'offline' && d.conveyor !== 'fitting' && !d.conveyor && (d.mode === 'any' || d.mode === t.direction);
  // a door one of them could have anyway: no need to clear one
  if (Object.values(s.docks).some((d) => !d.truckId && d.queue.length === 0 && ready.some((t) => fits(d, t)))) return;
  for (const d of Object.values(s.docks)) {
    const t = d.truckId ? s.trucks[d.truckId] : undefined;
    if (!t || t.direction !== 'outbound' || t.assignedDock !== d.id || t.status !== 'waiting' || t.waitCause !== 'stock') continue;
    if (t.manual || t.hold || t.tutorial || d.queue.length) continue;
    const sh = s.shipments[t.shipmentId];
    if (!sh || sh.short === 0 || s.time >= leaveBy(sh)) continue;
    if (Object.values(s.tasks).some((k) => k.truckId === t.id && k.status === 'active')) continue;
    if (!ready.some((o) => fits(d, o))) continue;
    if (!sendToStall(ctx, t)) continue;
    for (const k of Object.values(s.tasks)) if (k.truckId === t.id && k.status === 'pending') cancelTask(s, k);
    notify(
      ctx,
      'info',
      `${t.id} moved to staging bay ${(t.stall ?? 0) + 1}`,
      `Its order is ${plural(sh.short, 'pallet')} short of stock, so it gives Dock ${d.number} up to a truck that is ready to load. It gets a door back once its stock is in.`,
      { kind: 'truck', id: t.id },
    );
    return;
  }
}

/**
 * Basic autopilot: first come, first served, lowest numbered free dock.
 * With Operations Software it serves priority/rush loads first, uses the dock
 * where an outbound order's pallets are staged and balances by deadline.
 */
export function yardAutopilot(ctx: SimContext): void {
  const { s, mods } = ctx;
  if (!s.settings.autopilot || (s.tutorial.active && s.tutorial.step < TUTORIAL_STEP.load)) {
    s.yardJamSince = NOT_SET;
    return;
  }
  const outboundWaiting = Object.values(s.trucks).some((t) => {
    if (t.direction !== 'outbound' || t.assignedDock || t.hold || t.tutorial) return false;
    const rest = truckAtRest(t);
    if (rest !== 'gate' && rest !== 'stall') return false;
    // an order wholly short of stock has nothing to load, so its truck frees no rack space
    const sh = s.shipments[t.shipmentId];
    return !!sh && sh.totalPallets - sh.loaded - sh.short > 0;
  });
  // every door an outbound truck could use is held by an inbound one: if those cannot unload, one makes way
  const doors = Object.values(s.docks).filter((d) => d.mode !== 'inbound' && d.status !== 'offline');
  const allInbound =
    outboundWaiting &&
    doors.length > 0 &&
    doors.every((d) => {
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      return !!t && t.direction === 'inbound' && t.assignedDock === d.id;
    });
  if (!allInbound) s.yardJamSince = NOT_SET;
  else if (freeDoorForOutbound(ctx, doors)) return;
  freeDoorForReady(ctx);
  // a delivery held back for storage is no longer held once no outbound truck waits or its load fits
  for (const t of Object.values(s.trucks)) {
    if (t.direction !== 'inbound' || t.waitCause !== 'storage' || t.assignedDock) continue;
    if (!outboundWaiting || storageRoom(ctx, t) >= t.cargo.length) t.waitCause = null;
  }
  // a door being fitted with a conveyor takes nobody new (layout/conveyors.ts); a hub's eastmost inbound door takes
  // one follower while a truck has it, which drives round and waits on the north dock lane (truckSystem followerMayGo)
  const free = Object.values(s.docks)
    .filter((d) => (!d.truckId && d.status === 'available' && d.queue.length === 0 && d.conveyor !== 'fitting') || northLaneQueue(s, d))
    .sort((a, b) => Number(!!a.truckId) - Number(!!b.truckId) || a.number - b.number);
  if (!free.length) return;
  const candidates = Object.values(s.trucks).filter((t) => {
    if (t.assignedDock || t.hold || t.tutorial) return false;
    const rest = truckAtRest(t);
    if (rest !== 'gate' && rest !== 'stall') return false;
    // a delivery booked in from its shipping notice (logistics coordinators) was expected: it is sent to a door as soon as it is in
    return s.time - waitStart(t) >= (s.shipments[t.shipmentId]?.advised ? 0 : mods.autopilotDelay);
  });
  if (!candidates.length) return;
  const urgency = (t: Truck) => {
    const sh = s.shipments[t.shipmentId];
    let u = 0;
    if (t.priority) u += 1000;
    if (sh?.priority === 'rush') u += 500;
    if (sh?.priority === 'express') u += 120;
    // how close the time its panel counts down to is (an outbound load's leave-by, not delivery at the customer)
    if (sh) u += clamp(400 - (leaveBy(sh) - s.time), 0, 400) * 0.4;
    return u;
  };
  candidates.sort((a, b) => (mods.smart ? urgency(b) - urgency(a) : 0) || waitStart(a) - waitStart(b));
  // an outbound truck short of stock (and not yet late) lets a truck that is ready to load have a door first
  const readyWaiting = candidates.some((t) => readyToLoad(s, t));
  // Only an outbound truck frees rack space. While one waits, an inbound truck whose whole load would not fit is
  // kept to inbound-only doors, so the doors the outbound truck can use are not taken by trucks that cannot unload;
  // it is told why, and its wait is booked to storage.
  for (const t of candidates) {
    if (!free.length) break;
    const sh = s.shipments[t.shipmentId];
    if (t.direction === 'outbound' && sh && sh.short > 0 && readyWaiting && !readyToLoad(s, t) && s.time < leaveBy(sh)) continue;
    let fits = free.filter((d) => d.mode === 'any' || d.mode === t.direction);
    if (t.direction === 'inbound') {
      const short = outboundWaiting && t.cargo.length > 0 && storageRoom(ctx, t) < t.cargo.length;
      if (short) fits = fits.filter((d) => d.mode === 'inbound');
      t.waitCause = short && !fits.length ? 'storage' : null;
    }
    if (!fits.length) continue;
    // a delivery goes to a conveyor door before one the forklifts would have to unload (the fewest moves, the quickest turnaround)
    if (t.direction === 'inbound') fits = [...fits].sort((a, b) => Number(b.conveyor === 'fitted') - Number(a.conveyor === 'fitted'));
    let dock = fits[0]!;
    if (mods.planned && sh) {
      const planned = sh.plannedDock ? fits.find((d) => d.id === sh.plannedDock) : undefined;
      if (planned) dock = planned;
    }
    t.assignedDock = dock.id;
    if (dock.truckId) dock.queue.push(t.id);
    else {
      dock.truckId = t.id;
      dock.status = 'reserved';
    }
    free.splice(free.indexOf(dock), 1);
  }
}
