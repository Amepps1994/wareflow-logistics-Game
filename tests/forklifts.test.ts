import { test } from 'node:test';
import assert from 'node:assert/strict';
import { autoResolve, harness, quiet } from './harness';
import { createPallet, createTask } from '../src/game/entities/factories';
import { HOLD_NEAR, canHoldHere, currentNode, forkliftAvailable, holdSpot, moveOnSpot } from '../src/game/systems/taskSystem';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { nextRandom } from '../src/game/simulation/rng';
import { trafficTrace } from '../src/game/systems/forkliftSystem';
import { bodiesOverlap, inAnyBox } from '../src/game/systems/junctions';
import { mouths } from '../src/game/pathfinding/navGraph';
import { BUILDING, HEADINGS, INTERIOR, dockX, getLayout } from '../src/game/layout/siteLayout';
import { FORKLIFT, SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { driverOf } from '../src/game/systems/staffSystem';
import { forkliftActivity } from '../src/game/ui-model/describe';
import type { Forklift } from '../src/types/game';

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

test('a forklift on its way to a charger reads as heading there, then charging, then parked there once charged', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  f.battery = h.s.settings.chargeThreshold - 5;
  assert.ok(h.run(10, () => !!f.chargerId), 'sets off for a charger');
  const c = f.chargerId!;
  // the charger is booked as it sets off: it used to read "Parked at charger C1" all the way there
  assert.equal(forkliftActivity(h.s, f, L), `Heading to charger ${c}`);
  assert.ok(h.run(60, () => f.status === 'charging'), `plugged in (${f.status})`);
  assert.equal(forkliftActivity(h.s, f, L), `Charging at ${c}`);
  f.battery = FORKLIFT.chargeTarget - 0.1;
  // the tick the charge ends its finished steps are still listed (cleared on the next): it is parked there already
  assert.ok(h.run(10, () => f.steps.length > 0 && f.stepIndex >= f.steps.length), 'charged');
  assert.equal(forkliftActivity(h.s, f, L), `Parked at charger ${c}`);
  assert.ok(h.run(10, () => !f.steps.length), 'steps cleared');
  assert.equal(forkliftActivity(h.s, f, L), `Parked at charger ${c}`);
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

test('a pallet picked up with no order after it is put away by the forklift itself, and the player is told where', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId)!;
  const pid = h.s.slots[slotId]!.palletId!;
  assert.ok(h.cmd.forkliftPickUp('FL-01', pid).ok);
  assert.ok(h.run(90, () => h.s.pallets[pid]!.loc.kind === 'forklift'), 'picked up');
  assert.ok(h.run(120, () => !!h.s.tasks[f.taskId ?? '']?.destSlot), 'gives up waiting for orders');
  const dest = h.s.tasks[f.taskId!]!.destSlot!;
  // it used to put the pallet away without a word
  const note = h.s.notifications.find((n) => n.title === `FL-01 is putting ${pid} away`);
  assert.ok(note, 'the player is told');
  assert.match(note.body, /^No order came for it in \d+ min, so it is (storing it at|returning it to) /);
  assert.ok(note.body.includes(L.slots[dest]!.label), note.body);
  assert.ok(h.run(120, () => !f.taskId), 'stored');
  assert.deepEqual(h.s.pallets[pid]!.loc, { kind: 'slot', slotId: dest });
  assert.equal(f.manual, false, 'and back on automatic work');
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

/** A pallet in a rack slot of the given aisle (one is put there if none is). */
function palletInAisle(h: ReturnType<typeof harness>, zone: string): string {
  const L = h.L();
  const inAisle = (id: string) => L.nodes[L.slots[id]!.node]!.zone === zone && L.slots[id]!.zone === 'general';
  const stored = L.rackSlotIds.find((id) => inAisle(id) && h.s.slots[id]!.palletId);
  if (stored) return h.s.slots[stored]!.palletId!;
  const slotId = L.rackSlotIds.find((id) => inAisle(id) && !h.s.slots[id]!.reservedBy)!;
  const p = createPallet(h.s, 'BX-M', { kind: 'slot', slotId });
  h.s.slots[slotId]!.palletId = p.id;
  return p.id;
}

test('“Drive to Dock 2” takes the forklift to the cross aisle by the dock lane, clear of the junctions, and it holds there until resumed', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const r = h.cmd.forkliftMoveTo('FL-01', dockX('D2'), BUILDING.z1 - 2.5);
  assert.ok(r.ok, r.message);
  assert.match(r.message, /the cross aisle by Dock 2: it waits there, out of the lane, until you resume automatic work\. It gives way to traffic, and goes back to automatic work if it would have to move far\./);
  assert.ok(h.run(120, () => !f.steps.length), 'arrived');
  // it used to stop at the junction node, in the lane mouth, 7 to 10 m short of the dock
  assert.ok(Math.abs(f.z - INTERIOR.crossZ) < 1.3 && !inAnyBox(L, f), `on the cross aisle, clear of every junction (${f.x.toFixed(1)}, ${f.z.toFixed(1)})`);
  assert.ok(Math.abs(f.x - dockX('D2')) < 4, `beside the dock lane (x ${f.x.toFixed(1)})`);
  assert.equal(f.manual, true, 'still under the player’s orders');
  assert.equal(forkliftActivity(h.s, f, L), 'Holding position');
  assert.equal(forkliftAvailable(h.s, f), false, 'dispatch passes it by');
  const at = { x: f.x, z: f.z };
  h.run(120);
  // and it used to drive off to park about 2 s after it got there
  assert.ok(Math.hypot(f.x - at.x, f.z - at.z) < 0.05 && !f.parkedAt && f.manual, 'still holding position, not parked');
  assert.ok(h.cmd.forkliftResume('FL-01').ok);
  assert.ok(h.run(60, () => !!f.parkedAt && !f.steps.length), 'parks once it is back on automatic work');
});

test('a forklift’s status changes with an order at once, also while the game is paused', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const g = h.s.forklifts['FL-02']!;
  assert.ok(h.cmd.forkliftCharge('FL-02').ok);
  assert.ok(h.run(120, () => g.status === 'charging'), `FL-02 charging (${g.status})`);
  // FL-01 on an automatic job, lifting a pallet
  const slotId = L.rackSlotIds.find((id) => h.s.slots[id]!.palletId && L.slots[id]!.group === 4)!;
  const dest = L.docks[2]!.stageSlots[0]!;
  createTask(h.s, 'move', { kind: 'slot', slotId }, { kind: 'slot', slotId: dest }, { palletId: h.s.slots[slotId]!.palletId!, destSlot: dest, priority: 60 });
  assert.ok(h.run(120, () => f.status === 'pickingUp'), `FL-01 picking up (${f.status})`);
  // paused: no tick runs between the orders and the panel; the chips used to keep "Charging" and "Picking up"
  for (const x of [f, g]) {
    assert.ok(h.cmd.forkliftMoveTo(x.id, dockX('D3'), BUILDING.z1 - 2.5).ok);
    assert.equal(forkliftActivity(h.s, x, L), 'Repositioning');
    assert.equal(x.status, 'moving', `${x.id}'s chip`);
  }
  assert.ok(h.cmd.forkliftResume('FL-01').ok);
  assert.equal(f.status, 'idle');
  assert.ok(h.cmd.forkliftCharge('FL-01').ok);
  assert.equal(f.status, 'moving');
});

test('a drive order says “by” a dock only when no other lane’s mouth lies between where it waits and that dock', () => {
  const base = createInitialState({ tutorial: false, seed: 1 });
  const sim = new Simulation(createSiteState('regional', { seed: 1, time: 0, tick: 0, day: 1, cash: 200000, reputation: 80, progress: { ...base.progress, level: 4 } }));
  const cmd = createCommands(sim);
  const f = sim.state.forklifts['FL-01']!;
  assert.ok(f.parkedAt, 'from its parking bay');
  // from the bays, the nearest place to wait for Dock 3 is on the far side of aisle 3, beside Dock 2
  const L = getLayout(sim.state);
  const a3 = mouths(L).find((m) => m.zone === 'aisle:A3')!;
  assert.ok(holdSpot(L, f, dockX('D3'))!.x < a3.x - FORKLIFT.mouthHalf, 'the premise');
  const d3 = cmd.forkliftMoveTo('FL-01', dockX('D3'), BUILDING.z1 - 2.5);
  assert.match(d3.message, /the nearest clear spot on the cross aisle to Dock 3/);
  assert.ok(cmd.forkliftResume('FL-01').ok);
  assert.match(cmd.forkliftMoveTo('FL-01', dockX('D4'), BUILDING.z1 - 2.5).message, /the cross aisle by Dock 4/);
});

test('a forklift holding position pulls forward out of the way of one held up behind it, and holds on there', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const g = h.s.forklifts['FL-02']!;
  assert.ok(h.cmd.forkliftMoveTo('FL-01', dockX('D2'), BUILDING.z1 - 2.5).ok);
  assert.ok(h.run(120, () => !f.steps.length), 'holding by Dock 2');
  const x0 = f.x;
  const ghosts: string[] = [];
  trafficTrace.ghost = (a, b, why) => ghosts.push(`${a.id} through ${b.id}: ${why}`);
  try {
    // FL-02 comes along the cross aisle behind it, for a pallet in the aisle just past it
    const pid = palletInAisle(h, 'aisle:A2');
    assert.ok(h.cmd.forkliftPickUp('FL-02', pid).ok);
    assert.ok(h.run(150, () => g.carried === pid), 'FL-02 got by and picked the pallet up');
    h.run(20);
  } finally {
    trafficTrace.ghost = null;
  }
  assert.ok(Math.abs(f.x - x0) > 1, `FL-01 moved up (from ${x0.toFixed(1)} to ${f.x.toFixed(1)})`);
  assert.ok(f.manual && !f.steps.length && !f.parkedAt, 'and holds position there');
  assert.ok(Math.abs(f.z - INTERIOR.crossZ) < 1.3 && !inAnyBox(L, f), 'clear of every junction');
  assert.deepEqual(ghosts, []);
});

test('a forklift holding position whose battery runs low leaves to charge, and is back on automatic work', () => {
  const h = idleFleet();
  const f = h.s.forklifts['FL-01']!;
  assert.ok(h.cmd.forkliftMoveTo('FL-01', -14, INTERIOR.crossZ).ok);
  assert.ok(h.run(120, () => !f.steps.length), 'arrived');
  h.run(10);
  assert.ok(f.manual && !f.chargerId && !f.steps.length, 'holding position');
  f.battery = h.s.settings.chargeThreshold - 1;
  assert.ok(h.run(10, () => !!f.chargerId), 'heads for a charger');
  assert.equal(f.manual, false, 'the hold is over');
  assert.ok(h.s.notifications.some((n) => n.title === 'FL-01 left its position to charge'), 'and the player is told why it left');
  assert.ok(h.run(240, () => f.status === 'charging'), `charges (${f.status})`);
  // sent off with a low battery and a charger free: it would turn straight back to charge, so the order is refused
  const g = h.s.forklifts['FL-02']!;
  g.battery = h.s.settings.chargeThreshold - 1;
  const refused = h.cmd.forkliftMoveTo('FL-02', -14, INTERIOR.crossZ);
  assert.ok(!refused.ok && !g.manual, 'refused');
  assert.match(refused.message, /battery is low \(\d+%\), so it would go straight back to charge/);
  // with every charger taken it goes, and the order says it leaves to charge once one is free
  for (const c of Object.values(h.s.chargers)) c.forkliftId ??= 'FL-09';
  assert.match(h.cmd.forkliftMoveTo('FL-02', -14, INTERIOR.crossZ).message, /battery is low \(\d+%\), so it leaves to charge once a charger is free/);
});

test('a forklift holding position where it cannot pull forward gives up the hold rather than shut in the one behind it', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const g = h.s.forklifts['FL-02']!;
  // sent to Dock 2 and moved up out of the way since: facing west past the dock, as far west as a forklift can stand
  // clear of the lane mouths, with nowhere further to pull forward to
  Object.assign(f, { x: -33.05, z: INTERIOR.crossZ - FORKLIFT.laneOffset, heading: HEADINGS.west, parked: 0, parkedAt: null, manual: true, holdX: dockX('D2'), steps: [], stepIndex: 0, stepProgress: 0 });
  assert.ok(canHoldHere(L, f) && !moveOnSpot(L, f.x, -1), 'the premise');
  // a drive order from the east never leaves it there: it would wait short of Dock 2, with room to pull forward
  const spot = holdSpot(L, { ...g, x: -12, z: INTERIOR.crossZ - FORKLIFT.laneOffset, heading: HEADINGS.west, parked: 0 }, f.x);
  assert.ok(spot && spot.dir === -1 && spot.x > -30, `it would wait elsewhere (${spot?.x.toFixed(2)})`);
  h.run(5);
  assert.ok(f.manual && Math.abs(f.x + 33.05) < 0.01, 'holding');
  // FL-02 comes along behind it, for a pallet in the aisle beyond it
  const pid = palletInAisle(h, 'aisle:A1');
  assert.ok(h.cmd.forkliftPickUp('FL-02', pid).ok);
  assert.ok(h.run(60, () => !f.manual), 'gives up the hold');
  assert.ok(h.s.notifications.some((n) => n.title === 'FL-01 gave up its position'), 'and the player is told why');
  assert.ok(h.run(150, () => g.carried === pid), 'FL-02 gets by');
});

test('a forklift holding position that would have to pull forward a long way from where it was sent gives up the hold instead', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const g = h.s.forklifts['FL-02']!;
  // sent to Dock 2 from the west: facing east just past the dock lane, where the next clear spot ahead lies beyond
  // the mouths of aisle 3 and Dock 3
  Object.assign(f, { x: -27.8, z: INTERIOR.crossZ + FORKLIFT.laneOffset, heading: HEADINGS.east, parked: 0, parkedAt: null, manual: true, holdX: dockX('D2'), steps: [], stepIndex: 0, stepProgress: 0 });
  assert.ok(canHoldHere(L, f) && Math.abs(moveOnSpot(L, f.x, 1)!.x - dockX('D2')) > HOLD_NEAR, 'the premise');
  const ghosts: string[] = [];
  trafficTrace.ghost = (a, b, why) => ghosts.push(`${a.id} through ${b.id}: ${why}`);
  try {
    // FL-02 comes along behind it, for a pallet in the aisle past it
    Object.assign(g, { x: -34, z: INTERIOR.crossZ + FORKLIFT.laneOffset, heading: HEADINGS.east, parked: 0, parkedAt: null, steps: [], stepIndex: 0, stepProgress: 0 });
    const pid = palletInAisle(h, 'aisle:A3');
    assert.ok(h.cmd.forkliftPickUp('FL-02', pid).ok);
    assert.ok(h.run(150, () => g.carried === pid), 'FL-02 gets by');
  } finally {
    trafficTrace.ghost = null;
  }
  // it used to hold on wherever traffic pushed it, 15 to 25 m off by the end of a busy hour
  assert.equal(f.manual, false, 'the hold is over');
  const note = h.s.notifications.find((n) => n.title === 'FL-01 gave up its position');
  assert.match(note?.body ?? '', /pull forward a long way from where you sent it/);
  assert.deepEqual(ghosts, []);
});

test('a drive order cut short by a breakdown is over, but a forklift already holding position holds on through one', () => {
  for (const arrived of [false, true]) {
    const h = idleFleet();
    assert.ok(h.cmd.forkliftMoveTo('FL-01', -16, INTERIOR.crossZ).ok);
    assert.ok(h.cmd.forkliftMoveTo('FL-02', -6, INTERIOR.crossZ).ok);
    const all = Object.values(h.s.forklifts);
    if (arrived) assert.ok(h.run(120, () => all.every((x) => !x.steps.length)), 'both holding');
    else h.run(1);
    const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
    const f = h.s.forklifts[ev.data.forkliftId!]!;
    const at = { x: f.x, z: f.z };
    // the card says when the order is over (it used to end without a word)
    assert.equal(/Its drive order is cancelled/.test(ev.message), !arrived, ev.message);
    h.cmd.resolveEvent(ev.id, 'repair');
    assert.ok(h.run(30, () => f.status !== 'broken'), 'repaired');
    if (arrived) {
      h.run(30);
      assert.ok(f.manual && Math.hypot(f.x - at.x, f.z - at.z) < 0.05, 'holds on where it was');
    } else {
      assert.equal(f.manual, false, 'back on automatic work');
      assert.ok(h.run(90, () => !!f.parkedAt && !f.steps.length), 'parks like any idle forklift');
    }
  }
});

for (const [into, choice] of [[0.5, 'repair'], [1.5, 'wait']] as const) {
  test(`a forklift holding position that breaks down as it pulls forward out of the way keeps its hold (${choice})`, () => {
    const h = idleFleet();
    const L = h.L();
    const f = h.s.forklifts['FL-01']!;
    assert.ok(h.cmd.forkliftMoveTo('FL-01', dockX('D2'), BUILDING.z1 - 2.5).ok);
    assert.ok(h.run(120, () => !f.steps.length), 'holding by Dock 2');
    // FL-02 comes along the cross aisle behind it, for a pallet in the aisle just past it
    assert.ok(h.cmd.forkliftPickUp('FL-02', palletInAisle(h, 'aisle:A2')).ok);
    assert.ok(h.run(150, () => f.steps.length > 0), 'FL-01 pulls forward');
    h.run(into);
    // the breakdown lands on FL-01 (the first of the two it picks from)
    for (let k = 0; k < 16; k++) {
      const rng = h.s.rng;
      if (nextRandom(h.s) < 0.5) {
        h.s.rng = rng;
        break;
      }
    }
    const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
    assert.equal(ev.data.forkliftId, 'FL-01', 'the premise');
    assert.ok(!canHoldHere(L, f), `stopped part way, where it may not wait (${f.x.toFixed(1)})`);
    // it used to drop the hold without a word, and drive off to park once repaired
    assert.ok(f.manual && f.holdX === dockX('D2'), 'still under the player’s orders');
    assert.doesNotMatch(ev.message, /drive order is cancelled/);
    h.cmd.resolveEvent(ev.id, choice);
    assert.ok(h.run(120, () => f.status !== 'broken'), 'repaired');
    // then on to a place it may wait near Dock 2: out of FL-02's way if that one still waits, else the nearest
    assert.ok(h.run(60, () => !f.steps.length && canHoldHere(L, f)), 'holding position again');
    assert.ok(f.manual && f.holdX === dockX('D2') && !f.parkedAt, `holding by Dock 2 (${f.x.toFixed(1)}, ${f.z.toFixed(1)})`);
    assert.ok(!inAnyBox(L, f) && Math.abs(f.x - dockX('D2')) <= HOLD_NEAR, 'clear of every junction, near where it was sent');
  });
}

for (const [label, x, z] of [['Dock 2', dockX('D2'), BUILDING.z1 - 2.5], ['Dock 3', dockX('D3'), BUILDING.z1 - 2.5], ['the floor at x -16', -16, INTERIOR.crossZ]] as const) {
  test(`two forklifts sent to ${label} both hold position, apart and clear of every junction`, () => {
    const h = idleFleet();
    const L = h.L();
    const a = h.s.forklifts['FL-01']!;
    const b = h.s.forklifts['FL-02']!;
    assert.ok(h.run(60, () => !!a.parkedAt && !!b.parkedAt && !a.steps.length && !b.steps.length), 'both parked');
    assert.ok(h.cmd.forkliftMoveTo('FL-01', x, z).ok);
    assert.ok(h.cmd.forkliftMoveTo('FL-02', x, z).ok);
    h.run(120);
    // the second used to pull up behind the first, which made way for it until it gave up its hold, or stood in a junction
    for (const f of [a, b]) {
      assert.ok(f.manual && f.holdX === x && !f.steps.length, `${f.id} holding position (at ${f.x.toFixed(1)})`);
      assert.ok(!inAnyBox(L, f), `${f.id} clear of every junction (at ${f.x.toFixed(2)})`);
    }
    assert.ok(Math.abs(a.x - b.x) >= FORKLIFT.bodyFront + FORKLIFT.bodyRear || Math.abs(a.z - b.z) > 1, `apart (${a.x.toFixed(1)}, ${b.x.toFixed(1)})`);
    assert.ok(Math.abs(a.x - x) <= HOLD_NEAR, `the first holds where it was sent (${a.x.toFixed(1)})`);
    assert.deepEqual(h.s.notifications.filter((n) => /gave up/.test(n.title)).map((n) => n.title), []);
  });
}

test('a forklift sent to where a broken-down forklift stands holds position next to it', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const g = h.s.forklifts['FL-02']!;
  // FL-02 broke down on the cross aisle, on the spot FL-01 is sent to
  Object.assign(g, { x: -16, z: INTERIOR.crossZ - FORKLIFT.laneOffset, heading: HEADINGS.west, parked: 0, parkedAt: null, steps: [], stepIndex: 0, stepProgress: 0, brokenUntil: h.s.time + 1000 });
  assert.ok(h.cmd.forkliftMoveTo('FL-01', -16, INTERIOR.crossZ).ok);
  assert.ok(h.run(120, () => !f.steps.length), 'arrived');
  assert.ok(f.manual && canHoldHere(L, f) && !bodiesOverlap(f, g), `holding beside it (${f.x.toFixed(1)}, ${f.z.toFixed(1)})`);
});

for (const x of [-11, -15]) {
  test(`a forklift sent to x ${x}, between two broken-down forklifts, gets there and holds position`, () => {
    const h = idleFleet();
    h.cmd.purchaseUpgrade('buyForklift');
    const L = h.L();
    assert.ok(h.run(60, () => Object.values(h.s.forklifts).every((o) => o.parkedAt && !o.steps.length)), 'all parked');
    const f = Object.values(h.s.forklifts).find((o) => o.parkedAt === 'P:-7.6')!;
    assert.ok(f, 'the premise: one parked in the bay at -7.6');
    // the other two broke down in the westbound lane, one just across the way out of the bays
    const others = Object.values(h.s.forklifts).filter((o) => o !== f);
    for (const [o, bx] of [[others[0]!, -15], [others[1]!, -11.2]] as const) {
      Object.assign(o, { x: bx, z: INTERIOR.crossZ - FORKLIFT.laneOffset, heading: HEADINGS.west, parked: 0, parkedAt: null, steps: [], stepIndex: 0, stepProgress: 0, brokenUntil: h.s.time + 1000 });
    }
    assert.ok(h.cmd.forkliftMoveTo(f.id, x, INTERIOR.crossZ).ok);
    // it used to pick a new spot over and over: the same one each time, or each of two by turns
    assert.ok(h.run(120, () => !f.steps.length), `arrived (at ${f.x.toFixed(1)}, ${f.z.toFixed(1)})`);
    assert.ok(f.manual && canHoldHere(L, f), `holding position (at ${f.x.toFixed(1)}, ${f.z.toFixed(1)})`);
  });
}

for (const [from, dx] of [['west', -1.0], ['east', 0.5]] as const) {
  test(`a forklift holding position across a parking bay (arriving from the ${from}) lets the forklift parked there out`, () => {
    const h = idleFleet();
    const L = h.L();
    const f = h.s.forklifts['FL-01']!;
    const g = h.s.forklifts['FL-02']!;
    assert.ok(h.run(60, () => !!f.parkedAt && !!g.parkedAt && !f.steps.length && !g.steps.length), 'both parked');
    const bx = Number(g.parkedAt!.slice(2));
    assert.ok(h.cmd.forkliftMoveTo('FL-01', from === 'east' ? -0.5 : -18, INTERIOR.crossZ).ok);
    assert.ok(h.run(120, () => !f.steps.length));
    assert.ok(h.cmd.forkliftMoveTo('FL-01', bx + dx, INTERIOR.crossZ).ok);
    assert.ok(h.run(120, () => !f.steps.length));
    assert.equal(Math.sign(Math.cos(f.heading)), from === 'west' ? 1 : -1, 'the premise');
    const sid = L.rackSlotIds.find((id) => L.nodes[L.slots[id]!.node]!.zone === 'aisle:A1' && L.slots[id]!.zone === 'general' && !h.s.slots[id]!.palletId)!;
    const p = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid });
    h.s.slots[sid]!.palletId = p.id;
    assert.ok(h.cmd.forkliftPickUp('FL-02', p.id).ok);
    let overlap = 0;
    const t0 = h.s.time;
    let out = -1;
    h.run(60, () => {
      if (bodiesOverlap(f, g)) overlap += TICK;
      if (out < 0 && g.parked <= 0.01) out = h.s.time - t0;
      return out >= 0;
    });
    // it used to move up only for one coming along behind it: one backing out beside it waited 12 s, then backed into it
    assert.ok(out >= 0 && out < 7, `out of its bay after ${out.toFixed(1)} s`);
    assert.ok(overlap < 0.05, `bodies overlapped ${overlap.toFixed(1)} s`);
    assert.ok(f.manual && f.holdX !== null, 'still holding position');
  });
}

test('at the shift change a forklift holding position is handed over where it stands; with no relief coming its driver parks it', () => {
  const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;
  const at = (hh: number, m = 0) => (hh - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE; // a new game starts at 08:00
  for (const relief of [true, false]) {
    const h = harness();
    quiet(h.s);
    h.run(at(13, 40));
    if (!relief) {
      assert.ok(h.cmd.setAutoCrew(false).ok);
      assert.ok(h.cmd.setStaffCount('evening', 'operator', 0).ok);
    }
    const f = h.s.forklifts['FL-01']!;
    assert.ok(h.run(120, () => !f.taskId && !f.carried), 'free for orders');
    assert.ok(h.cmd.forkliftMoveTo('FL-01', dockX('D2'), BUILDING.z1 - 2.5).ok);
    assert.ok(h.run(120, () => !f.steps.length), 'holding by Dock 2');
    const spot = { x: f.x, z: f.z };
    h.run(at(14, 30) - h.s.time);
    const d = driverOf(h.s, f);
    if (relief) {
      assert.equal(d?.shift, 'evening', 'the evening crew took it over');
      assert.ok(f.manual && Math.hypot(f.x - spot.x, f.z - spot.z) < 0.05, 'and it holds on where it was');
    } else {
      // left empty on the cross aisle it could not make way for anyone
      assert.equal(d, null, 'its driver went home');
      assert.ok(!f.manual && !!f.parkedAt && !f.steps.length, `parked first (${f.x.toFixed(1)}, ${f.z.toFixed(1)})`);
      assert.ok(h.s.notifications.some((n) => n.title === 'FL-01 parked at the shift change'), 'and the player is told why');
    }
  }
});

test('a forklift on its way to hold position carries on after a save and load; a save from before holding position loads without one', () => {
  const h = idleFleet();
  assert.ok(h.cmd.forkliftMoveTo('FL-01', dockX('D2'), BUILDING.z1 - 2.5).ok);
  h.run(3);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  const copy = new Simulation(restoreSave(file)!.state);
  const f = copy.state.forklifts['FL-01']!;
  assert.equal(f.holdX, dockX('D2'), 'it remembers where it was sent');
  for (let i = 0; i < 120 / TICK && f.steps.length; i++) copy.tick();
  assert.ok(f.manual && canHoldHere(getLayout(copy.state), f) && !f.parkedAt, `holding by Dock 2 (${f.x.toFixed(1)}, ${f.z.toFixed(1)})`);
  // older saves have no such field: nobody is holding position in them
  for (const g of Object.values<Record<string, unknown>>(file.state.forklifts)) delete g.holdX;
  const old = restoreSave(file)!.state;
  assert.ok(Object.values(old.forklifts).every((g) => g.holdX === null));
});

test('wherever a forklift is sent, on any site, it waits on the cross aisle clear of every junction, with room to pull forward', () => {
  const h = harness();
  const base = h.s.forklifts['FL-01']!;
  const layouts = ['southfield', 'riverside', 'eastport', 'regional'].map((siteId) => getLayout({ siteId, upgrades: {} }));
  layouts.push(getLayout({ siteId: 'southfield', upgrades: { extraDock: 2, expandedStorage: 3, coldRoom: 1, fastCharger: 1 } }));
  for (const L of layouts) {
    const park = L.parkSpots[0]!;
    const door = L.nodes[L.docks[0]!.doorNode]!;
    // setting off from a parking bay, from a dock door, and along either lane of the cross aisle
    const starts: Partial<Forklift>[] = [
      { x: park.x, z: park.z, heading: HEADINGS.north, parked: Math.abs(INTERIOR.crossZ - park.z) },
      { x: door.x, z: door.z, heading: HEADINGS.north, parked: 0 },
      { x: -20, z: INTERIOR.crossZ + FORKLIFT.laneOffset, heading: HEADINGS.east, parked: 0 },
      { x: -20, z: INTERIOR.crossZ - FORKLIFT.laneOffset, heading: HEADINGS.west, parked: 0 },
    ];
    for (const start of starts) {
      for (let x = BUILDING.x0; x <= BUILDING.x1; x += 0.5) {
        const f: Forklift = { ...base, ...start };
        const spot = holdSpot(L, f, x);
        assert.ok(spot, `somewhere to wait for x=${x}`);
        // where it pulls up (up to 4 cm short), facing the way it came
        const at: Forklift = { ...f, x: spot.x - spot.dir * 0.04, z: INTERIOR.crossZ + spot.dir * FORKLIFT.laneOffset, heading: spot.dir > 0 ? HEADINGS.east : HEADINGS.west, parked: 0 };
        assert.ok(!inAnyBox(L, at) && canHoldHere(L, at), `x=${x} from (${start.x}, ${start.z}): it waits at ${spot.x.toFixed(2)}, clear of every junction`);
        const on = moveOnSpot(L, spot.x, spot.dir);
        assert.ok(on, `x=${x}: room to pull forward from ${spot.x.toFixed(2)}`);
        // and where it pulls forward to it stands clear of the junctions too (it used to keep one with its tail)
        assert.ok(!inAnyBox(L, { ...at, x: on.x - spot.dir * 0.04 }), `x=${x}: it pulls forward from ${spot.x.toFixed(2)} to ${on.x.toFixed(2)}, clear of every junction`);
      }
    }
  }
});
