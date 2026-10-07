/**
 * useSim — read derived values from the live simulation.
 *
 * The simulation mutates its state in place; the game store only bumps a
 * version number (~8×/s while running, and after every command). This hook
 * re-runs the selector on each bump and re-renders the component only when
 * the selected value actually changed (shallow compare by default), so the
 * HUD stays cheap no matter how many vehicles are moving.
 */
import { useEffect, useReducer, useRef } from 'react';
import { useGameStore } from '../stores/gameStore';
import type { GameState } from '../types/game';
import type { Network } from '../game/simulation/Network';

export function shallowEqual(a: unknown, b: unknown): boolean {
  if (Object.is(a, b)) return true;
  if (typeof a !== 'object' || typeof b !== 'object' || !a || !b) return false;
  if (Array.isArray(a)) {
    if (!Array.isArray(b) || a.length !== b.length) return false;
    for (let i = 0; i < a.length; i++) if (!Object.is(a[i], b[i])) return false;
    return true;
  }
  const ka = Object.keys(a as object);
  const kb = Object.keys(b as object);
  if (ka.length !== kb.length) return false;
  for (const k of ka) if (!Object.is((a as Record<string, unknown>)[k], (b as Record<string, unknown>)[k])) return false;
  return true;
}

/** Arrays of plain objects compared row by row (each row shallowly). */
export function rowsEqual(a: unknown, b: unknown): boolean {
  if (!Array.isArray(a) || !Array.isArray(b)) return shallowEqual(a, b);
  if (a.length !== b.length) return false;
  for (let i = 0; i < a.length; i++) if (!shallowEqual(a[i], b[i])) return false;
  return true;
}

/** Deep structural equality for small JSON-like values. */
export function deepEqual(a: unknown, b: unknown): boolean {
  if (Object.is(a, b)) return true;
  if (typeof a !== 'object' || typeof b !== 'object' || !a || !b) return false;
  if (Array.isArray(a) !== Array.isArray(b)) return false;
  const ka = Object.keys(a as object);
  const kb = Object.keys(b as object);
  if (ka.length !== kb.length) return false;
  for (const k of ka) if (!deepEqual((a as Record<string, unknown>)[k], (b as Record<string, unknown>)[k])) return false;
  return true;
}

/** Like useSim, but the selector sees the whole site network (every open site). */
export function useNetwork<T>(selector: (n: Network) => T, eq: (a: T, b: T) => boolean = shallowEqual as (a: T, b: T) => boolean): T {
  const network = useGameStore((s) => s.network);
  const [, force] = useReducer((x: number) => x + 1, 0);
  const selRef = useRef(selector);
  selRef.current = selector;
  const eqRef = useRef(eq);
  eqRef.current = eq;
  const value = selector(network);
  const valRef = useRef(value);
  valRef.current = value;
  useEffect(
    () =>
      useGameStore.subscribe((st, prev) => {
        if (st.version === prev.version && st.network === prev.network) return;
        const next = selRef.current(st.network);
        if (!eqRef.current(valRef.current, next)) force();
      }),
    [],
  );
  return value;
}

export function useSim<T>(selector: (s: GameState) => T, eq: (a: T, b: T) => boolean = shallowEqual as (a: T, b: T) => boolean): T {
  const sim = useGameStore((s) => s.sim);
  const [, force] = useReducer((x: number) => x + 1, 0);
  const selRef = useRef(selector);
  selRef.current = selector;
  const eqRef = useRef(eq);
  eqRef.current = eq;
  const value = selector(sim.state);
  const valRef = useRef(value);
  valRef.current = value;
  useEffect(
    () =>
      useGameStore.subscribe((st, prev) => {
        if (st.version === prev.version && st.sim === prev.sim) return;
        const next = selRef.current(st.sim.state);
        if (!eqRef.current(valRef.current, next)) force();
      }),
    [],
  );
  return value;
}
