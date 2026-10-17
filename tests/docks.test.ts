import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fillRacks, harness, quiet } from './harness';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { CREDIT_LIMIT, SIM_SECONDS_PER_GAME_MINUTE, TRUCK } from '../src/game/config/balance';
import { createPallet } from '../src/game/entities/factories';
import { isDockedStatus, slotFree } from '../src/game/simulation/helpers';
import { truckAtRest } from '../src/game/systems/truckSystem';
import { storageRoom } from '../src/game/systems/dockSystem';
import { delayCause } from '../src/game/systems/delaySystem';
import { scheduleInbound, scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { PRODUCTS } from '../src/data/products';
import { checkInvariants } from './invariants';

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

test('with a free door, a checked-in truck is sent straight to it instead of detouring through staging', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2481']!;
  const seen = new Set<string>();
  assert.ok(
    h.run(240, () => {
      seen.add(t.status);
      return isDockedStatus(t);
    }),
    `docked (${t.status})`,
  );
  assert.ok(!seen.has('queued'), `went ${[...seen].join(' → ')}`);
  const sh = h.s.shipments[t.shipmentId]!;
  assert.equal(sh.delays.dock ?? 0, 0, 'no dock shortage was booked while doors stood free');
});

test('with the racks and staging full, a free door goes to a waiting outbound truck before another inbound one', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const inb = h.s.trucks['TRK-2481']!;
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  assert.ok(h.run(120, () => truckAtRest(inb) === 'stall' || truckAtRest(inb) === 'gate'), `inbound waiting (${inb.status})`);
  fillRacks(h);
  const L = h.L();
  for (const d of L.docks) {
    for (const sid of d.stageSlots) {
      if (!slotFree(h.s, sid)) continue;
      h.s.slots[sid]!.palletId = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid }).id;
    }
  }
  // first come first served would give the inbound truck the next door
  inb.waitStartAt = 0;
  out.waitStartAt = h.s.time;
  h.cmd.setAutopilot(true);
  h.run(5);
  assert.equal(inb.assignedDock, null, 'held back while nothing could be put away and an outbound truck waits');
  assert.ok(h.run(10, () => !!out.assignedDock), 'the outbound truck gets the door');
  assert.equal(inb.assignedDock, null);
});

test('while an outbound truck waits, an inbound one whose load would not all fit leaves the door to it', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const inb = h.s.trucks['TRK-2481']!;
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  assert.ok(h.run(120, () => truckAtRest(inb) === 'stall' || truckAtRest(inb) === 'gate'), `inbound waiting (${inb.status})`);
  fillRacks(h);
  // a little staging left, but less than the truck carries: it would unload part and then hold the door
  const L = h.L();
  let left = inb.cargo.length - 1;
  for (const d of L.docks) {
    for (const sid of d.stageSlots) {
      if (!slotFree(h.s, sid)) continue;
      if (left > 0) {
        left--;
        continue;
      }
      h.s.slots[sid]!.palletId = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid }).id;
    }
  }
  inb.waitStartAt = 0;
  out.waitStartAt = h.s.time;
  h.cmd.setAutopilot(true);
  assert.ok(h.run(10, () => !!out.assignedDock), 'the outbound truck gets a door');
  assert.equal(inb.assignedDock, null, 'held back while its load does not fit');
  // it says why, and the wait is booked to rack space, not to a dock nobody assigned
  assert.equal(inb.waitCause, 'storage');
  h.run(2);
  if (truckAtRest(inb) === 'stall') assert.match(inb.note, /Storage too full to unload/);
  assert.equal(delayCause(h.ctx(), inb), truckAtRest(inb) === 'stall' || truckAtRest(inb) === 'gate' ? 'storage' : null);
});

test('an inbound truck kept off the outbound doors for lack of room still takes an inbound-only door', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const inb = h.s.trucks['TRK-2481']!;
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  assert.ok(h.run(120, () => truckAtRest(inb) === 'stall' || truckAtRest(inb) === 'gate'));
  fillRacks(h);
  const L = h.L();
  let left = inb.cargo.length - 1;
  for (const d of L.docks) {
    for (const sid of d.stageSlots) {
      if (!slotFree(h.s, sid)) continue;
      if (left-- > 0) continue;
      h.s.slots[sid]!.palletId = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid }).id;
    }
  }
  // Dock 1 takes deliveries only; the outbound truck could never use it
  h.cmd.setDockMode('D1', 'inbound');
  for (const d of Object.values(h.s.docks)) if (d.id !== 'D1') d.status = 'offline';
  inb.waitStartAt = 0;
  h.cmd.setAutopilot(true);
  assert.ok(h.run(10, () => !!inb.assignedDock), 'Dock 1 is no use to the outbound truck, so the delivery gets it');
  assert.equal(inb.assignedDock, 'D1');
  assert.equal(out.assignedDock, null);
});

test('a delivery for the cold room at a door does not count against the general racks', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  h.s.progress.level = 3;
  h.s.economy.cash = 1e6;
  assert.ok(h.cmd.purchaseUpgrade('coldRoom').ok);
  const cold = h.s.trucks[h.s.shipments[scheduleInbound(h.ctx(), { sku: 'PEA-F', pallets: 6, etaMinutes: 1 })!]!.truckId!]!;
  const general = h.s.trucks['TRK-2481']!;
  assert.ok(h.run(300, () => truckAtRest(cold) === 'stall' || truckAtRest(cold) === 'gate'));
  const before = storageRoom(h.ctx(), general);
  const coldBefore = storageRoom(h.ctx(), cold);
  assert.ok(h.cmd.assignDock(cold.id, 'D1').ok);
  assert.equal(storageRoom(h.ctx(), general), before, 'its frozen pallets go to the cold room, not to the general racks');
  // a second general delivery at a door does count
  assert.ok(h.run(300, () => truckAtRest(general) === 'stall' || truckAtRest(general) === 'gate'));
  const other = h.s.trucks[h.s.shipments[scheduleInbound(h.ctx(), { sku: 'BX-M', pallets: 4, etaMinutes: 1 })!]!.truckId!]!;
  const roomForOther = storageRoom(h.ctx(), other);
  assert.ok(h.cmd.assignDock(general.id, 'D2').ok);
  assert.equal(storageRoom(h.ctx(), other), roomForOther - general.cargo.length);
  // and a second cold delivery counts the first one, still aboard at its door
  const cold2 = h.s.trucks[h.s.shipments[scheduleInbound(h.ctx(), { sku: 'PEA-F', pallets: 2, etaMinutes: 1 })!]!.truckId!]!;
  assert.ok(storageRoom(h.ctx(), cold2) <= coldBefore - cold.cargo.length + 1);
});

test('with every door held by an inbound truck that cannot unload, the autopilot parks one in staging for a waiting outbound truck', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  const ids = [0, 1, 2].map(() => scheduleInbound(h.ctx(), { sku: 'BX-M', pallets: 6, etaMinutes: 1 })!);
  const ins = () => ids.map((id) => h.s.trucks[h.s.shipments[id]!.truckId!]!);
  assert.ok(h.run(400, () => ins().every((t) => truckAtRest(t) === 'stall' || truckAtRest(t) === 'gate')), 'deliveries checked in');
  const docks = Object.values(h.s.docks).sort((a, b) => a.number - b.number);
  assert.ok(docks.length <= 3);
  // docked by the autopilot earlier, when there was room; storage has filled since
  ins().slice(0, docks.length).forEach((t, i) => {
    assert.ok(h.cmd.assignDock(t.id, docks[i]!.id).ok);
    t.manual = false;
  });
  fillRacks(h);
  for (const d of h.L().docks) for (const sid of d.stageSlots) if (slotFree(h.s, sid)) h.s.slots[sid]!.palletId = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid }).id;
  assert.ok(h.run(300, () => ins().slice(0, docks.length).every((t) => t.status === 'waiting' && t.waitCause === 'storage')), 'stuck at every door');
  assert.equal(out.assignedDock, null);
  h.cmd.setAutopilot(true);
  assert.ok(h.run(120, () => !!out.assignedDock), 'a door is freed for the outbound truck');
  const parked = ins().filter((t) => truckAtRest(t) === 'stall' || t.goal?.kind === 'stall');
  assert.equal(parked.length, 1, 'one inbound truck makes way');
  assert.ok(h.s.notifications.some((n) => n.title === `${parked[0]!.id} moved to staging bay ${(parked[0]!.stall ?? 0) + 1}`));
  assert.ok(h.run(600, () => isDockedStatus(out) && out.status === 'loading'), `the outbound truck loads (${out.status}: ${out.note})`);
});

/** Deliveries docked at the first doors, the racks filled but for `room` slots, staging full: run until each is stuck. */
function stuckAtDoors(h: ReturnType<typeof harness>, loads: number[], room = 0, sku = 'BX-M') {
  const ids = loads.map((pallets) => scheduleInbound(h.ctx(), { sku, pallets, etaMinutes: 1 })!);
  const ins = () => ids.map((id) => h.s.trucks[h.s.shipments[id]!.truckId!]!);
  assert.ok(h.run(400, () => ins().every((t) => truckAtRest(t) === 'stall' || truckAtRest(t) === 'gate')), 'deliveries checked in');
  const docks = Object.values(h.s.docks).sort((a, b) => a.number - b.number);
  ins().forEach((t, i) => {
    assert.ok(h.cmd.assignDock(t.id, docks[i]!.id).ok);
    t.manual = false;
  });
  const filled = fillRacks(h);
  for (const p of filled.slice(0, room)) {
    if (p.loc.kind !== 'slot') continue;
    h.s.slots[p.loc.slotId]!.palletId = null;
    delete h.s.pallets[p.id];
  }
  for (const d of h.L().docks) for (const sid of d.stageSlots) if (slotFree(h.s, sid)) h.s.slots[sid]!.palletId = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid }).id;
  assert.ok(h.run(300, () => ins().every((t) => t.status === 'waiting' && t.waitCause === 'storage')), 'stuck at every door');
  return { ids, ins };
}

test('with every door and staging bay taken by deliveries that cannot unload, the autopilot sends one away for a waiting outbound truck once the jam has lasted', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  assert.equal(Object.keys(h.s.docks).length, 3);
  // room for a few pallets only: some loads come off before storage fills up
  const { ins } = stuckAtDoors(h, [8, 4, 6], 5);
  // and every staging bay is taken
  h.s.stalls = h.s.stalls.map((id) => id ?? 'TRK-0000');
  h.run(TRUCK.jamSendAway + 5);
  // the cheapest to send away: part-unloaded first (what came off is received), then the fewest pallets left
  const order = [...ins()].sort((a, b) => Number(h.s.shipments[b.shipmentId]!.picked > 0) - Number(h.s.shipments[a.shipmentId]!.picked > 0) || a.cargo.length - b.cargo.length);
  assert.ok(h.s.shipments[order[0]!.shipmentId]!.picked > 0, 'part of a load came off');
  // a delivery the player prioritised is left alone
  assert.ok(h.cmd.prioritizeTruck(order[0]!.id).ok);
  const pick = order[1]!;
  const left = pick.cargo.length;
  const sh = h.s.shipments[pick.shipmentId]!;
  const rep = h.s.reputation;
  // the deliveries have waited longer than that already: the clock starts with the jam
  h.cmd.setAutopilot(true);
  h.run(TRUCK.jamSendAway - 2);
  assert.equal(out.assignedDock, null, 'no delivery is refused at once');
  assert.ok(ins().every((t) => !!t.assignedDock), 'all three still at their doors');
  assert.ok(h.run(30, () => !!out.assignedDock), 'a door is freed for the outbound truck');
  assert.equal(pick.status, 'leaving');
  assert.equal(ins().filter((t) => t.status === 'leaving').length, 1, 'one delivery is sent away');
  assert.ok(h.s.notifications.some((n) => n.title === `${pick.id} sent away with ${left} pallet${left === 1 ? '' : 's'}`));
  if (sh.picked > 0) {
    assert.equal(sh.status, 'delivered', 'what came off is received');
    assert.ok(sh.revenueEarned > 0 && sh.picked < sh.totalPallets);
  } else {
    assert.equal(sh.status, 'cancelled');
    assert.ok(h.s.reputation < rep);
  }
  assert.ok(h.run(600, () => isDockedStatus(out) && out.status === 'loading'), `the outbound truck loads (${out.status}: ${out.note})`);
});

test('no delivery is sent away for an outbound truck whose order is wholly short of stock', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  h.cmd.holdTruck('TRK-2489', true); // the starting outbound truck stays out of the way
  const { ids, ins } = stuckAtDoors(h, [8, 4, 6], 0, 'GLV-N');
  h.s.stalls = h.s.stalls.map((id) => id ?? 'TRK-0000');
  // what came off earlier is relabelled, so the product is out of stock
  for (const p of Object.values(h.s.pallets)) if (p.sku === 'GLV-N' && p.loc.kind === 'slot') p.sku = 'BX-M';
  const osh = h.s.shipments[scheduleOutbound(h.ctx(), { sku: 'GLV-N', pallets: 3, etaMinutes: 1 })!]!;
  const out = h.s.trucks[osh.truckId!]!;
  assert.ok(h.run(400, () => truckAtRest(out) === 'gate'), 'the outbound truck waits at the gate');
  assert.equal(osh.short, osh.totalPallets);
  h.cmd.setAutopilot(true);
  h.run(TRUCK.jamSendAway * 3);
  assert.ok(ids.every((id) => h.s.shipments[id]!.status !== 'cancelled' && h.s.shipments[id]!.status !== 'delivered'), 'nothing refused');
  assert.ok(ins().every((t) => !!t.assignedDock));
});

test('no delivery is sent away while an outbound truck holds a door that went offline under it', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  assert.ok(h.cmd.assignDock(out.id, 'D3').ok);
  assert.ok(h.run(300, () => out.status === 'loading'), 'loading at Dock 3');
  // Dock 3 goes down under it
  h.s.docks.D3!.status = 'offline';
  h.s.docks.D3!.offlineUntil = h.s.time + 3000;
  const { ids, ins } = stuckAtDoors(h, [8, 6], 0);
  assert.equal(h.s.docks.D3!.truckId, out.id);
  // and another order's truck waits at the gate with every bay taken
  h.s.stalls = h.s.stalls.map((id) => id ?? 'TRK-0000');
  const next = h.s.trucks[h.s.shipments[scheduleOutbound(h.ctx(), { sku: 'BX-M', pallets: 2, etaMinutes: 1 })!]!.truckId!]!;
  assert.ok(h.run(400, () => truckAtRest(next) === 'gate'), 'the next outbound truck waits at the gate');
  h.cmd.setAutopilot(true);
  h.run(TRUCK.jamSendAway * 3);
  assert.ok(ids.every((id) => h.s.shipments[id]!.status !== 'cancelled' && h.s.shipments[id]!.status !== 'delivered'), 'nothing refused');
  assert.ok(ins().every((t) => !!t.assignedDock));
});

test('a delivery held back for rack space stops saying so once no outbound truck waits and its load fits', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const inb = h.s.trucks['TRK-2481']!;
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  assert.ok(h.run(120, () => truckAtRest(inb) === 'stall' || truckAtRest(inb) === 'gate'));
  const filled = fillRacks(h);
  const L = h.L();
  let left = inb.cargo.length - 1;
  for (const d of L.docks) {
    for (const sid of d.stageSlots) {
      if (!slotFree(h.s, sid)) continue;
      if (left-- > 0) continue;
      h.s.slots[sid]!.palletId = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid }).id;
    }
  }
  inb.waitStartAt = 0;
  out.waitStartAt = h.s.time;
  h.cmd.setAutopilot(true);
  assert.ok(h.run(10, () => !!out.assignedDock));
  assert.equal(inb.waitCause, 'storage');
  // the other doors go down and the racks empty: no door to give it, but storage is no longer why it waits
  for (const d of Object.values(h.s.docks)) if (!d.truckId) d.status = 'offline';
  for (const p of filled) {
    if (p.loc.kind !== 'slot') continue;
    h.s.slots[p.loc.slotId]!.palletId = null;
    delete h.s.pallets[p.id];
  }
  h.run(2);
  assert.equal(inb.assignedDock, null);
  assert.equal(inb.waitCause, null);
  assert.doesNotMatch(inb.note, /Storage too full/);
});

test('an inbound truck whose cargo goes to the cold room is not held back from a door while only the general racks are full', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  h.s.progress.level = 3;
  assert.ok(h.cmd.purchaseUpgrade('coldRoom').ok);
  h.cmd.holdTruck('TRK-2481', true); // the general-goods delivery stays out of the way
  const id = scheduleInbound(h.ctx(), { sku: 'PEA-F', pallets: 4, etaMinutes: 1 })!;
  const sh = h.s.shipments[id]!;
  const inb = () => h.s.trucks[sh.truckId!]!;
  const out = h.s.trucks['TRK-2489']!; // outbound, waiting in staging from the start
  assert.ok(h.run(300, () => truckAtRest(inb()) === 'stall' || truckAtRest(inb()) === 'gate'), `frozen goods waiting (${inb().status})`);
  fillRacks(h);
  const L = h.L();
  for (const d of L.docks) {
    for (const sid of d.stageSlots) {
      if (!slotFree(h.s, sid)) continue;
      h.s.slots[sid]!.palletId = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: sid }).id;
    }
  }
  // one door to be had, and the inbound truck has waited longest
  const open = Object.values(h.s.docks).filter((d) => !d.truckId && d.status === 'available');
  for (const d of open.slice(1)) d.status = 'offline';
  inb().waitStartAt = 0;
  out.waitStartAt = h.s.time;
  h.cmd.setAutopilot(true);
  assert.ok(h.run(10, () => !!inb().assignedDock), `the cold room has room for it, so the door is its (${inb().status})`);
  assert.equal(out.assignedDock, null, 'the outbound truck waits its turn');
});

test('an outbound truck waiting at the only loading door for stock it cannot have yet gives the door up to a truck that is ready to load', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  // the unit's doors: Dock 1 loads orders, the other (the conveyor door) takes deliveries only
  for (const d of Object.values(s.docks)) d.mode = d.id === 'D1' ? 'outbound' : 'inbound';
  const inRacks = (sku: string) => Object.values(s.pallets).filter((p) => p.sku === sku && p.loc.kind === 'slot' && h.L().slots[p.loc.slotId]?.kind === 'rack').length;
  // an order for a product the racks hold none of: its truck docks and waits for stock, with a long leave-by
  const none = PRODUCTS.find((p) => p.storage !== 'cold' && inRacks(p.sku) === 0)!;
  const shortId = scheduleOutbound(h.ctx(), { sku: none.sku, pallets: 3, etaMinutes: 2, allowanceMinutes: 240 })!;
  const short = s.trucks[s.shipments[shortId]!.truckId!]!;
  assert.ok(h.run(30 * SIM_SECONDS_PER_GAME_MINUTE, () => short.assignedDock === 'D1' && short.status === 'waiting' && short.waitCause === 'stock'), `at the door waiting for stock (${short.status}: ${short.note})`);
  // an order for a product in stock: picked ahead of its truck, which then finds the door taken
  const stocked = PRODUCTS.find((p) => inRacks(p.sku) >= 2)!;
  const readyId = scheduleOutbound(h.ctx(), { sku: stocked.sku, pallets: 2, etaMinutes: 25 })!;
  const ready = s.trucks[s.shipments[readyId]!.truckId!]!;
  assert.ok(h.run(45 * SIM_SECONDS_PER_GAME_MINUTE, () => ready.checkedIn && s.shipments[readyId]!.picked === 2), `picked and checked in (${ready.status}: ${ready.note}, picked ${s.shipments[readyId]!.picked})`);
  // the stock-out truck makes way: a staging bay for it, Dock 1 for the ready one
  assert.ok(h.run(10 * SIM_SECONDS_PER_GAME_MINUTE, () => ready.assignedDock === 'D1'), `the ready truck gets the door (${ready.status}: ${ready.note}; ${short.id} ${short.status}: ${short.note})`);
  assert.ok(short.goal?.kind === 'stall' || truckAtRest(short) === 'stall', `${short.id} in a staging bay (${short.status}: ${short.note})`);
  assert.ok(s.notifications.some((n) => n.title === `${short.id} moved to staging bay ${(short.stall ?? 0) + 1}`), 'the player is told');
  assert.ok(h.run(30 * SIM_SECONDS_PER_GAME_MINUTE, () => s.shipments[readyId]!.loaded === 2 && ready.assignedDock === null), `the ready truck loads and leaves (${ready.status}: ${ready.note})`);
  // with the door free again and nobody ready waiting, the stock-out truck gets it back to wait for its stock
  assert.ok(h.run(15 * SIM_SECONDS_PER_GAME_MINUTE, () => short.assignedDock === 'D1'), `the door back (${short.status}: ${short.note})`);
  assert.deepEqual(checkInvariants(s), []);
});
