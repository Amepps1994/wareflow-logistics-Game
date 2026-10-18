/**
 * Jobs held back for a lane (dispatch admission, taskSystem's LANE_ADMIT) in the player's words: the dock panel says
 * which lane its truck's load waits for and why, with the repair or the conveyor where one helps; Needs attention
 * counts them apart from jobs waiting for a forklift; the delay breakdown books the truck's wait to the lanes; and
 * neither it nor the forklift upgrade card offers another forklift as the answer.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { dockWait, laneTitle } from '../src/game/ui-model/waiting';
import { bottlenecks, HELD_NOTICE } from '../src/game/ui-model/views';
import { delayView } from '../src/game/ui-model/delays';
import { upgradeImpact } from '../src/game/ui-model/upgradeImpact';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { createTask } from '../src/game/entities/factories';
import type { Task } from '../src/types/game';

/** A fresh game: TRK-2206 loading at Dock 1, its load in jobs, both forklifts on other work. */
function loadingAtDock1() {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2206']!;
  assert.equal(t.assignedDock, 'D1');
  const mine = Object.values(h.s.tasks).filter((k) => k.truckId === t.id);
  assert.ok(mine.length, 'its load is in jobs');
  for (const k of mine) Object.assign(k, { status: 'pending', forkliftId: null, blockedReason: '' });
  for (const f of Object.values(h.s.forklifts)) Object.assign(f, { taskId: 'T-other', status: 'moving', waitingFor: null });
  return { h, t, job: mine[0]! };
}

/** Hold `job` for `zone` as dispatch does (taskSystem's holdBack), with `holder` inside the lane. */
function hold(h: Harness, job: Task, zone: string, holder: string, why: string) {
  h.s.locks[zone] = holder;
  job.heldBy = zone;
  job.blockedReason = why;
}

test('the sorting area is named as the player sees it', () => {
  assert.equal(laneTitle('sort'), 'the sorting area');
  assert.equal(laneTitle('aisle:A3'), 'aisle 3');
});

test('a dock whose truck waits for a full lane says which and why, points at the forklift in it, and offers nothing to buy', () => {
  const { h, job } = loadingAtDock1();
  hold(h, job, 'aisle:A2', 'FL-02', 'Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through');
  const w = dockWait(h.s, 'D1')!;
  assert.equal(w.title, 'Waiting for aisle 2');
  assert.equal(w.detail, 'Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through.');
  assert.equal(w.action, '', 'it clears by itself');
  assert.equal(w.tone, 'info');
  assert.deepEqual(w.cause, { kind: 'forklift', id: 'FL-02' });
});

test('a lane shut by a breakdown: the dock offers the repair while the breakdown card is open', () => {
  const { h, job } = loadingAtDock1();
  const ev = triggerEvent(h.ctx(), 'forkliftBreakdown')!;
  const broken = h.s.forklifts[ev.data.forkliftId as string]!;
  hold(h, job, 'aisle:A1', broken.id, `Aisle 1 is shut: ${broken.id} has broken down in it (back in service at 09:00)`);
  const w = dockWait(h.s, 'D1')!;
  assert.equal(w.title, 'Waiting for aisle 1');
  assert.equal(w.tone, 'warn');
  assert.match(w.action, new RegExp(`^Repair ${broken.id} now from its breakdown card \\(\\$600\\) to open it sooner\\.$`));
  ev.resolved = true;
  assert.equal(dockWait(h.s, 'D1')!.action, '', 'no card, no repair to offer');
});

test('Needs attention counts held jobs apart: it never calls them jobs waiting for a forklift, nor offers one', () => {
  const { h, t } = loadingAtDock1();
  // every forklift busy, and plenty of work waiting, all of it held back for one lane
  for (const f of Object.values(h.s.forklifts)) f.busyTime = f.totalTime = 1e6;
  const jobs = Object.values(h.s.tasks).filter((k) => k.truckId === t.id);
  while (jobs.length < 6) jobs.push(createTask(h.s, 'recount', jobs[0]!.from, jobs[0]!.from, { truckId: t.id }));
  for (const k of jobs) hold(h, k, 'aisle:A2', 'FL-02', 'Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through');
  const list = bottlenecks(h.s);
  assert.ok(!list.some((b) => b.id === 'fleet'), 'no "jobs waiting for a free forklift"');
  const lanes = list.find((b) => b.id === 'lanes')!;
  assert.ok(lanes, 'the held jobs are listed');
  assert.equal(lanes.title, `${jobs.length} jobs wait for a lane`);
  assert.match(lanes.detail, /^\d+ for aisle 2, which has all the forklifts it takes\. .*another forklift would only wait too\./);
  assert.equal(lanes.upgrade, undefined);
  // a couple held now and then is the normal run of work
  for (const k of jobs.slice(HELD_NOTICE - 1)) delete k.heldBy;
  assert.ok(!bottlenecks(h.s).some((b) => b.id === 'lanes'));
});

test('a day lost to full lanes: the advice says why and names no upgrade, and the forklift card warns against buying one', () => {
  const h = harness();
  quiet(h.s);
  h.s.metrics.delayToday = { lanes: 90 * SIM_SECONDS_PER_GAME_MINUTE, forklift: 10 * SIM_SECONDS_PER_GAME_MINUTE };
  const v = delayView(h.s);
  assert.equal(v.advice?.cause, 'lanes');
  assert.match(v.advice.title, /^Waiting for a lane: 1\.5 h lost today$/);
  assert.match(v.advice.detail, /more forklifts would only wait too/);
  assert.doesNotMatch(v.advice.detail, /Buy another forklift/);
  assert.equal(v.advice.upgrade, undefined);
  const fit = upgradeImpact(h.s, 'buyForklift');
  assert.equal(fit.fitTone, 'warn');
  assert.match(fit.fit, /^Trucks lost 1\.5 h today while their jobs waited for lanes that had all the forklifts they take: another one would mostly wait too\.$/);
});
