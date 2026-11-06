import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { dayReport, lastRecordedDay } from '../src/game/ui-model/dayReport';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { DAY_SIM_SECONDS, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import type { DayRecord, GameState } from '../src/types/game';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

function site(siteId: string, days: DayRecord[]): GameState {
  const s = createInitialState({ tutorial: false, seed: 20481 });
  s.siteId = siteId;
  s.economy.days = days;
  return s;
}

const rec = (day: number, over: Partial<DayRecord> = {}): DayRecord => ({ day, revenue: 10000, costs: 6000, penalties: 0, shipments: 40, late: 0, delays: {}, ...over });

test('no report before the first midnight', () => {
  assert.equal(lastRecordedDay([site('southfield', [])]), -1);
  assert.equal(dayReport([site('southfield', [])]), null);
});

test('the report sums the closed day and compares it with the day before', () => {
  const s = site('southfield', [rec(1, { revenue: 8000 }), rec(2, { revenue: 12000, penalties: 500, late: 2 })]);
  const r = dayReport([s])!;
  assert.equal(r.day, 2);
  assert.equal(r.net, 12000 - 6000 - 500);
  assert.equal(r.vsPrevious, 5500 - 2000);
  assert.equal(r.onTime, 38 / 40);
  assert.equal(r.tone, 'good');
  assert.deepEqual(r.sites, [], 'one site needs no breakdown');
  assert.equal(dayReport([s], 1)!.vsPrevious, null, 'nothing to compare day 1 with');
});

test('a loss or many late shipments change the headline', () => {
  assert.equal(dayReport([site('southfield', [rec(3, { costs: 11000 })])])!.tone, 'bad');
  const late = dayReport([site('southfield', [rec(3, { late: 8 })])])!;
  assert.equal(late.tone, 'warn');
  assert.match(late.headline, /8 shipments late/);
  assert.match(dayReport([site('southfield', [rec(3)])])!.headline, /every shipment on time/);
});

test('the biggest fixable delay is named, with the site it mostly happened at', () => {
  const a = site('southfield', [rec(4, { delays: { dock: 30 * MIN, road: 300 * MIN } })]);
  const b = site('riverside', [rec(4, { revenue: 3000, delays: { dock: 90 * MIN, forklift: 50 * MIN } })]);
  const r = dayReport([a, b])!;
  assert.equal(r.advice?.cause, 'dock', 'road delays are outside the site’s control');
  assert.match(r.advice?.title ?? '', /2\.0 h lost, mostly at Riverside Hub/);
  assert.equal(r.advice?.upgrade, 'extraDock');
  assert.deepEqual(
    r.sites.map((x) => [x.siteId, x.net]),
    [
      ['southfield', 4000],
      ['riverside', -3000],
    ],
  );
  assert.equal(r.net, 1000);
  assert.equal(dayReport([site('southfield', [rec(4, { delays: { gate: 10 * MIN } })])])!.advice, null, 'small delays need no advice');
});

test('midnight in the simulation produces the report for the day that closed', () => {
  const h = harness();
  quiet(h.s);
  h.s.economy.revenueToday = 4200;
  h.s.economy.costsToday = 1800;
  h.s.time = DAY_SIM_SECONDS - (8 * 3600) / 10 - 2; // 23:59 on day 1
  h.run(4);
  const r = dayReport([h.s])!;
  assert.equal(r.day, 1);
  assert.equal(lastRecordedDay([h.s]), 1);
  assert.ok(r.revenue >= 4200, 'the day’s revenue is in the report');
  assert.ok(r.costs >= 1800, 'the day’s running costs are in the report');
});

test('the report adds up the XP each site’s shipments earned that day; a day saved before it was kept has none', () => {
  const r = dayReport([site('southfield', [rec(3, { xp: 2400 })]), site('riverside', [rec(3, { xp: 600 })])])!;
  assert.equal(r.xp, 3000);
  assert.equal(dayReport([site('southfield', [rec(3)])])!.xp, null);
  // the day closes with the XP its shipments earned, and the next starts from none
  const h = harness();
  quiet(h.s);
  h.s.metrics.xpToday = 1234;
  h.s.time = DAY_SIM_SECONDS - (8 * 3600) / 10 - 0.05; // a tick before midnight
  h.run(0.2);
  // (the jump to midnight lands the order already on the road, which adds its own)
  assert.ok(h.s.economy.days.at(-1)!.xp! >= 1234);
  assert.equal(h.s.metrics.xpToday, 0);
});

test('the day report never advises a dock the building has no room for: it says growing makes room', () => {
  const unit = createInitialState({ tutorial: false, seed: 20481, start: 'unit' });
  unit.economy.days = [rec(2, { delays: { dock: 120 * MIN } })];
  const r = dayReport([unit])!;
  assert.equal(r.advice?.cause, 'dock');
  assert.match(r.advice.detail, /^This building has no room for another dock: growing it/);
  assert.doesNotMatch(r.advice.detail, /^Add a dock/);
});
