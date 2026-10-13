/**
 * Traffic heat map (Settings → View): where trucks, forklifts and the yard
 * tractor have been driving, over roughly the last game hour, as a colour
 * wash on the ground and the warehouse floor. Only movement counts, so a truck
 * waiting at a dock leaves no mark; what shows is the lanes, the junctions and
 * the aisles that carry the traffic, which is what a new dock, the tractor or
 * a re-slotting changes.
 *
 * One cell per metre over the site, kept on the CPU (eleven thousand cells, a
 * few dozen splats and one decay a frame are nothing), coloured into a texture
 * that two planes show: one on the yard, one on the raised floor inside the
 * building, so neither hovers above its ground.
 */
import * as THREE from 'three';
import type { GameState } from '../../types/game';
import { BUILDING, FLOOR_Y, SITE } from '../layout/siteLayout';

const CELL = 1;
const W = Math.ceil((SITE.x1 - SITE.x0) / CELL);
const H = Math.ceil((SITE.z1 - SITE.z0) / CELL);
/** Game seconds for the map to forget most of what it saw (a 30-minute half-life, so about an hour shows). */
const HALF_LIFE = 1800;
/** Heat (vehicle-metres of driving in a cell, about one per pass) at which the wash is fully red. */
const SATURATION = 6;
/** How often the texture is recoloured, real seconds. */
const REPAINT = 0.12;

/** The wash, from nothing through blue and yellow to red: r, g, b, alpha per stop. */
const RAMP: [number, number, number, number][] = [
  [0, 0, 0, 0],
  [37, 84, 232, 0.5],
  [255, 196, 0, 0.72],
  [224, 72, 62, 0.85],
];

function rampAt(v: number, out: Uint8ClampedArray, o: number): void {
  const x = Math.min(1, Math.max(0, v)) * (RAMP.length - 1);
  const i = Math.min(RAMP.length - 2, Math.floor(x));
  const f = x - i;
  const a = RAMP[i]!;
  const b = RAMP[i + 1]!;
  out[o] = a[0] + (b[0] - a[0]) * f;
  out[o + 1] = a[1] + (b[1] - a[1]) * f;
  out[o + 2] = a[2] + (b[2] - a[2]) * f;
  out[o + 3] = (a[3] + (b[3] - a[3]) * f) * 255;
}

/** A plane over a world rectangle showing the texture's matching part, lying flat at `y`. */
function sheet(map: THREE.Texture, x0: number, x1: number, z0: number, z1: number, y: number): THREE.Mesh {
  const g = new THREE.PlaneGeometry(x1 - x0, z1 - z0);
  g.rotateX(-Math.PI / 2);
  // PlaneGeometry's v runs with +y, which the rotation turns into -z: row 0 of the texture is the site's far (+z) edge
  const u0 = (x0 - SITE.x0) / (W * CELL);
  const u1 = (x1 - SITE.x0) / (W * CELL);
  const v0 = (SITE.z1 - z1) / (H * CELL);
  const v1 = (SITE.z1 - z0) / (H * CELL);
  const uvs = g.getAttribute('uv') as THREE.BufferAttribute;
  for (let i = 0; i < uvs.count; i++) uvs.setXY(i, uvs.getX(i) > 0.5 ? u1 : u0, uvs.getY(i) > 0.5 ? v0 : v1);
  const m = new THREE.Mesh(g, new THREE.MeshBasicMaterial({ map, transparent: true, depthWrite: false }));
  m.position.set((x0 + x1) / 2, y, (z0 + z1) / 2);
  m.renderOrder = 3;
  m.visible = false;
  return m;
}

export class HeatMap {
  readonly group = new THREE.Group();
  private readonly heat = new Float32Array(W * H);
  private readonly pixels = new Uint8ClampedArray(W * H * 4);
  private readonly texture: THREE.DataTexture;
  private readonly sheets: THREE.Mesh[];
  private lastTime = -1;
  /** Where each vehicle was last frame, so what counts is the distance it drove, however fast. */
  private readonly last = new Map<string, { x: number; z: number }>();
  private sinceRepaint = 0;
  private dirty = false;

  constructor() {
    this.group.name = 'traffic';
    this.texture = new THREE.DataTexture(new Uint8Array(this.pixels.buffer), W, H, THREE.RGBAFormat);
    this.texture.colorSpace = THREE.SRGBColorSpace;
    this.texture.magFilter = THREE.LinearFilter;
    this.texture.minFilter = THREE.LinearFilter;
    this.texture.needsUpdate = true;
    this.sheets = [
      sheet(this.texture, SITE.x0, SITE.x1, SITE.z0, SITE.z1, 0.07),
      // the floor inside sits at dock height; the roof hides it until the cutaway opens
      sheet(this.texture, BUILDING.x0 + BUILDING.wall, BUILDING.x1 - BUILDING.wall, BUILDING.z0 + BUILDING.wall, BUILDING.z1 - BUILDING.wall, FLOOR_Y + 0.03),
    ];
    this.group.add(...this.sheets);
  }

  /** A vehicle is at (x, z); the distance from where it was last frame goes into that cell (a pass through a cell is about one metre). */
  private drove(id: string, x: number, z: number): void {
    const was = this.last.get(id);
    if (was) {
      const metres = Math.hypot(x - was.x, z - was.z);
      // a long jump is a teleport (a new leg, a save loaded), not driving
      if (metres > 0 && metres < 20) this.splat(x, z, metres);
      was.x = x;
      was.z = z;
    } else this.last.set(id, { x, z });
  }

  /** `metres` of driving through (x, z). */
  private splat(x: number, z: number, metres: number): void {
    const cx = (x - SITE.x0) / CELL;
    const cz = (SITE.z1 - z) / CELL;
    const c = Math.floor(cx);
    const r = Math.floor(cz);
    if (c < 0 || r < 0 || c >= W || r >= H) return;
    // most of it in the cell, the rest on its neighbours, so a lane reads as a band rather than a chain of squares
    this.heat[r * W + c]! += metres * 0.6;
    const side = metres * 0.1;
    if (c > 0) this.heat[r * W + c - 1]! += side;
    if (c < W - 1) this.heat[r * W + c + 1]! += side;
    if (r > 0) this.heat[(r - 1) * W + c]! += side;
    if (r < H - 1) this.heat[(r + 1) * W + c]! += side;
  }

  /** Count this frame's driving (game time advanced by `s.time`), fade the past, and repaint if shown. */
  update(s: GameState, realDt: number, visible: boolean): void {
    const t = s.time;
    const gdt = this.lastTime < 0 || t < this.lastTime ? 0 : Math.min(60, t - this.lastTime);
    this.lastTime = t;
    if (gdt > 0) {
      for (const tr of Object.values(s.trucks)) {
        if (!tr.spawned || !tr.motion || tr.pts.length < 1) continue;
        this.drove(tr.id, tr.pts[0]!.x, tr.pts[0]!.z);
      }
      for (const f of Object.values(s.forklifts)) if (f.speed > 0.2) this.drove(f.id, f.x, f.z);
      const y = s.yard?.tractor;
      if (y?.leg && y.speed > 0.05 && y.pts.length > 0) this.drove(y.id, y.pts[0]!.x, y.pts[0]!.z);
      const keep = Math.pow(0.5, gdt / HALF_LIFE);
      for (let i = 0; i < this.heat.length; i++) this.heat[i]! *= keep;
      this.dirty = true;
    }
    for (const m of this.sheets) m.visible = visible;
    if (!visible) return;
    this.sinceRepaint += realDt;
    if (!this.dirty || this.sinceRepaint < REPAINT) return;
    this.sinceRepaint = 0;
    this.dirty = false;
    for (let i = 0; i < this.heat.length; i++) rampAt(1 - Math.exp(-this.heat[i]! / SATURATION), this.pixels, i * 4);
    this.texture.needsUpdate = true;
  }

  /** Forget everything (a new game, another site). */
  clear(): void {
    this.heat.fill(0);
    this.last.clear();
    this.lastTime = -1;
    this.dirty = true;
  }

  dispose(): void {
    for (const m of this.sheets) {
      m.geometry.dispose();
      (m.material as THREE.Material).dispose();
    }
    this.texture.dispose();
  }
}
