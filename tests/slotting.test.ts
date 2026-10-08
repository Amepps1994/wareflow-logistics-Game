import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { SLOTTING } from '../src/game/config/balance';
import { slotCosts } from '../src/game/layout/slotCost';
import { findStorageSlot, stockOnHand } from '../src/game/simulation/helpers';
import { createPallet } from '../src/game/entities/factories';
import { cancelTask } from '../src/game/systems/taskSystem';
import { chooseStorageSlot, classZones, demandClasses, findReslot, neighbours, travelPerMove } from '../src/game/systems/slottingSystem';
import { makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { DEFAULT_SETTINGS } from '../src/game/save/saveSystem';

/** No trucks, orders or jobs; forklifts parked; stock stays in the racks. */
function idleWarehouse(h: Harness): void {
  const s = h.s;
  quiet(s);
  for (const t of Object.values(s.trucks)) {
    for (const pid of t.cargo) delete s.pallets[pid];
    delete s.trucks[t.id];
  }
  for (const task of Object.values(s.tasks)) cancelTask(s, task);
  for (const f of Object.values(s.forklifts)) {
    if (f.carried) delete s.pallets[f.carried];
    f.carried = null;
    f.taskId = null;
    f.steps = [];
    f.stepIndex = 0;
    f.locks = [];
    f.waitingFor = null;
    f.battery = 90;
  }
  s.locks = {};
  s.lockQueue = {};
  s.shipments = {};
  s.stalls = s.stalls.map(() => null);
  for (const d of Object.values(s.docks)) {
    d.truckId = null;
    d.queue = [];
    d.status = 'available';
  }
  for (const [id, st] of Object.entries(s.slots)) {
    st.reservedBy = null;
    if (st.palletId && !s.pallets[st.palletId]) st.palletId = null;
    if (st.palletId && h.L().slots[id]!.kind === 'stage') {
      delete s.pallets[st.palletId];
      st.palletId = null;
    }
  }
  for (const p of Object.values(s.pallets)) {
    p.shipmentId = null;
    p.taskId = null;
  }
}

/** Empty every rack slot. */
function clearRacks(h: Harness): void {
  for (const id of h.L().rackSlotIds) {
    const st = h.s.slots[id]!;
    if (st.palletId) delete h.s.pallets[st.palletId];
    st.palletId = null;
    st.reservedBy = null;
  }
}

function place(h: Harness, sku: string, slotId: string) {
  const p = createPallet(h.s, sku, { kind: 'slot', slotId });
  h.s.slots[slotId]!.palletId = p.id;
  return p;
}

test('demand decays with its half-life and ranks products into A, B and C by share of picks', () => {
  const h = harness();
  idleWarehouse(h);
  const s = h.s;
  s.slotting.seeded = true;
  s.slotting.demand = { 'BX-M': 50, 'WTR-24': 20, 'GLV-N': 15, 'PLC-40': 10, 'TPE-48': 5 };
  s.slotting.lastDecayAt = s.time;
  const cls = demandClasses(s);
  // shares before each product: 0, 50%, 70%, 85%, 95%
  assert.equal(cls['BX-M'], 'A');
  assert.equal(cls['WTR-24'], 'B');
  assert.equal(cls['GLV-N'], 'B');
  assert.equal(cls['PLC-40'], 'C');
  assert.equal(cls['TPE-48'], 'C');
  h.run(SLOTTING.halfLife);
  assert.ok(Math.abs(s.slotting.demand['BX-M']! - 25) < 0.6, `decayed to ${s.slotting.demand['BX-M']}`);
});

test('a fresh game seeds demand so the classes mean something from the start', () => {
  const h = harness();
  h.run(1);
  assert.ok(h.s.slotting.seeded);
  const cls = Object.values(demandClasses(h.s));
  assert.ok(cls.includes('A') && cls.includes('C'));
});

test('nearest keeps the original put-away choice exactly', () => {
  const h = harness();
  const ctx = h.ctx();
  for (const sku of ['BX-M', 'WTR-24', 'GLV-N']) {
    for (const [x, z] of [
      [-30, -24.2],
      [-6, -24.2],
      [-36, -40],
    ] as const) {
      assert.equal(chooseStorageSlot(ctx, sku, x, z), findStorageSlot(ctx, sku, x, z));
    }
  }
});

test('by demand stores a fast mover in a cheaper slot than a slow mover', () => {
  const h = harness();
  idleWarehouse(h);
  clearRacks(h);
  const s = h.s;
  s.slotting.strategy = 'demand';
  s.slotting.seeded = true;
  s.slotting.demand = { 'BX-M': 40, 'WTR-24': 3 };
  const table = slotCosts(h.L());
  const ctx = h.ctx();
  const a = chooseStorageSlot(ctx, 'BX-M', -22, -24.2)!;
  const c = chooseStorageSlot(ctx, 'WTR-24', -22, -24.2)!;
  assert.ok(a && c);
  assert.ok(table.cost[a]! < table.cost[c]!, `A at ${a} (${table.cost[a]}) vs C at ${c} (${table.cost[c]})`);
  const zones = classZones(s, h.L());
  assert.equal(zones[a], 'A');
  assert.notEqual(zones[c], 'A', 'a slow mover stays out of prime space while it has a nearby alternative');
  assert.equal(h.L().slots[a]!.level, 0, 'fast movers go low');
});

test('grouped puts a pallet next to one of the same product', () => {
  const h = harness();
  idleWarehouse(h);
  clearRacks(h);
  h.s.slotting.strategy = 'grouped';
  const L = h.L();
  // a lone pallet of tape deep in rack 2
  const anchor = L.rackSlotIds.find((id) => L.slots[id]!.group === 1 && L.slots[id]!.bay === 7 && L.slots[id]!.level === 0)!;
  place(h, 'TPE-48', anchor);
  const got = chooseStorageSlot(h.ctx(), 'TPE-48', -38, -24.2)!;
  assert.ok(neighbours(L, anchor).includes(got), `${got} is not next to ${anchor}`);
  // a product with no pallets yet falls back to the nearest slot
  assert.equal(chooseStorageSlot(h.ctx(), 'GLV-N', -38, -24.2), findStorageSlot(h.ctx(), 'GLV-N', -38, -24.2));
});

/** An A-class pallet parked at the very back of the general racks, with prime space free. */
function misplacedFastMover(h: Harness) {
  idleWarehouse(h);
  clearRacks(h);
  const s = h.s;
  s.slotting.strategy = 'demand';
  s.slotting.seeded = true;
  s.slotting.demand = { 'BX-M': 40, 'WTR-24': 2 };
  s.slotting.lastMoveAt = -1e9;
  const order = slotCosts(h.L()).order.general;
  const back = order[order.length - 1]!;
  const p = place(h, 'BX-M', back);
  return { p, back, order };
}

test('re-slotting brings a misplaced fast mover forward, one pallet at a time, without changing stock on hand', () => {
  const h = harness();
  const { p, back } = misplacedFastMover(h);
  const s = h.s;
  const L = h.L();
  const stock = stockOnHand(s, L);
  let maxMoves = 0;
  let stockChanged = false;
  const done = h.run(240, () => {
    maxMoves = Math.max(maxMoves, Object.values(s.tasks).filter((t) => t.type === 'move').length);
    if (stockOnHand(s, L) !== stock) stockChanged = true;
    return s.slotting.movesToday >= 1 && !s.slotting.move;
  });
  assert.ok(done, 'the pallet was re-slotted');
  assert.equal(maxMoves, 1, 'never more than one re-slot at a time');
  assert.ok(!stockChanged, 'stock on hand stayed the same throughout');
  assert.equal(p.loc.kind, 'slot');
  const to = (p.loc as { slotId: string }).slotId;
  assert.notEqual(to, back);
  assert.equal(classZones(s, L)[to], 'A');
  assert.ok(slotCosts(L).cost[to]! < slotCosts(L).cost[back]! - SLOTTING.reslotMinGain);
  assert.equal(s.slotting.move, null);
  assert.ok(s.slotting.reslotTravelToday > 0);
});

test('re-slotting waits while there is real work and never touches pallets on an order', () => {
  const h = harness();
  const { p } = misplacedFastMover(h);
  const s = h.s;
  // a pallet promised to an order is left alone
  p.shipmentId = 'SHP-TEST';
  assert.equal(findReslot(h.ctx()), null);
  p.shipmentId = null;
  // nothing happens while a pick is waiting in the queue
  const other = place(h, 'WTR-24', slotCosts(h.L()).order.general[5]!);
  other.shipmentId = 'SHP-TEST';
  const pick = { id: 'T-BUSY', type: 'pick' as const, status: 'pending' as const, priority: 10, palletId: other.id, shipmentId: 'SHP-TEST', truckId: null, dockId: null, from: { kind: 'slot' as const, slotId: (other.loc as { slotId: string }).slotId }, to: { kind: 'outbound' as const, shipmentId: 'SHP-TEST' }, forkliftId: null, createdAt: s.time, startedAt: -1, destSlot: null, manual: false, blockedReason: '' };
  s.tasks[pick.id] = pick;
  other.taskId = pick.id;
  for (let i = 0; i < 30 * 30; i++) {
    h.sim.tick();
    // the fake order has no shipment, so keep its pick waiting
    if (s.tasks[pick.id]) s.tasks[pick.id]!.status = 'pending';
  }
  assert.equal(s.slotting.move, null);
  assert.equal(s.slotting.movesToday, 0);
});

test('switching away from by-demand drops a re-slot that has not started', () => {
  const h = harness();
  misplacedFastMover(h);
  const s = h.s;
  // re-slots are planned on ticks divisible by 15 and jobs handed out on ticks divisible by 6:
  // start so the plan lands on tick 15, then keep the forklifts back so it stays pending
  s.tick = 1;
  h.run(3, () => !!s.slotting.move);
  assert.ok(s.slotting.move, 'a re-slot was planned');
  for (const f of Object.values(s.forklifts)) f.manual = true;
  assert.equal(s.tasks[s.slotting.move!.taskId]!.status, 'pending');
  const id = s.slotting.move!.taskId;
  const to = s.slotting.move!.to;
  assert.equal(s.slots[to]!.reservedBy, id, 'its destination is held');
  h.cmd.setSlotting('nearest');
  h.run(1);
  assert.equal(s.slotting.move, null);
  assert.equal(s.tasks[id], undefined);
  assert.equal(s.slots[to]!.reservedBy, null);
});

test('travel per pallet move counts completed moves', () => {
  const h = harness();
  h.run(600, () => h.s.metrics.travelMovesToday >= 3);
  const t = travelPerMove(h.s);
  assert.ok(h.s.metrics.travelMovesToday >= 3);
  assert.ok(t.today !== null && t.today > 5 && t.today < 200, `travel ${t.today}`);
});

test('a save keeps the strategy and demand; an old save gets the nearest strategy', () => {
  const h = harness();
  h.cmd.setSlotting('grouped');
  h.s.slotting.demand['BX-M'] = 12.5;
  const back = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))))!;
  assert.equal(back.state.slotting.strategy, 'grouped');
  assert.equal(back.state.slotting.demand['BX-M'], 12.5);

  const old = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as { state: Record<string, unknown> & { metrics: Record<string, unknown> } };
  delete old.state.slotting;
  delete old.state.metrics.travelToday;
  const loaded = restoreSave(old)!;
  assert.equal(loaded.state.slotting.strategy, 'nearest');
  assert.equal(loaded.state.metrics.travelToday, 0);
  assert.deepEqual(loaded.state.slotting.trips, {});
});
