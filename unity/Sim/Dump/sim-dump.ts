/**
 * Runs the TypeScript simulation headless from a set of openings and dumps the whole game state at a set of ticks, for
 * the C# port's tests to replay and compare value for value:
 *   npx.cmd tsx unity/Sim/Dump/sim-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * Each scenario names how its opening is built (the C# test builds the same one by the same name). Effects are drained
 * every 60 ticks as the TypeScript tests' harness does.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { GameState } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';

const outPath = process.argv[2] ?? 'sim-ts.json';
const DAY = 259200;

/** Ticks at which the state is written: often at first, then every quarter day. */
function checkpoints(days: number): number[] {
  const early = [0, 1, 2, 3, 5, 10, 30, 60, 100, 300, 1000, 3000, 10000, 30000];
  const later: number[] = [];
  for (let t = DAY / 4; t <= days * DAY; t += DAY / 4) later.push(t);
  return [...early, ...later];
}

/** A newly opened site, as the network opens one: level 3, at the start of day 1 (Network.openSite passes the company's own). */
function site(id: SiteId, seed: number): GameState {
  const base = emptyState(seed);
  return createSiteState(id, { seed, time: 0, tick: 0, day: 1, cash: 60000, reputation: 72, progress: { ...base.progress, level: 3 } });
}

const scenarios: { name: string; days: number; make: () => GameState }[] = [
  { name: 'classic', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481 }) },
  { name: 'classic-77', days: 2, make: () => createInitialState({ tutorial: false, seed: 77 }) },
  { name: 'classic-tutorial', days: 1, make: () => createInitialState({ tutorial: true, seed: 20481 }) },
  { name: 'unit', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481, start: 'unit' }) },
  { name: 'unit-5', days: 2, make: () => createInitialState({ tutorial: false, seed: 5, start: 'unit' }) },
  { name: 'riverside', days: 2, make: () => site('riverside', 31) },
  { name: 'regional', days: 2, make: () => site('regional', 47) },
];

const out: Record<string, { tick: number; state: unknown }[]> = {};
for (const sc of scenarios) {
  const sim = new Simulation(sc.make());
  const shots: { tick: number; state: unknown }[] = [];
  let i = 0;
  const started = Date.now();
  for (const at of checkpoints(sc.days)) {
    while (i < at) {
      sim.tick();
      if (i % 60 === 0) sim.drainEffects();
      i++;
    }
    shots.push({ tick: at, state: JSON.parse(JSON.stringify(sim.state)) });
  }
  out[sc.name] = shots;
  const s = sim.state;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s (${s.progress.shipmentsCompleted} shipments, cash ${Math.round(s.economy.cash)})`);
}
writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
