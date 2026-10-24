/**
 * SaveSystem — versioned localStorage saves in three slots.
 *
 * A save is `{ version, savedAt, state, others, settings, selectedSite }`:
 * `state` is the site on screen and `others` every other open site. Each slot
 * holds one career; the game reads and writes the active slot (picked on the
 * title screen), and a save from before slots existed is slot 1. Loading
 * migrates older versions forward, fills any missing fields from a fresh
 * state, and never overwrites a save it cannot understand: unknown/newer or
 * corrupt saves are copied to a backup key and left untouched. The tab that
 * started or loaded a career last owns its slot (claimSlot), so an older tab
 * left open on it cannot save over it, and holds a lock while it plays it
 * (setPlayingSlot), so the title screen in another tab can say so. Every
 * storage call is guarded because storage can be unavailable (private
 * windows, sandboxed previews); the game simply runs without persistence then.
 */
import type { GameState, WeatherKind } from '../../types/game';
import { SAVE } from '../config/balance';
import { WEATHER_KINDS } from '../config/weather';
import { sanitizeKeybinds, type Keybinds } from '../config/keys';
import { emptyState, syncLayoutState } from '../simulation/createInitialState';
import { isSiteId } from '../config/sites';
import { NOT_SET } from '../../utils/format';
import type { Network } from '../simulation/Network';
import { ensureTractor } from '../systems/yardSystem';
import { cancelTask } from '../systems/taskSystem';
import { isBeltClaim } from '../systems/conveyorSystem';
import { assignBays, crewAtPosts, emptyStaffing, ensureSkills } from '../systems/staffSystem';
import { getLayout } from '../layout/siteLayout';
import { slotAccepts, slotFree } from '../simulation/helpers';
import { adoptShipments, emptyContracts, judgedFrom, signStarters } from '../systems/contractSystem';
import { SLA } from '../config/contracts';
import { IN_DESKTOP_APP, flushSaves } from '../desktop';
import { isWarehouseSize } from '../config/warehouse';
import { upgradeXpCurve } from '../config/levels';
import { bayFromBefore } from '../layout/carPark';
import { readTraffic } from '../systems/trafficMeter';
import { readMaintenance } from '../systems/maintenance';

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
  /** How the world reaches the display: AMD FSR 1 or NVIDIA Image Scaling, Auto for the graphics card's own, or neither (see render/upscale). */
  upscaler: UpscalerChoice;
  /** The world's resolution as a percentage of the display's when an upscaler is on; 100 sharpens without scaling. */
  renderScale: RenderScale;
  /** The upscaler's sharpening, 0 to 1. */
  sharpness: number;
  /**
   * Draw the 3D view as a low-latency canvas, which Windows shows straight on the screen instead of through Chromium's
   * page compositing: Auto turns it on with Intel graphics, where the compositing path let the GPU process's memory
   * climb while the HUD was drawn over the game (render/graphics.ts lowLatencyCanvas).
   */
  lowLatency: LowLatencyChoice;
  /** Light follows the site clock: sunrise, golden evenings, lamps and lit windows at night (see render/daylight.ts). */
  dayNight: boolean;
  /** Draw the weather: rain, snow, fog and grey skies, a wet yard (render/layers/weather.ts). Off keeps the picture fine; the simulation's weather carries on. */
  weather: boolean;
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
  /** Hi-vis vest colours in the world and the Staff tab: the standard set, or one told apart without colour vision (config/staff.ts). */
  vestPalette: VestPalette;
  /** Lettered shortcuts moved to other keys (config/keys.ts); empty for the defaults. */
  keybinds: Keybinds;
}

export type VestPalette = 'standard' | 'distinct';

export type GraphicsQuality = 'ultra' | 'high' | 'balanced' | 'low';

export type UpscalerChoice = 'auto' | 'fsr' | 'nis' | 'off';

export type LowLatencyChoice = 'auto' | 'on' | 'off';

/** AMD's FSR 1 presets: Ultra Quality (1.3×), Quality (1.5×), Balanced (1.7×) and Performance (2×), plus no scaling. */
export type RenderScale = 100 | 77 | 67 | 59 | 50;

export const RENDER_SCALES: readonly RenderScale[] = [100, 77, 67, 59, 50];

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
  upscaler: 'auto',
  renderScale: 100,
  sharpness: 0.5,
  lowLatency: 'auto',
  dayNight: true,
  weather: true,
  frameCap: 0,
  showFps: false,
  // a desktop game stops when you switch away; a browser tab already stops when hidden
  pauseInBackground: IN_DESKTOP_APP,
  updateCheck: true,
  autoUpdate: true,
  uiScale: 'standard',
  vestPalette: 'standard',
  keybinds: {},
};

/**
 * Settings that belong to this computer (display, performance, updates) or to
 * whoever plays here (sound, reduced motion, edge scrolling) rather than to a
 * career: loading a save keeps the current ones.
 */
const DEVICE_SETTINGS = [
  'graphics',
  'upscaler',
  'renderScale',
  'sharpness',
  'lowLatency',
  'dayNight',
  'weather',
  'frameCap',
  'showFps',
  'pauseInBackground',
  'pauseForDecisions',
  'updateCheck',
  'autoUpdate',
  'uiScale',
  'vestPalette',
  'keybinds',
  'sound',
  'volume',
  'ambience',
  'reducedMotion',
  'edgePan',
] as const satisfies readonly (keyof UiSettings)[];

/** The values each setting that is a choice may take; the other settings are booleans, and `volume` a number. */
const SETTING_VALUES = {
  labels: ['smart', 'all', 'off'],
  cutaway: ['auto', 'on', 'off'],
  graphics: ['ultra', 'high', 'balanced', 'low'],
  upscaler: ['auto', 'fsr', 'nis', 'off'],
  lowLatency: ['auto', 'on', 'off'],
  renderScale: RENDER_SCALES,
  frameCap: [0, 30, 60],
  uiScale: ['compact', 'standard', 'large'],
  vestPalette: ['standard', 'distinct'],
} as const satisfies { [K in keyof UiSettings]?: readonly UiSettings[K][] };

/** Settings that are a number between 0 and 1. */
const UNIT_SETTINGS = ['volume', 'sharpness'] as const satisfies readonly (keyof UiSettings)[];

/**
 * Settings read from storage or a save, made safe to use: every known key with a valid
 * value is kept (a choice must be one on offer, a boolean a boolean, the volume and the
 * sharpness a finite number, clamped to 0..1), anything else takes its default and unknown keys are dropped.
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
    if (key === 'keybinds') {
      dst[key] = sanitizeKeybinds(v);
    } else if (allowed) {
      if (allowed.includes(v)) dst[key] = v;
    } else if ((UNIT_SETTINGS as readonly string[]).includes(key)) {
      if (typeof v === 'number' && Number.isFinite(v)) dst[key] = Math.min(1, Math.max(0, v));
    } else if (typeof v === typeof DEFAULT_SETTINGS[key]) {
      dst[key] = v;
    }
  }
  return out;
}

/** A save's settings with this computer's display, performance and personal settings kept. */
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
  /** The developer tools changed this career (Progress.devToolsUsed). */
  devToolsUsed: boolean;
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

/** This page's mark on the slots it claims: new each time the game is opened, in every tab. */
const PAGE_ID = (() => {
  const a = new Uint32Array(2);
  globalThis.crypto?.getRandomValues?.(a);
  return `${(a[0] || Math.floor(Math.random() * 2 ** 32)).toString(36)}${a[1]!.toString(36)}.${Date.now().toString(36)}`;
})();

/** Where a slot records the page that last started, loaded, replaced or deleted its career, and which of those it did. */
export const slotOwnerKey = (slot: number): string => `${slotKey(slot)}.owner`;

/** What a tab did when it claimed a slot: opened the career in it, put another career there (a new game or an imported save), or deleted it. */
export type SlotClaim = 'opened' | 'replaced' | 'deleted';

/**
 * Two browser tabs on one career: the tab that started or loaded it last owns
 * its slot, and an older tab still open on it stops saving instead of writing
 * its stale world over the newer one (saveGame refuses, useAutosave says so).
 * A tab that replaces or deletes a career claims its slot too, so a tab still
 * playing that career cannot write it back. The desktop app runs one copy at a
 * time, so its page always owns what it plays.
 */
export function claimSlot(slot = activeSlot, why: SlotClaim = 'opened'): void {
  try {
    storage()?.setItem(slotOwnerKey(slot), `${PAGE_ID} ${why}`);
  } catch {
    /* unavailable: nothing is saved anyway */
  }
}

/**
 * What another tab did when it claimed `slot` since this one did, or null while this tab still owns it. A slot
 * nobody claimed (an older save) or an owner that can't be read stops nothing.
 */
export function slotClaimElsewhere(slot = activeSlot): SlotClaim | null {
  try {
    // read without storage()'s probe write, which other tabs would hear as a change
    const owner = globalThis.localStorage?.getItem(slotOwnerKey(slot));
    if (!owner) return null;
    const [page, why] = owner.split(' ');
    if (page === PAGE_ID) return null;
    return why === 'replaced' || why === 'deleted' ? why : 'opened';
  } catch {
    return null;
  }
}

/** Another tab has claimed `slot` since this one did (slotClaimElsewhere). */
export function slotTakenElsewhere(slot = activeSlot): boolean {
  return slotClaimElsewhere(slot) !== null;
}

/**
 * The Web Lock a page holds while it plays the career in `slot`. The browser lets go of a closed tab's locks, so
 * another tab can tell a career open in a tab now from an owner mark left by a tab that has since closed.
 */
const playingLock = (slot: number, page = PAGE_ID): string => `${slotKey(slot)}.playing ${page}`;

let playing: { slot: number; release: () => void } | null = null;

/** The slot whose career this page plays now (its playing lock is held), or null: the title screen, a practice run, a career another tab took. */
export function setPlayingSlot(slot: number | null): void {
  if ((playing?.slot ?? null) === slot) return;
  playing?.release();
  playing = null;
  const locks = globalThis.navigator?.locks;
  if (slot === null || !locks) return;
  let release = () => {};
  const held = new Promise<void>((resolve) => (release = resolve));
  try {
    locks.request(playingLock(slot), () => held).catch(() => {});
  } catch {
    /* no locks here (an opaque origin): other tabs just cannot tell */
  }
  playing = { slot, release };
}

/**
 * The slots whose career another tab is playing now: that tab's page owns the slot (claimSlot) and holds its
 * playing lock. Empty where the browser has no Web Locks, so nothing is claimed that cannot be told.
 */
export async function slotsOpenElsewhere(): Promise<number[]> {
  const locks = globalThis.navigator?.locks;
  if (!locks) return [];
  try {
    const held = new Set(((await locks.query()).held ?? []).map((l) => l.name));
    return SAVE_SLOTS.filter((slot) => {
      // read without storage()'s probe write, as slotClaimElsewhere does
      const page = globalThis.localStorage?.getItem(slotOwnerKey(slot))?.split(' ')[0];
      return !!page && page !== PAGE_ID && held.has(playingLock(slot, page));
    });
  } catch {
    return [];
  }
}

export function saveGame(state: GameState, settings: UiSettings, others: GameState[] = [], slot = activeSlot): boolean {
  const ls = storage();
  if (!ls) return false;
  // the player opened this career in another tab since: that tab's progress is the one to keep
  if (slotTakenElsewhere(slot)) return false;
  try {
    ls.setItem(slotKey(slot), JSON.stringify(makeSaveFile(state, settings, others)));
  } catch {
    return false;
  }
  flushSaves();
  return true;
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
  // v7 → v8: the site office (`staffing.office`, `office`). Nothing to convert: normalise() fills
  // them in from a fresh state, with nobody in the office until it is rented.
  7: (raw) => ({ ...raw, version: 8 }),
  // v8 → v9: inbound conveyors (`conveyor` on docks, pallets on a conveyor), the office's logistics coordinators and
  // the shipments' logistics steps. Nothing to convert: a save from before has no conveyor, and normalise() fills in
  // the rest from a fresh state.
  8: (raw) => ({ ...raw, version: 9 }),
  // v9 → v10: the weather (`weather` on the state, `weatherMinutes` on trucks). Nothing to convert: normalise() gives a
  // save from before an empty plan, and the weather system plans from the day it is loaded.
  9: (raw) => ({ ...raw, version: 10 }),
  // v10 → v11: the parcel hub (`hub` on the building, `side` on its docks, the repack bench and holding strip's slots).
  // Nothing to convert: a save from before keeps its classic building, and normalise() fills in the rest.
  10: (raw) => ({ ...raw, version: 11 }),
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

const isRecord = (v: unknown): v is Record<string, unknown> => !!v && typeof v === 'object' && !Array.isArray(v);

const isWeatherKind = (v: unknown): v is WeatherKind => typeof v === 'string' && v in WEATHER_KINDS;

/**
 * A saved object over a fresh one: every field the fresh one has keeps its kind
 * (a number stays a finite number, a list an array, a record an object, a flag
 * a boolean), so a hand-edited or damaged file cannot leave the game with a
 * cash figure of "40000", a null event list or a progress record of 7, which
 * blank the screen or show $NaN. Fields the fresh object lacks pass through.
 */
function over<T extends object>(fresh: T, saved: unknown): T {
  const out = { ...fresh } as Record<string, unknown>;
  if (!isRecord(saved)) return out as T;
  for (const [k, v] of Object.entries(saved)) {
    const d = out[k];
    if (typeof d === 'number') {
      if (typeof v === 'number' && Number.isFinite(v)) out[k] = v;
    } else if (typeof d === 'boolean' || typeof d === 'string') {
      if (typeof v === typeof d) out[k] = v;
    } else if (Array.isArray(d)) {
      if (Array.isArray(v)) out[k] = v;
    } else if (isRecord(d)) {
      if (isRecord(v)) out[k] = v;
    } else out[k] = v;
  }
  return out as T;
}

/** A record of entities (trucks, pallets, …) without the entries an edited file may have nulled. */
function entities<T>(saved: unknown): Record<string, T> {
  const out: Record<string, T> = {};
  if (isRecord(saved)) for (const [k, v] of Object.entries(saved)) if (isRecord(v)) out[k] = v as T;
  return out;
}

/**
 * Clear every reference to a truck, pallet, forklift or task that is not there
 * (an edited file nulled it, see `entities`), the way the systems clear them
 * when a truck leaves: otherwise a rack slot stays taken for the rest of the
 * career, a door waits for a truck that never comes, a shipment never finishes
 * and a right-click on the slot reads a pallet that does not exist.
 */
function dropStaleReferences(s: GameState): void {
  const { trucks, pallets, forklifts, tasks } = s;
  const staff = s.staff ?? {};
  // pallets aboard a vehicle that is gone left with it, like a truck's cargo at the exit gate
  for (const p of Object.values(pallets)) {
    if ((p.loc.kind === 'truck' && !trucks[p.loc.truckId]) || (p.loc.kind === 'forklift' && !forklifts[p.loc.forkliftId])) delete pallets[p.id];
  }
  // a cage in the hands of a sorter who is gone, or who is not pushing it, is set down in a free holding row position
  // (or back in a chute lane): stock a save from before 24 October 2026 could lose with an injured or dismissed sorter
  const L = getLayout(s);
  const used = new Set<string>();
  for (const p of Object.values(pallets)) {
    if (p.loc.kind !== 'staff') continue;
    const m = staff[p.loc.memberId];
    if (m && (m.pushing === p.id || (m.train ?? []).some((t) => t.id === p.id))) continue;
    const slotId = [...L.rackSlotIds, ...L.sortSlotIds].find((id) => !used.has(id) && slotFree(s, id) && slotAccepts(L.slots[id]!, p.sku));
    if (!slotId) {
      delete pallets[p.id];
      continue;
    }
    used.add(slotId);
    s.slots[slotId]!.palletId = p.id;
    p.loc = { kind: 'slot', slotId };
    p.shipmentId = p.shipmentId && s.shipments[p.shipmentId]?.type === 'inbound' ? null : p.shipmentId;
  }
  for (const sh of Object.values(s.shipments)) {
    sh.palletIds = sh.palletIds.filter((id) => !!pallets[id]);
    // an outbound load on the road no longer needs its truck here; any other shipment whose truck is gone is over,
    // like one whose truck was turned away: its stock goes back on the shelf
    const done = sh.status === 'delivered' || sh.status === 'cancelled' || (sh.type === 'outbound' && sh.status === 'inTransit');
    if (done || !sh.truckId || trucks[sh.truckId]) continue;
    sh.status = 'cancelled';
    for (const id of sh.palletIds) {
      const p = pallets[id];
      if (p && p.shipmentId === sh.id) p.shipmentId = null;
    }
    for (const k of Object.values(tasks)) if (k.shipmentId === sh.id && k.status === 'pending') cancelTask(s, k);
  }
  for (const k of Object.values(tasks)) {
    // a pallet already lifted off its truck is carried on to its slot after the truck has gone, as in play
    const p = k.palletId ? pallets[k.palletId] : undefined;
    const liftedOff = k.type === 'unload' && k.status === 'active' && p?.loc.kind === 'forklift' && forklifts[p.loc.forkliftId]?.carried === p.id;
    if (liftedOff && k.truckId && !trucks[k.truckId]) k.truckId = null;
    if ((k.palletId && !pallets[k.palletId]) || (k.forkliftId && !forklifts[k.forkliftId]) || (k.truckId && !trucks[k.truckId])) cancelTask(s, k);
  }
  for (const p of Object.values(pallets)) if (p.taskId && !tasks[p.taskId]) p.taskId = null;
  for (const [id, st] of Object.entries(s.slots)) {
    if (st.palletId && !pallets[st.palletId]) st.palletId = null;
    // a sort lane held for a cage on the conveyor keeps its claim while the cage is still on its way to it
    const belt = isBeltClaim(st.reservedBy) ? pallets[st.reservedBy!.slice(5)] : undefined;
    if (belt) {
      if (belt.loc.kind !== 'conveyor' || belt.loc.lane !== id) st.reservedBy = null;
    } else if (st.reservedBy?.startsWith('push:')) {
      // a holding row position booked for a cage a sorter is pushing keeps its booking while the push is on
      const m = staff[st.reservedBy.slice(5)];
      const trained = m?.train?.find((t) => t.to === id);
      const ok = !!m && ((m.pushTo === id && !!m.pushing && !!pallets[m.pushing]) || (!!trained && !!pallets[trained.id]));
      if (!ok) st.reservedBy = null;
    } else if (st.reservedBy && !tasks[st.reservedBy]) st.reservedBy = null;
  }
  // and a cage whose lane claim was lost looks for a lane again as it reaches the sorting area
  for (const p of Object.values(pallets)) if (p.loc.kind === 'conveyor' && p.loc.lane && s.slots[p.loc.lane]?.reservedBy !== `belt:${p.id}`) p.loc.lane = null;
  for (const f of Object.values(forklifts)) {
    if (f.carried && !pallets[f.carried]) f.carried = null;
    if (f.taskId && !tasks[f.taskId]) f.taskId = null;
  }
  for (const c of Object.values(s.chargers)) if (c.forkliftId && !forklifts[c.forkliftId]) c.forkliftId = null;
  for (const t of Object.values(trucks)) t.cargo = t.cargo.filter((id) => !!pallets[id]);
  for (const d of Object.values(s.docks)) {
    if (d.truckId && !trucks[d.truckId]) {
      d.truckId = null;
      if (d.status !== 'offline') d.status = 'available';
    }
    d.queue = d.queue.filter((id) => !!trucks[id]);
  }
  s.stalls = s.stalls.map((id) => (id && trucks[id] ? id : null));
  if (s.gate.entryTruck && !trucks[s.gate.entryTruck]) s.gate.entryTruck = null;
}

/** Fill any fields a (migrated) save lacks from a fresh state so newer code never reads undefined, and drop what it cannot use. */
function normalise(state: GameState): GameState {
  const siteId = isSiteId(state.siteId) ? state.siteId : 'southfield';
  state.siteId = siteId;
  const fresh = emptyState(typeof state.seed === 'number' && Number.isFinite(state.seed) ? state.seed : 1, siteId);
  const out = over(fresh, state);
  out.docks = entities(state.docks);
  out.trucks = entities(state.trucks);
  out.forklifts = entities(state.forklifts);
  out.pallets = entities(state.pallets);
  out.slots = entities(state.slots);
  out.tasks = entities(state.tasks);
  out.shipments = entities(state.shipments);
  out.chargers = entities(state.chargers);
  out.economy = over(fresh.economy, state.economy);
  out.metrics = over(fresh.metrics, state.metrics);
  // `goals` is left out on purpose: a save from before goals has none, and the Network reads that as "met before, never paid"
  out.progress = over(
    { level: fresh.progress.level, xp: fresh.progress.xp, shipmentsCompleted: fresh.progress.shipmentsCompleted, devToolsUsed: fresh.progress.devToolsUsed },
    state.progress,
  );
  // XP earned under an earlier level curve: same level, same place on the bar (config/levels)
  upgradeXpCurve(out.progress);
  out.scheduler = over(fresh.scheduler, state.scheduler);
  out.counters = over(fresh.counters, state.counters);
  out.settings = over(fresh.settings, state.settings);
  out.tutorial = over(fresh.tutorial, state.tutorial);
  // the building's size: kept when it reads right; without one the site is from before sizes and keeps its fixtures
  const b: unknown = state.building;
  if (isRecord(b) && isWarehouseSize(b.size)) {
    out.building = { size: b.size, expansions: typeof b.expansions === 'number' && Number.isFinite(b.expansions) ? Math.max(0, Math.round(b.expansions)) : 0 };
    if (b.sorting === true) out.building.sorting = true;
    if (b.hub === true) out.building.hub = true;
  } else delete out.building;
  out.gate = over(fresh.gate, state.gate);
  out.slotting = over(fresh.slotting, state.slotting);
  out.yard = over(fresh.yard, state.yard);
  out.staffing = over(fresh.staffing, state.staffing);
  out.staffing.roster = over(fresh.staffing.roster, out.staffing.roster);
  out.staffing.roster.counts = over(fresh.staffing.roster.counts, out.staffing.roster.counts);
  // a role added since the save (a shift's record lacks it): nobody in it, not NaN
  for (const shift of Object.keys(fresh.staffing.roster.counts) as (keyof typeof fresh.staffing.roster.counts)[]) {
    out.staffing.roster.counts[shift] = over(fresh.staffing.roster.counts[shift], out.staffing.roster.counts[shift]);
  }
  out.staffing.office = over(fresh.staffing.office, out.staffing.office);
  // the site office's figures for the day and the car park's (a save from before them has none)
  out.office = over(fresh.office, state.office);
  out.carPark = over(fresh.carPark, state.carPark);
  // the weather plan (a save from before weather has none: the system plans from the day it is loaded), and the safety record
  out.weather = over(fresh.weather, state.weather);
  out.safety = over(fresh.safety, state.safety);
  // the Dock schedule's rebookings today (a save from before it has none), and each moved booking's first slot: one
  // that does not read right is dropped (the truck keeps the arrival it has, and nothing can be undone)
  out.appointments = over(fresh.appointments, state.appointments);
  // the heat map's traffic record: well-formed buckets only (a save from before it starts an empty one)
  out.traffic = readTraffic(state.traffic);
  // forklift services: the record (a save from before them gets a fresh stream), and each forklift's service times
  out.maintenance = readMaintenance(state.maintenance, out.seed);
  for (const t of Object.values(out.trucks)) {
    const a: unknown = t.appointment;
    if (a === undefined) continue;
    const okNum = (k: string) => isRecord(a) && typeof a[k] === 'number' && Number.isFinite(a[k]);
    if (!['bookedEta', 'bookedSpawnAt', 'changes', 'changedAt', 'free', 'fees', 'day'].every(okNum)) delete t.appointment;
  }
  out.safety.accidentDays = out.safety.accidentDays.filter((d) => typeof d === 'number' && Number.isFinite(d));
  if (!isWeatherKind(out.weather.current)) out.weather.current = 'clear';
  out.weather.spells = out.weather.spells.filter((sp) => isRecord(sp) && isWeatherKind(sp.kind) && typeof sp.from === 'number' && typeof sp.to === 'number' && typeof sp.intensity === 'number');
  // from before booked wages were kept apart: today's wages less those not booked yet, within the day's other costs
  if (!isRecord(state.economy) || typeof state.economy.wagesPaidToday !== 'number') {
    const e = out.economy;
    e.wagesPaidToday = Math.max(0, Math.min(Math.round(out.staffing.wagesToday - out.staffing.wageAccumulator), e.costsToday - e.feesToday));
  }
  out.staff = entities(state.staff);
  // from before people let go stayed on the books: someone let go in that save gets the same day of grace
  for (const m of Object.values(out.staff)) m.dismissedAt ??= m.dismissed ? out.time : -1;
  for (const f of Object.values(out.forklifts)) {
    f.driverId ??= null;
    f.chargeAfterJob ??= false;
    f.holdX ??= null;
    for (const k of ['serviceUntil', 'servicedAt', 'serviceAt'] as const) if (f[k] !== undefined && !(typeof f[k] === 'number' && Number.isFinite(f[k]))) delete f[k];
  }
  // from before clients collected the stock they left
  for (const sh of Object.values(out.shipments)) sh.collection ??= false;
  dropStaleReferences(out);
  // a decision saved before its paid option carried a price: read it off the label ("Repair now · $800")
  for (const ev of out.events) for (const o of ev.options) if (o.cost === undefined) {
    const m = /·\s*\$([\d,]+)/.exec(o.label);
    if (m) o.cost = Number(m[1]!.replace(/,/g, ''));
  }
  out.schema = SAVE.version;
  if (isRecord(state.contracts)) {
    out.contracts = over(emptyContracts(out.time), state.contracts);
    // from when the bigger clients asked for 82% or 85% of their last 10 (really 9 of 10, and a renewal kept it):
    // a share between whole shipments comes down to the count below it, 8 of 10, as every tier asks now
    for (const c of [...Object.values(out.contracts.active), ...out.contracts.offers]) {
      if (isRecord(c?.terms) && typeof c.terms.sla === 'number') c.terms.sla = Math.floor(c.terms.sla * SLA.window + 1e-9) / SLA.window;
    }
    // from before a site's opening clients gave it twelve hours to settle in: what they judged in those hours no
    // longer counts, so a client warned then starts afresh once judging begins
    for (const c of Object.values(out.contracts.active)) {
      if (c?.starter && typeof c.signedAt === 'number' && out.time < judgedFrom(c)) {
        c.record = [];
        c.warnedAt = -1;
        c.sinceWarning = 0;
      }
    }
  } else {
    // a save from before contracts: the site's opening clients take over its traffic
    out.contracts = emptyContracts(out.time);
    signStarters(out, siteId);
    adoptShipments(out);
  }
  const L = syncLayoutState(out);
  ensureTractor(out); // a save from before the tractor existed, with the upgrade bought
  // a save from before staff existed: a checker for every door, and the shift on the clock is already at work
  if (!isRecord(state.staff)) {
    out.staffing = emptyStaffing(L.docks.length);
    crewAtPosts(out, L);
  }
  ensureSkills(out); // a save from before traits and experience
  // from before a bay kept its number as the car park grew (1.5.0): a car in row C stays where it was
  for (const m of Object.values(out.staff)) if (typeof m.bay === 'number' && m.bay >= 0) m.bay = bayFromBefore(out.upgrades.carPark ?? 0, m.bay);
  assignBays(out); // a save from before the car park: the people on site have their cars in it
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
    const others = Array.isArray(raw.others) ? raw.others : [];
    return {
      slot,
      savedAt: raw.savedAt ?? '',
      day: st.day ?? 1,
      clock: st.time,
      cash: st.economy?.cash ?? 0,
      level: st.progress?.level ?? 1,
      version: raw.version ?? 0,
      sites: 1 + others.length,
      siteId: typeof st.siteId === 'string' ? st.siteId : 'southfield',
      devToolsUsed: [st, ...others].some((s) => s?.progress?.devToolsUsed === true),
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
  // a tab still playing this career must not write it back
  claimSlot(slot, 'deleted');
  flushSaves();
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
  // a tab still playing the career it replaced must not write it back over the import
  claimSlot(slot, 'replaced');
  flushSaves();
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
