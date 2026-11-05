/**
 * Runs the TypeScript simulation headless from the same openings and to the same ticks as views-dump.ts, and dumps
 * what the Storage section of the Stock tab (src/game/ui-model/storage.ts) makes of the state there, for the C# port's
 * storage view tests to compare word for word:
 *   npx.cmd tsx unity/Sim/Dump/storage-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * Besides views-dump's openings it runs three with the other storage strategies (by demand, grouped), so the re-slot
 * moves and class zones the panel shows are exercised, and the TypeScript tests' old saves (tests/fixtures/saves, as
 * save-dump.ts runs them) as networks, with the view of every site. The C# test (StorageViewsTests) builds the same
 * object from its own view; keep the two in step.
 */
import { readFileSync, writeFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import { Network } from '../../../src/game/simulation/Network';
import { restoreSave } from '../../../src/game/save/saveSystem';
import type { GameState, SlottingStrategy } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';
import { storageView } from '../../../src/game/ui-model/storage';

const outPath = process.argv[2] ?? 'storage-ts.json';
const DAY = 259200;

/** Ticks at which the view is written: a few early, then every eighth of a day (as views-dump.ts). */
function checkpoints(days: number): number[] {
  const early = [0, 300, 3000, 10000, 30000];
  const later: number[] = [];
  for (let t = DAY / 8; t <= days * DAY; t += DAY / 8) later.push(t);
  return [...early, ...later];
}

function site(id: SiteId, seed: number): GameState {
  const base = emptyState(seed);
  return createSiteState(id, { seed, time: 0, tick: 0, day: 1, cash: 60000, reputation: 72, progress: { ...base.progress, level: 3 } });
}

/** An opening with its storage strategy set, as the Storage section's buttons set it (setSlotting). */
function withStrategy(s: GameState, strategy: SlottingStrategy): GameState {
  s.slotting.strategy = strategy;
  return s;
}

const scenarios: { name: string; days: number; make: () => GameState }[] = [
  { name: 'classic', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481 }) },
  { name: 'classic-77', days: 2, make: () => createInitialState({ tutorial: false, seed: 77 }) },
  { name: 'classic-tutorial', days: 1, make: () => createInitialState({ tutorial: true, seed: 20481 }) },
  { name: 'unit', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481, start: 'unit' }) },
  { name: 'unit-5', days: 2, make: () => createInitialState({ tutorial: false, seed: 5, start: 'unit' }) },
  { name: 'riverside', days: 2, make: () => site('riverside', 31) },
  { name: 'regional', days: 2, make: () => site('regional', 47) },
  { name: 'classic-demand', days: 2, make: () => withStrategy(createInitialState({ tutorial: false, seed: 20481 }), 'demand') },
  { name: 'regional-demand', days: 2, make: () => withStrategy(site('regional', 47), 'demand') },
  { name: 'unit-grouped', days: 2, make: () => withStrategy(createInitialState({ tutorial: false, seed: 20481, start: 'unit' }), 'grouped') },
];

/** The old saves and their ticks, as save-dump.ts runs them. */
const SAVES = ['v1.4.0-two-sites', 'v1.9.0-two-sites', 'v1.10.0-two-sites', 'v1.11.0-grow-day4'];
const SAVE_CHECKPOINTS = [0, 1, 2, 5, 10, 30, 100, 300, 1000, 3000, 10000, 30000, 60000, 90000];

/** Everything the Storage section reads (StorageViewsTests.StorageOf builds the same). */
function views(s: GameState): unknown {
  return { storage: storageView(s) };
}

const out: Record<string, { tick: number; views: unknown }[]> = {};
for (const sc of scenarios) {
  const sim = new Simulation(sc.make());
  const shots: { tick: number; views: unknown }[] = [];
  let i = 0;
  const started = Date.now();
  for (const at of checkpoints(sc.days)) {
    while (i < at) {
      sim.tick();
      if (i % 60 === 0) sim.drainEffects();
      i++;
    }
    shots.push({ tick: at, views: JSON.parse(JSON.stringify(views(sim.state))) });
  }
  out[sc.name] = shots;
  const s = sim.state;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s (${s.slotting.strategy}, ${s.slotting.movesToday} re-slots today)`);
}

for (const name of SAVES) {
  const text = gunzipSync(readFileSync(new URL(`../../../tests/fixtures/saves/${name}.json.gz`, import.meta.url))).toString('utf8');
  const res = restoreSave(JSON.parse(text));
  if (!res) throw new Error(`${name} did not load`);
  const net = new Network([res.state, ...res.others], res.selectedSite);
  const shots: { tick: number; views: unknown }[] = [];
  let i = 0;
  const started = Date.now();
  for (const at of SAVE_CHECKPOINTS) {
    while (i < at) {
      net.tick();
      if (i % 60 === 0) net.drainEffects();
      i++;
    }
    shots.push({ tick: at, views: JSON.parse(JSON.stringify(net.states.map((st) => views(st)))) });
  }
  out[`save:${name}`] = shots;
  console.log(`save:${name}: ${net.states.length} sites, ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}

writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
