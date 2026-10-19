/**
 * Admission at the drop as well as the pick-up (taskSystem's heldAtDestination): a job whose drop slot lies in a lane
 * that already has the forklifts it takes waits in the list rather than have a forklift queue at that lane's mouth with
 * the pallet aboard, keeps no slot meanwhile (a re-slot move keeps the one it was made for), and goes once the lane has
 * room.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, fillRacks, type Harness } from './harness';
import { checkInvariants } from './invariants';
import { createTask } from '../src/game/entities/factories';
import { createPallet } from '../src/game/entities/factories';
import type { Pallet, Task } from '../src/types/game';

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

test('a put-away whose only room is in a full aisle waits in the list, saying why and keeping no slot, then goes', () => {
  const h = fourIdle();
  // two recounts in aisle 2: one forklift inside, one queueing at its mouth
  const at = (p: Pallet) => ({ kind: 'slot' as const, slotId: p.loc.kind === 'slot' ? p.loc.slotId : '' });
  const inA2 = Object.values(h.s.pallets).filter((p) => p.loc.kind === 'slot' && zoneOfSlot(h, p.loc.slotId) === 'aisle:A2' && !p.taskId).slice(0, 2);
  const counts = inA2.map((p) => createTask(h.s, 'recount', at(p), at(p), { palletId: p.id, priority: 66 }));
  assert.ok(
    h.run(120, () => Object.values(h.s.forklifts).some((f) => f.waitingFor === 'aisle:A2') && !!h.s.locks['aisle:A2']),
    'one in aisle 2 and one queueing for it',
  );
  const room = freeSlotIn(h, 'aisle:A2', new Set(inA2.map((p) => p.id)));
  const { job, pallet } = putaway(h);
  h.run(0.5);
  const held = h.s.tasks[job.id]!;
  assert.equal(held.status, 'pending', 'it waits');
  assert.equal(held.heldBy, 'aisle:A2');
  assert.match(held.blockedReason, /^Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through$/);
  assert.equal(held.destSlot, null);
  assert.equal(h.s.slots[room]!.reservedBy, null, 'the slot is not kept from other work meanwhile');
  assert.ok(Object.values(h.s.forklifts).filter((f) => !f.taskId).length >= 2, 'with forklifts to spare');
  // the recounts finish, the aisle has room again, and the put-away goes there
  assert.ok(h.run(900, () => !h.s.tasks[job.id] && counts.every((t) => !h.s.tasks[t.id])), 'all done');
  const loc = h.s.pallets[pallet.id]!.loc;
  assert.equal(loc.kind === 'slot' ? loc.slotId : loc.kind, room);
  assert.deepEqual(checkInvariants(h.s), []);
});

test("a player's own move and a re-slot move are never stripped of the slot they were made for", () => {
  const h = fourIdle();
  const room = freeSlotIn(h, 'aisle:A2');
  const from = Object.values(h.s.pallets).find((p) => p.loc.kind === 'slot' && zoneOfSlot(h, p.loc.slotId) === 'aisle:A1' && !p.taskId)!;
  const at = { kind: 'slot' as const, slotId: from.loc.kind === 'slot' ? from.loc.slotId : '' };
  const move = createTask(h.s, 'move', at, { kind: 'slot', slotId: room }, { palletId: from.id, destSlot: room, priority: 40 });
  h.s.slots[room]!.reservedBy = move.id;
  // aisle 2 full meanwhile
  const inA2 = Object.values(h.s.pallets).filter((p) => p.loc.kind === 'slot' && zoneOfSlot(h, p.loc.slotId) === 'aisle:A2' && !p.taskId).slice(0, 2);
  for (const p of inA2) createTask(h.s, 'recount', { kind: 'slot', slotId: p.loc.kind === 'slot' ? p.loc.slotId : '' }, { kind: 'slot', slotId: p.loc.kind === 'slot' ? p.loc.slotId : '' }, { palletId: p.id, priority: 66 });
  assert.ok(h.run(900, () => !h.s.tasks[move.id]), 'the move gets done');
  assert.ok(from.loc.kind === 'slot' && from.loc.slotId === room, 'to the slot it was made for');
  assert.deepEqual(checkInvariants(h.s), []);
});
