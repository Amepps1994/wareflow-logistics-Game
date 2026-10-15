/**
 * UI store: selection, hover, panels, menus, toasts and camera requests.
 * None of this is simulation state; only `settings` is persisted.
 */
import { create } from 'zustand';
import type { EntityRef, NotificationLink, NotificationSeverity } from '../types/game';
import { DEFAULT_SETTINGS, loadSettings, storeSettings, type UiSettings } from '../game/save/saveSystem';

export interface MenuItem {
  id: string;
  label: string;
  hint?: string;
  icon?: string;
  danger?: boolean;
  disabled?: boolean;
  run: () => void;
}

export interface ContextMenuState {
  x: number;
  y: number;
  title: string;
  subtitle?: string;
  items: MenuItem[];
}

export interface Toast {
  id: number;
  severity: NotificationSeverity;
  title: string;
  body?: string;
  entity?: EntityRef | null;
  /** Panel it opens, when it is about something other than an object in the world. */
  link?: NotificationLink;
  /** Site the alert comes from, when it is not the one on screen. */
  siteId?: string | null;
  createdAt: number;
}

export type CameraRequest =
  | { kind: 'focus'; entity: EntityRef; follow?: boolean; seq: number }
  | { kind: 'reset'; seq: number }
  | { kind: 'zoom'; factor: number; seq: number }
  | { kind: 'rotate'; dir: 1 | -1; seq: number }
  | { kind: 'overview'; seq: number }
  | { kind: 'point'; x: number; z: number; zoom?: number; seq: number };

/** Omit that distributes over a union (plain Omit collapses it to the shared keys). */
type DistributiveOmit<T, K extends PropertyKey> = T extends unknown ? Omit<T, K> : never;
export type CameraRequestInput = DistributiveOmit<CameraRequest, 'seq'>;

export type RightTab = 'overview' | 'contracts' | 'stock' | 'staff' | 'upgrades' | 'performance';
export type FleetTab = 'docks' | 'forklifts' | 'trucks';
export type Overlay = 'none' | 'search' | 'notifications' | 'settings' | 'help' | 'site' | 'profile' | 'goals';

/** Full HUD, or the clean Warehouse View with the panels hidden. */
export type HudMode = 'full' | 'clean';

/** Why the player came back to the main menu, when it should say so: 'replay' after "Replay the guided shift". Session only. */
export type TitleHint = 'replay';

export interface HudInsets {
  left: number;
  right: number;
  top: number;
  bottom: number;
}

export interface UiStore {
  selection: EntityRef | null;
  hover: EntityRef | null;
  /** Shipment shown in the tracking panel. */
  trackedShipment: string | null;
  /** The player chose it (the arrows, a click on it, a search, a notice): it stays once done instead of moving on to the next one under way. */
  trackPicked: boolean;
  rightTab: RightTab;
  fleetTab: FleetTab;
  contextMenu: ContextMenuState | null;
  toasts: Toast[];
  settings: UiSettings;
  following: boolean;
  camera: CameraRequest | null;
  overlay: Overlay;
  debugOpen: boolean;
  /** 'clean' hides the panels (KPIs, goals, operations, fleet, tracking) and keeps the warehouse, speed, alerts and decisions. */
  hudMode: HudMode;
  rightCollapsed: boolean;
  /** Fleet table collapsed to its header. */
  bottomCollapsed: boolean;
  /** Shipment tracking collapsed to its header. */
  trackCollapsed: boolean;
  insets: HudInsets;
  /** Last command feedback shown near the cursor. */
  ping: { x: number; y: number; text: string; ok: boolean; seq: number } | null;
  /** One line the title screen shows above its options; cleared when a game starts. */
  titleHint: TitleHint | null;
  select: (ref: EntityRef | null) => void;
  setHover: (ref: EntityRef | null) => void;
  /** Show a shipment in the tracking panel; `picked` is false when the game chose it rather than the player, or it only follows a selection. */
  trackShipment: (id: string | null, picked?: boolean) => void;
  setRightTab: (t: RightTab) => void;
  /** Show a tab of the operations panel: clears the selection, expands the panel and leaves the clean view. */
  openTab: (t: RightTab) => void;
  setFleetTab: (t: FleetTab) => void;
  openContextMenu: (m: ContextMenuState | null) => void;
  pushToast: (t: Omit<Toast, 'id' | 'createdAt'>) => void;
  dismissToast: (id: number) => void;
  updateSettings: (patch: Partial<UiSettings>) => void;
  setFollowing: (on: boolean) => void;
  requestCamera: (req: CameraRequestInput) => void;
  setOverlay: (o: Overlay) => void;
  toggleDebug: () => void;
  setHudMode: (m: HudMode) => void;
  toggleHudMode: () => void;
  setRightCollapsed: (v: boolean) => void;
  setBottomCollapsed: (v: boolean) => void;
  setTrackCollapsed: (v: boolean) => void;
  setInsets: (i: HudInsets) => void;
  showPing: (x: number, y: number, text: string, ok: boolean) => void;
  setTitleHint: (hint: TitleHint | null) => void;
}

let toastSeq = 1;
let camSeq = 1;
let pingSeq = 1;

export const useUiStore = create<UiStore>((set, get) => ({
  selection: null,
  hover: null,
  trackedShipment: 'SHP-78466',
  trackPicked: false,
  rightTab: 'overview',
  fleetTab: 'docks',
  contextMenu: null,
  toasts: [],
  settings: typeof window === 'undefined' ? DEFAULT_SETTINGS : loadSettings(),
  following: false,
  camera: null,
  overlay: 'none',
  debugOpen: false,
  hudMode: 'full',
  rightCollapsed: false,
  bottomCollapsed: false,
  trackCollapsed: false,
  insets: { left: 16, right: 380, top: 72, bottom: 190 },
  ping: null,
  titleHint: null,
  select: (ref) => {
    const cur = get().selection;
    if (cur && ref && cur.kind === ref.kind && cur.id === ref.id) return;
    set({ selection: ref, following: ref ? get().following && !!cur && cur.kind === ref.kind && cur.id === ref.id : false });
  },
  setHover: (ref) => {
    const cur = get().hover;
    if (cur === ref || (cur && ref && cur.kind === ref.kind && cur.id === ref.id)) return;
    set({ hover: ref });
  },
  trackShipment: (id, picked = true) => set({ trackedShipment: id, trackPicked: id !== null && picked }),
  setRightTab: (rightTab) => set({ rightTab }),
  openTab: (rightTab) => set({ rightTab, selection: null, following: false, rightCollapsed: false, hudMode: 'full' }),
  setFleetTab: (fleetTab) => set({ fleetTab }),
  openContextMenu: (contextMenu) => set({ contextMenu }),
  pushToast: (t) => {
    const toast: Toast = { ...t, id: toastSeq++, createdAt: performance.now() };
    set((s) => ({ toasts: [...s.toasts.slice(-3), toast] }));
  },
  dismissToast: (id) => set((s) => ({ toasts: s.toasts.filter((t) => t.id !== id) })),
  updateSettings: (patch) => {
    const settings = { ...get().settings, ...patch };
    storeSettings(settings);
    set({ settings });
  },
  setFollowing: (following) => set({ following }),
  requestCamera: (req) => set({ camera: { ...req, seq: camSeq++ } }),
  setOverlay: (overlay) => set({ overlay }),
  toggleDebug: () => set((s) => ({ debugOpen: !s.debugOpen })),
  setHudMode: (hudMode) => set({ hudMode }),
  toggleHudMode: () => set((s) => ({ hudMode: s.hudMode === 'clean' ? 'full' : 'clean' })),
  setRightCollapsed: (rightCollapsed) => set({ rightCollapsed }),
  setBottomCollapsed: (bottomCollapsed) => set({ bottomCollapsed }),
  setTrackCollapsed: (trackCollapsed) => set({ trackCollapsed }),
  setInsets: (insets) => {
    const cur = get().insets;
    if (cur.left === insets.left && cur.right === insets.right && cur.top === insets.top && cur.bottom === insets.bottom) return;
    set({ insets });
  },
  showPing: (x, y, text, ok) => set({ ping: { x, y, text, ok, seq: pingSeq++ } }),
  setTitleHint: (titleHint) => set({ titleHint }),
}));
