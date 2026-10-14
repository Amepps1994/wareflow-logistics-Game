import { test } from 'node:test';
import assert from 'node:assert/strict';
import { DEFAULT_SETTINGS, UI_SCALE, sanitizeSettings, withDeviceSettings } from '../src/game/save/saveSystem';

test('valid settings pass through sanitizing unchanged', () => {
  const all = { ...DEFAULT_SETTINGS, labels: 'all' as const, cutaway: 'on' as const, sound: false, volume: 0.25, graphics: 'low' as const, frameCap: 30 as const, uiScale: 'large' as const, reducedMotion: true };
  assert.deepEqual(sanitizeSettings(JSON.parse(JSON.stringify(all))), all);
  assert.deepEqual(sanitizeSettings(DEFAULT_SETTINGS), DEFAULT_SETTINGS);
  assert.notEqual(sanitizeSettings(DEFAULT_SETTINGS), DEFAULT_SETTINGS, 'a fresh object, not the defaults themselves');
});

test('sanitizing drops unknown keys and falls back to the default for anything invalid', () => {
  const out = sanitizeSettings({ ...DEFAULT_SETTINGS, zoom: 1.25, graphics: 'extreme', uiScale: 'huge', labels: 7 });
  assert.equal('zoom' in out, false, 'an unknown key is dropped');
  assert.equal(out.graphics, 'high', 'a graphics tier that does not exist cannot stop the game from starting');
  assert.equal(out.uiScale, 'standard');
  assert.equal(out.labels, 'smart');
  assert.deepEqual(Object.keys(out).sort(), Object.keys(DEFAULT_SETTINGS).sort());
});

test('sanitizing clamps the volume and keeps booleans boolean', () => {
  assert.equal(sanitizeSettings({ volume: 7 }).volume, 1);
  assert.equal(sanitizeSettings({ volume: -2 }).volume, 0);
  assert.equal(sanitizeSettings({ volume: 0.3 }).volume, 0.3);
  assert.equal(sanitizeSettings({ volume: 'loud' }).volume, DEFAULT_SETTINGS.volume);
  assert.equal(sanitizeSettings({ volume: Number.NaN }).volume, DEFAULT_SETTINGS.volume);
  assert.equal(sanitizeSettings({ volume: Number.POSITIVE_INFINITY }).volume, DEFAULT_SETTINGS.volume);
  assert.equal(sanitizeSettings({ sound: 'yes' }).sound, DEFAULT_SETTINGS.sound);
  assert.equal(sanitizeSettings({ sound: 0 }).sound, DEFAULT_SETTINGS.sound);
  assert.equal(sanitizeSettings({ sound: false }).sound, false);
  assert.equal(sanitizeSettings({ dayReport: null }).dayReport, DEFAULT_SETTINGS.dayReport);
});

test('sanitizing anything that is not an object gives the defaults', () => {
  assert.deepEqual(sanitizeSettings(null), DEFAULT_SETTINGS);
  assert.deepEqual(sanitizeSettings('{}'), DEFAULT_SETTINGS);
  assert.deepEqual(sanitizeSettings(42), DEFAULT_SETTINGS);
  assert.deepEqual(sanitizeSettings({}), DEFAULT_SETTINGS);
});

test('the UI size is Standard by default and belongs to this computer', () => {
  assert.equal(DEFAULT_SETTINGS.uiScale, 'standard');
  const saved = { ...DEFAULT_SETTINGS, uiScale: 'large' as const };
  const current = { ...DEFAULT_SETTINGS, uiScale: 'compact' as const };
  assert.equal(withDeviceSettings(saved, current).uiScale, 'compact', 'loading a save keeps the size chosen on this computer');
  // a save from before the setting existed: this computer's choice stands
  const old = { ...saved } as Partial<typeof saved>;
  delete old.uiScale;
  assert.equal(withDeviceSettings(old as typeof saved, current).uiScale, 'compact');
});

test('sound, reduced motion and edge scrolling belong to this computer, not to the save', () => {
  const saved = { ...DEFAULT_SETTINGS, sound: true, volume: 0.5, ambience: true, reducedMotion: false, edgePan: false, labels: 'off' as const };
  const current = { ...DEFAULT_SETTINGS, sound: false, volume: 0.1, ambience: false, reducedMotion: true, edgePan: true, labels: 'smart' as const };
  const out = withDeviceSettings(saved, current);
  assert.deepEqual(
    { sound: out.sound, volume: out.volume, ambience: out.ambience, reducedMotion: out.reducedMotion, edgePan: out.edgePan },
    { sound: false, volume: 0.1, ambience: false, reducedMotion: true, edgePan: true },
    'loading a save neither unmutes the game nor turns animations back on',
  );
  assert.equal(out.labels, 'off', 'labels still come with the career');
});

test('UI sizes: Standard is 1, Compact a little smaller, Large a little bigger', () => {
  assert.deepEqual(UI_SCALE, { compact: 0.9, standard: 1, large: 1.15 });
  assert.ok(UI_SCALE.compact < UI_SCALE.standard && UI_SCALE.standard < UI_SCALE.large);
});
