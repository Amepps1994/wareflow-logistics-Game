/**
 * Debug tools (the debug panel and scripted tests): spawn work, add cash, finish tasks, level up.
 * Each one that does something marks the career (Progress.devToolsUsed) for good.
 */
import type { Forklift, GameState } from '../../../types/game';
import { LEVELS } from '../../config/levels';
import type { SimContext } from '../context';
import { findStorageSlot } from '../helpers';
import { sendToExit, truckAtRest } from '../../systems/truckSystem';
import { cancelTask } from '../../systems/taskSystem';
import { doDrop, finishTask } from '../../systems/forkliftSystem';
import { scheduleInbound, scheduleOutbound } from '../../systems/scheduleSystem';
import { deliverOutbound } from '../../systems/shipmentSystem';
import { forceOffer } from '../../systems/contractSystem';
import { fail, ok, type CommandEnv, type CommandResult } from './result';

export function debugCommands({ S, ctx }: CommandEnv) {
  const debug = {
    spawnTruck(direction: 'inbound' | 'outbound'): CommandResult {
      const c = ctx();
      const id = direction === 'inbound' ? scheduleInbound(c, { etaMinutes: 1 }) : scheduleOutbound(c, { etaMinutes: 1 });
      return id ? ok(`Booked ${id}: truck arriving now.`) : fail('Could not create a shipment.');
    },
    spawnShipment(): CommandResult {
      const c = ctx();
      const id = scheduleOutbound(c, {});
      return id ? ok(`Order ${id} released for picking.`) : fail('Could not create a shipment.');
    },
    addCash(amount = 10000): CommandResult {
      const s = S();
      s.economy.cash += amount;
      return ok(`+$${amount.toLocaleString('en-US')}`);
    },
    completeCurrentTask(forkliftId?: string): CommandResult {
      const s = S();
      const c = ctx();
      const f = forkliftId ? s.forklifts[forkliftId] : Object.values(s.forklifts).find((x) => x.taskId);
      if (!f || !f.taskId) return fail('No forklift is working on a task.');
      const task = s.tasks[f.taskId]!;
      instantComplete(c, f, task.id);
      return ok(`${f.id}: task completed.`);
    },
    refillBatteries(): CommandResult {
      for (const f of Object.values(S().forklifts)) f.battery = 100;
      return ok('All batteries at 100%.');
    },
    clearTruckQueue(): CommandResult {
      const s = S();
      const c = ctx();
      let n = 0;
      for (const t of Object.values(s.trucks)) {
        const rest = truckAtRest(t);
        if ((rest === 'gate' || rest === 'stall') && !t.assignedDock) {
          const sh = s.shipments[t.shipmentId];
          if (sh && sh.status !== 'delivered') sh.status = 'cancelled';
          if (sh) for (const pid of sh.palletIds) {
            const p = s.pallets[pid];
            if (p && p.shipmentId === sh.id && p.loc.kind !== 'truck') p.shipmentId = null;
          }
          if (sh) for (const k of Object.values(s.tasks)) if (k.shipmentId === sh.id && k.status === 'pending') cancelTask(s, k);
          sendToExit(c, t);
          n++;
        }
        if (t.status === 'approaching' && !t.checkedIn) {
          // leave approaching trucks alone
        }
      }
      return ok(`${n} waiting truck(s) sent away.`);
    },
    contractOffer(): CommandResult {
      const offer = forceOffer(ctx());
      return offer ? ok(`Offer from ${offer.client} added to the Contracts tab.`) : fail('No client has an offer for this site right now.');
    },
    levelUp(): CommandResult {
      const s = S();
      const next = LEVELS.find((l) => l.level === s.progress.level + 1);
      if (!next) return fail('Already at the top level.');
      s.progress.xp = Math.max(s.progress.xp, next.xp);
      return ok(`XP set to ${next.xp}; level-up on the next tick.`);
    },
    deliverNow(shipmentId: string): CommandResult {
      const s = S();
      const sh = s.shipments[shipmentId];
      if (!sh || sh.status !== 'inTransit') return fail('Shipment is not in transit.');
      deliverOutbound(ctx(), sh);
      return ok(`${sh.id} delivered.`);
    },
  };

  /** Debug helper: teleport the current pallet to its destination and finish. */
  function instantComplete(c: SimContext, f: Forklift, taskId: string): void {
    const s = c.s;
    const task = s.tasks[taskId];
    if (!task) return;
    const p = task.palletId ? s.pallets[task.palletId] : f.carried ? s.pallets[f.carried] : undefined;
    if (p && p.loc.kind !== 'forklift') {
      if (p.loc.kind === 'truck') {
        const t = s.trucks[p.loc.truckId];
        if (t) {
          t.cargo = t.cargo.filter((x) => x !== p.id);
          t.lastProgressAt = s.time;
          const sh = s.shipments[t.shipmentId];
          if (sh?.type === 'inbound') sh.picked++;
        }
      } else if (p.loc.kind === 'slot') {
        const st = s.slots[p.loc.slotId];
        if (st) st.palletId = null;
        const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
        if (sh?.type === 'outbound' && task.type === 'pick' && c.L.slots[p.loc.slotId]?.kind === 'rack') sh.picked++;
      }
      p.loc = { kind: 'forklift', forkliftId: f.id };
      f.carried = p.id;
    }
    if (p && !task.destSlot && task.to.kind !== 'truck') {
      const slot = findStorageSlot(c, p.sku, f.x, f.z);
      if (slot) {
        s.slots[slot]!.reservedBy = task.id;
        task.destSlot = slot;
      }
    }
    if (p && task.type !== 'recount') doDrop(c, f);
    for (const z of f.locks) if (s.locks[z] === f.id) delete s.locks[z];
    f.locks = [];
    f.steps = [];
    f.stepIndex = 0;
    f.stepProgress = 0;
    finishTask(c, f);
  }

  return marking(debug, S);
}

/** The same commands, each marking the career once it has done something (one that failed changed nothing). */
function marking<T extends Record<string, (...args: never[]) => CommandResult>>(commands: T, S: () => GameState): T {
  const out: Record<string, unknown> = {};
  for (const [name, command] of Object.entries(commands)) {
    out[name] = (...args: never[]) => {
      const r = command(...args);
      if (r.ok) S().progress.devToolsUsed = true;
      return r;
    };
  }
  return out as T;
}
