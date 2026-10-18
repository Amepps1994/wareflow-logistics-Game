/**
 * The letters printed on the pan and rotate keys. Those shortcuts go by where
 * the key sits (useKeyboardShortcuts), so Help and the tooltips name each key
 * as the player's own layout prints it: Z Q S D and A E on a French keyboard.
 * Chromium, and so the desktop app, can tell the layout; elsewhere, or until
 * it answers, the keys read as on a US keyboard and Help says they go by
 * position. A layout that puts a lettered shortcut on one of those keys
 * (Dvorak, Colemak) keeps pan and rotate on the letters W A S D and Q E.
 */
import { useSyncExternalStore } from 'react';
import { shortcutLetters, type Keybinds } from '../game/config/keys';

/** The keys bound by position, by their names on a US keyboard. */
export type PositionalKey = 'KeyW' | 'KeyA' | 'KeyS' | 'KeyD' | 'KeyQ' | 'KeyE';
export type KeyLabels = Record<PositionalKey, string>;

export const US_KEY_LABELS: KeyLabels = { KeyW: 'W', KeyA: 'A', KeyS: 'S', KeyD: 'D', KeyQ: 'Q', KeyE: 'E' };

/** What the Keyboard API's getLayoutMap() resolves to: the character each physical key types. Not in the DOM typings yet. */
interface LayoutMap {
  get(code: string): string | undefined;
}

/** The labels a layout gives; a key it leaves out, or maps to something unprintable, keeps its US letter. */
export function layoutLabels(map: LayoutMap): KeyLabels {
  const out = { ...US_KEY_LABELS };
  for (const code of Object.keys(out) as PositionalKey[]) {
    const ch = map.get(code);
    if (ch && /^\S$/u.test(ch)) out[code] = ch.toUpperCase();
  }
  return out;
}

/** The letters useKeyboardShortcuts binds by the character typed, under the player's bindings (set by the UI store from Settings → Controls). */
let shortcutLetterSet = shortcutLetters(undefined);

export function setShortcutLetters(kb: Keybinds | undefined): void {
  shortcutLetterSet = shortcutLetters(kb);
}

/** Whether a layout that types `ch` on a pan or rotate key puts a lettered shortcut there. */
const takesShortcut = (ch: string | undefined): boolean => shortcutLetterSet.has((ch ?? '').toLowerCase());

let state = { labels: US_KEY_LABELS, byLetter: false };
const listeners = new Set<() => void>();

export const keyLabels = (): KeyLabels => state.labels;

/**
 * True on a layout that puts a lettered shortcut on a pan or rotate key (Dvorak types O where US has S, Colemak R and F).
 * Those keys keep their shortcut, so pan and rotate go by the letters W A S D and Q E instead, which the labels then show.
 */
export const panByLetter = (): boolean => state.byLetter;

/** False where the browser cannot tell the layout (Firefox, Safari): the labels are then US letters naming key positions. */
export const layoutReadable = (): boolean =>
  typeof (globalThis.navigator as { keyboard?: { getLayoutMap?: unknown } } | undefined)?.keyboard?.getLayoutMap === 'function';

/** The labels are US letters standing for where the keys sit, so Help and the tooltips say the keys go by position. */
export const labelsByPosition = (): boolean => !state.byLetter && !layoutReadable();

function set(labels: KeyLabels, byLetter: boolean): void {
  if (byLetter === state.byLetter && (Object.keys(labels) as PositionalKey[]).every((k) => labels[k] === state.labels[k])) return;
  state = { labels, byLetter };
  for (const l of listeners) l();
}

/** A key press, for browsers that cannot tell the layout: one that types a lettered shortcut on a pan or rotate key shows pan must go by letter. */
export function noteKey(code: string, key: string): void {
  if (Object.hasOwn(US_KEY_LABELS, code) && takesShortcut(key)) set(US_KEY_LABELS, true);
}

/** Ask the browser for the player's layout again (it can be switched while the game runs). */
export async function refreshKeyLabels(): Promise<void> {
  const kb = (globalThis.navigator as (Navigator & { keyboard?: { getLayoutMap?: () => Promise<LayoutMap> } }) | undefined)?.keyboard;
  if (!kb?.getLayoutMap) return;
  let map: LayoutMap;
  try {
    map = await kb.getLayoutMap();
  } catch {
    return; // not allowed here (a frame, for one): the labels stay as they are
  }
  const byLetter = (Object.keys(US_KEY_LABELS) as PositionalKey[]).some((code) => takesShortcut(map.get(code)));
  set(byLetter ? US_KEY_LABELS : layoutLabels(map), byLetter);
}

function subscribe(listener: () => void): () => void {
  if (!listeners.size) void refreshKeyLabels();
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

const snapshot = () => state;

/** The pan and rotate keys' labels, kept up to date; the caller also re-renders when panByLetter changes. */
export function useKeyLabels(): KeyLabels {
  return useSyncExternalStore(subscribe, snapshot).labels;
}
