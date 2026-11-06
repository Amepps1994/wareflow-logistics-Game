import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { PEAK, YEAR_DAYS, parcelClient, peakInfo, peakPay, peakVolume } from '../src/game/config/peak';
import { agencyCrewAdds, agencyExtra, members, wanted } from '../src/game/systems/staffSystem';
import { STAFF, memberWage, skillLevel, wageRate } from '../src/game/config/staff';
import { scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { peakView } from '../src/game/ui-model/peak';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';

test('the peak runs from late November into December, with notice before it, and comes round every year', () => {
  assert.equal(peakInfo(1).phase, 'none');
  const first = PEAK.startDoy;
  const coming = peakInfo(first - PEAK.notice);
  assert.equal(coming.phase, 'coming');
  assert.equal(coming.daysToStart, PEAK.notice);
  assert.equal(peakInfo(first - PEAK.notice - 1).phase, 'none');
  const start = peakInfo(first);
  assert.equal(start.phase, 'peak');
  assert.equal(start.dayIndex, 1);
  assert.equal(start.daysLeft, PEAK.days);
  assert.equal(start.firstDay, first);
  assert.equal(start.lastDay, first + PEAK.days - 1);
  const last = peakInfo(first + PEAK.days - 1);
  assert.equal(last.phase, 'peak');
  assert.equal(last.daysLeft, 1);
  assert.equal(peakInfo(first + PEAK.days).phase, 'none');
  const nextYear = peakInfo(YEAR_DAYS + first + 2);
  assert.equal(nextYear.phase, 'peak');
  assert.equal(nextYear.year, 1);
  assert.equal(nextYear.dayIndex, 3);
});

test('during the peak the post and parcel carriers book far more trucks, everyone else a few more, and every pallet pays more', () => {
  assert.equal(parcelClient(['PCL-M']), true);
  assert.equal(parcelClient(['MAIL-B', 'BX-M']), true);
  assert.equal(parcelClient(['BX-M', 'WTR-24']), false);
  assert.equal(peakVolume(1, ['PCL-M']), 1);
  assert.equal(peakVolume(PEAK.startDoy, ['PCL-M']), PEAK.volumeParcels);
  assert.equal(peakVolume(PEAK.startDoy, ['BX-M']), PEAK.volumeGoods);
  assert.equal(peakPay(1), 1);
  assert.equal(peakPay(PEAK.startDoy + 1), PEAK.pay);
  // the same order books for more on a peak day
  const a = harness();
  const b = harness();
  quiet(a.s);
  quiet(b.s);
  b.s.day = PEAK.startDoy;
  const ra = a.s.shipments[scheduleOutbound(a.ctx(), { pallets: 4, priority: 'standard' })!]!.revenue;
  const rb = b.s.shipments[scheduleOutbound(b.ctx(), { pallets: 4, priority: 'standard' })!]!.revenue;
  assert.ok(Math.abs(rb / ra - PEAK.pay) < 0.02, `${rb} against ${ra}`);
});

test('agency crews add a sorter to every shift and a second gate clerk, at a premium, only around the peak, and go first when cut', () => {
  const h = harness({ start: 'unit' });
  quiet(h.s);
  assert.equal(h.cmd.setAgencyCrews(1).ok, false, 'not in October');
  h.s.day = PEAK.startDoy - 1;
  const sortersBefore = wanted(h.s, 'day', 'sorter');
  const clerksBefore = wanted(h.s, 'evening', 'clerk');
  assert.equal(clerksBefore, 1);
  assert.ok(agencyCrewAdds(h.s).includes('sorter'));
  assert.ok(h.cmd.setAgencyCrews(1).ok, 'in the run-up');
  assert.equal(h.s.staffing.agency, 1);
  assert.equal(wanted(h.s, 'day', 'sorter'), sortersBefore + 1);
  assert.equal(wanted(h.s, 'evening', 'clerk'), 2);
  assert.equal(agencyExtra(h.s, 'operator', 2), 0, 'operators are never agency');
  const temps = members(h.s).filter((m) => m.agency && !m.dismissed);
  assert.equal(temps.length, 3 + 3, 'a sorter and a clerk on each of three shifts');
  for (const m of temps) {
    assert.ok(m.role === 'sorter' || m.role === 'clerk');
    assert.ok(Math.abs(memberWage(m) - wageRate(m.role, m.shift, skillLevel(m.xp)) * PEAK.crewPremium) < 1e-9, 'the premium');
  }
  const own = members(h.s).filter((m) => !m.agency && !m.dismissed).length;
  assert.ok(h.cmd.setAgencyCrews(2).ok);
  assert.equal(wanted(h.s, 'night', 'sorter'), Math.min(STAFF.maxSorters, sortersBefore + 2), 'two crews, within the most sorters a shift can have');
  assert.equal(wanted(h.s, 'night', 'clerk'), 2, 'the second crew adds no clerk');
  assert.equal(h.cmd.setAgencyCrews(5).ok, true);
  assert.equal(h.s.staffing.agency, PEAK.maxCrews, 'capped');
  assert.ok(h.cmd.setAgencyCrews(0).ok);
  assert.equal(members(h.s).filter((m) => m.agency && !m.dismissed).length, 0, 'the temps are let go');
  assert.equal(members(h.s).filter((m) => !m.agency && !m.dismissed).length, own, 'the roster\'s own people stay');
  assert.ok(h.cmd.setAgencyCrews(1).ok, 'and can be taken on again');
  h.s.day = PEAK.startDoy + PEAK.days + 2;
  assert.equal(h.cmd.setAgencyCrews(2).ok, false, 'not once it is over');
  assert.ok(h.cmd.setAgencyCrews(0).ok, 'but they can always be let go');
});

test('the network announces the peak ahead, when it begins, and reports it with the crews released when it is over', () => {
  const state = createInitialState({ tutorial: false, seed: 20481, start: 'unit' });
  quiet(state);
  const net = new Network([state]);
  const s = net.active.state;
  const titles = () => s.notifications.map((n) => n.title);
  s.day = PEAK.startDoy - PEAK.notice;
  net.checkPeak();
  assert.ok(titles().some((t) => t.startsWith('Peak season in 3 days')), 'announced');
  net.checkPeak();
  assert.equal(titles().filter((t) => t.startsWith('Peak season in')).length, 1, 'once');
  s.day = PEAK.startDoy;
  net.checkPeak();
  assert.ok(titles().includes('Peak season has begun'));
  s.staffing.agency = 1;
  // nine days of records
  for (let d = PEAK.startDoy; d < PEAK.startDoy + PEAK.days; d++) s.economy.days.push({ day: d, revenue: 1000, costs: 400, penalties: 0, shipments: 10, late: 1 });
  s.day = PEAK.startDoy + PEAK.days;
  net.checkPeak();
  const report = s.notifications.find((n) => n.title === 'Peak season is over');
  assert.ok(report, 'reported');
  assert.ok(report.body.includes(`${10 * PEAK.days} shipments`), report.body);
  assert.ok(report.body.includes('90% on time'), report.body);
  assert.ok(report.body.includes('released'), report.body);
  assert.equal(s.staffing.agency, 0, 'crews released');
  net.checkPeak();
  assert.equal(s.notifications.filter((n) => n.title === 'Peak season is over').length, 1, 'reported once');
  // the view during the peak
  s.day = PEAK.startDoy + 2;
  s.metrics.completedToday = 4;
  s.economy.revenueToday = 300;
  const v = peakView(net.states, s)!;
  assert.equal(v.phase, 'peak');
  assert.equal(v.dayIndex, 3);
  assert.equal(v.shipments, 10 * PEAK.days + 4);
  assert.equal(v.revenue, 1000 * PEAK.days + 300);
  s.day = 1;
  assert.equal(peakView(net.states, s), null);
});

test('agency crews and the temps survive a save', () => {
  const h = harness({ start: 'unit' });
  quiet(h.s);
  h.s.day = PEAK.startDoy;
  assert.ok(h.cmd.setAgencyCrews(1).ok);
  const temp = members(h.s).find((m) => m.agency)!;
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))));
  assert.ok(res);
  assert.equal(res.state.staffing.agency, 1);
  assert.equal(res.state.staff[temp.id]?.agency, true);
});
