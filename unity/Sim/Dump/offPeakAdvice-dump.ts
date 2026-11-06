/**
 * Runs the TypeScript simulation headless from the same openings and to the same ticks as views-dump.ts and dumps the
 * off-peak advice (src/game/ui-model/offPeakAdvice.ts) the Contracts tab shows at each, for the C# port's tests
 * (OffPeakAdviceTests) to compare word for word:
 *   npx.cmd tsx unity/Sim/Dump/offPeakAdvice-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * At every checkpoint the advice is read on the site as it is (what the HUD reads: the summary line and each client's
 * card), and on the same site with its clients' agreements, workloads and the day's lates varied (VARIANTS), because
 * the openings' doors are seldom busy enough at the rush for the model to say more than "no clear benefit": the
 * variants read every status, verdict and summary of it. The state is put back exactly as it was before the run goes on.
 */
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { GameState } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';
import { PRESSED_FROM, offPeakAdvice } from '../../../src/game/ui-model/offPeakAdvice';

const outPath = process.argv[2] ?? 'offPeakAdvice-ts.json';
const DAY = 259200;

/** Ticks at which the advice is written: a few early, then every eighth of a day (as views-dump.ts). */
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

/**
 * The sites the advice is also read on (OffPeakAdviceTests.VARIANTS lists the same): each active client's deliveries
 * and orders a day times `scale` (by its place in the list, round again), its agreement varied with `agreements` (by
 * its place: as it is, off-peak now, asked for from midnight, off-peak now and asked back to any time from midnight),
 * and the day's lates at the doors raised by PRESSED_FROM with `pressed`.
 */
const VARIANTS: { name: string; scale: number[]; agreements: boolean; pressed: boolean }[] = [
  { name: 'asked', scale: [1], agreements: true, pressed: true },
  { name: 'busier', scale: [2], agreements: false, pressed: false },
  { name: 'uneven', scale: [6, 0.5, 2], agreements: false, pressed: true },
  { name: 'unevenAsked', scale: [6, 0.5, 2], agreements: true, pressed: false },
  { name: 'jammed', scale: [20], agreements: false, pressed: false },
];

/** The advice on the site varied as `v` says; everything changed is put back. */
function varied(s: GameState, v: (typeof VARIANTS)[number]): unknown {
  const active = Object.values(s.contracts.active).filter((c) => c.status === 'active');
  const saved = active.map((c) => ({
    c,
    inPerDay: c.terms.inPerDay,
    outPerDay: c.terms.outPerDay,
    hadOff: 'offPeak' in c.terms,
    off: c.terms.offPeak,
    hadChange: 'offPeakChange' in c,
    change: c.offPeakChange,
  }));
  const late = s.metrics.lateByCause;
  active.forEach((c, i) => {
    const f = v.scale[i % v.scale.length]!;
    c.terms.inPerDay *= f;
    c.terms.outPerDay *= f;
    if (!v.agreements) return;
    if (i % 4 === 1) {
      c.terms.offPeak = true;
      delete c.offPeakChange;
    } else if (i % 4 === 2) {
      c.offPeakChange = { on: true, at: s.time };
    } else if (i % 4 === 3) {
      c.terms.offPeak = true;
      c.offPeakChange = { on: false, at: s.time };
    }
  });
  if (v.pressed) s.metrics.lateByCause = { ...late, assign: (late?.assign ?? 0) + PRESSED_FROM };
  try {
    return JSON.parse(JSON.stringify(offPeakAdvice(s)));
  } finally {
    s.metrics.lateByCause = late;
    for (const k of saved) {
      k.c.terms.inPerDay = k.inPerDay;
      k.c.terms.outPerDay = k.outPerDay;
      if (k.hadOff) k.c.terms.offPeak = k.off;
      else delete k.c.terms.offPeak;
      if (k.hadChange) k.c.offPeakChange = k.change;
      else delete k.c.offPeakChange;
    }
  }
}

/** What the HUD reads, and the variants (OffPeakAdviceTests.ViewsOf builds the same). */
function views(s: GameState): unknown {
  const o: Record<string, unknown> = { pressedFrom: PRESSED_FROM, advice: offPeakAdvice(s) };
  for (const v of VARIANTS) o[v.name] = varied(s, v);
  return o;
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
