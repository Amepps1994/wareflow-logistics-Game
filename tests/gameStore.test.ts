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
