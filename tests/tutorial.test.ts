import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { EVENTS } from '../src/game/config/balance';
import { gameMinutes, simSecondsFromGameMinutes } from '../src/utils/format';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_TRUCK, tutorialSystem } from '../src/game/systems/progressionSystem';
import { shipmentStatusText } from '../src/game/ui-model/describe';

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

test('a slow guided shift books no client trucks; once it is done, a first delivery is on its way and a first order has time to be picked', () => {
  const h = harness({ tutorial: true });
  const opening = new Set(Object.keys(h.s.shipments));
  // a player who reads each card for a while
  h.run(60);
  h.cmd.tutorialAdvance(2);
  assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
  h.run(60);
  assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, 'D2').ok);
  assert.ok(h.run(900, () => h.s.tutorial.step === 4), 'the inbound load was put away');
  h.run(60);
  assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, 'D3').ok);
  const fresh = () => Object.values(h.s.shipments).filter((sh) => !opening.has(sh.id));
  assert.ok(h.run(900, () => h.s.tutorial.step === 5), 'the outbound delivery left');
  const doneAt = h.s.time;
  const clients = Object.values(h.s.contracts.active);
  for (const c of clients) assert.equal(c.warnedAt, -1, `${c.client} has no service warning`);
  // nothing was booked during the shift; the yard is empty now, so a first delivery is on its way and a first order is
  // booked with time to pick it before its truck comes (it used to be every client's delivery and order at once)
  const booked = fresh();
  assert.deepEqual(booked.map((sh) => sh.type).sort(), ['inbound', 'outbound']);
  const order = booked.find((sh) => sh.type === 'outbound')!;
  assert.ok(order.eta - doneAt >= simSecondsFromGameMinutes(20), `the order's truck is due ${Math.round(gameMinutes(order.eta - doneAt))} min after the end`);
  for (const c of clients) assert.ok(c.nextInAt >= doneAt + simSecondsFromGameMinutes(15) && c.nextOutAt >= doneAt + simSecondsFromGameMinutes(15), `${c.client}'s flows follow`);
  const arrived = () => booked.some((sh) => !!sh.truckId && !!h.s.trucks[sh.truckId]?.checkedIn);
  assert.ok(h.run(simSecondsFromGameMinutes(8), arrived), 'the first client truck is at the gate within a few minutes of the end');
});

test('after a guided shift played at a new player\u2019s pace, no order runs late in the first hour on autopilot', () => {
  // about 45 real seconds (at 1x) to read each card and act, as in a play-test where an order went Delayed by 10:23
  const pace = 45;
  for (const seed of [4, 5, 8, 10]) {
    const h = harness({ tutorial: true, seed });
    h.run(pace);
    h.cmd.tutorialAdvance(1);
    h.run(pace);
    h.cmd.tutorialAdvance(2);
    assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
    h.run(pace);
    assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, h.s.docks.D1?.truckId ? 'D2' : 'D1').ok);
    assert.ok(h.run(1800, () => h.s.tutorial.step === 4), 'the inbound load was put away');
    h.run(pace * 2);
    assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, 'D3').ok);
    assert.ok(h.run(1800, () => h.s.tutorial.step === 5), 'the guided shift is over');
    const late = new Set<string>();
    h.run(simSecondsFromGameMinutes(60), () => {
      if (h.s.tick % 30 === 0) for (const sh of Object.values(h.s.shipments)) if (shipmentStatusText(sh, h.s) === 'Delayed' || sh.late) late.add(sh.id);
      return false;
    });
    assert.deepEqual([...late], [], `seed ${seed}: late within the hour`);
  }
});

for (const pace of [15, 60]) {
  test(`a player who takes ${pace} s at each step of the guided shift still sends its express order out on time`, () => {
    const h = harness({ tutorial: true });
    const sh = h.s.shipments['SHP-78450']!;
    let delayed = '';
    const watch = () => {
      if (!delayed && shipmentStatusText(sh, h.s) === 'Delayed') delayed = `Delayed at ${Math.round(h.s.time)} s`;
      return false;
    };
    const react = () => h.run(pace, watch);
    react();
    h.cmd.tutorialAdvance(1);
    react();
    h.cmd.tutorialAdvance(2);
    assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
    react();
    assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, 'D2').ok);
    assert.ok(h.run(1800, () => watch() || h.s.tutorial.step === 4), 'the inbound load was put away');
    // the wait the shift imposed is not booked as a missed dock assignment
    assert.equal(sh.delays?.assign ?? 0, 0);
    react();
    assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, 'D3').ok);
    assert.ok(h.run(3600, () => watch() || sh.status === 'delivered'), 'the express order was delivered');
    assert.equal(delayed, '', 'never shown Delayed during the shift');
    assert.equal(sh.late, false, 'delivered on time');
    assert.equal(sh.penaltyCharged, 0);
  });
}

test('the guided shift holds its express order only while the player is kept on the delivery: after that it runs late', () => {
  const h = harness({ tutorial: true });
  const sh = h.s.shipments['SHP-78450']!;
  h.cmd.tutorialAdvance(2);
  assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
  assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, 'D2').ok);
  assert.ok(h.run(1800, () => h.s.tutorial.step === 4), 'the inbound load was put away');
  const deadline = sh.deadline;
  assert.ok(h.run(3600, () => shipmentStatusText(sh, h.s) === 'Delayed'), 'left in the yard, it turns Delayed');
  assert.equal(sh.deadline, deadline, 'the deadline stopped moving once the order was the player\u2019s to send');
});

test('skipping the guided shift starts the clients\u2019 flows from that moment instead of in a burst', () => {
  const h = harness({ tutorial: true });
  h.run(1800); // half an hour of reading the welcome card: every opening flow is long overdue
  const before = Object.keys(h.s.shipments).length;
  h.cmd.skipTutorial();
  const at = h.s.time;
  const next = Object.values(h.s.contracts.active).flatMap((c) => [c.nextInAt, c.nextOutAt]).sort((a, b) => a - b);
  assert.ok(next[0]! >= at + simSecondsFromGameMinutes(10), 'the opening trucks are still in the yard: the flows start as at a fresh site');
  for (let i = 1; i < next.length; i++) assert.ok(next[i]! - next[i - 1]! >= simSecondsFromGameMinutes(3), `staggered, not one burst (${next.map((t) => Math.round((t - at) / 6)).join(', ')} min)`);
  h.run(60);
  assert.equal(Object.keys(h.s.shipments).length, before, 'no burst of bookings at the skip');
});
