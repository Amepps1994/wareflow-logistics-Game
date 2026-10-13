import { test } from 'node:test';
import assert from 'node:assert/strict';
import { autoResolve, harness, quiet } from './harness';
import { createPallet, createTask } from '../src/game/entities/factories';
import { currentNode, forkliftAvailable } from '../src/game/systems/taskSystem';
import { triggerEvent } from '../src/game/systems/eventSystem';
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

/** A free general rack slot (optionally in a given lane zone, at a given level, or away from a rack face). */
function freeRackSlot(h: ReturnType<typeof harness>, where: { zone?: string; level?: number; notGroup?: number } = {}): string {
  const L = h.L();
  const id = L.rackSlotIds.find((id) => {
    const def = L.slots[id]!;
    const st = h.s.slots[id]!;
    if (def.zone !== 'general' || st.palletId || st.reservedBy) return false;
    if (where.zone && L.nodes[def.node]!.zone !== where.zone) return false;
    if (where.level !== undefined && def.level !== where.level) return false;
    return where.notGroup === undefined || def.group !== where.notGroup;
  });
  assert.ok(id, `a free slot ${JSON.stringify(where)}`);
  return id;
}

test('a loaded forklift redirected before it enters the lane it claimed gives that lane up', () => {
  const h = idleFleet();
  const L = h.L();
  const zoneOf = (slotId: string) => L.nodes[L.slots[slotId]!.node]!.zone;
  const f = h.s.forklifts['FL-01']!;
  const stored = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const pid = h.s.slots[stored]!.palletId!;
  const lanes = [...new Set(L.rackSlotIds.map(zoneOf))].filter((z) => z.startsWith('aisle:') && z !== zoneOf(stored));
  const first = lanes[lanes.length - 1]!;
  const second = lanes[0]!;
  assert.ok(h.cmd.forkliftPickUp('FL-01', pid).ok);
  assert.ok(h.run(90, () => f.carried === pid), 'picked up');
  assert.ok(h.cmd.forkliftStoreAt('FL-01', freeRackSlot(h, { zone: first })).ok);
  // the claim window: it holds the lane but is still on the cross aisle
  assert.ok(h.run(120, () => f.locks.includes(first) && L.nodes[currentNode(L, f)]!.zone === 'main'), 'lane claimed from the cross aisle');
  const target = freeRackSlot(h, { zone: second });
  assert.ok(h.cmd.forkliftStoreAt('FL-01', target).ok);
  assert.ok(!h.s.locks[first], 'the lane it will not enter is released at once');
  assert.ok(h.run(240, () => !f.taskId && !f.steps.length), 'finished');
  assert.deepEqual(h.s.pallets[pid]!.loc, { kind: 'slot', slotId: target });
  assert.deepEqual(h.s.locks, {}, 'no lane stays locked');
  assert.deepEqual(f.locks, []);
});

test('a pallet lifted from an upper beam comes down to travel height before the forklift drives off with it', () => {
  for (const orderBeforePick of [true, false]) {
    const h = idleFleet();
    const L = h.L();
    const upper = freeRackSlot(h, { level: 1 });
    const p = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: upper });
    h.s.slots[upper]!.palletId = p.id;
    const f = h.s.forklifts['FL-01']!;
    const target = freeRackSlot(h, { level: 0, notGroup: L.slots[upper]!.group });
    assert.ok(h.cmd.forkliftPickUp('FL-01', p.id).ok);
    if (!orderBeforePick) assert.ok(h.run(90, () => f.carried === p.id), 'picked up');
    assert.ok(h.cmd.forkliftStoreAt('FL-01', target).ok);
    let highest = 0;
    const watch = () => { if (f.carried && f.speed > 1) highest = Math.max(highest, f.fork); return false; };
    if (orderBeforePick) assert.ok(h.run(90, () => { watch(); return f.carried === p.id; }), 'picked up');
    const stored = h.run(240, () => watch() || h.s.pallets[p.id]!.loc.kind === 'slot');
    assert.ok(stored, 'stored');
    assert.deepEqual(h.s.pallets[p.id]!.loc, { kind: 'slot', slotId: target });
    assert.ok(highest < FORKLIFT.travelForkHeight + 0.1, `drove loaded with the fork at ${highest.toFixed(2)} m (order ${orderBeforePick ? 'before' : 'after'} the pick)`);
  }
});

test('a forklift that breaks down on the way to its bay parks there once repaired', () => {
  const h = idleFleet();
  const L = h.L();
  // both out on the cross aisle, away from their bays, so whichever one the event picks is on a parking trip
  const xs = [-44.2, -12.6];
  Object.values(h.s.forklifts).forEach((f, i) => Object.assign(f, { x: xs[i], z: -24.2, parked: 0, parkedAt: null, idleSince: 0 }));
  h.run(1);
  assert.equal(Object.values(h.s.forklifts).filter((f) => f.parkedAt && f.steps.length).length, 2, 'both are driving to a bay');
  const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  const f = h.s.forklifts[ev.data.forkliftId!]!;
  assert.equal(f.parkedAt, null, 'the interrupted parking trip is forgotten');
  h.cmd.resolveEvent(ev.id, 'repair');
  assert.ok(h.run(30, () => f.status !== 'broken'), 'repaired');
  assert.ok(h.run(90, () => !!f.parkedAt && !f.steps.length), 'parked again');
  const spot = L.parkSpots.find((p) => `P:${p.x}` === f.parkedAt)!;
  const off = Math.hypot(f.x - spot.x, f.z - spot.z);
  assert.ok(off < 1, `standing in its bay (${off.toFixed(1)} m off)`);
});

test('a charge order to a busy charger is refused without touching the forklift’s job', () => {
  const h = idleFleet();
  const L = h.L();
  assert.ok(h.cmd.forkliftCharge('FL-01', 'C1').ok);
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const f = h.s.forklifts['FL-02']!;
  assert.ok(h.cmd.forkliftPickUp('FL-02', h.s.slots[slotId]!.palletId!).ok);
  h.run(2);
  const taskId = f.taskId!;
  const steps = f.steps;
  const at = f.stepIndex;
  const r = h.cmd.forkliftCharge('FL-02', 'C1');
  assert.equal(r.ok, false);
  assert.match(r.message, /in use by FL-01/);
  assert.equal(f.taskId, taskId);
  assert.ok(h.s.tasks[taskId], 'the pick-up order survives');
  assert.equal(f.steps, steps);
  assert.equal(f.stepIndex, at);
  assert.equal(h.s.chargers.C1!.forkliftId, 'FL-01');
});

test('a forklift plugged in at its charger can be told to charge there again', () => {
  const h = idleFleet();
  const f = h.s.forklifts['FL-01']!;
  f.battery = 90;
  assert.ok(h.cmd.forkliftCharge('FL-01', 'C1').ok);
  assert.ok(h.run(120, () => f.battery > 99.9 && !f.steps.length), `charged and plugged in (${f.battery.toFixed(0)}%, ${f.steps.length} steps)`);
  // the other charger is taken, so only its own will do
  assert.ok(h.cmd.forkliftCharge('FL-02', 'C2').ok);
  f.battery = 60;
  const r = h.cmd.forkliftCharge('FL-01');
  assert.ok(r.ok, r.message);
  assert.match(r.message, /C1/);
  assert.ok(h.run(10, () => f.status === 'charging'), f.status);
});

test('a charge ordered while carrying happens once the pallet is down', () => {
  const h = idleFleet();
  const L = h.L();
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const pid = h.s.slots[slotId]!.palletId!;
  const f = h.s.forklifts['FL-01']!;
  assert.ok(h.cmd.forkliftPickUp('FL-01', pid).ok);
  assert.ok(h.run(90, () => f.carried === pid), 'picked up');
  const r = h.cmd.forkliftCharge('FL-01');
  assert.ok(r.ok, r.message);
  assert.equal(f.chargeAfterJob, true);
  assert.ok(h.cmd.forkliftStoreAt('FL-01', freeRackSlot(h)).ok);
  assert.ok(h.run(120, () => h.s.pallets[pid]!.loc.kind === 'slot'), 'stored');
  assert.ok(h.run(90, () => f.status === 'charging'), `then charges (${f.status})`);
  assert.equal(f.chargeAfterJob, false);
});

/** FL-01 carrying a pallet under a manual pick-up, ordered from charger C2's menu to charge there. */
function carryingAndBoundForC2(h: ReturnType<typeof idleFleet>): { f: (typeof h.s.forklifts)[string]; pid: string } {
  const L = h.L();
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const pid = h.s.slots[slotId]!.palletId!;
  const f = h.s.forklifts['FL-01']!;
  assert.ok(h.cmd.forkliftPickUp('FL-01', pid).ok);
  assert.ok(h.run(90, () => f.carried === pid), 'picked up');
  const r = h.cmd.forkliftCharge('FL-01', 'C2');
  assert.ok(r.ok, r.message);
  assert.match(r.message, /C2/);
  assert.equal(f.chargeAfterJob, 'C2');
  return { f, pid };
}

test('a charge ordered from a charger’s menu while carrying goes to that charger once the pallet is down', () => {
  const h = idleFleet();
  const { f, pid } = carryingAndBoundForC2(h);
  assert.ok(h.cmd.forkliftStoreAt('FL-01', freeRackSlot(h)).ok);
  assert.ok(h.run(120, () => h.s.pallets[pid]!.loc.kind === 'slot'), 'stored');
  assert.ok(h.run(90, () => f.status === 'charging'), `then charges (${f.status})`);
  assert.equal(f.chargerId, 'C2', 'at the charger it was given, not the first free one');
  assert.equal(f.chargeAfterJob, false);
});

test('a charger chosen while carrying that is taken by the time the pallet is down gives way to a free one', () => {
  const h = idleFleet();
  const { f, pid } = carryingAndBoundForC2(h);
  assert.ok(h.cmd.forkliftCharge('FL-02', 'C2').ok);
  assert.ok(h.cmd.forkliftStoreAt('FL-01', freeRackSlot(h)).ok);
  assert.ok(h.run(120, () => h.s.pallets[pid]!.loc.kind === 'slot'), 'stored');
  assert.ok(h.run(90, () => f.status === 'charging'), `then charges (${f.status})`);
  assert.equal(f.chargerId, 'C1');
  assert.equal(h.s.chargers.C2!.forkliftId, 'FL-02');
  assert.equal(f.chargeAfterJob, false);
});

test('a pallet whose shipment record is gone becomes plain stock when it is racked', () => {
  const h = idleFleet();
  const L = h.L();
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const pid = h.s.slots[slotId]!.palletId!;
  const p = h.s.pallets[pid]!;
  // an inbound tag left behind by a pruned save: no shipment of that id exists any more
  p.shipmentId = 'SHP-00000';
  assert.ok(h.cmd.forkliftPickUp('FL-01', pid).ok);
  assert.ok(h.run(90, () => h.s.forklifts['FL-01']!.carried === pid), 'picked up');
  const target = freeRackSlot(h);
  assert.ok(h.cmd.forkliftStoreAt('FL-01', target).ok);
  assert.ok(h.run(120, () => p.loc.kind === 'slot'), 'stored');
  assert.deepEqual(p.loc, { kind: 'slot', slotId: target });
  assert.equal(p.shipmentId, null, 'sellable again');
});
