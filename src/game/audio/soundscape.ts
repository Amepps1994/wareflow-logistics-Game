/**
 * The soundscape: what the view on screen should sound like. Pure (state +
 * camera in, levels and voices out) so it runs in tests.
 *
 * Two layers:
 * - The bed: three continuous loops whose levels follow the view.
 *   engine: trucks with their engines running, near the camera. Moving trucks
 *   count fully, trucks idling at the gate or in staging a little less, trucks
 *   at a dock (refrigeration units and idling while the crew works) least.
 *   forklift: forklifts that are driving or lifting, near the camera; louder
 *   when zoomed in, since they are small and inside the building.
 *   ambience: the yard's background, always there, a little louder when
 *   zoomed out over the whole site.
 *   rain and roof: the rain on the yard, and the rain drumming on the
 *   warehouse's metal roof, which takes over as the view goes inside (the
 *   roof lifted away over the building): the same weather, heard from under it.
 *   conveyor: the rollers running under loads on the conveyors near the view,
 *   held low so a large hub's lines never drown the rest.
 * - The voices: the few loudest vehicles of each kind near the look-at point
 *   get a loop of their own, panned to where they are on screen and pitched
 *   by their speed, so a forklift crossing the view is heard crossing it and
 *   a truck pulling away is heard working harder. A vehicle with a voice
 *   counts for less in the bed, which keeps carrying the distant mass.
 *
 * Contributions fall off with distance from the camera's look-at point (full
 * within 15 m, gone by 70 m) and grow as the camera zooms in. Sums are
 * soft-saturated, so ten trucks are louder than one but never clip. When the
 * game is paused nothing moves, so engines and forklifts fall silent and only
 * the ambience remains.
 */
import type { GameState, TruckStatus } from '../../types/game';
import type { LoopLevels } from './samples';
import { getLayout } from '../layout/siteLayout';
import { conveyorDocks, conveyorNet, pointAt } from '../layout/conveyors';

export interface ListenerView {
  /** Camera look-at point on the ground. */
  x: number;
  z: number;
  /** Camera zoom (1 ≈ default view, larger is closer). */
  zoom: number;
  /** The camera's yaw (CameraRig.yaw): which way is screen-right on the ground, for panning. Front-on when missing. */
  yaw?: number;
  /** How far the view is inside the warehouse (0 outside, 1 looking into it with the roof lifted away). */
  indoor?: number;
}

export const SOUNDSCAPE = {
  /** Full level within this distance (m) of the look-at point… */
  near: 15,
  /** …fading to nothing at this distance. */
  far: 70,
  ambienceBase: 0.35,
  /** Extra ambience at the widest zoom. */
  ambienceWide: 0.25,
  /** Voices of each kind at once (one loop source each). */
  voices: 3,
  /** A vehicle below this weight gets no voice of its own. */
  voiceFloor: 0.08,
  /** How much a vehicle with a voice still adds to the bed. */
  voiced: 0.3,
  /** Metres from the look-at point to the edge of the stereo field at zoom 1 (the field shrinks as the view zooms in). */
  panReach: 46,
  /** How much of the rain on the yard is still heard fully inside, and how much of the roof's drumming outside. */
  rainIndoor: 0.45,
  roofOutdoor: 0.25,
  /** Each moving load's share of the conveyor loop, and the most the loop reaches however many there are. */
  conveyorPerLoad: 0.22,
  conveyorMax: 0.6,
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

/** Truck statuses in which the engine is only idling (a lower, steadier note). */
const IDLING = new Set<TruckStatus>(['waitingAtGate', 'queued', 'waiting', 'loading', 'unloading']);

const clamp01 = (v: number) => Math.max(0, Math.min(1, v));
const clamp = (v: number, lo: number, hi: number) => Math.max(lo, Math.min(hi, v));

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
 * Where a point on the ground sits across the screen: -1 at the left edge of the stereo field, 1 at the right, 0
 * under the look-at point. Screen-right on the ground is (sin yaw, -cos yaw), as the camera rig pans.
 */
export function panOf(x: number, z: number, view: ListenerView): number {
  const yaw = view.yaw ?? Math.PI / 4;
  const across = (x - view.x) * Math.sin(yaw) - (z - view.z) * Math.cos(yaw);
  return clamp(across / (SOUNDSCAPE.panReach / Math.max(0.42, view.zoom)), -1, 1);
}

export type VoiceKind = 'engine' | 'forklift';

/** One vehicle heard on its own: where it is, how loud, how fast its engine runs, and where it sits across the screen. */
export interface Voice {
  kind: VoiceKind;
  id: string;
  x: number;
  z: number;
  /** 0..1 */
  gain: number;
  /** Playback rate of the loop: 1 is the recording's pitch. */
  pitch: number;
  /** -1 (left) .. 1 (right). */
  pan: number;
}

export interface Soundscape {
  levels: LoopLevels;
  voices: Voice[];
}

interface Contribution {
  kind: VoiceKind;
  id: string;
  x: number;
  z: number;
  /** Weight × falloff: how much it adds before the zoom gain. */
  w: number;
  pitch: number;
}

/** The pitch of a truck's engine: a low idle at rest, rising with road speed (TRUCK speeds reach about 9 m/s). */
export function enginePitch(status: TruckStatus, speed: number): number {
  if (IDLING.has(status)) return 0.84;
  return 0.94 + 0.24 * clamp01(Math.abs(speed) / 9);
}

/** The pitch of a forklift's motor: a steady note for a lift, rising with travel speed (about 3 m/s flat out). */
export function forkliftPitch(speed: number, lifting: boolean): number {
  if (Math.abs(speed) <= 0.3) return lifting ? 0.96 : 1;
  return 0.9 + 0.32 * clamp01(Math.abs(speed) / 3);
}

/** Every vehicle that makes a sound, with its weight for the view. */
function contributions(s: GameState, view: ListenerView): Contribution[] {
  const out: Contribution[] = [];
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
    out.push({ kind: 'engine', id: t.id, x, z, w: w * falloff(Math.hypot(x - view.x, z - view.z)), pitch: enginePitch(t.status, t.speed) });
  }
  for (const f of Object.values(s.forklifts)) {
    const driving = Math.abs(f.speed) > 0.3;
    const lifting = Math.abs(f.fork - f.prevFork) > 1e-3;
    if (!driving && !lifting) continue;
    out.push({ kind: 'forklift', id: f.id, x: f.x, z: f.z, w: (driving ? 0.8 : 0.45) * falloff(Math.hypot(f.x - view.x, f.z - view.z)), pitch: forkliftPitch(f.speed, lifting) });
  }
  return out;
}

/**
 * The bed's ambience and rain for the view (`rainfall` 0..1 is the rain on screen, which carries on through a pause:
 * the sky does not stop): the rain on the yard gives way to the drumming on the roof as the view goes inside.
 */
function background(view: ListenerView, rainfall: number): Pick<LoopLevels, 'ambience' | 'rain' | 'roof'> {
  const wide = clamp01((1.1 - view.zoom) / (1.1 - 0.42));
  const rain = clamp01(rainfall);
  const inside = clamp01(view.indoor ?? 0);
  return {
    ambience: clamp01(SOUNDSCAPE.ambienceBase + SOUNDSCAPE.ambienceWide * wide),
    rain: rain * 0.9 * (1 - (1 - SOUNDSCAPE.rainIndoor) * inside),
    roof: rain * (SOUNDSCAPE.roofOutdoor + (1 - SOUNDSCAPE.roofOutdoor) * inside),
  };
}

/**
 * The conveyors' rollers for the view: each load moving on a line near the look-at point adds its share, soft-
 * saturated and held to SOUNDSCAPE.conveyorMax, louder zoomed in. Silent when nothing on the lines moves.
 */
export function conveyorLevel(s: GameState, view: ListenerView): number {
  const docks = conveyorDocks(s.docks);
  if (!docks.length) return 0;
  const net = conveyorNet(getLayout(s), docks);
  if (!net) return 0;
  let sum = 0;
  for (const p of Object.values(s.pallets)) {
    if (p.loc.kind !== 'conveyor' || p.loc.s === p.loc.ps) continue;
    const seg = net.segments[p.loc.seg];
    if (!seg) continue;
    const at = pointAt(seg, p.loc.s);
    sum += SOUNDSCAPE.conveyorPerLoad * falloff(Math.hypot(at.x - view.x, at.z - view.z));
  }
  return Math.min(SOUNDSCAPE.conveyorMax, saturate(sum * zoomGain(view.zoom)));
}

/** The bed's engine and forklift levels from contributions, each weighted by `share` (1 for all of it). */
function bedLevels(list: Contribution[], zg: number, share: (c: Contribution) => number): Pick<LoopLevels, 'engine' | 'forklift'> {
  let engine = 0;
  let forklift = 0;
  for (const c of list) {
    if (c.kind === 'engine') engine += c.w * share(c);
    else forklift += c.w * share(c);
  }
  return { engine: clamp01(saturate(engine * 1.5 * zg)), forklift: clamp01(saturate(forklift * 1.4 * zg * zg)) };
}

/**
 * Loop levels for the view with every vehicle in the bed (no voices); `rain` is how hard it is raining (0..1, from
 * the weather on screen: WorldRenderer passes what it draws, so Settings → Weather off is silent too).
 */
export function loopLevels(s: GameState, view: ListenerView, paused: boolean, rainfall = 0): LoopLevels {
  const bg = background(view, rainfall);
  if (paused) return { engine: 0, forklift: 0, conveyor: 0, ...bg };
  return { ...bedLevels(contributions(s, view), zoomGain(view.zoom), () => 1), conveyor: conveyorLevel(s, view), ...bg };
}

/**
 * The whole soundscape for the view: the loudest few vehicles of each kind as voices of their own, panned and
 * pitched, and the bed under them with those vehicles turned down in it.
 */
export function soundscape(s: GameState, view: ListenerView, paused: boolean, rainfall = 0): Soundscape {
  const bg = background(view, rainfall);
  if (paused) return { levels: { engine: 0, forklift: 0, conveyor: 0, ...bg }, voices: [] };
  const zg = zoomGain(view.zoom);
  const all = contributions(s, view);
  const voiced = new Set<string>();
  const voices: Voice[] = [];
  for (const kind of ['engine', 'forklift'] as const) {
    const pick = all
      .filter((c) => c.kind === kind && c.w >= SOUNDSCAPE.voiceFloor)
      .sort((a, b) => b.w - a.w)
      .slice(0, SOUNDSCAPE.voices);
    for (const c of pick) {
      voiced.add(c.id);
      const gain = clamp01(c.w * (kind === 'engine' ? zg : zg * zg));
      voices.push({ kind, id: c.id, x: c.x, z: c.z, gain, pitch: c.pitch, pan: panOf(c.x, c.z, view) });
    }
  }
  const levels = { ...bedLevels(all, zg, (c) => (voiced.has(c.id) ? SOUNDSCAPE.voiced : 1)), conveyor: conveyorLevel(s, view), ...bg };
  return { levels, voices };
}
