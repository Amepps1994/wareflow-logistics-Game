/**
 * SaveSystem — versioned localStorage saves in three slots.
 *
 * A save is `{ version, savedAt, state, others, settings, selectedSite }`:
 * `state` is the site on screen and `others` every other open site. Each slot
 * holds one career; the game reads and writes the active slot (picked on the
 * title screen), and a save from before slots existed is slot 1. Loading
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
import { crewAtPosts, emptyStaffing, ensureSkills } from '../systems/staffSystem';
import { adoptShipments, emptyContracts, signStarters } from '../systems/contractSystem';
import { IN_DESKTOP_APP } from '../desktop';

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
  /** Show a summary card when each day closes at midnight. */
  dayReport: boolean;
  /** The Goals card shows only its heading. */
  goalsCollapsed: boolean;
  /** Pause when an event on screen needs a decision, and carry on once it is decided. */
  pauseForDecisions: boolean;
  /** Render resolution and shadows (see render/graphics.ts). */
  graphics: GraphicsQuality;
  /** Light follows the site clock: sunrise, golden evenings, lamps and lit windows at night (see render/daylight.ts). */
  dayNight: boolean;
  /** Frames per second at most; 0 follows the display. */
  frameCap: 0 | 30 | 60;
  showFps: boolean;
  /** Pause while the game window is in the background, and resume on return. */
  pauseInBackground: boolean;
  /** Desktop app: ask GitHub at launch whether a newer version is out. */
  updateCheck: boolean;
  /** Installed desktop app: download a newer version by itself and install it when the game quits. */
  autoUpdate: boolean;
  /** UI size: text, panels and controls, not the world. */
  uiScale: UiScale;
}

export type GraphicsQuality = 'ultra' | 'high' | 'balanced' | 'low';

export type UiScale = 'compact' | 'standard' | 'large';

/** Factor every type and layout size follows at each UI size (tokens.css multiplies by --ui-scale). */
export const UI_SCALE: Record<UiScale, number> = { compact: 0.9, standard: 1, large: 1.15 };

export const DEFAULT_SETTINGS: UiSettings = {
  labels: 'smart',
  cutaway: 'auto',
  sound: true,
  volume: 0.5,
  devTools: false,
  reducedMotion: false,
  edgePan: false,
  ambience: true,
  dayReport: true,
  goalsCollapsed: false,
  pauseForDecisions: false,
  graphics: 'high',
  dayNight: true,
  frameCap: 0,
  showFps: false,
  // a desktop game stops when you switch away; a browser tab already stops when hidden
  pauseInBackground: IN_DESKTOP_APP,
  updateCheck: true,
  autoUpdate: true,
  uiScale: 'standard',
};

/** Settings that belong to this computer rather than to a career: loading a save keeps the current ones. */
const DEVICE_SETTINGS = ['graphics', 'dayNight', 'frameCap', 'showFps', 'pauseInBackground', 'pauseForDecisions', 'updateCheck', 'autoUpdate', 'uiScale'] as const satisfies readonly (keyof UiSettings)[];

/** The values each setting that is a choice may take; the other settings are booleans, and `volume` a number. */
const SETTING_VALUES = {
  labels: ['smart', 'all', 'off'],
  cutaway: ['auto', 'on', 'off'],
  graphics: ['ultra', 'high', 'balanced', 'low'],
  frameCap: [0, 30, 60],
  uiScale: ['compact', 'standard', 'large'],
} as const satisfies { [K in keyof UiSettings]?: readonly UiSettings[K][] };

/**
 * Settings read from storage or a save, made safe to use: every known key with a valid
 * value is kept (a choice must be one on offer, a boolean a boolean, the volume a finite
 * number, clamped to 0..1), anything else takes its default and unknown keys are dropped.
 * So a stale or edited value can no longer stop the game from starting.
 */
export function sanitizeSettings(raw: unknown): UiSettings {
  const out = { ...DEFAULT_SETTINGS };
  if (!raw || typeof raw !== 'object') return out;
  const src = raw as Record<string, unknown>;
  const dst = out as Record<string, unknown>;
  const choices = SETTING_VALUES as Partial<Record<keyof UiSettings, readonly unknown[]>>;
  for (const key of Object.keys(DEFAULT_SETTINGS) as (keyof UiSettings)[]) {
    const v = src[key];
    if (v === undefined) continue;
    const allowed = choices[key];
    if (allowed) {
      if (allowed.includes(v)) dst[key] = v;
    } else if (key === 'volume') {
      if (typeof v === 'number' && Number.isFinite(v)) out.volume = Math.min(1, Math.max(0, v));
    } else if (typeof v === typeof DEFAULT_SETTINGS[key]) {
      dst[key] = v;
    }
  }
  return out;
}

/** A save's settings with this computer's display and performance settings kept. */
export function withDeviceSettings(saved: UiSettings, current: UiSettings): UiSettings {
  const out = { ...saved };
  for (const k of DEVICE_SETTINGS) (out as Record<string, unknown>)[k] = current[k];
  return out;
}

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
  slot: number;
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

/** localStorage when it can be written, else null. */
export function storage(): Storage | null {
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

/** Slot numbers, 1-based. */
export const SAVE_SLOTS: readonly number[] = Array.from({ length: SAVE.slots }, (_, i) => i + 1);

const slotKey = (slot: number): string => (slot === 1 ? SAVE.key : `${SAVE.key}.${slot}`);
const backupKey = (slot: number): string => (slot === 1 ? SAVE.backupKey : `${SAVE.key}.${slot}.backup`);

let activeSlot = 1;

/** The slot the game in progress saves to. */
export function activeSaveSlot(): number {
  return activeSlot;
}

export function setActiveSaveSlot(slot: number): void {
  if (SAVE_SLOTS.includes(slot)) activeSlot = slot;
}

export function saveGame(state: GameState, settings: UiSettings, others: GameState[] = [], slot = activeSlot): boolean {
  const ls = storage();
  if (!ls) return false;
  try {
    ls.setItem(slotKey(slot), JSON.stringify(makeSaveFile(state, settings, others)));
    return true;
  } catch {
    return false;
  }
}

/** Save every open site of a network. */
export function saveNetwork(network: Network, settings: UiSettings, slot = activeSlot): boolean {
  const active = network.active.state;
  return saveGame(active, settings, network.states.filter((s) => s !== active), slot);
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
  // v6 → v7: staff traits and experience (`trait`, `xp` on each member of staff). Nothing to
  // convert: normalise() gives everyone the trait their staff number brings and no experience yet.
  6: (raw) => ({ ...raw, version: 7 }),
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
  // a decision saved before its paid option carried a price: read it off the label ("Repair now · $800")
  for (const ev of out.events) for (const o of ev.options) if (o.cost === undefined) {
    const m = /·\s*\$([\d,]+)/.exec(o.label);
    if (m) o.cost = Number(m[1]!.replace(/,/g, ''));
  }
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
  ensureSkills(out); // a save from before traits and experience
  return out;
}

function looksValid(st: unknown): st is GameState {
  if (!st || typeof st !== 'object') return false;
  const s = st as Partial<GameState>;
  return typeof s.time === 'number' && !!s.trucks && !!s.forklifts && !!s.pallets && !!s.docks && !!s.economy;
}

function quarantine(ls: Storage, text: string, slot: number): void {
  try {
    ls.setItem(backupKey(slot), text);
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
      settings: sanitizeSettings(migrated.settings),
      selectedSite: state.siteId,
    };
  } catch {
    return null;
  }
}

export function loadGame(slot = activeSlot): LoadResult | null {
  const ls = storage();
  if (!ls) return null;
  let text: string | null;
  try {
    text = ls.getItem(slotKey(slot));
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
  if (!res) quarantine(ls, text, slot);
  return res;
}

export function saveSummary(slot = activeSlot): SaveSummary | null {
  const ls = storage();
  if (!ls) return null;
  try {
    const text = ls.getItem(slotKey(slot));
    if (!text) return null;
    const raw = JSON.parse(text) as Partial<SaveFile>;
    const st = raw.state;
    if (!st || typeof st.time !== 'number') return null;
    return {
      slot,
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

export interface SlotInfo {
  slot: number;
  /** Null when the slot is empty or its save cannot be read. */
  summary: SaveSummary | null;
  /** Something is stored there (a save, or one that cannot be read). */
  used: boolean;
}

/** What each slot holds. */
export function saveSlots(): SlotInfo[] {
  const ls = storage();
  return SAVE_SLOTS.map((slot) => {
    let used = false;
    try {
      used = !!ls?.getItem(slotKey(slot));
    } catch {
      /* unavailable */
    }
    return { slot, summary: used ? saveSummary(slot) : null, used };
  });
}

/** The most recently saved career that this version can load, for Continue. */
export function latestSave(slots: SlotInfo[] = saveSlots()): SaveSummary | null {
  let best: SaveSummary | null = null;
  for (const { summary } of slots) {
    if (!summary || summary.version > SAVE.version) continue;
    if (!best || (Date.parse(summary.savedAt) || 0) > (Date.parse(best.savedAt) || 0)) best = summary;
  }
  return best;
}

export function deleteSave(slot = activeSlot): void {
  const ls = storage();
  if (!ls) return;
  try {
    ls.removeItem(slotKey(slot));
  } catch {
    /* ignore */
  }
}

/** The save in a slot exactly as stored, to write to a file; null when the slot is empty. */
export function exportSave(slot = activeSlot): string | null {
  try {
    return storage()?.getItem(slotKey(slot)) || null;
  } catch {
    return null;
  }
}

/** File name for an exported save, e.g. "WareFlow slot 2, day 14.json". */
export function saveFileName(slot: number, summary: SaveSummary | null): string {
  return `WareFlow slot ${slot}${summary ? `, day ${summary.day}` : ''}.json`;
}

/** Larger than any real save (about 400 KB with four sites), so a wrong file is refused before parsing. */
const IMPORT_MAX_BYTES = 20_000_000;

export type SaveCheck = { ok: true; summary: { day: number; sites: number } } | { ok: false; message: string };

/** Whether a file's text is a save this version can load, without storing it. */
export function checkSaveText(text: string): SaveCheck {
  const notASave = { ok: false, message: 'That file is not a WareFlow save, or it is damaged.' } as const;
  if (text.length > IMPORT_MAX_BYTES) return notASave;
  let raw: unknown;
  try {
    raw = JSON.parse(text);
  } catch {
    return notASave;
  }
  const version = (raw as Partial<SaveFile> | null)?.version;
  if (typeof version === 'number' && version > SAVE.version) return { ok: false, message: 'That save is from a newer version of WareFlow. Update the game to load it.' };
  const res = restoreSave(raw);
  return res ? { ok: true, summary: { day: res.state.day, sites: 1 + res.others.length } } : notASave;
}

/** Store a save file's text in a slot, replacing what was there, once it checks out. */
export function importSave(text: string, slot: number): SaveCheck {
  const check = checkSaveText(text);
  if (!check.ok) return check;
  const ls = storage();
  if (!ls || !SAVE_SLOTS.includes(slot)) return { ok: false, message: 'Saving is unavailable in this window.' };
  try {
    ls.setItem(slotKey(slot), text);
  } catch {
    return { ok: false, message: 'There is no room left to store that save.' };
  }
  return check;
}

export function loadSettings(): UiSettings {
  const ls = storage();
  if (!ls) return { ...DEFAULT_SETTINGS };
  try {
    const text = ls.getItem(SAVE.settingsKey);
    return text ? sanitizeSettings(JSON.parse(text)) : { ...DEFAULT_SETTINGS };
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
