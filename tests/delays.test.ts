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
import { DAY_SIM_SECONDS, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';

const min = (m: number) => m * SIM_SECONDS_PER_GAME_MINUTE;

test('a truck waiting in staging for a dock books the time to “dock”', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  h.cmd.setAutopilot(false);
  // fill every dock so the arriving truck has to wait
  for (const d of Object.values(h.s.docks)) if (!d.truckId) d.status = 'offline';
  h.run(120, () => h.s.trucks['TRK-2481']?.status === 'queued' || !!h.s.trucks['TRK-2481']?.checkedIn);
  const t = h.s.trucks['TRK-2481']!;
  h.cmd.moveTruckToStaging(t.id);
  h.run(60);
  const sh = h.s.shipments[t.shipmentId]!;
  assert.ok((sh.delays.dock ?? 0) > 30, `dock delay ${sh.delays.dock}`);
  assert.ok((h.s.metrics.delayToday.dock ?? 0) >= (sh.delays.dock ?? 0));
  assert.equal(mainDelay(sh), 'dock');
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
  assert.match(shipmentDelayText(sh), /^37 min · waiting for a dock 31, waiting for forklifts 6$/);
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
