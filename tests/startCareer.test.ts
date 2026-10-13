import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { DEFAULT_SETTINGS, activeSaveSlot, loadGame, makeSaveFile, saveNetwork, saveSlots, setActiveSaveSlot } from '../src/game/save/saveSystem';
import { SAVE } from '../src/game/config/balance';
import { useGameStore } from '../src/stores/gameStore';
import { useUiStore } from '../src/stores/uiStore';
import { slotForNewCareer, startCareer } from '../src/components/hud/startCareer';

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
    setActiveSaveSlot(1);
  }
}

test('Start over after bankruptcy takes a free slot and leaves the bankrupt career’s last save alone', () => {
  withStorage((data) => {
    const bankrupt = harness({ seed: 11 });
    bankrupt.s.economy.cash = -14990;
    data.set(SAVE.key, JSON.stringify(makeSaveFile(bankrupt.s, DEFAULT_SETTINGS)));
    data.set(`${SAVE.key}.2`, JSON.stringify(makeSaveFile(harness({ seed: 77 }).s, DEFAULT_SETTINGS)));
    const lastPlayable = data.get(SAVE.key);
    setActiveSaveSlot(1); // the career that just went bankrupt
    const ui = useUiStore.getState();
    ui.trackShipment('SHP-1');
    ui.setRightTab('staff');

    assert.equal(slotForNewCareer(), 3, 'the first empty slot, like New game on the title screen');
    startCareer(false, 3);
    const g = useGameStore.getState();
    assert.equal(activeSaveSlot(), 3);
    assert.equal(g.started, true);
    assert.equal(g.sim.state.time, 0);
    assert.equal(g.sim.state.tutorial.active, false);
    // nothing from the last game carries over
    assert.equal(useUiStore.getState().trackedShipment, null);
    assert.equal(useUiStore.getState().rightTab, 'overview');
    assert.equal(useUiStore.getState().camera?.kind, 'reset');
    // what the autosave does next goes to the new slot
    assert.ok(saveNetwork(g.network, useUiStore.getState().settings));
    assert.equal(data.get(SAVE.key), lastPlayable, 'the bankrupt career can still be loaded from the main menu');
    assert.equal(loadGame(3)!.state.seed, g.sim.state.seed);
    assert.deepEqual(
      saveSlots().map((x) => x.used),
      [true, true, true],
    );
    // every slot holds a career now: a new one has to ask which to replace
    assert.equal(slotForNewCareer(), null);
    // the guided shift tracks the arriving truck's shipment from the start
    startCareer(true, 3);
    assert.equal(useUiStore.getState().trackedShipment, 'SHP-78466');
    assert.equal(useGameStore.getState().sim.state.tutorial.active, true);
  });
  // without storage nothing can be kept anyway, so slot 1 does without asking
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = undefined;
  try {
    assert.equal(slotForNewCareer(), 1);
  } finally {
    g.localStorage = before;
  }
});
