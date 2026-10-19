import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { members, shiftWagePerHour } from '../src/game/systems/staffSystem';
import { SKILL, skillLevel } from '../src/game/config/staff';
import { CREDIT_LIMIT, DAY_SIM_SECONDS, ECONOMY, SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { economySystem } from '../src/game/systems/economySystem';
import { makeContext } from '../src/game/simulation/context';
import { LANES } from '../src/game/layout/siteLayout';
import { dockUtilization, throughputPerHour, onTimeRate } from '../src/game/systems/metricsSystem';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { scheduleInbound } from '../src/game/systems/scheduleSystem';
import { perfView, type PerfView } from '../src/game/ui-model/views';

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

test('trucks queuing on the public road cost reputation at the configured rate, a truck a game minute', () => {
  const h = harness();
  quiet(h.s);
  // two trucks stopped on the approach road, outside the gate, with road still ahead of them
  const [a, b] = Object.values(h.s.trucks);
  for (const [k, t] of [a!, b!].entries()) {
    Object.assign(t, { status: 'approaching', speed: 0, pts: [{ x: 4 * k, z: LANES.gateZ + 10 }] });
    t.motion = { path: [], cum: [0, 40], s: 0, reverse: false, onArrive: 'gateStop', holdAt: -1, docking: false, dockX: 0 };
  }
  h.s.reputation = 80;
  const ctx = makeContext(h.s, [], TICK);
  // ten game minutes of the once-a-second check, with nothing else moving
  for (let i = 0; i < 10 * SIM_SECONDS_PER_GAME_MINUTE * 30; i++) {
    h.s.tick++;
    economySystem(ctx);
  }
  const lost = 80 - h.s.reputation;
  assert.ok(Math.abs(lost - 2 * 10 * ECONOMY.roadQueueRepPerMinute) < 0.01, `lost ${lost.toFixed(3)}, expected ${2 * 10 * ECONOMY.roadQueueRepPerMinute}`);
  assert.ok(Math.abs((h.s.metrics.repToday?.road ?? 0) + lost) < 0.01, 'booked to the road');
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

test('training, repairs and fees are costs of the day, shown apart from the running costs; purchases are neither', () => {
  const h = harness();
  quiet(h.s);
  h.run(600); // wages and running costs on the books
  const e = h.s.economy;
  const running = (v: PerfView) => v.costsToday - v.wagesToday - v.feesToday;
  const before = { costs: e.costsToday, fees: e.feesToday, total: e.feesTotal, view: perfView(h.s) };
  assert.ok(running(before.view) > 0);
  let cash = e.cash;
  const paid = () => {
    const d = cash - e.cash;
    cash = e.cash;
    assert.ok(d > 0, 'it was paid for');
    return d;
  };
  let fees = 0;
  assert.ok(h.cmd.trainShift('day').ok);
  fees += paid();
  const d = h.s.docks.D2!;
  d.status = 'offline';
  d.offlineUntil = h.s.time + 120;
  assert.ok(h.cmd.repairDock(d.id).ok);
  fees += paid();
  assert.ok(h.cmd.reorderSku('TPE-48').ok);
  fees += paid();
  assert.ok(h.cmd.cancelContract(Object.keys(h.s.contracts.active)[0]!).ok);
  fees += paid();
  const breakdown = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  assert.ok(h.cmd.resolveEvent(breakdown.id, 'repair').ok);
  fees += paid();
  const fault = triggerEvent(h.ctx(), 'dockFault')!;
  assert.ok(h.cmd.resolveEvent(fault.id, 'repair').ok);
  fees += paid();
  scheduleInbound(h.ctx(), { etaMinutes: 30 });
  const traffic = triggerEvent(h.ctx(), 'trafficDelay')!;
  assert.ok(h.cmd.resolveEvent(traffic.id, 'expedite').ok);
  fees += paid();
  const mismatch = triggerEvent(h.ctx(), 'inventoryMismatch')!;
  assert.ok(h.cmd.resolveEvent(mismatch.id, 'writeoff').ok);
  fees += paid();
  assert.equal(e.feesToday - before.fees, fees);
  assert.equal(e.feesTotal - before.total, fees);
  assert.equal(e.costsToday - before.costs, fees, 'still costs of the day: the net, the day table and the day report are unchanged');
  const view = perfView(h.s);
  assert.equal(view.feesToday, before.view.feesToday + fees, 'Finances shows them on their own row');
  assert.equal(running(view), running(before.view), 'and the running costs did not jump');
  assert.ok(e.ledger.slice(-8).every((l) => l.kind === 'fee'));
  // a purchase is an investment, outside the day's costs
  assert.ok(h.cmd.purchaseUpgrade('buyForklift').ok);
  paid();
  assert.equal(e.feesToday - before.fees, fees);
  assert.equal(e.costsToday - before.costs, fees);
  // midnight: the day's fees close with the day, the running total keeps them
  h.s.time = DAY_SIM_SECONDS - 8 * 3600 / 10 - 2;
  h.run(4);
  assert.equal(h.s.day, 2);
  assert.equal(e.feesToday, 0);
  assert.equal(e.feesTotal - before.total, fees);
  assert.ok(e.days.at(-1)!.costs >= before.costs + fees, 'the closed day counts them as costs');
});

test('Finances shows the wages booked so far, so the running costs never go down as the clock runs', () => {
  const h = harness();
  quiet(h.s);
  const running = (v: PerfView) => v.costsToday - v.wagesToday - v.feesToday;
  let last = running(perfView(h.s));
  // two game hours, looked at every game minute: wages accrue every tick but are booked $25 at a time
  for (let minute = 1; minute <= 120; minute++) {
    h.run(SIM_SECONDS_PER_GAME_MINUTE);
    const v = perfView(h.s);
    assert.ok(running(v) >= last, `minute ${minute}: running costs went from $${last} to $${running(v)}`);
    assert.equal(v.wagesToday, Math.round(h.s.staffing.wagesToday - h.s.staffing.wageAccumulator), 'the wages on the books');
    last = running(v);
  }
  assert.ok(last > 0 && perfView(h.s).wagesToday > 0);
  // midnight: the day's wages close with the day
  h.s.time = DAY_SIM_SECONDS - 8 * 3600 / 10 - 2;
  h.run(4);
  assert.equal(h.s.day, 2);
  assert.ok(h.s.economy.wagesPaidToday <= 25, 'at most the first payment of the new day');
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
