/**
 * Loads the TypeScript tests' old saves (tests/fixtures/saves) with the TypeScript save code, then runs each career as
 * a network of its sites, and dumps every site's state after loading and at a set of ticks, for the C# port's tests:
 *   npx.cmd tsx unity/Sim/Dump/save-dump.ts <out.json>   (from the repository root; gzip the output for the fixtures)
 * The C# test reads the same save files (copied to its fixtures) and compares value for value.
 */
import { readFileSync, writeFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import { restoreSave } from '../../../src/game/save/saveSystem';
import { Network } from '../../../src/game/simulation/Network';

const outPath = process.argv[2] ?? 'saves-ts.json';
const SAVES = ['v1.4.0-two-sites', 'v1.9.0-two-sites', 'v1.10.0-two-sites', 'v1.11.0-grow-day4'];
const CHECKPOINTS = [0, 1, 2, 5, 10, 30, 100, 300, 1000, 3000, 10000, 30000, 60000, 90000];

const out: Record<string, { tick: number; states: unknown[] }[]> = {};
for (const name of SAVES) {
  const text = gunzipSync(readFileSync(new URL(`../../../tests/fixtures/saves/${name}.json.gz`, import.meta.url))).toString('utf8');
  const res = restoreSave(JSON.parse(text));
  if (!res) throw new Error(`${name} did not load`);
  const net = new Network([res.state, ...res.others], res.selectedSite);
  const shots: { tick: number; states: unknown[] }[] = [];
  let i = 0;
  const started = Date.now();
  for (const at of CHECKPOINTS) {
    while (i < at) {
      net.tick();
      if (i % 60 === 0) net.drainEffects();
      i++;
    }
    shots.push({ tick: at, states: JSON.parse(JSON.stringify(net.states)) });
  }
  out[name] = shots;
  console.log(`${name}: ${net.states.length} sites, ${shots.length} snapshots to tick ${i} in ${((Date.now() - started) / 1000).toFixed(1)} s`);
}
writeFileSync(outPath, JSON.stringify(out));
console.log(`wrote ${outPath}`);
