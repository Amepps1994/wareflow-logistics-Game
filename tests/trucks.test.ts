import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { TICK, TRUCK } from '../src/game/config/balance';

test('an arriving truck drives to the gate and checks in', () => {
  const h = harness({ tutorial: true });
  const t = () => h.s.trucks['TRK-2481']!;
  assert.equal(t().status, 'approaching');
  const ok = h.run(60, () => t().status === 'waitingAtGate' && t().checkedIn);
  assert.ok(ok, `status ${t().status}`);
  assert.equal(t().assignedDock, null, 'the tutorial truck waits for the player');
});

test('an assigned truck drives and reverses onto its dock without teleporting', () => {
  const h = harness({ tutorial: true });
  const t = () => h.s.trucks['TRK-2481']!;
  h.run(60, () => t().checkedIn);
  const r = h.cmd.assignDock('TRK-2481', 'D2');
  assert.ok(r.ok, r.message);
  assert.equal(h.s.docks.D2!.status, 'reserved');
  const seen = new Set<string>();
  let maxStep = 0;
  for (let i = 0; i < 30 * 120 && t().status !== 'unloading'; i++) {
    const before = t().pts.map((p) => ({ ...p }));
    h.sim.tick();
    seen.add(t().status);
    t().pts.forEach((p, k) => (maxStep = Math.max(maxStep, Math.hypot(p.x - before[k]!.x, p.z - before[k]!.z))));
  }
  assert.equal(t().status, 'unloading');
  assert.ok(seen.has('movingToDock') && seen.has('docking'), [...seen].join(', '));
  assert.equal(h.s.docks.D2!.status, 'occupied');
  // the fastest any chain point may move in one tick, with a small margin for trailer swing
  assert.ok(maxStep < TRUCK.roadSpeed * TICK * 1.6, `largest step ${maxStep.toFixed(3)} m`);
});

test('a truck assigned to a busy dock queues and docks when it frees up', () => {
  const h = harness({ tutorial: true });
  const t = () => h.s.trucks['TRK-2481'];
  // TRK-2489 (waiting in staging) takes Dock 2 first
  assert.ok(h.cmd.assignDock('TRK-2489', 'D2').ok);
  h.run(60, () => !!t()?.checkedIn);
  const r = h.cmd.assignDock('TRK-2481', 'D2');
  assert.ok(r.ok);
  assert.match(r.message, /queued/);
  assert.ok(h.s.docks.D2!.queue.includes('TRK-2481'));
  const docked = h.run(900, () => t()?.assignedDock === 'D2' && t()?.status === 'unloading');
  assert.ok(docked, `TRK-2481 is ${t()?.status}`);
  const first = h.s.trucks['TRK-2489'];
  assert.ok(!first || first.status === 'leaving' || first.status === 'inTransit', `the first truck loaded and pulled away (${first?.status})`);
});

test('trucks due at the same moment enter the road one at a time', () => {
  const h = harness();
  quiet(h.s);
  for (let i = 0; i < 4; i++) h.cmd.debug.spawnTruck(i % 2 ? 'outbound' : 'inbound');
  let minGap = Infinity;
  h.run(240, () => {
    const live = Object.values(h.s.trucks).filter((x) => x.spawned && (x.status === 'approaching' || x.status === 'waitingAtGate'));
    for (let a = 0; a < live.length; a++)
      for (let b = a + 1; b < live.length; b++) {
        const pa = live[a]!.pts[0]!;
        const pb = live[b]!.pts[0]!;
        minGap = Math.min(minGap, Math.hypot(pa.x - pb.x, pa.z - pb.z));
      }
    return false;
  });
  assert.ok(minGap > 3, `closest approach ${minGap.toFixed(2)} m`);
});

test('hold parks a truck in staging and depart sends it off site', () => {
  const h = harness({ tutorial: true });
  const id = 'TRK-2481';
  h.run(60, () => !!h.s.trucks[id]?.checkedIn);
  assert.ok(h.cmd.holdTruck(id, true).ok);
  assert.ok(h.run(90, () => h.s.trucks[id]?.status === 'queued' && !h.s.trucks[id]?.motion), `status ${h.s.trucks[id]?.status}`);
  const stall = h.s.trucks[id]!.stall;
  assert.notEqual(stall, null);
  assert.equal(h.s.stalls[stall!], id);
  const r = h.cmd.departTruck(id);
  assert.ok(r.ok, r.message);
  assert.ok(h.run(240, () => !h.s.trucks[id]), 'the truck left the map');
  assert.ok(!h.s.stalls.includes(id), 'its staging bay is free again');
});
