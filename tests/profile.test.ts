import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { DEFAULT_TITLE, cleanText, firstName, initials, loadProfile, loadProfileSkipped, makeProfile, profileProblem, readProfile, storeProfile, storeProfileSkipped } from '../src/game/save/profile';
import { DEFAULT_SETTINGS, exportSave, loadGame, saveGame } from '../src/game/save/saveSystem';
import { SAVE } from '../src/game/config/balance';
import { useProfileStore } from '../src/stores/profileStore';

/** A Map-backed stand-in for the browser's localStorage. */
function withStorage(fn: (data: Map<string, string>) => void): void {
  const data = new Map<string, string>();
  const ls: Storage = {
    get length() {
      return data.size;
    },
    clear: () => data.clear(),
    getItem: (k) => data.get(k) ?? null,
    key: (i) => [...data.keys()][i] ?? null,
    removeItem: (k) => void data.delete(k),
    setItem: (k, v) => void data.set(k, String(v)),
  };
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = ls;
  try {
    fn(data);
  } finally {
    g.localStorage = before;
  }
}

test('initials come from the first and last word of the name', () => {
  assert.equal(initials('Andrew Epps'), 'AE');
  assert.equal(initials('andrew'), 'A');
  assert.equal(initials('  maría  josé garcía '), 'MG');
  assert.equal(initials('Ōkubo Ren'), 'ŌR');
  assert.equal(initials('👩🏽‍💻 Sam'), '👩🏽‍💻S', 'an emoji counts as one character');
  assert.equal(initials('   '), '');
  assert.equal(firstName({ name: 'Andrew Epps' }), 'Andrew');
});

test('names and titles are one tidy line of at most 32 characters', () => {
  assert.equal(cleanText('  Sam\tRivera\n ', 32), 'Sam Rivera');
  assert.equal(cleanText('Sam\u0000 Rivera', 32), 'Sam Rivera');
  assert.equal(cleanText('x'.repeat(50), 32).length, 32);
  assert.equal(cleanText(42, 32), '');
  assert.equal(profileProblem({ name: ' ' }), 'Enter your name.');
  assert.equal(profileProblem({ name: 'Sam' }), null);
});

test('a profile needs a name; the title and badge fall back to defaults', () => {
  assert.equal(makeProfile({ name: '  ', title: 'Boss', badge: 'blue' }), null);
  const p = makeProfile({ name: 'Sam Rivera', title: ' ', badge: 'teal' }, '2026-10-10T12:00:00.000Z')!;
  assert.deepEqual(p, { version: 1, name: 'Sam Rivera', title: DEFAULT_TITLE, badge: 'teal', createdAt: '2026-10-10T12:00:00.000Z' });
  assert.equal(makeProfile({ name: 'Sam', title: 'Shift lead', badge: 'gold' as never })!.badge, 'amber');
});

test('a stored profile is checked over when read back', () => {
  assert.equal(readProfile(null), null);
  assert.equal(readProfile('Sam'), null);
  assert.equal(readProfile({ title: 'Boss' }), null, 'no name');
  const p = readProfile({ name: 'Sam Rivera'.padEnd(60, '!'), title: 7, badge: 'violet' })!;
  assert.equal(p.name.length, 32);
  assert.equal(p.title, DEFAULT_TITLE);
  assert.equal(p.badge, 'violet');
});

test('the profile is kept on this computer apart from the save slots', () => {
  withStorage((data) => {
    assert.equal(loadProfile(), null, 'nothing stored yet');
    const p = makeProfile({ name: 'Sam Rivera', title: 'Site lead', badge: 'green' })!;
    assert.ok(storeProfile(p));
    assert.ok(data.has(SAVE.profileKey));
    assert.deepEqual(loadProfile(), p);

    // a career saves and loads as before, and an exported save never carries the profile
    const h = harness();
    assert.ok(saveGame(h.s, DEFAULT_SETTINGS, [], 1));
    assert.ok(loadGame(1));
    assert.ok(!exportSave(1)!.includes('Sam Rivera'));
    assert.deepEqual(loadProfile(), p, 'saving a game leaves the profile alone');

    data.set(SAVE.profileKey, '{not json');
    assert.equal(loadProfile(), null, 'a damaged profile reads as none, so the game asks for a new one');
  });
});

test('without storage the profile cannot be kept, and nothing throws', () => {
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = undefined;
  try {
    assert.equal(loadProfile(), null);
    assert.equal(storeProfile(makeProfile({ name: 'Sam', title: '', badge: 'amber' })!), false);
  } finally {
    g.localStorage = before;
  }
});

test('the profile store saves edits, keeps when the profile was made, and can be skipped', () => {
  withStorage(() => {
    const store = useProfileStore;
    store.setState({ profile: null, skipped: false });
    store.getState().skip();
    assert.equal(store.getState().skipped, true);
    assert.equal(store.getState().save({ name: '', title: '', badge: 'amber' }), false, 'an empty name is refused');
    assert.equal(store.getState().profile, null);

    assert.ok(store.getState().save({ name: 'Sam Rivera', title: '', badge: 'rose' }));
    const made = store.getState().profile!;
    assert.equal(store.getState().skipped, false);
    assert.equal(made.title, DEFAULT_TITLE);
    assert.deepEqual(loadProfile(), made);

    assert.ok(store.getState().save({ name: 'Sam R.', title: 'Regional Director', badge: 'blue' }));
    const edited = store.getState().profile!;
    assert.equal(edited.name, 'Sam R.');
    assert.equal(edited.title, 'Regional Director');
    assert.equal(edited.createdAt, made.createdAt);
    assert.deepEqual(loadProfile(), edited);
    store.setState({ profile: null, skipped: false });
  });
});

test('"Skip for now" is remembered on this computer, so the title screen does not ask again next launch', () => {
  withStorage((data) => {
    const store = useProfileStore;
    store.setState({ profile: null, skipped: false });
    assert.equal(loadProfileSkipped(), false, 'nothing decided yet');
    store.getState().skip();
    assert.equal(loadProfileSkipped(), true, 'what the next launch reads');
    assert.ok(data.has(`${SAVE.profileKey}.skipped`), 'kept apart from the profile and the save slots');
    assert.equal(loadProfile(), null, 'skipping stores no profile');
    // making a profile later clears it, so a profile that goes missing is asked for again
    assert.ok(store.getState().save({ name: 'Sam', title: '', badge: 'amber' }));
    assert.equal(loadProfileSkipped(), false);
    store.setState({ profile: null, skipped: false });
  });
  // without storage the choice lasts the session, and nothing throws
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = undefined;
  try {
    storeProfileSkipped(true);
    assert.equal(loadProfileSkipped(), false);
  } finally {
    g.localStorage = before;
  }
});
