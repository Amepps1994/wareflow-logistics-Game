import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { DEFAULT_SETTINGS, activeSaveSlot, claimSlot, latestSave, loadGame, makeSaveFile, saveNetwork, saveSlots, setActiveSaveSlot, setPlayingSlot, slotClaimElsewhere, slotOwnerKey, slotsOpenElsewhere, slotTakenElsewhere } from '../src/game/save/saveSystem';
import { SAVE, TICK } from '../src/game/config/balance';
import { useGameStore } from '../src/stores/gameStore';
import { useUiStore } from '../src/stores/uiStore';
import { backToCareer, resumeCareer, slotForNewCareer, startCareer, startFromTitle } from '../src/components/hud/startCareer';
import { noticeSlotClaim, playingSlot, saveNow } from '../src/hooks/useAutosave';
import type * as SaveSystem from '../src/game/save/saveSystem';

/** A second tab on the same storage: its own copy of the save system, with its own mark on the slots it claims. */
const otherTab = (await import(new URL('../src/game/save/saveSystem.ts?tab=other', import.meta.url).href)) as typeof SaveSystem;

/** A Map-backed stand-in for the browser's localStorage. */
function memoryStorage(data: Map<string, string>): Storage {
  return {
    get length() {
      return data.size;
    },
    clear: () => data.clear(),
    getItem: (k) => data.get(k) ?? null,
    key: (i) => [...data.keys()][i] ?? null,
    removeItem: (k) => void data.delete(k),
    setItem: (k, v) => void data.set(k, String(v)),
  };
}

/** Run `fn` with a fresh stand-in as localStorage. */
function withStorage(fn: (data: Map<string, string>) => void): void {
  const data = new Map<string, string>();
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = memoryStorage(data);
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
    ui.openTab('staff');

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
    assert.equal(useUiStore.getState().pageOpen, false, 'the new game starts on a clean screen');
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

/** A career saved in `slot` at `iso`, as an earlier session left it. */
function storeCareer(data: Map<string, string>, slot: number, seed: number, iso: string): void {
  const h = harness({ seed });
  h.run(30);
  data.set(slot === 1 ? SAVE.key : `${SAVE.key}.${slot}`, JSON.stringify({ ...makeSaveFile(h.s, DEFAULT_SETTINGS), savedAt: iso }));
}

test('Replay the guided shift is a practice run: no slot, nothing saved, Continue and Back to my career lead to the career', () => {
  withStorage((data) => {
    // every slot holds a career; the one in slot 2 is being played
    storeCareer(data, 1, 31, '2026-10-01T10:00:00Z');
    storeCareer(data, 2, 32, '2026-10-02T10:00:00Z');
    storeCareer(data, 3, 33, '2026-10-03T10:00:00Z');
    assert.ok(resumeCareer(2));
    assert.ok(saveNow(), 'the career saves');
    const career = data.get(`${SAVE.key}.2`);
    assert.equal(latestSave()!.slot, 2);
    // account menu > Replay the guided shift (the career was just saved), then New game on the title screen
    useUiStore.getState().setTitleHint('replay');
    useGameStore.getState().setStarted(false);
    assert.equal(startFromTitle(true, true), true, 'it starts without asking which career to replace');
    const g = useGameStore.getState();
    assert.equal(g.practice, true);
    assert.equal(g.started, true);
    assert.equal(g.sim.state.tutorial.active, true);
    assert.equal(useUiStore.getState().titleHint, null);
    assert.equal(useUiStore.getState().trackedShipment, 'SHP-78466');
    assert.equal(activeSaveSlot(), 2, 'the career keeps the active slot');
    // play it a while: the autosave, closing the tab and Save and quit all write nothing
    for (let i = 0; i < Math.round(20 / TICK); i++) g.sim.tick();
    assert.equal(saveNow(), false);
    assert.equal(data.get(`${SAVE.key}.2`), career, 'the career is untouched');
    assert.deepEqual(
      saveSlots().map((x) => x.summary?.slot),
      [1, 2, 3],
    );
    assert.equal(latestSave()!.slot, 2, 'Continue still resumes the career');
    // a practice run never claims the slot, so it does not react when another tab does
    data.set(slotOwnerKey(2), 'another-tab');
    noticeSlotClaim(slotOwnerKey(2));
    assert.equal(useGameStore.getState().openElsewhere, null);
    data.delete(slotOwnerKey(2));
    // account menu > Back to my career
    backToCareer();
    const back = useGameStore.getState();
    assert.equal(back.practice, false);
    assert.equal(back.sim.state.seed, 32, 'the career from slot 2 is back');
    assert.equal(back.sim.state.tutorial.active, false);
    assert.ok(saveNow(), 'and it saves again');
    assert.equal(loadGame(2)!.state.seed, 32);
  });
});

test('Back to my career finds the career paused, or at the speed it ran, as the player left it for the practice run', () => {
  withStorage((data) => {
    storeCareer(data, 1, 61, '2026-10-01T10:00:00Z');
    for (const [speed, resume] of [
      [0, 4],
      [8, 8],
    ] as const) {
      assert.ok(resumeCareer(1));
      const g = useGameStore.getState();
      g.setSpeed(resume);
      g.setSpeed(speed);
      // account menu > Replay the guided shift, then New game: the guided shift runs at 1x
      useUiStore.getState().setTitleHint('replay');
      g.setStarted(false);
      assert.ok(startFromTitle(true, true));
      assert.equal(useGameStore.getState().practice, true);
      assert.equal(useGameStore.getState().speed, 1);
      useGameStore.getState().setSpeed(2);
      backToCareer();
      const back = useGameStore.getState();
      assert.equal(back.practice, false);
      assert.equal(back.speed, speed, speed ? 'running at the speed it had' : 'still paused');
      assert.equal(back.network.speed, speed);
      // and Play carries on at the speed it ran before the pause
      if (speed === 0) back.togglePause();
      assert.equal(useGameStore.getState().speed, resume);
    }
    // Continue on the main menu loads a career at 1x, as before
    useGameStore.getState().setStarted(false);
    assert.ok(resumeCareer(1));
    assert.equal(useGameStore.getState().speed, 1);
  });
});

test('New game is a practice run only after Replay the guided shift, and only where something can be saved', () => {
  withStorage((data) => {
    storeCareer(data, 1, 41, '2026-10-01T10:00:00Z');
    // Quick start under the replay note is a real career
    assert.equal(startFromTitle(false, true), true);
    assert.equal(useGameStore.getState().practice, false);
    assert.equal(activeSaveSlot(), 2);
    // New game without the note is a real career, and with every slot used it asks which to replace
    storeCareer(data, 3, 43, '2026-10-03T10:00:00Z');
    assert.ok(saveNow());
    assert.equal(startFromTitle(true, false), false);
    assert.equal(startFromTitle(false, true), false);
  });
  // no storage: there is no career to go back to, so New game under the note is an ordinary (unsaved) game
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = undefined;
  try {
    assert.equal(startFromTitle(true, true), true);
    assert.equal(useGameStore.getState().practice, false);
    assert.equal(useGameStore.getState().sim.state.tutorial.active, true);
  } finally {
    g.localStorage = before;
    setActiveSaveSlot(1);
  }
});

test('a career opened in another tab: this tab stops saving, pauses and says so, and Continue here takes it back', () => {
  withStorage((data) => {
    startCareer(false, 1);
    useGameStore.getState().setSpeed(4);
    assert.ok(saveNow(), 'this tab owns slot 1');
    assert.equal(slotTakenElsewhere(1), false);
    // the player presses Continue on the same career in a second tab, plays on there and saves
    data.set(slotOwnerKey(1), 'second-tab');
    storeCareer(data, 1, 51, '2026-10-05T10:00:00Z');
    const newer = data.get(SAVE.key);
    // a change to anything else is not news
    noticeSlotClaim(SAVE.settingsKey);
    assert.equal(useGameStore.getState().openElsewhere, null);
    noticeSlotClaim(slotOwnerKey(1));
    const g = useGameStore.getState();
    assert.equal(g.openElsewhere, 'opened', 'the banner shows, and says the career was opened there');
    assert.equal(g.speed, 0, 'paused');
    assert.equal(saveNow(), false);
    assert.equal(data.get(SAVE.key), newer, 'the second tab’s progress is kept');
    // Main menu, then Continue in this tab: it takes the career back, as it stands now
    g.setStarted(false);
    assert.ok(resumeCareer(1));
    assert.equal(useGameStore.getState().openElsewhere, null);
    assert.equal(useGameStore.getState().sim.state.seed, 51);
    assert.equal(slotTakenElsewhere(1), false);
    assert.ok(saveNow());
  });
});

test('a claim this tab never heard about (it was frozen in the background) stops its next autosave', () => {
  withStorage((data) => {
    startCareer(false, 2);
    assert.ok(saveNow());
    data.set(slotOwnerKey(2), 'second-tab');
    storeCareer(data, 2, 52, '2026-10-05T10:00:00Z');
    const newer = data.get(`${SAVE.key}.2`);
    assert.equal(saveNow(), false);
    assert.equal(data.get(`${SAVE.key}.2`), newer);
    assert.equal(useGameStore.getState().openElsewhere, 'opened');
    assert.equal(useGameStore.getState().speed, 0);
  });
});

test('New game on a title screen drawn before another tab started a career takes a slot that is free now, and leaves that career alone', () => {
  withStorage((data) => {
    storeCareer(data, 1, 31, '2026-10-01T10:00:00Z');
    // this tab's title screen lists slot 2 as empty
    assert.deepEqual(
      saveSlots().map((x) => x.used),
      [true, false, false],
    );
    // meanwhile another tab presses Quick start: its career takes slot 2 and saves
    otherTab.claimSlot(2, 'replaced');
    storeCareer(data, 2, 77, '2026-10-02T10:00:00Z');
    const theirs = data.get(`${SAVE.key}.2`);
    const owner = data.get(slotOwnerKey(2));
    // New game here
    assert.equal(startFromTitle(true, false), true);
    assert.equal(activeSaveSlot(), 3, 'the slot that is really free');
    assert.ok(saveNow());
    assert.equal(data.get(`${SAVE.key}.2`), theirs, 'the other tab’s career is untouched');
    assert.equal(data.get(slotOwnerKey(2)), owner);
    assert.equal(otherTab.slotTakenElsewhere(2), false, 'and that tab still saves it');
    // with every slot in use, New game asks which career to replace
    assert.equal(startFromTitle(true, false), false);
  });
});

test('a career deleted or replaced in another tab stays that way: the tab still playing it stops saving and says what happened', () => {
  withStorage((data) => {
    startCareer(false, 2);
    useGameStore.getState().setSpeed(4);
    assert.ok(saveNow());
    assert.equal(otherTab.slotClaimElsewhere(2), 'replaced', 'a new career here replaced whatever another tab had in the slot');
    // the player deletes it on the title screen of a second tab
    otherTab.deleteSave(2);
    assert.equal(otherTab.saveSlots()[1]!.used, false);
    noticeSlotClaim(slotOwnerKey(2));
    const g = useGameStore.getState();
    assert.equal(g.openElsewhere, 'deleted');
    assert.equal(g.speed, 0, 'paused');
    assert.equal(saveNow(), false);
    assert.equal(data.has(`${SAVE.key}.2`), false, 'it is not written back');
    // a new career in slot 2 here, then the second tab imports a save over it
    startCareer(false, 2);
    assert.equal(useGameStore.getState().openElsewhere, null);
    assert.ok(saveNow());
    const exported = otherTab.exportSave(2)!;
    assert.ok(otherTab.importSave(exported, 2).ok);
    noticeSlotClaim(slotOwnerKey(2));
    assert.equal(useGameStore.getState().openElsewhere, 'replaced');
    assert.equal(saveNow(), false);
    assert.equal(data.get(`${SAVE.key}.2`), exported, 'the import is kept');
    // a tab that missed the news (frozen in the background) learns what happened on its next save
    resumeCareer(2);
    assert.ok(saveNow());
    otherTab.deleteSave(2);
    assert.equal(saveNow(), false);
    assert.equal(useGameStore.getState().openElsewhere, 'deleted');
    // the other tab's own claims, and claims from before the reason was kept, read as opened
    data.set(slotOwnerKey(2), 'old-tab');
    assert.equal(slotClaimElsewhere(2), 'opened');
    otherTab.claimSlot(2);
    assert.equal(slotClaimElsewhere(2), 'opened');
    assert.equal(otherTab.slotClaimElsewhere(2), null);
  });
});

/**
 * A stand-in for the browser's Web Locks, shared by both tabs: a lock is held until the promise its callback returns
 * settles. `close` lets go of every lock, as the browser does for a tab that closes.
 */
function withLocks(fn: (close: () => void) => Promise<void>): Promise<void> {
  const held = new Map<string, () => void>();
  const locks = {
    request: (name: string, cb: () => Promise<void>) =>
      new Promise<void>((done) => {
        held.set(name, done);
        void cb().then(() => {
          held.delete(name);
          done();
        });
      }),
    query: () => Promise.resolve({ held: [...held.keys()].map((name) => ({ name, mode: 'exclusive', clientId: 'tab' })), pending: [] }),
  };
  const nav = globalThis.navigator as unknown as Record<string, unknown>;
  Object.defineProperty(nav, 'locks', { value: locks, configurable: true });
  return fn(() => held.clear()).finally(() => {
    setPlayingSlot(null);
    otherTab.setPlayingSlot(null);
    delete nav.locks;
  });
}

test('the title screen tells a career another tab is playing now from one a closed or idle tab last had', async () => {
  // without Web Locks nothing can be told, so nothing is marked
  assert.deepEqual(await slotsOpenElsewhere(), []);
  const data = new Map<string, string>();
  const g = globalThis as { localStorage?: Storage };
  const before = g.localStorage;
  g.localStorage = memoryStorage(data);
  try {
    await withLocks(async (close) => {
      // the other tab plays slot 2, this one slot 1
      otherTab.claimSlot(2);
      otherTab.setPlayingSlot(2);
      claimSlot(1);
      setPlayingSlot(1);
      assert.deepEqual(await slotsOpenElsewhere(), [2]);
      assert.deepEqual(await otherTab.slotsOpenElsewhere(), [1]);
      // the other tab goes to the main menu: its mark stays on the slot, but it plays nothing
      otherTab.setPlayingSlot(null);
      await Promise.resolve();
      assert.deepEqual(await slotsOpenElsewhere(), []);
      // it continues the career, then closes
      otherTab.setPlayingSlot(2);
      assert.deepEqual(await slotsOpenElsewhere(), [2]);
      close();
      assert.deepEqual(await slotsOpenElsewhere(), []);
      // a tab still playing a career another tab has claimed since is not the one that counts
      otherTab.setPlayingSlot(3);
      data.set(slotOwnerKey(3), 'third-tab opened');
      assert.deepEqual(await slotsOpenElsewhere(), []);
    });
  } finally {
    g.localStorage = before;
    setActiveSaveSlot(1);
  }
});

test('a tab holds its playing lock only while it plays the career in its slot', () => {
  withStorage(() => {
    startCareer(false, 2);
    assert.ok(saveNow());
    const g = () => useGameStore.getState();
    assert.equal(playingSlot(g()), 2);
    // the main menu, a practice run, a career another tab took: none
    g().setStarted(false);
    assert.equal(playingSlot(g()), null);
    assert.ok(resumeCareer(2));
    assert.equal(playingSlot(g()), 2);
    useUiStore.getState().setTitleHint('replay');
    g().setStarted(false);
    assert.ok(startFromTitle(true, true));
    assert.equal(playingSlot(g()), null);
    backToCareer();
    assert.equal(playingSlot(g()), 2);
    g().markOpenElsewhere('opened');
    assert.equal(playingSlot(g()), null);
  });
});
