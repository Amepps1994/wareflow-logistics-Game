/** Truck orders: assign a dock, hold, prioritise, send to staging, send away. */
import type { Shipment, Truck } from '../../../types/game';
import type { SimContext } from '../context';
import { dockName } from '../../layout/siteLayout';
import { adjustReputation, isDockedStatus, notify } from '../helpers';
import { dispatchToDock, followerMayGo, sendToExit, sendToStall, truckAtRest } from '../../systems/truckSystem';
import { finishAtDock } from '../../systems/dockSystem';
import { cancelTask } from '../../systems/taskSystem';
import { cancelTaskBack } from '../../systems/forkliftSystem';
import { deliverInbound } from '../../systems/shipmentSystem';
import { fail, ok, type CommandEnv, type CommandResult } from './result';
import { plural } from '../../../utils/format';

export function truckCommands({ S, ctx }: CommandEnv) {
  function assignDock(truckId: string, dockId: string): CommandResult {
    const s = S();
    const c = ctx();
    const t = s.trucks[truckId];
    const d = s.docks[dockId];
    if (!t) return fail('That truck has left the site.');
    if (!d) return fail('Unknown dock.');
    if (t.assignedDock === dockId) return ok(`${t.id} is already assigned to ${dockName(d)}.`);
    if (t.status === 'movingToDock' || t.status === 'docking' || isDockedStatus(t) || truckAtRest(t) === 'approach') return fail(`${t.id} is already committed to ${t.assignedDock && s.docks[t.assignedDock] ? dockName(s.docks[t.assignedDock]!) : 'its dock'}.`);
    if (t.status === 'leaving' || t.status === 'inTransit' || t.status === 'completed') return fail(`${t.id} is leaving the site.`);
    if (d.status === 'offline') return fail(`${dockName(d)} is offline.`);
    // a conveyor dock unloads onto its conveyor: no forklift can load an order there
    if (d.conveyor === 'fitted' && t.direction === 'outbound') return fail(`${dockName(d)} has a conveyor: it takes deliveries only.`);
    // a hub's loading doors take no deliveries: those come in at the inbound doors
    if (d.side === 'south' && t.direction === 'inbound') return fail(`${dockName(d)} loads orders: deliveries come in at the inbound doors in the north wall.`);
    // being fitted with one: only the order already staged there may still load at it
    if (d.conveyor === 'fitting' && s.shipments[t.shipmentId]?.plannedDock !== dockId) return fail(`${dockName(d)} is being fitted with a conveyor.`);
    // give up any previous reservation or queue place (a dock that went offline meanwhile stays offline)
    if (t.assignedDock) {
      const prev = s.docks[t.assignedDock];
      if (prev) {
        prev.queue = prev.queue.filter((q) => q !== t.id);
        if (prev.truckId === t.id) {
          prev.truckId = null;
          if (prev.status !== 'offline') prev.status = 'available';
        }
      }
    }
    t.assignedDock = dockId;
    t.manual = true;
    t.hold = false;
    t.tutorial = false;
    if (!d.truckId) {
      d.truckId = t.id;
      d.status = 'reserved';
      if (truckAtRest(t)) dispatchToDock(c, t);
      c.fx.push({ type: 'sound', id: 'click' });
      return ok(`${t.id} → ${dockName(d)}`);
    }
    if (!d.queue.includes(t.id)) {
      if (t.priority) d.queue.unshift(t.id);
      else d.queue.push(t.id);
    }
    // first for a hub's inbound door a truck is unloading at: it drives round and waits on the north lane
    if (followerMayGo(s, d, t) && dispatchToDock(c, t)) return ok(`${dockName(d)} is busy: ${t.id} drives round to queue for it on the north lane.`);
    if (truckAtRest(t) === 'gate') sendToStall(c, t);
    return ok(`${dockName(d)} is busy: ${t.id} queued (position ${d.queue.indexOf(t.id) + 1}).`);
  }

  function holdTruck(truckId: string, hold: boolean): CommandResult {
    const s = S();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    if (hold && truckAtRest(t) === 'approach') return fail(`${t.id} is waiting on the north lane for its door: it can be sent away, not held.`);
    t.hold = hold;
    // a release hands the truck back to the autopilot, as its hint promises
    t.manual = hold;
    if (hold && t.assignedDock && !isDockedStatus(t) && t.status !== 'movingToDock' && t.status !== 'docking') {
      const d = s.docks[t.assignedDock];
      if (d && d.truckId === t.id) {
        d.truckId = null;
        if (d.status !== 'offline') d.status = 'available';
      }
      if (d) d.queue = d.queue.filter((q) => q !== t.id);
      t.assignedDock = null;
    }
    if (hold && truckAtRest(t) === 'gate') sendToStall(ctx(), t);
    return ok(hold ? `${t.id} is on hold.` : `${t.id} released.`);
  }

  function prioritizeTruck(truckId: string): CommandResult {
    const s = S();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    t.priority = !t.priority;
    if (t.priority) {
      for (const d of Object.values(s.docks)) {
        if (d.queue.includes(t.id)) d.queue = [t.id, ...d.queue.filter((q) => q !== t.id)];
      }
      for (const task of Object.values(s.tasks)) if (task.truckId === t.id || task.shipmentId === t.shipmentId) task.priority += 40;
      return ok(`${t.id} prioritised: first in line for docks and forklifts.`);
    }
    for (const task of Object.values(s.tasks)) if (task.truckId === t.id || task.shipmentId === t.shipmentId) task.priority -= 40;
    return ok(`${t.id} back to normal priority.`);
  }

  function moveTruckToStaging(truckId: string): CommandResult {
    const s = S();
    const c = ctx();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    const rest = truckAtRest(t);
    if (rest === 'stall') return ok(`${t.id} is already in staging.`);
    if (rest === 'dock') {
      const active = Object.values(s.tasks).some((k) => k.truckId === t.id && k.status === 'active');
      if (active) return fail(`A forklift is working ${t.id}; wait for it to finish.`);
      for (const k of Object.values(s.tasks)) if (k.truckId === t.id && k.status === 'pending') cancelTask(s, k);
    }
    if (rest !== 'gate' && rest !== 'dock') return fail(`${t.id} can't move to staging right now.`);
    if (!sendToStall(c, t)) return fail('All staging bays are full.');
    t.manual = true;
    return ok(`${t.id} → staging bay ${(t.stall ?? 0) + 1}`);
  }

  /** Forklifts on their way to unload this truck turn back; one already carrying keeps its pallet and stores it. */
  function stopUnloading(c: SimContext, t: Truck): void {
    const s = c.s;
    for (const k of Object.values(s.tasks)) {
      if (k.truckId !== t.id || k.status !== 'active' || k.from.kind !== 'truck') continue;
      const f = k.forkliftId ? s.forklifts[k.forkliftId] : undefined;
      if (!f || f.carried) continue;
      cancelTaskBack(c, f, k);
      f.steps = [];
      f.stepIndex = 0;
      f.stepProgress = 0;
    }
  }

  function notifyPartLoaded(c: SimContext, t: Truck, sh: Shipment): void {
    notify(c, 'warning', `${t.id} dispatched part-loaded`, `${sh.loaded}/${sh.totalPallets} pallets. Revenue is pro-rated and the customer will notice.`, { kind: 'truck', id: t.id });
  }

  /**
   * An inbound truck leaves before it is empty, from its door or from staging: what came off is received
   * (pro-rated revenue, any late penalty, the on-time record) and the rest goes back; nothing off is a refusal.
   */
  function sendAwayInbound(c: SimContext, t: Truck, sh: Shipment): void {
    stopUnloading(c, t);
    if (t.cargo.length > 0) {
      notify(c, 'warning', `${t.id} sent away with ${plural(t.cargo.length, 'pallet')}`, 'The rest of the delivery is refused and goes back to the supplier.', { kind: 'truck', id: t.id });
    }
    if (sh.picked > 0) deliverInbound(c, sh, t);
    else if (sh.status !== 'delivered') {
      sh.status = 'cancelled';
      adjustReputation(c.s, -3, 'refused');
    }
  }

  function departTruck(truckId: string): CommandResult {
    const s = S();
    const c = ctx();
    const t = s.trucks[truckId];
    if (!t) return fail('That truck has left the site.');
    const rest = truckAtRest(t);
    if (!rest) return fail(`${t.id} can only leave from the gate, staging or a dock.`);
    const sh = s.shipments[t.shipmentId];
    if (rest === 'dock') {
      const active = Object.values(s.tasks).some((k) => k.truckId === t.id && k.status === 'active' && k.to.kind === 'truck');
      if (active) return fail(`A forklift is loading ${t.id}; wait a moment.`);
      t.manual = true;
      if (t.direction === 'outbound' && sh && sh.loaded < sh.totalPallets) notifyPartLoaded(c, t, sh);
      if (t.direction === 'inbound' && sh) sendAwayInbound(c, t, sh);
      finishAtDock(c, t);
      return ok(`${t.id} is leaving.`);
    }
    if (t.direction === 'outbound' && sh && sh.status !== 'delivered') {
      if (sh.loaded > 0) {
        // part-loaded in staging (moved off a door): dispatched like from the dock, so what is on board is delivered and paid
        notifyPartLoaded(c, t, sh);
        sendToExit(c, t);
        t.manual = true;
        return ok(`${t.id} is leaving.`);
      }
      // never loaded: the order is cancelled and its allocations released
      sh.status = 'cancelled';
      for (const pid of sh.palletIds) {
        const p = s.pallets[pid];
        if (p && p.shipmentId === sh.id && p.loc.kind !== 'truck') p.shipmentId = null;
      }
      for (const k of Object.values(s.tasks)) if (k.shipmentId === sh.id && k.status === 'pending') cancelTask(s, k);
      adjustReputation(s, -4, 'refused');
    } else if (t.direction === 'inbound' && sh && sh.status !== 'delivered') {
      if (sh.picked > 0) {
        // part-unloaded in staging (moved off a door): sent away like from the dock, so what came off is received and paid
        sendAwayInbound(c, t, sh);
        sendToExit(c, t);
        t.manual = true;
        return ok(`${t.id} is leaving.`);
      }
      // nothing came off: the delivery is refused
      sh.status = 'cancelled';
      adjustReputation(s, -3, 'refused');
    }
    sendToExit(c, t);
    t.manual = true;
    return ok(`${t.id} turned away.`);
  }

  return { assignDock, holdTruck, prioritizeTruck, moveTruckToStaging, departTruck };
}
