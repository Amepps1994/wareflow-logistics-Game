import { test } from 'node:test';
import assert from 'node:assert/strict';
import { SHORTCUTS, boundKey, keyAllowed, resolveShortcut, sanitizeKeybinds, shortcutLetters, usedBy } from '../src/game/config/keys';
import { sanitizeSettings, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';

test('the defaults resolve to themselves and the fixed keys cannot be taken', () => {
  for (const s of SHORTCUTS) assert.equal(resolveShortcut(s.key, {}), s.key);
  assert.equal(resolveShortcut('x', {}), 'x');
  for (const k of [' ', '1', '4', 'w', 'a', 's', 'd', 'q', 'e', '+', '-', '[', ']', '`', '?', 'Escape', 'Tab']) assert.equal(keyAllowed(k), false, k);
  for (const k of ['x', 'j', 'k', '5', '9', ';', ',', '.']) assert.equal(keyAllowed(k), true, k);
});

test('a shortcut moved to another key arrives as its default character, and its old key is inert', () => {
  const kb = { goals: 'j', help: 'k' };
  assert.equal(boundKey('goals', kb), 'j');
  assert.equal(boundKey('focus', kb), 'f');
  assert.equal(resolveShortcut('j', kb), 'g', 'J opens the goals');
  assert.equal(resolveShortcut('g', kb), '', 'G does nothing now');
  assert.equal(resolveShortcut('k', kb), 'h');
  assert.equal(resolveShortcut('f', kb), 'f', 'the rest are as they were');
  assert.equal(resolveShortcut('x', kb), 'x');
  assert.equal(usedBy('j', kb), 'goals');
  assert.equal(usedBy('g', kb), null);
  assert.equal(usedBy('F', kb), 'focus');
  // the goals moved onto the key the labels shortcut had: L now opens the goals and the labels have no key
  const swap = { goals: 'l' };
  assert.equal(resolveShortcut('l', swap), 'g');
  assert.equal(resolveShortcut('g', swap), '');
  assert.ok(shortcutLetters(kb).has('j') && shortcutLetters(kb).has('k') && !shortcutLetters(kb).has('g'));
  assert.ok(!shortcutLetters({}).has('/'), 'only letters count for the pan keys');
});

test('bindings from storage are made safe: known actions, allowed characters, one action per key', () => {
  assert.deepEqual(sanitizeKeybinds(null), {});
  assert.deepEqual(sanitizeKeybinds({ goals: 'J', help: ' ', focus: 'F', bogus: 'x', reset: 'j' }), { goals: 'j' });
  assert.deepEqual(sanitizeKeybinds({ goals: 'g' }), {}, 'a default is not a binding');
  const settings = sanitizeSettings({ ...DEFAULT_SETTINGS, keybinds: { goals: 'j', help: 7 }, vestPalette: 'distinct' });
  assert.deepEqual(settings.keybinds, { goals: 'j' });
  assert.equal(settings.vestPalette, 'distinct');
  assert.equal(sanitizeSettings({ ...DEFAULT_SETTINGS, vestPalette: 'neon' }).vestPalette, 'standard');
});
