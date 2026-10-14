import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { createPallet, createTask } from '../src/game/entities/factories';
import { bottlenecks, inventoryRows, kpis, shipmentList, trackingView, warehouseSummary } from '../src/game/ui-model/views';
import { shipmentClock } from '../src/game/ui-model/describe';
import { buildContextMenu, dockActions, forkliftActions, forkliftsForPallet, palletFixActions, palletPickActions, selectAndFocus, truckActions } from '../src/components/hud/actions';
import { useGameStore } from '../src/stores/gameStore';
import { useUiStore } from '../src/stores/uiStore';
import { crewed } from '../src/game/systems/staffSystem';
import { isDockedStatus, leaveBy } from '../src/game/simulation/helpers';
import { scheduleInbound, scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { truckAtRest } from '../src/game/systems/truckSystem';
import { COLLECTION, CREDIT_LIMIT, DOCK_REPAIR, ECONOMY, EXIT_ALLOWANCE, SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { makeContext } from '../src/game/simulation/context';
import { resolveEvent, triggerEvent } from '../src/game/systems/eventSystem';
import { clockString, fmtDuration, gameMinutes } from '../src/utils/format';
import { product } from '../src/data/products';

test('the inventory list says "Arriving" when a delivery already covers the shortfall, and offers no reorder for a product nobody orders', () => {
  const h = harness();
  quiet(h.s);
  // Safety Helmet: nothing in the racks yet, three pallets on the truck at the gate
  const helmets = inventoryRows(h.s).find((r) => r.sku === 'HLM-Y')!;
  assert.equal(helmets.qty, 0);
  assert.ok(helmets.incoming >= product('HLM-Y').reorderThreshold, `${helmets.incoming} incoming covers the reorder point`);
  assert.equal(helmets.status, 'Arriving');
  assert.equal(helmets.tone, 'info');
  assert.ok(helmets.active);
  // Packing Tape: nothing anywhere, so a reorder is the right call
  const tape = inventoryRows(h.s).find((r) => r.sku === 'TPE-48')!;
  assert.equal(tape.status, 'Out of stock');
  assert.equal(tape.tone, 'bad');
  assert.ok(tape.active);
  // a client's product after the client has gone: the stock stays listed, the chip goes neutral
  h.s.activeSkus = h.s.activeSkus.filter((sku) => sku !== 'BX-M');
  const boxes = inventoryRows(h.s).find((r) => r.sku === 'BX-M')!;
  assert.ok(boxes.qty > 0);
  assert.equal(boxes.active, false);
  assert.equal(boxes.status, 'No client');
  assert.equal(boxes.tone, 'neutral');
  assert.equal(boxes.note, 'Awaiting collection', 'the client who left takes it away');
  assert.equal(tape.note, '');
});

test('the inventory list says "Arriving" as soon as any truck brings a product, because a reorder is refused while one is on the way', () => {
  const h = harness();
  quiet(h.s);
  const tape = product('TPE-48');
  assert.equal(inventoryRows(h.s).find((r) => r.sku === tape.sku)!.status, 'Out of stock');
  // one routine pallet: well short of the reorder point, yet the command would refuse a second truck
  const id = scheduleInbound(h.ctx(), { sku: tape.sku, pallets: 1 });
  assert.ok(id, 'the delivery is booked');
  const row = inventoryRows(h.s).find((r) => r.sku === tape.sku)!;
  assert.ok(row.incoming < tape.reorderThreshold, `${row.incoming} incoming does not cover the reorder point of ${tape.reorderThreshold}`);
  assert.equal(row.status, 'Arriving');
  assert.equal(row.tone, 'info', 'an info chip: the panel offers the reorder button only on a bad or warn row');
  assert.ok(row.active, 'the client is still under contract');
  const r = h.cmd.reorderSku(tape.sku);
  assert.equal(r.ok, false);
  assert.ok(r.message.startsWith(`${id} already brings ${tape.name}`), r.message);
});

test('the shipment list keeps the tracked shipment once it is older than the six most recent, and a turned-away shipment sorts by its ETA', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const ids = Object.keys(s.shipments);
  assert.ok(ids.length >= 5);
  // every shipment finished, the first one longest ago
  ids.forEach((id, i) => {
    const sh = s.shipments[id]!;
    sh.status = 'delivered';
    sh.steps.delivered = 100 + i * 10;
  });
  // pad with more finished shipments so the oldest falls off the recent six
  for (let i = 0; i < 6; i++) {
    const src = s.shipments[ids[1]!]!;
    const id = `SHP-9${i}`;
    s.shipments[id] = { ...src, id, steps: { ...src.steps, delivered: 1000 + i * 10 } };
  }
  const oldest = ids[0]!;
  assert.equal(shipmentList(s).length, 6, 'six recent finished shipments');
  assert.ok(!shipmentList(s).some((x) => x.id === oldest), 'the oldest is off the plain list');
  const kept = shipmentList(s, oldest);
  assert.equal(kept.length, 7);
  assert.ok(kept.some((x) => x.id === oldest), 'the tracked shipment stays listed');
  // a cancelled shipment has no delivered time: its ETA places it among the recent ones instead of last
  const cancelled = s.shipments[ids[2]!]!;
  cancelled.status = 'cancelled';
  cancelled.steps.delivered = null;
  cancelled.eta = 2000;
  assert.equal(shipmentList(s)[0]!.id, cancelled.id, 'the shipment turned away just now comes first');
});

test('a full cold room shows in the Overview status and under Needs attention, bad once frozen pallets are stuck', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  s.progress.level = 3;
  assert.ok(h.cmd.purchaseUpgrade('coldRoom').ok);
  const L = h.L();
  const cold = L.rackSlotIds.filter((id) => L.slots[id]!.zone === 'cold');
  assert.equal(cold.length, 16);
  for (const id of cold) {
    const p = createPallet(s, 'PEA-F', { kind: 'slot', slotId: id });
    s.slots[id]!.palletId = p.id;
  }
  let w = warehouseSummary(s);
  assert.equal(w.coldUsed, 16);
  assert.equal(w.coldCapacity, 16);
  assert.ok(w.utilization < 0.5, 'the general racks are far from full');
  assert.equal(w.status, 'Cold room full');
  assert.equal(w.statusTone, 'warn');
  let item = bottlenecks(s).find((b) => b.id === 'zone:cold')!;
  assert.equal(item.tone, 'warn');
  assert.equal(item.title, 'Cold room full');
  assert.match(item.detail, /16\/16 positions taken/);
  assert.equal(item.upgrade, undefined, 'the cold room cannot be enlarged');
  // a frozen pallet stuck in a staging lane because its put-away has nowhere to go
  const stage = L.docks[0]!.stageSlots[0]!;
  const p = createPallet(s, 'PEA-F', { kind: 'slot', slotId: stage });
  s.slots[stage]!.palletId = p.id;
  const task = createTask(s, 'putaway', { kind: 'slot', slotId: stage }, { kind: 'storage' }, { palletId: p.id });
  task.blockedReason = 'Storage full';
  w = warehouseSummary(s);
  assert.equal(w.status, 'Cold room full');
  assert.equal(w.statusTone, 'bad');
  item = bottlenecks(s).find((b) => b.id === 'zone:cold')!;
  assert.equal(item.tone, 'bad');
  assert.match(item.detail, /1 frozen pallet waiting with nowhere to go/);
  // the hazard cage is empty, so nothing is said about it
  assert.equal(w.hazardUsed, 0);
  assert.ok(!bottlenecks(s).some((b) => b.id === 'zone:hazard'));
});

test("the dock's Repair now button shows its price and waits while a repair would not bring the dock back sooner", () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const d = s.docks.D3!;
  d.status = 'offline';
  d.offlineUntil = s.time + 120;
  let [repair] = dockActions(s, d);
  assert.equal(repair!.label, `Repair now · $${DOCK_REPAIR.cost}`);
  assert.equal(repair!.disabled, false);
  assert.match(repair!.hint!, /about 3 min/);
  assert.match(bottlenecks(s).find((b) => b.id === 'off:D3')!.detail, /or repair it now for \$800/);
  assert.ok(h.cmd.repairDock('D3').ok);
  [repair] = dockActions(s, d);
  assert.equal(repair!.disabled, true, 'a second click would pay again for nothing');
  assert.match(repair!.hint!, /would not be any sooner/);
  assert.doesNotMatch(bottlenecks(s).find((b) => b.id === 'off:D3')!.detail, /repair it now/);
  // the last stretch of a fault nobody paid for is the same: nothing to buy
  const d2 = s.docks.D2!;
  d2.status = 'offline';
  d2.offlineUntil = s.time + 10;
  [repair] = dockActions(s, d2);
  assert.equal(repair!.disabled, true);
  // past the credit line the button says so instead of offering a repair the command would refuse
  const d1 = s.docks.D1!;
  d1.status = 'offline';
  d1.offlineUntil = s.time + 120;
  s.economy.cash = CREDIT_LIMIT + 100;
  [repair] = dockActions(s, d1);
  assert.equal(repair!.disabled, true);
  assert.match(repair!.hint!, /credit line/);
});

test('a forklift with nobody aboard is listed last for a pick-up, disabled, and cannot be sent to charge', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  assert.ok(h.cmd.setAutoCrew(false).ok);
  assert.ok(h.cmd.setStaffCount('day', 'operator', 1).ok);
  const f2 = s.forklifts['FL-02']!;
  assert.ok(h.run(240, () => !crewed(s, f2)), 'FL-02 lost its operator');
  const L = h.L();
  const pallet = Object.values(s.pallets).find((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack')!;
  const offered = forkliftsForPallet(s, L, pallet);
  assert.equal(offered.at(-1)!.f.id, 'FL-02');
  assert.equal(offered.at(-1)!.note, 'no operator');
  const pick = palletPickActions(s, pallet).find((a) => a.id === 'pick:FL-02')!;
  assert.equal(pick.disabled, true);
  assert.equal(pick.hint, 'No operator aboard');
  const charge = forkliftActions(s, f2).find((a) => a.id === 'charge')!;
  assert.equal(charge.disabled, true);
  assert.equal(charge.hint, 'No operator aboard');
  // a crewed forklift carrying a pallet: the hint says what the order does
  const f1 = s.forklifts['FL-01']!;
  assert.ok(crewed(s, f1));
  f1.carried = pallet.id;
  assert.equal(forkliftActions(s, f1).find((a) => a.id === 'charge')!.hint, 'Will charge after it sets down this pallet');
});

test('a right-click on a slot or a truck whose pallet record is gone (a damaged save) opens a menu instead of throwing', () => {
  useGameStore.getState().newGame({ tutorial: false, seed: 5 });
  const sim = useGameStore.getState().sim;
  for (let i = 0; i < Math.round(60 / TICK); i++) sim.tick(); // the first delivery is at a door by now
  const s = sim.state;
  const [slotId, slot] = Object.entries(s.slots).find(([id, x]) => id.startsWith('R-') && x.palletId)!;
  delete s.pallets[slot.palletId!];
  const truck = Object.values(s.trucks).find((t) => t.direction === 'inbound' && t.assignedDock && t.cargo.length)!;
  assert.ok(truck, 'the set-up: an inbound truck at a door with pallets aboard');
  delete s.pallets[truck.cargo[truck.cargo.length - 1]!];
  useUiStore.getState().select({ kind: 'forklift', id: 'FL-01' });
  const at = { x: 0, y: 0 };
  const onSlot = buildContextMenu({ entity: { kind: 'slot', id: slotId }, surface: 'floor', point: null }, at);
  assert.ok(onSlot && !onSlot.items.some((i) => i.id === 'pickup'), 'nothing to pick up from a slot whose pallet is gone');
  const onTruck = buildContextMenu({ entity: { kind: 'truck', id: truck.id }, surface: 'ground', point: null }, at);
  assert.ok(onTruck && !onTruck.items.some((i) => i.id === 'unload'), 'nothing to unload when the top pallet is gone');
  useUiStore.getState().select(null);
});

test('an inbound truck at its door is turned away until a pallet is off, then sent away unfinished', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.setAutopilot(false);
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  assert.ok(h.run(120, () => truckAtRest(t) === 'stall' || truckAtRest(t) === 'gate'));
  assert.ok(h.cmd.assignDock(t.id, 'D1').ok);
  assert.ok(h.run(300, () => isDockedStatus(t)), t.status);
  assert.equal(sh.picked, 0);
  let depart = truckActions(h.s, t).find((a) => a.id === 'depart')!;
  assert.equal(depart.label, 'Turn away', 'nothing is received: the delivery is refused');
  assert.match(depart.hint!, /Cancels the shipment/);
  assert.ok(h.run(300, () => sh.picked > 0));
  depart = truckActions(h.s, t).find((a) => a.id === 'depart')!;
  assert.equal(depart.label, 'Send away unfinished');
});

test('a damaged or miscounted pallet offers Repack and Recount at their prices, in its panel and its right-click menu', () => {
  useGameStore.getState().newGame({ tutorial: false, seed: 5 });
  const sim = useGameStore.getState().sim;
  const s = sim.state;
  quiet(s);
  const ctx = makeContext(s, sim.effects, TICK);
  const ev = triggerEvent(ctx, 'damagedPallet')!;
  resolveEvent(ctx, ev.id, 'ship', true);
  const p = s.pallets[ev.data.palletId!]!;
  let [repack] = palletFixActions(s, p);
  assert.equal(repack!.label, `Repack · $${ECONOMY.repackCost}`);
  assert.equal(repack!.disabled, false);
  const menu = buildContextMenu({ entity: { kind: 'pallet', id: p.id }, surface: null, point: null }, { x: 0, y: 0 })!;
  assert.equal(menu.items.find((i) => i.id === 'repack')?.label, `Repack · $${ECONOMY.repackCost}`, 'the right-click menu has it too');
  // past the credit line the button says so instead of offering a repack the command would refuse
  const cash = s.economy.cash;
  s.economy.cash = CREDIT_LIMIT + 100;
  [repack] = palletFixActions(s, p);
  assert.equal(repack!.disabled, true);
  assert.match(repack!.hint!, /credit line/);
  s.economy.cash = cash;
  assert.ok(palletFixActions(s, p)[0]!.run()!.ok);
  assert.equal(p.damaged, false);
  assert.deepEqual(palletFixActions(s, p), [], 'a sound pallet has nothing to put right');
  // a mismatch: Recount, then the booked recount says so
  const mismatch = triggerEvent(ctx, 'inventoryMismatch')!;
  resolveEvent(ctx, mismatch.id, 'ignore', true);
  const q = s.pallets[mismatch.data.palletId!]!;
  let [recount] = palletFixActions(s, q);
  assert.equal(recount!.label, `Recount · $${ECONOMY.recountCost}`);
  assert.equal(recount!.disabled, false);
  assert.ok(recount!.run()!.ok);
  [recount] = palletFixActions(s, q);
  assert.equal(recount!.disabled, true);
  assert.equal(recount!.hint, 'Booked: a forklift will count it');
});

test('Repack and Recount stay on offer while the pallet is on the move, but not once its truck has left', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'damagedPallet')!;
  h.cmd.resolveEvent(ev.id, 'ship');
  const p = h.s.pallets[ev.data.palletId!]!;
  const racked = p.loc;
  if (racked.kind !== 'slot') throw new Error('the set-up: a racked pallet');
  p.recordedUnits = p.units + 4;
  const offered = () => palletFixActions(h.s, p).map((a) => `${a.id}${a.disabled ? ' (off)' : ''}: ${a.hint}`);
  assert.deepEqual(offered(), ['repack: Good as new: no claim when it ships', 'recount: A forklift checks the slot and fixes the records']);
  // picked for an order, or up on the forks: nothing to wait for
  const job = createTask(h.s, 'pick', { kind: 'slot', slotId: racked.slotId }, { kind: 'storage' }, { palletId: p.id });
  assert.deepEqual(offered(), ['repack: Good as new: no claim when it ships', 'recount: The records are fixed at once']);
  delete h.s.tasks[job.id];
  p.taskId = null;
  p.loc = { kind: 'forklift', forkliftId: 'FL-01' };
  assert.deepEqual(offered(), ['repack: Good as new: no claim when it ships', 'recount: The records are fixed at once']);
  // aboard a truck: repacked while it is at its dock, never recounted
  const docked = Object.values(h.s.trucks).find(isDockedStatus)!;
  p.loc = { kind: 'truck', truckId: docked.id };
  assert.deepEqual(offered(), ['repack: Good as new: no claim when it ships']);
  const gone = Object.values(h.s.trucks).find((t) => !isDockedStatus(t))!;
  p.loc = { kind: 'truck', truckId: gone.id };
  assert.deepEqual(offered(), []);
  // back in the racks with a recount booked: the greyed button says so, and a pick-up says it does that recount
  p.loc = racked;
  p.damaged = false;
  assert.ok(h.cmd.recountPallet(p.id).ok);
  assert.deepEqual(offered(), ['recount (off): Booked: a forklift will count it']);
  assert.match(palletPickActions(h.s, p)[0]!.hint!, /does the booked recount$/);
  // once a forklift is counting it the pick-up is refused, so it promises no recount
  h.s.tasks[p.taskId!]!.status = 'active';
  assert.doesNotMatch(palletPickActions(h.s, p)[0]!.hint!, /recount/);
});

test('picking a truck from a list or a link opens a collapsed operations panel at its details', () => {
  const u = useUiStore.getState();
  u.setRightCollapsed(true);
  selectAndFocus({ kind: 'truck', id: 'TRK-2481' });
  assert.equal(useUiStore.getState().rightCollapsed, false);
  assert.deepEqual(useUiStore.getState().selection, { kind: 'truck', id: 'TRK-2481' });
  useUiStore.getState().select(null);
});

test("an outbound order counts down to when its truck must leave, and shows Delayed once that has passed, a road trip before the customer's deadline", () => {
  const h = harness();
  quiet(h.s);
  const id = scheduleOutbound(h.ctx(), { sku: 'BX-M', pallets: 2, etaMinutes: 1 })!;
  const sh = h.s.shipments[id]!;
  const min = SIM_SECONDS_PER_GAME_MINUTE;
  const flagged = () => bottlenecks(h.s).some((b) => b.id === 'late');
  assert.equal(kpis(h.s).late, 0);
  // a minute before it must leave: the customer's deadline is the drive out of the yard and the road trip later
  sh.deadline = h.s.time + min + EXIT_ALLOWANCE + sh.transitTime;
  const due = `${clockString(sh.deadline)} · ${fmtDuration(gameMinutes(sh.transitTime))} drive`;
  let clock = shipmentClock(h.s, sh);
  assert.deepEqual([clock.label, clock.text, clock.due, clock.late], ['Leave by', `${clockString(leaveBy(sh))} · 1 min left`, due, false]);
  let view = trackingView(h.s, sh);
  assert.equal(view.status, 'Order confirmed');
  assert.notEqual(view.tone, 'bad');
  assert.ok(view.detail.endsWith(`leave by ${clockString(leaveBy(sh))} · 1 min left`), view.detail);
  assert.equal(kpis(h.s).late, 0);
  assert.equal(flagged(), false);
  // two minutes on it is late leaving, though the customer's deadline is still more than the road trip away
  sh.deadline -= 2 * min;
  assert.ok(sh.deadline - h.s.time > sh.transitTime);
  clock = shipmentClock(h.s, sh);
  assert.deepEqual([clock.label, clock.text, clock.late], ['Leave by', `${clockString(leaveBy(sh))} · 1 min late`, true]);
  view = trackingView(h.s, sh);
  assert.equal(view.status, 'Delayed');
  assert.equal(view.tone, 'bad');
  assert.equal(view.late, true);
  assert.equal(kpis(h.s).late, 1);
  assert.ok(flagged(), 'under Needs attention');
  // its truck pulling out now, after its leave-by, is allowed no more time to reach the road than that gave it: still Delayed
  const truck = h.s.trucks[sh.truckId!]!;
  truck.status = 'leaving';
  truck.statusSince = h.s.time;
  clock = shipmentClock(h.s, sh);
  assert.deepEqual([clock.label, clock.text, clock.due, clock.late], ['Due at customer', `${clockString(sh.deadline)} · 1 min late`, '', true]);
  view = trackingView(h.s, sh);
  assert.equal(view.status, 'Delayed');
  // the tracking card says what it now counts down to, and no longer names the dock it left
  assert.equal(view.detail, `due ${clockString(sh.deadline)} · 1 min late`);
  // one that pulled out a minute before its leave-by counts down to the delivery instead
  sh.deadline += 2 * min;
  clock = shipmentClock(h.s, sh);
  assert.deepEqual([clock.label, clock.due, clock.late], ['Due at customer', '', false]);
  assert.notEqual(trackingView(h.s, sh).status, 'Delayed');
  // and only turns Delayed once its drive out runs past the allowance
  h.s.time += EXIT_ALLOWANCE + 2 * min;
  assert.equal(shipmentClock(h.s, sh).late, true);
  h.s.time -= EXIT_ALLOWANCE + 2 * min;
  // on the road to a delivery after the deadline: late at once, by as much as it will miss it
  sh.status = 'inTransit';
  sh.deliverAt = sh.deadline + 4 * min;
  clock = shipmentClock(h.s, sh);
  assert.deepEqual([clock.label, clock.text, clock.late], ['Due at customer', `${clockString(sh.deadline)} · 4 min late`, true]);
  assert.equal(trackingView(h.s, sh).status, 'Delayed');
});

test('a collection has no deadline: its clock row is never amber or red, open or done, and its tracking card says so', () => {
  const h = harness();
  quiet(h.s);
  const id = scheduleOutbound(h.ctx(), { sku: 'BX-M', pallets: 2, etaMinutes: 1, collection: true, allowanceMinutes: COLLECTION.windowMinutes })!;
  const sh = h.s.shipments[id]!;
  const none = { label: 'Deadline', countdown: '', text: 'None: a collection', left: Infinity, late: false, due: '' };
  assert.deepEqual(shipmentClock(h.s, sh), none);
  assert.ok(trackingView(h.s, sh).detail.endsWith('no deadline'), trackingView(h.s, sh).detail);
  // long past its window, still no deadline to show
  h.s.time = sh.deadline + 60;
  assert.deepEqual(shipmentClock(h.s, sh), none);
  sh.status = 'delivered';
  assert.deepEqual(shipmentClock(h.s, sh), none, 'a delivered collection shows no time it was due');
});
