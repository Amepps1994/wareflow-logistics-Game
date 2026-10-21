/**
 * How good is the Dock schedule's door timeline (systems/doorTimeline) at the moment a move is decided? Plays the
 * multi-day suite's scenarios without any move and, every two game minutes, reads the timeline's wait for each booked
 * truck; when the truck reaches its door it is paired with what really happened (gate to door, less the check-in and
 * the drive). Prints the error, how often a truck predicted to wait 15+ minutes really did, and the same for the
 * timeline's variants (door time scale, the clients' next bookings counted), so the planner can be set from evidence.
 *
 *   npx tsx scripts/appointment-audit.ts [scenarios=grow,grown] [--seeds=4] [--hours=72] [--json=<file>]
 */
import { writeFileSync } from 'node:fs';
import { SIM_SECONDS_PER_GAME_MINUTE, TICK } from '../src/game/config/balance';
import { isDockedStatus } from '../src/game/simulation/helpers';
import { doorTimeline, type TimelineOptions } from '../src/game/systems/doorTimeline';
import { SCENARIOS } from './lib/peakScenarios';

const argv = process.argv.slice(2);
const flag = (name: string) => argv.find((a) => a.startsWith(`--${name}=`))?.slice(name.length + 3);
const names = (argv.find((a) => !a.startsWith('--')) ?? 'grow,grown').split(',');
const nSeeds = Number(flag('seeds') ?? 4);
const MIN = SIM_SECONDS_PER_GAME_MINUTE;
/** Game minutes from the gate to a door with no queue (check-in, the yard's look, the drive and the docking: the suite's p50). */
const NO_QUEUE = 7;

/** The variants judged side by side (the first is the timeline as the game uses it). */
const VARIANTS: { name: string; opts: TimelineOptions }[] = [
  { name: 'as shipped', opts: {} },
  { name: 'next bookings', opts: { expected: true } },
  { name: 'next bookings, doors x1.3', opts: { expected: true, doorScale: 1.3 } },
  { name: 'next bookings, doors x1.6', opts: { expected: true, doorScale: 1.6 } },
];

interface Pair {
  scenario: string;
  seed: number;
  dir: string;
  /** Game minutes ahead of its arrival the prediction was made. */
  ahead: number;
  predicted: number[];
  actual: number;
}

const pairs: Pair[] = [];
for (const sc of SCENARIOS.filter((x) => names.includes(x.name))) {
  for (const seed of sc.seeds.slice(0, nSeeds)) {
    const run = sc.build(seed);
    const hours = Number(flag('hours') ?? Math.min(72, sc.hours));
    const ticks = Math.round(hours * 60 * MIN * (1 / TICK));
    const first = new Map<string, { ahead: number; predicted: number[]; dir: string }>();
    const done = new Set<string>();
    const stage = sc.stager?.();
    const staged: string[] = [];
    for (let i = 0; i < ticks; i++) {
      if (i % 30 === 0 && stage) stage(run, staged);
      run.net.tick();
      if (i % 60 === 0) run.net.drainEffects();
      run.player.handleEvents();
      run.player.checkAfford();
      run.player.maybeOpen(i);
      run.player.decide(i);
      const s = run.home.state;
      if (i % (2 * MIN * 30) === 0) {
        const tls = VARIANTS.map((v) => doorTimeline(s, {}, v.opts));
        for (const t of Object.values(s.trucks)) {
          if (t.status !== 'scheduled' || first.has(t.id)) continue;
          first.set(t.id, { ahead: (t.eta - s.time) / MIN, predicted: tls.map((tl) => tl.byId[t.id]?.wait ?? NaN), dir: t.direction });
        }
      }
      for (const t of Object.values(s.trucks)) {
        if (done.has(t.id) || !isDockedStatus(t) || !first.has(t.id) || t.gateInAt < -1e8) continue;
        done.add(t.id);
        const f = first.get(t.id)!;
        // gate to door, less the yard's look and the drive the timeline leaves out of the wait
        pairs.push({ scenario: sc.name, seed, dir: f.dir, ahead: f.ahead, predicted: f.predicted, actual: Math.max(0, (t.dockedAt - t.gateInAt) / MIN - NO_QUEUE) });
      }
    }
    console.error(`${sc.name} ${seed}: ${pairs.filter((p) => p.scenario === sc.name && p.seed === seed).length} trucks`);
  }
}

const mean = (xs: number[]) => xs.reduce((a, x) => a + x, 0) / Math.max(1, xs.length);
const corr = (a: number[], b: number[]) => {
  const ma = mean(a);
  const mb = mean(b);
  let n = 0;
  let da = 0;
  let db = 0;
  for (let k = 0; k < a.length; k++) {
    n += (a[k]! - ma) * (b[k]! - mb);
    da += (a[k]! - ma) ** 2;
    db += (b[k]! - mb) ** 2;
  }
  return n / Math.sqrt(da * db || 1);
};
const actual = pairs.map((p) => p.actual);
console.log(`${pairs.length} trucks; actual wait (gate to door less 7 min): mean ${mean(actual).toFixed(1)} min, ${actual.filter((x) => x >= 15).length} of 15+ min`);
VARIANTS.forEach((v, k) => {
  const pred = pairs.map((p) => p.predicted[k]!).filter(Number.isFinite);
  const ok = pairs.filter((p) => Number.isFinite(p.predicted[k]));
  const flagged = ok.filter((p) => p.predicted[k]! >= 15);
  const hit = flagged.filter((p) => p.actual >= 15);
  const caught = ok.filter((p) => p.actual >= 15).filter((p) => p.predicted[k]! >= 15).length;
  console.log(
    `${v.name.padEnd(28)} mean predicted ${mean(pred).toFixed(1)}, corr ${corr(
      ok.map((p) => p.predicted[k]!),
      ok.map((p) => p.actual),
    ).toFixed(2)}; predicted 15+: ${flagged.length}, of those really waited 15+ (a +15 move would not have made them later): ${hit.length} (${((hit.length / Math.max(1, flagged.length)) * 100).toFixed(0)}%); real 15+ caught ${caught}/${ok.filter((p) => p.actual >= 15).length}`,
  );
});
const out = flag('json');
if (out) writeFileSync(out, JSON.stringify({ variants: VARIANTS.map((v) => v.name), pairs }));
