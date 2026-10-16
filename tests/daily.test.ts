import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { DAILY, DAILY_KINDS, bookedShipments, bookedValue, dailyKind, dailyMet, dailyProgress, kindOf, makeDailyTarget, readDaily, streakMultiplier } from '../src/game/config/daily';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { hourOf } from '../src/utils/format';
import type { DayRecord, GameState } from '../src/types/game';

const career = (tutorial = false) => new Network([createInitialState({ tutorial, seed: 20481, start: 'unit' })]);
const record = (day: number, shipments: number, late: number, net = 0): DayRecord => ({ day, revenue: Math.max(0, net), costs: Math.max(0, -net), penalties: 0, shipments, late, delays: {} });

/** Midnight at every site: the day's record goes on the books and the new day starts. */
function closeDay(n: Network, shipments: number, late: number, net = 0): void {
  for (const s of n.states) {
    s.economy.days.push(record(s.day, shipments, late, net));
    s.day += 1;
    s.metrics.completedToday = 0;
    s.metrics.lateToday = 0;
  }
}

test('the first target is set once the guided shift is over, for the hours left in the day', () => {
  const guided = career(true);
  guided.checkDaily();
  assert.equal(guided.progress.daily, undefined, 'no target while the guided shift runs');
  const n = career();
  n.checkDaily();
  const d = n.progress.daily!;
  assert.ok(d, 'a quick start gets one straight away');
  assert.equal(d.day, 1);
  assert.equal(d.streak, 0);
  // 08:00: two thirds of the day are left
  const whole = Math.round(bookedShipments(n.states) * DAILY.share);
  assert.equal(d.shipments, Math.round(bookedShipments(n.states) * DAILY.share * (16 / 24)));
  assert.ok(d.shipments < whole);
  assert.equal(d.onTime, DAILY.onTime);
  assert.ok(d.reward > 0 && d.reward % 50 === 0);
});

test('a day met pays its reward and XP and builds a streak that raises the next reward; a missed day starts again', () => {
  const n = career();
  n.checkDaily();
  const s = n.active.state;
  const first = n.progress.daily!;
  const cash = s.economy.cash;
  const xp = n.progress.xp;
  closeDay(n, first.shipments, 0);
  n.checkDaily();
  assert.equal(s.economy.cash, cash + first.reward);
  assert.equal(n.progress.xp, xp + DAILY.xp);
  assert.ok(s.notifications.some((x) => x.title === 'Day 1 target met'));
  assert.ok(s.economy.ledger.some((e) => e.label === 'Day 1 target' && e.amount === first.reward));
  const second = n.progress.daily!;
  assert.equal(second.day, 2);
  assert.equal(second.streak, 1);
  assert.equal(second.best, 1);
  // a whole day's target now, a punctual one (the kinds go in turn), with the streak's bonus on the reward
  assert.equal(kindOf(second), 'punctual');
  assert.equal(second.onTime, DAILY.punctualOnTime);
  // (this test moves the day on without the clock, so the hours left are those of the clock)
  const base = Math.round(bookedShipments(n.states) * DAILY.share * ((24 - hourOf(s.time)) / 24));
  assert.equal(second.shipments, Math.round(base * DAILY.punctualShare));
  assert.equal(second.reward, Math.round((base * DAILY.perShipment * 1.25 * streakMultiplier(1)) / 50) * 50);
  assert.match(s.notifications.find((x) => x.title === 'Day 1 target met')!.body, /Today: punctual day\.$/, 'the notice says what today asks for');
  // judged once: a second check on the same day pays nothing more
  const after = s.economy.cash;
  n.checkDaily();
  assert.equal(s.economy.cash, after);
  // too many late: missed, the streak starts again but the best is kept
  closeDay(n, second.shipments, Math.ceil(second.shipments * 0.5));
  n.checkDaily();
  assert.equal(s.economy.cash, after);
  assert.ok(s.notifications.some((x) => x.title === 'Day 2 target missed'));
  assert.equal(n.progress.daily!.streak, 0);
  assert.equal(n.progress.daily!.best, 1);
});

test('more clients make a bigger target and a bigger reward', () => {
  const n = career();
  const states: GameState[] = n.states;
  const small = makeDailyTarget(states, 2, 24, 0, 0, 'shipments');
  const s = n.active.state;
  const c = Object.values(s.contracts.active)[0]!;
  s.contracts.active['CT-999'] = { ...c, id: 'CT-999', client: 'Extra client' };
  const big = makeDailyTarget(states, 2, 24, 0, 0, 'shipments');
  assert.ok(big.shipments > small.shipments && big.reward > small.reward);
  assert.ok(dailyMet(big, { shipments: big.shipments, late: Math.floor(big.shipments * (1 - DAILY.onTime)) }));
  assert.ok(!dailyMet(big, { shipments: big.shipments - 1, late: 0 }));
  assert.equal(streakMultiplier(10), streakMultiplier(DAILY.streakCap), 'the bonus stops growing');
});

test('the target survives a save, and one that does not read right is set afresh', () => {
  const n = career();
  n.checkDaily();
  const d = n.progress.daily!;
  const file = JSON.parse(JSON.stringify(makeSaveFile(n.active.state, DEFAULT_SETTINGS)));
  const back = new Network([restoreSave(file)!.state]);
  assert.deepEqual(back.progress.daily, d);
  file.state.progress.daily = { day: 'today' };
  const broken = new Network([restoreSave(file)!.state]);
  assert.equal(broken.progress.daily, undefined);
  assert.equal(readDaily({ day: 1, shipments: 9, onTime: 0.9, reward: 300, streak: 0, best: 2 })?.best, 2);
  broken.checkDaily();
  assert.ok(broken.progress.daily);
});

test('each day asks for something different, in turn: shipments, a punctual day, then a profit day', () => {
  assert.deepEqual([1, 2, 3, 4, 5, 6].map(dailyKind), ['shipments', 'punctual', 'profit', 'shipments', 'punctual', 'profit']);
  assert.deepEqual([...DAILY_KINDS], ['shipments', 'punctual', 'profit']);
  const n = career();
  const states = n.states;
  const ship = makeDailyTarget(states, 4, 24, 0, 0);
  const punctual = makeDailyTarget(states, 5, 24, 0, 0);
  const profit = makeDailyTarget(states, 6, 24, 0, 0);
  assert.equal(kindOf(ship), 'shipments');
  // a punctual day asks for fewer shipments, nearly all on time, and pays more
  assert.ok(punctual.shipments < ship.shipments);
  assert.equal(punctual.onTime, DAILY.punctualOnTime);
  assert.ok(punctual.reward > ship.reward);
  assert.ok(dailyMet(punctual, { shipments: 100, late: 3 }));
  assert.ok(!dailyMet(punctual, { shipments: 100, late: 4 }), '96% on time is not enough');
  // a profit day asks for a net result from what the clients pay, and nothing about shipments
  assert.equal(profit.net, Math.round((bookedValue(states) * DAILY.profitShare) / 250) * 250);
  assert.ok(profit.reward > ship.reward);
  assert.ok(dailyMet(profit, { shipments: 0, late: 9, net: profit.net }));
  assert.ok(!dailyMet(profit, { shipments: 500, late: 0, net: profit.net - 1 }));
});

test('a profit day is judged by the day’s net result, live and from the record after midnight', () => {
  const n = career();
  const s = n.active.state;
  n.progress.daily = makeDailyTarget(n.states, s.day, 16, 2, 2, 'profit');
  const goal = n.progress.daily.net!;
  s.economy.revenueToday = goal + 500;
  s.economy.costsToday = 400;
  s.economy.penaltiesToday = 50;
  assert.equal(dailyProgress(n.states, s.day).net, goal + 50, 'live: revenue less costs and penalties');
  const cash = s.economy.cash;
  const reward = n.progress.daily.reward;
  closeDay(n, 0, 0, goal + 50);
  n.checkDaily();
  assert.equal(s.economy.cash, cash + reward, 'met: the reward is paid');
  assert.equal(n.progress.daily.streak, 3);
  const met = s.notifications.find((x) => x.title === 'Day 1 target met')!;
  assert.match(met.body, /net against/);
  // the next profit day missed by a dollar
  n.progress.daily = makeDailyTarget(n.states, s.day, 24, 3, 3, 'profit');
  const next = n.progress.daily.net!;
  closeDay(n, 80, 0, next - 1);
  n.checkDaily();
  const missed = s.notifications.find((x) => x.title === `Day ${s.day - 1} target missed`)!;
  assert.match(missed.body, /net of the \$[\d,]+ needed\. The 3-day streak starts again\./);
  assert.equal(n.progress.daily.streak, 0);
});

test('a target from before kinds asks for shipments; one with a kind that does not read right is set afresh', () => {
  const old = readDaily({ day: 3, shipments: 40, onTime: 0.9, reward: 1200, streak: 1, best: 2 })!;
  assert.equal(old.kind, undefined);
  assert.equal(kindOf(old), 'shipments');
  assert.ok(dailyMet(old, { shipments: 40, late: 4 }));
  assert.equal(readDaily({ day: 3, kind: 'gold', shipments: 40, onTime: 0.9, reward: 1200, streak: 1, best: 2 }), null);
  assert.equal(readDaily({ day: 3, kind: 'profit', shipments: 0, onTime: 0, reward: 1200, streak: 1, best: 2 }), null, 'a profit day needs its net');
  assert.equal(readDaily({ day: 3, kind: 'profit', shipments: 0, onTime: 0, net: 5000, reward: 1200, streak: 1, best: 2 })?.net, 5000);
});
