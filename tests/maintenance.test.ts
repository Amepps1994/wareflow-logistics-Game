/**
 * Preventive forklift service (systems/maintenance.ts): with no service the game draws nothing new; a service takes a
 * free forklift off the floor for its time at its price; a night booking starts once it is night and the forklift is
 * free; a recent service catches about half of the breakdowns that fall on it, from its own stream, the same way every
 * time, and none after its cover; the record and the forklift's times survive a save.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fingerprint, harness, quiet, type Harness } from './harness';
import { SERVICE } from '../src/game/config/maintenance';
import { CREDIT_LIMIT, DAY_SIM_SECONDS, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { emptyMaintenance, faultCaught, inService, nextNight, serviceCovers } from '../src/game/systems/maintenance';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { forkliftActivity, forkliftStatusLabel } from '../src/game/ui-model/describe';
import { forkliftWait } from '../src/game/ui-model/waiting';
import { alertPins } from '../src/game/render/worldMarkers';
import { forkliftReady } from '../src/components/hud/actions';
import { getLayout } from '../src/game/layout/siteLayout';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { checkInvariants } from './invariants';
import type { Forklift } from '../src/types/game';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

/** A forklift with nothing to do: no job, no pallet, not in a lane. */
function freeForklift(h: Harness): Forklift {
  const free = () => Object.values(h.s.forklifts).find((x) => !x.taskId && !x.carried && !x.locks.length && !x.waitingFor && x.brokenUntil <= h.s.time);
  // the opening's jobs done (quiet() stops new work)
  h.run(60 * MIN, () => !!free());
  const f = free();
  assert.ok(f, 'a free forklift');
  return f;
}

test('with no service booked, nothing is drawn from the service stream and the game plays as before', () => {
  const a = new Simulation(createInitialState({ tutorial: false, seed: 31, start: 'classic' }));
  const b = new Simulation(createInitialState({ tutorial: false, seed: 31, start: 'classic' }));
  const rng = a.state.maintenance.rng;
  for (let i = 0; i < 6 * 360 * 30; i++) {
    a.tick();
    b.tick();
    if (i % 30 === 0) b.state.maintenance = emptyMaintenance(b.state.seed);
    if (i % 60 === 0) {
      a.drainEffects();
      b.drainEffects();
    }
  }
  assert.equal(a.state.maintenance.rng, rng, 'the stream never moved');
  assert.equal(fingerprint({ ...b.state, maintenance: a.state.maintenance }), fingerprint(a.state));
});

test('a service now: a free forklift goes off the floor for its time, at its price; then it is back and covered', () => {
  const h = harness({ start: 'classic', seed: 3 });
  quiet(h.s);
  h.run(30);
  const f = freeForklift(h);
  const cash = h.s.economy.cash;
  const r = h.cmd.forkliftService(f.id, 'now');
  assert.ok(r.ok, r.message);
  assert.equal(h.s.economy.cash, cash - SERVICE.feeNow);
  assert.equal(h.s.economy.ledger.at(-1)?.label, `Service ${f.id}`);
  assert.ok(inService(h.s, f));
  h.run(1);
  assert.equal(forkliftStatusLabel(h.s, f), 'In service');
  assert.equal(h.cmd.forkliftService(f.id, 'now').ok, false, 'not twice at once');
  h.run(SERVICE.minutes * MIN + 2);
  assert.equal(inService(h.s, f), false);
  assert.notEqual(f.status, 'broken');
  assert.ok(serviceCovers(h.s, f));
  assert.ok(h.s.notifications.some((n) => n.title === `${f.id} serviced`));
  h.run(SERVICE.coverHours * 60 * MIN + 10);
  assert.equal(serviceCovers(h.s, f), false, 'the cover runs out');
  assert.deepEqual(checkInvariants(h.s), []);
});

test('a forklift in for its service reads so everywhere, never as broken down: its line, its wait, the pins, orders', () => {
  const h = harness({ start: 'classic', seed: 3 });
  quiet(h.s);
  h.run(30);
  const f = freeForklift(h);
  assert.ok(h.cmd.forkliftService(f.id, 'now').ok);
  h.run(1);
  assert.match(forkliftActivity(h.s, f), /^In service, back in \d+ min$/);
  const w = forkliftWait(h.s, f, 0)!;
  assert.equal(w.title, 'In service');
  assert.equal(w.tone, 'info');
  assert.doesNotMatch(w.detail, /fault|broken/i);
  assert.equal(forkliftReady(h.s, f), 'in service');
  assert.ok(!alertPins(h.s, getLayout(h.s), true, 1).some((p) => p.color === 'red' && Math.hypot(p.x - f.x, p.z - f.z) < 0.1), 'no breakdown pin over it');
  const order = h.cmd.forkliftCharge(f.id);
  assert.equal(order.ok, false);
  assert.match(order.message, new RegExp(`^${f.id} is in service until \\d\\d:\\d\\d\\.$`));
  assert.match(h.cmd.forkliftMoveTo(f.id, f.x + 2, f.z).message, /is in service until/);
  // a real breakdown still reads as one
  h.run(SERVICE.minutes * MIN + 2);
  f.brokenUntil = h.s.time + 60;
  h.run(1);
  assert.match(forkliftActivity(h.s, f), /^Broken down, back in/);
  assert.equal(forkliftWait(h.s, f, 0)!.title, 'Broken down');
  assert.equal(forkliftReady(h.s, f), 'broken down');
  assert.ok(alertPins(h.s, getLayout(h.s), true, 1).some((p) => p.color === 'red' && Math.hypot(p.x - f.x, p.z - f.z) < 0.1), 'a breakdown pin');
});

test('a forklift on a job, with a pallet, in a lane or broken down is not taken off now; a night booking waits for it', () => {
  const h = harness({ start: 'classic', seed: 3 });
  h.run(60);
  const busy = Object.values(h.s.forklifts).find((x) => x.taskId);
  if (busy) assert.equal(h.cmd.forkliftService(busy.id, 'now').ok, false, 'on a job');
  const f = freeForklift(h);
  f.brokenUntil = h.s.time + 50;
  assert.match(h.cmd.forkliftService(f.id, 'now').message, /broken down/);
  f.brokenUntil = 0;
  // booked for tonight: nothing until the night, then it starts at the night rate once free
  const r = h.cmd.forkliftService(f.id, 'tonight');
  assert.ok(r.ok, r.message);
  assert.equal(h.cmd.forkliftService(f.id, 'tonight').ok, false, 'booked once');
  const at = f.serviceAt!;
  assert.equal(at, nextNight(h.s));
  const cash = h.s.economy.cash;
  h.run(Math.max(0, at - h.s.time - 5));
  assert.equal(inService(h.s, f), false, 'not before the night');
  h.run(4 * 60 * MIN, () => inService(h.s, f));
  assert.ok(inService(h.s, f), 'it went in once it was night and it was free');
  assert.ok(h.s.economy.ledger.some((l) => l.label === `Service ${f.id} (night)` && l.amount === -SERVICE.feeNight));
  assert.ok(h.s.economy.cash < cash + 1e9);
  // cancel a booking
  const g = Object.values(h.s.forklifts).find((x) => x.id !== f.id)!;
  assert.ok(h.cmd.forkliftService(g.id, 'tonight').ok);
  assert.ok(h.cmd.forkliftCancelService(g.id).ok);
  assert.equal(g.serviceAt, undefined);
  assert.equal(h.cmd.forkliftCancelService(g.id).ok, false);
  assert.equal(h.cmd.forkliftService('FL-99', 'now').ok, false, 'unknown forklift');
  assert.deepEqual(checkInvariants(h.s), []);
});

test('a service never passes the credit line (which ends the run): refused now, and a night booking is called off, charging nothing', () => {
  const h = harness({ start: 'classic', seed: 3 });
  quiet(h.s);
  h.run(30);
  const f = freeForklift(h);
  // a few dollars short of the fee in credit
  h.s.economy.cash = CREDIT_LIMIT + SERVICE.feeNow - 5;
  const cash = h.s.economy.cash;
  const lines = h.s.economy.ledger.length;
  const r = h.cmd.forkliftService(f.id, 'now');
  assert.equal(r.ok, false);
  assert.match(r.message, /credit line/);
  assert.equal(h.s.economy.cash, cash, 'nothing charged');
  assert.equal(h.s.economy.ledger.length, lines);
  assert.equal(inService(h.s, f), false);
  // booked for tonight with too little credit for the night rate: called off when due, with a notice, nothing charged
  h.s.economy.cash = CREDIT_LIMIT + SERVICE.feeNight - 5;
  assert.ok(h.cmd.forkliftService(f.id, 'tonight').ok, 'a booking costs nothing yet');
  const at = f.serviceAt!;
  h.run(Math.max(0, at - h.s.time) + 4 * 60 * MIN, () => f.serviceAt === undefined || inService(h.s, f));
  assert.equal(inService(h.s, f), false, 'not started');
  assert.equal(f.serviceAt, undefined, 'called off');
  assert.ok(h.s.notifications.some((n) => n.title === `${f.id}'s service called off` && /credit line/.test(n.body)));
  assert.ok(!h.s.economy.ledger.slice(lines).some((l) => l.label.startsWith(`Service ${f.id}`)), 'no fee in the ledger');
  assert.equal(h.s.maintenance.log.at(-1)?.kind, 'cancelled');
  // with the credit for it, the same command goes through
  h.s.economy.cash = 20000;
  assert.ok(h.cmd.forkliftService(f.id, 'now').ok);
  assert.deepEqual(checkInvariants(h.s), []);
});

test('a recent service catches about half the faults that fall on it, the same ones every time, and none after its cover', () => {
  const caughtShare = () => {
    const h = harness({ start: 'classic', seed: 11 });
    quiet(h.s);
    const f = Object.values(h.s.forklifts)[0]!;
    f.servicedAt = h.s.time;
    let caught = 0;
    const trials = 200;
    for (let k = 0; k < trials; k++) if (faultCaught(h.ctx(), f)) caught++;
    // past its cover: never
    f.servicedAt = h.s.time - (SERVICE.coverHours * 60 + 1) * MIN;
    for (let k = 0; k < 20; k++) assert.equal(faultCaught(h.ctx(), f), false);
    return { share: caught / trials, rng: h.s.maintenance.rng, log: h.s.maintenance.log.length };
  };
  const a = caughtShare();
  const b = caughtShare();
  assert.ok(a.share > 0.38 && a.share < 0.62, `about half caught (${a.share})`);
  assert.deepEqual(a, b, 'the same seed catches the same faults');
  assert.ok(a.log <= SERVICE.logSize);
  // and through the decision itself: a caught fault raises no breakdown card and leaves the forklift working
  const h = harness({ start: 'classic', seed: 5 });
  quiet(h.s);
  for (const f of Object.values(h.s.forklifts)) f.servicedAt = h.s.time;
  const rngBefore = h.s.rng;
  let raised = 0;
  for (let k = 0; k < 20; k++) {
    const ev = triggerEvent(h.ctx(), 'forkliftBreakdown');
    if (ev) {
      raised++;
      const f = h.s.forklifts[ev.data.forkliftId!]!;
      f.brokenUntil = 0;
    }
  }
  assert.ok(raised > 0 && raised < 20, `some faults caught, some not (${raised} of 20 raised)`);
  assert.notEqual(h.s.rng, rngBefore, 'the game still drew the forklift it fell on');
});

test('saved and loaded: the service record and the forklift times carry over; a damaged one is cleaned', () => {
  const h = harness({ start: 'classic', seed: 3 });
  quiet(h.s);
  const f = freeForklift(h);
  assert.ok(h.cmd.forkliftService(f.id, 'now').ok);
  const g = Object.values(h.s.forklifts).find((x) => x.id !== f.id)!;
  assert.ok(h.cmd.forkliftService(g.id, 'tonight').ok);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS, [])));
  const back = restoreSave(file)!;
  assert.deepEqual(back.state.maintenance, h.s.maintenance);
  assert.equal(back.state.forklifts[f.id]!.serviceUntil, f.serviceUntil);
  assert.equal(back.state.forklifts[g.id]!.serviceAt, g.serviceAt);
  const bad = JSON.parse(JSON.stringify(file)) as { state: { maintenance: unknown; forklifts: Record<string, Record<string, unknown>> } };
  bad.state.maintenance = { rng: 'x', log: [{ at: 1, forkliftId: 'FL-01', kind: 'odd' }, null] };
  bad.state.forklifts[f.id]!.serviceUntil = 'soon';
  const fixed = restoreSave(bad)!;
  assert.deepEqual(fixed.state.maintenance.log, []);
  assert.ok(Number.isFinite(fixed.state.maintenance.rng));
  assert.equal(fixed.state.forklifts[f.id]!.serviceUntil, undefined);
  const old = JSON.parse(JSON.stringify(file)) as { state: Record<string, unknown> };
  delete old.state.maintenance;
  assert.deepEqual(restoreSave(old)?.state.maintenance, emptyMaintenance(h.s.seed));
});

test('the night window: from 22:00 to the early morning a night booking is due at once', () => {
  const h = harness({ start: 'classic', seed: 3 });
  quiet(h.s);
  // 08:00 → tonight 22:00
  assert.equal(nextNight(h.s), h.s.time + 14 * 60 * MIN);
  h.run(DAY_SIM_SECONDS / 24 * 15 - h.s.time); // 23:00
  assert.equal(nextNight(h.s), h.s.time);
});
