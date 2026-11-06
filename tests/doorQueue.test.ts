/**
 * The door queues in the capacity forecast (systems/dockQueue.ts, systems/capacityForecast.ts): how long a truck is
 * likely to wait for a door at the rush, each direction at the doors it may use. It must queue more with more trucks
 * and less with more doors, put a conveyor door on deliveries only, pool doors open to both, stay finite, name the
 * doors only when the queue is high and nothing else is at the mark, advise only what the site can do, and never
 * touch the game.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { classicUnit, harness, quiet } from './harness';
import { capacityForecast, type CapacityForecast } from '../src/game/systems/capacityForecast';
import { DOOR_QUEUE, doorQueues, doorStreams, erlangC, queueWait, type DirectionQueue } from '../src/game/systems/dockQueue';
import { capacityView, offerCapacity, shortRows } from '../src/game/ui-model/capacity';
import { upgradeImpact } from '../src/game/ui-model/upgradeImpact';
import { bottlenecks, yardWhy } from '../src/game/ui-model/views';
import { afterAction, type DecisionNote } from '../src/game/ui-model/dayReport';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { Simulation } from '../src/game/simulation/Simulation';
import type { ContractTerms, GameState, Truck } from '../src/types/game';

const queueOf = (f: CapacityForecast, dir: 'inbound' | 'outbound'): DirectionQueue | undefined => f.dimensions.find((d) => d.id === 'docks')?.queue?.find((q) => q.direction === dir);

function terms(inPerDay: number, outPerDay: number, pallets: [number, number] = [4, 8]): ContractTerms {
  return { inPerDay, outPerDay, pallets, truckKinds: ['box'], expressShare: 0.2, unloadWindow: 75, loadWindow: 42, rateIn: 40, rateOut: 60, sla: 0.8, termDays: 3 };
}

/** The van unit as careers before the parcel hub had it: one door with a conveyor for deliveries, one door for orders. */
function unit(): GameState {
  const s = classicUnit(createInitialState({ tutorial: false, seed: 5, start: 'unit' }));
  quiet(s);
  return s;
}

test('Erlang C and the wait: textbook values, more load waits more, a door more waits less, finite everywhere', () => {
  assert.ok(Math.abs(erlangC(1, 0.5) - 0.5) < 1e-12, 'one server at 50%: half the arrivals wait');
  assert.ok(Math.abs(erlangC(2, 1) - 1 / 3) < 1e-12, 'two servers at 50%: a third wait');
  assert.equal(erlangC(2, 2), 1);
  assert.equal(erlangC(3, 0), 0);
  let last = -1;
  for (let lambda = 0; lambda <= 30; lambda += 0.5) {
    const w = queueWait(1, lambda, 12, DOOR_QUEUE).wait;
    assert.ok(Number.isFinite(w) && w >= last - 1e-9, `nondecreasing in the trucks an hour (${lambda}: ${w} after ${last})`);
    assert.ok(w <= DOOR_QUEUE.horizon, 'never past the rush');
    last = w;
  }
  for (const lambda of [2, 5, 8, 12]) {
    const ws = [1, 2, 3, 4, 5].map((c) => queueWait(c, lambda, 15, DOOR_QUEUE).wait);
    for (let i = 1; i < ws.length; i++) assert.ok(ws[i]! <= ws[i - 1]! + 1e-9, `another door never waits longer (${lambda}/h: ${ws.join(', ')})`);
  }
  assert.deepEqual(queueWait(0, 3, 10, DOOR_QUEUE).wait, DOOR_QUEUE.horizon, 'no door at all: the whole rush');
  assert.equal(queueWait(2, 0, 10, DOOR_QUEUE).wait, 0, 'no trucks: no wait');
});

test('one door each way: orders queue in the rush well below the mark (trucks in bunches), and the line says so', () => {
  const s = unit();
  const f = capacityForecast(s);
  const out = queueOf(f, 'outbound')!;
  assert.equal(out.doors, 1);
  assert.ok(out.utilisation < 0.85, `under the mark: ${out.utilisation}`);
  // the unit's opening clients bring about 22 orders a day: a few minutes' wait a truck at the rush
  assert.ok(out.waitMinutes > DOOR_QUEUE.assignMinutes, `some queue: ${out.waitMinutes}`);
  // more orders at the same door: a longer wait, and from the mark up a line in the tab
  const busy = capacityForecast(s, { add: { terms: terms(4, 14), skus: s.activeSkus.slice(0, 2) } });
  const b = queueOf(busy, 'outbound')!;
  assert.ok(b.waitMinutes > out.waitMinutes, `${b.waitMinutes} > ${out.waitMinutes}`);
  assert.notEqual(b.risk, 'low');
  assert.equal(b.cause, b.utilisation >= 0.85 ? 'doors' : 'bunching');
  const v = capacityView(s, busy);
  assert.ok(v.doorQueues.some((l) => l.direction === 'outbound' && /Order door: trucks likely to wait/.test(l.text) && /estimate/.test(l.text)), JSON.stringify(v.doorQueues));
  // the bar's note tells a share of door time from a queue
  assert.match(v.rows.find((r) => r.id === 'docks')!.note, /queue/);
});

test('doors open to both are one pool: two shared doors queue less than one for each direction', () => {
  const ins = { trucksPerHour: 4, minutesPerTruck: 9 };
  const outs = { trucksPerHour: 4, minutesPerTruck: 18 };
  const split = doorQueues({ inOnly: 1, outOnly: 1, both: 0 }, ins, outs, DOOR_QUEUE);
  const pooled = doorQueues({ inOnly: 0, outOnly: 0, both: 2 }, ins, outs, DOOR_QUEUE);
  const w = (q: DirectionQueue[], d: string) => q.find((x) => x.direction === d)!.waitMinutes;
  assert.ok(pooled.every((q) => q.shared), 'a pool');
  assert.equal(w(pooled, 'inbound'), w(pooled, 'outbound'), 'one queue for both');
  assert.ok(w(pooled, 'outbound') < w(split, 'outbound'), `orders wait less in the pool (${w(pooled, 'outbound')} < ${w(split, 'outbound')})`);
  // a third door kept to orders: orders wait less, deliveries (which may not use it) no less than with the pool of two
  const mixed = doorQueues({ inOnly: 0, outOnly: 1, both: 2 }, ins, outs, DOOR_QUEUE);
  assert.ok(w(mixed, 'outbound') <= w(pooled, 'outbound') + 1e-9);
  for (const q of [...split, ...pooled, ...mixed]) for (const k of ['waitMinutes', 'utilisation', 'waitChance'] as const) assert.ok(Number.isFinite(q[k]), `${k} finite`);
});

test('a conveyor door takes deliveries only: a second one does not touch the order queue; a door kept to orders does', () => {
  const t = [terms(10, 12)];
  const one = doorStreams(t, { conveyor: 1, inOnly: 0, outOnly: 1, both: 0 });
  const two = doorStreams(t, { conveyor: 2, inOnly: 0, outOnly: 1, both: 0 });
  const q1 = doorQueues(one.doors, one.inbound, one.outbound, DOOR_QUEUE);
  const q2 = doorQueues(two.doors, two.inbound, two.outbound, DOOR_QUEUE);
  const w = (q: DirectionQueue[], d: string) => q.find((x) => x.direction === d)!.waitMinutes;
  assert.equal(w(q2, 'outbound'), w(q1, 'outbound'), 'orders: unchanged');
  assert.ok(w(q2, 'inbound') <= w(q1, 'inbound'), 'deliveries: no longer');
  const more = doorStreams(t, { conveyor: 1, inOnly: 0, outOnly: 2, both: 0 });
  assert.ok(w(doorQueues(more.doors, more.inbound, more.outbound, DOOR_QUEUE), 'outbound') < w(q1, 'outbound'), 'another order door: shorter');
  // a conveyor door unloads quicker than a forklift: a delivery holds it a shorter time
  const fork = doorStreams(t, { conveyor: 0, inOnly: 1, outOnly: 1, both: 0 });
  assert.ok(one.inbound.minutesPerTruck < fork.inbound.minutesPerTruck);
});

test('the forecast’s door streams are the calibration script’s: one reading of the terms', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const f = capacityForecast(s);
  const docks = Object.values(s.docks);
  const x = doorStreams(
    Object.values(s.contracts.active).filter((c) => c.status === 'active').map((c) => c.terms),
    {
      conveyor: docks.filter((d) => d.conveyor === 'fitted').length,
      inOnly: docks.filter((d) => !d.conveyor && d.mode === 'inbound').length,
      outOnly: docks.filter((d) => !d.conveyor && d.mode === 'outbound').length,
      both: docks.filter((d) => !d.conveyor && d.mode === 'any').length,
    },
  );
  const q = doorQueues(x.doors, x.inbound, x.outbound, DOOR_QUEUE);
  for (const dir of ['inbound', 'outbound'] as const) {
    const a = queueOf(f, dir)!;
    const b = q.find((k) => k.direction === dir)!;
    assert.ok(Math.abs(a.waitMinutes - b.waitMinutes) < 1e-9 && a.doors === b.doors, `${dir}: ${a.waitMinutes} vs ${b.waitMinutes}`);
  }
});

test('a door kept to one direction: deliveries lose it, orders keep theirs; the forecast follows the door panel at once', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const before = capacityForecast(s);
  const cmd = createCommands(new Simulation(s));
  const d = Object.values(s.docks).find((x) => !x.conveyor && x.mode === 'any')!;
  assert.ok(cmd.setDockMode(d.id, 'outbound').ok);
  const after = capacityForecast(s);
  assert.ok(queueOf(after, 'inbound')!.doors < queueOf(before, 'inbound')!.doors, 'one door fewer for deliveries');
  assert.ok(queueOf(after, 'inbound')!.waitMinutes >= queueOf(before, 'inbound')!.waitMinutes - 1e-9, 'deliveries wait no less');
  assert.equal(queueOf(after, 'outbound')!.doors, queueOf(before, 'outbound')!.doors, 'orders keep their doors');
});

test('another dock shortens the queue it is for, and its card says so; at the van unit no dock is offered', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  s.economy.cash = 500000;
  // load the classic doors until orders queue
  const add = { add: { terms: terms(18, 26, [6, 10]), skus: s.activeSkus.slice(0, 2) } };
  const busy = capacityForecast(s, add);
  const withDock = capacityForecast(s, { ...add, upgrade: 'extraDock' });
  assert.ok(queueOf(withDock, 'outbound')!.waitMinutes < queueOf(busy, 'outbound')!.waitMinutes);
  // the van unit: no room for a dock, and a conveyor door never stands in for an order door
  const u = unit();
  u.economy.cash = 500000;
  const f = capacityForecast(u, { add: { terms: terms(2, 20), skus: u.activeSkus.slice(0, 2) } });
  const v = capacityView(u, f);
  assert.ok(!v.actions.some((a) => a.kind === 'upgrade' && a.id === 'extraDock'), 'no dock where the building has no room for one');
  assert.ok(!/conveyor door/i.test(v.advice) || !/orders/.test(v.advice.split('conveyor door')[1] ?? ''), v.advice);
});

test('a high door queue with every limit under the mark: stretched, the doors named, a line in Needs attention; an overloaded limit keeps its name', () => {
  // two orders' doors' worth of trucks at one order door, nothing else near the mark
  const q = doorQueues({ inOnly: 1, outOnly: 1, both: 0 }, { trucksPerHour: 1, minutesPerTruck: 6 }, { trucksPerHour: 3.4, minutesPerTruck: 15 }, DOOR_QUEUE);
  const out = q.find((x) => x.direction === 'outbound')!;
  assert.equal(out.risk, 'high', `wait ${out.waitMinutes} at ${out.utilisation}`);
  // the van unit with one client sending 9 big orders a day: the order door in use about 57% of the rush, every other
  // limit under the mark, and yet a truck waits about 11 minutes
  const s = unit();
  const cs = Object.values(s.contracts.active);
  for (const c of cs.slice(1)) c.status = 'ended';
  cs[0]!.terms = { ...cs[0]!.terms, inPerDay: 1, outPerDay: 9, pallets: [12, 16] };
  const f = capacityForecast(s);
  const o = queueOf(f, 'outbound')!;
  assert.equal(o.risk, 'high', `${o.waitMinutes}`);
  assert.ok(f.dimensions.every((d) => !d.applicable || (d.utilisation ?? 0) < 0.85), 'every limit under the mark');
  assert.equal(f.status, 'stretched');
  assert.equal(f.bottleneck, 'docks');
  const v = capacityView(s, f);
  assert.equal(v.label, 'Stretched');
  assert.match(v.headline, /^Doors: trucks likely to queue for the order door at the rush \(about \d+ min each\)\.$/);
  assert.match(v.why, /come in bunches/);
  assert.match(v.advice, /no room for another dock/, 'the unit cannot have a dock: the next size is named instead');
  assert.ok(!v.actions.some((a) => a.kind === 'upgrade' && a.id === 'extraDock'));
  const orderDoor = Object.values(s.docks).find((d) => !d.conveyor && d.mode !== 'inbound')!;
  assert.ok(v.actions.some((a) => a.kind === 'look' && a.entity.kind === 'dock' && a.entity.id === orderDoor.id), 'Show the order door, not the conveyor door');
  const item = bottlenecks(s).find((b) => b.id === 'capacity');
  assert.ok(item, 'Needs attention has it');
  assert.equal(item.tone, 'info', 'a forecast, not an alarm');
  assert.deepEqual(item.entity, { kind: 'dock', id: orderDoor.id });
  assert.match(item.title, /order door$/);
  // a limit over the mark keeps its name and the queue stays a line beside it
  cs[0]!.terms = { ...cs[0]!.terms, outPerDay: 12 };
  const g = capacityForecast(s);
  assert.equal(g.status, 'overloaded');
  assert.notEqual(g.bottleneck, 'docks');
  assert.ok(capacityView(s, g).doorQueues.some((l) => l.direction === 'outbound' && l.risk === 'high'));
});

test('an offer that lengthens the order queue says so on its card; a renewal on the same terms changes nothing', () => {
  const s = unit();
  const now = capacityForecast(s);
  const o = offerCapacity(s, { add: { terms: terms(2, 18), skus: s.activeSkus.slice(0, 2) } }, now);
  assert.match(o.summary, /Order door: wait .* → .* at the rush \(estimate\)\./);
  const c = Object.values(s.contracts.active)[0]!;
  const same = capacityForecast(s, { replace: { contractId: c.id, terms: c.terms } });
  assert.deepEqual(same.dimensions.find((d) => d.id === 'docks')!.queue, now.dimensions.find((d) => d.id === 'docks')!.queue, 'the renewal replaces the terms, never adds them twice');
});

test('read only and repeatable: the same site gives the same door queues, nothing in the state or the random draws moves', () => {
  const s = unit();
  const snap = JSON.stringify(s);
  const rng = s.rng;
  const a = capacityForecast(s, { add: { terms: terms(3, 9), skus: s.activeSkus.slice(0, 1) } });
  for (let i = 0; i < 50; i++) capacityForecast(s, { upgrade: 'extraDock' });
  const b = capacityForecast(s, { add: { terms: terms(3, 9), skus: s.activeSkus.slice(0, 1) } });
  assert.deepEqual(a, b);
  assert.equal(JSON.stringify(s), snap);
  assert.equal(s.rng, rng);
  // the game's speed is no input (it is not in the state the forecast reads), and neither is the clock: an hour on
  // with nothing signed or built, the same queues
  s.time += 360;
  assert.deepEqual(capacityForecast(s, { add: { terms: terms(3, 9), skus: s.activeSkus.slice(0, 1) } }).dimensions.find((d) => d.id === 'docks')!.queue, a.dimensions.find((d) => d.id === 'docks')!.queue);
});

test('the upgrade card for a dock where orders queue names the shorter wait', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  s.economy.cash = 500000;
  // sign a heavy client so the doors queue, then read the dock's card
  const c = Object.values(s.contracts.active)[0]!;
  c.terms = terms(20, 30, [6, 10]);
  const f = capacityForecast(s);
  const g = capacityForecast(s, { upgrade: 'extraDock' });
  const eased = (['inbound', 'outbound'] as const).some((d) => queueOf(f, d)!.risk !== 'low' && queueOf(f, d)!.waitMinutes - queueOf(g, d)!.waitMinutes >= 2);
  const card = upgradeImpact(s, 'extraDock');
  assert.ok(queueOf(g, 'outbound')!.waitMinutes < queueOf(f, 'outbound')!.waitMinutes, 'a shorter wait for orders');
  // the card names the wait when it moves by two minutes or more from a queue worth a line, and not otherwise
  if (eased) assert.match(card.load, /Wait for (the|an|a) (order |delivery )?door at the rush: .* → .*\(estimate\)\./);
  else assert.doesNotMatch(card.load, /Wait for/);
  // with the doors pushed hard, it does
  c.terms = terms(40, 60, [6, 10]);
  assert.match(upgradeImpact(s, 'extraDock').load, /Wait for .* door at the rush/);
});

test('the day report after another dock: the door wait it was to shorten beside the share, and still no claim of cause', () => {
  const s = unit();
  const rec = (day: number, dock: number, shipments: number, late: number) => ({ day, revenue: 1000, costs: 500, penalties: 0, shipments, late, delays: { dock: dock * 6 }, xp: 0 });
  s.economy.days.push(rec(4, 130, 30, 5), rec(5, 90, 31, 3), rec(6, 40, 33, 1));
  const note: DecisionNote = { session: 1, siteId: 'southfield', upgrade: 'extraDock', name: 'Additional loading dock', day: 5, expects: [{ id: 'docks', a: 92, b: 74 }], waits: 'Wait for the order door at the rush: about 9 min → a few minutes (estimate).' };
  const [line] = afterAction([s], [note], 1, 6);
  assert.match(line!, /^Additional loading dock \(day 5\) was expected to ease doors \(92% → about 74% at the rush\) and the wait for the order door \(about 9 min → a few minutes at the rush\)\. Trucks lost 40 min to waiting for a dock on day 6/);
  assert.match(line!, /not a controlled test\.$/);
});

test('the Contracts tab folds its limits to the tightest: the bottleneck, any at the mark, three at least; every limit a press away', () => {
  const s = unit();
  const v = capacityView(s);
  const rows = v.rows.filter((r) => r.pct !== null || r.id === 'sorting');
  const short = shortRows(rows);
  assert.equal(short.length, 3, 'a quiet site: its three tightest');
  assert.ok(short.some((r) => r.bottleneck), 'the bottleneck stays in sight');
  const order = rows.map((r) => r.id);
  assert.deepEqual(short.map((r) => r.id), order.filter((id) => short.some((r) => r.id === id)), 'in the usual order');
  const top3 = [...rows].filter((r) => r.pct !== null).sort((a, b) => b.pct! - a.pct!).slice(0, 3).map((r) => r.id).sort();
  assert.deepEqual(short.map((r) => r.id).sort(), top3);
  // every limit at or past the mark stays, however many
  const many = rows.map((r) => ({ ...r, pct: r.pct === null ? null : 90 }));
  assert.equal(shortRows(many).length, many.filter((r) => r.pct !== null).length);
  // an offer's figure counts: a limit an offer takes past the mark is not folded away
  const offer = rows.map((r) => (r.id === 'charging' ? { ...r, pct: 20, after: 95 } : r));
  assert.ok(shortRows(offer).some((r) => r.id === 'charging'));
});

test('Needs attention says why trucks wait for a door: how many for how many doors of their kind, shut ones, and doors held by a truck that waits itself', () => {
  const s = unit();
  const docks = Object.values(s.docks);
  const out = docks.find((d) => !d.conveyor && d.mode !== 'inbound')!;
  const belt = docks.find((d) => d.conveyor === 'fitted')!;
  const t = (id: string, direction: 'inbound' | 'outbound', status: Truck['status'], extra: Partial<Truck> = {}) => ({ id, direction, status, assignedDock: null, waitCause: null, ...extra }) as Truck;
  s.trucks = {
    held: t('held', 'outbound', 'waiting', { assignedDock: out.id, waitCause: 'stock' }),
    a: t('a', 'outbound', 'waitingAtGate'),
    b: t('b', 'outbound', 'queued'),
  };
  out.truckId = 'held';
  assert.equal(yardWhy(s, [s.trucks.a!, s.trucks.b!]), `2 orders for 1 order door (Dock ${out.number}'s truck waits for stock). `);
  // a delivery too, with its conveyor door shut for a fault
  belt.status = 'offline';
  s.trucks.c = t('c', 'inbound', 'waitingAtGate');
  assert.equal(yardWhy(s, [s.trucks.a!, s.trucks.c]), `1 order for 1 order door (Dock ${out.number}'s truck waits for stock); 1 delivery for 1 delivery door (1 shut for a fault). `);
});

test('orders queueing at a classic site with two conveyor doors: the doors advice says one could load orders; with one, it does not', () => {
  // a classic building (a career from before the hub) with two of its three doors on conveyors; a hub's inbound doors are never spare
  const s = createInitialState({ tutorial: false, seed: 20481, start: 'classic' });
  for (const d of Object.values(s.docks)) Object.assign(d, d.id === 'D1' ? { mode: 'outbound' } : { conveyor: 'fitted', mode: 'inbound', beltAt: 0 });
  const f = capacityForecast(s);
  const docks = f.dimensions.find((d) => d.id === 'docks')!;
  docks.utilisation = 0.8;
  docks.queue = [{ direction: 'outbound', doors: 2, trucksPerHour: 6, minutesPerTruck: 20, utilisation: 0.95, waitChance: 0.8, waitMinutes: 25, risk: 'high', cause: 'doors', shared: false }];
  f.bottleneck = 'docks';
  f.status = 'stretched';
  const v = capacityView(s, f);
  assert.match(v.advice, /Dock 3 has a conveyor, so it takes deliveries only/);
  assert.doesNotMatch(v.advice, /Otherwise weigh offers/);
  delete s.docks.D3!.conveyor;
  s.docks.D3!.mode = 'any';
  assert.doesNotMatch(capacityView(s, f).advice, /has a conveyor/, 'the last conveyor door is kept');
  const base = createInitialState({ tutorial: false, seed: 20481 });
  const hub = createSiteState('riverside', { seed: 20481, time: 0, tick: 0, day: 1, cash: 50000, reputation: 80, progress: base.progress });
  const g = capacityForecast(hub);
  const hd = g.dimensions.find((d) => d.id === 'docks')!;
  hd.queue = [{ direction: 'outbound', doors: 2, trucksPerHour: 6, minutesPerTruck: 20, utilisation: 0.95, waitChance: 0.8, waitMinutes: 25, risk: 'high', cause: 'doors', shared: false }];
  g.bottleneck = 'docks';
  g.status = 'stretched';
  assert.doesNotMatch(capacityView(hub, g).advice, /has a conveyor/, 'a hub keeps its inbound doors');
});
