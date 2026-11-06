/**
 * Notices that lead somewhere: late deliveries and the storage alert link to the
 * tab that deals with their cause (the alert names stock left by clients who
 * have gone when it fills much of the racks), the low-cash warning fires once a day, and
 * the Overview's bottleneck list names blocked forklifts while holding back the
 * guided shift's trucks until the tutorial reaches them.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fillRacks, harness, quiet } from './harness';
import { deliverInbound, deliverOutbound, lateLink } from '../src/game/systems/shipmentSystem';
import { nextShiftWages } from '../src/game/systems/economySystem';
import { bottlenecks } from '../src/game/ui-model/views';
import { spareConveyorDock } from '../src/game/ui-model/capacity';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_STEP } from '../src/game/systems/progressionSystem';
import { CREDIT_LIMIT, DAY_SIM_SECONDS, SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { Network } from '../src/game/simulation/Network';
import { DELAY_NOTICE_MIN } from '../src/game/config/delays';
import { NOTIFICATION_CAP, notify, record } from '../src/game/simulation/helpers';
import type { SimEffect } from '../src/types/game';

const CASH_TITLE = 'Cash is running low';

/** The cash warning is the company's, raised by the network after every site has ticked, so these tests drive a network over the harness state. */
function network(h: ReturnType<typeof harness>) {
  const n = new Network([h.s]);
  const run = (seconds: number) => {
    for (let i = 0, k = Math.round(seconds / TICK); i < k; i++) n.tick();
  };
  return { n, run };
}

test('a late inbound delivery held up by the docks links to Upgrades', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  sh.picked = sh.totalPallets;
  sh.deadline = h.s.time - 10;
  sh.delays = { dock: 40 * SIM_SECONDS_PER_GAME_MINUTE };
  assert.equal(lateLink(sh), 'upgrades');
  deliverInbound(h.ctx(), sh, t);
  const n = h.s.notifications.find((x) => x.title === `${sh.id} delivered`);
  assert.ok(n, 'the delivery was announced');
  assert.equal(n.severity, 'warning');
  assert.equal(n.link, 'upgrades');
  assert.match(n.body, /lost 40 min waiting for a free dock/);
  assert.deepEqual(n.entity, { kind: 'shipment', id: sh.id });
  const toast = h.sim.effects.find((fx): fx is Extract<SimEffect, { type: 'toast' }> => fx.type === 'toast' && fx.title === `${sh.id} delivered`);
  assert.ok(toast, 'it still toasts');
  assert.equal(toast.link, 'upgrades');
});

test('a late outbound delivery links by its main delay: Staff for the gate, nowhere for the road', () => {
  const h = harness();
  quiet(h.s);
  const gate = h.s.shipments['SHP-78437']!;
  gate.deadline = h.s.time - 10;
  gate.delays = { gate: 20 * SIM_SECONDS_PER_GAME_MINUTE, dock: 5 * SIM_SECONDS_PER_GAME_MINUTE };
  deliverOutbound(h.ctx(), gate);
  const gn = h.s.notifications.find((x) => x.title.startsWith(`${gate.id} delivered`))!;
  assert.equal(gn.link, 'staff');
  assert.match(gn.body, /queuing at the gate/);

  const road = h.s.shipments['SHP-78431']!;
  road.deadline = h.s.time - 10;
  road.delays = { road: 30 * SIM_SECONDS_PER_GAME_MINUTE };
  deliverOutbound(h.ctx(), road);
  const rn = h.s.notifications.find((x) => x.title.startsWith(`${road.id} delivered`))!;
  assert.equal(rn.link, undefined, 'nothing on the site fixes road traffic');
  assert.match(rn.body, /stuck in traffic on the road/);
});

test('a delay too short to name carries no link, and an on-time delivery never does', () => {
  const h = harness();
  quiet(h.s);
  const brief = h.s.shipments['SHP-78437']!;
  brief.deadline = h.s.time - 10;
  brief.delays = { dock: (DELAY_NOTICE_MIN - 1) * SIM_SECONDS_PER_GAME_MINUTE };
  assert.equal(lateLink(brief), undefined);
  deliverOutbound(h.ctx(), brief);
  const bn = h.s.notifications.find((x) => x.title.startsWith(`${brief.id} delivered`))!;
  assert.equal(bn.link, undefined);
  assert.doesNotMatch(bn.body, /lost/);

  const onTime = h.s.shipments['SHP-78431']!;
  onTime.deadline = h.s.time + 1000;
  onTime.delays = { dock: 60 * SIM_SECONDS_PER_GAME_MINUTE }; // waited, but still made it
  deliverOutbound(h.ctx(), onTime);
  const on = h.s.notifications.find((x) => x.title.startsWith(`${onTime.id} delivered`))!;
  assert.equal(on.severity, 'success');
  assert.equal(on.link, undefined);
  assert.doesNotMatch(on.body, /claims/, 'no damaged pallets, no claims');
});

test('a delivery on time, or a collection, names the claims for damaged pallets it shipped', () => {
  const h = harness();
  quiet(h.s);
  const order = h.s.shipments['SHP-78431']!;
  order.deadline = h.s.time + 1000;
  order.loaded = order.totalPallets;
  order.damagedShipped = 2;
  deliverOutbound(h.ctx(), order);
  assert.equal(order.penaltyCharged, 440);
  const on = h.s.notifications.find((x) => x.title.startsWith(`${order.id} delivered`))!;
  assert.match(on.body, /^\d+\/\d+ pallets on time\. \+\$[\d,]+, damage claims −\$440 \(2 damaged pallets\)$/);

  const collection = h.s.shipments['SHP-78437']!;
  collection.collection = true;
  collection.loaded = collection.totalPallets;
  collection.damagedShipped = 1;
  deliverOutbound(h.ctx(), collection);
  const n = h.s.notifications.find((x) => x.title === `${collection.id} collected`)!;
  assert.match(n.body, /\. Handling fee \+\$[\d,]+, damage claims −\$220 \(1 damaged pallet\)$/);
});

test('a delivery on time and in full is routine: in the bell already read, with no toast or chime, while its +$ still floats up', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2481']!;
  const inbound = h.s.shipments[t.shipmentId]!;
  inbound.picked = inbound.totalPallets;
  inbound.deadline = h.s.time + 1000;
  const fx = h.sim.effects.length;
  deliverInbound(h.ctx(), inbound, t);
  const order = h.s.shipments['SHP-78431']!;
  order.deadline = h.s.time + 1000;
  order.loaded = order.totalPallets;
  deliverOutbound(h.ctx(), order);
  for (const id of [inbound.id, order.id]) {
    const n = h.s.notifications.find((x) => x.title.startsWith(`${id} delivered`));
    assert.ok(n, `${id} is in the bell`);
    assert.equal(n.read, true, 'filed as read, so the bell does not count it');
    assert.equal(n.severity, 'success');
    assert.deepEqual(n.entity, { kind: 'shipment', id }, 'it still leads to the shipment');
  }
  const after = h.sim.effects.slice(fx);
  assert.ok(!after.some((e) => e.type === 'toast'), 'no toast');
  assert.ok(!after.some((e) => e.type === 'sound' && e.id === 'chime'), 'no chime');
  assert.ok(after.some((e) => e.type === 'float' && e.tone === 'good'), 'the +$ floats up in the world');
  assert.ok(after.some((e) => e.type === 'sound' && e.id === 'cash'), 'and the till rings');
});

test('a short, late or damaged delivery is still news: unread, with a toast', () => {
  const h = harness();
  quiet(h.s);
  const short = h.s.shipments['SHP-78431']!;
  short.deadline = h.s.time + 1000;
  short.loaded = short.totalPallets - 1;
  deliverOutbound(h.ctx(), short);
  const claims = h.s.shipments['SHP-78437']!;
  claims.deadline = h.s.time + 1000;
  claims.loaded = claims.totalPallets;
  claims.damagedShipped = 1;
  deliverOutbound(h.ctx(), claims);
  for (const id of [short.id, claims.id]) {
    const n = h.s.notifications.find((x) => x.title.startsWith(`${id} delivered`))!;
    assert.equal(n.read, false, `${id} counts in the bell`);
    assert.ok(h.sim.effects.some((e) => e.type === 'toast' && e.title.startsWith(`${id} delivered`)), `${id} toasts`);
  }
});

test('a full bell lets the oldest read notices go first, so routine records never push out unread news', () => {
  const h = harness();
  quiet(h.s);
  h.s.notifications = [];
  const ctx = h.ctx();
  notify(ctx, 'warning', 'Low stock: Packing Tape');
  for (let i = 0; i < NOTIFICATION_CAP + 20; i++) record(ctx, 'success', `Routine ${i}`);
  notify(ctx, 'critical', 'Storage full');
  assert.equal(h.s.notifications.length, NOTIFICATION_CAP);
  assert.deepEqual(
    h.s.notifications.filter((n) => !n.read).map((n) => n.title),
    ['Storage full', 'Low stock: Packing Tape'],
    'both unread notices are kept, newest first',
  );
  assert.equal(h.s.notifications.at(-2)!.title, 'Routine 22', 'the oldest routine records went');
  // a bell full of unread news drops the oldest of those only when nothing read is left to drop
  h.s.notifications = [];
  for (let i = 0; i < NOTIFICATION_CAP; i++) notify(ctx, 'warning', `News ${i}`);
  record(ctx, 'success', 'Routine');
  assert.equal(h.s.notifications.length, NOTIFICATION_CAP);
  assert.ok(!h.s.notifications.some((n) => n.title === 'Routine'), 'the routine record gives way');
  notify(ctx, 'warning', 'News later');
  assert.equal(h.s.notifications[0]!.title, 'News later');
  assert.ok(!h.s.notifications.some((n) => n.title === 'News 0'), 'the oldest news goes once the bell holds nothing else');
});

test('the storage alert links to Upgrades', () => {
  const h = harness();
  quiet(h.s);
  fillRacks(h);
  assert.ok(h.run(3, () => h.s.notifications.some((n) => /^Storage/.test(n.title))), 'the alert fired');
  const n = h.s.notifications.find((x) => /^Storage/.test(x.title))!;
  assert.equal(n.link, 'upgrades');
  assert.deepEqual(n.entity, { kind: 'warehouse', id: 'site' });
  assert.match(n.body, /Expand storage or ship more out\./);
});

test('when stock left by clients who have gone fills much of the racks, the storage alert says so instead of "ship more out"', () => {
  const h = harness();
  quiet(h.s);
  const metro = Object.values(h.s.contracts.active).find((c) => c.client === 'Metro Builders')!;
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  // helmets were only Metro Builders': nothing can ship them out
  const left = fillRacks(h, 'HLM-Y').length;
  assert.ok(h.run(3, () => h.s.notifications.some((n) => /^Storage/.test(n.title))), 'the alert fired');
  const n = h.s.notifications.find((x) => /^Storage/.test(x.title))!;
  assert.doesNotMatch(n.body, /ship more out/);
  const m = /^Put-aways slow down .*\. (\d+) pallets in the racks were left by clients who have gone: they collect them a truckload at a time, or sign a client who stocks those products\. Expand storage meanwhile\.$/.exec(n.body);
  assert.ok(m, n.body);
  assert.ok(Number(m[1]) >= left, `${m[1]} counts the ${left} helmet pallets (and Metro Builders' gloves)`);
  assert.equal(n.link, 'upgrades');
});

test('the cash warning fires once when cash drops under a shift of wages, and again only a day later', () => {
  const h = harness();
  quiet(h.s);
  const { run } = network(h);
  const count = () => h.s.notifications.filter((n) => n.title === CASH_TITLE).length;
  const need = nextShiftWages(h.s);
  assert.ok(need > 500 && need < 5000, `a shift's wages come to $${need}`);
  h.s.economy.cash = Math.ceil(need) + 500;
  run(2);
  assert.equal(count(), 0, 'enough for the next shift: no warning');
  assert.equal(h.s.cashWarnedAt, -1);

  h.s.economy.cash = Math.floor(need) - 1;
  run(2);
  assert.equal(count(), 1);
  const n = h.s.notifications.find((x) => x.title === CASH_TITLE)!;
  assert.equal(n.severity, 'warning');
  assert.equal(n.link, 'performance');
  assert.equal(n.entity, null);
  assert.match(n.body, /\$[\d,]+ in the account against \$[\d,]+ for the next shift's wages\./);
  assert.ok(h.s.cashWarnedAt >= 0 && h.s.cashWarnedAt <= h.s.time);
  const warnedAt = h.s.cashWarnedAt;

  // the opening loads on the road pay out within the minute, so keep the balance short by hand
  h.s.economy.cash = Math.floor(need) - 1;
  run(30);
  assert.ok(h.s.economy.cash < need, 'still short');
  assert.equal(count(), 1, 'still short, but warned already today');
  assert.equal(h.s.cashWarnedAt, warnedAt);

  h.s.cashWarnedAt = h.s.time - DAY_SIM_SECONDS - 1;
  h.s.economy.cash = Math.floor(need) - 1;
  run(2);
  assert.equal(count(), 2, 'a day on, it warns again');
});

test('the cash warning stays quiet during the guided shift and once the game is over', () => {
  const tut = harness({ tutorial: true });
  quiet(tut.s);
  tut.s.economy.cash = 0;
  network(tut).run(5);
  assert.equal(tut.s.tutorial.active, true);
  assert.equal(tut.s.notifications.filter((n) => n.title === CASH_TITLE).length, 0);
  assert.equal(tut.s.cashWarnedAt, -1);

  const over = harness();
  quiet(over.s);
  over.s.economy.cash = CREDIT_LIMIT - 1;
  network(over).run(3);
  assert.equal(over.s.gameOver, true);
  assert.equal(over.s.notifications.filter((n) => n.title === CASH_TITLE).length, 0);
  assert.equal(over.s.cashWarnedAt, -1);
});

test('with two sites the warning is one for the company and counts both sites\' wages', () => {
  const h = harness();
  quiet(h.s);
  const { n, run } = network(h);
  n.progress.level = 2;
  h.s.economy.cash = 100_000;
  assert.ok(n.openSite('riverside').ok);
  const riverside = n.states.find((st) => st.siteId === 'riverside')!;
  quiet(riverside);
  const own = Math.floor(nextShiftWages(h.s));
  const both = Math.ceil(n.states.reduce((sum, st) => sum + nextShiftWages(st), 0));
  assert.ok(both > own + 100, 'the second site has its own payroll');
  const warnings = () => n.states.flatMap((st) => st.notifications.filter((x) => x.title === CASH_TITLE));
  // enough for Southfield's shift alone, not for both sites
  h.s.economy.cash = own + 50;
  run(2);
  assert.equal(warnings().length, 1, 'one warning for the company, not one per site');
  const quoted = Number(/against \$([\d,]+) for/.exec(warnings()[0]!.body)![1]!.replace(/,/g, ''));
  assert.equal(quoted, both, 'it quotes the wages of every site together');
  assert.ok(h.s.cashWarnedAt >= 0);
  for (const st of n.states) assert.equal(st.cashWarnedAt, h.s.cashWarnedAt, `${st.siteId} keeps the time of the warning`);
  h.s.economy.cash = own + 50;
  run(30);
  assert.equal(warnings().length, 1, 'still one that day');
});

test('going below zero and then deep into the credit line each raise one critical notice, once per crossing', () => {
  const h = harness();
  quiet(h.s);
  const { run } = network(h);
  const titles = () => h.s.notifications.filter((x) => x.severity === 'critical').map((x) => x.title);
  h.s.economy.cash = 50;
  run(2);
  assert.deepEqual(titles(), [], 'in the black: nothing');
  h.s.economy.cash = -1;
  run(2);
  assert.deepEqual(titles(), ['Cash is below zero']);
  const n = h.s.notifications.find((x) => x.title === 'Cash is below zero')!;
  assert.equal(n.link, 'performance');
  assert.match(n.body, /allows \$15,000 of credit and freezes the account at −\$15,000/);
  assert.match(n.body, /\$14,999 of credit is left\./);
  h.s.economy.cash = -9000;
  run(30);
  assert.deepEqual(titles(), ['Cash is below zero'], 'still overdrawn: not told again');
  h.s.economy.cash = -10_001;
  run(2);
  assert.deepEqual(titles(), ['Credit line nearly used up', 'Cash is below zero']);
  const deep = h.s.notifications.find((x) => x.title === 'Credit line nearly used up')!;
  assert.match(deep.body, /^\$4,999 of the \$15,000 credit line is left; below −\$15,000 the bank freezes the account\./);
  // back in the black and overdrawn again: a new crossing
  h.s.economy.cash = 2000;
  run(2);
  h.s.economy.cash = -5;
  run(2);
  assert.equal(titles().filter((t) => t === 'Cash is below zero').length, 2);
  // the daily low-cash warning says how much of the line is left once overdrawn (the earlier one came at +$50)
  h.s.cashWarnedAt = h.s.time - DAY_SIM_SECONDS - 1;
  h.s.economy.cash = -5;
  run(2);
  const low = h.s.notifications.find((x) => x.title === CASH_TITLE)!;
  assert.match(low.body, /^−\$5 in the account against .+ \$14,995 of the \$15,000 credit line is left\.$/);
  // a save loaded in debt is not a crossing
  h.s.economy.cash = -12_000;
  const m = new Network([h.s]);
  for (let i = 0; i < 60; i++) m.tick();
  assert.equal(titles().length, 3, 'nothing new on load');
});

test('cash hovering at a credit threshold (a sale, then wages) is told once, not at every crossing', () => {
  const h = harness();
  quiet(h.s);
  const { run } = network(h);
  const titles = () => h.s.notifications.filter((x) => x.severity === 'critical').map((x) => x.title);
  h.s.economy.cash = -10_001;
  run(2);
  assert.deepEqual(titles(), ['Credit line nearly used up']);
  for (const cash of [-9_990, -10_010, -9_500, -10_200]) {
    h.s.economy.cash = cash;
    run(2);
  }
  assert.deepEqual(titles(), ['Credit line nearly used up'], 'told once while it hovers near the limit');
  h.s.economy.cash = -8_000;
  run(2);
  h.s.economy.cash = -10_050;
  run(2);
  assert.deepEqual(titles(), ['Credit line nearly used up', 'Credit line nearly used up'], 'clear of it and back: a new crossing');
  h.s.economy.cash = 300;
  run(2);
  for (const cash of [-40, 600, -20]) {
    h.s.economy.cash = cash;
    run(2);
  }
  assert.equal(titles().filter((t) => t === 'Cash is below zero').length, 0, 'a few hundred either side of zero is not news');
});

test('a forklift blocked for more than 20 s is a bottleneck; a brief hold-up, a charging or a broken one is not', () => {
  const h = harness();
  quiet(h.s);
  const f = h.s.forklifts['FL-01']!;
  const item = () => bottlenecks(h.s).find((b) => b.id === 'blocked:FL-01');
  f.status = 'blocked';
  f.blockedFor = 5;
  assert.equal(item(), undefined);
  f.blockedFor = 25;
  const b = item();
  assert.ok(b, 'listed');
  assert.equal(b.tone, 'warn');
  // in the words of its panel (ui-model/waiting.ts): what it waits for, and what to do when there is something
  assert.equal(b.title, 'FL-01: held up for 25 s');
  assert.equal(b.detail, 'It drives on once the way ahead clears.');
  assert.deepEqual(b.entity, { kind: 'forklift', id: 'FL-01' });
  // held up behind a forklift that has broken down: it says so, and when it is back
  const o = h.s.forklifts['FL-02']!;
  f.blockedBy = o.id;
  o.brokenUntil = h.s.time + 90;
  assert.match(item()!.detail, /^FL-02 has broken down in its way and is back in service at \d\d:\d\d/);
  o.brokenUntil = 0;
  f.blockedBy = null;
  f.status = 'charging';
  assert.equal(item(), undefined, 'a forklift on a charger is not stuck in traffic');
  f.status = 'blocked';
  f.brokenUntil = h.s.time + 100;
  assert.equal(item(), undefined, 'a breakdown is its own item');
  assert.ok(bottlenecks(h.s).some((x) => x.id === 'broken:FL-01'));
});

test('the yard item leaves the guided shift’s outbound truck alone until the tutorial reaches it', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  const out = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]!;
  assert.equal(out.status, 'queued');
  assert.equal(out.assignedDock, null);
  const yard = () => bottlenecks(h.s).find((b) => b.id === 'yard');
  assert.equal(h.s.tutorial.active, true);
  assert.equal(yard(), undefined, 'before the loading step the tutorial has other instructions');
  out.tutorial = true;
  h.s.tutorial.step = TUTORIAL_STEP.stock;
  assert.equal(yard(), undefined, 'the flag holds it back too');
  h.s.tutorial.step = TUTORIAL_STEP.load;
  const y = yard();
  assert.ok(y, 'at the loading step the yard item points at it');
  assert.equal(y.title, `${TUTORIAL_OUTBOUND_TRUCK} is waiting for a dock`);
  assert.deepEqual(y.entity, { kind: 'truck', id: TUTORIAL_OUTBOUND_TRUCK });

  const quick = harness({ tutorial: false });
  quiet(quick.s);
  const q = bottlenecks(quick.s).find((b) => b.id === 'yard');
  assert.ok(q, 'with no tutorial the item shows from the start');
  assert.deepEqual(q.entity, { kind: 'truck', id: TUTORIAL_OUTBOUND_TRUCK });
  // a door it may use is free: assign it; every one taken: it goes to the next free, nothing to assign
  assert.match(q.detail, /Assign a dock/);
  for (const d of Object.values(quick.s.docks)) {
    d.truckId ??= 'TRK-TAKEN';
    d.status = 'occupied';
  }
  const busy = bottlenecks(quick.s).find((b) => b.id === 'yard')!;
  assert.doesNotMatch(busy.detail, /Assign a dock/);
  assert.match(busy.detail, /Every door they may use is taken: they go to the next one free/);
});

test('order trucks queueing while a second conveyor door stands free: the yard item says that door could load orders (a classic site; never a hub)', () => {
  // a parcel hub's inbound doors are in its north wall for good: none is spare there
  const base = createInitialState({ tutorial: false, seed: 20481 });
  const hub = createSiteState('riverside', { seed: 20481, time: 0, tick: 0, day: 1, cash: 50000, reputation: 80, progress: base.progress });
  assert.ok(Object.values(hub.docks).filter((d) => d.conveyor === 'fitted').length >= 2 && hub.building?.hub);
  assert.equal(spareConveyorDock(hub), undefined, 'a hub keeps every conveyor door');
  // a classic building (a career from before the hub) with two of its three doors on conveyors
  const s = createInitialState({ tutorial: false, seed: 20481, start: 'classic' });
  for (const d of Object.values(s.docks)) Object.assign(d, d.id === 'D1' ? { mode: 'outbound' } : { conveyor: 'fitted', mode: 'inbound', beltAt: 0 });
  const belts = Object.values(s.docks).filter((d) => d.conveyor === 'fitted');
  assert.equal(belts.length, 2);
  assert.equal(spareConveyorDock(s)?.number, Math.max(...belts.map((d) => d.number)));
  // both order doors taken, an order truck waiting in staging, the conveyor doors free
  for (const d of Object.values(s.docks)) if (!d.conveyor) Object.assign(d, { truckId: 'TRK-TAKEN', status: 'occupied' });
  const t = Object.values(s.trucks).find((x) => x.direction === 'outbound') ?? Object.values(s.trucks)[0]!;
  Object.assign(t, { direction: 'outbound', spawned: true, status: 'queued', assignedDock: null, stall: 0 });
  const y = bottlenecks(s).find((b) => b.id === 'yard')!;
  assert.match(y.detail, /Every door they may use is taken/);
  assert.ok(y.detail.includes(`Dock ${spareConveyorDock(s)!.number} has a conveyor, so it takes deliveries only: with the conveyor taken out (its panel) it loads orders too`), y.detail);
  // with one conveyor door only, there is none to spare
  delete spareConveyorDock(s)!.conveyor;
  assert.equal(spareConveyorDock(s), undefined);
  assert.doesNotMatch(bottlenecks(s).find((b) => b.id === 'yard')!.detail, /has a conveyor/);
});
