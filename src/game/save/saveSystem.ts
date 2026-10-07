/**
 * SaveSystem — versioned localStorage saves.
 *
 * A save is `{ version, savedAt, state, settings, selectedSite }`. Loading
 * migrates older versions forward, fills any missing fields from a fresh
 * state, and never overwrites a save it cannot understand: unknown/newer or
 * corrupt saves are copied to a backup key and left untouched. Every storage
 * call is guarded because storage can be unavailable (private windows,
 * sandboxed previews); the game simply runs without persistence then.
 */
import type { GameState } from '../../types/game';
import { SAVE } from '../config/balance';
import { emptyState, syncLayoutState } from '../simulation/createInitialState';

export interface UiSettings {
  labels: 'smart' | 'all' | 'off';
  cutaway: 'auto' | 'on' | 'off';
  sound: boolean;
  volume: number;
  devTools: boolean;
  reducedMotion: boolean;
  edgePan: boolean;
}

export const DEFAULT_SETTINGS: UiSettings = {
  labels: 'smart',
  cutaway: 'auto',
  sound: true,
  volume: 0.5,
  devTools: false,
  reducedMotion: false,
  edgePan: false,
};

export interface SaveFile {
  version: number;
  savedAt: string;
  state: GameState;
  settings: UiSettings;
  selectedSite: string;
}

export interface SaveSummary {
  savedAt: string;
  day: number;
  clock: number;
  cash: number;
  level: number;
  version: number;
}

function storage(): Storage | null {
  try {
    const ls = globalThis.localStorage;
    if (!ls) return null;
    const probe = '__wareflow_probe__';
    ls.setItem(probe, '1');
    ls.removeItem(probe);
    return ls;
  } catch {
    return null;
  }
}

export function storageAvailable(): boolean {
  return storage() !== null;
}

export function saveGame(state: GameState, settings: UiSettings, selectedSite = state.siteId): boolean {
  const ls = storage();
  if (!ls) return false;
  try {
    ls.setItem(SAVE.key, JSON.stringify(makeSaveFile(state, settings, selectedSite)));
    return true;
  } catch {
    return false;
  }
}

/** Migrations from older save versions. Each step upgrades one version. */
const MIGRATIONS: Record<number, (raw: Record<string, unknown>) => Record<string, unknown>> = {
  // v1 → v2: forklifts gained parking fields; trucks gained timers.
  1: (raw) => {
    const st = raw.state as Record<string, unknown> | undefined;
    if (st && typeof st === 'object') {
      for (const f of Object.values((st.forklifts as Record<string, Record<string, unknown>>) ?? {})) {
        f.parkedAt ??= null;
        f.parked ??= 0;
        f.idleSince ??= 0;
      }
      for (const t of Object.values((st.trucks as Record<string, Record<string, unknown>>) ?? {})) {
        t.ghostUntil ??= 0;
        t.timer ??= 0;
      }
    }
    return { ...raw, version: 2 };
  },
  // v2 → v3: shipments track damaged pallets shipped; alert bookkeeping.
  2: (raw) => {
    const st = raw.state as Record<string, unknown> | undefined;
    if (st && typeof st === 'object') {
      for (const sh of Object.values((st.shipments as Record<string, Record<string, unknown>>) ?? {})) sh.damagedShipped ??= 0;
      st.lowStockAlerted ??= [];
      st.lastQueueAlert ??= -1000;
    }
    return { ...raw, version: 3 };
  },
};

function migrate(raw: Record<string, unknown>): Record<string, unknown> | null {
  let cur = raw;
  let v = typeof cur.version === 'number' ? cur.version : 0;
  if (v > SAVE.version || v < 1) return null;
  while (v < SAVE.version) {
    const step = MIGRATIONS[v];
    if (!step) return null;
    cur = step(cur);
    v = cur.version as number;
  }
  return cur;
}

/** Fill any fields a (migrated) save lacks from a fresh state so newer code never reads undefined. */
function normalise(state: GameState): GameState {
  const fresh = emptyState(state.seed ?? 1);
  const out = { ...fresh, ...state } as GameState;
  out.economy = { ...fresh.economy, ...state.economy };
  out.metrics = { ...fresh.metrics, ...state.metrics };
  out.scheduler = { ...fresh.scheduler, ...state.scheduler };
  out.counters = { ...fresh.counters, ...state.counters };
  out.settings = { ...fresh.settings, ...state.settings };
  out.tutorial = { ...fresh.tutorial, ...state.tutorial };
  out.gate = { ...fresh.gate, ...state.gate };
  out.schema = SAVE.version;
  syncLayoutState(out);
  return out;
}

function looksValid(st: unknown): st is GameState {
  if (!st || typeof st !== 'object') return false;
  const s = st as Partial<GameState>;
  return typeof s.time === 'number' && !!s.trucks && !!s.forklifts && !!s.pallets && !!s.docks && !!s.economy;
}

function quarantine(ls: Storage, text: string): void {
  try {
    ls.setItem(SAVE.backupKey, text);
  } catch {
    /* ignore */
  }
}

export interface LoadResult {
  state: GameState;
  settings: UiSettings;
  selectedSite: string;
}

/** Build a save file object (what `saveGame` stores) without writing it anywhere. */
export function makeSaveFile(state: GameState, settings: UiSettings, selectedSite = state.siteId): SaveFile {
  return { version: SAVE.version, savedAt: new Date().toISOString(), state, settings, selectedSite };
}

/** Migrate and validate a parsed save object; null if it can't be used. */
export function restoreSave(raw: unknown): LoadResult | null {
  if (!raw || typeof raw !== 'object') return null;
  try {
    const migrated = migrate(raw as Record<string, unknown>);
    if (!migrated || !looksValid(migrated.state)) return null;
    return {
      state: normalise(migrated.state as GameState),
      settings: { ...DEFAULT_SETTINGS, ...((migrated.settings as Partial<UiSettings>) ?? {}) },
      selectedSite: (migrated.selectedSite as string) ?? 'southfield',
    };
  } catch {
    return null;
  }
}

export function loadGame(): LoadResult | null {
  const ls = storage();
  if (!ls) return null;
  let text: string | null = null;
  try {
    text = ls.getItem(SAVE.key);
  } catch {
    return null;
  }
  if (!text) return null;
  let res: LoadResult | null = null;
  try {
    res = restoreSave(JSON.parse(text));
  } catch {
    res = null;
  }
  if (!res) quarantine(ls, text);
  return res;
}

export function saveSummary(): SaveSummary | null {
  const ls = storage();
  if (!ls) return null;
  try {
    const text = ls.getItem(SAVE.key);
    if (!text) return null;
    const raw = JSON.parse(text) as Partial<SaveFile>;
    const st = raw.state;
    if (!st || typeof st.time !== 'number') return null;
    return {
      savedAt: raw.savedAt ?? '',
      day: st.day ?? 1,
      clock: st.time,
      cash: st.economy?.cash ?? 0,
      level: st.progress?.level ?? 1,
      version: raw.version ?? 0,
    };
  } catch {
    return null;
  }
}

export function deleteSave(): void {
  const ls = storage();
  if (!ls) return;
  try {
    ls.removeItem(SAVE.key);
  } catch {
    /* ignore */
  }
}

export function loadSettings(): UiSettings {
  const ls = storage();
  if (!ls) return { ...DEFAULT_SETTINGS };
  try {
    const text = ls.getItem(SAVE.settingsKey);
    return text ? { ...DEFAULT_SETTINGS, ...(JSON.parse(text) as Partial<UiSettings>) } : { ...DEFAULT_SETTINGS };
  } catch {
    return { ...DEFAULT_SETTINGS };
  }
}

export function storeSettings(settings: UiSettings): void {
  const ls = storage();
  if (!ls) return;
  try {
    ls.setItem(SAVE.settingsKey, JSON.stringify(settings));
  } catch {
    /* ignore */
  }
}
