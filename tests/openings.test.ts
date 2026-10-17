/**
 * A newly opened site keeps the clients it opens with: Eastport and Regional,
 * opened through the network like the site menu does, give their opening
 * clients twelve hours to settle in, and those clients see out their first
 * term even when service is poor after that.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { makeContext } from '../src/game/simulation/context';
import { LEVELS } from '../src/game/config/levels';
import { SLA } from '../src/game/config/contracts';
import { SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { inStarterGrace, judgedFrom, recordContractOutcome } from '../src/game/systems/contractSystem';
import type { Shipment } from '../src/types/game';
import { quiet } from './harness';

/** A finished shipment of contract `id` (only what the service judgement reads). */
const outcome = (id: string) => ({ contractId: id, revenueEarned: 100, penaltyCharged: 0 }) as Shipment;

test('Eastport and Regional, opened mid-career, keep their opening clients through a bad first day', () => {
  const st = createInitialState({ tutorial: false, seed: 13 });
  // Southfield without traffic keeps the run short
  quiet(st);
  const n = new Network([st]);
  n.progress.level = 4;
  n.progress.xp = LEVELS[3]!.xp;
  n.active.state.economy.cash = 400000;
  n.active.state.reputation = 90;
  n.spread(n.active.state);
  // they open two hours in, into the morning rush
  for (let i = 0; i < Math.round((120 * SIM_SECONDS_PER_GAME_MINUTE) / TICK); i++) n.tick();
  for (const id of ['eastport', 'regional'] as const) {
    const opened = n.active.state.time;
    assert.ok(opened > 0);
    assert.ok(n.openSite(id).ok, id);
    const sim = n.sites.get(id)!;
    const s = sim.state;
    const ctx = makeContext(s, sim.effects, TICK);
    const opening = Object.values(s.contracts.active).filter((c) => c.starter);
    assert.ok(opening.length >= 2, id);
    for (const c of opening) {
      assert.ok(inStarterGrace(s, c), `${id}: ${c.client} is settling in`);
      assert.equal(judgedFrom(c), opened + SLA.starterGrace * SIM_SECONDS_PER_GAME_MINUTE, `${id}: ${c.client} judges from twelve hours after the opening`);
      // every shipment of the first hours late: enough to warn a client and see it walk away, were they judged
      for (let i = 0; i < SLA.minShipments + SLA.grace; i++) recordContractOutcome(ctx, outcome(c.id), false);
      assert.equal(c.status, 'active', `${id}: ${c.client}`);
      assert.equal(c.warnedAt, -1, `${id}: ${c.client} is not warned in its first hours`);
      assert.deepEqual(c.record, []);
    }
    // judged from then on: poor service brings a warning, but the opening clients stay to the end of their first term
    s.time = judgedFrom(opening[0]!);
    for (const c of opening) {
      for (let i = 0; i < SLA.minShipments + SLA.grace; i++) recordContractOutcome(ctx, outcome(c.id), false);
      assert.ok(c.warnedAt >= 0, `${id}: ${c.client} is warned`);
      assert.equal(c.status, 'active', `${id}: ${c.client} stays`);
    }
  }
});
