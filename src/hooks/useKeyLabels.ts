/**
 * The letters printed on the pan and rotate keys. Those shortcuts go by where
 * the key sits (useKeyboardShortcuts), so Help and the tooltips name each key
 * as the player's own layout prints it: Z Q S D and A E on a French keyboard.
 * Chromium, and so the desktop app, can tell the layout; elsewhere, or until
 * it answers, the keys read as on a US keyboard.
 */
import { useSyncExternalStore } from 'react';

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

let labels = US_KEY_LABELS;
const listeners = new Set<() => void>();

export const keyLabels = (): KeyLabels => labels;

/** Ask the browser for the player's layout again (it can be switched while the game runs). */
export async function refreshKeyLabels(): Promise<void> {
  const kb = (globalThis.navigator as (Navigator & { keyboard?: { getLayoutMap?: () => Promise<LayoutMap> } }) | undefined)?.keyboard;
  if (!kb?.getLayoutMap) return;
  let next: KeyLabels;
  try {
    next = layoutLabels(await kb.getLayoutMap());
  } catch {
    return; // not allowed here (a frame, for one): the labels stay as they are
  }
  if ((Object.keys(next) as PositionalKey[]).every((k) => next[k] === labels[k])) return;
  labels = next;
  for (const l of listeners) l();
}

function subscribe(listener: () => void): () => void {
  if (!listeners.size) void refreshKeyLabels();
  listeners.add(listener);
  return () => {
    listeners.delete(listener);
  };
}

/** The pan and rotate keys' labels, kept up to date. */
export function useKeyLabels(): KeyLabels {
  return useSyncExternalStore(subscribe, keyLabels);
}
