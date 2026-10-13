import { test } from 'node:test';
import assert from 'node:assert/strict';
import { autoResolve, harness, quiet } from './harness';
import { createTask } from '../src/game/entities/factories';
import { currentNode, forkliftAvailable } from '../src/game/systems/taskSystem';
import { mouths } from '../src/game/pathfinding/navGraph';
import { INTERIOR } from '../src/game/layout/siteLayout';
import { FORKLIFT } from '../src/game/config/balance';

/** Both forklifts idle on the open floor at chosen spots, nothing else going on. */
function idleFleet() {
  const h = harness();
  quiet(h.s);
  h.run(240, () => Object.values(h.s.forklifts).every((f) => !f.taskId && !f.steps.length) && !h.s.trucks['TRK-2206']);
  for (const k of Object.values(h.s.tasks)) delete h.s.tasks[k.id];
  for (const p of Object.values(h.s.pallets)) p.taskId = null;
  h.cmd.setAutopilot(false);
  return h;
}

test('the nearest available forklift gets the job', () => {
  const h = idleFleet();
  const L = h.L();
  // a stored pallet on the east side of the racks, FL-02 parked east, FL-01 west
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId && L.slots[id]!.group === 4)!;
  const pallet = h.s.pallets[h.s.slots[slotId]!.palletId!]!;
  const f1 = h.s.forklifts['FL-01']!;
  const f2 = h.s.forklifts['FL-02']!;
  Object.assign(f1, { x: -44.2, z: -24.2, parked: 0, parkedAt: null });
  Object.assign(f2, { x: -12.6, z: -24.2, parked: 0, parkedAt: null });
  const dest = L.docks[2]!.stageSlots[0]!;
  const task = createTask(h.s, 'move', { kind: 'slot', slotId }, { kind: 'slot', slotId: dest }, { palletId: pallet.id, destSlot: dest, priority: 60 });
  h.run(0.5);
  assert.equal(task.forkliftId, 'FL-02');
  assert.ok(h.run(120, () => !h.s.tasks[task.id]), 'the move finished');
  assert.deepEqual(h.s.pallets[pallet.id]!.loc, { kind: 'slot', slotId: dest });
});

test('narrow zones are held by one forklift at a time', () => {
  const h = harness({ seed: 9 });
  h.s.economy.cash += 50000;
  h.cmd.purchaseUpgrade('buyForklift');
  h.cmd.purchaseUpgrade('buyForklift');
  let violations = 0;
  h.run(900, () => {
    for (const [zone, holder] of Object.entries(h.s.locks)) {
      const f = h.s.forklifts[holder];
      if (!f || !f.locks.includes(zone)) violations++;
    }
    const held = new Map<string, string>();
    for (const f of Object.values(h.s.forklifts)) {
      for (const z of f.locks) {
        if (held.has(z) && held.get(z) !== f.id) violations++;
        held.set(z, f.id);
      }
    }
    for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption);
    return false;
  });
  assert.equal(violations, 0);
});

test('a forklift low on battery drives to a charger and charges', () => {
  const h = idleFleet();
  const f = h.s.forklifts['FL-01']!;
  f.battery = h.s.settings.chargeThreshold - 5;
  assert.ok(h.run(60, () => f.status === 'charging'), `status ${f.status}`);
  assert.ok(f.chargerId);
  const before = f.battery;
  h.run(30);
  assert.ok(f.battery > before + 5, `battery ${before.toFixed(1)} → ${f.battery.toFixed(1)}`);
});

test('broken or flat forklifts are not given work', () => {
  const h = harness();
  const f = h.s.forklifts['FL-01']!;
  assert.equal(forkliftAvailable(h.s, f), true);
  f.brokenUntil = h.s.time + 60;
  assert.equal(forkliftAvailable(h.s, f), false);
  f.brokenUntil = 0;
  f.battery = 3;
  assert.equal(forkliftAvailable(h.s, f), false);
});

test('a manual pick-up waits for orders, then stores where the player says', () => {
  const h = idleFleet();
  const L = h.L();
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const pid = h.s.slots[slotId]!.palletId!;
  const r = h.cmd.forkliftPickUp('FL-01', pid);
  assert.ok(r.ok, r.message);
  assert.ok(h.run(90, () => h.s.pallets[pid]!.loc.kind === 'forklift'), 'picked up');
  const target = L.rackSlotIds.find((id) => !h.s.slots[id]!.palletId && !h.s.slots[id]!.reservedBy && L.slots[id]!.zone === 'general')!;
  const r2 = h.cmd.forkliftStoreAt('FL-01', target);
  assert.ok(r2.ok, r2.message);
  assert.ok(h.run(120, () => h.s.pallets[pid]!.loc.kind === 'slot'), 'stored');
  assert.deepEqual(h.s.pallets[pid]!.loc, { kind: 'slot', slotId: target });
});

/** Four forklifts working one small site, where the cross aisle gets busy. */
function busyFleet() {
  const h = harness({ seed: 9 });
  h.s.economy.cash += 50000;
  h.cmd.purchaseUpgrade('buyForklift');
  h.cmd.purchaseUpgrade('buyForklift');
  return h;
}

test('forklifts queue for a lane clear of every lane mouth', () => {
  const h = busyFleet();
  const ms = mouths(h.L());
  let waits = 0;
  const inMouth: string[] = [];
  h.run(900, () => {
    for (const f of Object.values(h.s.forklifts)) {
      if (!f.waitingFor || Math.abs(f.z - INTERIOR.crossZ) > 1.3) continue;
      waits++;
      const d = Math.sign(Math.cos(f.heading));
      const lo = Math.min(f.x - d * FORKLIFT.bodyRear, f.x + d * FORKLIFT.bodyFront);
      const hi = Math.max(f.x - d * FORKLIFT.bodyRear, f.x + d * FORKLIFT.bodyFront);
      const m = ms.find((m) => hi > m.x - FORKLIFT.mouthHalf + 0.05 && lo < m.x + FORKLIFT.mouthHalf - 0.05);
      if (m && inMouth.length < 5) inMouth.push(`${f.id} waits for ${f.waitingFor} at x=${f.x.toFixed(1)} in the mouth of ${m.zone}`);
    }
    autoResolve(h);
    return false;
  });
  assert.ok(waits > 0, 'some forklift had to queue');
  assert.deepEqual(inMouth, []);
});

test('a busy fleet rarely has to break a jam by driving through another forklift', () => {
  const h = busyFleet();
  let ghosts = 0;
  const last = new Map<string, number>();
  h.run(1800, () => {
    for (const f of Object.values(h.s.forklifts)) {
      if (f.ghostUntil > (last.get(f.id) ?? 0)) ghosts++;
      last.set(f.id, f.ghostUntil);
    }
    autoResolve(h);
    return false;
  });
  // forklifts used to queue in lane mouths and shut in whoever was driving out: about 100 here, 40 once
  // they queued clear of the mouths, 15 with junction right-of-way and overtaking (tests/traffic.test.ts)
  assert.ok(ghosts <= 20, `${ghosts} forklifts drove through another`);
});

test('a forklift called away from inside an aisle keeps the aisle until it has driven out', () => {
  const h = idleFleet();
  const L = h.L();
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const pid = h.s.slots[slotId]!.palletId!;
  const f = h.s.forklifts['FL-01']!;
  const zone = () => L.nodes[currentNode(L, f)]!.zone;
  assert.ok(h.cmd.forkliftPickUp('FL-01', pid).ok);
  assert.ok(h.run(90, () => zone().startsWith('aisle:') && !f.carried), 'drove into the aisle');
  const aisle = zone();
  assert.equal(h.s.locks[aisle], 'FL-01');
  const park = L.parkSpots[0]!;
  assert.ok(h.cmd.forkliftMoveTo('FL-01', park.x, park.z).ok);
  assert.equal(h.s.locks[aisle], 'FL-01', 'nobody else is let in while it stands there');
  assert.ok(h.run(60, () => h.s.locks[aisle] !== 'FL-01'), 'hands the aisle on');
  assert.notEqual(zone(), aisle, 'only once it is out');
});
