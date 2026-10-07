import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { EVENTS } from '../src/game/config/balance';

test('forklift breakdown: repairing costs money and returns it to service', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  assert.ok(ev, 'event raised');
  const f = h.s.forklifts[ev.data.forkliftId!]!;
  assert.ok(f.brokenUntil > h.s.time + 60);
  assert.equal(f.taskId, null, 'its job went back to the queue');
  const cash = h.s.economy.cash;
  assert.ok(h.cmd.resolveEvent(ev.id, 'repair').ok);
  assert.equal(h.s.economy.cash, cash - 600);
  assert.ok(h.run(15, () => f.status !== 'broken'), 'back in service');
});

test('dock fault: the dock goes offline until it is repaired', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'dockFault')!;
  const d = h.s.docks[ev.data.dockId!]!;
  assert.equal(d.status, 'offline');
  h.cmd.resolveEvent(ev.id, 'repair');
  assert.ok(h.run(25, () => d.status !== 'offline'));
});

test('an ignored decision takes its default when the timer runs out', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'peakSurge')!;
  h.run(EVENTS.decisionTimeout + 1);
  assert.equal(ev.resolved, true);
  assert.equal(ev.chosen, ev.defaultOption);
});

test('accepting a rush order books a rush shipment', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'rushOrder')!;
  assert.ok(ev, 'there is stock to sell');
  h.cmd.resolveEvent(ev.id, 'accept');
  const rush = Object.values(h.s.shipments).filter((sh) => sh.priority === 'rush');
  assert.equal(rush.length, 1);
  assert.ok(rush[0]!.revenue > 0);
});

test('a damaged pallet can be repacked', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'damagedPallet')!;
  const p = h.s.pallets[ev.data.palletId!]!;
  assert.equal(p.damaged, true);
  h.cmd.resolveEvent(ev.id, 'repack');
  assert.equal(p.damaged, false);
});

test('inventory mismatch: a recount corrects the records', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'inventoryMismatch')!;
  const p = h.s.pallets[ev.data.palletId!]!;
  assert.ok(p.recordedUnits > p.units);
  h.cmd.resolveEvent(ev.id, 'recount');
  assert.ok(h.run(240, () => p.recordedUnits === p.units), 'a forklift scanned it');
});
