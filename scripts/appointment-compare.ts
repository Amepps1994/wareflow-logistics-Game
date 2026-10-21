/**
 * Compare two runs of the multi-day suite (scripts/peaks.ts --json=…) seed by seed: a plain run (BASE) and one whose
 * player uses a new option (FEATURE: `--player=appointments`, `--player=maintenance`, `--player=offpeak`), same scenarios and seeds.
 * Prints, per scenario, the medians of each side and the median of the paired differences: yard waits (gate to door) by
 * direction, dwell, on time, reputation, reputation lost to trucks on the public road, net (fees are in the costs),
 * shipments, and the moves the player made and what they cost.
 *
 *   npx tsx scripts/appointment-compare.ts <base.json> <feature.json> [--md]
 */
import { readFileSync } from 'node:fs';
import type { RunResult } from './peaks';

const [baseFile, featFile] = process.argv.slice(2).filter((a) => !a.startsWith('--'));
if (!baseFile || !featFile) throw new Error('usage: tsx scripts/appointment-compare.ts <base.json> <feature.json>');
const read = (f: string) => (JSON.parse(readFileSync(f, 'utf8')) as { results: RunResult[] }).results;
const base = read(baseFile);
const feat = read(featFile);

const median = (xs: number[]) => {
  if (!xs.length) return NaN;
  const a = [...xs].sort((x, y) => x - y);
  const k = Math.floor(a.length / 2);
  return a.length % 2 ? a[k]! : (a[k - 1]! + a[k]!) / 2;
};
const f1 = (x: number) => (Number.isFinite(x) ? (Math.round(x * 10) / 10).toString() : '-');
const sgn = (x: number) => (x > 0 ? `+${f1(x)}` : f1(x));

interface Metric {
  name: string;
  get: (r: RunResult) => number;
}
const METRICS: Metric[] = [
  { name: 'gate→door in p50', get: (r) => r.docks.yardInP50 },
  { name: 'gate→door in p95', get: (r) => r.docks.yardInP95 },
  { name: 'gate→door out p50', get: (r) => r.docks.yardOutP50 },
  { name: 'gate→door out p95', get: (r) => r.docks.yardOutP95 },
  { name: 'gate→door mean', get: (r) => r.docks.yardMean },
  { name: 'dwell p95', get: (r) => r.docks.dwellP95 },
  { name: 'gate queue max', get: (r) => r.docks.gateQueueMax },
  { name: 'on time %', get: (r) => r.final.onTimePct },
  { name: 'reputation', get: (r) => r.final.reputation },
  { name: 'rep lost to road', get: (r) => r.rep.lostByCause.road ?? 0 },
  { name: 'late', get: (r) => r.final.late },
  { name: 'net $', get: (r) => r.final.net },
  { name: 'shipments', get: (r) => r.final.shipments },
  { name: 'collapsed', get: (r) => (r.rep.collapsed ? 1 : 0) },
  { name: 'breakdowns', get: (r) => r.maintenance?.breakdowns ?? NaN },
  { name: 'services', get: (r) => r.maintenance?.services ?? NaN },
  { name: 'faults caught', get: (r) => r.maintenance?.caught ?? NaN },
];

const md = process.argv.includes('--md');
const scenarios = [...new Set(base.map((r) => r.scenario))];
for (const sc of scenarios) {
  const pairs = base
    .filter((r) => r.scenario === sc)
    .map((b) => ({ b, f: feat.find((x) => x.scenario === sc && x.seed === b.seed) }))
    .filter((p): p is { b: RunResult; f: RunResult } => !!p.f);
  if (!pairs.length) continue;
  const moves = pairs.map((p) => p.f.appointments?.moves ?? 0);
  const fees = pairs.map((p) => p.f.appointments?.fees ?? 0);
  const days = pairs[0]!.b.hours / 24;
  console.log(`\n${md ? '### ' : ''}${sc}: ${pairs.length} seeds, ${f1(days)} game days; moves a run median ${f1(median(moves))} (${f1(median(moves) / days)} a day), fees median $${f1(median(fees))}`);
  if (md) console.log('\n| metric | BASE median | FEATURE median | paired diff median | seeds better / worse |\n| --- | ---: | ---: | ---: | ---: |');
  for (const m of METRICS) {
    const b = pairs.map((p) => m.get(p.b));
    const f = pairs.map((p) => m.get(p.f));
    const d = pairs.map((p) => m.get(p.f) - m.get(p.b));
    const lowerBetter = !/on time|reputation$|net|shipments|rep lost|caught/.test(m.name);
    const better = d.filter((x) => (lowerBetter ? x < -1e-9 : x > 1e-9)).length;
    const worse = d.filter((x) => (lowerBetter ? x > 1e-9 : x < -1e-9)).length;
    if (md) console.log(`| ${m.name} | ${f1(median(b))} | ${f1(median(f))} | ${sgn(median(d))} | ${better} / ${worse} |`);
    else console.log(`  ${m.name.padEnd(20)} base ${f1(median(b)).padStart(9)}  feature ${f1(median(f)).padStart(9)}  diff ${sgn(median(d)).padStart(8)}  better/worse ${better}/${worse}`);
  }
}
