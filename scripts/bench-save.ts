/**
 * A busy saved game for the desktop benchmark (scripts/desktop-bench.mjs): a
 * quick-start site run headless on autopilot with extra docks, forklifts,
 * storage and the sorter, so the yard is full of trucks and the floor of
 * forklifts and pallets when the benchmark loads it.
 * Usage: tsx scripts/bench-save.ts <out.json> [simMinutes=150] [seed=20481]
 */
import { writeFileSync } from 'node:fs';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import { DEFAULT_SETTINGS, makeSaveFile } from '../src/game/save/saveSystem';
import type { UpgradeId } from '../src/types/game';

const argv = process.argv.slice(2);
const out = argv[0];
if (!out) throw new Error('usage: tsx scripts/bench-save.ts <out.json> [simMinutes] [seed]');
const minutes = Number(argv[1] ?? 150);
const seed = Number(argv[2] ?? 20481);

const sim = new Simulation(createInitialState({ tutorial: false, seed }));
const cmd = createCommands(sim);
const s = () => sim.state;
s().progress.level = Math.max(s().progress.level, 4);
const upgrades: UpgradeId[] = ['extraDock', 'extraDock', 'buyForklift', 'buyForklift', 'expandedStorage', 'automatedSorting', 'yardTractor', 'improvedYard'];
for (const u of upgrades) {
  s().economy.cash += 80000;
  cmd.purchaseUpgrade(u);
}
for (let i = 0; i < minutes * 60 * 30; i++) {
  sim.tick();
  sim.drainEffects();
  for (const ev of s().events) {
    if (!ev.resolved && s().time - ev.createdAt > 6) cmd.resolveEvent(ev.id, ev.options[0]!.id);
  }
}
const trucks = Object.values(s().trucks).filter((t) => t.spawned).length;
writeFileSync(out, JSON.stringify(makeSaveFile(s(), { ...DEFAULT_SETTINGS })));
console.log(
  `bench save: day ${s().day}, ${trucks} trucks, ${Object.keys(s().forklifts).length} forklifts, ${Object.keys(s().pallets).length} pallets, upgrades ${JSON.stringify(s().upgrades)} -> ${out}`,
);
