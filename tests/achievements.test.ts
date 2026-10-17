import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { ACHIEVEMENTS, ACHIEVEMENT_BY_ID, achievementFacts } from '../src/game/config/achievements';
import { achievementsView } from '../src/game/ui-model/achievements';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { deliverOutbound } from '../src/game/systems/shipmentSystem';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { dayStartTime } from '../src/game/systems/weatherSystem';

test('thirty achievements with distinct ids in three groups, none earned by a new career apart from what it starts with', () => {
  assert.equal(ACHIEVEMENTS.length, 30);
  assert.equal(new Set(ACHIEVEMENTS.map((a) => a.id)).size, ACHIEVEMENTS.length);
  for (const group of ['career', 'mastery', 'oddities']) assert.ok(ACHIEVEMENTS.some((a) => a.group === group));
  const state = createInitialState({ tutorial: false, seed: 20481, start: 'unit' });
  quiet(state);
  const net = new Network([state]);
  const facts = achievementFacts(net.states, net.progress);
  const done = ACHIEVEMENTS.filter((a) => a.done(facts)).map((a) => a.id);
  assert.deepEqual(done, [], `a new career has earned ${done.join(', ')}`);
});

test('the network announces each achievement once, with its day, and hands it to the desktop bridge', () => {
  const state = createInitialState({ tutorial: false, seed: 20481, start: 'unit' });
  quiet(state);
  const net = new Network([state]);
  const s = net.active.state;
  net.checkAchievements();
  assert.equal(net.progress.achievements?.length, 0, 'nothing yet, but the list exists');
  net.progress.level = 2;
  s.progress.shipmentsCompleted = 120;
  net.checkAchievements();
  const ids = net.progress.achievements.map((a) => a.id);
  assert.ok(ids.includes('level-2') && ids.includes('ship-100'));
  assert.ok(s.notifications.some((n) => n.title === 'Achievement: Regional operator' && n.link === 'goals'));
  assert.ok(s.notifications.some((n) => n.title === 'Achievement: A hundred loads'));
  assert.ok(net.active.effects.some((e) => e.type === 'toast' && e.title.startsWith('Achievement:')));
  net.checkAchievements();
  assert.equal(net.progress.achievements.filter((a) => a.id === 'level-2').length, 1, 'once');
  assert.equal(s.notifications.filter((n) => n.title === 'Achievement: Regional operator').length, 1);
  const v = achievementsView(net.states, net.progress);
  assert.equal(v.done, 2);
  assert.equal(v.total, 30);
  const row = v.groups.find((g) => g.group === 'career')!.rows.find((r) => r.id === 'level-2')!;
  assert.equal(row.done, true);
  assert.equal(row.day, s.day);
  const hidden = v.groups.find((g) => g.group === 'oddities')!.rows.find((r) => r.id === 'full-house')!;
  assert.equal(hidden.title, 'A hidden achievement');
});

test('a career from before achievements gets the ones it has earned quietly, and one that used the developer tools earns none', () => {
  const state = createInitialState({ tutorial: false, seed: 20481, start: 'unit' });
  quiet(state);
  const net = new Network([state]);
  const s = net.active.state;
  net.progress.level = 3;
  // a career from before achievements has no list (deleted through a cast, so the type is not narrowed to never below)
  delete (net.progress as { achievements?: unknown }).achievements;
  net.active.drainEffects();
  net.checkAchievements();
  const ids = (net.progress.achievements ?? []).map((a) => a.id);
  assert.ok(ids.includes('level-2') && ids.includes('level-3'));
  assert.ok(!s.notifications.some((n) => n.title.startsWith('Achievement:')), 'quietly');
  assert.ok(!net.active.effects.some((e) => e.type === 'toast'), 'no toast');
  net.progress.devToolsUsed = true;
  net.progress.level = 4;
  net.checkAchievements();
  assert.ok(!net.progress.achievements!.some((a) => a.id === 'level-4'), 'a career with the developer tools used earns no more');
  assert.equal(achievementsView(net.states, net.progress).barred, true);
});

test('shipments on time by night and in the weather are tallied for the oddities, and the tally survives a save', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.time;
  h.s.weather.spells = [{ kind: 'rain', from: t - 10, to: t + 1e6, intensity: 1 }];
  h.s.weather.plannedToDay = 1e6;
  // 23:00 on the site clock, in the rain
  h.s.time = dayStartTime(1) + 23 * 360;
  const sh = h.s.shipments[scheduleOutbound(h.ctx(), { pallets: 2, priority: 'standard' })!]!;
  sh.loaded = sh.totalPallets;
  sh.deadline = h.s.time + 1000;
  deliverOutbound(h.ctx(), sh);
  assert.deepEqual(h.s.progress.tally, { night: 1, rain: 1, fog: 0, snow: 0, heat: 0 });
  // late: nothing counts
  const late = h.s.shipments[scheduleOutbound(h.ctx(), { pallets: 2, priority: 'standard' })!]!;
  late.loaded = late.totalPallets;
  late.deadline = h.s.time - 1;
  deliverOutbound(h.ctx(), late);
  assert.equal(h.s.progress.tally.night, 1);
  h.s.progress.achievements = [{ id: 'first-client', at: 1, day: 1 }];
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))));
  assert.ok(res);
  assert.deepEqual(res.state.progress.tally, { night: 1, rain: 1, fog: 0, snow: 0, heat: 0 });
  assert.deepEqual(res.state.progress.achievements, [{ id: 'first-client', at: 1, day: 1 }]);
  assert.ok(ACHIEVEMENT_BY_ID['rain']!.done({ ...achievementFacts([h.s], h.s.progress), tally: { night: 0, rain: 25, fog: 0, snow: 0, heat: 0 } }));
});

test('mastery reads the day records: a perfect site day, a golden week, a hundred-shipment company day', () => {
  const h = harness();
  quiet(h.s);
  const facts = () => achievementFacts([h.s], h.s.progress);
  assert.equal(ACHIEVEMENT_BY_ID['perfect-day']!.done(facts()), false);
  h.s.economy.days.push({ day: 1, revenue: 9000, costs: 3000, penalties: 0, shipments: 24, late: 0, xp: 1200 });
  assert.equal(ACHIEVEMENT_BY_ID['perfect-day']!.done(facts()), true);
  assert.equal(ACHIEVEMENT_BY_ID['xp-day']!.done(facts()), true);
  assert.equal(ACHIEVEMENT_BY_ID['hundred-day']!.done(facts()), false);
  assert.equal(ACHIEVEMENT_BY_ID['golden-week']!.done(facts()), false);
  for (let d = 2; d <= 8; d++) h.s.economy.days.push({ day: d, revenue: 1000, costs: 500, penalties: 0, shipments: 12, late: 1 });
  h.s.day = 9;
  assert.equal(ACHIEVEMENT_BY_ID['golden-week']!.done(facts()), true);
  h.s.economy.days.push({ day: 9, revenue: 1000, costs: 500, penalties: 0, shipments: 100, late: 20 });
  assert.equal(ACHIEVEMENT_BY_ID['hundred-day']!.done(facts()), true);
});
