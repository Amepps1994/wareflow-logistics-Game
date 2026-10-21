/**
 * UI store: selection, hover, panels, menus, toasts and camera requests.
 * None of this is simulation state; only `settings` is persisted.
 */
import { create } from 'zustand';
import type { EntityRef, NotificationLink, NotificationSeverity } from '../types/game';
import { DEFAULT_SETTINGS, loadSettings, storeSettings, type UiSettings } from '../game/save/saveSystem';
import { setVestPalette } from '../game/config/staff';
import { setShortcutLetters } from '../hooks/useKeyLabels';
import type { DecisionNote } from '../game/ui-model/dayReport';

/** Settings that modules outside React read directly: the vest colours (the world and the Staff tab) and the shortcut letters. */
function applySettings(settings: UiSettings): void {
  setVestPalette(settings.vestPalette === 'distinct');
  setShortcutLetters(settings.keybinds);
}

function initialSettings(): UiSettings {
  const settings = typeof window === 'undefined' ? DEFAULT_SETTINGS : loadSettings();
  applySettings(settings);
  return settings;
}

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
  /** The Operations view, or back from it to the view the player came from (render/operationsView). */
  | { kind: 'operations'; seq: number }
  | { kind: 'point'; x: number; z: number; zoom?: number; seq: number };

/** Omit that distributes over a union (plain Omit collapses it to the shared keys). */
type DistributiveOmit<T, K extends PropertyKey> = T extends unknown ? Omit<T, K> : never;
export type CameraRequestInput = DistributiveOmit<CameraRequest, 'seq'>;

/** schedule, the Dock schedule, has no tab of its own: the Contracts page, a dock, the trucks list and B open it. */
export type RightTab = 'overview' | 'contracts' | 'stock' | 'staff' | 'upgrades' | 'performance' | 'schedule';
/** Each page's name, as on its tab along the top of the screen. */
export const TAB_LABEL: Record<RightTab, string> = {
  overview: 'Overview',
  contracts: 'Contracts',
  stock: 'Stock',
  staff: 'Staff',
  upgrades: 'Upgrades',
  performance: 'Performance',
  schedule: 'Dock schedule',
};
export type FleetTab = 'docks' | 'forklifts' | 'trucks';
export type Overlay = 'none' | 'search' | 'notifications' | 'settings' | 'help' | 'site' | 'profile' | 'goals';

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
  /** The Operations view is on (the renderer says so; not saved). */
  operations: boolean;
  /** The traffic heat map on the warehouse floor (ui-model/traffic; off at the start of every session). */
  heatmap: boolean;
  /** Upgrades bought this session, for the day report's look at what they were expected to ease (not saved). */
  decisions: DecisionNote[];
  camera: CameraRequest | null;
  overlay: Overlay;
  debugOpen: boolean;
  /**
   * Whether the page of a tab along the top is open (`rightTab` names it). Closed, the screen keeps only the warehouse,
   * the top bar and tabs, the camera bar, alerts and the cards that need the player now (decisions, the guided shift, a
   * new level, the day's report); a selection still opens its details. The Overview page is the dashboard: the headline
   * numbers, what needs attention, today's target, the docks, forklifts and trucks, shipment tracking and the next goals.
   */
  pageOpen: boolean;
  rightCollapsed: boolean;
  /** Decision cards the player folded to their title and timer (still counting down; not saved). */
  foldedEvents: string[];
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
  /** Open a tab's page: clears the selection and expands the panel. */
  openTab: (t: RightTab) => void;
  /** Close the open page (a selection keeps its details). */
  closePage: () => void;
  /** Close the open page, or open the last one again (V). */
  togglePage: () => void;
  /** Nothing open and nothing selected, with Overview the tab V opens: a game starting or loading. */
  resetPages: () => void;
  /** Show a shipment in shipment tracking: opens the Overview page it is on in place of any details. */
  showTracking: (id: string) => void;
  setFleetTab: (t: FleetTab) => void;
  openContextMenu: (m: ContextMenuState | null) => void;
  pushToast: (t: Omit<Toast, 'id' | 'createdAt'>) => void;
  dismissToast: (id: number) => void;
  updateSettings: (patch: Partial<UiSettings>) => void;
  setFollowing: (on: boolean) => void;
  setOperations: (on: boolean) => void;
  setHeatmap: (on: boolean) => void;
  noteDecision: (n: DecisionNote) => void;
  requestCamera: (req: CameraRequestInput) => void;
  setOverlay: (o: Overlay) => void;
  toggleDebug: () => void;
  setRightCollapsed: (v: boolean) => void;
  /** Fold a decision card to its title and timer, or open it again. */
  setEventFolded: (id: string, folded: boolean) => void;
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
  settings: initialSettings(),
  following: false,
  operations: false,
  heatmap: false,
  decisions: [],
  camera: null,
  overlay: 'none',
  debugOpen: false,
  pageOpen: false,
  rightCollapsed: false,
  foldedEvents: [],
  insets: { left: 16, right: 380, top: 72, bottom: 0 },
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
  openTab: (rightTab) => set({ rightTab, pageOpen: true, selection: null, following: false, rightCollapsed: false }),
  closePage: () => set({ pageOpen: false }),
  togglePage: () => (get().pageOpen ? get().closePage() : get().openTab(get().rightTab)),
  resetPages: () => set({ rightTab: 'overview', pageOpen: false, selection: null, following: false, rightCollapsed: false }),
  showTracking: (id) => set({ trackedShipment: id, trackPicked: true, rightTab: 'overview', pageOpen: true, selection: null, following: false, rightCollapsed: false }),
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
    applySettings(settings);
    set({ settings });
  },
  setFollowing: (following) => set({ following }),
  noteDecision: (n) => set((u) => ({ decisions: [...u.decisions, n].slice(-12) })),
  setHeatmap: (heatmap) => set({ heatmap }),
  setOperations: (operations) => {
    if (get().operations !== operations) set({ operations });
  },
  requestCamera: (req) => set({ camera: { ...req, seq: camSeq++ } }),
  setOverlay: (overlay) => set({ overlay }),
  toggleDebug: () => set((s) => ({ debugOpen: !s.debugOpen })),
  setRightCollapsed: (rightCollapsed) => set({ rightCollapsed }),
  setEventFolded: (id, folded) => set((u) => ({ foldedEvents: folded ? [...u.foldedEvents.filter((x) => x !== id), id].slice(-20) : u.foldedEvents.filter((x) => x !== id) })),
  setInsets: (insets) => {
    const cur = get().insets;
    if (cur.left === insets.left && cur.right === insets.right && cur.top === insets.top && cur.bottom === insets.bottom) return;
    set({ insets });
  },
  showPing: (x, y, text, ok) => set({ ping: { x, y, text, ok, seq: pingSeq++ } }),
  setTitleHint: (titleHint) => set({ titleHint }),
}));

/** The tab whose page is on screen: open, expanded and not covered by a selection's details. */
export function shownPage(u: UiStore): RightTab | null {
  return u.pageOpen && u.selection === null && !u.rightCollapsed ? u.rightTab : null;
}
