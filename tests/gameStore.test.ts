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
