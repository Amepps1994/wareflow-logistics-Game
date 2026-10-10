import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';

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
