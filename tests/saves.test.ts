import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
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
  for (const f of Object.values(file.state.forklifts) as Record<string, unknown>[]) {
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

test('saves from a newer version or with a broken state are refused', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  assert.equal(restoreSave({ ...file, version: SAVE.version + 1 }), null);
  assert.equal(restoreSave({ ...file, state: { nonsense: true } }), null);
  assert.equal(restoreSave('not a save'), null);
  assert.equal(restoreSave(null), null);
});

test('a version 4 save (before staff, the yard tractor and storage strategies) loads as version 5 with a crew on duty', () => {
  const h = harness();
  h.run(30);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, unknown> & { state: Record<string, unknown> & { forklifts: Record<string, Record<string, unknown>> } };
  file.version = 4;
  for (const k of ['staff', 'staffing', 'yard', 'slotting']) delete file.state[k];
  for (const f of Object.values(file.state.forklifts)) delete f.driverId;
  const res = restoreSave(file)!;
  assert.ok(res, 'it loads');
  assert.equal(res.state.schema, 5);
  assert.equal(res.state.slotting.strategy, 'nearest');
  assert.equal(res.state.yard.tractor, null);
  assert.ok(Object.values(res.state.forklifts).every((f) => f.driverId && res.state.staff[f.driverId]?.status === 'working'));
});
