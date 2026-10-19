// Saves players already have must keep loading, and nothing the game does to one slot may cost
// another slot, the settings or the profile: a released version's real save, a full disk, a save
// from a newer version, and the desktop app writing each save to disk at once.
import { test } from 'node:test';
import { checkInvariants } from './invariants';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import { gunzipSync } from 'node:zlib';
import { harness } from './harness';
import {
  DEFAULT_SETTINGS,
  checkSaveText,
  deleteSave,
  importSave,
  latestSave,
  loadGame,
  makeSaveFile,
  restoreSave,
  saveGame,
  saveSlots,
  setActiveSaveSlot,
  storeSettings,
} from '../src/game/save/saveSystem';
import { SAVE, TICK } from '../src/game/config/balance';
import { Network } from '../src/game/simulation/Network';

/** A Map-backed localStorage that can be told to refuse writes, as a full disk or quota does. */
function fakeStorage() {
  const data = new Map<string, string>();
  let full = false;
  const ls = {
    data,
    fill: (on: boolean) => (full = on),
    get length() {
      return data.size;
    },
    clear: () => data.clear(),
    getItem: (k: string) => data.get(k) ?? null,
    key: (i: number) => [...data.keys()][i] ?? null,
    removeItem: (k: string) => void data.delete(k),
    setItem: (k: string, v: string) => {
      // the probe storage() writes is tiny and still fits, as on a full disk
      if (full && !k.startsWith('__wareflow_probe')) throw new DOMException('The quota has been exceeded.', 'QuotaExceededError');
      data.set(k, String(v));
    },
  };
  return ls;
}

function withStorage(fn: (ls: ReturnType<typeof fakeStorage>) => void): void {
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  const ls = fakeStorage();
  g.localStorage = ls;
  try {
    fn(ls);
  } finally {
    g.localStorage = before;
    setActiveSaveSlot(1);
  }
}

/** The desktop app's bridge, counting how often the page asks it to write localStorage to disk. */
function withDesktop(fn: (flushes: () => number) => void): void {
  const g = globalThis as { wareflowDesktop?: unknown };
  let n = 0;
  g.wareflowDesktop = { flushStorage: () => n++ };
  try {
    fn(() => n);
  } finally {
    delete g.wareflowDesktop;
  }
}

// made by scripts/save-fixture.ts from the v1.4.0 release's own code (tag v1.4.0, 727454b): Southfield and
// Riverside, game day 6, as players of 1.4.0 have it in localStorage
const V140 = gunzipSync(readFileSync(new URL('./fixtures/saves/v1.4.0-two-sites.json.gz', import.meta.url))).toString('utf8');

test('a two-site career saved by WareFlow 1.4.0 loads with both sites, its money and its settings, and plays on', () => {
  const raw = JSON.parse(V140);
  assert.equal(raw.version, 7, 'the fixture is the save format 1.4.0 writes');
  const check = checkSaveText(V140);
  assert.ok(check.ok && check.summary.sites === 2 && check.summary.day === 6, JSON.stringify(check));
  const res = restoreSave(raw)!;
  assert.ok(res, '1.4.0 save refused');
  assert.equal(res.state.siteId, 'southfield');
  assert.deepEqual(res.others.map((s) => s.siteId), ['riverside']);
  assert.equal(res.state.economy.cash, raw.state.economy.cash, 'the cash is as saved');
  assert.equal(res.state.progress.level, raw.state.progress.level);
  assert.equal(Object.keys(res.state.pallets).length, Object.keys(raw.state.pallets).length, 'no pallet lost');
  assert.equal(Object.keys(res.others[0]!.staff).length, Object.keys(raw.others[0].staff).length, 'the second site keeps its crew');
  assert.equal(res.settings.volume, 0.35);
  assert.equal(res.settings.labels, 'all');
  const net = new Network([res.state, ...res.others], res.selectedSite);
  for (let i = 0; i < Math.round(600 / TICK); i++) net.tick();
  for (const s of net.states) assert.ok(Number.isFinite(s.economy.cash) && s.time > raw.state.time, `${s.siteId} plays on`);
  // and stored, it is the slot's career: a Continue picks it up
  withStorage((ls) => {
    ls.setItem(SAVE.key, V140);
    assert.equal(loadGame(1)?.others.length, 1);
    assert.equal(latestSave()?.slot, 1);
  });
});

// made the same way from the v1.9.0 and v1.10.0 releases' own code (main b43eedd and 5aea9f1): Southfield and
// Riverside, game day 6
const RECENT = {
  '1.9.0': gunzipSync(readFileSync(new URL('./fixtures/saves/v1.9.0-two-sites.json.gz', import.meta.url))).toString('utf8'),
  '1.10.0': gunzipSync(readFileSync(new URL('./fixtures/saves/v1.10.0-two-sites.json.gz', import.meta.url))).toString('utf8'),
};

for (const [version, text] of Object.entries(RECENT)) test(`a two-site career saved by WareFlow ${version} loads unchanged and plays on without breaking a rule`, () => {
  const raw = JSON.parse(text);
  assert.equal(raw.version, 10, `the fixture is the save format ${version} writes`);
  const res = restoreSave(raw)!;
  assert.ok(res, `${version} save refused`);
  assert.deepEqual([res.state.siteId, ...res.others.map((s) => s.siteId)], ['southfield', 'riverside']);
  assert.equal(res.state.economy.cash, raw.state.economy.cash, 'the cash is as saved');
  for (const [st, saved] of [[res.state, raw.state], [res.others[0]!, raw.others[0]]] as const) {
    assert.equal(Object.keys(st.pallets).length, Object.keys(saved.pallets).length, `${st.siteId}: no pallet lost`);
    for (const f of Object.values(st.forklifts)) {
      const was = saved.forklifts[f.id];
      assert.ok(was && was.x === f.x && was.z === f.z, `${st.siteId} ${f.id} stands where it was saved`);
    }
  }
  const net = new Network([res.state, ...res.others], res.selectedSite);
  for (let i = 0; i < Math.round(900 / TICK); i++) {
    net.tick();
    if (i % 300 === 0) for (const s of net.states) assert.deepEqual(checkInvariants(s), [], `${s.siteId} at ${s.time.toFixed(0)} s`);
  }
  for (const s of net.states) assert.ok(s.time > raw.state.time && Number.isFinite(s.economy.cash), `${s.siteId} plays on`);
});

test('in the desktop app each save, import and delete is written to disk at once; a refused write asks nothing', () => {
  withDesktop((flushes) =>
    withStorage((ls) => {
      const h = harness({ seed: 8 });
      assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 1));
      assert.equal(flushes(), 1, 'the autosave reaches the disk before a hard stop can lose it');
      assert.ok(importSave(ls.getItem(SAVE.key)!, 2).ok);
      assert.equal(flushes(), 2);
      deleteSave(2);
      assert.equal(flushes(), 3);
      ls.fill(true);
      assert.equal(saveGame(h.s, DEFAULT_SETTINGS, [], 1), false);
      assert.equal(flushes(), 3, 'nothing new to write');
    }),
  );
  // a browser has no bridge: saving works the same, and nothing throws
  withStorage(() => assert.ok(saveGame(harness().s, DEFAULT_SETTINGS, [], 1)));
});

test('a full disk refuses the save and keeps the one before it, in that slot and the others', () => {
  withStorage((ls) => {
    const a = harness({ seed: 3 });
    a.s.economy.cash = 41_000;
    assert.ok(saveGame(a.s, DEFAULT_SETTINGS, [], 1));
    assert.ok(saveGame(a.s, DEFAULT_SETTINGS, [], 2));
    const before = new Map(ls.data);
    ls.fill(true);
    a.s.economy.cash = 99_999;
    assert.equal(saveGame(a.s, DEFAULT_SETTINGS, [], 1), false, 'the autosave says it did not save');
    const imported = importSave(ls.getItem(SAVE.key)!, 3);
    assert.ok(!imported.ok && /no room/i.test(imported.message), JSON.stringify(imported));
    assert.deepEqual([...ls.data.entries()].filter(([k]) => !k.endsWith('.owner')), [...before.entries()].filter(([k]) => !k.endsWith('.owner')), 'every career as it was');
    ls.fill(false);
    assert.equal(loadGame(1)!.state.economy.cash, 41_000, 'the last good save loads');
  });
});

test('a save from a newer version stays exactly as it is, kept from Continue, and other slots still save', () => {
  withStorage((ls) => {
    const h = harness({ seed: 9 });
    const newer = JSON.stringify({ ...makeSaveFile(h.s, DEFAULT_SETTINGS), version: SAVE.version + 1, savedAt: '2030-01-01T00:00:00Z' });
    ls.setItem(`${SAVE.key}.2`, newer);
    assert.equal(loadGame(2), null, 'this version cannot play it');
    assert.equal(ls.getItem(`${SAVE.key}.2`), newer, 'the slot still holds it, unchanged');
    assert.equal(ls.getItem(`${SAVE.key}.2.backup`), newer, 'and a copy went to its backup');
    const slot = saveSlots()[1]!;
    assert.ok(slot.used && slot.summary?.version === SAVE.version + 1, 'the title screen says it was saved by a newer version');
    assert.equal(latestSave(), null, 'Continue does not offer it');
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 1));
    assert.equal(latestSave()?.slot, 1);
    assert.equal(ls.getItem(`${SAVE.key}.2`), newer);
  });
});

test('deleting or replacing a career leaves the settings, the profile and the other careers alone', () => {
  withStorage((ls) => {
    const h = harness({ seed: 10 });
    storeSettings({ ...DEFAULT_SETTINGS, volume: 0.2, graphics: 'low' });
    ls.setItem(SAVE.profileKey, JSON.stringify({ name: 'Sam Reyes' }));
    for (const slot of [1, 2, 3]) assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], slot));
    const keep = () => [ls.getItem(SAVE.settingsKey), ls.getItem(SAVE.profileKey), ls.getItem(`${SAVE.key}.3`)];
    const before = keep();
    deleteSave(1);
    assert.ok(importSave(ls.getItem(`${SAVE.key}.3`)!, 2).ok);
    assert.deepEqual(keep(), before);
    assert.equal(ls.getItem(SAVE.key), null);
  });
});
