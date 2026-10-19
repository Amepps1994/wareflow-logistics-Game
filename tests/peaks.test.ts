/**
 * A grown site's evening peak, from a saved career: the fast part of the multi-day regression suite
 * (scripts/peaks.ts, `npm run sim:peaks`), which plays whole careers for several game days. The fixture is the
 * career check's player's own Southfield (seed 1, grown from the van unit to a warehouse with 7 forklifts and 9
 * clients) at 14:00 on day 4, made with 1.11.0's code by `npm run sim:peaks -- save grow 1 4 14 <file>`.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import { Network } from '../src/game/simulation/Network';
import { restoreSave, makeSaveFile, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { hourOf } from '../src/utils/format';
import { Meter, digest, firstDiff } from '../scripts/lib/peakMeter';

const TEXT = gunzipSync(readFileSync(new URL('./fixtures/saves/v1.11.0-grow-day4.json.gz', import.meta.url))).toString('utf8');

function load(text = TEXT): Network {
  const res = restoreSave(JSON.parse(text));
  assert.ok(res, 'the fixture loads');
  return new Network([res.state, ...res.others], res.selectedSite);
}

/** Tick until the site clock reaches `hour` (each event left to its default, as a player away from the screen). */
function playTo(net: Network, hour: number, m?: Meter): void {
  const s = () => net.active.state;
  for (let i = 0; hourOf(s().time) < hour && s().day === 4; i++) {
    net.tick();
    if (i % 60 === 0) net.drainEffects();
    for (const ev of s().events) if (!ev.resolved) ev.expiresAt = s().time;
    if (m && i % 30 === 0) m.second(net.active, [net.active]);
  }
}

test("a grown site's evening peak (day 4, 14:00 to 22:00): no broken rule, no job that could start left waiting half an hour, no truck kept at a door", () => {
  const net = load();
  const m = new Meter();
  const docked = Object.values(net.active.state.trucks).filter((t) => t.assignedDock).map((t) => t.id);
  playTo(net, 22, m);
  assert.equal(m.invariantCount, 0, m.invariants.join('\n'));
  assert.equal(m.orphanCount, 0, m.orphanExamples.join('\n'));
  assert.equal(m.economyCount, 0, m.economyExamples.join('\n'));
  // the 1.10.0 regression: a docked truck's own loads held behind errands for later orders, so it stood at its door
  assert.equal(m.ownDoorStarved30, 0, m.starvedExamples.join('\n'));
  assert.equal(m.starved30, 0, m.starvedExamples.join('\n'));
  assert.ok(m.ownDoorWait.length > 20, `docked trucks' own jobs started: ${m.ownDoorWait.length}`);
  assert.equal(m.over3h, 0, 'no truck stood at a door for three game hours');
  const s = net.active.state;
  for (const id of docked) assert.ok(!s.trucks[id] || !s.trucks[id].assignedDock || s.trucks[id].status === 'leaving', `${id}, at a door at 14:00, has finished by 22:00`);
  assert.ok(s.metrics.completedToday > 20, `shipments finished today: ${s.metrics.completedToday}`);
});

test('saved and loaded in the middle of that peak (18:00), the game runs on exactly as the unbroken one does', () => {
  const net = load();
  playTo(net, 18);
  const save = JSON.stringify(makeSaveFile(net.active.state, DEFAULT_SETTINGS, []));
  const twin = load(save);
  playTo(net, 20);
  playTo(twin, 20);
  // compared as a load reads them back (a load drops ids of pallets already gone with their trucks)
  const a = digest(net);
  const b = digest(twin);
  assert.ok(a === b, `the loaded copy ran differently: ${firstDiff(JSON.parse(a), JSON.parse(b))}`);
});
