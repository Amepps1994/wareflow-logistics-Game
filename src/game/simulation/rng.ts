import type { GameState } from '../../types/game';

/**
 * Deterministic RNG (mulberry32). The generator state lives inside GameState so
 * a saved game continues with the same random sequence, and the same seed and
 * inputs replay identically at any time scale.
 */
export function nextRandom(state: GameState): number {
  let t = (state.rng = (state.rng + 0x6d2b79f5) | 0);
  t = Math.imul(t ^ (t >>> 15), t | 1);
  t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
}

export const rand = (s: GameState, lo = 0, hi = 1) => lo + (hi - lo) * nextRandom(s);
export const randInt = (s: GameState, lo: number, hi: number) => Math.floor(rand(s, lo, hi + 1));
export const chance = (s: GameState, p: number) => nextRandom(s) < p;

export function pick<T>(s: GameState, items: readonly T[]): T {
  return items[Math.floor(nextRandom(s) * items.length)]!;
}

export function weightedPick<T>(s: GameState, items: readonly T[], weight: (t: T) => number): T {
  const total = items.reduce((a, it) => a + Math.max(0, weight(it)), 0);
  if (total <= 0) return pick(s, items);
  let r = nextRandom(s) * total;
  for (const it of items) {
    r -= Math.max(0, weight(it));
    if (r <= 0) return it;
  }
  return items[items.length - 1]!;
}
