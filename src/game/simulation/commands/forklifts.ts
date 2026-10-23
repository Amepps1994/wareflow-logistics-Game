/** Direct forklift control: pick up, store, deliver to a dock, drive, charge, back to automatic work. */
import type { Forklift, GameState } from '../../../types/game';
import { FORKLIFT } from '../../config/balance';
import { createTask } from '../../entities/factories';
import { mainEntry, mouths, nearestNode } from '../../pathfinding/navGraph';
import { product } from '../../../data/products';
import type { SimContext } from '../context';
import { isDockedStatus, slotAccepts } from '../helpers';
import { HOLD_NEAR, cancelTask, compileDropSteps, compileHoldSteps, dropLocks, heldSpots, holdSpot, leaveCharger, moveSteps } from '../../systems/taskSystem';
import { cancelTaskBack, chargerOpen, freeCharger, refreshStatus, sendToCharger } from '../../systems/forkliftSystem';
import { BOX_DEPTH } from '../../systems/junctions';
import { canWork, crewed } from '../../systems/staffSystem';
import { INTERIOR } from '../../layout/siteLayout';
import { cancelService, inService, serviceForklift } from '../../systems/maintenance';
import { clockString } from '../../../utils/format';
import { fail, ok, type CommandEnv, type CommandResult } from './result';

/** A side lane's name for the player (null for the cross aisle and the parking bays beside it). */
function laneName(zone: string): string | null {
  if (zone.startsWith('dock:')) return `Dock ${zone.slice(6)}`;
  if (zone.startsWith('aisle:')) return `aisle ${zone.slice(7)}`;
  if (zone === 'cold') return 'the cold room';
  if (zone === 'hazard') return 'the hazard cage';
  if (zone === 'chargelane') return 'the charging lane';
  return null;
}

export function forkliftCommands({ S, ctx }: CommandEnv) {
  function readyForOrders(s: GameState, f: Forklift): string | null {
    if (inService(s, f)) return `${f.id} is in service until ${clockString(f.serviceUntil!)}.`;
    if (f.brokenUntil > s.time) return `${f.id} is broken down.`;
    if (!crewed(s, f)) return `${f.id} has no operator aboard. Crew it in the Staff tab.`;
    if (f.battery <= FORKLIFT.criticalBattery) return `${f.id}'s battery is flat; send it to charge.`;
    return null;
  }

  /** Clear whatever the forklift was doing (only when it carries nothing). */
  function interrupt(c: SimContext, f: Forklift): boolean {
    const s = c.s;
    if (f.carried) return false;
    if (f.taskId) {
      const task = s.tasks[f.taskId];
      if (task) cancelTaskBack(c, f, task);
    } else dropLocks(c, f);
    if (f.chargerId) leaveCharger(s, f);
    f.steps = [];
    f.stepIndex = 0;
    f.stepProgress = 0;
    f.parkedAt = null;
    f.holdX = null;
    return true;
  }

  function forkliftPickUp(forkliftId: string, palletId: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    const p = s.pallets[palletId];
    if (!f || !p) return fail('Not available.');
    const why = readyForOrders(s, f);
    if (why) return fail(why);
    if (f.carried) return fail(`${f.id} is already carrying ${f.carried}.`);
    if (p.loc.kind === 'forklift') return fail(`${p.id} is already on ${p.loc.forkliftId}.`);
    if (p.loc.kind === 'conveyor') return fail(`${p.id} is on the conveyor to the sorting area.`);
    if (p.loc.kind === 'truck') {
      const t = s.trucks[p.loc.truckId];
      if (!t || !isDockedStatus(t) || t.direction !== 'inbound') return fail('That pallet is inside a truck that is not unloading.');
      // at a conveyor door the dock crew unloads, onto the conveyor
      if (t.assignedDock && s.docks[t.assignedDock]?.conveyor) return fail(`${t.id} unloads onto the conveyor at Dock ${t.assignedDock.slice(1)}: no forklift works that door.`);
    }
    if (p.taskId) {
      const existing = s.tasks[p.taskId];
      if (existing?.status === 'active') return fail(existing.type === 'recount' ? `${existing.forkliftId} is counting ${p.id}.` : `${existing.forkliftId} is already moving ${p.id}.`);
      // a recount booked and paid for is done as it is lifted, as for a pallet already on the move
      if (existing?.type === 'recount') p.recordedUnits = p.units;
      if (existing) cancelTask(s, existing);
    }
    if (!interrupt(c, f)) return fail(`${f.id} is carrying a pallet; drop it first.`);
    if (p.loc.kind === 'staff') return fail(`${p.id} is being pushed by ${s.staff[p.loc.memberId]?.name ?? 'a sorter'}.`);
    const from = p.loc.kind === 'truck' ? { kind: 'truck' as const, truckId: p.loc.truckId } : { kind: 'slot' as const, slotId: p.loc.slotId };
    const truck = p.loc.kind === 'truck' ? s.trucks[p.loc.truckId] : undefined;
    const task = createTask(s, 'move', from, { kind: 'storage' }, {
      palletId: p.id,
      manual: true,
      priority: 90,
      truckId: truck?.id ?? null,
      shipmentId: p.shipmentId,
      dockId: truck?.assignedDock ?? null,
    });
    task.status = 'active';
    task.forkliftId = f.id;
    task.startedAt = s.time;
    f.taskId = task.id;
    f.manual = true;
    f.steps = compileHoldSteps(c, f, task, s.time + 40);
    f.stepIndex = 0;
    f.stepProgress = 0;
    refreshStatus(c, f);
    c.fx.push({ type: 'sound', id: 'click' });
    return ok(`${f.id} → pick up ${p.id}. Then right-click a rack slot or dock to place it.`);
  }

  /** Drop the carried pallet (or the pallet of the current job) at a slot. */
  function forkliftStoreAt(forkliftId: string, slotId: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    const def = c.L.slots[slotId];
    const st = s.slots[slotId];
    if (!def || !st) return fail('Unknown location.');
    if (st.palletId) return fail('That position is occupied.');
    if (st.reservedBy) return fail('Another forklift is heading there.');
    const task = f.taskId ? s.tasks[f.taskId] : undefined;
    const pid = f.carried ?? task?.palletId ?? null;
    if (!task || !pid) return fail(`${f.id} has no pallet. Right-click a pallet to pick one up first.`);
    const p = s.pallets[pid]!;
    if (def.kind === 'rack' && !slotAccepts(def, p.sku)) return fail(`${product(p.sku).name} can't be stored there (${product(p.sku).storage} goods).`);
    if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
    st.reservedBy = task.id;
    task.destSlot = slotId;
    task.to = { kind: 'slot', slotId };
    task.manual = true;
    if (f.carried) {
      dropLocks(c, f);
      f.steps = compileDropSteps(c, f, task);
      f.stepIndex = 0;
      f.stepProgress = 0;
    } else {
      // not picked yet: keep the pick part (lifting off and lowering to travel height included), then head for the new destination
      const pickIdx = f.steps.findIndex((x) => x.op === 'pick');
      if (pickIdx >= 0 && f.stepIndex <= pickIdx) {
        const lowered = f.steps.findIndex((x, i) => i > pickIdx && x.op === 'fork' && x.height === FORKLIFT.travelForkHeight);
        f.steps = f.steps.slice(0, (lowered >= 0 ? lowered : pickIdx) + 1).concat([{ op: 'hold', until: s.time }]);
      }
    }
    refreshStatus(c, f);
    c.fx.push({ type: 'sound', id: 'click' });
    return ok(`${f.id} → store ${p.id} at ${def.label}`);
  }

  function forkliftDeliverToDock(forkliftId: string, dockId: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    const d = s.docks[dockId];
    if (!f || !d) return fail('Not available.');
    const task = f.taskId ? s.tasks[f.taskId] : undefined;
    const pid = f.carried;
    if (!task || !pid) return fail(`${f.id} isn't carrying anything.`);
    const p = s.pallets[pid]!;
    const t = d.truckId ? s.trucks[d.truckId] : undefined;
    if (t && isDockedStatus(t) && t.direction === 'outbound' && p.shipmentId === t.shipmentId) {
      if (task.destSlot && s.slots[task.destSlot]?.reservedBy === task.id) s.slots[task.destSlot]!.reservedBy = null;
      task.destSlot = null;
      task.to = { kind: 'truck', truckId: t.id };
      task.truckId = t.id;
      dropLocks(c, f);
      f.steps = compileDropSteps(c, f, task);
      f.stepIndex = 0;
      f.stepProgress = 0;
      refreshStatus(c, f);
      return ok(`${f.id} → load ${p.id} onto ${t.id}`);
    }
    const dockDef = c.L.docks.find((x) => x.id === dockId);
    const free = dockDef?.stageSlots.find((sid) => !s.slots[sid]?.palletId && !s.slots[sid]?.reservedBy);
    if (!free) return fail(`Dock ${d.number}'s staging lane is full.`);
    return forkliftStoreAt(forkliftId, free);
  }

  function forkliftMoveTo(forkliftId: string, x: number, z: number): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    const why = readyForOrders(s, f);
    if (why) return fail(why);
    if (f.carried) return fail(`${f.id} is carrying a pallet: right-click a rack slot or dock to set it down.`);
    // low on battery with a charger to go to: it would leave to charge as soon as it got there (see idleBehaviour)
    const low = f.battery < s.settings.chargeThreshold;
    if (low && canWork(s, f) && (f.chargerId || freeCharger(c, f))) {
      return fail(`${f.id}'s battery is low (${Math.round(f.battery)}%), so it would go straight back to charge. Let it charge first, or lower the Auto-charge below setting (Settings, top right).`);
    }
    // not where another forklift holds position, or is on its way to
    const spot = holdSpot(c.L, f, x, heldSpots(s, f));
    if (!spot) return fail(`${f.id} has nowhere clear to wait near there.`);
    if (!interrupt(c, f)) return fail(`${f.id} is busy.`);
    f.steps = moveSteps(c, f, spot);
    f.stepIndex = 0;
    f.stepProgress = 0;
    f.manual = true;
    f.holdX = x;
    refreshStatus(c, f);
    // Say where it will wait: by the lane (dock, aisle, cold room) the player pointed at, or on the cross aisle there,
    // unless the nearest place it may wait is further off (the far end of the aisle has no room to make way from), or
    // has another lane's mouth between it and that lane.
    const node = Math.abs(z - INTERIOR.crossZ) > BOX_DEPTH ? nearestNode(c.L, x, z) : null;
    const lane = node ? laneName(node.zone) : null;
    const ref = lane && node ? c.L.nodes[mainEntry(c.L, node.id) ?? node.id]!.x : x;
    const across = !!lane && mouths(c.L).some((m) => Math.abs(m.x - ref) > 0.5 && (m.x - spot.x) * (m.x - ref) < 0);
    const near = Math.abs(spot.x - ref) <= HOLD_NEAR && !across;
    const where = near ? `the cross aisle ${lane ? `by ${lane}` : 'there'}` : `the nearest clear spot on the cross aisle${lane ? ` to ${lane}` : ''}`;
    const how = lane ? 'it waits there, out of the lane,' : 'it holds position';
    const later = low ? ` Its battery is low (${Math.round(f.battery)}%), so it leaves to charge once a charger is free.` : '';
    // making way is not a promise to stay: it gives the spot up rather than be pushed far off (see idleBehaviour)
    return ok(`${f.id} → ${where}: ${how} until you resume automatic work. It gives way to traffic, and goes back to automatic work if it would have to move far.${later}`);
  }

  function forkliftCharge(forkliftId: string, chargerId?: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    if (f.brokenUntil > s.time) return fail(readyForOrders(s, f)!);
    if (f.chargerId && f.steps.some((x) => x.op === 'charge')) return ok(`${f.id} is already charging.`);
    if (!crewed(s, f)) return fail(`${f.id} has no operator aboard. Crew it in the Staff tab.`);
    // the chosen charger is checked before anything is interrupted: a refused order changes nothing
    if (chargerId) {
      const st = s.chargers[chargerId];
      if (!st) return fail('Unknown charger.');
      if (st.forkliftId && st.forkliftId !== f.id) return fail(`${chargerId} is in use by ${st.forkliftId}.`);
      if (!chargerOpen(c, f, chargerId)) return fail(`Another forklift is standing in ${chargerId}'s bay.`);
    }
    if (f.carried) {
      // it goes once the pallet is down (idleBehaviour), to the charger chosen here or any free one, and dispatch gives it nothing else first
      f.chargeAfterJob = chargerId ?? true;
      return ok(`${f.id} will charge${chargerId ? ` at ${chargerId}` : ''} after it sets down ${f.carried}.`);
    }
    // its own reserved charger counts as free (a forklift plugged in after a charge can be topped up)
    const cid = chargerId ?? f.chargerId ?? freeCharger(c, f);
    if (!cid) return fail('All chargers are busy.');
    if (!interrupt(c, f)) return fail(`${f.id} is busy.`);
    if (!sendToCharger(c, f, cid, 100)) return fail('That charger is busy.');
    f.chargeAfterJob = false;
    f.manual = false;
    refreshStatus(c, f);
    return ok(`${f.id} → charger ${cid}`);
  }

  function forkliftResume(forkliftId: string): CommandResult {
    const s = S();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    if (f.carried) return fail(`${f.id} is carrying a pallet; place it first.`);
    const c = ctx();
    interrupt(c, f);
    f.manual = false;
    f.chargeTarget = 0;
    f.chargeAfterJob = false;
    f.idleSince = s.time;
    refreshStatus(c, f);
    return ok(`${f.id} is available for work.`);
  }

  /** A preventive service now (the forklift must be free) or booked for tonight (systems/maintenance). */
  function forkliftService(id: string, when: 'now' | 'tonight'): CommandResult {
    const c = ctx();
    const r = serviceForklift(c, id, when === 'tonight' ? 'tonight' : 'now');
    if (r.ok) c.fx.push({ type: 'sound', id: 'click' });
    return r.ok ? ok(r.message) : fail(r.message);
  }

  function forkliftCancelService(id: string): CommandResult {
    const r = cancelService(ctx(), id);
    return r.ok ? ok(r.message) : fail(r.message);
  }

  return { forkliftPickUp, forkliftStoreAt, forkliftDeliverToDock, forkliftMoveTo, forkliftCharge, forkliftResume, forkliftService, forkliftCancelService };
}
