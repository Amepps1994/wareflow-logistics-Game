/**
 * The capacity forecast in words (ui-model/capacity) and everywhere it is read: the Contracts tab and its offers, the
 * upgrade cards, Needs attention, the delay advice and the day report's look at an upgrade. One reading, so they
 * never disagree: the bottleneck is named with its reason, an action is offered only where the site can take it, a
 * limit the site does not have reads as such, and nothing claims more than the figures can say.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { capacityForecast } from '../src/game/systems/capacityForecast';
import { capacityView, offerCapacity } from '../src/game/ui-model/capacity';
import { contractsView } from '../src/game/ui-model/contracts';
import { upgradeImpact } from '../src/game/ui-model/upgradeImpact';
import { bottlenecks } from '../src/game/ui-model/views';
import { delayView } from '../src/game/ui-model/delays';
import { afterAction, dayReport, type DecisionNote } from '../src/game/ui-model/dayReport';
import { makeOffer } from '../src/game/systems/contractSystem';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import type { ContractTerms, GameState } from '../src/types/game';

function heavy(scale = 1): ContractTerms {
  return { inPerDay: 18 * scale, outPerDay: 22 * scale, pallets: [8, 12], truckKinds: ['semi'], expressShare: 0, unloadWindow: 120, loadWindow: 150, rateIn: 20, rateOut: 30, sla: 0.9, termDays: 5 };
}

/** Regional with ten forklifts and a big client signed: its one sorting area is the limit. */
function sortingBound(): { s: GameState; sim: Simulation } {
  const base = createInitialState({ tutorial: false, seed: 7 });
  const s = createSiteState('regional', { seed: 7, time: 0, tick: 0, day: 1, cash: 500000, reputation: 80, progress: { ...base.progress, level: 4 } });
  quiet(s);
  const sim = new Simulation(s);
  const cmd = createCommands(sim);
  for (let i = 0; i < 6; i++) assert.ok(cmd.purchaseUpgrade('buyForklift').ok);
  // the new forklifts' operators walk in and board (Needs attention lists a forklift with nobody aboard first)
  for (let i = 0; i < 30 * 240; i++) sim.tick();
  quiet(s);
  const c = Object.values(s.contracts.active).find((x) => x.status === 'active')!;
  c.terms = heavy(1.3);
  return { s, sim };
}

/**
 * A career from before the hub: the classic three-dock building with its sorting area bought, eight forklifts and a
 * big client signed. The sorting area's lane, which the forklifts go into one at a time, is its limit.
 */
function classicSortingBound(): { s: GameState; sim: Simulation } {
  const s = createInitialState({ tutorial: false, seed: 7, start: 'classic' });
  s.progress.level = 4;
  s.economy.cash = 500000;
  quiet(s);
  const sim = new Simulation(s);
  const cmd = createCommands(sim);
  assert.ok(cmd.purchaseUpgrade('sortingArea').ok);
  for (let i = 0; i < 6; i++) assert.ok(cmd.purchaseUpgrade('buyForklift').ok);
  for (let i = 0; i < 30 * 240; i++) sim.tick();
  quiet(s);
  const c = Object.values(s.contracts.active).find((x) => x.status === 'active')!;
  c.terms = heavy(1.3);
  return { s, sim };
}

test('a site held by its sorting area: the tab names it, says why, and offers no forklift as the fix', () => {
  const { s } = classicSortingBound();
  const v = capacityView(s);
  assert.equal(v.bottleneck, 'sorting');
  assert.equal(v.label, 'Overloaded');
  assert.match(v.headline, /^Sorting area \d+%: the likely bottleneck( \(.* is only an estimate\))?\.$/);
  assert.match(v.why, /one forklift at a time/);
  assert.match(v.why, /Another forklift would queue for it/);
  assert.doesNotMatch(v.advice, /[Aa]nother forklift adds/);
  assert.ok(!v.actions.some((a) => a.kind === 'upgrade' && a.id === 'buyForklift'));
  assert.ok(v.actions.some((a) => a.kind === 'look' && a.entity.kind === 'slot'), 'a button that shows the sorting area');
  const row = v.rows.find((r) => r.id === 'sorting')!;
  assert.equal(row.note, 'one forklift at a time');
  assert.ok(row.bottleneck);
  assert.ok(v.risks.length >= 0 && v.basis.includes('not predicted'));
  // an offer that adds deliveries says the same, and that a forklift alone would not ease it
  const o = offerCapacity(s, { add: { terms: heavy(0.3), skus: ['BX-M'] } });
  assert.match(o.summary, /^Sorting area \d+%, likely the bottleneck.*Another forklift alone would not ease it\./);
  // the upgrade card for a forklift agrees
  const fl = upgradeImpact(s, 'buyForklift');
  assert.equal(fl.fitTone, 'warn');
  assert.match(fl.fit, /The sorting area is the likely bottleneck, and it takes one forklift at a time/);
  assert.match(fl.load, /It leaves the likely bottleneck as it is: Sorting area about \d+%\./);
  // and Needs attention, pointing at the sorting area
  const item = bottlenecks(s).find((b) => b.id === 'capacity')!;
  assert.ok(item, 'listed');
  assert.match(item.title, /^Rush-hour forecast: Sorting area \d+%$/);
  assert.equal(item.entity?.kind, 'slot');
  assert.notEqual(item.upgrade, 'buyForklift');
});

test('the conveyor backing up: the advice names the sorting area’s lane or the forklifts, not the sorters, when they kept up', () => {
  const { s } = classicSortingBound();
  assert.equal(capacityForecast(s).bottleneck, 'sorting');
  s.metrics.delayToday = { sorting: 90 * SIM_SECONDS_PER_GAME_MINUTE };
  const a = delayView(s).advice!;
  assert.equal(a.cause, 'sorting');
  assert.match(a.detail, /The sorters kept up: the limit is the sorting area's lane/);
  assert.notEqual(a.upgrade, 'buyForklift');
  assert.equal(a.staff, false);
  // the day report says the same
  s.economy.days.push({ day: s.day, revenue: 0, costs: 0, penalties: 0, shipments: 10, late: 2, delays: { sorting: 90 * SIM_SECONDS_PER_GAME_MINUTE }, xp: 0 });
  const r = dayReport([s], s.day)!;
  assert.match(r.advice!.detail, /The sorters kept up/);
  // a hub's chutes are cleared by its sorters alone (no forklift lane, no put-away): its advice is about them, and
  // names the chutes and the holding rows rather than sort lanes and racks
  const hub = sortingBound().s;
  hub.metrics.delayToday = { sorting: 90 * SIM_SECONDS_PER_GAME_MINUTE };
  const b = delayView(hub).advice!;
  assert.equal(b.cause, 'sorting');
  assert.match(b.detail, /Every chute in the sort hall was full, .* push them to the holding rows sooner/);
  assert.equal(b.staff, true);
  assert.equal(b.upgrade, undefined);
});

test('a short evening crew: the tab points at the Staff tab and the shift, not at buying', () => {
  const { s, sim } = sortingBound();
  const c = Object.values(s.contracts.active).find((x) => x.status === 'active')!;
  c.terms = heavy(0.6);
  const cmd = createCommands(sim);
  assert.ok(cmd.setAutoCrew(false).ok);
  assert.ok(cmd.setStaffCount('day', 'operator', 10).ok);
  assert.ok(cmd.setStaffCount('evening', 'operator', 2).ok);
  assert.ok(cmd.setStaffCount('night', 'operator', 10).ok);
  const v = capacityView(s);
  assert.equal(v.bottleneck, 'forklifts');
  assert.match(v.why, /^2 crewed forklifts for about \d+(\.\d)? pallet moves an hour at the evening rush\.$/);
  assert.match(v.advice, /2 of 10 have an operator on the evening shift \(Staff tab\)/);
  assert.ok(v.actions.some((a) => a.kind === 'staff'));
  assert.ok(v.risks.some((r) => /evening crew has 2 operators for 10 forklifts/.test(r)));
  assert.equal(v.rows.find((r) => r.id === 'forklifts')!.note, 'evening crew');
});

test('a site without a sorting area lists it as not built; an upgrade it cannot take is never offered as the fix', () => {
  const h = harness();
  quiet(h.s);
  const v = contractsView(h.s).load;
  const row = v.rows.find((r) => r.id === 'sorting')!;
  assert.equal(row.pct, null);
  assert.equal(row.note, 'no sorting area');
  // fill the doors: another dock is the fix while the building has room, and is not offered once it has none
  const c = Object.values(h.s.contracts.active).find((x) => x.status === 'active')!;
  c.terms = { ...heavy(0.6), pallets: [10, 14] };
  const f = capacityForecast(h.s);
  if (f.bottleneck === 'docks') {
    assert.ok(capacityView(h.s).actions.some((a) => a.kind === 'upgrade' && a.id === 'extraDock'));
    h.s.upgrades.extraDock = 9;
    assert.ok(!capacityView(h.s).actions.some((a) => a.kind === 'upgrade' && a.id === 'extraDock'), 'no room: no button');
  }
  // the sorting area itself: the upgrade card says it adds one (new)
  h.s.upgrades.extraDock = 0;
  h.s.progress.level = 2;
  assert.match(upgradeImpact(h.s, 'sortingArea').load, /Sorting area about \d+% \(new\)/);
});

test('an offer card shows the limits it moves, with the bottleneck after it named; a renewal reads as its new terms', () => {
  const h = harness();
  quiet(h.s);
  const offer = makeOffer(h.s)!;
  h.s.contracts.offers.push(offer);
  const card = contractsView(h.s).offers[0]!;
  assert.ok(card.capacity.rows.some((r) => r.after !== undefined), 'before and after');
  assert.ok(card.capacity.rows.filter((r) => r.bottleneck).length <= 1);
  assert.match(card.impact, /^[A-Z][a-z ]+ \d+%(, the tightest|, likely the bottleneck)/);
  const c = Object.values(h.s.contracts.active).find((x) => x.status === 'active')!;
  h.s.contracts.offers.push({ ...offer, id: 'OF-R', renewalOf: c.id, terms: c.terms });
  const renewal = contractsView(h.s).offers.find((o) => o.id === 'OF-R')!;
  for (const r of renewal.capacity.rows) if (r.pct !== null) assert.equal(r.after, r.pct, `${r.id}: the same terms renewed change nothing`);
});

test('two sites: each forecast counts its own doors, forklifts and racks', () => {
  const base = createInitialState({ tutorial: false, seed: 3 });
  const reg = createSiteState('regional', { seed: 3, time: 0, tick: 0, day: 1, cash: 1, reputation: 80, progress: { ...base.progress, level: 4 } });
  quiet(base);
  quiet(reg);
  const a = capacityForecast(base);
  const b = capacityForecast(reg);
  const doors = (s: GameState) => Object.keys(s.docks).length;
  assert.notEqual(doors(base), doors(reg));
  // the same client signed at both: the site with more doors and forklifts reads lower on them
  const t = heavy(0.3);
  const fa = capacityForecast(base, { add: { terms: t } });
  const fb = capacityForecast(reg, { add: { terms: t } });
  const docks = (f: typeof a) => f.dimensions.find((d) => d.id === 'docks')!.utilisation!;
  assert.ok(docks(fb) - docks(b) < docks(fa) - docks(a), 'Regional’s five doors take it more easily');
});

test('the day report looks at an upgrade bought the day before: what it was to ease, and what the next full day showed', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const rec = (day: number, dock: number, shipments: number, late: number) => ({ day, revenue: 1000, costs: 500, penalties: 0, shipments, late, delays: { dock: dock * SIM_SECONDS_PER_GAME_MINUTE }, xp: 0 });
  s.economy.days.push(rec(4, 130, 30, 5), rec(5, 90, 31, 3), rec(6, 40, 33, 1));
  const note: DecisionNote = { session: 1, siteId: 'southfield', upgrade: 'extraDock', name: 'Additional loading dock', day: 5, expects: [{ id: 'docks', a: 92, b: 74 }] };
  const lines = afterAction([s], [note], 1, 6);
  assert.equal(lines.length, 1);
  assert.match(lines[0]!, /^Additional loading dock \(day 5\) was expected to ease doors \(92% → about 74% at the rush\)\. Trucks lost 40 min to waiting for a dock on day 6, against 2\.2 h on day 4; 33 shipped \(1 late\) against 30 \(5\)\./);
  assert.match(lines[0]!, /not a controlled test\.$/);
  // another session's note, a day with no record before, or the wrong day: nothing
  assert.deepEqual(afterAction([s], [note], 2, 6), []);
  assert.deepEqual(afterAction([s], [{ ...note, day: 4 }], 1, 5).length, 0);
  assert.deepEqual(afterAction([s], [note], 1, 7), []);
});

test('the tightest limit is never named above a higher figure in the same box: a higher estimate is said to be one', () => {
  const h = harness({ start: 'classic', seed: 3 });
  quiet(h.s);
  const f = capacityForecast(h.s);
  const set = (id: string, u: number) => {
    const d = f.dimensions.find((x) => x.id === id)!;
    d.applicable = true;
    d.utilisation = u;
    if (id === 'docks') d.queue = [];
  };
  for (const d of f.dimensions) if (d.utilisation !== null) d.utilisation = Math.min(d.utilisation, 0.5);
  set('docks', 0.79);
  set('doorLanes', 0.84);
  f.bottleneck = 'docks';
  f.overall = 0.84;
  f.status = 'room';
  const v = capacityView(h.s, f);
  assert.equal(v.headline, 'Doors 79%: the tightest limit (Door lanes 84% is only an estimate).');
  // with nothing higher, as before
  set('doorLanes', 0.6);
  f.overall = 0.79;
  assert.equal(capacityView(h.s, f).headline, 'Doors 79%: the tightest limit.');
});
