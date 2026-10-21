/**
 * The career check's stuck detector (scripts/lib/progressWatch.ts): two game hours with nothing to finish are a quiet
 * spell, not a stuck yard; nothing finishing while a truck waits through those hours is.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import type { GameState, Truck } from '../src/types/game';
import { ProgressWatch } from '../scripts/lib/progressWatch';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

function quietSite(): GameState {
  const s = createInitialState({ tutorial: false, seed: 7, start: 'classic' });
  s.trucks = {};
  s.time = 10 * HOUR;
  return s;
}

/** A truck on site (or just booked) for the watch to look at: only its status and when it came matter. */
function truck(id: string, status: Truck['status'], spawnAt: number, spawned = true): Truck {
  return { id, status, spawnAt, spawned, direction: 'outbound' } as Truck;
}

test('a quiet night: two hours with nothing to finish and no truck waiting are a quiet spell, not a stuck yard', () => {
  const s = quietSite();
  const w = new ProgressWatch(s, 2 * HOUR);
  s.time += 1.5 * HOUR;
  assert.equal(w.observe(s), null, 'nothing to judge before two hours');
  // the night's first trucks come in at the end of the spell (career seed 3, day 2 02:25)
  s.trucks = { a: truck('a', 'leaving', s.time - 60), b: truck('b', 'movingToDock', s.time - 30), c: truck('c', 'queued', s.time - 10), d: truck('d', 'scheduled', s.time + 600, false) };
  s.time += 0.6 * HOUR;
  const seen = w.observe(s);
  assert.equal(seen?.kind, 'quiet');
  assert.deepEqual(seen?.kind === 'quiet' ? seen.arrived.map((t) => t.id).sort() : [], ['b', 'c'], 'the trucks that only just arrived, not the one on its way out or the one still booked');
  s.time += 0.5 * HOUR;
  assert.equal(w.observe(s), null, 'one report a spell');
});

test('a truck waiting on site through two hours in which nothing finishes is a stuck yard', () => {
  const s = quietSite();
  s.trucks = { a: truck('a', 'waiting', s.time - 120) };
  const w = new ProgressWatch(s, 2 * HOUR);
  s.time += 2.1 * HOUR;
  const seen = w.observe(s);
  assert.equal(seen?.kind, 'stuck');
  assert.deepEqual(seen?.kind === 'stuck' ? seen.waiting.map((t) => t.id) : [], ['a']);
});

test('the day counts going back to 0 at midnight are not a completion; an order delivered or a truck finished is', () => {
  const s = quietSite();
  s.metrics.inboundTrucksToday = 9;
  s.metrics.outboundTrucksToday = 11;
  s.trucks = { a: truck('a', 'waiting', s.time - 120) };
  const w = new ProgressWatch(s, 2 * HOUR);
  s.time += HOUR;
  s.metrics.inboundTrucksToday = 0;
  s.metrics.outboundTrucksToday = 0;
  assert.equal(w.observe(s), null);
  assert.equal(w.total, 0, 'midnight is not a completion');
  s.time += 1.1 * HOUR;
  assert.equal(w.observe(s)?.kind, 'stuck', 'the truck still waited through two hours');
  s.metrics.outboundTrucksToday = 1;
  s.time += 60;
  assert.equal(w.observe(s), null);
  assert.equal(w.total, 1);
  assert.equal(w.lastAt, s.time);
});

test('in the simulation: forklifts that never come back from a breakdown leave trucks stuck, an empty site is only quiet', () => {
  // a classic site (no conveyor: every truck needs a forklift) with its starter clients and every forklift broken
  const s = createInitialState({ tutorial: false, seed: 11, start: 'classic' });
  for (const f of Object.values(s.forklifts)) f.brokenUntil = Number.POSITIVE_INFINITY;
  const sim = new Simulation(s);
  const w = new ProgressWatch(sim.state, 2 * HOUR);
  let seen = null;
  for (let i = 0; i < 6 * HOUR * 30 && !seen; i++) {
    sim.tick();
    if (i % 60 === 0) sim.drainEffects();
    for (const ev of sim.state.events) if (!ev.resolved) ev.expiresAt = sim.state.time;
    if (i % 300 === 0) seen = w.observe(sim.state);
  }
  assert.equal(seen?.kind, 'stuck', 'a yard that cannot work its trucks is stuck');

  // the same site with no clients: once the trucks of the opening morning have gone (about three hours), nothing
  // comes, nothing finishes and nothing waits
  const e = createInitialState({ tutorial: false, seed: 11, start: 'classic' });
  for (const c of Object.values(e.contracts.active)) c.status = 'ended';
  const quiet = new Simulation(e);
  const w2 = new ProgressWatch(quiet.state, 2 * HOUR);
  const kinds = new Set<string>();
  for (let i = 0; i < 6 * HOUR * 30; i++) {
    quiet.tick();
    if (i % 60 === 0) quiet.drainEffects();
    for (const ev of quiet.state.events) if (!ev.resolved) ev.expiresAt = quiet.state.time;
    if (i % 300 === 0) {
      const r = w2.observe(quiet.state);
      if (r) kinds.add(r.kind);
    }
  }
  assert.ok(!kinds.has('stuck'), 'an empty site is never called stuck');
  assert.ok(kinds.has('quiet'), 'it is reported as a quiet spell');
});
