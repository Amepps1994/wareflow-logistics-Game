import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { EVENTS } from '../src/game/config/balance';
import { gameMinutes, simSecondsFromGameMinutes } from '../src/utils/format';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_REWARD, TUTORIAL_STEP, TUTORIAL_TRUCK, tutorialSystem } from '../src/game/systems/progressionSystem';
import { shipmentStatusText } from '../src/game/ui-model/describe';
import { stepCopy } from '../src/components/hud/tutorialCopy';

const SKIP_MESSAGE = 'Tutorial skipped. Yard autopilot is on.';

/** The dock the guided shift's express order is staged at: Dock 3 in the classic building, Dock 1 in the small unit. */
const outDock = (h: Harness) => h.s.shipments[h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]!.shipmentId]!.plannedDock!;

/** After the order has left: the crew, an upgrade (or not now), contracts and growing, as the player clicks through them. */
function clickThroughTheRest(h: Harness, pace = 0): void {
  for (const step of [TUTORIAL_STEP.upgrades, TUTORIAL_STEP.contracts, TUTORIAL_STEP.grow, TUTORIAL_STEP.done]) {
    if (pace) h.run(pace);
    h.cmd.tutorialAdvance(step);
  }
}

/** The yard part of the guided shift: find the delivery, dock it, watch the unload, look at the stock, send the order. */
function playTheYard(h: Harness, pace = 0): void {
  if (pace) h.run(pace);
  h.cmd.tutorialAdvance(TUTORIAL_STEP.arrival);
  if (pace) h.run(pace);
  h.cmd.tutorialAdvance(TUTORIAL_STEP.dock);
  assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
  if (pace) h.run(pace);
  // the delivery goes to the inbound door: in the north wall at a hub, Dock 2 in the classic building
  assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, h.s.docks.N1 ? 'N1' : 'D2').ok);
  assert.ok(h.run(1800, () => h.s.tutorial.step === TUTORIAL_STEP.stock), 'the inbound load was put away');
  if (pace) h.run(pace);
  h.cmd.tutorialAdvance(TUTORIAL_STEP.load);
  if (pace) h.run(pace);
  assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, outDock(h)).ok);
  assert.ok(h.run(1800, () => h.s.tutorial.step === TUTORIAL_STEP.staff), 'the outbound delivery left');
}

for (const start of ['classic', 'unit'] as const) {
  test(`${start}: the guided shift runs from the first delivery to growing the business, pays its reward, and leaves the first decision a normal gap away`, () => {
    const h = harness({ tutorial: true, start });
    const cash = h.s.economy.cash;
    const xp = h.s.progress.xp;
    playTheYard(h);
    assert.equal(h.s.tutorial.active, true, 'the shift goes on to the crew, upgrades and contracts');
    assert.ok(h.s.notifications.some((n) => n.title === 'Order on its way'));
    const beforeEnd = h.s.economy.cash;
    clickThroughTheRest(h);
    assert.equal(h.s.tutorial.active, false);
    assert.equal(h.s.tutorial.done, true);
    assert.equal(h.s.settings.autopilot, true);
    assert.equal(h.s.economy.cash - beforeEnd, TUTORIAL_REWARD.cash, 'the reward is paid');
    assert.ok(h.s.economy.cash > cash, 'and the company is better off for the shift');
    assert.equal(h.s.progress.xp - xp >= TUTORIAL_REWARD.xp, true, 'with XP for it');
    assert.ok(h.s.economy.ledger.some((e) => e.label === 'Mission: first shift' && e.amount === TUTORIAL_REWARD.cash));
    const notices = h.s.notifications.filter((n) => n.title === 'Tutorial complete');
    assert.equal(notices.length, 1);
    assert.equal(notices[0]!.link, 'goals');
    const doneAt = notices[0]!.t;
    assert.ok(doneAt > EVENTS.firstAfter, 'the shift outlasts the default first-event time, so the gap matters');
    assert.ok(h.s.scheduler.nextEventAt >= doneAt + EVENTS.minGap, `next event at ${h.s.scheduler.nextEventAt}, done at ${doneAt}`);
    h.run(EVENTS.minGap - 2);
    assert.equal(h.s.events.length, 0, 'no decision inside the gap');
  });
}

test('the small unit plays the guided shift with vans: the delivery at the inbound door, the order staged at Dock 1', () => {
  const h = harness({ tutorial: true, start: 'unit' });
  assert.deepEqual(h.s.building, { size: 1, expansions: 0, sorting: true, hub: true });
  assert.equal(Object.keys(h.s.docks).length, 3, 'two van doors for the orders and the inbound door');
  for (const t of Object.values(h.s.trucks)) assert.equal(t.kind, 'van', t.id);
  assert.equal(outDock(h), 'D1');
  assert.ok(h.s.trucks[TUTORIAL_TRUCK]!.cargo.length <= 5, 'a van load');
  playTheYard(h);
  // and every truck the clients send afterwards is a van too
  clickThroughTheRest(h);
  // every truck seen in the yard over the next two hours (the yard can stand empty for a moment between them)
  const seen = new Map<string, string>();
  h.run(simSecondsFromGameMinutes(120), () => {
    for (const t of Object.values(h.s.trucks)) seen.set(t.id, t.kind);
    return false;
  });
  assert.ok(seen.size > 0);
  for (const [id, kind] of seen) assert.equal(kind, 'van', `${id} is a ${kind}`);
});

test('buying an upgrade during the upgrade step moves the shift on', () => {
  const h = harness({ tutorial: true, start: 'unit' });
  h.s.tutorial.step = TUTORIAL_STEP.upgrades;
  const r = h.cmd.purchaseUpgrade('forkliftSpeed');
  assert.equal(r.ok, true, r.message);
  assert.equal(h.s.tutorial.step, TUTORIAL_STEP.contracts);
  // at any other step a purchase leaves the step alone
  const g = harness({ tutorial: true, start: 'unit' });
  g.s.tutorial.step = TUTORIAL_STEP.staff;
  g.cmd.purchaseUpgrade('forkliftSpeed');
  assert.equal(g.s.tutorial.step, TUTORIAL_STEP.staff);
});

test('turning the delivery away during the guided shift moves on to the stock and the outbound order instead of getting stuck', () => {
  const h = harness({ tutorial: true });
  h.cmd.tutorialAdvance(TUTORIAL_STEP.dock);
  assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
  const r = h.cmd.departTruck(TUTORIAL_TRUCK);
  assert.equal(r.ok, true, r.message);
  assert.ok(h.run(120, () => h.s.tutorial.step === TUTORIAL_STEP.stock), 'once the truck is gone the shift moves on');
  assert.equal(h.s.tutorial.active, true);
  assert.ok(
    h.s.notifications.some((n) => n.title === 'Delivery turned away' && n.body.includes(TUTORIAL_OUTBOUND_TRUCK)),
    'the player is told what to do next',
  );
  h.cmd.tutorialAdvance(TUTORIAL_STEP.load);
  assert.equal(h.s.trucks[TUTORIAL_OUTBOUND_TRUCK]?.note, 'Waiting for your dock assignment', 'with the autopilot off, only the player can dock it');
  assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, 'D3').ok);
  assert.ok(h.run(900, () => h.s.tutorial.step === TUTORIAL_STEP.staff), 'the outbound delivery left');
  clickThroughTheRest(h);
  assert.equal(h.s.tutorial.done, true);
  assert.equal(h.s.settings.autopilot, true);
});

test('the last step ends the shift at once and never twice', () => {
  const h = harness({ tutorial: true });
  h.s.tutorial.step = TUTORIAL_STEP.grow;
  h.s.time = 1000;
  h.s.scheduler.nextEventAt = 1010;
  const cash = h.s.economy.cash;
  assert.equal(h.cmd.tutorialAdvance(TUTORIAL_STEP.done).ok, true);
  assert.equal(h.s.tutorial.done, true);
  assert.equal(h.s.tutorial.active, false);
  assert.equal(h.s.scheduler.nextEventAt, 1000 + EVENTS.minGap);
  assert.equal(h.s.economy.cash, cash + TUTORIAL_REWARD.cash);
  // a later check finds the shift over: nothing more is paid or told
  tutorialSystem(h.ctx());
  assert.equal(h.cmd.tutorialAdvance(TUTORIAL_STEP.done).ok, false);
  assert.equal(h.s.notifications.filter((n) => n.title === 'Tutorial complete').length, 1);
  assert.equal(h.s.economy.cash, cash + TUTORIAL_REWARD.cash);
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
  playTheYard(h, 60);
  const fresh = () => Object.values(h.s.shipments).filter((sh) => !opening.has(sh.id));
  assert.deepEqual(fresh(), [], 'nothing booked while the shift runs');
  clickThroughTheRest(h, 30);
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

for (const start of ['classic', 'unit'] as const) {
  test(`${start}: after a guided shift played at a new player’s pace, no order runs late in the first hour on autopilot`, () => {
    // about 45 real seconds (at 1x) to read each card and act, as in a play-test where an order went Delayed by 10:23
    const pace = 45;
    for (const seed of [4, 5, 8, 10]) {
      const h = harness({ tutorial: true, seed, start });
      playTheYard(h, pace);
      clickThroughTheRest(h, pace);
      assert.equal(h.s.tutorial.done, true);
      const late = new Set<string>();
      h.run(simSecondsFromGameMinutes(60), () => {
        if (h.s.tick % 30 === 0) for (const sh of Object.values(h.s.shipments)) if (shipmentStatusText(sh, h.s) === 'Delayed' || sh.late) late.add(sh.id);
        return false;
      });
      assert.deepEqual([...late], [], `seed ${seed}: late within the hour`);
    }
  });
}

for (const pace of [15, 60]) {
  test(`a player who takes ${pace} s at each step of the guided shift still sends its express order out on time`, () => {
    for (const start of ['classic', 'unit'] as const) {
      const h = harness({ tutorial: true, start });
      const sh = h.s.shipments['SHP-78450']!;
      let delayed = '';
      const watch = () => {
        if (!delayed && shipmentStatusText(sh, h.s) === 'Delayed') delayed = `Delayed at ${Math.round(h.s.time)} s`;
        return false;
      };
      const react = () => h.run(pace, watch);
      react();
      h.cmd.tutorialAdvance(TUTORIAL_STEP.arrival);
      react();
      h.cmd.tutorialAdvance(TUTORIAL_STEP.dock);
      assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
      react();
      assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, h.s.docks.N1 ? 'N1' : 'D2').ok);
      assert.ok(h.run(1800, () => watch() || h.s.tutorial.step === TUTORIAL_STEP.stock), 'the inbound load was put away');
      // a look at the stock list
      react();
      h.cmd.tutorialAdvance(TUTORIAL_STEP.load);
      // the wait the shift imposed is not booked as a missed dock assignment
      assert.equal(sh.delays?.assign ?? 0, 0);
      react();
      assert.ok(h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, outDock(h)).ok);
      assert.ok(h.run(3600, () => watch() || sh.status === 'delivered'), `${start}: the express order was delivered`);
      assert.equal(delayed, '', `${start}: never shown Delayed during the shift`);
      assert.equal(sh.late, false, `${start}: delivered on time`);
      assert.equal(sh.penaltyCharged, 0);
    }
  });
}

test('the guided shift holds its express order only until the loading step: after that it runs late', () => {
  const h = harness({ tutorial: true });
  const sh = h.s.shipments['SHP-78450']!;
  h.cmd.tutorialAdvance(TUTORIAL_STEP.dock);
  assert.ok(h.run(120, () => !!h.s.trucks[TUTORIAL_TRUCK]?.checkedIn), 'the tutorial truck reached the gate');
  assert.ok(h.cmd.assignDock(TUTORIAL_TRUCK, 'D2').ok);
  assert.ok(h.run(1800, () => h.s.tutorial.step === TUTORIAL_STEP.stock), 'the inbound load was put away');
  // reading the stock list as long as they like: the order still waits
  h.run(600);
  assert.notEqual(shipmentStatusText(sh, h.s), 'Delayed', 'held while the player is on the stock step');
  h.cmd.tutorialAdvance(TUTORIAL_STEP.load);
  const deadline = sh.deadline;
  assert.ok(h.run(3600, () => shipmentStatusText(sh, h.s) === 'Delayed'), 'left in the yard, it turns Delayed');
  assert.equal(sh.deadline, deadline, 'the deadline stopped moving once the order was the player’s to send');
});

test('skipping the guided shift starts the clients’ flows from that moment instead of in a burst', () => {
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

test('the unload step says how to open the roof again, on the key the player has it on', () => {
  // the roof lifts by itself for this step and closes again after it; nothing else in the shift mentions it
  for (const conveyor of [false, true]) {
    const v = { outDock: '1', outTo: 'Leeds', vans: false, conveyor, roofKey: 'C' };
    const unload = stepCopy(TUTORIAL_STEP.unload, v);
    assert.ok(unload.points?.some((p) => p.includes('Press C, or the roof button')), `the ${conveyor ? 'conveyor' : 'forklift'} unload step names the roof key`);
    assert.ok(stepCopy(TUTORIAL_STEP.unload, { ...v, roofKey: 'K' }).points?.some((p) => p.includes('Press K,')), 'a moved key is the one named');
    assert.ok(unload.points?.some((p) => p.includes('I frames the whole warehouse floor (the Operations view)')), 'and the Operations view');
    assert.ok(stepCopy(TUTORIAL_STEP.unload, { ...v, opsKey: 'J' }).points?.some((p) => p.includes('J frames the whole warehouse floor')));
    // the other steps are as they were
    for (const step of [TUTORIAL_STEP.welcome, TUTORIAL_STEP.dock, TUTORIAL_STEP.stock, TUTORIAL_STEP.load]) {
      assert.ok(!JSON.stringify(stepCopy(step, v)).includes('roof'), `step ${step} says nothing of the roof`);
    }
  }
});
