/**
 * A newly opened site keeps the clients it opens with: Eastport and Regional,
 * opened through the network like the site menu does, run their first game
 * day on autopilot. A game day at two big sites takes a while, so this has a
 * file of its own and runs alongside the rest.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { LEVELS } from '../src/game/config/levels';
import { SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { quiet } from './harness';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

test('Eastport and Regional keep their opening clients through their first day on autopilot', () => {
  // a career whose Eastport lost Sunvale Grocers on its first morning before the opening hours and the 8-of-10 service level
  const st = createInitialState({ tutorial: false, seed: 13 });
  // Southfield without traffic keeps the run short: only the new sites are busy
  quiet(st);
  const n = new Network([st]);
  n.progress.level = 4;
  n.progress.xp = LEVELS[3]!.xp;
  n.active.state.economy.cash = 400000;
  n.spread(n.active.state);
  // every decision takes its default answer, as when nobody is watching
  const run = (seconds: number) => {
    const ticks = Math.round(seconds / TICK);
    for (let i = 0; i < ticks; i++) {
      n.tick();
      if (i % 60 !== 0) continue;
      n.drainEffects();
      for (const sim of n.sites.values()) for (const ev of sim.state.events) if (!ev.resolved) createCommands(sim).resolveEvent(ev.id, ev.defaultOption);
    }
  };
  // they open into the morning rush
  run(2 * HOUR);
  for (const id of ['eastport', 'regional'] as const) assert.ok(n.openSite(id).ok, id);
  n.switchTo('eastport');
  run(24 * HOUR);
  for (const id of ['eastport', 'regional'] as const) {
    const book = n.sites.get(id)!.state.contracts;
    const opening = [...Object.values(book.active), ...book.past].filter((c) => c.starter);
    assert.ok(opening.length >= 2, id);
    for (const c of opening) assert.notEqual(c.status, 'terminated', `${id}: ${c.client} walked away on the first day (${c.onTime} of ${c.shipments} on time)`);
  }
});
