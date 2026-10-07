/**
 * Game store: owns the Simulation instance and a version counter.
 *
 * The simulation state is mutated in place by the fixed-step loop; React only
 * learns about it through `version`, which the loop bumps a few times per
 * second and every command bumps immediately. Components read derived values
 * with `useSim(selector)` (see hooks/useSim) so dozens of moving vehicles do
 * not re-render the HUD on every frame.
 */
import { create } from 'zustand';
import type { GameState } from '../types/game';
import { Simulation, type GameSpeed } from '../game/simulation/Simulation';
import { createCommands, type Commands, type CommandResult } from '../game/simulation/commands';
import { createInitialState, syncLayoutState } from '../game/simulation/createInitialState';

export interface GameStore {
  sim: Simulation;
  commands: Commands;
  version: number;
  speed: GameSpeed;
  /** Speed to restore when unpausing. */
  resumeSpeed: Exclude<GameSpeed, 0>;
  /** False while the title screen is shown (the world idles in the background). */
  started: boolean;
  /** Incremented when a different game is loaded (renderer resets views). */
  session: number;
  bump: () => void;
  setSpeed: (speed: GameSpeed) => void;
  togglePause: () => void;
  newGame: (opts: { tutorial: boolean; seed?: number }) => void;
  loadState: (state: GameState) => void;
  setStarted: (started: boolean) => void;
}

function makeSim(state: GameState): { sim: Simulation; commands: Commands } {
  syncLayoutState(state);
  const sim = new Simulation(state);
  return { sim, commands: createCommands(sim) };
}

const initial = makeSim(createInitialState({ tutorial: true }));

export const useGameStore = create<GameStore>((set, get) => ({
  sim: initial.sim,
  commands: initial.commands,
  version: 0,
  speed: 1,
  resumeSpeed: 1,
  started: false,
  session: 0,
  bump: () => set((s) => ({ version: s.version + 1 })),
  setSpeed: (speed) => {
    const sim = get().sim;
    sim.speed = speed;
    set((s) => ({ speed, resumeSpeed: speed === 0 ? s.resumeSpeed : speed, version: s.version + 1 }));
  },
  togglePause: () => {
    const { speed, resumeSpeed, setSpeed } = get();
    setSpeed(speed === 0 ? resumeSpeed : 0);
  },
  newGame: (opts) => {
    const { sim, commands } = makeSim(createInitialState(opts));
    sim.speed = get().speed === 0 ? 1 : get().speed;
    set((s) => ({ sim, commands, version: s.version + 1, session: s.session + 1, speed: sim.speed, started: true }));
  },
  loadState: (state) => {
    const { sim, commands } = makeSim(state);
    sim.speed = 1;
    set((s) => ({ sim, commands, version: s.version + 1, session: s.session + 1, speed: 1, resumeSpeed: 1, started: true }));
  },
  setStarted: (started) => set({ started }),
}));

/** Run a command and bump the version so the HUD refreshes immediately. */
export function runCommand<K extends keyof Commands>(
  name: K,
  ...args: Commands[K] extends (...a: infer A) => unknown ? A : never
): CommandResult {
  const store = useGameStore.getState();
  const fn = store.commands[name] as unknown as (...a: unknown[]) => CommandResult;
  const result = fn(...(args as unknown[]));
  store.bump();
  return result;
}

export const getSim = () => useGameStore.getState().sim;
export const getState = () => useGameStore.getState().sim.state;
