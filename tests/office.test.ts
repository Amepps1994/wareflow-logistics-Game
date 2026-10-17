import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { SIM_SECONDS_PER_GAME_MINUTE, SAVE } from '../src/game/config/balance';
import { OFFICE, OFFICE_LEVELS, officeDesks } from '../src/game/config/office';
import { SKILL } from '../src/game/config/staff';
import { members } from '../src/game/systems/staffSystem';
import { officeEffects, officeStrength } from '../src/game/systems/officeEffects';
import { graceFor, offerPace } from '../src/game/systems/contractSystem';
import { penalize } from '../src/game/simulation/helpers';
import { computeModifiers } from '../src/game/simulation/context';
import { learnRate } from '../src/game/systems/staffSystem';
import { SLA } from '../src/game/config/contracts';
import { upgradeLimit, needsBiggerSize, sizeForNextLevel } from '../src/game/config/sites';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { officeView } from '../src/game/ui-model/office';
import { staffView } from '../src/game/ui-model/staff';
import type { GameState, OfficeRole } from '../src/types/game';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;
/** Sim time of a clock time on day 1 (a new game starts at 08:00). */
const at = (h: number, m = 0) => (h - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE;

const unit = (seed = 20481) => harness({ tutorial: false, seed, start: 'unit' });

const inRole = (s: GameState, role: OfficeRole) => members(s).filter((m) => m.role === role && !m.dismissed);

test('the office block is rented a floor at a time, as the building grows', () => {
  const h = unit();
  const s = h.s;
  quiet(s);
  s.economy.cash = 200000;
  const def = UPGRADE_BY_ID.siteOffice;
  assert.equal(upgradeLimit(def, s), 1, 'a small unit rents a corner of the ground floor');
  assert.equal(officeDesks(0), 0);
  assert.ok(!needsBiggerSize(def, s));
  const r = h.cmd.purchaseUpgrade('siteOffice');
  assert.ok(r.ok, r.message);
  assert.equal(s.upgrades.siteOffice, 1);
  assert.equal(officeDesks(1), 2);
  assert.equal(s.economy.cash, 200000 - OFFICE_LEVELS[0]!.cost);
  // the next stage needs a warehouse
  assert.equal(h.cmd.purchaseUpgrade('siteOffice').ok, false);
  assert.ok(needsBiggerSize(def, s), 'the next stage waits for a bigger building');
  assert.equal(sizeForNextLevel(def, s)?.name, 'Warehouse');
  s.building = { size: 2, expansions: 1 };
  assert.equal(upgradeLimit(def, s), 2);
  assert.ok(h.cmd.purchaseUpgrade('siteOffice').ok);
  assert.equal(officeDesks(2), 4);
  s.building = { size: 3, expansions: 2 };
  assert.ok(h.cmd.purchaseUpgrade('siteOffice').ok);
  assert.equal(officeDesks(3), 7);
  assert.equal(h.cmd.purchaseUpgrade('siteOffice').message, 'Already at maximum.');
  // a site from before warehouse sizes can rent the whole block
  const legacy = harness();
  assert.equal(upgradeLimit(def, legacy.s), 3);
});

test('desks are filled from the Staff tab: within the office and each role, by people who walk to the office on the day shift', () => {
  const h = unit();
  const s = h.s;
  quiet(s);
  assert.equal(h.cmd.setOfficeCount('accountant', 1).ok, false, 'no office yet');
  s.upgrades.siteOffice = 1; // two desks
  assert.ok(h.cmd.setOfficeCount('accountant', 1).ok);
  assert.ok(h.cmd.setOfficeCount('manager', 1).ok);
  assert.equal(inRole(s, 'accountant').length, 1);
  assert.equal(inRole(s, 'manager').length, 1);
  const full = h.cmd.setOfficeCount('it', 1);
  assert.equal(full.ok, false, full.message);
  assert.match(full.message, /Every desk is taken/);
  assert.equal(h.cmd.setOfficeCount('manager', 2).ok, false, 'the office takes one manager');
  for (const m of [...inRole(s, 'accountant'), ...inRole(s, 'manager')]) assert.equal(m.shift, 'day');
  // 08:00: the day shift is on, so they come in now and walk from the car park to the office door
  assert.ok(h.run(10 * SIM_SECONDS_PER_GAME_MINUTE, () => inRole(s, 'accountant')[0]!.status === 'working'), 'the accountant reached the office');
  const acc = inRole(s, 'accountant')[0]!;
  assert.equal(acc.post?.kind, 'office');
  assert.ok(!acc.indoor, 'the office is outside the warehouse');
  const v = staffView(s);
  assert.ok(v.groups.some((g) => g.role === 'office' && g.rows.some((r) => r.id === acc.id)), 'listed under Office staff');
  assert.equal(v.office.used, 2);
  assert.equal(v.office.desks, 2);
  // wages: paid while on site, like everyone else
  const before = s.staffing.wagesToday;
  h.run(HOUR);
  assert.ok(s.staffing.wagesToday > before);
  // and home at the end of the day shift
  h.run(at(14, 30) - s.time);
  assert.ok(h.run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => acc.status === 'offsite'), 'home after 14:00');
  // let go: stays on the books for a day, no effect meanwhile
  assert.ok(h.cmd.setOfficeCount('accountant', 0).ok);
  assert.ok(acc.dismissed);
  assert.equal(officeEffects(s).dispute, 0);
});

test('accountants dispute a share of every penalty and cut the running costs, more so the more skilled they are', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  s.upgrades.siteOffice = 3;
  assert.ok(h.cmd.setOfficeCount('accountant', 1).ok);
  const acc = inRole(s, 'accountant')[0]!;
  acc.trait = 'quickLearner';
  acc.xp = 0;
  assert.equal(officeStrength(s, 'accountant'), 1);
  const fx = officeEffects(s);
  assert.equal(fx.dispute, OFFICE.disputeShare);
  assert.equal(fx.costCut, OFFICE.costShare);
  const cash = s.economy.cash;
  penalize(h.ctx(), 1000, 'Late delivery');
  assert.equal(s.economy.cash, cash - 780, 'a rookie accountant disputes 22%');
  assert.equal(s.office.disputedToday, 220);
  assert.equal(s.economy.penaltiesToday, 780);
  // an expert organiser counts for more, and two accountants are capped
  acc.xp = SKILL.xpFor[2]!;
  acc.trait = 'organiser';
  h.run(1);
  assert.ok(Math.abs(officeStrength(s, 'accountant') - OFFICE.skill[2]! * 1.2) < 1e-9, 'an expert organiser counts for 1.6 × 1.2');
  assert.ok(officeEffects(s).dispute > OFFICE.disputeShare);
  assert.ok(h.cmd.setOfficeCount('accountant', 2).ok);
  for (const m of inRole(s, 'accountant')) {
    m.xp = SKILL.xpFor[2]!;
    m.trait = 'organiser';
  }
  h.run(1);
  assert.equal(officeEffects(s).dispute, OFFICE.disputeCap);
  assert.equal(officeEffects(s).costCut, OFFICE.costCap);
  // running costs: an hour costs less than without the office
  const costed = () => s.economy.costsTotal + s.economy.costAccumulator - s.staffing.wagesTotal;
  const a = costed();
  h.run(HOUR);
  const withOffice = costed() - a;
  const plain = harness();
  quiet(plain.s);
  plain.run(1);
  const b = plain.s.economy.costsTotal + plain.s.economy.costAccumulator - plain.s.staffing.wagesTotal;
  plain.run(HOUR);
  const without = plain.s.economy.costsTotal + plain.s.economy.costAccumulator - plain.s.staffing.wagesTotal - b;
  assert.ok(withOffice < without * 0.9, `running costs $${withOffice.toFixed(0)} with accountants, $${without.toFixed(0)} without`);
  assert.ok(s.office.costSavedToday > 0);
});

test('an operations manager has the yard autopilot react sooner and the floor learn faster', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  const plain = computeModifiers(s, h.L()).autopilotDelay;
  s.upgrades.siteOffice = 3;
  assert.ok(h.cmd.setOfficeCount('manager', 1).ok);
  h.run(1);
  assert.equal(computeModifiers(s, h.L()).autopilotDelay, plain * OFFICE.autopilotFactor);
  const op = members(s).find((m) => m.role === 'operator')!;
  op.trait = 'quickLearner';
  const mgr = inRole(s, 'manager')[0]!;
  mgr.trait = 'quickLearner';
  mgr.xp = 0;
  assert.equal(learnRate(s, op), 2 * (1 + OFFICE.learnBonus));
  assert.equal(learnRate(s, mgr), 2, 'the office does not coach itself');
});

test('IT makes mismatches rarer, scanners quicker, and fixes stock records from the system without a recount', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  s.upgrades.siteOffice = 3;
  assert.ok(h.cmd.setOfficeCount('it', 1).ok);
  const tech = inRole(s, 'it')[0]!;
  tech.trait = 'quickLearner';
  tech.xp = 0;
  const fx = officeEffects(s);
  assert.equal(fx.mismatch, 1 - OFFICE.mismatchCut);
  assert.ok(Math.abs(fx.scanPace - 1 / 1.25) < 1e-9);
  assert.ok(Math.abs(computeModifiers(s, h.L()).scanPace - 1 / 1.25) < 1e-9);
  // a pallet in the racks whose records are out
  const p = Object.values(s.pallets).find((x) => x.loc.kind === 'slot' && h.L().slots[x.loc.slotId]?.kind === 'rack' && !x.taskId)!;
  p.units -= 7;
  assert.ok(h.run(OFFICE.reconcileMinutes * SIM_SECONDS_PER_GAME_MINUTE + 5, () => p.recordedUnits === p.units), 'reconciled within ten game minutes');
  assert.equal(s.office.recordsFixedToday, 1);
  assert.ok(s.notifications.some((n) => n.title === `Records fixed: ${p.id}`));
});

test('account managers bring contract offers sooner and clients more patience', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  const pace = offerPace(s);
  assert.equal(graceFor(s), SLA.grace);
  s.upgrades.siteOffice = 3;
  assert.ok(h.cmd.setOfficeCount('sales', 1).ok);
  const am = inRole(s, 'sales')[0]!;
  am.trait = 'quickLearner';
  am.xp = 0;
  assert.ok(Math.abs(offerPace(s) - pace * (1 - OFFICE.offerCut)) < 1e-9);
  assert.equal(graceFor(s), SLA.grace + OFFICE.gracePer);
  const v = officeView(s);
  assert.ok(v.staffed);
  assert.match(v.rows.find((r) => r.role === 'sales')!.text, /25% sooner/);
});

test('a 1.4.0 save (version 7) loads with an empty office and plays on', () => {
  const h = harness();
  h.run(20);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  file.version = 7;
  delete file.state.office;
  delete file.state.staffing.office;
  const res = restoreSave(file)!;
  assert.ok(res, 'a version 7 save is accepted');
  const s = res.state;
  assert.equal(s.schema, SAVE.version);
  assert.deepEqual(s.staffing.office, { manager: 0, logistics: 0, accountant: 0, it: 0, sales: 0 });
  assert.deepEqual(s.office, { disputedToday: 0, costSavedToday: 0, recordsFixedToday: 0, nextReconcileAt: 0, trackingToday: 0, advisedToday: 0 });
  assert.equal(officeEffects(s).dispute, 0);
  assert.equal(s.staffing.roster.counts.night.checker, 3, 'the floor roster is as it was');
  const sim = new Simulation(s);
  for (let i = 0; i < 30 * 60; i++) sim.tick();
  assert.ok(Number.isFinite(sim.state.economy.cash));
  // and a save with the office in it keeps it
  s.upgrades.siteOffice = 1;
  s.staffing.office.accountant = 1;
  const back = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))))!.state;
  assert.equal(back.staffing.office.accountant, 1);
  assert.equal(back.upgrades.siteOffice, 1);
});
