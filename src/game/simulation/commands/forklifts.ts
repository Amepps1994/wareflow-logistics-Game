/** Direct forklift control: pick up, store, deliver to a dock, drive, charge, back to automatic work. */
import type { Forklift, GameState } from '../../../types/game';
import { FORKLIFT } from '../../config/balance';
import { createTask } from '../../entities/factories';
import { nearestNode } from '../../pathfinding/navGraph';
import { product } from '../../../data/products';
import type { SimContext } from '../context';
import { isDockedStatus, slotAccepts } from '../helpers';
import { cancelTask, compileDropSteps, compileHoldSteps, dropLocks, leaveCharger, moveSteps } from '../../systems/taskSystem';
import { cancelTaskBack, freeCharger, sendToCharger } from '../../systems/forkliftSystem';
import { crewed } from '../../systems/staffSystem';
import { fail, ok, type CommandEnv, type CommandResult } from './result';

export function forkliftCommands({ S, ctx }: CommandEnv) {
  function readyForOrders(s: GameState, f: Forklift): string | null {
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
    if (p.loc.kind === 'truck') {
      const t = s.trucks[p.loc.truckId];
      if (!t || !isDockedStatus(t) || t.direction !== 'inbound') return fail('That pallet is inside a truck that is not unloading.');
    }
    if (p.taskId) {
      const existing = s.tasks[p.taskId];
      if (existing?.status === 'active') return fail(`${existing.forkliftId} is already moving ${p.id}.`);
      if (existing) cancelTask(s, existing);
    }
    if (!interrupt(c, f)) return fail(`${f.id} is carrying a pallet; drop it first.`);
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
    if (!interrupt(c, f)) return fail(`${f.id} is busy.`);
    const node = nearestNode(c.L, x, z, 'main');
    f.steps = moveSteps(c, f, node.id);
    f.stepIndex = 0;
    f.stepProgress = 0;
    f.manual = true;
    f.idleSince = s.time + 25; // stay put for a while before parking
    return ok(`${f.id} → moving`);
  }

  function forkliftCharge(forkliftId: string, chargerId?: string): CommandResult {
    const s = S();
    const c = ctx();
    const f = s.forklifts[forkliftId];
    if (!f) return fail('Not available.');
    if (f.brokenUntil > s.time) return fail(`${f.id} is broken down.`);
    if (f.chargerId && f.steps.some((x) => x.op === 'charge')) return ok(`${f.id} is already charging.`);
    if (!crewed(s, f)) return fail(`${f.id} has no operator aboard. Crew it in the Staff tab.`);
    // the chosen charger is checked before anything is interrupted: a refused order changes nothing
    if (chargerId) {
      const st = s.chargers[chargerId];
      if (!st) return fail('Unknown charger.');
      if (st.forkliftId && st.forkliftId !== f.id) return fail(`${chargerId} is in use by ${st.forkliftId}.`);
    }
    if (f.carried) {
      // it goes once the pallet is down (idleBehaviour), to the charger chosen here or any free one, and dispatch gives it nothing else first
      f.chargeAfterJob = chargerId ?? true;
      return ok(`${f.id} will charge${chargerId ? ` at ${chargerId}` : ''} after it sets down ${f.carried}.`);
    }
    // its own reserved charger counts as free (a forklift plugged in after a charge can be topped up)
    const cid = chargerId ?? f.chargerId ?? freeCharger(c);
    if (!cid) return fail('All chargers are busy.');
    if (!interrupt(c, f)) return fail(`${f.id} is busy.`);
    if (!sendToCharger(c, f, cid, 100)) return fail('That charger is busy.');
    f.chargeAfterJob = false;
    f.manual = false;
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
    return ok(`${f.id} is available for work.`);
  }

  return { forkliftPickUp, forkliftStoreAt, forkliftDeliverToDock, forkliftMoveTo, forkliftCharge, forkliftResume };
}
