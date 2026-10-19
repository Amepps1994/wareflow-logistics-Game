import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { createPallet, createTask } from '../src/game/entities/factories';
import { TRACK_LINGER_MINUTES, bottlenecks, inventoryRows, kpis, nextTracked, shipmentList, trackingView, tripSummary, warehouseSummary } from '../src/game/ui-model/views';
import { shipmentClock } from '../src/game/ui-model/describe';
import { buildContextMenu, dockActions, forkliftActions, forkliftsForPallet, palletFixActions, palletPickActions, palletPickBlocked, selectAndFocus, truckActions } from '../src/components/hud/actions';
import { useGameStore } from '../src/stores/gameStore';
import { shownPage, useUiStore } from '../src/stores/uiStore';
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

test('the tracker moves on from a finished shipment a few minutes after it is done, unless the player picked it', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const active = Object.values(s.shipments)
    .filter((x) => x.status !== 'delivered' && x.status !== 'cancelled')
    .sort((a, b) => a.eta - b.eta);
  const [first, second] = active;
  assert.ok(first && second);
  assert.equal(nextTracked(s, first.id), null, 'under way: it stays');
  first.status = 'delivered';
  first.steps.delivered = s.time;
  assert.equal(nextTracked(s, first.id), null, 'just delivered: it shows as delivered for a while');
  s.time += (TRACK_LINGER_MINUTES + 1) * SIM_SECONDS_PER_GAME_MINUTE;
  assert.equal(nextTracked(s, first.id), second.id, 'then the shipment under way expected first');
  for (const x of active) x.status = 'delivered';
  assert.equal(nextTracked(s, first.id), null, 'nothing else under way: it stays');
  // the game's own choices can move on; the player's picks (a click on it, a search, the arrows) stay
  const u = useUiStore.getState();
  u.trackShipment(second.id, false);
  assert.equal(useUiStore.getState().trackPicked, false);
  u.trackShipment(second.id);
  assert.equal(useUiStore.getState().trackPicked, true);
  selectAndFocus({ kind: 'shipment', id: first.id });
  assert.deepEqual([useUiStore.getState().trackedShipment, useUiStore.getState().trackPicked], [first.id, true]);
  u.trackShipment(null);
  assert.equal(useUiStore.getState().trackPicked, false);
  u.select(null);
});

/** A step of a shipment's timeline by its key. */
const stepOf = (v: { steps: { key: string; label: string; time: string; state: string }[] }, key: string) => v.steps.find((x) => x.key === key)!;

test('the tracking card’s times hold still and agree with the truck panel', () => {
  const min = SIM_SECONDS_PER_GAME_MINUTE;
  const g = harness({ tutorial: true });
  g.run(40);
  // an inbound truck at the gate says since when, not an ETA that is always the time now
  const t = g.s.trucks['TRK-2481']!;
  assert.equal(t.status, 'waitingAtGate');
  assert.ok(t.checkedIn);
  const atGate = stepOf(trackingView(g.s, g.s.shipments['SHP-78466']!), 'arrived');
  assert.deepEqual([atGate.label, atGate.time, atGate.state], ['At the gate', clockString(t.gateInAt), 'done'], 'the time its panel says it arrived');
  // its order, invoice and receipt were on record before it set off
  assert.equal(stepOf(trackingView(g.s, g.s.shipments['SHP-78466']!), 'recorded').state, 'done');
  // an outbound load at the site: loaded by its leave-by time and due at the customer, as its truck panel says
  const express = g.s.shipments['SHP-78450']!;
  const clock = shipmentClock(g.s, express);
  let v0 = trackingView(g.s, express);
  assert.equal(stepOf(v0, 'loaded').time, `by ${clockString(leaveBy(express))}`);
  assert.ok(clock.text.startsWith(clockString(leaveBy(express))));
  assert.equal(stepOf(v0, 'delivered').time, `due ${clockString(express.deadline)}`);
  assert.ok(clock.due.startsWith(clockString(express.deadline)));
  // picked already: processing and replenishment are behind it, done
  assert.deepEqual(['processed', 'replenished', 'picked'].map((k) => stepOf(v0, k).state), ['done', 'done', 'done']);
  g.run(5 * min);
  assert.equal(stepOf(trackingView(g.s, g.s.shipments['SHP-78466']!), 'arrived').time, atGate.time, 'five minutes on, the same');
  // turned away: no time to come, where the ETA was the time now
  assert.ok(g.cmd.departTruck('TRK-2481').ok);
  assert.equal(g.s.shipments['SHP-78466']!.status, 'cancelled');
  assert.equal(stepOf(trackingView(g.s, g.s.shipments['SHP-78466']!), 'received').time, '');
  express.status = 'cancelled';
  v0 = trackingView(g.s, express);
  assert.deepEqual(['loaded', 'delivered'].map((k) => stepOf(v0, k).time), ['', '']);
  // on its way, late: the ETA less the due time is the lateness the card gives, in clock minutes
  const h = harness();
  quiet(h.s);
  const sh = Object.values(h.s.shipments).find((x) => x.type === 'outbound' && x.truckId && h.s.trucks[x.truckId])!;
  const truck = h.s.trucks[sh.truckId!]!;
  const minuteOf = (x: string) => Number(x.slice(-5, -3)) * 60 + Number(x.slice(-2));
  const lateBy = (detail: string) => Number(/(\d+) min late$/.exec(detail)![1]);
  truck.status = 'leaving';
  truck.statusSince = h.s.time;
  const base = Math.floor(h.s.time / min) * min;
  sh.deadline = base + sh.transitTime + 2 * min + 1;
  let v = trackingView(h.s, sh);
  assert.equal(v.status, 'Delayed');
  assert.equal(minuteOf(stepOf(v, 'delivered').time) - minuteOf(clockString(sh.deadline)), lateBy(v.detail), `${stepOf(v, 'delivered').time}, ${v.detail}`);
  sh.status = 'inTransit';
  sh.steps.transit = h.s.time;
  // due at hh:mm:10, there at hh:mm:50 eight clock minutes on (8 min 40 s): eight minutes late, not nine
  sh.deadline = base + 70 * min + 1;
  sh.deliverAt = base + 78 * min + 5;
  v = trackingView(h.s, sh);
  assert.equal(stepOf(v, 'delivered').time, `ETA ${clockString(sh.deliverAt)}`);
  assert.equal(lateBy(v.detail), 8, v.detail);
});

test('a pallet with no forklift free to pick it up says why instead of offering only the right-click', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const L = h.L();
  const pallet = Object.values(s.pallets).find((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack')!;
  assert.equal(palletPickBlocked(s, pallet), '', 'a pick-up button is on offer');
  const [f1, f2] = [s.forklifts['FL-01']!, s.forklifts['FL-02']!];
  f1.carried = 'PAL-x1';
  f2.carried = 'PAL-x2';
  assert.equal(palletPickActions(s, pallet).length, 0);
  assert.equal(palletPickBlocked(s, pallet), 'No forklift can pick it up now: FL-01 and FL-02 are carrying pallets.');
  f2.carried = null;
  f2.brokenUntil = s.time + 100;
  assert.equal(palletPickBlocked(s, pallet), 'No forklift can pick it up now: FL-01 is carrying a pallet and FL-02 is broken down.');
  pallet.loc = { kind: 'forklift', forkliftId: 'FL-01' };
  assert.equal(palletPickBlocked(s, pallet), 'FL-01 is carrying it.');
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

test('right-clicking the closed roof with a forklift selected says how to open it', () => {
  useGameStore.getState().newGame({ tutorial: false, seed: 5 });
  const ui = useUiStore.getState();
  const was = ui.settings.cutaway;
  const kb = ui.settings.keybinds;
  const roof = () => buildContextMenu({ entity: { kind: 'warehouse', id: 'site' }, surface: null, point: null }, { x: 0, y: 0 })!;
  try {
    ui.select({ kind: 'forklift', id: 'FL-01' });
    ui.updateSettings({ cutaway: 'off' });
    // it used to say only "No orders for FL-01 here"
    assert.equal(roof().subtitle, 'Open the roof (C) to give FL-01 orders inside');
    // with the roof moved to another key (Settings → Controls) it names that key, not C
    ui.updateSettings({ keybinds: { roof: 'k' } });
    assert.equal(roof().subtitle, 'Open the roof (K) to give FL-01 orders inside');
    ui.updateSettings({ keybinds: kb });
    // with the roof open a click lands on the building only at its walls
    ui.updateSettings({ cutaway: 'auto' });
    assert.equal(roof().subtitle, 'No orders for FL-01 here');
  } finally {
    ui.updateSettings({ cutaway: was, keybinds: kb });
    ui.select(null);
  }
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

test('the screen starts clean and each tab opens its own page, one at a time, until it is closed', () => {
  const u = () => useUiStore.getState();
  u().resetPages();
  assert.equal(u().pageOpen, false, 'nothing open when a game starts or loads');
  assert.equal(shownPage(u()), null);
  u().openTab('stock');
  assert.equal(shownPage(u()), 'stock');
  u().openTab('staff');
  assert.equal(shownPage(u()), 'staff', 'another tab replaces the page');
  // a selection's details cover the page, which comes back once it is cleared
  u().select({ kind: 'truck', id: 'TRK-2481' });
  assert.equal(shownPage(u()), null);
  u().select(null);
  assert.equal(shownPage(u()), 'staff');
  // closing keeps a selection's details, and V brings the last page back
  u().select({ kind: 'truck', id: 'TRK-2481' });
  u().closePage();
  assert.equal(u().pageOpen, false);
  assert.deepEqual(u().selection, { kind: 'truck', id: 'TRK-2481' });
  u().togglePage();
  assert.equal(shownPage(u()), 'staff', 'opening a page clears the selection');
  u().togglePage();
  assert.equal(u().pageOpen, false);
  // shipment tracking lives on the Overview page: asking for it from a shipment's details shows that page
  u().select({ kind: 'shipment', id: 'SHP-1' });
  u().showTracking('SHP-1');
  assert.equal(shownPage(u()), 'overview');
  assert.equal(u().trackedShipment, 'SHP-1');
  assert.equal(u().trackPicked, true);
  assert.equal(u().selection, null);
  u().resetPages();
  assert.equal(u().selection, null);
  assert.equal(u().pageOpen, false);
  assert.equal(u().rightTab, 'overview');
  u().trackShipment(null);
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
  const none = { label: 'Deadline', countdown: '', text: 'None: a collection', left: Infinity, late: false, due: '', eta: null };
  assert.deepEqual(shipmentClock(h.s, sh), none);
  assert.ok(trackingView(h.s, sh).detail.endsWith('no deadline'), trackingView(h.s, sh).detail);
  // long past its window, still no deadline to show
  h.s.time = sh.deadline + 60;
  assert.deepEqual(shipmentClock(h.s, sh), none);
  sh.status = 'delivered';
  assert.deepEqual(shipmentClock(h.s, sh), none, 'a delivered collection shows no time it was due');
});

test('a truck that has left the site still says how its trip ended, from its shipment', () => {
  const h = harness();
  quiet(h.s);
  // an order on the road to its customer, its truck gone from the yard
  const order = h.s.shipments['SHP-78431']!;
  order.truckId = 'TRK-9001';
  assert.equal(order.status, 'inTransit');
  const road = tripSummary(h.s, order.truckId)!;
  assert.equal(road.inbound, false);
  assert.equal(road.to, order.destination);
  assert.match(road.outcome, /^On its way · due at /);
  order.status = 'delivered';
  order.late = false;
  order.revenueEarned = 323;
  const done = tripSummary(h.s, order.truckId)!;
  assert.equal(done.outcome, 'Delivered on time');
  assert.equal(done.tone, 'good');
  assert.equal(done.earned, 323);
  order.late = true;
  order.steps.delivered = order.deadline + 12 * SIM_SECONDS_PER_GAME_MINUTE;
  assert.equal(tripSummary(h.s, order.truckId)!.outcome, 'Delivered 12 min late');
  // a delivery refused at the gate, and a truck nothing is known about any more
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  sh.status = 'cancelled';
  delete h.s.trucks[t.id];
  const refused = tripSummary(h.s, t.id)!;
  assert.equal(refused.inbound, true);
  assert.equal(refused.from, sh.origin);
  assert.equal(refused.outcome, 'Turned away at the gate');
  assert.equal(refused.tone, 'bad');
  assert.equal(tripSummary(h.s, 'TRK-0000'), null);
});
