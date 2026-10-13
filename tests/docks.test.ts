import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { CREDIT_LIMIT } from '../src/game/config/balance';

test('docking an inbound truck creates one unload job per pallet', () => {
  const h = harness({ tutorial: true });
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  h.cmd.assignDock('TRK-2481', 'D2');
  h.run(120, () => h.s.trucks['TRK-2481']?.status === 'unloading');
  h.run(0.5);
  const unloads = Object.values(h.s.tasks).filter((k) => k.type === 'unload' && k.truckId === 'TRK-2481');
  assert.equal(unloads.length, 8);
  assert.ok(unloads.every((k) => k.dockId === 'D2'));
});

test('a dock frees up once its truck has been served and left', () => {
  const h = harness();
  quiet(h.s);
  assert.equal(h.s.docks.D1!.status, 'occupied');
  const freed = h.run(240, () => h.s.docks.D1!.status === 'available' && !h.s.docks.D1!.truckId);
  assert.ok(freed, `Dock 1 is ${h.s.docks.D1!.status}`);
  const sh = h.s.shipments['SHP-78442']!;
  assert.equal(sh.loaded, sh.totalPallets, 'the last pallet was loaded before it left');
});

test('an offline dock refuses trucks until it is repaired', () => {
  const h = harness({ tutorial: true });
  const d = h.s.docks.D3!;
  d.status = 'offline';
  d.offlineUntil = h.s.time + 600;
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  const r = h.cmd.assignDock('TRK-2481', 'D3');
  assert.equal(r.ok, false);
  const cash = h.s.economy.cash;
  assert.ok(h.cmd.repairDock('D3').ok);
  assert.equal(h.s.economy.cash, cash - 800);
  assert.ok(h.run(30, () => h.s.docks.D3!.status === 'available'), 'repaired within half a minute');
  assert.ok(h.cmd.assignDock('TRK-2481', 'D3').ok);
});

test('"Repair now" is billed once: a click while the crew is on its way is free, and one past the credit line is refused', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'dockFault')!;
  const d = h.s.docks[ev.data.dockId!]!;
  const cash = h.s.economy.cash;
  assert.ok(h.cmd.repairDock(d.id).ok);
  assert.equal(ev.resolved, true, 'the open fault card is answered');
  assert.equal(h.s.economy.cash, cash - 800);
  h.run(1);
  assert.equal(d.status, 'offline', 'the crew is still at work');
  const again = h.cmd.repairDock(d.id);
  assert.ok(again.ok);
  assert.match(again.message, /^Dock \d is already due back in \d+ s\.$/);
  assert.equal(h.s.economy.cash, cash - 800, 'no second bill');
  assert.equal(h.s.economy.ledger.filter((l) => l.label.startsWith('Repair Dock')).length, 1);
  assert.ok(h.run(25, () => d.status !== 'offline'), 'back online');
  // a fault left to its default can still be hurried, but not past the credit line
  const ev2 = triggerEvent(h.ctx(), 'dockFault')!;
  const d2 = h.s.docks[ev2.data.dockId!]!;
  assert.ok(h.cmd.resolveEvent(ev2.id, 'schedule').ok);
  assert.ok(d2.offlineUntil > h.s.time + 60, 'offline for a while');
  h.s.economy.cash = CREDIT_LIMIT + 100;
  const refused = h.cmd.repairDock(d2.id);
  assert.equal(refused.ok, false);
  assert.match(refused.message, /credit line; \$100 of credit is left/);
  assert.equal(h.s.economy.cash, CREDIT_LIMIT + 100);
  h.s.economy.cash = 10000;
  assert.ok(h.cmd.repairDock(d2.id).ok);
  assert.equal(h.s.economy.cash, 9200);
  assert.ok(d2.offlineUntil <= h.s.time + 18, 'the wait is cut short');
});

test('the yard autopilot respects dock modes', () => {
  const h = harness();
  quiet(h.s);
  // only Dock 3 takes outbound work; the outbound truck in staging must go there
  h.cmd.setDockMode('D2', 'inbound');
  h.cmd.setDockMode('D1', 'inbound');
  h.run(120, () => !!h.s.trucks['TRK-2489']?.assignedDock);
  assert.equal(h.s.trucks['TRK-2489']?.assignedDock, 'D3');
});

test('the autopilot leaves trucks alone while it is switched off', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  h.run(90);
  assert.equal(h.s.trucks['TRK-2489']!.assignedDock, null);
  assert.equal(h.s.trucks['TRK-2481']!.assignedDock, null);
});

test('a truck pulling out keeps its dock until it is clear of the door, so the next one cannot box it in', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2206']!;
  const d = h.s.docks.D1!;
  // the staged truck is queued for Dock 1 while TRK-2206 finishes loading there
  const next = h.s.trucks['TRK-2489']!;
  h.cmd.assignDock(next.id, 'D1');
  assert.ok(h.run(240, () => t.status === 'leaving'), 'TRK-2206 leaves');
  assert.equal(t.clearingDock, 'D1');
  assert.equal(d.truckId, t.id, 'still held while it pulls out');
  assert.equal(d.status, 'reserved');
  h.run(1);
  assert.notEqual(next.status, 'movingToDock', 'the next truck is not sent across the way out');
  // once the leaving truck is well along the lane the dock is handed on
  assert.ok(
    h.run(60, () => !t.clearingDock),
    'released',
  );
  assert.ok(t.pts.every((p) => p.x > -38 + 12 || p.z > 13), 'clear of the door when released');
  assert.ok(h.run(10, () => next.status === 'movingToDock' || next.status === 'docking'), 'then the queued truck goes in');
});
