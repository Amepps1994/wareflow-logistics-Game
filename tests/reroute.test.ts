/**
 * A forklift carrying a pallet to be stored in a lane a breakdown has shut stores it elsewhere (forkliftSystem's
 * storeElsewhere) instead of standing at the lane's mouth until the repair, holding the slot meanwhile.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, fillRacks, type Harness } from './harness';
import { checkInvariants } from './invariants';
import { createTask } from '../src/game/entities/factories';
import { createPallet } from '../src/game/entities/factories';
import { breakDown } from '../src/game/systems/eventSystem';
import type { Forklift, Pallet, Task } from '../src/types/game';

/** Four crewed forklifts at Southfield standing idle, racks full, no other work and none coming in. */
function fourIdle(): Harness {
  const h = harness({ tutorial: true, seed: 11 });
  quiet(h.s);
  h.cmd.skipTutorial();
  h.s.economy.cash += 120000;
  h.cmd.purchaseUpgrade('buyForklift');
  h.cmd.purchaseUpgrade('buyForklift');
  assert.ok(h.run(600, () => Object.values(h.s.forklifts).length === 4 && Object.values(h.s.forklifts).every((f) => f.driverId && h.s.staff[f.driverId]?.status === 'working')), 'all four crewed');
  h.cmd.setAutopilot(false);
  assert.ok(h.run(900, () => Object.values(h.s.forklifts).every((f) => !f.taskId) && !Object.values(h.s.trucks).some((t) => t.assignedDock)), 'the opening truck done');
  for (const k of Object.values(h.s.tasks)) delete h.s.tasks[k.id];
  for (const p of Object.values(h.s.pallets)) p.taskId = null;
  fillRacks(h);
  return h;
}

const zoneOfSlot = (h: Harness, slotId: string) => h.L().nodes[h.L().slots[slotId]!.node]!.zone;

/** Empty one rack slot of `aisle` (its pallet taken away), and return it. */
function freeSlotIn(h: Harness, aisle: string, skip: Set<string> = new Set()): string {
  const id = h.L().rackSlotIds.find((x) => zoneOfSlot(h, x) === aisle && !skip.has(h.s.slots[x]!.palletId ?? '') && h.s.slots[x]!.palletId && !h.s.pallets[h.s.slots[x]!.palletId]?.taskId)!;
  const pid = h.s.slots[id]!.palletId!;
  delete h.s.pallets[pid];
  h.s.slots[id]!.palletId = null;
  return id;
}

/** A pallet set down in Dock 1's staging lane, and a put-away job for it. */
function putaway(h: Harness): { job: Task; pallet: Pallet } {
  const stage = h.L().docks[0]!.stageSlots.find((id) => !h.s.slots[id]!.palletId && !h.s.slots[id]!.reservedBy)!;
  const pallet = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: stage });
  h.s.slots[stage]!.palletId = pallet.id;
  const job = createTask(h.s, 'putaway', { kind: 'slot', slotId: stage }, { kind: 'storage' }, { palletId: pallet.id, priority: 42 });
  return { job, pallet };
}

test('carrying a pallet to an aisle that a breakdown has just shut, a forklift stores it elsewhere', () => {
  const h = fourIdle();
  const a2 = freeSlotIn(h, 'aisle:A2');
  const a3 = freeSlotIn(h, 'aisle:A3');
  const { job, pallet } = putaway(h);
  let carrier: Forklift | undefined;
  assert.ok(h.run(120, () => !!(carrier = Object.values(h.s.forklifts).find((f) => f.carried === pallet.id))), 'picked up');
  const first = h.s.tasks[job.id]!.destSlot!;
  assert.ok(first === a2 || first === a3, 'bound for one of the two free slots');
  const shut = zoneOfSlot(h, first);
  const other = first === a2 ? a3 : a2;
  // another forklift standing in that aisle breaks down there
  const node = Object.values(h.L().nodes)
    .filter((n) => n.zone === shut)
    .sort((x, y) => x.z - y.z)[0]!;
  const broken = Object.values(h.s.forklifts).find((f) => f !== carrier && !f.taskId)!;
  Object.assign(broken, { x: node.x, z: node.z, prevX: node.x, prevZ: node.z, heading: -Math.PI / 2, prevHeading: -Math.PI / 2, steps: [], stepIndex: 0, parked: 0, parkedAt: null, chargerId: null, locks: [shut] });
  h.s.locks[shut] = broken.id;
  breakDown(h.ctx(), broken, 300);
  assert.ok(h.run(240, () => !h.s.tasks[job.id]), 'the put-away is done well before the repair');
  assert.ok(broken.brokenUntil > h.s.time, 'still under repair');
  const loc = h.s.pallets[pallet.id]!.loc;
  assert.ok(loc.kind === 'slot' && loc.slotId === other, `stored in the other aisle's free slot (${other}), not ${first}`);
  assert.equal(h.s.slots[first]!.reservedBy, null, 'the first slot was handed back');
  assert.deepEqual(checkInvariants(h.s), []);
});

test('a forklift that breaks down after setting its pallet down does not put the finished job back in the list', () => {
  const h = fourIdle();
  freeSlotIn(h, 'aisle:A2');
  const { job, pallet } = putaway(h);
  let f: Forklift | undefined;
  // the pallet is down in its rack slot and the forklift is backing out of the aisle, the job not yet finished
  assert.ok(
    h.run(240, () => {
      f = Object.values(h.s.forklifts).find((x) => x.taskId === job.id);
      const from = job.from.kind === 'slot' ? job.from.slotId : '';
      return !!f && pallet.loc.kind === 'slot' && pallet.loc.slotId !== from && !f.carried;
    }),
    'the set-up: set down, still on the job',
  );
  const where = pallet.loc.kind === 'slot' ? pallet.loc.slotId : '';
  breakDown(h.ctx(), f!, 60);
  h.run(1);
  assert.equal(h.s.tasks[job.id], undefined, 'the job is not waiting in the list again');
  assert.ok(pallet.loc.kind === 'slot' && pallet.loc.slotId === where, 'the pallet stays where it was set down');
  h.run(120);
  assert.ok(pallet.loc.kind === 'slot' && pallet.loc.slotId === where, 'and nobody comes to move it again');
  assert.deepEqual(checkInvariants(h.s), []);
});
