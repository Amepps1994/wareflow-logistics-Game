/**
 * Runs the TypeScript simulation headless from the same openings as sim-dump.ts and dumps what the HUD's view models
 * (src/game/ui-model and the capacity forecast and door timeline behind them) make of the state at a set of ticks, for
 * the C# port's view tests to compare word for word:
 *   npx.cmd tsx unity/Sim/Dump/views-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * The C# test (ViewTests) builds the same object from its own views; keep the two lists of views in step.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { GameState } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';
import { getLayout } from '../../../src/game/layout/siteLayout';
import { bottlenecks, dockRows, forkliftRows, inventoryRows, kpis, ledgerRows, perfView, reputationToday, shipmentList, trackingView, tripSummary, truckRows, warehouseSummary } from '../../../src/game/ui-model/views';
import { dockActivity, forkliftActivity, truckActivity, shipmentClock } from '../../../src/game/ui-model/describe';
import { dockWait, forkliftWait } from '../../../src/game/ui-model/waiting';
import { delayView } from '../../../src/game/ui-model/delays';
import { capacityView } from '../../../src/game/ui-model/capacity';
import { contractsView } from '../../../src/game/ui-model/contracts';
import { scheduleView } from '../../../src/game/ui-model/schedule';
import { capacityForecast } from '../../../src/game/systems/capacityForecast';
import { doorTimeline } from '../../../src/game/systems/doorTimeline';
import { personView, staffView } from '../../../src/game/ui-model/staff';
import { officeSummary, officeView } from '../../../src/game/ui-model/office';
import { goalsView } from '../../../src/game/ui-model/goals';
import { upgradeImpact } from '../../../src/game/ui-model/upgradeImpact';
import { UPGRADES } from '../../../src/game/config/upgrades';

const outPath = process.argv[2] ?? 'views-ts.json';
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
];

/** Everything the HUD reads, in one object (ViewTests.Views builds the same). */
function views(s: GameState): unknown {
  const L = getLayout(s);
  const tl = doorTimeline(s);
  return {
    kpis: kpis(s),
    summary: warehouseSummary(s),
    inventory: inventoryRows(s),
    forklifts: forkliftRows(s),
    docks: dockRows(s),
    trucks: truckRows(s),
    perf: perfView(s),
    bottlenecks: bottlenecks(s),
    delays: delayView(s),
    forecast: capacityForecast(s),
    capacity: capacityView(s),
    contracts: contractsView(s),
    schedule: scheduleView(s),
    reputation: reputationToday(s),
    shipments: shipmentList(s),
    ledger: ledgerRows(s),
    tracking: Object.values(s.shipments).map((sh) => ({ view: trackingView(s, sh), clock: shipmentClock(s, sh) })),
    forkliftLines: Object.values(s.forklifts).map((f) => ({ id: f.id, activity: forkliftActivity(s, f, L), wait: forkliftWait(s, f) })),
    dockLines: Object.values(s.docks).map((d) => {
      const a = dockActivity(s, d.id);
      return { id: d.id, label: a.label, tone: a.tone, progress: a.progress, truckId: a.truck?.id ?? null, wait: dockWait(s, d.id) };
    }),
    truckLines: Object.values(s.trucks).map((t) => ({ id: t.id, activity: truckActivity(s, t), trip: tripSummary(s, t.id) })),
    timeline: { entries: tl.entries, waitTotal: tl.waitTotal, waitMax: tl.waitMax },
    staff: staffView(s),
    persons: Object.values(s.staff ?? {}).map((m) => personView(s, m.id)),
    officeSummary: officeSummary(officeView(s)),
    goals: goalsView([s], s.progress),
    upgrades: UPGRADES.map((u) => ({ id: u.id, impact: upgradeImpact(s, u.id) })),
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
    shots.push({ tick: at, views: JSON.parse(JSON.stringify(views(sim.state))) });
  }
  out[sc.name] = shots;
  console.log(`${sc.name}: ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}
writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
