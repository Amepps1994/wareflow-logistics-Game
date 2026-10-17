import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { deliverOutbound } from '../src/game/systems/shipmentSystem';
import { onTimeRate } from '../src/game/systems/metricsSystem';
import { ECONOMY, REPUTATION, onTimeReputation } from '../src/game/config/balance';
import { judgedFrom } from '../src/game/systems/contractSystem';
import { adjustReputation } from '../src/game/simulation/helpers';
import { reputationToday } from '../src/game/ui-model/views';

test('an outbound order reserves stored pallets and creates pick jobs', () => {
  const h = harness();
  quiet(h.s);
  const id = scheduleOutbound(h.ctx(), { sku: 'WTR-24', pallets: 3 })!;
  const sh = h.s.shipments[id]!;
  assert.equal(sh.short, 0);
  assert.equal(sh.palletIds.length, 3);
  const picks = Object.values(h.s.tasks).filter((k) => k.type === 'pick' && k.shipmentId === id);
  assert.equal(picks.length, 3);
  for (const pid of sh.palletIds) assert.equal(h.s.pallets[pid]!.shipmentId, id);
});

test('an order for stock the warehouse does not have is counted short', () => {
  const h = harness();
  quiet(h.s);
  // nothing in the racks yet: safety helmets only arrive on TRK-2481
  const id = scheduleOutbound(h.ctx(), { sku: 'HLM-Y', pallets: 2 })!;
  const sh = h.s.shipments[id]!;
  assert.equal(sh.short, 2);
  assert.ok(h.s.notifications.some((n) => n.title === `${id} is short of stock`));
});

test('a delivery on time earns its revenue and improves the record', () => {
  const h = harness();
  quiet(h.s);
  const sh = h.s.shipments['SHP-78431']!;
  const cash = h.s.economy.cash;
  const window = h.s.metrics.onTimeWindow.length;
  assert.ok(h.run(120, () => sh.status === 'delivered'), sh.status);
  assert.equal(sh.late, false);
  assert.ok(h.s.economy.cash > cash, 'revenue booked');
  assert.ok(sh.revenueEarned >= sh.revenue);
  assert.equal(h.s.metrics.onTimeWindow.length >= window, true);
  assert.equal(h.s.metrics.onTimeWindow[h.s.metrics.onTimeWindow.length - 1], true);
});

test('a late delivery is penalised and hurts reputation', () => {
  const h = harness();
  quiet(h.s);
  const sh = h.s.shipments['SHP-78437']!;
  sh.deadline = h.s.time - 10;
  const rep = h.s.reputation;
  const rate = onTimeRate(h.s);
  deliverOutbound(h.ctx(), sh);
  assert.equal(sh.status, 'delivered');
  assert.equal(sh.late, true);
  assert.ok(sh.penaltyCharged > 0);
  assert.ok(h.s.reputation < rep);
  assert.ok(onTimeRate(h.s) < rate);
});

test('an on-time shipment adds less to reputation the nearer it is to the top', () => {
  assert.equal(onTimeReputation(50), REPUTATION.onTime, 'the full gain with plenty of room');
  assert.equal(onTimeReputation(100 - REPUTATION.onTimeHeadroom), REPUTATION.onTime);
  assert.ok(onTimeReputation(90) < onTimeReputation(80));
  assert.ok(onTimeReputation(99) < 0.05);
  assert.equal(onTimeReputation(100), 0);
  const h = harness();
  quiet(h.s);
  const sh = h.s.shipments['SHP-78431']!;
  sh.deadline = h.s.time + 1000;
  h.s.reputation = 95;
  deliverOutbound(h.ctx(), sh);
  assert.ok(Math.abs(h.s.reputation - (95 + onTimeReputation(95))) < 1e-9, 'a delivery adds what the curve gives');
});

test('each change to reputation is booked to its cause for the day, as far as it really moved', () => {
  const h = harness();
  quiet(h.s);
  h.s.metrics.repToday = {};
  h.s.reputation = 80;
  const late = h.s.shipments['SHP-78437']!;
  late.deadline = h.s.time - 10;
  deliverOutbound(h.ctx(), late);
  const onTime = h.s.shipments['SHP-78431']!;
  onTime.deadline = h.s.time + 1000;
  deliverOutbound(h.ctx(), onTime);
  assert.equal(h.s.metrics.repToday.late, REPUTATION.late);
  assert.ok(Math.abs(h.s.metrics.repToday.onTime! - onTimeReputation(80 + REPUTATION.late)) < 1e-9);
  // at the floor a loss moves nothing, so nothing is booked
  h.s.reputation = 0;
  adjustReputation(h.s, -3, 'road');
  assert.equal(h.s.metrics.repToday.road, undefined);
  assert.deepEqual(
    reputationToday(h.s).map((r) => r.cause),
    ['late', 'onTime'],
    'the Performance tab lists them biggest first',
  );
});

test('reputation settles close to the on-time share instead of filling up', () => {
  /** Reputation after `n` shipments from `start`, one in every `every` late (0: none), and its average over the last 100. */
  const run = (start: number, n: number, every: number) => {
    let r = start;
    let sum = 0;
    for (let i = 1; i <= n; i++) {
      r = Math.max(0, Math.min(100, r + (every && i % every === 0 ? REPUTATION.late : onTimeReputation(r))));
      if (i > n - 100) sum += r;
    }
    return { end: r, mean: sum / Math.min(100, n) };
  };
  // a new career's 72 still reaches the 90 goal within a day's work of shipments on time
  assert.ok(run(72, 35, 0).end >= 90, `${run(72, 35, 0).end}`);
  assert.ok(run(72, 300, 0).end < 100, 'never quite full');
  // a long run at a steady on-time share hovers a little above it (balance.ts: 83 at 80%, 92 at 90%, 96 at 95%)
  for (const [every, share, settles] of [[5, 80, 83], [10, 90, 92], [20, 95, 96]] as const) {
    const { mean } = run(72, 600, every);
    assert.ok(Math.abs(mean - settles) < 1.5, `${share}% on time settles at ${mean.toFixed(1)}`);
  }
});

test('a delivery that leaves short is paid pro rata but is not an on-time one for the record or the client', () => {
  const h = harness();
  quiet(h.s);
  const sh = h.s.shipments['SHP-78437']!; // a client's order, in transit
  const c = h.s.contracts.active[sh.contractId!]!;
  // past the opening client's first hours, when it starts judging
  h.s.time = judgedFrom(c);
  sh.totalPallets = 4;
  sh.loaded = 1;
  sh.deadline = h.s.time + 600;
  const rep = h.s.reputation;
  const late = h.s.metrics.lateToday;
  const record = c.record.length;
  deliverOutbound(h.ctx(), sh);
  assert.equal(sh.late, false, 'not late');
  assert.equal(sh.revenueEarned, Math.round(sh.revenue * 0.25 * (1 + ECONOMY.onTimeBonusShare)));
  assert.equal(h.s.metrics.onTimeWindow.at(-1), false, 'not on time and in full');
  assert.equal(c.record.length, record + 1);
  assert.equal(c.record.at(-1), false, 'the client does not count it as served');
  assert.equal(h.s.metrics.lateToday, late, 'but it was not late');
  assert.ok(Math.abs(h.s.reputation - (rep + onTimeReputation(rep) + REPUTATION.partial * 0.75)) < 1e-9, 'reputation: on time, less the missing share');
  const notice = h.s.notifications.find((n) => n.title.startsWith(`${sh.id} delivered`))!;
  assert.equal(notice.severity, 'warning');
  assert.match(notice.body, /1\/4 pallets/);
});

test('a picked order moves through loading to in transit and delivered', () => {
  const h = harness();
  quiet(h.s);
  const sh = h.s.shipments['SHP-78450']!; // TRK-2489's order, staged at Dock 3
  const seen = new Set<string>();
  h.run(900, () => {
    seen.add(sh.status);
    for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption);
    return sh.status === 'delivered';
  });
  assert.equal(sh.status, 'delivered');
  for (const s of ['loading', 'inTransit', 'delivered']) assert.ok(seen.has(s), `went through ${s}: ${[...seen].join(', ')}`);
  assert.ok(sh.steps.loaded !== null && sh.steps.transit !== null && sh.steps.delivered !== null);
});
