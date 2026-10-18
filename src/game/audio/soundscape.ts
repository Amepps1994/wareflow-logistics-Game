/**
 * The soundscape: how loud each continuous sound should be for the view on
 * screen. Pure (state + camera in, levels out) so it runs in tests.
 *
 * - engine: trucks with their engines running, near the camera. Moving trucks
 *   count fully, trucks idling at the gate or in staging a little less, trucks
 *   at a dock (refrigeration units and idling while the crew works) least.
 * - forklift: forklifts that are driving or lifting, near the camera; louder
 *   when zoomed in, since they are small and inside the building.
 * - ambience: the yard's background, always there, a little louder when
 *   zoomed out over the whole site.
 *
 * Contributions fall off with distance from the camera's look-at point (full
 * within 15 m, gone by 70 m) and grow as the camera zooms in. Sums are
 * soft-saturated, so ten trucks are louder than one but never clip. When the
 * game is paused nothing moves, so engines and forklifts fall silent and only
 * the ambience remains.
 */
import type { GameState, TruckStatus } from '../../types/game';
import type { LoopLevels } from './samples';

export interface ListenerView {
  /** Camera look-at point on the ground. */
  x: number;
  z: number;
  /** Camera zoom (1 ≈ default view, larger is closer). */
  zoom: number;
}

export const SOUNDSCAPE = {
  /** Full level within this distance (m) of the look-at point… */
  near: 15,
  /** …fading to nothing at this distance. */
  far: 70,
  ambienceBase: 0.35,
  /** Extra ambience at the widest zoom. */
  ambienceWide: 0.25,
};

/** Engine weight per truck status (0 = engine off or truck not on the map). */
const ENGINE: Partial<Record<TruckStatus, number>> = {
  approaching: 1,
  movingToDock: 1,
  docking: 1,
  leaving: 1,
  inTransit: 1,
  waitingAtGate: 0.6,
  queued: 0.5,
  waiting: 0.35,
  loading: 0.3,
  unloading: 0.3,
};

const clamp01 = (v: number) => Math.max(0, Math.min(1, v));

/** 1 within `near`, smoothly down to 0 at `far`. */
export function falloff(d: number): number {
  const { near, far } = SOUNDSCAPE;
  if (d <= near) return 1;
  if (d >= far) return 0;
  const t = (d - near) / (far - near);
  return 1 - t * t * (3 - 2 * t);
}

/** Closer views are louder: about 1 at the default zoom, 0.55 fully zoomed out, 1.4 zoomed right in. */
export function zoomGain(zoom: number): number {
  return Math.max(0.5, Math.min(1.4, 0.35 + 0.58 * zoom));
}

const saturate = (x: number) => 1 - Math.exp(-x);

/**
 * Loop levels for the view; `rain` is how hard it is raining (0..1, from the weather on screen: WorldRenderer passes
 * what it draws, so Settings → Weather off is silent too). Rain carries on through a pause: the sky does not stop.
 */
export function loopLevels(s: GameState, view: ListenerView, paused: boolean, rainfall = 0): LoopLevels {
  const zg = zoomGain(view.zoom);
  const wide = clamp01((1.1 - view.zoom) / (1.1 - 0.42));
  const ambience = clamp01(SOUNDSCAPE.ambienceBase + SOUNDSCAPE.ambienceWide * wide);
  const rain = clamp01(rainfall) * 0.9;
  if (paused) return { engine: 0, forklift: 0, ambience, rain };

  let engine = 0;
  for (const t of Object.values(s.trucks)) {
    if (!t.spawned || !t.pts.length) continue;
    const w = ENGINE[t.status] ?? 0;
    if (!w) continue;
    let x = 0;
    let z = 0;
    for (const p of t.pts) {
      x += p.x;
      z += p.z;
    }
    x /= t.pts.length;
    z /= t.pts.length;
    engine += w * falloff(Math.hypot(x - view.x, z - view.z));
  }

  let forklift = 0;
  for (const f of Object.values(s.forklifts)) {
    const driving = Math.abs(f.speed) > 0.3;
    const lifting = Math.abs(f.fork - f.prevFork) > 1e-3;
    if (!driving && !lifting) continue;
    forklift += (driving ? 0.8 : 0.45) * falloff(Math.hypot(f.x - view.x, f.z - view.z));
  }

  return {
    engine: clamp01(saturate(engine * 1.5 * zg)),
    forklift: clamp01(saturate(forklift * 1.4 * zg * zg)),
    ambience,
    rain,
  };
}
