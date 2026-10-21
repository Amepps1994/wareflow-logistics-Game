/**
 * Off-peak deliveries (systems/offPeak.ts): an agreement starts at the next midnight; while it holds, the client's
 * deliveries never arrive in the rush hours yet keep coming at about the same number a day, at the discount; going back
 * works the same way; the rush-hour forecast counts no deliveries from such a client; it all survives a save.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { OFF_PEAK } from '../src/game/config/appointments';
import { DAY_SIM_SECONDS, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { TRAFFIC } from '../src/game/config/contracts';
import { CLOSED_BOOKING, OFF_PEAK_RATE_MEAN, deferDelivery, nextMidnight } from '../src/game/systems/offPeak';
import { contractBooking } from '../src/game/systems/scheduleSystem';
import { capacityForecast } from '../src/game/systems/capacityForecast';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { hourOf } from '../src/utils/format';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;
const inRush = (h: number) => TRAFFIC.rushHours.some(([a, b]) => h >= a && h < b);

test('the closed booking windows are the rush less the 20–34 minutes a delivery takes to come', () => {
  assert.deepEqual(
    CLOSED_BOOKING.map(([a, b]) => [Math.round(a * 60), Math.round(b * 60)]),
    TRAFFIC.rushHours.map(([a, b]) => [Math.round(a * 60 - OFF_PEAK.arriveWithin), Math.round(b * 60 - OFF_PEAK.arriveAfter)]),
  );
  assert.ok(OFF_PEAK_RATE_MEAN > 0 && OFF_PEAK_RATE_MEAN < 1.25);
});

test('an agreement starts at midnight; then the client delivers outside the rush, about as often, for the discount', () => {
  const h = harness({ start: 'classic', seed: 20481 });
  const c = Object.values(h.s.contracts.active).find((x) => x.status === 'active' && x.terms.inPerDay > 0)!;
  assert.ok(c, 'a client with deliveries');
  const rateIn = contractBooking(c).rateIn;
  const r = h.cmd.setContractOffPeak(c.id, true);
  assert.ok(r.ok, r.message);
  assert.equal(c.terms.offPeak, undefined, 'nothing changes before midnight');
  assert.equal(c.offPeakChange?.at, nextMidnight(h.s.time));
  // to midnight and past it
  h.run(nextMidnight(h.s.time) - h.s.time + 2);
  assert.equal(c.terms.offPeak, true, 'in force from midnight');
  assert.equal(c.offPeakChange, undefined);
  assert.ok(Math.abs(contractBooking(c).rateIn - rateIn * (1 - OFF_PEAK.discount)) < 1e-9, 'the discount');
  // two days: count the client's deliveries and where they arrive
  const seen = new Set<string>();
  let rushArrivals = 0;
  const from = h.s.time;
  h.run(2 * DAY_SIM_SECONDS, () => {
    for (const sh of Object.values(h.s.shipments)) {
      if (sh.type !== 'inbound' || sh.contractId !== c.id || seen.has(sh.id) || sh.steps.transit === null || sh.steps.transit < from) continue;
      seen.add(sh.id);
      if (inRush(hourOf(sh.eta)) && !h.s.trucks[sh.truckId ?? '']?.delayMinutes) rushArrivals++;
    }
    return false;
  });
  assert.equal(rushArrivals, 0, 'no delivery booked to arrive in the rush');
  assert.ok(seen.size > 0, 'it still delivers');
});

test('going back, and a change taken back before midnight: only what stands at midnight takes effect', () => {
  const h = harness({ start: 'classic', seed: 7 });
  const c = Object.values(h.s.contracts.active).find((x) => x.status === 'active' && x.terms.inPerDay > 0)!;
  assert.ok(h.cmd.setContractOffPeak(c.id, true).ok);
  assert.ok(h.cmd.setContractOffPeak(c.id, false).ok, 'taken back');
  assert.equal(c.offPeakChange, undefined);
  h.run(nextMidnight(h.s.time) - h.s.time + 2);
  assert.equal(c.terms.offPeak, undefined, 'still any time');
  assert.ok(h.cmd.setContractOffPeak(c.id, true).ok);
  h.run(nextMidnight(h.s.time) - h.s.time + 2);
  assert.equal(c.terms.offPeak, true);
  assert.ok(h.cmd.setContractOffPeak(c.id, false).ok);
  assert.equal(c.terms.offPeak, true, 'off-peak holds until midnight');
  h.run(nextMidnight(h.s.time) - h.s.time + 2);
  assert.equal(c.terms.offPeak, undefined, 'any time again');
  assert.equal(h.cmd.setContractOffPeak('CT-0', true).ok, false, 'unknown client');
});

test('a booking that falls due in a closed window waits the window out, by as far as it was into it', () => {
  const h = harness({ start: 'classic', seed: 7 });
  const c = Object.values(h.s.contracts.active)[0]!;
  // 09:00 is in the first closed window (08:26 to 11:10)
  const nine = h.s.time + (9 - hourOf(h.s.time)) * 60 * MIN;
  c.nextInAt = nine;
  assert.equal(deferDelivery(c, nine), null, 'not agreed: book now');
  c.terms.offPeak = true;
  const [a, b] = CLOSED_BOOKING[0]!;
  assert.ok(Math.abs(deferDelivery(c, nine)! - (nine + (b - a) * 60 * MIN)) < 1e-6);
  // 12:00 is open
  const noon = nine + 3 * 60 * MIN;
  c.nextInAt = noon;
  assert.equal(deferDelivery(c, noon), null);
});

test('the rush-hour forecast counts no deliveries from off-peak clients; the agreement survives a save', () => {
  const h = harness({ start: 'classic', seed: 7 });
  const before = capacityForecast(h.s);
  const inQ = (f: typeof before) => f.dimensions.find((d) => d.id === 'docks')?.queue?.find((q) => q.direction === 'inbound')?.trucksPerHour ?? 0;
  for (const c of Object.values(h.s.contracts.active)) c.terms.offPeak = true;
  const after = capacityForecast(h.s);
  assert.ok(inQ(before) > 0);
  assert.equal(inQ(after), 0, 'no deliveries at the rush');
  const c = Object.values(h.s.contracts.active)[0]!;
  delete c.terms.offPeak;
  assert.ok(h.cmd.setContractOffPeak(c.id, true).ok);
  const back = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS, []))))!;
  const c2 = back.state.contracts.active[c.id]!;
  assert.deepEqual(c2.offPeakChange, c.offPeakChange);
  assert.equal(back.state.contracts.active[Object.keys(h.s.contracts.active).find((k) => k !== c.id)!]?.terms.offPeak, true);
});
