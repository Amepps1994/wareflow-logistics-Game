/**
 * Telling the player why: why a forklift waits (ui-model/waiting.ts), what to do about trucks held up by forklifts
 * that are themselves congested (ui-model/delays.ts), what an upgrade would change before it is bought
 * (ui-model/upgradeImpact.ts), and decision cards folded to their title (stores/uiStore.ts).
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { dockWait, forkliftWait, headOfLine, junctionTitle, laneTitle } from '../src/game/ui-model/waiting';
import { CONGESTED_SHARE, delayView, fleetCongestion } from '../src/game/ui-model/delays';
import { bottlenecks } from '../src/game/ui-model/views';
import { upgradeImpact } from '../src/game/ui-model/upgradeImpact';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { useUiStore } from '../src/stores/uiStore';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { canBuyUpgrade } from '../src/game/config/sites';

function twoForklifts() {
  const h = harness();
  quiet(h.s);
  const f = h.s.forklifts['FL-01']!;
  const o = h.s.forklifts['FL-02']!;
  return { h, f, o };
}

test('a forklift at work, driving or idle has nothing to explain; a short stop in traffic neither', () => {
  const { h, f } = twoForklifts();
  f.status = 'moving';
  assert.equal(forkliftWait(h.s, f), null);
  f.status = 'idle';
  assert.equal(forkliftWait(h.s, f), null);
  f.status = 'blocked';
  f.blockedFor = 2;
  assert.equal(forkliftWait(h.s, f), null, 'a couple of seconds is not worth a note');
});

test('queueing for a lane: who is in it, how many are ahead, and the per-door setting when a door draws a line', () => {
  const { h, f, o } = twoForklifts();
  h.s.locks['dock:D2'] = o.id;
  h.s.lockQueue['dock:D2'] = [f.id];
  Object.assign(f, { status: 'queued', waitingFor: 'dock:D2', blockedFor: 12 });
  let w = forkliftWait(h.s, f)!;
  assert.equal(w.kind, 'lane');
  assert.equal(w.title, "Waiting for Dock 2's lane");
  assert.match(w.detail, /FL-02 is working in it, and only one forklift fits in a lane at a time\./);
  assert.deepEqual(w.cause, { kind: 'forklift', id: 'FL-02' });
  assert.equal(w.action, '', 'one waiting for a lane is normal: nothing to do');
  // a second one ahead of it in line for the same door: more forklifts sent to the door than its lane takes
  const third = { ...o, id: 'FL-09', waitingFor: 'dock:D2' };
  h.s.forklifts['FL-09'] = third;
  h.s.lockQueue['dock:D2'] = ['FL-09', f.id];
  w = forkliftWait(h.s, f)!;
  assert.match(w.detail, /1 more is ahead of it in line\./);
  assert.match(w.action, /Forklifts per door to One/);
  h.s.settings.forkliftsPerDoor = 1;
  assert.equal(forkliftWait(h.s, f)!.action, '', 'already set to one a door');
  delete h.s.forklifts['FL-09'];
});

test('held up behind a broken-down forklift: it says so and when it is back, and offers the repair while the card is open', () => {
  const { h, f, o } = twoForklifts();
  Object.assign(f, { status: 'blocked', blockedFor: 14, blockedBy: o.id, speed: 0 });
  const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  // the event picks one of the two at random: make it FL-02 whichever it picked
  ev.data.forkliftId = o.id;
  ev.entity = { kind: 'forklift', id: o.id };
  o.brokenUntil = h.s.time + 90;
  f.brokenUntil = 0;
  const w = forkliftWait(h.s, f)!;
  assert.equal(w.kind, 'breakdownAhead');
  assert.match(w.detail, /^FL-02 has broken down in its way and is back in service at \d\d:\d\d\. It goes round when the other lane is clear\.$/);
  assert.match(w.action, /^Repair FL-02 now from its breakdown card \(\$\d+\)/);
  assert.deepEqual(w.cause, { kind: 'forklift', id: 'FL-02' });
  ev.resolved = true;
  assert.equal(forkliftWait(h.s, f)!.action, '', 'no card, no repair to offer');
  // the broken-down one itself
  const own = forkliftWait(h.s, o)!;
  assert.equal(own.kind, 'broken');
  assert.equal(own.tone, 'bad');
});

test('held up behind one holding position for the player, or with nobody aboard: what to do about it', () => {
  const { h, f, o } = twoForklifts();
  Object.assign(f, { status: 'blocked', blockedFor: 9, blockedBy: o.id, speed: 0 });
  Object.assign(o, { manual: true, holdX: o.x, steps: [], taskId: null, speed: 0 });
  let w = forkliftWait(h.s, f)!;
  assert.equal(w.kind, 'held');
  assert.match(w.action, /Send FL-02 back to automatic work/);
  o.manual = false;
  o.holdX = null;
  // nobody aboard FL-02: its operator goes home
  const driver = h.s.staff?.[o.driverId ?? ''];
  if (driver) driver.status = 'offsite';
  else o.driverId = null;
  w = forkliftWait(h.s, f)!;
  assert.equal(w.kind, 'crewAhead');
  assert.match(w.action, /Staff tab/);
});

test('a ring of forklifts waiting on each other is named as one, and clears by itself', () => {
  const { h, f, o } = twoForklifts();
  Object.assign(f, { status: 'blocked', blockedFor: 3.5, blockedBy: o.id, speed: 0 });
  Object.assign(o, { status: 'blocked', blockedFor: 3.5, blockedBy: f.id, speed: 0 });
  assert.equal(headOfLine(h.s, f).ring, true);
  const w = forkliftWait(h.s, f, 3)!;
  assert.equal(w.kind, 'ring');
  assert.equal(w.action, '');
});

test('lanes and junctions are named as the player sees them', () => {
  const { h } = twoForklifts();
  assert.equal(laneTitle('dock:D3'), "Dock 3's lane");
  assert.equal(laneTitle('aisle:A2'), 'aisle 2', 'as the forklift panel and the drive-here order name them');
  assert.equal(laneTitle('chargelane'), 'the charging lane');
  // Dock 2 and aisle A2 meet the cross aisle at the same spot
  assert.match(junctionTitle(h.L(), 'J-30.4'), /^the junction by (Dock 2 and aisle 2|aisle 2 and Dock 2)$/);
});

/** Today's forklift time: `work` game minutes with work in hand, `share` of it spent waiting. */
function congestion(h: ReturnType<typeof harness>, work: number, share: number) {
  h.s.metrics.forkliftWorkToday = work * SIM_SECONDS_PER_GAME_MINUTE;
  h.s.metrics.forkliftWaitToday = work * share * SIM_SECONDS_PER_GAME_MINUTE;
}

test('trucks held up by forklifts: more forklifts is the advice only while the fleet is not already waiting on itself', () => {
  const h = harness();
  quiet(h.s);
  h.s.economy.cash += 50000;
  assert.ok(h.cmd.purchaseUpgrade('buyForklift').ok, 'three forklifts');
  h.s.metrics.delayToday = { forklift: 60 * SIM_SECONDS_PER_GAME_MINUTE };
  congestion(h, 300, 0.1);
  let a = delayView(h.s).advice!;
  assert.equal(a.cause, 'forklift');
  assert.equal(a.congested, false);
  assert.match(a.detail, /Buy another forklift/);
  assert.equal(fleetCongestion(h.s).congested, false);
  congestion(h, 300, CONGESTED_SHARE + 0.1);
  a = delayView(h.s).advice!;
  assert.equal(a.congested, true);
  assert.match(a.detail, /spent 35% of their working time today waiting for lanes and each other, so another forklift would mostly join the queue/);
  assert.doesNotMatch(a.detail, /Buy another forklift/);
  assert.notEqual(a.upgrade, 'buyForklift');
  // and the Needs attention list says so
  const t = bottlenecks(h.s).find((b) => b.id === 'traffic')!;
  assert.ok(t, 'listed');
  assert.match(t.title, /^Forklift traffic: 35% of working time spent waiting$/);
  // a quiet morning says nothing yet
  congestion(h, 20, 0.6);
  assert.equal(fleetCongestion(h.s).congested, false);
});

test('an upgrade card says what the capacity forecast does with it, and whether it goes at what held the site up', () => {
  const h = harness();
  quiet(h.s);
  const more = upgradeImpact(h.s, 'buyForklift');
  assert.match(more.load, /^At the busiest hour: Forklifts \d+% → about \d+% \(estimate\)\.$/);
  const [a, b] = more.load.match(/\d+/g)!.map(Number);
  assert.ok(b! < a!, 'another forklift lowers it');
  assert.match(upgradeImpact(h.s, 'extraDock').load, /^At the busiest hour: Doors \d+% → about \d+%/);
  assert.equal(upgradeImpact(h.s, 'carPark').load, '', 'no estimate for what the model does not cover');
  // congested: another forklift is called out
  h.s.economy.cash += 50000;
  assert.ok(h.cmd.purchaseUpgrade('buyForklift').ok);
  congestion(h, 300, 0.4);
  const fit = upgradeImpact(h.s, 'buyForklift');
  assert.equal(fit.fitTone, 'warn');
  assert.match(fit.fit, /waiting on each other: another one adds to the queues/);
  // trucks waiting for a dock: another dock goes at it
  congestion(h, 300, 0.05);
  h.s.metrics.delayToday = { dock: 80 * SIM_SECONDS_PER_GAME_MINUTE };
  const dock = upgradeImpact(h.s, 'extraDock');
  if (canBuyUpgrade(h.s, 'extraDock')) {
    assert.equal(delayView(h.s).advice?.upgrade, 'extraDock');
    assert.equal(dock.fitTone, 'good');
    assert.match(dock.fit, /^Goes at today's biggest hold-up: waiting for a dock, 80 min lost so far\.$/);
  } else assert.equal(dock.fit, '', 'a building with no room for a dock is not pointed at one');
});

test('a decision card folds to its title and timer and opens again; folding changes nothing in the game', () => {
  const h = harness();
  quiet(h.s);
  const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  const before = JSON.stringify(h.s.events);
  const ui = useUiStore.getState();
  ui.setEventFolded(ev.id, true);
  assert.deepEqual(useUiStore.getState().foldedEvents, [ev.id]);
  ui.setEventFolded(ev.id, true);
  assert.deepEqual(useUiStore.getState().foldedEvents, [ev.id], 'once');
  assert.equal(JSON.stringify(h.s.events), before, 'the event and its timer are untouched');
  useUiStore.getState().setEventFolded(ev.id, false);
  assert.deepEqual(useUiStore.getState().foldedEvents, []);
});

test('a dock says why its truck is not getting on: the forklift on its load held up, or no forklift free', () => {
  const h = harness();
  quiet(h.s);
  // a fresh game opens with TRK-2206 loading at Dock 1
  const t = h.s.trucks['TRK-2206']!;
  assert.equal(t.assignedDock, 'D1');
  const mine = () => Object.values(h.s.tasks).filter((k) => k.truckId === t.id);
  assert.ok(mine().length, 'its load is in jobs');
  // the forklift on one of its jobs queues for Dock 1's lane, held by the other forklift
  const job = mine()[0]!;
  const f = h.s.forklifts['FL-01']!;
  const o = h.s.forklifts['FL-02']!;
  job.status = 'active';
  job.forkliftId = f.id;
  f.taskId = job.id;
  h.s.locks['dock:D1'] = o.id;
  h.s.lockQueue['dock:D1'] = [f.id];
  Object.assign(f, { status: 'queued', waitingFor: 'dock:D1', blockedFor: 20 });
  const w = dockWait(h.s, 'D1')!;
  assert.match(w.title, /^FL-01, on this truck's load: waiting for Dock 1's lane$/);
  assert.deepEqual(w.cause, { kind: 'forklift', id: 'FL-01' });
  // nothing active, every forklift on other work
  for (const k of mine()) {
    k.status = 'pending';
    k.forkliftId = null;
    k.blockedReason = '';
  }
  for (const x of [f, o]) {
    x.taskId = 'T-other';
    x.status = 'moving';
    x.waitingFor = null;
  }
  const busy = dockWait(h.s, 'D1')!;
  assert.equal(busy.title, 'Waiting for a forklift');
  assert.match(busy.detail, /^All 2 forklifts are busy with other work/);
  assert.match(busy.action, /^Prioritize the truck/);
  t.priority = true;
  assert.equal(dockWait(h.s, 'D1')!.action, '', 'already prioritized');
  // a job held back by where it would go
  mine()[0]!.blockedReason = 'Staging lanes are full';
  assert.equal(dockWait(h.s, 'D1')!.detail, 'Staging lanes are full.');
  assert.equal(dockWait(h.s, 'D2'), null, 'an empty dock has nothing to say');
});
