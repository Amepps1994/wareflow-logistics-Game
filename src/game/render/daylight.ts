/**
 * Daylight: how the world is lit at each hour of the site clock. Sunrise is
 * soft and pink, midday bright and neutral, early evening golden, and at night
 * a cool moonlight leaves the yard lamps, the lit windows and the warehouse
 * interior to carry the scene. Night stays readable: it is a blue hour, not
 * darkness, so trucks, forklifts and pallets are as easy to pick out as by day.
 *
 * Pure (no renderer): WorldRenderer applies the result to its lights, sky and
 * fog every frame, and `night` drives the lamps (see nightLights.ts).
 */
import * as THREE from 'three';
import { clamp } from '../../utils/math';

export interface Daylight {
  /** Direct light (sun by day, moon by night). */
  sun: THREE.Color;
  sunIntensity: number;
  /** Unit vector from the ground towards the light. */
  sunDir: THREE.Vector3;
  sky: THREE.Color;
  ground: THREE.Color;
  hemiIntensity: number;
  /** Background and fog. */
  horizon: THREE.Color;
  /** 0 by day, 1 at night: how strongly lamps, windows and headlights show. */
  night: number;
}

interface Key {
  h: number;
  sun: string;
  sunI: number;
  /** Compass direction of the light: the horizontal vector (cos az, sin az), east = 0, south = π/2. */
  az: number;
  /** Elevation above the horizon, degrees. */
  el: number;
  sky: string;
  ground: string;
  hemiI: number;
  horizon: string;
  night: number;
}

/** Moonlight; the moon's direction is set per keyframe so the light never swings while it is bright. */
const NIGHT: Omit<Key, 'h' | 'az' | 'el'> = {
  sun: '#a8bbff',
  sunI: 0.6,
  sky: '#7480a3',
  ground: '#343b52',
  hemiI: 1.28,
  horizon: '#252c40',
  night: 1,
};

/**
 * Keyframes through the day; hours on the site clock (0–24). The sun crosses
 * from east to west by day and the moon back from west to east by night, so
 * the light, and the shadows with it, only ever turn slowly.
 */
const KEYS: Key[] = [
  { h: 0, ...NIGHT, az: 1.65, el: 58 },
  { h: 4.8, ...NIGHT, az: 0.55, el: 30 },
  // dawn: a low pink sun in the east
  { h: 5.9, sun: '#ffb59a', sunI: 1.15, az: 0.2, el: 9, sky: '#c9c4e6', ground: '#77789c', hemiI: 1.32, horizon: '#cbc6e2', night: 0.45 },
  { h: 7.2, sun: '#ffe6c8', sunI: 2.05, az: 0.55, el: 26, sky: '#ecf1fd', ground: '#b9c2db', hemiI: 1.55, horizon: '#e4e9f6', night: 0 },
  // midday: the familiar bright, cool look, with a little less fill than before so shapes read
  { h: 12.5, sun: '#fffaf3', sunI: 2.25, az: 2.0, el: 56, sky: '#f4f8ff', ground: '#bec9e2', hemiI: 1.5, horizon: '#e9eef8', night: 0 },
  { h: 16.5, sun: '#fff2df', sunI: 2.25, az: 2.5, el: 40, sky: '#f2f6ff', ground: '#bcc6de', hemiI: 1.5, horizon: '#e8ecf6', night: 0 },
  // golden hour: a low orange sun and long shadows under a still-blue sky
  { h: 18.8, sun: '#ffb45a', sunI: 2.9, az: 2.95, el: 15, sky: '#dcdfec', ground: '#a9a197', hemiI: 1.15, horizon: '#f0e0cc', night: 0.15 },
  // dusk: the lamps come on
  { h: 20.1, sun: '#ff9a7a', sunI: 0.7, az: 3.1, el: 3, sky: '#8f93bd', ground: '#4a4f74', hemiI: 1.28, horizon: '#5d6491', night: 0.75 },
  { h: 21.2, ...NIGHT, az: 2.75, el: 30 },
  { h: 24, ...NIGHT, az: 1.65, el: 58 },
];

/** With day and night off the world keeps this hour's light. */
export const FIXED_HOUR = 13.5;

const ca = new THREE.Color();
const cb = new THREE.Color();

function mix(out: THREE.Color, a: string, b: string, t: number): THREE.Color {
  ca.set(a);
  cb.set(b);
  return out.copy(ca).lerp(cb, t);
}

/** Smooth both ends of a segment so the light never changes pace abruptly at a keyframe. */
const ease = (t: number) => t * t * (3 - 2 * t);

/** The light at an hour of the site clock (wraps past midnight). Writes into `out` when given. */
export function daylightAt(hour: number, out?: Daylight): Daylight {
  const h = ((hour % 24) + 24) % 24;
  let i = 0;
  while (i < KEYS.length - 2 && KEYS[i + 1]!.h <= h) i++;
  const a = KEYS[i]!;
  const b = KEYS[i + 1]!;
  const t = ease(clamp((h - a.h) / (b.h - a.h), 0, 1));
  const d: Daylight = out ?? {
    sun: new THREE.Color(),
    sunIntensity: 0,
    sunDir: new THREE.Vector3(),
    sky: new THREE.Color(),
    ground: new THREE.Color(),
    hemiIntensity: 0,
    horizon: new THREE.Color(),
    night: 0,
  };
  mix(d.sun, a.sun, b.sun, t);
  mix(d.sky, a.sky, b.sky, t);
  mix(d.ground, a.ground, b.ground, t);
  mix(d.horizon, a.horizon, b.horizon, t);
  d.sunIntensity = a.sunI + (b.sunI - a.sunI) * t;
  d.hemiIntensity = a.hemiI + (b.hemiI - a.hemiI) * t;
  d.night = a.night + (b.night - a.night) * t;
  const az = a.az + (b.az - a.az) * t;
  const el = ((a.el + (b.el - a.el) * t) * Math.PI) / 180;
  d.sunDir.set(Math.cos(az) * Math.cos(el), Math.sin(el), Math.sin(az) * Math.cos(el)).normalize();
  return d;
}
