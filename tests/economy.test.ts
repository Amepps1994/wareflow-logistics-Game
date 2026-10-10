import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { members, shiftWagePerHour } from '../src/game/systems/staffSystem';
import { SKILL, skillLevel } from '../src/game/config/staff';
import { CREDIT_LIMIT, DAY_SIM_SECONDS, ECONOMY, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { dockUtilization, throughputPerHour, onTimeRate } from '../src/game/systems/metricsSystem';

const GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

test('running costs accrue per game hour for the facility, each forklift and the crew on site', () => {
  const h = harness();
  quiet(h.s);
  for (const f of Object.values(h.s.forklifts)) f.battery = 100; // no charging during the hour
  const spentSoFar = () => h.s.economy.costsTotal + h.s.economy.costAccumulator + h.s.staffing.wageAccumulator;
  const before = spentSoFar();
  h.run(GAME_HOUR);
  const spent = spentSoFar() - before;
  // the day crew at 08:00: two operators, a checker for each of the three doors, one gate clerk
  // (veterans join already skilled, and are paid a little more)
  const wages = shiftWagePerHour(h.s, 'day');
  const skilledPay = members(h.s)
    .filter((m) => m.shift === 'day')
    .reduce((a, m) => a + SKILL.payRise[skillLevel(m.xp) - 1]!, 0);
  assert.equal(wages, 2 * 26 + 3 * 18 + 18 + skilledPay);
  const expected = ECONOMY.facilityPerHour + 2 * ECONOMY.forkliftPerHour + wages;
  assert.ok(Math.abs(spent - expected) < 6, `spent $${spent.toFixed(2)}, expected about $${expected}`);
  assert.equal(expected - skilledPay, 179, 'a new game costs what it did before staff were added, but for skilled pay');
});

test('carriers bill detention when a truck stays beyond the free window', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  const t = h.s.trucks['TRK-2489']!; // waiting in staging
  t.gateInAt = h.s.time - (ECONOMY.detentionFreeMinutes + 20) * SIM_SECONDS_PER_GAME_MINUTE;
  const pens = h.s.economy.penaltiesTotal;
  h.run(2);
  assert.ok(t.detentionCharged >= 20 * ECONOMY.detentionPerMinute - ECONOMY.detentionPerMinute, `charged ${t.detentionCharged}`);
  assert.equal(h.s.economy.penaltiesTotal - pens, t.detentionCharged);
});

test('midnight closes the day and resets daily counters', () => {
  const h = harness();
  quiet(h.s);
  h.s.metrics.putawayToday = 12;
  h.s.economy.revenueToday = 999;
  // jump to 23:59 on day 1
  h.s.time = DAY_SIM_SECONDS - 8 * 3600 / 10 - 2;
  h.run(4);
  assert.equal(h.s.day, 2);
  assert.equal(h.s.metrics.putawayToday, 0);
  assert.equal(h.s.economy.revenueToday, 0);
  assert.ok(h.s.economy.days.at(-1)!.revenue >= 999, 'the closed day keeps its revenue');
});

test('running out of credit ends the game', () => {
  const h = harness();
  h.s.economy.cash = CREDIT_LIMIT - 1;
  h.sim.tick();
  assert.equal(h.s.gameOver, true);
  assert.ok(h.s.notifications.some((n) => n.severity === 'critical'));
});

test('metrics follow the work done', () => {
  const h = harness();
  assert.ok(Math.abs(onTimeRate(h.s) - 54 / 56) < 1e-9);
  const moves = throughputPerHour(h.s);
  h.run(240, () => {
    for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption);
    return false;
  });
  assert.ok(throughputPerHour(h.s) > moves, 'pallet moves counted');
  assert.ok(dockUtilization(h.s) > 0 && dockUtilization(h.s) <= 1);
});
