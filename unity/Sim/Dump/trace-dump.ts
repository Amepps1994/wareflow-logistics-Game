/**
 * A fingerprint of the TypeScript simulation's state every few ticks of a seeded run, for the C# port's trace command
 * (`wareflow-sim trace`, unity/Sim/WareFlow.Sim.Tools) to compare with its own, so the first tick where the two differ
 * is found:
 *   npx.cmd tsx unity/Sim/Dump/trace-dump.ts <opening> <seed> <out.json> [--ticks=N] [--every=30] [--from=0] [--state-at=T --state-out=<file>]
 * (from the repository root). Openings: `classic` (the three-dock building), `unit` (a new career's parcel hub), `site:<id>`
 * (a newly opened site at level 3, as the network opens one: riverside, regional, eastport...), and `peaks:<scenario>`
 * (a scenario of the multi-day suite with the career check's player, scripts/lib/peakScenarios.ts). With no player the
 * run is the bare simulation: events lapse to their defaults. Effects are drained every 60 ticks, as the dumps do.
 *
 * The fingerprint: the state as JSON (what a save writes), each object's keys in order and its null members left out,
 * numbers as JavaScript prints them, hashed with SHA-256 (16 hex digits), for the whole state and for each of its
 * top-level members. `--state-at=T` also writes the canonical state at tick T to `--state-out`, to be compared path by
 * path with the C# side's (`wareflow-sim trace diff <ts.json> <cs.json>`).
 */
import { createHash } from 'node:crypto';
import { writeFileSync } from 'node:fs';
import { createInitialState, createSiteState, emptyState } from '../../../src/game/simulation/createInitialState';
import { Simulation } from '../../../src/game/simulation/Simulation';
import type { GameState } from '../../../src/types/game';
import type { SiteId } from '../../../src/game/config/sites';
import { SCENARIOS, type Run } from '../../../scripts/lib/peakScenarios';

const argv = process.argv.slice(2);
const flag = (name: string) => argv.find((a) => a.startsWith(`--${name}=`))?.slice(name.length + 3);
const [opening, seedArg, outPath] = argv.filter((a) => !a.startsWith('--'));
if (!opening || !seedArg || !outPath) throw new Error('usage: trace-dump.ts <classic|unit|site:<id>|peaks:<scenario>> <seed> <out.json> [--ticks=N] [--every=30] [--from=0]');
const seed = Number(seedArg);
const ticks = Number(flag('ticks') ?? 259200);
const every = Number(flag('every') ?? 30);
const from = Number(flag('from') ?? 0);
const stateAt = flag('state-at') !== undefined ? Number(flag('state-at')) : -1;
const stateOut = flag('state-out');

/** JSON.stringify's escaping of a string. */
const str = (s: string) => JSON.stringify(s);

/** The canonical text of a JSON value: keys in order, null members dropped, numbers as JavaScript prints them. */
export function canon(v: unknown): string {
  if (v === null || v === undefined) return 'null';
  if (typeof v === 'number') return Number.isFinite(v) ? String(v) : 'null';
  if (typeof v === 'boolean') return v ? 'true' : 'false';
  if (typeof v === 'string') return str(v);
  if (Array.isArray(v)) return `[${v.map(canon).join(',')}]`;
  const o = v as Record<string, unknown>;
  const keys = Object.keys(o)
    .filter((k) => o[k] !== null && o[k] !== undefined)
    .sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  return `{${keys.map((k) => `${str(k)}:${canon(o[k])}`).join(',')}}`;
}

const hash = (text: string) => createHash('sha256').update(text, 'utf8').digest('hex').slice(0, 16);

/** The fingerprint of a state: each top-level member's hash, and the whole one's (the members' hashes in order). */
export function fingerprint(state: GameState): { all: string; parts: Record<string, string> } {
  const json = JSON.parse(JSON.stringify(state)) as Record<string, unknown>;
  const parts: Record<string, string> = {};
  const keys = Object.keys(json)
    .filter((k) => json[k] !== null && json[k] !== undefined)
    .sort((a, b) => (a < b ? -1 : a > b ? 1 : 0));
  for (const k of keys) parts[k] = hash(canon(json[k]));
  return { all: hash(keys.map((k) => `${k}=${parts[k]}`).join(';')), parts };
}

function site(id: SiteId, s: number): GameState {
  const base = emptyState(s);
  return createSiteState(id, { seed: s, time: 0, tick: 0, day: 1, cash: 60000, reputation: 72, progress: { ...base.progress, level: 3 } });
}

/** How one tick is played: the bare simulation, or a peaks scenario's network with its player and staged events. */
function build(): { sim: () => Simulation; step: (i: number) => void } {
  if (opening.startsWith('peaks:')) {
    const sc = SCENARIOS.find((x) => x.name === opening.slice(6));
    if (!sc) throw new Error(`no peaks scenario ${opening.slice(6)} (${SCENARIOS.map((x) => x.name).join(', ')})`);
    const run: Run = sc.build(seed);
    const stage = sc.stager?.();
    const staged: string[] = [];
    return {
      sim: () => run.home,
      step: (i) => {
        // as scripts/peaks.ts plays a run (without its meters, which only read)
        if (i % 30 === 0 && stage) stage(run, staged);
        run.net.tick();
        if (i % 60 === 0) run.net.drainEffects();
        run.player.handleEvents();
        run.player.checkAfford();
        run.player.maybeOpen(i);
        run.player.decide(i);
      },
    };
  }
  const state =
    opening === 'classic'
      ? createInitialState({ tutorial: false, seed })
      : opening === 'unit'
        ? createInitialState({ tutorial: false, seed, start: 'unit' })
        : opening.startsWith('site:')
          ? site(opening.slice(5) as SiteId, seed)
          : null;
  if (!state) throw new Error(`no opening ${opening}`);
  const sim = new Simulation(state);
  return {
    sim: () => sim,
    step: (i) => {
      sim.tick();
      if (i % 60 === 0) sim.drainEffects();
    },
  };
}

const run = build();
const rows: { tick: number; all: string; parts: Record<string, string> }[] = [];
const t0 = Date.now();
for (let i = 0; i <= ticks; i++) {
  if (i >= from && (i - from) % every === 0) rows.push({ tick: i, ...fingerprint(run.sim().state) });
  if (i === stateAt && stateOut) {
    writeFileSync(stateOut, canon(JSON.parse(JSON.stringify(run.sim().state))));
    console.log(`wrote the state at tick ${i} to ${stateOut}`);
  }
  if (i < ticks) run.step(i);
}
writeFileSync(outPath, JSON.stringify({ side: 'typescript', opening, seed, ticks, every, rows }));
const s = run.sim().state;
console.log(`${opening} seed ${seed}: ${rows.length} fingerprints to tick ${ticks} in ${((Date.now() - t0) / 1000).toFixed(1)} s (${s.progress.shipmentsCompleted} shipments, cash ${Math.round(s.economy.cash)}); wrote ${outPath}`);
