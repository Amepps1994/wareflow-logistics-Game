import type { GameState } from '../../../types/game';
import type { SimContext } from '../context';

/** What a command reports back: shown next to the cursor or in a toast. */
export interface CommandResult {
  ok: boolean;
  message: string;
}

export const ok = (message: string): CommandResult => ({ ok: true, message });
export const fail = (message: string): CommandResult => ({ ok: false, message });

/** Access to the live simulation for a group of commands. */
export interface CommandEnv {
  /** The current state (a fresh read each call: the network may have switched sites). */
  S: () => GameState;
  /** A simulation context for systems helpers (effects go to the simulation's queue). */
  ctx: () => SimContext;
}
