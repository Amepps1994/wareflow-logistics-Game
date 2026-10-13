import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { EVENTS } from '../src/game/config/balance';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_TRUCK, tutorialSystem } from '../src/game/systems/progressionSystem';

const SKIP_MESSAGE = 'Tutorial skipped. Yard autopilot is on.';

test('completing the guided shift leaves the first random decision a normal gap away', () => {
  const h = harness({ tutorial: true });
  h.cmd.tutorialAdvance(2);
  assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
  assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, 'D2').ok);
  assert.ok(h.run(900, () => h.s.tutorial.step === 4), 'the inbound load was put away');
  assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, 'D3').ok);
  assert.ok(h.run(900, () => h.s.tutorial.step === 5), 'the outbound delivery left');
  assert.equal(h.s.tutorial.active, false);
  assert.equal(h.s.tutorial.done, true);
  assert.equal(h.s.settings.autopilot, true);
  const notices = h.s.notifications.filter((n) => n.title === 'Tutorial complete');
  assert.equal(notices.length, 1);
  // the notification is stamped with the sim time the completion ran at
  const doneAt = notices[0]!.t;
  assert.ok(doneAt > EVENTS.firstAfter, 'the shift outlasts the default first-event time, so the gap matters');
  assert.ok(h.s.scheduler.nextEventAt >= doneAt + EVENTS.minGap, `next event at ${h.s.scheduler.nextEventAt}, done at ${doneAt}`);
  // nothing lands on the completion toast
  h.run(EVENTS.minGap - 2);
  assert.equal(h.s.events.length, 0, 'no decision inside the gap');
});

test('turning the delivery away during the guided shift moves on to the outbound order instead of getting stuck', () => {
  const h = harness({ tutorial: true });
  h.cmd.tutorialAdvance(2);
  assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
  const r = h.cmd.departTruck(TUTORIAL_TRUCK);
  assert.equal(r.ok, true, r.message);
  assert.ok(h.run(120, () => h.s.tutorial.step === 4), 'once the truck is gone the shift moves on to the outbound delivery');
  assert.equal(h.s.tutorial.active, true);
  assert.ok(
    h.s.notifications.some((n) => n.title === 'Delivery turned away' && n.body.includes(TUTORIAL_OUTBOUND_TRUCK)),
    'the player is told what to do next',
  );
  assert.equal(h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.note, 'Waiting for your dock assignment', 'with the autopilot off, only the player can dock it');
  assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, 'D3').ok);
  assert.ok(h.run(900, () => h.s.tutorial.step === 5), 'the outbound delivery left');
  assert.equal(h.s.tutorial.done, true);
  assert.equal(h.s.settings.autopilot, true);
});

test('the step-4 completion branch itself delays the next event and never runs twice', () => {
  const h = harness({ tutorial: true });
  h.s.tutorial.step = 4;
  const out = h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]!;
  h.s.shipments[out.shipmentId]!.status = 'delivered';
  h.s.time = 1000;
  h.s.scheduler.nextEventAt = 1010;
  tutorialSystem(h.ctx());
  assert.equal(h.s.tutorial.step, 5);
  assert.equal(h.s.tutorial.done, true);
  assert.equal(h.s.scheduler.nextEventAt, 1000 + EVENTS.minGap);
  const notice = h.s.notifications.find((n) => n.title === 'Tutorial complete');
  assert.ok(notice);
  assert.equal(notice.link, 'contracts');
  // a later gap already further out is left alone
  tutorialSystem(h.ctx());
  assert.equal(h.s.notifications.filter((n) => n.title === 'Tutorial complete').length, 1);
});

test('skipping delays the next event by the normal gap but never pulls one closer', () => {
  const h = harness({ tutorial: true });
  h.s.scheduler.nextEventAt = h.s.time + 10;
  const r = h.cmd.skipTutorial();
  assert.equal(r.ok, true);
  assert.equal(r.message, SKIP_MESSAGE);
  assert.equal(h.s.scheduler.nextEventAt, h.s.time + EVENTS.minGap);
  const far = harness({ tutorial: true });
  quiet(far.s);
  const before = far.s.scheduler.nextEventAt;
  far.cmd.skipTutorial();
  assert.equal(far.s.scheduler.nextEventAt, before, 'a gap already further out is kept');
});

test('skipping twice is harmless', () => {
  const h = harness({ tutorial: true });
  const first = h.cmd.skipTutorial();
  const snapshot = JSON.stringify({ tutorial: h.s.tutorial, autopilot: h.s.settings.autopilot, next: h.s.scheduler.nextEventAt, cash: h.s.economy.cash, notes: h.s.notifications.length });
  h.run(5);
  const next = h.s.scheduler.nextEventAt;
  const second = h.cmd.skipTutorial();
  assert.deepEqual(second, first);
  assert.equal(second.message, SKIP_MESSAGE);
  assert.equal(h.s.scheduler.nextEventAt, next, 'the second skip does not move the next event');
  assert.equal(JSON.stringify({ tutorial: h.s.tutorial, autopilot: h.s.settings.autopilot, next, cash: h.s.economy.cash, notes: h.s.notifications.length }), snapshot);
  assert.ok(Object.values(h.s.trucks).every((t) => !t.tutorial));
});

test('a skipped shift pays nothing and leaves the state playable', () => {
  const h = harness({ tutorial: true });
  const cash = h.s.economy.cash;
  const xp = h.s.progress.xp;
  h.cmd.skipTutorial();
  assert.equal(h.s.economy.cash, cash);
  assert.equal(h.s.progress.xp, xp);
  assert.ok(h.run(60));
  assert.equal(h.s.tutorial.active, false);
  assert.equal(h.cmd.tutorialAdvance(3).ok, false, 'steps cannot advance once the shift is over');
  assert.equal(h.s.tutorial.step, 0);
});

test('a quick start was offered the guided shift but did not take it', () => {
  const h = harness({ tutorial: false });
  assert.equal(h.s.tutorial.offered, true);
  assert.equal(h.s.tutorial.done, false);
  assert.equal(h.s.tutorial.active, false);
  assert.equal(h.s.settings.autopilot, true);
  const g = harness({ tutorial: true });
  assert.equal(g.s.tutorial.offered, true);
  assert.equal(g.s.tutorial.active, true);
});
