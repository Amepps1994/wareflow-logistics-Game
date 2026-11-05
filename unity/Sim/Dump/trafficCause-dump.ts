/**
 * Runs the TypeScript simulation headless from the same openings and to the same ticks as views-dump.ts (plus one more:
 * the classic building with a sorting area) and dumps what the traffic heat map's cause panel
 * (src/game/ui-model/trafficCause.ts) makes of the state, for the C# port's TrafficCauseTests to compare word for word:
 *   npx.cmd tsx unity/Sim/Dump/trafficCause-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * zoneCause is called for every zone of the site's heat map (the HUD opens it for any of the listed zones), in the
 * heat map's order, for an id the site has no zone for (null), and for each rack aisle under each storage strategy.
 * The heat map's own reading (ui-model/traffic.ts, which the port carries as TrafficCauseSupport) is written beside
 * it, so the figures behind the words are checked too. The C# test builds the same object; keep the two in step.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import { createCommands } from '../../../src/game/simulation/commands';
import type { GameState, SlottingStrategy } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';
import { trafficView } from '../../../src/game/ui-model/traffic';
import { zoneCause } from '../../../src/game/ui-model/trafficCause';

const outPath = process.argv[2] ?? 'trafficCause-ts.json';
const DAY = 259200;

/** Ticks at which the views are written: a few early, then every eighth of a day. */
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
  // beyond views-dump.ts: the classic building with its sorting area bought at the start, the one lane kind (a sorting
  // area outside a parcel hub) the openings above never have
  { name: 'classic-sorting', days: 2, make: () => classicWithSorting() },
];

/** The classic opening (seed 20481) with the Sorting area upgrade bought before the first tick. */
function classicWithSorting(): GameState {
  const s = createInitialState({ tutorial: false, seed: 20481 });
  const r = createCommands(new Simulation(s)).purchaseUpgrade('sortingArea');
  if (!r.ok) throw new Error(`could not buy the sorting area: ${r.message}`);
  return s;
}

/** An id no site has a zone for: zoneCause answers null. */
const NO_ZONE = 'aisle:none';

/** The storage strategies, each of which changes what a rack aisle's panel offers. */
const STRATEGIES: SlottingStrategy[] = ['nearest', 'demand', 'grouped'];

/**
 * The cause panel for every zone, and the heat map reading behind it (TrafficCauseTests.CausesOf builds the same); and
 * each rack aisle's panel under each storage strategy, the strategy put back before the game runs on.
 */
function causes(s: GameState): unknown {
  const v = trafficView(s);
  const aisles = v.zones.filter((z) => z.kind === 'aisle');
  const keep = s.slotting.strategy;
  const strategies: Record<string, unknown> = {};
  for (const st of STRATEGIES) {
    s.slotting.strategy = st;
    strategies[st] = aisles.map((z) => zoneCause(s, z.id));
  }
  s.slotting.strategy = keep;
  return {
    heat: { zones: v.zones, hottest: v.hottest?.id ?? null, minutes: v.minutes },
    causes: v.zones.map((z) => zoneCause(s, z.id)),
    none: zoneCause(s, NO_ZONE),
    strategies,
  };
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
    shots.push({ tick: at, views: JSON.parse(JSON.stringify(causes(sim.state))) });
  }
  out[sc.name] = shots;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}
writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
