import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { GOALS, GOAL_BY_ID, goalFacts, goalStatus, ON_TIME_DAY_MIN, SIGNED_DAY_HOURS } from '../src/game/config/goals';
import { goalsView, type GoalRow } from '../src/game/ui-model/goals';
import { LEVELS } from '../src/game/config/levels';
import { DAY_SIM_SECONDS, SHIFT_START_HOUR, SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import type { Contract, DayRecord, GameState } from '../src/types/game';
import { createCommands } from '../src/game/simulation/commands';

/** A new career: the small unit. */
const fresh = () => new Network([createInitialState({ tutorial: false, seed: 20481, start: 'unit' })]);
const byId = (rows: GoalRow[]) => Object.fromEntries(rows.map((r) => [r.id, r]));
const rec = (day: number, over: Partial<DayRecord> = {}): DayRecord => ({ day, revenue: 10000, costs: 6000, penalties: 0, shipments: 30, late: 0, delays: {}, ...over });
const SIGN_FIRST = 'Counts once you sign a client (Contracts tab).';
const PAYS_ON_SIGN = 'Pays out once you sign a client (Contracts tab).';

/** A client the player signed at `signedAt` (on the books as ended, with `shipments` done for it). */
function signedClient(s: GameState, signedAt: number, shipments = 0): Contract {
  const c: Contract = { ...Object.values(s.contracts.active)[0]!, id: `CT-${900 + s.contracts.past.length}`, starter: false, status: 'ended', signedAt, shipments, record: [] };
  s.contracts.past.unshift(c);
  return c;
}

test('a new career starts with no goals done and the first ones to aim for', () => {
  const n = fresh();
  assert.deepEqual(n.progress.goals, []);
  const v = goalsView(n.states, n.progress);
  assert.equal(v.done, 0);
  assert.equal(v.total, GOALS.length);
  assert.deepEqual(
    v.next.map((g) => g.id),
    ['sign', 'upgrade', 'by-demand'],
  );
  assert.equal(v.chapter, 'Find your feet');
  assert.equal(new Set(GOALS.map((g) => g.id)).size, GOALS.length, 'goal ids are unique');
  const rows = byId(v.rows);
  assert.equal(rows['sign']!.state, 'available', 'a yes-or-no goal is available until done');
  assert.equal(rows['ship-10']!.state, 'locked', 'the shipments that count are a new client’s');
  assert.equal(rows['ship-10']!.reason, SIGN_FIRST);
  assert.equal(rows['clients-5']!.state, 'active', 'the two starter clients already count');
  assert.equal(rows['second-site']!.state, 'locked');
  assert.ok(v.rows.every((r) => (r.state === 'locked') === (r.reason !== null)), 'only a locked goal carries a reason');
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
  n.checkGoals();
  assert.equal(s.economy.cash, before + 500, 'paid only once, however often the goals are checked');
  assert.equal(n.progress.goals!.filter((id) => id === 'by-demand').length, 1, 'recorded once');
  assert.equal(s.economy.ledger.filter((e) => e.label === 'Goal: Store by demand').length, 1, 'one ledger line');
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
  s.upgrades = { ...s.upgrades, buyForklift: 1 };
  n.checkGoals();
  assert.ok(n.progress.goals!.includes('upgrade') && n.progress.goals!.includes('by-demand'));
  assert.equal(s.economy.cash, before + 1000 + 500);
  const [last, first] = s.notifications;
  assert.equal(first!.title, 'Goal complete: Buy an upgrade');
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
  const n = new Network([createInitialState({ tutorial: true, seed: 5, start: 'unit' })]);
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
  st.progress = { level: 2, xp: LEVELS[1]!.xp + 10, shipmentsCompleted: 40, devToolsUsed: false };
  st.slotting.strategy = 'demand';
  signedClient(st, 0, 12);
  const cash = st.economy.cash;
  const n = new Network([st]);
  for (const id of ['sign', 'ship-10', 'by-demand', 'level-2']) assert.ok(n.progress.goals!.includes(id), id);
  assert.ok(!n.progress.goals!.includes('upgrade'));
  n.checkGoals();
  assert.equal(n.active.state.economy.cash, cash, 'nothing paid for goals met before');
  // and the goals list does not claim that money was earned
  const v = goalsView(n.states, n.progress);
  assert.equal(v.earned, 0);
  assert.equal(v.carried, n.progress.goals!.length);
  assert.ok(v.rows.filter((r) => r.done).every((r) => r.carried), 'each carried row says it paid nothing');
  assert.ok(v.rows.filter((r) => r.carried).every((r) => r.state === 'done' && r.reason === null), 'a carried goal is done, with no reason to show');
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

test('a day’s profit adds up every site’s day; the on-time day is one site’s; both count from the first client signed', () => {
  const a = createInitialState({ tutorial: false, seed: 1 });
  const b = createInitialState({ tutorial: false, seed: 2 });
  b.siteId = 'riverside';
  a.economy.days = [rec(1, { revenue: 30000 }), rec(2, { late: 1 }), rec(3)];
  // day 3 at the new site went badly: the company's day 3 is 50 of 60 on time
  b.economy.days = [rec(1, { revenue: 16000 }), rec(2, { shipments: 5, late: 3 }), rec(3, { late: 10 })];
  let f = goalFacts([a, b], a.progress);
  // day 1: (30000 − 6000) + (16000 − 6000)
  assert.equal(f.bestDayNet, 34000);
  assert.ok(goalStatus(GOAL_BY_ID['big-day']!, f).done);
  assert.equal(f.bestSignedDayNet, null, 'no client signed: no day counts for a day in profit');
  assert.equal(f.bestOnTimeDay, null, 'nor for the on-time day');
  for (const id of ['profit-day', 'on-time-day']) assert.equal(goalStatus(GOAL_BY_ID[id]!, f).done, false, id);
  // a client signed on day 3: days 1 and 2 no longer count, and Southfield's own day 3 is all on time
  signedClient(a, 2 * DAY_SIM_SECONDS);
  f = goalFacts([a, b], a.progress);
  assert.equal(f.bestSignedDayNet, 4000 + 4000);
  assert.equal(f.bestOnTimeDay, 1, 'one site’s day, not the company’s 50 of 60');
  for (const id of ['profit-day', 'on-time-day']) assert.ok(goalStatus(GOAL_BY_ID[id]!, f).done, id);
  a.economy.days = [rec(3, { shipments: ON_TIME_DAY_MIN - 1 })];
  assert.equal(goalFacts([a], a.progress).bestOnTimeDay, null, 'too few shipments to count');
});

test('a client signed late in the day does not make that day count for the day goals', () => {
  const st = createInitialState({ tutorial: false, seed: 4 });
  // the opening clients' day 1 was good, day 2 (after the signing) was not
  st.economy.days = [rec(1, { shipments: 40 }), rec(2, { revenue: 5000, shipments: 40, late: 10 })];
  /** Sim time of a clock time on day 1. */
  const at = (hour: number) => (hour - SHIFT_START_HOUR) * 60 * SIM_SECONDS_PER_GAME_MINUTE;
  const c = signedClient(st, at(23.75));
  let f = goalFacts([st], st.progress);
  assert.equal(f.bestSignedDayNet, -1000, 'signed at 23:45: day 1 does not count, day 2 does');
  assert.equal(f.bestOnTimeDay, 0.75);
  for (const id of ['profit-day', 'on-time-day']) assert.equal(goalStatus(GOAL_BY_ID[id]!, f).done, false, id);
  c.signedAt = at(24 - SIGNED_DAY_HOURS + 0.05);
  assert.equal(goalFacts([st], st.progress).bestSignedDayNet, -1000, 'signed at 16:03: still too late');
  // signed with eight hours of the day to run, the day counts
  c.signedAt = at(24 - SIGNED_DAY_HOURS - 0.05);
  f = goalFacts([st], st.progress);
  assert.equal(f.bestSignedDayNet, 4000);
  assert.equal(f.bestOnTimeDay, 1);
  for (const id of ['profit-day', 'on-time-day']) {
    assert.ok(goalStatus(GOAL_BY_ID[id]!, f).done, id);
    assert.match(GOAL_BY_ID[id]!.detail, /on the day you sign your first client \(by 16:00\) or any day after\.$/, id);
  }
});

test('goals the opening clients would meet on their own wait for a client of your own', () => {
  const n = fresh();
  const s = n.active.state;
  // a passive first day: shipments, level 2, a good name, a profitable day, all on time
  n.progress.shipmentsCompleted = 40;
  n.progress.level = 2;
  n.progress.xp = LEVELS[1]!.xp + 10;
  s.reputation = 99;
  s.economy.days = [rec(1, { shipments: 40 })];
  s.time = DAY_SIM_SECONDS;
  n.checkGoals();
  const passive = ['ship-10', 'profit-day', 'level-2', 'rep-90', 'on-time-day'];
  for (const id of passive) assert.ok(!n.progress.goals!.includes(id), `${id} needs a decision`);
  let v = goalsView(n.states, n.progress);
  let rows = byId(v.rows);
  // nothing counts towards these before a client of your own: locked
  for (const id of ['ship-10', 'profit-day', 'on-time-day']) {
    assert.equal(rows[id]!.state, 'locked', id);
    assert.equal(rows[id]!.reason, SIGN_FIRST, id);
    assert.equal(rows[id]!.note, null, id);
    assert.ok(!rows[id]!.detail.includes('Counts once'), `${id}: the reason is not repeated in the detail`);
  }
  // XP and reputation count from the start, as for level 4: active with their progress, only the reward waits
  for (const id of ['level-2', 'rep-90']) {
    assert.equal(rows[id]!.state, 'active', id);
    assert.equal(rows[id]!.reason, null, id);
    assert.equal(rows[id]!.note, PAYS_ON_SIGN, id);
    assert.ok(!rows[id]!.detail.includes('Pays out'), `${id}: the note is not repeated in the detail`);
  }
  assert.equal(rows['rep-90']!.progress, '90 / 90', 'the progress still shows');
  assert.equal(rows['level-4']!.state, 'active');
  assert.equal(rows['level-4']!.note, null);
  assert.ok(!v.next.some((r) => r.id === 'level-2' || r.id === 'rep-90'), 'the card still leads with what can be done now');
  // the player signs a client on day 2: what is already true counts now, the days from today on
  assert.ok(createCommands(n.active).debug.contractOffer().ok);
  assert.ok(createCommands(n.active).acceptOffer(s.contracts.offers.at(-1)!.id).ok);
  n.checkGoals();
  for (const id of ['sign', 'level-2', 'rep-90']) assert.ok(n.progress.goals!.includes(id), id);
  for (const id of ['ship-10', 'profit-day', 'on-time-day']) assert.ok(!n.progress.goals!.includes(id), id);
  v = goalsView(n.states, n.progress);
  rows = byId(v.rows);
  assert.ok(v.rows.every((r) => r.note === null), 'nothing waits once a client is signed');
  assert.equal(rows['ship-10']!.state, 'available', 'a new client’s shipments come next');
  assert.equal(rows['ship-10']!.progress, '0 / 10');
  assert.equal(rows['profit-day']!.reason, null);
  const c = Object.values(s.contracts.active).find((k) => !k.starter)!;
  c.shipments = 10;
  s.economy.days.push(rec(2, { shipments: 40 }));
  n.checkGoals();
  for (const id of passive) assert.ok(n.progress.goals!.includes(id), id);
});

test('progress reads in the goal’s own units', () => {
  const st = createInitialState({ tutorial: false, seed: 3 });
  st.economy.days = [rec(1, { revenue: 18400, late: 3 }), rec(2, { shipments: 40, late: 3 })];
  signedClient(st, 0, 4);
  const rows = Object.fromEntries(goalsView([st], st.progress).rows.map((r) => [r.id, r]));
  assert.equal(rows['ship-10']!.progress, '4 / 10');
  assert.equal(rows['ship-10']!.share, 0.4);
  assert.equal(rows['big-day']!.progress, '$12.4k / $30.0k');
  assert.equal(rows['on-time-day']!.progress, '92% / 95%');
  assert.equal(rows['sign']!.progress, '', 'a yes-or-no goal has no count');
  assert.ok(TICK > 0);
});

test('a locked goal carries its reason, in the words the site menu and the Upgrades tab use', () => {
  const n = fresh();
  const s = n.active.state;
  const view = () => byId(goalsView(n.states, n.progress).rows);
  let rows = view();
  assert.equal(rows['second-site']!.state, 'locked');
  assert.equal(rows['second-site']!.reason, 'Opens at network level 2.');
  assert.equal(rows['second-site']!.reason, n.openBlocker('riverside'), 'the site menu says the same');
  assert.equal(rows['all-sites']!.reason, 'Opens at network level 2.', 'the next site to open is the one that counts');
  assert.equal(rows['level-4']!.reason, null, 'a progress goal has no prerequisite');
  assert.equal(rows['upgrade']!.state, 'available', 'an upgrade is affordable with the starting cash');
  // the level is met, the cash is not
  n.progress.level = 2;
  s.economy.cash = 17600;
  rows = view();
  assert.equal(rows['second-site']!.state, 'locked');
  assert.equal(rows['second-site']!.reason, 'Riverside Hub costs $30,000; $12,400 more needed.');
  assert.equal(rows['second-site']!.reason, n.openBlocker('riverside'));
  // too poor for any upgrade: the cheapest one is named by price
  s.economy.cash = 1000;
  rows = view();
  assert.equal(rows['upgrade']!.state, 'locked');
  // safety training (config/upgrades.ts) is the cheapest upgrade a site can buy
  const cheapest = goalFacts(n.states, n.progress).cheapestUpgrade!;
  assert.equal(cheapest, 3000);
  assert.equal(rows['upgrade']!.reason, `The cheapest upgrade costs $${cheapest.toLocaleString('en-US')}; $${(cheapest - 1000).toLocaleString('en-US')} more needed.`);
  // affordable: nothing stands in the way, and one site of two counts as progress
  s.economy.cash = 40000;
  rows = view();
  assert.equal(rows['second-site']!.state, 'active');
  assert.equal(rows['second-site']!.reason, null);
  assert.equal(rows['upgrade']!.state, 'available');
  assert.ok(n.openSite('riverside').ok);
  rows = view();
  assert.equal(rows['second-site']!.state, 'active', 'met, but not yet paid: checkGoals has not run');
  assert.equal(rows['all-sites']!.reason, 'Opens at network level 3.');
  assert.equal(goalFacts(n.states, n.progress).nextSite?.name, 'Eastport Cold Chain');
});

test('the card puts goals that can be worked on first and a locked one never leads while another remains', () => {
  const n = fresh();
  const ids = GOALS.map((g) => g.id);
  // only a locked pair and one open goal left: the open one leads
  n.progress.goals = ids.filter((id) => !['second-site', 'all-sites', 'ship-2000'].includes(id));
  let v = goalsView(n.states, n.progress);
  assert.deepEqual(
    v.next.map((r) => r.id),
    ['ship-2000', 'second-site', 'all-sites'],
  );
  assert.equal(v.next[0]!.state, 'available');
  assert.equal(v.chapter, 'Run the network', 'the chapter follows the first row on the card');
  // an earlier chapter's locked goal does not push later open goals off the top
  n.progress.goals = ids.filter((id) => !['second-site', 'level-4', 'big-day', 'experts-10'].includes(id));
  v = goalsView(n.states, n.progress);
  assert.deepEqual(
    v.next.map((r) => r.id),
    ['level-4', 'big-day', 'experts-10'],
  );
  assert.equal(v.rows.find((r) => r.id === 'second-site')!.state, 'locked');
  // within a chapter, the goals already moving come first, in their own order
  n.progress.goals = ids.filter((id) => !['clients-5', 'expert', 'second-site'].includes(id));
  n.progress.level = 2;
  n.active.state.economy.cash = 40000;
  v = goalsView(n.states, n.progress);
  assert.deepEqual(
    v.next.map((r) => r.id),
    ['clients-5', 'second-site', 'expert'],
  );
  assert.deepEqual(
    v.next.map((r) => r.state),
    ['active', 'active', 'available'],
  );
  n.progress.level = 1;
  // every open goal locked: they still show, and the card does not pretend otherwise
  n.progress.goals = ids.filter((id) => !['second-site', 'all-sites'].includes(id));
  v = goalsView(n.states, n.progress);
  assert.deepEqual(
    v.next.map((r) => r.id),
    ['second-site', 'all-sites'],
  );
  assert.ok(v.next.every((r) => r.state === 'locked'));
  // the rule holds whatever is done, at every level and purse
  for (let level = 1; level <= 4; level++) {
    for (const cash of [0, 5000, 100000]) {
      n.progress.level = level;
      n.active.state.economy.cash = cash;
      for (let k = 0; k < ids.length; k++) {
        n.progress.goals = ids.filter((_, i) => (i * 7 + k) % 3 !== 0);
        const w = goalsView(n.states, n.progress);
        const open = w.rows.filter((r) => !r.done);
        if (open.some((r) => r.state !== 'locked')) assert.notEqual(w.next[0]?.state, 'locked', `level ${level}, $${cash}, k ${k}`);
        assert.equal(w.next.length, Math.min(3, open.length));
      }
    }
  }
});

test('goal states are worked out from the save, not kept in it', () => {
  const n = fresh();
  n.progress.shipmentsCompleted = 3;
  const file = JSON.parse(JSON.stringify(makeSaveFile(n.active.state, DEFAULT_SETTINGS)));
  const saved = JSON.stringify(file.state.progress);
  assert.ok(!saved.includes('"state"') && !saved.includes('"reason"'), saved);
  const res = restoreSave(file)!;
  const back = new Network([res.state, ...res.others]);
  const rows = byId(goalsView(back.states, back.progress).rows);
  assert.equal(rows['ship-2000']!.state, 'active');
  assert.equal(rows['ship-2000']!.progress, '3 / 2,000');
  assert.equal(rows['ship-10']!.state, 'locked');
  assert.equal(rows['ship-10']!.reason, SIGN_FIRST);
  assert.equal(rows['second-site']!.state, 'locked');
  assert.equal(rows['second-site']!.reason, 'Opens at network level 2.');
  // a save from before goals: the carried goals are done, the rest get their states too
  const old = JSON.parse(JSON.stringify(makeSaveFile(n.active.state, DEFAULT_SETTINGS)));
  delete old.state.progress.goals;
  old.state.slotting.strategy = 'demand';
  const older = restoreSave(old)!;
  const m = new Network([older.state, ...older.others]);
  const v = goalsView(m.states, m.progress);
  const r = byId(v.rows);
  assert.equal(r['by-demand']!.state, 'done');
  assert.ok(r['by-demand']!.carried, 'met before: counts as done without a reward');
  assert.equal(r['ship-2000']!.state, 'active');
  assert.ok(v.rows.every((x) => ['done', 'active', 'available', 'locked'].includes(x.state)));
});

test('a goal that names a tab names the one its control is on', () => {
  // the storage strategy moved to the Stock tab with the tabs along the top; "Store by demand" sends the player there
  assert.match(GOAL_BY_ID['by-demand']!.detail, /^Stock tab → Storage/);
});
