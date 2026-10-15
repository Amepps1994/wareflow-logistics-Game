import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { DAILY, bookedShipments, dailyMet, makeDailyTarget, readDaily, streakMultiplier } from '../src/game/config/daily';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import type { DayRecord, GameState } from '../src/types/game';

const career = (tutorial = false) => new Network([createInitialState({ tutorial, seed: 20481, start: 'unit' })]);
const record = (day: number, shipments: number, late: number): DayRecord => ({ day, revenue: 0, costs: 0, penalties: 0, shipments, late, delays: {} });

/** Midnight at every site: the day's record goes on the books and the new day starts. */
function closeDay(n: Network, shipments: number, late: number): void {
  for (const s of n.states) {
    s.economy.days.push(record(s.day, shipments, late));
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
  // a whole day's target now, and the streak's bonus on the reward
  assert.equal(second.reward, Math.round((second.shipments * DAILY.perShipment * streakMultiplier(1)) / 50) * 50);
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
  const small = makeDailyTarget(states, 2, 24, 0, 0);
  const s = n.active.state;
  const c = Object.values(s.contracts.active)[0]!;
  s.contracts.active['CT-999'] = { ...c, id: 'CT-999', client: 'Extra client' };
  const big = makeDailyTarget(states, 2, 24, 0, 0);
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
