/**
 * The world marks what holds a selection up (worldMarkers' causeOf): for a forklift, the forklift at the root of its
 * wait, as its panel names it; for a dock, the forklift its truck's load waits on or for. Nothing for a forklift that is
 * not waiting, and never the selection itself.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { causeOf } from '../src/game/render/worldMarkers';

test('a forklift queueing for a lane: the one in it is marked; at work, nothing is', () => {
  const h = harness();
  quiet(h.s);
  const f = h.s.forklifts['FL-01']!;
  const o = h.s.forklifts['FL-02']!;
  Object.assign(f, { status: 'moving', waitingFor: null, blockedFor: 0 });
  assert.equal(causeOf(h.s, { kind: 'forklift', id: f.id }), null);
  h.s.locks['dock:D2'] = o.id;
  h.s.lockQueue['dock:D2'] = [f.id];
  Object.assign(f, { status: 'queued', waitingFor: 'dock:D2', blockedFor: 12 });
  assert.deepEqual(causeOf(h.s, { kind: 'forklift', id: f.id }), { kind: 'forklift', id: o.id });
  assert.equal(causeOf(h.s, { kind: 'truck', id: 'TRK-2206' }), null, 'trucks have their own markers');
});

test('a dock whose load waits for a full lane marks the forklift in that lane', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2206']!;
  const job = Object.values(h.s.tasks).find((k) => k.truckId === t.id)!;
  for (const k of Object.values(h.s.tasks)) if (k.truckId === t.id) Object.assign(k, { status: 'pending', forkliftId: null });
  for (const f of Object.values(h.s.forklifts)) Object.assign(f, { taskId: 'T-other', status: 'moving', waitingFor: null });
  h.s.locks['aisle:A2'] = 'FL-02';
  job.heldBy = 'aisle:A2';
  job.blockedReason = 'Aisle 2 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through';
  assert.deepEqual(causeOf(h.s, { kind: 'dock', id: t.assignedDock! }), { kind: 'forklift', id: 'FL-02' });
});
