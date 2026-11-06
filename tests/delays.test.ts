/**
 * The delay breakdown: time a truck waits is booked to a cause on its shipment
 * and in today's totals, late notices name the main cause, the day's totals
 * roll over at midnight and the Performance view picks the biggest fix.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, autoResolve } from './harness';
import { addDelay, mainDelay, totalDelay } from '../src/game/systems/delaySystem';
import { deliverOutbound, lateReason } from '../src/game/systems/shipmentSystem';
import { delayView, shipmentDelayText } from '../src/game/ui-model/delays';
import { trackingView } from '../src/game/ui-model/views';
import { DAY_SIM_SECONDS, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { DELAY } from '../src/game/config/delays';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { upgradeLimit } from '../src/game/config/sites';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';

const min = (m: number) => m * SIM_SECONDS_PER_GAME_MINUTE;

test('a truck waiting in staging with no door to be had books the time to “dock”', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  h.cmd.setAutopilot(false);
  // every door out of action (the one being loaded stays offline once its truck has gone), so the arriving truck has to wait
  for (const d of Object.values(h.s.docks)) d.status = 'offline';
  h.run(120, () => h.s.trucks['TRK-2481']?.status === 'queued' || !!h.s.trucks['TRK-2481']?.checkedIn);
  const t = h.s.trucks['TRK-2481']!;
  h.cmd.moveTruckToStaging(t.id);
  h.run(60);
  const sh = h.s.shipments[t.shipmentId]!;
  assert.ok((sh.delays.dock ?? 0) > 30, `dock delay ${sh.delays.dock}`);
  assert.ok((h.s.metrics.delayToday.dock ?? 0) >= (sh.delays.dock ?? 0));
  assert.equal(mainDelay(sh), 'dock');
  assert.equal(sh.delays.assign ?? 0, 0);
});

test('a checked-in truck kept waiting while a door stands free books the time to “assign”, whose advice is not another dock', () => {
  const h = harness({ tutorial: true }); // the tutorial truck waits at the gate for the player, with two doors free
  quiet(h.s);
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  h.run(30);
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  assert.ok((sh.delays.assign ?? 0) > 20, `assign delay ${sh.delays.assign}`);
  assert.equal(sh.delays.dock ?? 0, 0, 'no dock shortage');
  assert.equal(mainDelay(sh), 'assign');
  assert.notEqual(DELAY.assign.upgrade, 'extraDock');
  h.s.metrics.delayToday = { assign: min(40) };
  assert.equal(delayView(h.s).advice?.upgrade, 'opsSoftware');
});

test('a truck the player holds in staging books nothing while a door stands free, and “dock” only once none fits', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  const id = 'TRK-2481';
  h.run(60, () => !!h.s.trucks[id]?.checkedIn);
  assert.ok(h.cmd.holdTruck(id, true).ok);
  const t = h.s.trucks[id]!;
  assert.ok(h.run(90, () => t.status === 'queued' && !t.motion), `in staging (${t.status})`);
  const sh = h.s.shipments[t.shipmentId]!;
  const assign = sh.delays.assign ?? 0;
  h.run(60);
  assert.equal(sh.delays.assign ?? 0, assign, 'its wait is the player’s choice, not a slow autopilot');
  assert.equal(sh.delays.dock ?? 0, 0, 'and no dock shortage while doors stand free');
  for (const d of Object.values(h.s.docks)) d.status = 'offline';
  h.run(60);
  assert.ok((sh.delays.dock ?? 0) > 30, `dock delay ${sh.delays.dock}`);
  assert.equal(sh.delays.assign ?? 0, assign);
});

test('a docked truck nobody works books the time to “forklift”', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  h.cmd.assignDock('TRK-2481', 'D2');
  h.run(200, () => h.s.trucks['TRK-2481']?.status === 'unloading');
  // both forklifts out of action
  for (const f of Object.values(h.s.forklifts)) f.brokenUntil = h.s.time + 1e6;
  h.run(90);
  const t = h.s.trucks['TRK-2481']!;
  assert.equal(t.status, 'waiting');
  assert.equal(t.waitCause, 'forklift');
  const sh = h.s.shipments[t.shipmentId]!;
  assert.ok((sh.delays.forklift ?? 0) > 30, `forklift delay ${sh.delays.forklift}`);
});

test('road delays are booked when the truck checks in', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  const t = h.s.trucks['TRK-2481']!;
  t.delayMinutes = 12;
  h.run(60, () => t.checkedIn);
  const sh = h.s.shipments[t.shipmentId]!;
  assert.ok(Math.abs((sh.delays.road ?? 0) - min(12)) < 1e-6);
});

test('a late delivery’s notice names what cost it the most time', () => {
  const h = harness();
  quiet(h.s);
  const sh = Object.values(h.s.shipments).find((x) => x.type === 'outbound' && x.truckId && h.s.trucks[x.truckId] && x.status !== 'inTransit')!;
  const t = h.s.trucks[sh.truckId!]!;
  addDelay(h.s, t, 'dock', min(31));
  addDelay(h.s, t, 'forklift', min(6));
  sh.deadline = h.s.time - min(14);
  assert.equal(lateReason(sh), ', lost 31 min waiting for a free dock');
  deliverOutbound(h.ctx(), sh);
  const notice = h.s.notifications.find((n) => n.title.startsWith(`${sh.id} delivered`))!;
  assert.match(notice.body, /lost 31 min waiting for a free dock/);
  assert.equal(h.s.metrics.lateByCause.dock, 1);
  assert.ok(Math.abs(totalDelay(sh) - min(37)) < 1e-6);
  assert.equal(shipmentDelayText(sh), '37 min · 31 min waiting for a dock, 6 min waiting for forklifts', 'each cause has its unit');
});

test('a truck’s time lost reads in minutes for each cause, and the tracking card’s total adds them up', () => {
  const h = harness();
  quiet(h.s);
  const sh = Object.values(h.s.shipments).find((x) => x.truckId && h.s.trucks[x.truckId] && x.status !== 'inTransit')!;
  const t = h.s.trucks[sh.truckId!]!;
  sh.delays = {};
  addDelay(h.s, t, 'assign', min(17));
  assert.equal(shipmentDelayText(sh), '17 min waiting for a dock assignment', 'one cause: no total ahead of it');
  assert.equal(trackingView(h.s, sh).lostTotal, '17 min');
  // 16.6 and 16.6 minutes: the total is the two minutes shown added up, not 33
  sh.delays = {};
  addDelay(h.s, t, 'dock', min(16.6));
  addDelay(h.s, t, 'forklift', min(16.6));
  assert.equal(shipmentDelayText(sh), '34 min · 17 min waiting for a dock, 17 min waiting for forklifts');
  assert.equal(trackingView(h.s, sh).lostTotal, '34 min');
});

test('today’s totals are kept with the day and reset at midnight', () => {
  const h = harness();
  quiet(h.s);
  const t = Object.values(h.s.trucks)[0]!;
  addDelay(h.s, t, 'gate', min(9));
  const before = h.s.metrics.delayToday.gate ?? 0;
  assert.ok(before >= min(9));
  h.run(DAY_SIM_SECONDS - h.s.time + 5, () => {
    autoResolve(h);
    return h.s.day > 1;
  });
  assert.equal(h.s.day, 2);
  const rec = h.s.economy.days[h.s.economy.days.length - 1]!;
  assert.ok((rec.delays?.gate ?? 0) >= before, 'yesterday keeps its delays');
  assert.ok((h.s.metrics.delayToday.gate ?? 0) < before, 'today starts afresh');
});

test('the breakdown ranks causes and advises on the biggest one the site can fix', () => {
  const h = harness();
  quiet(h.s);
  h.s.metrics.delayToday = { road: min(90), forklift: min(45), dock: min(30), gate: min(5) };
  h.s.metrics.lateByCause = { forklift: 2 };
  const v = delayView(h.s);
  assert.deepEqual(
    v.rows.map((r) => r.cause),
    ['road', 'forklift', 'dock', 'gate'],
  );
  assert.equal(v.totalMinutes, 170);
  assert.equal(v.rows[1]!.late, 2);
  assert.equal(v.advice?.cause, 'forklift', 'road delays are not the site’s to fix');
  assert.equal(v.advice?.upgrade, 'buyForklift');
  h.s.metrics.delayToday = { gate: min(10) };
  assert.equal(delayView(h.s).advice, null, 'small losses need no advice');
});

test('a building with no room for another dock is told to grow, not to add one; one with every dock built, neither', () => {
  const unit = createInitialState({ tutorial: false, seed: 5, start: 'unit' });
  quiet(unit);
  unit.metrics.delayToday = { dock: min(60) };
  const v = delayView(unit).advice!;
  assert.equal(v.cause, 'dock');
  assert.match(v.detail, /^This building has no room for another dock: growing it/);
  assert.equal(v.upgrade, 'extraDock', 'the Upgrades page has the size to grow into');
  const classic = createInitialState({ tutorial: false, seed: 5, start: 'classic' });
  quiet(classic);
  classic.upgrades.extraDock = 2;
  classic.metrics.delayToday = { dock: min(60) };
  const w = delayView(classic).advice!;
  assert.match(w.detail, /^Every dock this building takes is built/);
  assert.equal(w.upgrade, undefined);
  // racks: once every rack line the unit takes is built, the same
  unit.metrics.delayToday = { storage: min(60) };
  assert.match(delayView(unit).advice!.detail, /^Expand storage/, 'room for another rack line first');
  unit.upgrades.expandedStorage = upgradeLimit(UPGRADE_BY_ID.expandedStorage, unit);
  assert.match(delayView(unit).advice!.detail, /no room for more racks: growing it/);
});
