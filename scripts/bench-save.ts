/**
 * A busy saved game for the desktop benchmark (scripts/desktop-bench.mjs): a
 * quick-start site run headless on autopilot with extra docks, forklifts,
 * storage and the sorter, so the yard is full of trucks and the floor of
 * forklifts and pallets when the benchmark loads it. With `conveyor` as the
 * fourth argument it also builds the sorting area and fits conveyors to two
 * docks, so loads ride the line when the save is opened (the world-shots
 * conveyor views). With `small` instead it buys nothing: a new career's small
 * unit at work (the memory check's small-site case).
 * Usage: tsx scripts/bench-save.ts <out.json> [simMinutes=150] [seed=20481] [conveyor|small]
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
const conveyor = argv[3] === 'conveyor';
const small = argv[3] === 'small';

const sim = new Simulation(createInitialState({ tutorial: false, seed }));
const cmd = createCommands(sim);
const s = () => sim.state;
if (!small) s().progress.level = Math.max(s().progress.level, 4);
const upgrades: UpgradeId[] = small ? [] : ['extraDock', 'extraDock', 'buyForklift', 'buyForklift', 'expandedStorage', 'automatedSorting', 'yardTractor', 'improvedYard'];
for (const u of upgrades) {
  s().economy.cash += 80000;
  cmd.purchaseUpgrade(u);
}
if (conveyor) {
  s().economy.cash += 80000;
  cmd.purchaseUpgrade('sortingArea');
  // the two docks nearest the sorting area, as a site opened with conveyors has them
  const docks = Object.values(s().docks).sort((a, b) => a.number - b.number);
  for (const d of docks.slice(-2)) {
    s().economy.cash += 20000;
    const r = cmd.fitConveyor(d.id);
    if (!r.ok) console.log(`conveyor at ${d.id}: ${r.message}`);
  }
}
const onBelt = () => Object.values(s().pallets).filter((p) => p.loc.kind === 'conveyor').length;
for (let i = 0; i < minutes * 60 * 30 || (conveyor && onBelt() < 5 && i < (minutes + 60) * 60 * 30); i++) {
  sim.tick();
  sim.drainEffects();
  for (const ev of s().events) {
    if (!ev.resolved && s().time - ev.createdAt > 6) cmd.resolveEvent(ev.id, ev.options[0]!.id);
  }
}
const trucks = Object.values(s().trucks).filter((t) => t.spawned).length;
writeFileSync(out, JSON.stringify(makeSaveFile(s(), { ...DEFAULT_SETTINGS })));
console.log(
  `bench save: day ${s().day}, ${trucks} trucks, ${onBelt()} loads on the conveyors, ${Object.keys(s().forklifts).length} forklifts, ${Object.keys(s().pallets).length} pallets, upgrades ${JSON.stringify(s().upgrades)} -> ${out}`,
);
