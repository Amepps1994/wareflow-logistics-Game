import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { triggerEvent } from '../src/game/systems/eventSystem';
import {
  DEFAULT_SETTINGS,
  activeSaveSlot,
  checkSaveText,
  deleteSave,
  exportSave,
  importSave,
  latestSave,
  loadGame,
  makeSaveFile,
  restoreSave,
  saveFileName,
  saveGame,
  saveSlots,
  saveSummary,
  setActiveSaveSlot,
  withDeviceSettings,
} from '../src/game/save/saveSystem';
import { SAVE } from '../src/game/config/balance';

test('a save round-trips through JSON', () => {
  const h = harness();
  h.run(200, () => {
    for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption);
    return false;
  });
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, { ...DEFAULT_SETTINGS, volume: 0.3 })));
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.equal(res.state.time, h.s.time);
  assert.equal(res.state.economy.cash, h.s.economy.cash);
  assert.deepEqual(Object.keys(res.state.trucks).sort(), Object.keys(h.s.trucks).sort());
  assert.deepEqual(Object.keys(res.state.pallets).length, Object.keys(h.s.pallets).length);
  assert.equal(res.settings.volume, 0.3);
});

test('older saves are migrated forward and missing fields filled in', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  file.version = 1;
  for (const f of Object.values<Record<string, unknown>>(file.state.forklifts)) {
    delete f.parkedAt;
    delete f.idleSince;
  }
  delete file.state.lowStockAlerted;
  delete file.state.lastQueueAlert;
  const res = restoreSave(file)!;
  assert.ok(res, 'v1 save accepted');
  for (const f of Object.values(res.state.forklifts)) assert.ok('parkedAt' in f && 'idleSince' in f);
  assert.ok(Array.isArray(res.state.lowStockAlerted));
  assert.equal(res.state.schema, SAVE.version);
});

test('a decision saved before its paid option carried a price gets it back from the label', () => {
  const h = harness();
  const ev = triggerEvent(h.ctx(), 'dockFault')!;
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  const events = file.state.events as { id: string; options: Record<string, unknown>[] }[];
  for (const o of events.find((e) => e.id === ev.id)!.options) delete o.cost;
  const res = restoreSave(file)!;
  const saved = res.state.events.find((e) => e.id === ev.id)!;
  assert.equal(saved.options.find((o) => o.id === 'repair')?.cost, 800);
  assert.equal(saved.options.find((o) => o.id === 'schedule')?.cost, undefined);
});

test('saves from a newer version or with a broken state are refused', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  assert.equal(restoreSave({ ...file, version: SAVE.version + 1 }), null);
  assert.equal(restoreSave({ ...file, state: { nonsense: true } }), null);
  assert.equal(restoreSave('not a save'), null);
  assert.equal(restoreSave(null), null);
});

test('a version 4 save (before staff, the yard tractor and storage strategies) loads with a crew on duty', () => {
  const h = harness();
  h.run(30);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, unknown> & { state: Record<string, unknown> & { forklifts: Record<string, Record<string, unknown>> } };
  file.version = 4;
  for (const k of ['staff', 'staffing', 'yard', 'slotting']) delete file.state[k];
  for (const f of Object.values(file.state.forklifts)) delete f.driverId;
  const res = restoreSave(file)!;
  assert.ok(res, 'it loads');
  assert.equal(res.state.schema, SAVE.version);
  assert.equal(res.state.slotting.strategy, 'nearest');
  assert.equal(res.state.yard.tractor, null);
  assert.ok(Object.values(res.state.forklifts).every((f) => f.driverId && res.state.staff[f.driverId]?.status === 'working'));
});

/** A Map-backed stand-in for the browser's localStorage. */
function fakeStorage(): Storage & { data: Map<string, string> } {
  const data = new Map<string, string>();
  return {
    data,
    get length() {
      return data.size;
    },
    clear: () => data.clear(),
    getItem: (k: string) => data.get(k) ?? null,
    key: (i: number) => [...data.keys()][i] ?? null,
    removeItem: (k: string) => void data.delete(k),
    setItem: (k: string, v: string) => void data.set(k, String(v)),
  };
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

test('three save slots: slot 1 is the save from before slots, and each slot keeps its own career', () => {
  withStorage((ls) => {
    const a = harness({ seed: 1 });
    const b = harness({ seed: 2 });
    b.s.economy.cash = 12345;
    // a save written before slots existed shows up in slot 1
    ls.setItem(SAVE.key, JSON.stringify(makeSaveFile(a.s, DEFAULT_SETTINGS)));
    assert.equal(activeSaveSlot(), 1);
    assert.deepEqual(
      saveSlots().map((x) => x.used),
      [true, false, false],
    );
    assert.ok(saveGame(b.s, DEFAULT_SETTINGS, [], 2));
    assert.ok(ls.getItem(`${SAVE.key}.2`), 'slot 2 has its own key');
    assert.equal(loadGame(1)!.state.seed, 1, 'slot 1 untouched');
    assert.equal(loadGame(2)!.state.economy.cash, 12345);
    const slots = saveSlots();
    assert.deepEqual(
      slots.map((x) => x.summary?.slot ?? null),
      [1, 2, null],
    );
    // the active slot is where saves go by default
    setActiveSaveSlot(3);
    assert.ok(saveGame(a.s, DEFAULT_SETTINGS));
    assert.equal(saveSummary(3)!.slot, 3);
    setActiveSaveSlot(7);
    assert.equal(activeSaveSlot(), 3, 'no such slot');
    deleteSave(2);
    assert.deepEqual(
      saveSlots().map((x) => x.used),
      [true, false, true],
    );
  });
});

test('Continue picks the most recently saved career this version can load', () => {
  withStorage((ls) => {
    const h = harness();
    const at = (iso: string, version: number = SAVE.version) => JSON.stringify({ ...makeSaveFile(h.s, DEFAULT_SETTINGS), savedAt: iso, version });
    ls.setItem(SAVE.key, at('2026-10-01T10:00:00Z'));
    ls.setItem(`${SAVE.key}.2`, at('2026-10-03T10:00:00Z'));
    ls.setItem(`${SAVE.key}.3`, at('2026-10-05T10:00:00Z', SAVE.version + 1));
    assert.equal(latestSave()!.slot, 2, 'a save from a newer version is skipped');
  });
});

test('an unreadable save keeps its slot and goes to that slot’s backup when loaded', () => {
  withStorage((ls) => {
    ls.setItem(`${SAVE.key}.2`, '{ broken');
    const slot = saveSlots()[1]!;
    assert.equal(slot.used, true, 'a new game will not take the slot without asking');
    assert.equal(slot.summary, null);
    assert.equal(loadGame(2), null);
    assert.equal(ls.getItem(`${SAVE.key}.2.backup`), '{ broken');
    assert.equal(ls.getItem(SAVE.backupKey), null, 'slot 1’s backup untouched');
  });
});

test('loading a save keeps this computer’s display settings', () => {
  const saved = { ...DEFAULT_SETTINGS, volume: 0.2, graphics: 'high' as const, dayNight: true, frameCap: 0 as const, showFps: false, pauseInBackground: false, pauseForDecisions: false, autoUpdate: true };
  const current = { ...DEFAULT_SETTINGS, volume: 0.9, graphics: 'low' as const, dayNight: false, frameCap: 30 as const, showFps: true, pauseInBackground: true, pauseForDecisions: true, autoUpdate: false };
  const out = withDeviceSettings(saved, current);
  assert.equal(out.volume, 0.2, 'career settings come from the save');
  assert.equal(out.graphics, 'low');
  assert.equal(out.dayNight, false, 'day and night belongs to the computer');
  // a save from before day and night had no such setting: this computer's choice stands
  const old = { ...saved } as Partial<typeof saved>;
  delete old.dayNight;
  assert.equal(withDeviceSettings(old as typeof saved, DEFAULT_SETTINGS).dayNight, true);
  assert.equal(out.frameCap, 30);
  assert.equal(out.showFps, true);
  assert.equal(out.pauseInBackground, true);
  assert.equal(out.pauseForDecisions, true, 'pausing for decisions is a habit of whoever plays here, not of the career');
  assert.equal(out.autoUpdate, false, 'automatic updates belong to the computer');
});

test('a save exported to a file imports into another slot unchanged', () => {
  withStorage((ls) => {
    const a = harness({ seed: 3 });
    a.s.economy.cash = 54321;
    assert.ok(saveGame(a.s, DEFAULT_SETTINGS, [], 1));
    assert.equal(exportSave(2), null, 'nothing to export from an empty slot');
    const text = exportSave(1)!;
    assert.equal(text, ls.getItem(SAVE.key), 'the file is the save as stored');
    assert.match(saveFileName(1, saveSummary(1)), /^WareFlow slot 1, day 1\.json$/);
    const res = importSave(text, 3);
    assert.ok(res.ok && res.summary.day === 1 && res.summary.sites === 1);
    assert.equal(loadGame(3)!.state.economy.cash, 54321);
  });
});

test('an import that is not a usable save is refused and stores nothing', () => {
  withStorage((ls) => {
    const a = harness({ seed: 4 });
    const newer = JSON.stringify({ ...makeSaveFile(a.s, DEFAULT_SETTINGS), version: SAVE.version + 1 });
    const bad = [
      ['not json at all', /not a WareFlow save/],
      ['{"hello": "world"}', /not a WareFlow save/],
      [JSON.stringify({ version: SAVE.version, state: { time: 'soon' } }), /not a WareFlow save/],
      [newer, /newer version/],
    ] as const;
    for (const [text, why] of bad) {
      const check = checkSaveText(text);
      assert.ok(!check.ok && why.test(check.message), `${text.slice(0, 30)}: ${check.ok ? 'accepted' : check.message}`);
      assert.equal(importSave(text, 2).ok, false);
    }
    assert.equal(ls.data.size, 0, 'no slot was written');
  });
});
