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
import { CAMERA_DISTANCE } from './CameraRig';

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
  { h: 7.2, sun: '#ffe6c8', sunI: 2.05, az: 0.55, el: 26, sky: '#edf0f5', ground: '#b3b1aa', hemiI: 1.55, horizon: '#e6e8ea', night: 0 },
  // midday: clean, neutral daylight, with the warm grey of the concrete bounced back up under things so shapes read
  { h: 12.5, sun: '#fffaf3', sunI: 2.25, az: 2.0, el: 56, sky: '#f2f5f8', ground: '#b6b3aa', hemiI: 1.5, horizon: '#eef0ee', night: 0 },
  { h: 16.5, sun: '#fff2df', sunI: 2.25, az: 2.5, el: 40, sky: '#f1f3f6', ground: '#b8b3a8', hemiI: 1.5, horizon: '#ecece8', night: 0 },
  // golden hour: a low orange sun and long shadows under a still-blue sky
  { h: 18.8, sun: '#ffb45a', sunI: 2.9, az: 2.95, el: 15, sky: '#dcdfec', ground: '#a9a197', hemiI: 1.15, horizon: '#f0e0cc', night: 0.15 },
  // dusk: the lamps come on
  { h: 20.1, sun: '#ff9a7a', sunI: 0.7, az: 3.1, el: 3, sky: '#8f93bd', ground: '#4a4f74', hemiI: 1.28, horizon: '#5d6491', night: 0.75 },
  { h: 21.2, ...NIGHT, az: 2.75, el: 30 },
  { h: 24, ...NIGHT, az: 1.65, el: 58 },
];

/** With day and night off the world keeps this hour's light. */
export const FIXED_HOUR = 13.5;

/** How much of each kind of weather shows right now (0..1 each; the renderer eases them in and out). */
export interface WeatherLook {
  overcast: number;
  rain: number;
  fog: number;
  snow: number;
  heat: number;
}

/** The sky and the fog for the weather: how far one sees, and the colours and strengths over the hour's light. */
export interface WeatherLight {
  /** Linear fog near and far (metres); fine weather keeps the renderer's own, far away. */
  fogNear: number;
  fogFar: number;
}

const GREY_SKY = '#b7bdc9';
const GREY_HORIZON = '#c6cad3';
const FOG_HORIZON = '#d9dce2';
const SNOW_HORIZON = '#e6e8ee';
const HEAT_SUN = '#ffd39a';
const HEAT_HORIZON = '#ece1cd';
const NIGHT_CLOUD = '#2b3042';

/** Fine weather's fog: the far horizon only. */
export const CLEAR_FOG = { near: 300, far: 560 };

/**
 * Weather over the hour's light, in place: cloud takes the sun down and greys the sky, fog closes the distance in a
 * pale haze, snow whitens the horizon, a heatwave warms the sun and hazes the distance. Night keeps its blue hour under
 * cloud, only darker.
 */
export function weatherLight(d: Daylight, w: WeatherLook, out?: WeatherLight): WeatherLight {
  const cloud = clamp(Math.max(w.overcast * 0.7, w.rain, w.snow, w.fog * 0.5), 0, 1);
  const day = 1 - d.night;
  if (cloud > 0) {
    d.sunIntensity *= 1 - 0.6 * cloud;
    d.hemiIntensity *= 1 + 0.1 * cloud * day;
    ca.set(GREY_SKY).lerp(cb.set(NIGHT_CLOUD), d.night);
    d.sky.lerp(ca, cloud * 0.85);
    ca.set(GREY_HORIZON).lerp(cb.set(NIGHT_CLOUD), d.night);
    d.horizon.lerp(ca, cloud * 0.8);
    d.ground.lerp(ca, cloud * 0.3);
  }
  if (w.fog > 0) {
    ca.set(FOG_HORIZON).lerp(cb.set(NIGHT_CLOUD), d.night * 0.8);
    d.horizon.lerp(ca, w.fog * 0.9);
    d.sunIntensity *= 1 - 0.25 * w.fog;
  }
  if (w.snow > 0) {
    ca.set(SNOW_HORIZON).lerp(cb.set(NIGHT_CLOUD), d.night * 0.7);
    d.horizon.lerp(ca, w.snow * 0.6);
    d.hemiIntensity *= 1 + 0.12 * w.snow * day;
  }
  if (w.heat > 0) {
    d.sun.lerp(ca.set(HEAT_SUN), w.heat * 0.5 * day);
    d.horizon.lerp(ca.set(HEAT_HORIZON), w.heat * 0.45 * day);
  }
  const o = out ?? { fogNear: CLEAR_FOG.near, fogFar: CLEAR_FOG.far };
  // fog closes in around the look-at point (the camera sits CAMERA_DISTANCE from it, so the far side of the screen
  // fades first); heavy rain and snow take the distance too, a little
  const close = clamp(Math.max(w.fog, w.rain * 0.25, w.snow * 0.4, w.heat * 0.15), 0, 1);
  o.fogNear = CLEAR_FOG.near + (CAMERA_DISTANCE - 52 - CLEAR_FOG.near) * close;
  o.fogFar = CLEAR_FOG.far + (CAMERA_DISTANCE + 66 - CLEAR_FOG.far) * close;
  return o;
}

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
