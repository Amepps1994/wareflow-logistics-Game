import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { GOALS, GOAL_BY_ID, goalFacts, goalStatus, ON_TIME_DAY_MIN } from '../src/game/config/goals';
import { goalsView } from '../src/game/ui-model/goals';
import { LEVELS } from '../src/game/config/levels';
import { TICK } from '../src/game/config/balance';
import type { DayRecord } from '../src/types/game';

const fresh = () => new Network([createInitialState({ tutorial: false, seed: 20481 })]);
const rec = (day: number, over: Partial<DayRecord> = {}): DayRecord => ({ day, revenue: 10000, costs: 6000, penalties: 0, shipments: 30, late: 0, delays: {}, ...over });

test('a new career starts with no goals done and the first ones to aim for', () => {
  const n = fresh();
  assert.deepEqual(n.progress.goals, []);
  const v = goalsView(n.states, n.progress);
  assert.equal(v.done, 0);
  assert.equal(v.total, GOALS.length);
  assert.deepEqual(
    v.next.map((g) => g.id),
    ['ship-10', 'sign', 'upgrade'],
  );
  assert.equal(v.chapter, 'Find your feet');
  assert.equal(new Set(GOALS.map((g) => g.id)).size, GOALS.length, 'goal ids are unique');
});

test('a goal pays its reward once, into the company cash, with a notice', () => {
  const n = fresh();
  const s = n.active.state;
  n.checkGoals();
  const before = s.economy.cash;
  s.slotting.strategy = 'demand';
  n.checkGoals();
  assert.ok(n.progress.goals!.includes('by-demand'));
  assert.equal(s.economy.cash, before + GOAL_BY_ID['by-demand']!.reward);
  assert.equal(s.notifications[0]!.title, 'Goal complete: Store by demand');
  assert.equal(s.notifications[0]!.link, 'goals');
  assert.ok(n.active.effects.some((e) => e.type === 'toast' && e.title === 'Goal complete: Store by demand'));
  assert.equal(s.economy.ledger.at(-1)!.label, 'Goal: Store by demand');
  n.checkGoals();
  assert.equal(s.economy.cash, before + 500, 'paid only once');
  // the reward survives the next tick's settle-and-spread to every site
  n.tick();
  assert.ok(Math.abs(s.economy.cash - (before + 500)) < 200, `cash after a tick ${s.economy.cash}`);
});

test('goals met together pay each reward, and only the last notice names what comes next', () => {
  const n = fresh();
  const s = n.active.state;
  n.checkGoals();
  const before = s.economy.cash;
  const sounds = () => n.active.effects.filter((e) => e.type === 'sound' && e.id === 'success').length;
  const soundsBefore = sounds();
  s.slotting.strategy = 'demand';
  n.progress.shipmentsCompleted = 10;
  n.checkGoals();
  assert.ok(n.progress.goals!.includes('ship-10') && n.progress.goals!.includes('by-demand'));
  assert.equal(s.economy.cash, before + 500 + 500);
  const [last, first] = s.notifications;
  assert.equal(first!.title, 'Goal complete: Complete 10 shipments');
  assert.ok(!first!.body.includes('Next'), first!.body);
  assert.equal(last!.title, 'Goal complete: Store by demand');
  assert.match(last!.body, /Next: Sign a new client\./);
  assert.equal(sounds() - soundsBefore, 1, 'one chime for the pair');
});

test('the network checks goals as it runs', () => {
  const n = fresh();
  n.active.state.slotting.strategy = 'demand';
  for (let i = 0; i < 40; i++) n.tick();
  assert.ok(n.progress.goals!.includes('by-demand'));
});

test('goals wait for the guided first shift to end', () => {
  const n = new Network([createInitialState({ tutorial: true, seed: 5 })]);
  const s = n.active.state;
  const cash = s.economy.cash;
  s.slotting.strategy = 'demand';
  n.checkGoals();
  assert.equal(n.progress.goals!.length, 0);
  assert.equal(s.economy.cash, cash);
  s.tutorial.active = false;
  n.checkGoals();
  assert.ok(n.progress.goals!.includes('by-demand'));
  assert.equal(s.economy.cash, cash + 500);
});

test('a career from before goals keeps what it has done without a burst of rewards', () => {
  const st = createInitialState({ tutorial: false, seed: 7 });
  st.progress = { level: 2, xp: LEVELS[1]!.xp + 10, shipmentsCompleted: 40 };
  st.slotting.strategy = 'demand';
  const cash = st.economy.cash;
  const n = new Network([st]);
  for (const id of ['ship-10', 'by-demand', 'level-2']) assert.ok(n.progress.goals!.includes(id), id);
  assert.ok(!n.progress.goals!.includes('sign'));
  n.checkGoals();
  assert.equal(n.active.state.economy.cash, cash, 'nothing paid for goals met before');
  // and the goals list does not claim that money was earned
  const v = goalsView(n.states, n.progress);
  assert.equal(v.earned, 0);
  assert.equal(v.carried, n.progress.goals!.length);
  assert.ok(v.rows.filter((r) => r.done).every((r) => r.carried), 'each carried row says it paid nothing');
  n.active.state.slotting.strategy = 'nearest';
  n.progress.shipmentsCompleted = 40;
  n.active.state.upgrades = { ...n.active.state.upgrades, buyForklift: 1 };
  n.checkGoals();
  assert.ok(n.progress.goals!.includes('upgrade'));
  assert.equal(goalsView(n.states, n.progress).earned, GOAL_BY_ID['upgrade']!.reward, 'a goal met after loading counts as earned');
  assert.ok(!n.progress.goalsCarried!.includes('upgrade'));
  assert.equal(goalsView(n.states, n.progress).rows.find((r) => r.id === 'upgrade')!.carried, false, 'a goal paid after loading shows its reward');
});

test('a reward reaches every site at once, so a site switch before the next tick keeps it', () => {
  const n = fresh();
  n.active.state.economy.cash = 200000;
  n.spread(n.active.state);
  n.progress.level = 2;
  assert.ok(n.openSite('riverside').ok);
  n.switchTo('southfield');
  n.checkGoals();
  const cash = n.active.state.economy.cash;
  n.active.state.slotting.strategy = 'demand';
  n.checkGoals();
  for (const st of n.states) assert.equal(st.economy.cash, cash + 500, st.siteId);
  // switching and acting at the other site copies its cash everywhere: the reward must already be in it
  n.switchTo('riverside');
  n.spread(n.active.state);
  assert.equal(n.active.state.economy.cash, cash + 500);
});

test('goals done are kept in the save', () => {
  const n = fresh();
  n.progress.goals!.push('ship-10', 'upgrade');
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(n.active.state, DEFAULT_SETTINGS))))!;
  const back = new Network([res.state, ...res.others]);
  assert.deepEqual(back.progress.goals, ['ship-10', 'upgrade']);
});

test('day goals add up every site’s day, and the on-time day needs enough shipments', () => {
  const a = createInitialState({ tutorial: false, seed: 1 });
  const b = createInitialState({ tutorial: false, seed: 2 });
  b.siteId = 'riverside';
  a.economy.days = [rec(1, { revenue: 30000 }), rec(2, { late: 1 })];
  b.economy.days = [rec(1, { revenue: 16000 }), rec(2, { shipments: 5, late: 3 })];
  const f = goalFacts([a, b], a.progress);
  // day 1: (30000 − 6000) + (16000 − 6000)
  assert.equal(f.bestDayNet, 34000);
  // day 2: 35 shipments, 4 late; day 1: 60 shipments, none late
  assert.equal(f.bestOnTimeDay, 1);
  assert.ok(goalStatus(GOAL_BY_ID['big-day']!, f).done);
  const small = goalFacts([a], { ...a.progress });
  a.economy.days = [rec(1, { shipments: ON_TIME_DAY_MIN - 1 })];
  assert.equal(goalFacts([a], a.progress).bestOnTimeDay, null, 'too few shipments to count');
  assert.ok(small.bestDayNet !== null);
});

test('progress reads in the goal’s own units', () => {
  const st = createInitialState({ tutorial: false, seed: 3 });
  st.economy.days = [rec(1, { revenue: 18400, late: 3 }), rec(2, { shipments: 40, late: 3 })];
  st.progress.shipmentsCompleted = 4;
  const rows = Object.fromEntries(goalsView([st], st.progress).rows.map((r) => [r.id, r]));
  assert.equal(rows['ship-10']!.progress, '4 / 10');
  assert.equal(rows['ship-10']!.share, 0.4);
  assert.equal(rows['big-day']!.progress, '$12.4k / $30.0k');
  assert.equal(rows['on-time-day']!.progress, '92% / 95%');
  assert.equal(rows['sign']!.progress, '', 'a yes-or-no goal has no count');
  assert.ok(TICK > 0);
});
