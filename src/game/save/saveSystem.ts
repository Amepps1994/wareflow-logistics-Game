/**
 * SaveSystem — versioned localStorage saves.
 *
 * A save is `{ version, savedAt, state, others, settings, selectedSite }`:
 * `state` is the site on screen and `others` every other open site. Loading
 * migrates older versions forward, fills any missing fields from a fresh
 * state, and never overwrites a save it cannot understand: unknown/newer or
 * corrupt saves are copied to a backup key and left untouched. Every storage
 * call is guarded because storage can be unavailable (private windows,
 * sandboxed previews); the game simply runs without persistence then.
 */
import type { GameState } from '../../types/game';
import { SAVE } from '../config/balance';
import { emptyState, syncLayoutState } from '../simulation/createInitialState';
import { isSiteId } from '../config/sites';
import { NOT_SET } from '../../utils/format';
import type { Network } from '../simulation/Network';
import { ensureTractor } from '../systems/yardSystem';
import { crewAtPosts, emptyStaffing } from '../systems/staffSystem';
import { adoptShipments, emptyContracts, signStarters } from '../systems/contractSystem';

export interface UiSettings {
  labels: 'smart' | 'all' | 'off';
  cutaway: 'auto' | 'on' | 'off';
  sound: boolean;
  volume: number;
  devTools: boolean;
  reducedMotion: boolean;
  edgePan: boolean;
  /** Background loops (engines, forklifts, the yard); off keeps only one-shot sounds. */
  ambience: boolean;
}

export const DEFAULT_SETTINGS: UiSettings = {
  labels: 'smart',
  cutaway: 'auto',
  sound: true,
  volume: 0.5,
  devTools: false,
  reducedMotion: false,
  edgePan: false,
  ambience: true,
};

export interface SaveFile {
  version: number;
  savedAt: string;
  /** The site on screen. */
  state: GameState;
  /** Every other open site. */
  others: GameState[];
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
  sites: number;
  /** Site that was on screen. */
  siteId: string;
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

export function saveGame(state: GameState, settings: UiSettings, others: GameState[] = []): boolean {
  const ls = storage();
  if (!ls) return false;
  try {
    ls.setItem(SAVE.key, JSON.stringify(makeSaveFile(state, settings, others)));
    return true;
  } catch {
    return false;
  }
}

/** Save every open site of a network. */
export function saveNetwork(network: Network, settings: UiSettings): boolean {
  const active = network.active.state;
  return saveGame(active, settings, network.states.filter((s) => s !== active));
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
  // v3 → v4: several sites per save (`others`); "not yet" timestamps use NOT_SET instead of -1.
  3: (raw) => {
    const st = raw.state as Record<string, unknown> | undefined;
    if (st && typeof st === 'object') {
      st.siteId ??= 'southfield';
      for (const t of Object.values((st.trucks as Record<string, Record<string, unknown>>) ?? {})) {
        for (const k of ['gateInAt', 'dockedAt', 'waitStartAt']) if (t[k] === -1) t[k] = NOT_SET;
      }
    }
    return { ...raw, others: [], version: 4 };
  },
  // v4 → v5: staff and shifts (`staff`, `staffing`, `driverId` on forklifts), the yard
  // tractor (`yard`) and storage strategies (`slotting`). Nothing to convert: normalise()
  // fills them in from a fresh state and puts the shift on the clock's crew at their posts.
  4: (raw) => ({ ...raw, version: 5 }),
  // v5 → v6: client contracts replace the level-driven booking timers; shipments record
  // their contract and the time they lost by cause, trucks why they wait at the door.
  // A save from before contracts gets its site's opening clients (normalise()).
  5: (raw) => {
    const states = [raw.state, ...(Array.isArray(raw.others) ? (raw.others as unknown[]) : [])];
    for (const st of states) {
      if (!st || typeof st !== 'object') continue;
      const s = st as Record<string, unknown>;
      const sch = s.scheduler as Record<string, unknown> | undefined;
      if (sch) {
        delete sch.nextInboundAt;
        delete sch.nextOutboundAt;
      }
      for (const sh of Object.values((s.shipments as Record<string, Record<string, unknown>>) ?? {})) {
        sh.contractId ??= null;
        sh.delays ??= {};
      }
      for (const t of Object.values((s.trucks as Record<string, Record<string, unknown>>) ?? {})) {
        t.waitCause ??= null;
        t.clearingDock ??= null;
      }
    }
    return { ...raw, version: 6 };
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
  const siteId = isSiteId(state.siteId) ? state.siteId : 'southfield';
  state.siteId = siteId;
  const fresh = emptyState(state.seed ?? 1, siteId);
  const out = { ...fresh, ...state };
  out.economy = { ...fresh.economy, ...state.economy };
  out.metrics = { ...fresh.metrics, ...state.metrics };
  out.scheduler = { ...fresh.scheduler, ...state.scheduler };
  out.counters = { ...fresh.counters, ...state.counters };
  out.settings = { ...fresh.settings, ...state.settings };
  out.tutorial = { ...fresh.tutorial, ...state.tutorial };
  out.gate = { ...fresh.gate, ...state.gate };
  out.slotting = { ...fresh.slotting, ...state.slotting };
  out.yard = { ...fresh.yard, ...state.yard };
  out.staffing = { ...fresh.staffing, ...state.staffing };
  out.staffing.roster = { ...fresh.staffing.roster, ...state.staffing?.roster };
  out.staffing.roster.counts = { ...fresh.staffing.roster.counts, ...state.staffing?.roster?.counts };
  out.staff = state.staff ?? {};
  for (const f of Object.values(out.forklifts)) f.driverId ??= null;
  out.schema = SAVE.version;
  if (state.contracts) out.contracts = { ...emptyContracts(out.time), ...state.contracts };
  else {
    // a save from before contracts: the site's opening clients take over its traffic
    out.contracts = emptyContracts(out.time);
    signStarters(out, siteId);
    adoptShipments(out);
  }
  const L = syncLayoutState(out);
  ensureTractor(out); // a save from before the tractor existed, with the upgrade bought
  // a save from before staff existed: a checker for every door, and the shift on the clock is already at work
  if (!state.staff) {
    out.staffing = emptyStaffing(L.docks.length);
    crewAtPosts(out, L);
  }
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
  /** The site that was on screen. */
  state: GameState;
  /** The other open sites. */
  others: GameState[];
  settings: UiSettings;
  selectedSite: string;
}

/** Build a save file object (what `saveGame` stores) without writing it anywhere. */
export function makeSaveFile(state: GameState, settings: UiSettings, others: GameState[] = []): SaveFile {
  return { version: SAVE.version, savedAt: new Date().toISOString(), state, others, settings, selectedSite: state.siteId };
}

/** Migrate and validate a parsed save object; null if it can't be used. */
export function restoreSave(raw: unknown): LoadResult | null {
  if (!raw || typeof raw !== 'object') return null;
  try {
    const migrated = migrate(raw as Record<string, unknown>);
    if (!migrated || !looksValid(migrated.state)) return null;
    const state = normalise(migrated.state);
    const seen = new Set([state.siteId]);
    const others: GameState[] = [];
    for (const o of Array.isArray(migrated.others) ? (migrated.others as unknown[]) : []) {
      if (!looksValid(o)) continue;
      const st = normalise(o);
      if (seen.has(st.siteId)) continue;
      seen.add(st.siteId);
      others.push(st);
    }
    return {
      state,
      others,
      settings: { ...DEFAULT_SETTINGS, ...((migrated.settings as Partial<UiSettings>) ?? {}) },
      selectedSite: state.siteId,
    };
  } catch {
    return null;
  }
}

export function loadGame(): LoadResult | null {
  const ls = storage();
  if (!ls) return null;
  let text: string | null;
  try {
    text = ls.getItem(SAVE.key);
  } catch {
    return null;
  }
  if (!text) return null;
  let res: LoadResult | null;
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
      sites: 1 + (Array.isArray(raw.others) ? raw.others.length : 0),
      siteId: typeof st.siteId === 'string' ? st.siteId : 'southfield',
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
