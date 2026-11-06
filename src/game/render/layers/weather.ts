/**
 * Weather in the world: rain streaks and snowflakes falling around the camera's
 * look-at point. The drops live in a box that rides with the view (so there is
 * always weather on screen and never any to update off it), wrap from the
 * ground back to the top, and over the warehouse land on the roof rather than
 * fall through it into the cutaway. A few thousand vertices moved on the CPU
 * each frame, one draw call each for rain and snow; nothing while the sky is
 * dry. The sky, the fog and the wet ground are the renderer's (daylight.ts,
 * geo.ts setGroundWeather).
 */
import * as THREE from 'three';
import { BUILDING, type BuildingBox } from '../../layout/siteLayout';

const RAIN_DROPS = 1500;
const SNOW_FLAKES = 900;
/** Half-width of the box around the look-at point, and its height. */
const HALF = 44;
const TOP = 34;
const RAIN_SPEED = 26;
const SNOW_SPEED = 2.4;
/** Rain streak: how far a drop falls in the frame its streak stands for. */
const STREAK = 1.1;
const ROOF = BUILDING.height + 0.15;

const RAIN_COLOUR = new THREE.Color('#aebdd6');
const NIGHT_RAIN = new THREE.Color('#5f6d85');
const SNOW_COLOUR = new THREE.Color('#ffffff');

/** The building the rain and snow land on the roof of (the classic one, or the hub's; WorldRenderer sets it with the site). */
let roofBox: BuildingBox = BUILDING;
export function setWeatherBuilding(b: BuildingBox): void {
  roofBox = b;
}

/** Something falls to the roof over the warehouse and to the ground elsewhere. */
function floorAt(x: number, z: number): number {
  return x > roofBox.x0 && x < roofBox.x1 && z > roofBox.z0 && z < roofBox.z1 ? ROOF : 0;
}

export class WeatherLayer {
  readonly group = new THREE.Group();
  private rain: THREE.LineSegments;
  private rainPos: Float32Array;
  private rainMat: THREE.LineBasicMaterial;
  private snow: THREE.Points;
  private snowPos: Float32Array;
  private snowPhase: Float32Array;
  private snowMat: THREE.PointsMaterial;
  /** Where the box stood last frame (drops keep their world position as the view pans). */
  private cx = 0;
  private cz = 0;
  private wind = 0;
  private t = 0;

  constructor() {
    this.group.name = 'weather';
    this.group.renderOrder = 5;
    // rain: a short segment per drop, both ends in one buffer
    this.rainPos = new Float32Array(RAIN_DROPS * 6);
    const rg = new THREE.BufferGeometry();
    rg.setAttribute('position', new THREE.BufferAttribute(this.rainPos, 3));
    rg.boundingSphere = new THREE.Sphere(new THREE.Vector3(0, TOP / 2, 0), HALF * 1.8);
    this.rainMat = new THREE.LineBasicMaterial({ color: RAIN_COLOUR, transparent: true, opacity: 0.38, depthWrite: false, fog: false });
    this.rain = new THREE.LineSegments(rg, this.rainMat);
    this.rain.frustumCulled = false;
    this.rain.visible = false;
    // snow: points, swaying as they fall
    this.snowPos = new Float32Array(SNOW_FLAKES * 3);
    this.snowPhase = new Float32Array(SNOW_FLAKES);
    const sg = new THREE.BufferGeometry();
    sg.setAttribute('position', new THREE.BufferAttribute(this.snowPos, 3));
    sg.boundingSphere = new THREE.Sphere(new THREE.Vector3(0, TOP / 2, 0), HALF * 1.8);
    this.snowMat = new THREE.PointsMaterial({ color: SNOW_COLOUR, size: 3, sizeAttenuation: false, transparent: true, opacity: 0.9, depthWrite: false, fog: false });
    this.snow = new THREE.Points(sg, this.snowMat);
    this.snow.frustumCulled = false;
    this.snow.visible = false;
    this.group.add(this.rain, this.snow);
    for (let i = 0; i < RAIN_DROPS; i++) this.resetDrop(i, Math.random() * TOP);
    for (let i = 0; i < SNOW_FLAKES; i++) {
      this.resetFlake(i, Math.random() * TOP);
      this.snowPhase[i] = Math.random() * Math.PI * 2;
    }
  }

  private resetDrop(i: number, y: number): void {
    const x = this.cx + (Math.random() * 2 - 1) * HALF;
    const z = this.cz + (Math.random() * 2 - 1) * HALF;
    const p = this.rainPos;
    p[i * 6] = x;
    p[i * 6 + 1] = y;
    p[i * 6 + 2] = z;
    p[i * 6 + 3] = x + this.wind * 0.04;
    p[i * 6 + 4] = y + STREAK;
    p[i * 6 + 5] = z;
  }

  private resetFlake(i: number, y: number): void {
    const p = this.snowPos;
    p[i * 3] = this.cx + (Math.random() * 2 - 1) * HALF;
    p[i * 3 + 1] = y;
    p[i * 3 + 2] = this.cz + (Math.random() * 2 - 1) * HALF;
  }

  /**
   * Move the weather on by `dt` seconds for the look-at point (`x`, `z`): `rain` and `snow` are how hard each falls
   * (0 = none, 1 = full), `night` dims the rain to what the lamps catch, `zoom` sizes the flakes on screen.
   */
  update(dt: number, x: number, z: number, rain: number, snow: number, night: number, zoom: number): void {
    this.t += dt;
    this.wind = Math.sin(this.t * 0.11) * 3.5;
    // the box follows the view; drops that fell outside it are respawned inside on their next reset
    this.cx = x;
    this.cz = z;
    const step = Math.min(dt, 0.1);
    this.rain.visible = rain > 0.02;
    if (this.rain.visible) {
      const p = this.rainPos;
      const fall = RAIN_SPEED * step;
      const drift = this.wind * step;
      for (let i = 0; i < RAIN_DROPS; i++) {
        const o = i * 6;
        const y = p[o + 1]! - fall;
        const dx = p[o]! + drift;
        const dz = p[o + 2]!;
        const floor = floorAt(dx, dz);
        if (y < floor || Math.abs(dx - x) > HALF || Math.abs(dz - z) > HALF) {
          this.resetDrop(i, TOP - Math.random() * 4);
          continue;
        }
        p[o] = dx;
        p[o + 1] = y;
        p[o + 3] = dx + this.wind * 0.04;
        p[o + 4] = y + STREAK;
        p[o + 5] = dz;
      }
      this.rain.geometry.setDrawRange(0, Math.round(RAIN_DROPS * Math.min(1, 0.35 + rain * 0.65)) * 2);
      (this.rain.geometry.attributes.position as THREE.BufferAttribute).needsUpdate = true;
      this.rainMat.color.copy(RAIN_COLOUR).lerp(NIGHT_RAIN, night);
      this.rainMat.opacity = 0.22 + 0.22 * rain;
    }
    this.snow.visible = snow > 0.02;
    if (this.snow.visible) {
      const p = this.snowPos;
      const fall = SNOW_SPEED * step;
      for (let i = 0; i < SNOW_FLAKES; i++) {
        const o = i * 3;
        const ph = this.snowPhase[i]!;
        const y = p[o + 1]! - fall * (0.8 + 0.4 * Math.sin(ph));
        const sx = p[o]! + (Math.sin(this.t * 1.3 + ph) * 0.6 + this.wind * 0.3) * step;
        const sz = p[o + 2]! + Math.cos(this.t * 0.9 + ph * 1.7) * 0.5 * step;
        if (y < floorAt(sx, sz) || Math.abs(sx - x) > HALF || Math.abs(sz - z) > HALF) {
          this.resetFlake(i, TOP - Math.random() * 3);
          continue;
        }
        p[o] = sx;
        p[o + 1] = y;
        p[o + 2] = sz;
      }
      this.snow.geometry.setDrawRange(0, Math.round(SNOW_FLAKES * Math.min(1, 0.4 + snow * 0.6)));
      (this.snow.geometry.attributes.position as THREE.BufferAttribute).needsUpdate = true;
      this.snowMat.size = 2 + 1.6 * Math.min(3, zoom);
      this.snowMat.opacity = 0.55 + 0.35 * snow;
    }
  }

  dispose(): void {
    this.rain.geometry.dispose();
    this.rainMat.dispose();
    this.snow.geometry.dispose();
    this.snowMat.dispose();
  }
}
