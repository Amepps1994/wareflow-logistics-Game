import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { checkInvariants } from './invariants';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { createPallet, createTask } from '../src/game/entities/factories';
import { taskPriority } from '../src/game/systems/taskSystem';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

test('a forklift that starts loading a truck keeps loading it until it is done, rather than one cage and away', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  const t = s.trucks['TRK-2206']!;
  assert.equal(t.assignedDock, 'D1', 'the set-up: TRK-2206 loading at Dock 1');
  const sh = s.shipments[t.shipmentId]!;
  // its order's cages all staged in its door's lane, each with its load job, and two forklifts free for them
  const stage = h.L().docks[0]!.stageSlots.filter((id) => !s.slots[id]!.palletId && !s.slots[id]!.reservedBy);
  for (const id of stage.slice(0, 3)) {
    const p = createPallet(s, sh.lines[0]!.sku, { kind: 'slot', slotId: id });
    s.slots[id]!.palletId = p.id;
    p.shipmentId = sh.id;
    sh.palletIds.push(p.id);
    sh.totalPallets++;
    sh.picked++;
    createTask(s, 'load', { kind: 'slot', slotId: id }, { kind: 'truck', truckId: t.id }, { palletId: p.id, truckId: t.id, shipmentId: sh.id, priority: taskPriority(s, 'load', t, sh) });
  }
  const loads = Object.values(s.tasks).filter((k) => k.type === 'load' && k.truckId === t.id);
  assert.ok(loads.length >= 4, `${loads.length} loads to do`);
  for (const f of Object.values(s.forklifts)) Object.assign(f, { taskId: null, steps: [], locks: [], waitingFor: null, loadingTruck: null });
  for (const k of loads) Object.assign(k, { status: 'pending', forkliftId: null });
  s.locks = {};
  s.lockQueue = {};
  // one forklift on automatic work; the others are the player's
  const [one, ...rest] = Object.values(s.forklifts);
  for (const f of rest) f.manual = true;
  assert.ok(h.run(5 * MIN, () => loads.some((k) => k.status === 'active' && k.forkliftId === one!.id)), 'the forklift starts on the truck');
  // then a more pressing job elsewhere, a put-away out of Dock 2's lane: without the rule the forklift would leave
  // the truck for it after that one cage
  const other = h.L().docks[1]!.stageSlots.find((id) => !s.slots[id]!.palletId && !s.slots[id]!.reservedBy)!;
  const op = createPallet(s, 'BX-M', { kind: 'slot', slotId: other });
  s.slots[other]!.palletId = op.id;
  const away = createTask(s, 'putaway', { kind: 'slot', slotId: other }, { kind: 'storage' }, { palletId: op.id, priority: 95 });
  assert.ok(away.priority > Math.max(...loads.map((k) => k.priority)), 'the put-away outranks the loads');
  // every job the forklift takes until the order is loaded is one of that order's cages
  const seq: string[] = [];
  assert.ok(
    h.run(40 * MIN, () => {
      if (one!.taskId && seq[seq.length - 1] !== one!.taskId) seq.push(one!.taskId);
      return sh.loaded >= sh.totalPallets;
    }),
    `the order is loaded (${sh.loaded} of ${sh.totalPallets})`,
  );
  assert.ok(seq.length >= loads.length, `${seq.length} jobs taken for ${loads.length} loads`);
  assert.ok(!seq.includes(away.id), 'it never left the truck for the put-away');
  assert.ok(seq.every((id) => loads.some((k) => k.id === id)), `every job was one of the truck's loads (${seq.join(', ')})`);
  h.run(2 * MIN);
  assert.equal(one!.loadingTruck ?? null, null, 'and it is free for other work once the truck is loaded');
  assert.deepEqual(checkInvariants(s), []);
});
