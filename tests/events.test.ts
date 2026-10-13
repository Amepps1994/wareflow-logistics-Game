import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { scheduleInbound } from '../src/game/systems/scheduleSystem';
import { CREDIT_LIMIT, ECONOMY, EVENTS, SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';

test('forklift breakdown: repairing costs money and returns it to service', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  assert.ok(ev, 'event raised');
  const f = h.s.forklifts[ev.data.forkliftId!]!;
  assert.ok(f.brokenUntil > h.s.time + 60);
  assert.equal(f.taskId, null, 'its job went back to the queue');
  const cash = h.s.economy.cash;
  assert.ok(h.cmd.resolveEvent(ev.id, 'repair').ok);
  assert.equal(h.s.economy.cash, cash - 600);
  assert.ok(h.run(15, () => f.status !== 'broken'), 'back in service');
});

test('dock fault: the dock goes offline until it is repaired', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'dockFault')!;
  const d = h.s.docks[ev.data.dockId!]!;
  assert.equal(d.status, 'offline');
  h.cmd.resolveEvent(ev.id, 'repair');
  assert.ok(h.run(25, () => d.status !== 'offline'));
});

test('a decision whose subject has passed on its own closes quietly, before its timer runs out', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  const f = h.s.forklifts[ev.data.forkliftId!]!;
  // held at a background site: the card outlives the breakdown
  ev.expiresAt = h.s.time + 10_000;
  f.brokenUntil = h.s.time + 1;
  h.run(5);
  assert.equal(ev.resolved, true, 'nothing was left to decide');
  assert.equal(ev.chosen, ev.defaultOption);
  assert.ok(!h.s.notifications.some((n) => n.body.startsWith('No decision was made')), 'and no "no decision was made" notice');
  const fault = triggerEvent(h.ctx(), 'dockFault')!;
  fault.expiresAt = h.s.time + 10_000;
  const d = h.s.docks[fault.data.dockId!]!;
  d.offlineUntil = h.s.time + 1;
  h.run(5);
  assert.equal(d.status !== 'offline', true);
  assert.equal(fault.resolved, true, 'the dock is back: the repair card is gone');
});

test('repacking a damaged pallet that already went aboard withdraws the claim booked at loading', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'damagedPallet')!;
  const p = h.s.pallets[ev.data.palletId!]!;
  assert.equal(p.damaged, true);
  // the pallet was picked and loaded while the card was held at a background site
  const t = Object.values(h.s.trucks)[0]!;
  const sh = h.s.shipments[t.shipmentId]!;
  p.loc = { kind: 'truck', truckId: t.id };
  sh.damagedShipped = 1;
  const cash = h.s.economy.cash;
  assert.ok(h.cmd.resolveEvent(ev.id, 'repack').ok);
  assert.equal(h.s.economy.cash, cash - ECONOMY.repackCost);
  assert.equal(p.damaged, false);
  assert.equal(sh.damagedShipped, 0, 'no claim on delivery');
});

test('an ignored decision takes its default when the timer runs out', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'peakSurge')!;
  h.run(EVENTS.decisionTimeout + 1);
  assert.equal(ev.resolved, true);
  assert.equal(ev.chosen, ev.defaultOption);
});

test('accepting a rush order books a rush shipment', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'rushOrder')!;
  assert.ok(ev, 'there is stock to sell');
  h.cmd.resolveEvent(ev.id, 'accept');
  const rush = Object.values(h.s.shipments).filter((sh) => sh.priority === 'rush');
  assert.equal(rush.length, 1);
  assert.ok(rush[0]!.revenue > 0);
  // the card promises the window the booking really gets
  const minutes = Number(ev.message.match(/leave within (\d+) min/)![1]);
  assert.equal((rush[0]!.deadline - rush[0]!.eta - rush[0]!.transitTime) / SIM_SECONDS_PER_GAME_MINUTE, minutes);
});

test('traffic delays and early arrivals move the shipment’s ETA with the truck’s', () => {
  const h = harness();
  quiet(h.s);
  const id = scheduleInbound(h.ctx(), { etaMinutes: 30 })!;
  const sh = h.s.shipments[id]!;
  const t = h.s.trucks[sh.truckId!]!;
  const booked = t.eta;
  assert.equal(sh.eta, booked);
  const ev = triggerEvent(h.ctx(), 'trafficDelay')!;
  assert.equal(ev.data.truckId, t.id, 'the only truck on the road');
  assert.ok(t.eta > booked, 'delayed');
  assert.equal(sh.eta, t.eta, 'tracking shows the new arrival');
  h.cmd.resolveEvent(ev.id, 'expedite');
  assert.equal(sh.eta, t.eta, 'and the rerouted one');
  // a delayed truck is never early; a second booking is the only one still on schedule
  const id2 = scheduleInbound(h.ctx(), { etaMinutes: 30 })!;
  const sh2 = h.s.shipments[id2]!;
  const t2 = h.s.trucks[sh2.truckId!]!;
  const early = triggerEvent(h.ctx(), 'earlyArrival')!;
  assert.equal(early.data.truckId, t2.id);
  h.cmd.resolveEvent(early.id, 'accept');
  assert.equal(t2.spawnAt, h.s.time);
  assert.equal(sh2.eta, t2.eta, 'and the early one');
});

test('a damaged pallet can be repacked', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'damagedPallet')!;
  const p = h.s.pallets[ev.data.palletId!]!;
  assert.equal(p.damaged, true);
  h.cmd.resolveEvent(ev.id, 'repack');
  assert.equal(p.damaged, false);
});

test('a paid option that would pass the credit line is refused and the card stays open; the free default still works', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'dockFault')!;
  assert.equal(ev.options.find((o) => o.id === 'repair')?.cost, 800, 'the option carries its price');
  assert.equal(ev.options.find((o) => o.id === 'schedule')?.cost, undefined, 'the default is free');
  const cash = CREDIT_LIMIT + 300;
  h.s.economy.cash = cash;
  const r = h.cmd.resolveEvent(ev.id, 'repair');
  assert.equal(r.ok, false);
  assert.equal(r.message, 'That would pass the $15,000 credit line; $300 of credit is left.');
  assert.equal(ev.resolved, false, 'the decision is still open');
  assert.equal(h.s.economy.cash, cash, 'nothing was charged');
  assert.ok(h.cmd.resolveEvent(ev.id, 'schedule').ok, 'the free option is always there');
  h.run(TICK);
  assert.equal(h.s.gameOver, false, 'the click did not end the run');
  // the other paid options carry their prices too
  const mismatch = triggerEvent(h.ctx(), 'inventoryMismatch')!;
  assert.equal(mismatch.options.find((o) => o.id === 'recount')?.cost, ECONOMY.recountCost);
  assert.ok((mismatch.options.find((o) => o.id === 'writeoff')?.cost ?? 0) > 0);
  assert.equal(mismatch.options.find((o) => o.id === 'ignore')?.cost, undefined);
});

test('inventory mismatch: a recount corrects the records', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'inventoryMismatch')!;
  const p = h.s.pallets[ev.data.palletId!]!;
  assert.ok(p.recordedUnits > p.units);
  h.cmd.resolveEvent(ev.id, 'recount');
  assert.ok(h.run(240, () => p.recordedUnits === p.units), 'a forklift scanned it');
});
