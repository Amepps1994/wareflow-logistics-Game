/**
 * The lettered keyboard shortcuts and how they are rebound (Settings →
 * Controls). Pan and rotate go by where the keys sit, the digits set the
 * speed and Space pauses, so those stay fixed (hooks/useKeyboardShortcuts);
 * the rest go by the character typed and can be moved to another key. A
 * binding is kept in the settings as the lower-case character; the shortcut
 * handler turns the character typed back into the default one its switch
 * knows (resolveShortcut), and a default letter whose action has moved is
 * inert, so nothing fires twice.
 */
export type ShortcutAction = 'focus' | 'nextIssue' | 'goals' | 'page' | 'schedule' | 'reset' | 'overview' | 'operations' | 'roof' | 'labels' | 'help' | 'search';

export interface ShortcutDef {
  id: ShortcutAction;
  label: string;
  /** The default character. */
  key: string;
}

export const SHORTCUTS: ShortcutDef[] = [
  { id: 'focus', label: 'Focus the selected unit (twice to follow)', key: 'f' },
  { id: 'nextIssue', label: 'Next thing that needs attention', key: 'n' },
  { id: 'goals', label: 'Goals and achievements', key: 'g' },
  { id: 'page', label: 'Close the open page, or open it again', key: 'v' },
  { id: 'schedule', label: 'Dock schedule: booked arrivals you can move (again to close)', key: 'b' },
  { id: 'reset', label: 'Reset the camera', key: 'r' },
  { id: 'overview', label: 'Whole-site view', key: 'o' },
  { id: 'operations', label: 'Operations view: docks, racks and sorting, roof lifted (again to go back)', key: 'i' },
  { id: 'roof', label: 'Roof: auto, open, closed', key: 'c' },
  { id: 'labels', label: 'Labels: smart, all, off', key: 'l' },
  { id: 'search', label: 'Search', key: '/' },
  { id: 'help', label: 'Controls help', key: 'h' },
];

export const SHORTCUT_BY_ID: Record<ShortcutAction, ShortcutDef> = Object.fromEntries(SHORTCUTS.map((s) => [s.id, s])) as Record<ShortcutAction, ShortcutDef>;

/** A player's bindings: the actions moved off their default key, by the character that now types them. */
export type Keybinds = Partial<Record<ShortcutAction, string>>;

/** The keys that stay fixed: Space, the speed digits, pan and rotate by position, zoom, the sites, the debug panel. */
const RESERVED = new Set([' ', '1', '2', '3', '4', 'w', 'a', 's', 'd', 'q', 'e', '+', '=', '-', '_', '[', ']', '`', '?', 'Escape', 'Tab']);

/** A key a shortcut may be moved to: one printed character that is not one of the fixed keys. */
export function keyAllowed(key: string): boolean {
  return key.length === 1 && /\S/u.test(key) && !RESERVED.has(key.toLowerCase());
}

/** The character bound to an action now. */
export function boundKey(id: ShortcutAction, kb: Keybinds | undefined): string {
  return kb?.[id] ?? SHORTCUT_BY_ID[id].key;
}

/** The action a character is bound to, if any. */
export function usedBy(key: string, kb: Keybinds | undefined): ShortcutAction | null {
  const k = key.toLowerCase();
  for (const s of SHORTCUTS) if (boundKey(s.id, kb) === k) return s.id;
  return null;
}

/** Bindings read from storage, made safe: known actions, allowed characters, no two on one key. */
export function sanitizeKeybinds(raw: unknown): Keybinds {
  const out: Keybinds = {};
  if (!raw || typeof raw !== 'object') return out;
  const taken = new Set<string>();
  for (const s of SHORTCUTS) {
    const v = (raw as Record<string, unknown>)[s.id];
    if (typeof v !== 'string') continue;
    const k = v.toLowerCase();
    if (k === s.key || !keyAllowed(k) || taken.has(k)) continue;
    out[s.id] = k;
    taken.add(k);
  }
  // a default key another action moved onto wins over the action that still sits on it
  for (const s of SHORTCUTS) if (!out[s.id] && taken.has(s.key)) out[s.id] = s.key === '/' ? '/' : s.key;
  for (const s of SHORTCUTS) if (out[s.id] === s.key) delete out[s.id];
  return out;
}

/**
 * The character the shortcut switch knows for the character typed: the default of the action bound to it, the
 * character itself when nothing is bound there, or nothing for a default letter whose action has moved away.
 */
export function resolveShortcut(lower: string, kb: Keybinds | undefined): string {
  if (!kb || !Object.keys(kb).length) return lower;
  for (const s of SHORTCUTS) if (boundKey(s.id, kb) === lower) return s.key;
  for (const s of SHORTCUTS) if (s.key === lower) return '';
  return lower;
}

/** Every character that types a lettered shortcut under the bindings (useKeyLabels: a layout putting one on a pan key). */
export function shortcutLetters(kb: Keybinds | undefined): Set<string> {
  return new Set(SHORTCUTS.map((s) => boundKey(s.id, kb)).filter((k) => /^[a-z]$/.test(k)));
}

/** "F", "/" : how a bound key is printed. */
export const keyCap = (key: string): string => (key.length === 1 ? key.toUpperCase() : key);
