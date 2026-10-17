/**
 * Makes a save file the way a released version stores it, for tests/fixtures/saves/: a career of
 * two sites (Southfield, then Riverside opened), played headlessly for some game hours with every
 * decision taken at its default. Run it against that release's own code, so the file is what
 * players of that version have, not what today's code writes:
 *
 *   git archive v1.4.0 src package.json | tar -x -C .cache/v1.4.0
 *   npx tsx scripts/save-fixture.ts .cache/v1.4.0 save.json 12
 *   node -e "fs.writeFileSync('tests/fixtures/saves/v1.4.0-two-sites.json.gz', zlib.gzipSync(fs.readFileSync('save.json'), { level: 9 }))"
 *
 * (.cache/ is ignored by Git and sits inside the repository, so the release's code finds this
 * checkout's node_modules.)
 */
import { writeFileSync } from 'node:fs';
import path from 'node:path';
import { pathToFileURL } from 'node:url';
import type * as InitialState from '../src/game/simulation/createInitialState';
import type * as NetworkModule from '../src/game/simulation/Network';
import type * as Commands from '../src/game/simulation/commands';
import type * as SaveSystem from '../src/game/save/saveSystem';
import type * as Balance from '../src/game/config/balance';

const [tree, out, hoursArg] = process.argv.slice(2);
if (!tree || !out) {
  console.error('npx tsx scripts/save-fixture.ts <release source folder> <out.json> [game hours, default 12]');
  process.exit(2);
}
const load = async <T>(rel: string): Promise<T> => (await import(pathToFileURL(path.resolve(tree, rel)).href)) as T;
// typed as today's modules: the release's own are loaded from its folder
const { createInitialState } = await load<typeof InitialState>('src/game/simulation/createInitialState.ts');
const { Network } = await load<typeof NetworkModule>('src/game/simulation/Network.ts');
const { createCommands } = await load<typeof Commands>('src/game/simulation/commands/index.ts');
const { makeSaveFile, DEFAULT_SETTINGS } = await load<typeof SaveSystem>('src/game/save/saveSystem.ts');
const { TICK } = await load<typeof Balance>('src/game/config/balance.ts');

const net = new Network([createInitialState({ tutorial: false, seed: 20481 })]);
let opened = false;
for (let i = 0; i < Math.round((Number(hoursArg ?? 12) * 3600) / TICK); i++) {
  net.tick();
  if (i % 300 !== 0) continue;
  const sim = net.active;
  for (const ev of sim.state.events) if (!ev.resolved) createCommands(sim).resolveEvent(ev.id, ev.defaultOption);
  sim.drainEffects();
  if (!opened) {
    // straight to the second site: the level and the money it needs
    const s = sim.state;
    s.progress.level = Math.max(s.progress.level, 2);
    s.economy.cash = Math.max(s.economy.cash, 60_000);
    opened = net.openSite('riverside').ok;
  }
}
const active = net.active.state;
const file = makeSaveFile(active, { ...DEFAULT_SETTINGS, volume: 0.35, labels: 'all' }, net.states.filter((s) => s !== active));
file.savedAt = '2026-10-15T12:00:00.000Z';
const text = JSON.stringify(file);
writeFileSync(out, text);
console.log(`${1 + file.others.length} sites, day ${active.day}, cash ${Math.round(active.economy.cash)}, save version ${file.version}, ${(text.length / 1024).toFixed(0)} KB`);
