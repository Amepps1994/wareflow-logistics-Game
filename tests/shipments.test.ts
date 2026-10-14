import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { deliverOutbound } from '../src/game/systems/shipmentSystem';
import { onTimeRate } from '../src/game/systems/metricsSystem';
import { ECONOMY, REPUTATION } from '../src/game/config/balance';
import { judgedFrom } from '../src/game/systems/contractSystem';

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
  assert.ok(Math.abs(h.s.reputation - (rep + REPUTATION.onTime + REPUTATION.partial * 0.75)) < 1e-9, 'reputation: on time, less the missing share');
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
