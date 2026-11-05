/**
 * Runs the TypeScript simulation headless from the same openings and to the same ticks as views-dump.ts and dumps what
 * the traffic heat map's view model (src/game/ui-model/traffic.ts) makes of the state, for the C# port's tests
 * (TrafficViewsTests) to compare word for word:
 *   npx.cmd tsx unity/Sim/Dump/traffic-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * At each checkpoint: trafficView as the HUD calls it (the heat map layer, the Traffic section, the world labels, the
 * cause panel: the default two-hour window), heatSummary (the camera toolbar's line), and trafficView over other windows
 * (one hour, the whole record, and a span of 0) to exercise the window arithmetic. The constants once, beside the runs.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { GameState } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';
import { HEAT_COLOR, HEAT_KEEP, HEAT_LABEL, HEAT_SPAN, HEAT_TONE, heatSummary, trafficView } from '../../../src/game/ui-model/traffic';

const outPath = process.argv[2] ?? 'traffic-ts.json';
const DAY = 259200;

/** Ticks at which the views are written: a few early, then every eighth of a day (as views-dump.ts). */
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

const scenarios: { name: string; days: number; make: () => GameState }[] = [
  { name: 'classic', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481 }) },
  { name: 'classic-77', days: 2, make: () => createInitialState({ tutorial: false, seed: 77 }) },
  { name: 'classic-tutorial', days: 1, make: () => createInitialState({ tutorial: true, seed: 20481 }) },
  { name: 'unit', days: 3, make: () => createInitialState({ tutorial: false, seed: 20481, start: 'unit' }) },
  { name: 'unit-5', days: 2, make: () => createInitialState({ tutorial: false, seed: 5, start: 'unit' }) },
  { name: 'riverside', days: 2, make: () => site('riverside', 31) },
  { name: 'regional', days: 2, make: () => site('regional', 47) },
];

/** The windows besides the HUD's own (HEAT_SPAN) the view is also read over. */
const SPANS = [6, HEAT_KEEP, 0];

/** Everything the traffic view model gives (TrafficViewsTests.ViewsOf builds the same). */
function views(s: GameState): unknown {
  const spans: Record<string, unknown> = {};
  for (const span of SPANS) spans[String(span)] = trafficView(s, span);
  return { view: trafficView(s), summary: heatSummary(s), spans };
}

const runs: Record<string, { tick: number; views: unknown }[]> = {};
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
  runs[sc.name] = shots;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}
const constants = { HEAT_LABEL, HEAT_TONE, HEAT_COLOR, HEAT_SPAN, HEAT_KEEP };
writeFileSync(outPath, JSON.stringify({ constants, runs }));
console.log(`wrote ${outPath}`);
