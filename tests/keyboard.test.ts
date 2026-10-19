/**
 * Keyboard shortcuts on other keyboard layouts, driven by the keydown and
 * keyup events each layout sends: `key` is the character typed, `code` the
 * physical key by its US-layout name (on a French AZERTY keyboard the key
 * where US has W types z, so it sends key 'z', code 'KeyW'). The listeners
 * go on a stub window and the pan loop's frames are run by hand.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';

// --- stub DOM: the renderer module paints canvas textures when it loads, so it gets a document first ---
const ctx2d = new Proxy({}, { get: () => () => ({ addColorStop() {} }), set: () => true });
const element = () => ({ style: { setProperty() {} }, getContext: () => ctx2d, setAttribute() {}, appendChild() {}, append() {}, remove() {} });
(globalThis as { document?: unknown }).document = {
  createElement: element,
  addEventListener() {},
  removeEventListener() {},
  querySelector: () => null,
  activeElement: null,
};
const { installKeyboardShortcuts } = await import('../src/hooks/useKeyboardShortcuts');
const { WorldRenderer } = await import('../src/game/render/WorldRenderer');
const { useGameStore } = await import('../src/stores/gameStore');
const { useUiStore } = await import('../src/stores/uiStore');
const { LEVELS } = await import('../src/game/config/levels');
const { US_KEY_LABELS, keyLabels, labelsByPosition, layoutLabels, layoutReadable, panByLetter, refreshKeyLabels } = await import('../src/hooks/useKeyLabels');
// the window the listeners go on; the store modules above were loaded while there was none
const win = Object.assign(new EventTarget(), { innerWidth: 1366, innerHeight: 768 });
(globalThis as { window?: unknown }).window = win;
let frame: FrameRequestCallback | null = null;
globalThis.requestAnimationFrame = (cb) => {
  frame = cb;
  return 1;
};
globalThis.cancelAnimationFrame = () => {};

interface Mods {
  shift?: boolean;
  ctrl?: boolean;
  alt?: boolean;
  /** AltGr: Chromium on Windows reports it as Ctrl+Alt with the AltGraph modifier set. */
  altGr?: boolean;
}

/** A key event as a browser sends it. */
class Key extends Event {
  readonly key: string;
  readonly code: string;
  readonly shiftKey: boolean;
  readonly ctrlKey: boolean;
  readonly altKey: boolean;
  readonly metaKey = false;
  readonly repeat = false;
  private readonly altGraph: boolean;
  constructor(type: 'keydown' | 'keyup', key: string, code: string, m: Mods = {}) {
    super(type, { cancelable: true });
    this.key = key;
    this.code = code;
    this.shiftKey = !!m.shift;
    this.ctrlKey = !!m.ctrl || !!m.altGr;
    this.altKey = !!m.alt || !!m.altGr;
    this.altGraph = !!m.altGr;
  }
  getModifierState(k: string): boolean {
    return k === 'AltGraph' ? this.altGraph : k === 'Shift' ? this.shiftKey : false;
  }
}
const down = (key: string, code: string, m?: Mods) => win.dispatchEvent(new Key('keydown', key, code, m));
const up = (key: string, code: string, m?: Mods) => win.dispatchEvent(new Key('keyup', key, code, m));
const tap = (key: string, code: string, m?: Mods) => {
  down(key, code, m);
  up(key, code, m);
};

/** Where one frame of the pan loop moves the camera: x right, z up the screen (0 when it stays put). */
function panStep(): { x: number; z: number } {
  const moved = { x: 0, z: 0 };
  WorldRenderer.current = {
    rig: {
      panBy: (dx: number, dz: number) => {
        moved.x = Math.sign(dx);
        moved.z = Math.sign(dz);
      },
    },
  } as unknown as InstanceType<typeof WorldRenderer>;
  frame!(performance.now() + 16);
  WorldRenderer.current = null;
  return moved;
}

/** The last camera request's seq, so a test can tell whether a key asked for one. */
const camSeq = () => useUiStore.getState().camera?.seq ?? -1;
const g = () => useGameStore.getState();

/** A started game with the shortcuts listening; returns the cleanup. */
function start(): () => void {
  g().newGame({ tutorial: false, seed: 20481 });
  useUiStore.getState().setOverlay('none');
  return installKeyboardShortcuts();
}

const nav = globalThis.navigator as unknown as Record<string, unknown>;
/** The layout as Chromium's Keyboard API reports it, or none (Firefox, Safari) after a US one, which forgets what earlier presses showed. */
async function layout(map: Map<string, string> | null): Promise<void> {
  Object.defineProperty(nav, 'keyboard', { value: { getLayoutMap: () => Promise.resolve(map ?? new Map()) }, configurable: true });
  await refreshKeyLabels();
  if (!map) delete nav.keyboard;
}

test('AZERTY: the top-row keys set the speed without Shift, and Shift still works', () => {
  const stop = start();
  try {
    // unshifted, the French top row types & é " ' where US has 1 2 3 4
    tap('"', 'Digit3');
    assert.equal(g().speed, 4, 'the 3 key (") runs at 4×');
    tap('&', 'Digit1');
    assert.equal(g().speed, 1, 'the 1 key (&) runs at 1×');
    tap("'", 'Digit4');
    assert.equal(g().speed, 8);
    tap('é', 'Digit2');
    assert.equal(g().speed, 2);
    tap('1', 'Digit1', { shift: true });
    assert.equal(g().speed, 1, 'Shift+1 types 1, which is the speed key as before');
    // the number pad types its digits on every layout; with Num Lock off its 2 and 4 are arrows, so its 1 and 3 stay unbound too
    tap('3', 'Numpad3');
    assert.equal(g().speed, 4);
    tap('End', 'Numpad1');
    assert.equal(g().speed, 4, 'Num Lock off: the pad 1 is End, not a speed key');
  } finally {
    stop();
  }
});

test('Czech and Slovak: the top-row 1 sets the speed without Shift though it types +', () => {
  const stop = start();
  try {
    g().setSpeed(8);
    const seq = camSeq();
    tap('+', 'Digit1');
    assert.equal(g().speed, 1);
    assert.equal(camSeq(), seq, 'and does not zoom');
    tap('ě', 'Digit2');
    assert.equal(g().speed, 2);
    tap('1', 'Digit1', { shift: true });
    assert.equal(g().speed, 1, 'Shift+1 types 1');
  } finally {
    stop();
  }
});

test('a shortcut on a character wins over the key it sits on (Swiss Shift+1 types +, which zooms)', () => {
  const stop = start();
  try {
    g().setSpeed(2);
    const seq = camSeq();
    tap('+', 'Digit1', { shift: true });
    assert.equal(useUiStore.getState().camera?.kind, 'zoom');
    assert.ok(camSeq() > seq);
    assert.equal(g().speed, 2, 'the speed is left alone');
  } finally {
    stop();
  }
});

test('AZERTY: Z Q S D pan where W A S D sit, A and E rotate, and nothing scatters', () => {
  const stop = start();
  try {
    down('z', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 1 }, 'Z (where US has W) pans up');
    up('z', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 0 }, 'letting go stops');
    const seq = camSeq();
    down('q', 'KeyA');
    assert.deepEqual(panStep(), { x: -1, z: 0 }, 'Q (where US has A) pans left');
    assert.equal(camSeq(), seq, 'and does not rotate the camera');
    up('q', 'KeyA');
    down('d', 'KeyD');
    down('s', 'KeyS');
    assert.deepEqual(panStep(), { x: 1, z: -1 });
    up('d', 'KeyD');
    up('s', 'KeyS');
    assert.deepEqual(panStep(), { x: 0, z: 0 });
    tap('a', 'KeyQ');
    assert.deepEqual(useUiStore.getState().camera, { kind: 'rotate', dir: -1, seq: camSeq() }, 'A (where US has Q) rotates left');
    tap('e', 'KeyE');
    assert.deepEqual(useUiStore.getState().camera, { kind: 'rotate', dir: 1, seq: camSeq() });
    assert.deepEqual(panStep(), { x: 0, z: 0 }, 'rotating never pans');
  } finally {
    stop();
  }
});

test('a pan key is let go by the key, whatever it types by then', () => {
  const stop = start();
  try {
    down('w', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 1 });
    // Shift went down meanwhile, so the key lets go as W
    up('W', 'KeyW', { shift: true });
    assert.deepEqual(panStep(), { x: 0, z: 0 }, 'the pan does not stick');
    // the number pad's arrows (Num Lock off) pan like the arrow keys
    down('ArrowLeft', 'Numpad4');
    assert.deepEqual(panStep(), { x: -1, z: 0 });
    up('ArrowLeft', 'Numpad4');
    assert.deepEqual(panStep(), { x: 0, z: 0 });
    // an on-screen keyboard may not say which key it is: the letter stands in
    down('a', '');
    assert.deepEqual(panStep(), { x: -1, z: 0 });
    up('a', '');
    assert.deepEqual(panStep(), { x: 0, z: 0 });
  } finally {
    stop();
  }
});

test('letter shortcuts follow the character typed, so a layout that moves the letters keeps them', async () => {
  const stop = start();
  try {
    // Dvorak types o where US has S
    tap('o', 'KeyS');
    assert.equal(useUiStore.getState().camera?.kind, 'overview');
    assert.deepEqual(panStep(), { x: 0, z: 0 }, 'it is the whole-site view, not a pan');
    // US keys work as they always did
    down('w', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 1 });
    up('w', 'KeyW');
    tap('q', 'KeyQ');
    assert.deepEqual(useUiStore.getState().camera, { kind: 'rotate', dir: -1, seq: camSeq() });
    tap('4', 'Digit4');
    assert.equal(g().speed, 8);
  } finally {
    stop();
    // that O where US has S showed a Dvorak layout, so pan went by letter from then on: forget it
    await layout(null);
  }
});

/** The character each key types on a French AZERTY keyboard, as Chromium's getLayoutMap() gives it. */
const AZERTY = new Map([
  ['KeyW', 'z'],
  ['KeyA', 'q'],
  ['KeyS', 's'],
  ['KeyD', 'd'],
  ['KeyQ', 'a'],
  ['KeyE', 'e'],
  ['Digit1', '&'],
]);

/** The character each key types on Colemak and Dvorak, as getLayoutMap() gives it (the keys used here). */
const COLEMAK = new Map([
  ['KeyW', 'w'],
  ['KeyA', 'a'],
  ['KeyS', 'r'],
  ['KeyD', 's'],
  ['KeyQ', 'q'],
  ['KeyE', 'f'],
  ['KeyG', 'd'],
  ['KeyK', 'e'],
]);
const DVORAK = new Map([
  ['KeyW', ','],
  ['KeyA', 'a'],
  ['KeyS', 'o'],
  ['KeyD', 'e'],
  ['KeyQ', "'"],
  ['KeyE', '.'],
  ['Semicolon', 's'],
]);

test('Colemak and Dvorak, which put R, F or O on the pan and rotate keys, keep pan and rotate on the letters', async () => {
  await layout(COLEMAK);
  const stop = start();
  try {
    assert.equal(panByLetter(), true);
    assert.deepEqual(keyLabels(), US_KEY_LABELS, 'Help and the tooltips name W A S D and Q E, the letters to type');
    assert.equal(labelsByPosition(), false);
    useUiStore.getState().select(null);
    // R sits where US has S: it resets the camera and does not pan
    tap('r', 'KeyS');
    assert.equal(useUiStore.getState().camera?.kind, 'reset');
    assert.deepEqual(panStep(), { x: 0, z: 0 });
    // S (where US has D) pans down and D (where US has G) right; letting go of S leaves D panning
    down('d', 'KeyG');
    down('s', 'KeyD');
    assert.deepEqual(panStep(), { x: 1, z: -1 });
    up('s', 'KeyD');
    assert.deepEqual(panStep(), { x: 1, z: 0 });
    up('d', 'KeyG');
    assert.deepEqual(panStep(), { x: 0, z: 0 });
    // F sits where US has E: it is Focus (nothing is selected), not a rotation; E rotates wherever it sits
    const seq = camSeq();
    tap('f', 'KeyE');
    assert.equal(camSeq(), seq);
    tap('e', 'KeyK');
    assert.deepEqual(useUiStore.getState().camera, { kind: 'rotate', dir: 1, seq: camSeq() });

    await layout(DVORAK);
    assert.equal(panByLetter(), true);
    tap('o', 'KeyS');
    assert.equal(useUiStore.getState().camera?.kind, 'overview');
    down('s', 'Semicolon');
    assert.deepEqual(panStep(), { x: 0, z: -1 }, 'S pans down where Dvorak has it');
    up('s', 'Semicolon');
    down(',', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 0 }, 'the key in the W position is a comma there, not a pan key');
    up(',', 'KeyW');

    // back to a layout with no shortcut on those keys: by position again
    await layout(AZERTY);
    assert.equal(panByLetter(), false);
    down('z', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 1 });
    up('z', 'KeyW');
  } finally {
    stop();
    await layout(null);
  }
});

test('without the Keyboard API, Help says the keys go by position, until a press shows a shortcut letter on one of them', async () => {
  assert.equal(layoutReadable(), false);
  assert.equal(labelsByPosition(), true, 'Firefox, Safari: the US letters stand for where the keys sit, and Help says so');
  const stop = start();
  try {
    // a French player: A rotates and Z pans by position, as Help says
    tap('a', 'KeyQ');
    assert.deepEqual(useUiStore.getState().camera, { kind: 'rotate', dir: -1, seq: camSeq() });
    down('z', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 1 });
    up('z', 'KeyW');
    assert.equal(labelsByPosition(), true);
    // Dvorak: the comma where US has W pans until O, where US has S, shows the layout
    down(',', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 1 });
    tap('o', 'KeyS');
    assert.equal(useUiStore.getState().camera?.kind, 'overview');
    assert.equal(panByLetter(), true);
    assert.equal(labelsByPosition(), false, 'Help now lists W A S D and Q E as plain letters');
    up(',', 'KeyW');
    assert.deepEqual(panStep(), { x: 0, z: 0 }, 'the key held from before still lets go');
    down('s', 'Semicolon');
    assert.deepEqual(panStep(), { x: 0, z: -1 });
    up('s', 'Semicolon');
  } finally {
    stop();
    await layout(null);
  }
  Object.defineProperty(nav, 'keyboard', { value: { getLayoutMap: () => Promise.resolve(new Map()) }, configurable: true });
  try {
    assert.equal(layoutReadable(), true);
    assert.equal(labelsByPosition(), false, 'Chromium and the desktop app show the letters of the layout');
  } finally {
    delete nav.keyboard;
  }
});

test('AltGr reaches [ and ]; Ctrl and Alt shortcuts of the browser are still left alone', () => {
  const stop = start();
  try {
    const n = g().network;
    for (const st of n.states) st.scheduler.nextEventAt = 1e12;
    n.progress.level = 2;
    n.progress.xp = LEVELS[1]!.xp;
    n.active.state.economy.cash = 400000;
    n.spread(n.active.state);
    const home = n.activeId;
    assert.ok(g().openSite('riverside').ok);
    g().switchSite(home);
    // French: AltGr+5 types [ ; German: AltGr+9 types ]
    tap('[', 'Digit5', { altGr: true });
    assert.equal(g().network.activeId, 'riverside', 'AltGr+5 on AZERTY goes to the other site');
    tap(']', 'Digit9', { altGr: true });
    assert.equal(g().network.activeId, home);
    // a real Ctrl or Alt combination belongs to the browser or the desktop app
    tap('[', 'BracketLeft', { ctrl: true });
    tap('[', 'BracketLeft', { ctrl: true, alt: true });
    tap('[', 'BracketLeft', { alt: true });
    assert.equal(g().network.activeId, home);
    // AltGr types a character: only that character counts, not the key it is on (German AltGr+Q types @, AZERTY AltGr+3 types #)
    g().setSpeed(2);
    const seq = camSeq();
    tap('@', 'KeyQ', { altGr: true });
    tap('#', 'Digit3', { altGr: true });
    down('€', 'KeyE', { altGr: true });
    assert.equal(camSeq(), seq, 'no rotation');
    assert.equal(g().speed, 2, 'no speed change');
    assert.deepEqual(panStep(), { x: 0, z: 0 });
    // a US [ still switches
    tap('[', 'BracketLeft');
    assert.equal(g().network.activeId, 'riverside');
  } finally {
    stop();
  }
});

test('Help and the tooltips name the pan and rotate keys as the layout prints them', () => {
  assert.deepEqual(layoutLabels(AZERTY), { KeyW: 'Z', KeyA: 'Q', KeyS: 'S', KeyD: 'D', KeyQ: 'A', KeyE: 'E' });
  // a key the layout leaves out, or one that types nothing printable, keeps its US letter
  assert.deepEqual(layoutLabels(new Map([['KeyQ', ' '], ['KeyE', '']])), US_KEY_LABELS);
});

test('the key labels come from the browser when it can tell the layout, and stay US letters when it cannot', async () => {
  assert.deepEqual(keyLabels(), US_KEY_LABELS, 'no Keyboard API (Firefox, Safari): US letters');
  await refreshKeyLabels();
  assert.deepEqual(keyLabels(), US_KEY_LABELS);
  try {
    Object.defineProperty(nav, 'keyboard', { value: { getLayoutMap: () => Promise.reject(new Error('not allowed in a frame')) }, configurable: true });
    await refreshKeyLabels();
    assert.deepEqual(keyLabels(), US_KEY_LABELS, 'a refused request keeps the labels');
    Object.defineProperty(nav, 'keyboard', { value: { getLayoutMap: () => Promise.resolve(AZERTY) }, configurable: true });
    await refreshKeyLabels();
    assert.equal(keyLabels().KeyW, 'Z');
    assert.equal(keyLabels().KeyQ, 'A');
    // the player switches back to a US layout
    Object.defineProperty(nav, 'keyboard', { value: { getLayoutMap: () => Promise.resolve(new Map([['KeyW', 'w'], ['KeyQ', 'q']])) }, configurable: true });
    await refreshKeyLabels();
    assert.deepEqual(keyLabels(), US_KEY_LABELS);
  } finally {
    delete nav.keyboard;
  }
});

test('Esc closes the open page once nothing else is left to close, and V closes it or brings it back', () => {
  const stop = start();
  const u = () => useUiStore.getState();
  try {
    u().resetPages();
    u().openTab('contracts');
    u().select({ kind: 'forklift', id: 'FL-01' });
    tap('Escape', 'Escape');
    assert.equal(u().selection, null, 'Esc deselects first');
    assert.equal(u().pageOpen, true);
    tap('Escape', 'Escape');
    assert.equal(u().pageOpen, false, 'then closes the page');
    tap('Escape', 'Escape');
    assert.equal(u().pageOpen, false, 'and opens nothing on a clean screen');
    tap('v', 'KeyV');
    assert.equal(u().pageOpen, true);
    assert.equal(u().rightTab, 'contracts', 'V opens the last page again');
    tap('v', 'KeyV');
    assert.equal(u().pageOpen, false);
  } finally {
    stop();
    u().resetPages();
  }
});

test('I asks for the Operations view (and again to go back); a rebinding moves it, and the old letter does nothing', () => {
  const stop = start();
  try {
    useUiStore.getState().setFollowing(true);
    tap('i', 'KeyI');
    assert.equal(useUiStore.getState().camera?.kind, 'operations');
    assert.equal(useUiStore.getState().following, false, 'it stops following a vehicle');
    useUiStore.getState().updateSettings({ keybinds: { operations: 'k' } });
    const before = camSeq();
    tap('i', 'KeyI');
    assert.equal(camSeq(), before, 'I is free once the view is moved to K');
    tap('k', 'KeyK');
    assert.equal(useUiStore.getState().camera?.kind, 'operations');
  } finally {
    useUiStore.getState().updateSettings({ keybinds: {} });
    stop();
  }
});
