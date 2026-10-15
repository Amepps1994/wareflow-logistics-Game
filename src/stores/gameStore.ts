/**
 * Game store: owns the site Network and a version counter.
 *
 * Every open site's simulation state is mutated in place by the fixed-step
 * loop; React only learns about it through `version`, which the loop bumps a
 * few times per second and every command bumps immediately. Components read
 * derived values with `useSim(selector)` (the site on screen) or
 * `useNetwork(selector)` (all sites), so dozens of moving vehicles do not
 * re-render the HUD on every frame.
 *
 * `sim` and `commands` always point at the site on screen; switching sites
 * swaps them and bumps `session` so the world view rebuilds.
 */
import { create } from 'zustand';
import type { GameState } from '../types/game';
import type { GameSpeed, Simulation } from '../game/simulation/Simulation';
import { Network, type NetworkResult } from '../game/simulation/Network';
import { createCommands, type Commands, type CommandResult } from '../game/simulation/commands';
import { createInitialState, syncLayoutState, type NewGameOptions } from '../game/simulation/createInitialState';
import type { SiteId } from '../game/config/sites';
import type { SlotClaim } from '../game/save/saveSystem';

export interface GameStore {
  network: Network;
  /** Simulation of the site on screen. */
  sim: Simulation;
  /** Commands for the site on screen. */
  commands: Commands;
  siteId: SiteId;
  version: number;
  speed: GameSpeed;
  /** Speed to restore when unpausing. */
  resumeSpeed: Exclude<GameSpeed, 0>;
  /** False while the title screen is shown (the world idles in the background). */
  started: boolean;
  /** Incremented when the world on screen changes (new game, load, site switch). */
  session: number;
  /**
   * "Replay the guided shift": a practice run that takes no save slot and saves
   * nothing, so the career it came from (still the active slot) stays what
   * Continue resumes. Cleared by every other new game and every load.
   */
  practice: boolean;
  /**
   * Another browser tab has claimed this career's slot (see saveSystem.claimSlot), and what it did: opened the
   * career, which it saves now, or replaced or deleted it. This tab saves nothing more. Null while this tab owns it.
   */
  openElsewhere: SlotClaim | null;
  bump: () => void;
  setSpeed: (speed: GameSpeed) => void;
  togglePause: () => void;
  /** A new career (or a practice run) in the small van unit; without `seed` it gets a random one. */
  newGame: (opts: { tutorial: boolean; seed?: number; practice?: boolean; start?: NewGameOptions['start'] }) => void;
  /** Load a single-site game (older saves) or the site on screen of a network. */
  loadState: (state: GameState) => void;
  loadNetwork: (states: GameState[], activeId: string) => void;
  setStarted: (started: boolean) => void;
  switchSite: (id: SiteId) => void;
  openSite: (id: SiteId) => NetworkResult;
  /** Another tab has claimed this career's slot: stop saving here and pause. */
  markOpenElsewhere: (why: SlotClaim) => void;
}

function attach(network: Network) {
  for (const st of network.states) syncLayoutState(st);
  const sim = network.active;
  return { network, sim, commands: createCommands(sim), siteId: network.activeId };
}

/**
 * A seed for a new career, so no two careers (New game, Quick start, Start
 * over) replay the same crew, stock and opening incidents. In 1..2^31-2, which
 * mulberry32 and the per-site seeds derived from it (Network.openSite) take
 * without precision loss. Tests, scripts and the idle world behind the title
 * screen pass or default to a fixed seed and stay deterministic.
 */
function randomSeed(): number {
  const a = new Uint32Array(1);
  globalThis.crypto?.getRandomValues?.(a);
  return ((a[0] || Math.floor(Math.random() * 2 ** 31)) % 2147483646) + 1;
}

const initial = attach(new Network([createInitialState({ tutorial: true, start: 'unit' })]));

export const useGameStore = create<GameStore>((set, get) => ({
  ...initial,
  version: 0,
  speed: 1,
  resumeSpeed: 1,
  started: false,
  session: 0,
  practice: false,
  openElsewhere: null,
  bump: () => set((s) => ({ version: s.version + 1 })),
  setSpeed: (speed) => {
    get().network.speed = speed;
    set((s) => ({ speed, resumeSpeed: speed === 0 ? s.resumeSpeed : speed, version: s.version + 1 }));
  },
  togglePause: () => {
    const { speed, resumeSpeed, setSpeed } = get();
    setSpeed(speed === 0 ? resumeSpeed : 0);
  },
  newGame: (opts) => {
    const next = attach(new Network([createInitialState({ ...opts, start: opts.start ?? 'unit', seed: opts.seed ?? randomSeed() })]));
    // a guided first shift starts at 1x, whatever speed the last game ran at
    const last = get().speed;
    const speed = opts.tutorial || last === 0 ? 1 : last;
    next.network.speed = speed;
    set((s) => ({ ...next, version: s.version + 1, session: s.session + 1, speed, resumeSpeed: speed, started: true, practice: !!opts.practice, openElsewhere: null }));
  },
  loadState: (state) => get().loadNetwork([state], state.siteId),
  loadNetwork: (states, activeId) => {
    const next = attach(new Network(states, activeId));
    next.network.speed = 1;
    set((s) => ({ ...next, version: s.version + 1, session: s.session + 1, speed: 1, resumeSpeed: 1, started: true, practice: false, openElsewhere: null }));
  },
  setStarted: (started) => set({ started }),
  switchSite: (id) => {
    const { network } = get();
    if (!network.switchTo(id)) return;
    const sim = network.active;
    set((s) => ({ sim, commands: createCommands(sim), siteId: id, version: s.version + 1, session: s.session + 1 }));
  },
  openSite: (id) => {
    const { network } = get();
    const r = network.openSite(id);
    if (r.ok) get().switchSite(id);
    else get().bump();
    return r;
  },
  markOpenElsewhere: (why) => {
    get().setSpeed(0);
    set({ openElsewhere: why });
  },
}));

/** Run a command on the site on screen and bump the version so the HUD refreshes. */
export function runCommand<K extends keyof Commands>(
  name: K,
  ...args: Commands[K] extends (...a: infer A) => unknown ? A : never
): CommandResult {
  const store = useGameStore.getState();
  const fn = store.commands[name] as unknown as (...a: unknown[]) => CommandResult;
  const result = fn(...(args as unknown[]));
  // purchases and repairs change the company's cash: share it with every site
  store.network.spread(store.sim.state);
  store.bump();
  return result;
}

export const getSim = () => useGameStore.getState().sim;
export const getState = () => useGameStore.getState().sim.state;
export const getNetwork = () => useGameStore.getState().network;
