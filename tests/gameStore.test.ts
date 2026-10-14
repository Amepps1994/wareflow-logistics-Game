import assert from 'node:assert/strict';
import { test } from 'node:test';
import { useGameStore } from '../src/stores/gameStore';

test('a guided new game starts at 1x after a game at 8x', () => {
  const store = useGameStore.getState();
  store.setSpeed(8);
  store.newGame({ tutorial: true });
  assert.equal(useGameStore.getState().speed, 1);
  assert.equal(useGameStore.getState().network.speed, 1);
  // pausing and carrying on keeps the new game's pace, not the last game's
  useGameStore.getState().togglePause();
  useGameStore.getState().togglePause();
  assert.equal(useGameStore.getState().speed, 1);
});

test('a new game without the guide keeps the speed the last one ran at', () => {
  useGameStore.getState().setSpeed(4);
  useGameStore.getState().newGame({ tutorial: false });
  assert.equal(useGameStore.getState().speed, 4);
});

test('every new career gets its own seed unless one is given', () => {
  const seeds = new Set<number>();
  for (let i = 0; i < 8; i++) {
    useGameStore.getState().newGame({ tutorial: i % 2 === 0 });
    const seed = useGameStore.getState().sim.state.seed;
    assert.ok(Number.isInteger(seed) && seed >= 1 && seed <= 2147483646, `seed ${seed} fits the generator`);
    seeds.add(seed);
  }
  assert.ok(seeds.size > 1, 'careers no longer replay the same game');
  useGameStore.getState().newGame({ tutorial: false, seed: 20481 });
  assert.equal(useGameStore.getState().sim.state.seed, 20481, 'a given seed is kept, so tests and scripts stay deterministic');
});

test('only a practice run goes unsaved: every other new game and every load clears the flag', () => {
  const store = () => useGameStore.getState();
  store().newGame({ tutorial: true, practice: true });
  assert.equal(store().practice, true);
  store().newGame({ tutorial: true });
  assert.equal(store().practice, false, 'a real new game after a practice run saves again');
  store().newGame({ tutorial: true, practice: true });
  const st = store().sim.state;
  store().loadNetwork([st], st.siteId);
  assert.equal(store().practice, false, 'a loaded career saves again');
});

test('a career taken over by another tab pauses here, and the next game or load saves again', () => {
  const store = () => useGameStore.getState();
  store().newGame({ tutorial: false });
  store().setSpeed(4);
  store().markOpenElsewhere('opened');
  assert.equal(store().openElsewhere, 'opened');
  assert.equal(store().speed, 0, 'paused');
  assert.equal(store().resumeSpeed, 4);
  const st = store().sim.state;
  store().loadNetwork([st], st.siteId);
  assert.equal(store().openElsewhere, null);
  store().markOpenElsewhere('deleted');
  assert.equal(store().openElsewhere, 'deleted', 'the banner says what the other tab did');
  store().newGame({ tutorial: false });
  assert.equal(store().openElsewhere, null);
});
