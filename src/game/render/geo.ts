/**
 * Procedural low-poly geometry helpers. `GeoBuilder` accumulates primitives
 * with baked vertex colours (plus a subtle bottom-darkening for a soft
 * ambient-occlusion feel) and merges them into a single BufferGeometry, so a
 * whole model renders in one draw call with one shared material.
 *
 * Models are built from these primitives at runtime; nothing depends on
 * external assets. To swap in authored models later, replace the builders in
 * `models/` — the layers only need a BufferGeometry/Object3D per kind.
 */
import * as THREE from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { RoundedBoxGeometry } from 'three/examples/jsm/geometries/RoundedBoxGeometry.js';
import { litMaterial, setWetness, type LitMaterial } from './nightLights';

export interface PartOpts {
  rx?: number;
  ry?: number;
  rz?: number;
  /** Multiply colour at the bottom of the part (fake AO), 1 = none. */
  ao?: number;
  /** Extra brightness multiplier for the top face. */
  top?: number;
}

const tmpColor = new THREE.Color();
const tmpMatrix = new THREE.Matrix4();
const tmpQuat = new THREE.Quaternion();
const tmpEuler = new THREE.Euler();
const tmpScale = new THREE.Vector3(1, 1, 1);
const tmpPos = new THREE.Vector3();

export class GeoBuilder {
  private parts: THREE.BufferGeometry[] = [];

  add(geo: THREE.BufferGeometry, color: string | THREE.Color, x: number, y: number, z: number, opts: PartOpts = {}): this {
    const g = geo.index ? geo.toNonIndexed() : geo;
    if (g !== geo) geo.dispose();
    for (const name of Object.keys(g.attributes)) if (name !== 'position' && name !== 'normal') g.deleteAttribute(name);
    if (!g.attributes.normal) g.computeVertexNormals();
    g.computeBoundingBox();
    const bb = g.boundingBox!;
    const pos = g.attributes.position!;
    const nrm = g.attributes.normal!;
    const colors = new Float32Array(pos.count * 3);
    tmpColor.set(color);
    const base = tmpColor.clone();
    const ao = opts.ao ?? 1;
    const top = opts.top ?? 1;
    const h = Math.max(1e-6, bb.max.y - bb.min.y);
    for (let i = 0; i < pos.count; i++) {
      const t = (pos.getY(i) - bb.min.y) / h;
      let m = ao + (1 - ao) * Math.min(1, t * 1.6);
      if (nrm.getY(i) > 0.9) m *= top;
      colors[i * 3] = Math.min(1, base.r * m);
      colors[i * 3 + 1] = Math.min(1, base.g * m);
      colors[i * 3 + 2] = Math.min(1, base.b * m);
    }
    g.setAttribute('color', new THREE.BufferAttribute(colors, 3));
    tmpEuler.set(opts.rx ?? 0, opts.ry ?? 0, opts.rz ?? 0);
    tmpQuat.setFromEuler(tmpEuler);
    tmpPos.set(x, y, z);
    tmpMatrix.compose(tmpPos, tmpQuat, tmpScale);
    g.applyMatrix4(tmpMatrix);
    this.parts.push(g);
    return this;
  }

  /** Axis-aligned box centred at (x, y, z). */
  box(w: number, h: number, d: number, x: number, y: number, z: number, color: string, opts?: PartOpts): this {
    return this.add(new THREE.BoxGeometry(w, h, d), color, x, y, z, opts);
  }

  /** Box resting on y (bottom at y). */
  block(w: number, h: number, d: number, x: number, y: number, z: number, color: string, opts?: PartOpts): this {
    return this.box(w, h, d, x, y + h / 2, z, color, opts);
  }

  rbox(w: number, h: number, d: number, r: number, x: number, y: number, z: number, color: string, opts?: PartOpts): this {
    const rr = Math.min(r, w / 2 - 1e-3, h / 2 - 1e-3, d / 2 - 1e-3);
    return this.add(new RoundedBoxGeometry(w, h, d, 2, Math.max(0.001, rr)), color, x, y, z, opts);
  }

  cyl(rTop: number, rBottom: number, h: number, seg: number, x: number, y: number, z: number, color: string, opts?: PartOpts): this {
    return this.add(new THREE.CylinderGeometry(rTop, rBottom, h, seg), color, x, y, z, opts);
  }

  sphere(r: number, x: number, y: number, z: number, color: string, wSeg = 10, hSeg = 8, opts?: PartOpts): this {
    return this.add(new THREE.SphereGeometry(r, wSeg, hSeg), color, x, y, z, opts);
  }

  cone(r: number, h: number, seg: number, x: number, y: number, z: number, color: string, opts?: PartOpts): this {
    return this.add(new THREE.ConeGeometry(r, h, seg), color, x, y, z, opts);
  }

  /** Flat quad on the ground plane (facing up) centred at (x, y, z). */
  flat(w: number, d: number, x: number, y: number, z: number, color: string, ry = 0): this {
    const g = new THREE.PlaneGeometry(w, d);
    g.rotateX(-Math.PI / 2);
    return this.add(g, color, x, y, z, { ry });
  }

  /** Thin painted line segment on the ground from a to b. */
  line(ax: number, az: number, bx: number, bz: number, width: number, y: number, color: string): this {
    const len = Math.hypot(bx - ax, bz - az);
    if (len < 1e-3) return this;
    const g = new THREE.PlaneGeometry(len, width);
    g.rotateX(-Math.PI / 2);
    return this.add(g, color, (ax + bx) / 2, y, (az + bz) / 2, { ry: -Math.atan2(bz - az, bx - ax) });
  }

  /** Dashed ground line. */
  dashed(ax: number, az: number, bx: number, bz: number, width: number, y: number, color: string, dash = 2, gap = 1.6): this {
    const len = Math.hypot(bx - ax, bz - az);
    const ux = (bx - ax) / len;
    const uz = (bz - az) / len;
    for (let s = 0; s < len; s += dash + gap) {
      const e = Math.min(len, s + dash);
      this.line(ax + ux * s, az + uz * s, ax + ux * e, az + uz * e, width, y, color);
    }
    return this;
  }

  /** Rectangle outline on the ground. */
  outline(x0: number, z0: number, x1: number, z1: number, width: number, y: number, color: string): this {
    this.line(x0, z0, x1, z0, width, y, color);
    this.line(x1, z0, x1, z1, width, y, color);
    this.line(x1, z1, x0, z1, width, y, color);
    this.line(x0, z1, x0, z0, width, y, color);
    return this;
  }

  get empty(): boolean {
    return this.parts.length === 0;
  }

  build(): THREE.BufferGeometry {
    if (!this.parts.length) return new THREE.BufferGeometry();
    const merged = mergeGeometries(this.parts, false);
    for (const p of this.parts) p.dispose();
    this.parts = [];
    merged.computeBoundingSphere();
    merged.computeBoundingBox();
    return merged;
  }
}

/** One shared material for all vertex-coloured geometry: painted steel, cladding, racks, cartons, wood. */
let sharedVC: LitMaterial | null = null;
export function vertexColorMaterial(): LitMaterial {
  if (!sharedVC) {
    sharedVC = litMaterial({ vertexColors: true });
    sharedVC.userData.shared = true;
  }
  return sharedVC;
}

/** Vehicle bodywork: painted metal with a clear coat's sheen, so trucks and forklifts catch the sky. */
let sharedVehicle: LitMaterial | null = null;
export function vehicleMaterial(): LitMaterial {
  if (!sharedVehicle) {
    sharedVehicle = litMaterial({ vertexColors: true }, { roughness: 0.42, metalness: 0.12 });
    sharedVehicle.userData.shared = true;
  }
  return sharedVehicle;
}

/** Painted structural steel: racking, conveyor frames, the mast and guard of a forklift. A satin finish that picks up a little of the sky. */
let sharedSteel: LitMaterial | null = null;
export function steelMaterial(): LitMaterial {
  if (!sharedSteel) {
    sharedSteel = litMaterial({ vertexColors: true }, { roughness: 0.55, metalness: 0.35 });
    sharedSteel.userData.shared = true;
  }
  return sharedSteel;
}

/** Coated profiled sheet: the warehouse walls and roof, the office block's cladding. Semi-gloss, faintly metallic, so the ribs catch the light. */
let sharedCladding: LitMaterial | null = null;
export function claddingMaterial(): LitMaterial {
  if (!sharedCladding) {
    sharedCladding = litMaterial({ vertexColors: true }, { roughness: 0.62, metalness: 0.18 });
    sharedCladding.userData.shared = true;
  }
  return sharedCladding;
}

/**
 * Texture coordinates from world position seen from above, `tile` metres to
 * one repeat of the texture: ground textures then line up across separate
 * meshes and never stretch.
 */
export function planarUV(geo: THREE.BufferGeometry, tile: number): THREE.BufferGeometry {
  const pos = geo.attributes.position!;
  const uv = new Float32Array(pos.count * 2);
  for (let i = 0; i < pos.count; i++) {
    uv[i * 2] = pos.getX(i) / tile;
    uv[i * 2 + 1] = -pos.getZ(i) / tile;
  }
  geo.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  return geo;
}

const groundMats = new Map<THREE.Texture, LitMaterial>();
const groundDetail = { texture: true, anisotropy: 8 };
/** Floor wear and tone decals: drawn with the ground texture only (off on the Low tier and the software renderer). */
const detailDecals = new Set<THREE.Material>();

/** A transparent floor decal that shows only while the ground texture does (see setGroundDetail). Shared per texture. */
const decalMats = new Map<THREE.Texture, LitMaterial>();
export function floorDecalMaterial(map: THREE.Texture): LitMaterial {
  let m = decalMats.get(map);
  if (!m) {
    m = litMaterial({ map, transparent: true, depthWrite: false }, { roughness: 0.8 });
    m.userData.shared = true;
    m.visible = groundDetail.texture;
    decalMats.set(map, m);
    detailDecals.add(m);
  }
  return m;
}

/**
 * Quads lying flat at height `y` (each `w` across x and `d` along z, turned by `rot` about y), with uvs over each
 * whole quad, for the floor decals: one geometry, so all of a kind draw at once.
 */
export function decalQuads(spots: { x: number; z: number; w: number; d: number; rot: number }[], y: number): THREE.BufferGeometry {
  const pos = new Float32Array(spots.length * 18);
  const uv = new Float32Array(spots.length * 12);
  const corner = [
    [-0.5, -0.5, 0, 1],
    [0.5, -0.5, 1, 1],
    [0.5, 0.5, 1, 0],
    [-0.5, -0.5, 0, 1],
    [0.5, 0.5, 1, 0],
    [-0.5, 0.5, 0, 0],
  ] as const;
  spots.forEach((q, i) => {
    const c = Math.cos(q.rot);
    const s = Math.sin(q.rot);
    corner.forEach(([a, b, u, v], k) => {
      const lx = a * q.w;
      const lz = -b * q.d;
      pos.set([q.x + c * lx + s * lz, y, q.z - s * lx + c * lz], i * 18 + k * 3);
      uv.set([u, v], i * 12 + k * 2);
    });
  });
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.BufferAttribute(uv, 2));
  g.computeVertexNormals();
  return g;
}

function applyGroundDetail(map: THREE.Texture, m: LitMaterial): void {
  const want = groundDetail.texture ? map : null;
  if (m.map !== want) {
    m.map = want;
    m.needsUpdate = true;
  }
  if (map.anisotropy !== groundDetail.anisotropy) {
    map.anisotropy = groundDetail.anisotropy;
    map.needsUpdate = true;
  }
}

/** Vertex-coloured ground shaded by a tiling texture (see planarUV), when the Graphics setting draws it: sealed concrete and asphalt, a little sheen. */
export function groundMaterial(map: THREE.Texture): LitMaterial {
  let m = groundMats.get(map);
  if (!m) {
    m = litMaterial({ vertexColors: true, map }, { roughness: 0.7 });
    m.userData.shared = true;
    groundMats.set(map, m);
    applyGroundDetail(map, m);
  }
  return m;
}

const groundWeather = { wet: 0, snow: 0 };

/** Standing water's materials (wetDecalMaterial): shown as strongly as the yard is wet, and not at all when it is dry. */
const wetDecals = new Set<LitMaterial>();
/** How strongly standing water shows at its wettest. */
const PUDDLE_OPACITY = 0.72;

/**
 * Standing water on the yard after rain (render/yardWear.ts): dark, smooth and glossy on the PBR tier (it shows the
 * sky's reflection), only darker on the flat one; its strength follows the yard's wetness (setGroundWeather), so a
 * puddle is never drawn while the yard is dry, and none lies under snow.
 */
const wetMats = new Map<THREE.Texture, LitMaterial>();
export function wetDecalMaterial(map: THREE.Texture): LitMaterial {
  let m = wetMats.get(map);
  if (!m) {
    m = litMaterial({ map, color: '#9eaab6', transparent: true, depthWrite: false, opacity: 0 }, { roughness: 0.04, metalness: 0 });
    m.userData.shared = true;
    wetMats.set(map, m);
    wetDecals.add(m);
  }
  applyWetDecal(m);
  return m;
}

function applyWetDecal(m: LitMaterial): void {
  const show = groundWeather.wet * (1 - groundWeather.snow);
  m.opacity = PUDDLE_OPACITY * show;
  m.visible = show > 0.02;
}

/**
 * The ground in the weather: `wet` (0..1) darkens the concrete and asphalt and gives them the sheen of standing water
 * (PBR tier: a lower roughness; the flat tier only darkens), `snow` (0..1) whitens them. Both layers of ground share
 * these materials, so one call does the whole site.
 */
export function setGroundWeather(wet: number, snow: number): void {
  if (Math.abs(wet - groundWeather.wet) < 0.004 && Math.abs(snow - groundWeather.snow) < 0.004) return;
  groundWeather.wet = wet;
  groundWeather.snow = snow;
  const dry = 1 - snow;
  for (const m of groundMats.values()) {
    // darker when wet, towards white under snow (the texture's grain shows through either way)
    const shade = (1 - 0.24 * wet) * dry + 1.0 * snow;
    m.color.setScalar(shade);
    m.emissive.setScalar(0.3 * snow);
    if ('roughness' in m) m.roughness = (0.7 - 0.36 * wet) * dry + 0.85 * snow;
  }
  for (const m of wetDecals) applyWetDecal(m);
  // the lamps' pools spread on wet ground (nightLights.ts)
  setWetness(wet * dry);
}

/** Ground texture on or off and its filtering, from the Graphics setting (render/graphics.ts). */
export function setGroundDetail(texture: boolean, anisotropy: number): void {
  if (groundDetail.texture === texture && groundDetail.anisotropy === anisotropy) return;
  groundDetail.texture = texture;
  groundDetail.anisotropy = anisotropy;
  for (const [map, m] of groundMats) applyGroundDetail(map, m);
  for (const m of detailDecals) m.visible = texture;
}

export function mesh(geo: THREE.BufferGeometry, material: THREE.Material = vertexColorMaterial(), shadows: 'both' | 'cast' | 'receive' | 'none' = 'both'): THREE.Mesh {
  const m = new THREE.Mesh(geo, material);
  m.castShadow = shadows === 'both' || shadows === 'cast';
  m.receiveShadow = shadows === 'both' || shadows === 'receive';
  return m;
}

/** Whether the small parts cast shadows (GraphicsPreset.detailShadows; set by the renderer for the graphics setting). */
let detailShadows = true;

/** A mesh that casts its shadow only at the settings with detail shadows (High, Ultra): marked, and set for the current one. */
export function detailCaster<T extends THREE.Mesh>(m: T): T {
  m.userData.detailShadow = true;
  m.castShadow = detailShadows;
  return m;
}

/** The graphics setting's detail shadows, for the meshes made from now on and every marked one under `root`. */
export function setDetailShadows(on: boolean, root: THREE.Object3D): void {
  detailShadows = on;
  root.traverse((o) => {
    if (o.userData.detailShadow) (o as THREE.Mesh).castShadow = on;
  });
}

/** What each instanced attribute last sent to the GPU (uploadIfChanged). */
const lastUploads = new WeakMap<THREE.BufferAttribute, Float32Array>();

/**
 * Sends an instanced attribute to the GPU only when its first `count` items differ from what it last sent, and then
 * whole. Most of what is posed each frame (a door's gear, pallets in the racks, people at their posts) does not move.
 * Whole, not just the part that changed: on the Intel (ANGLE over Direct3D 11) a partial update of a buffer the GPU is
 * still drawing from made the driver wait for it, a frame late now and then, where a whole one is simply replaced
 * (measured: post-v1.16 K3; 1.16.0's pallet layer sent partial updates every frame).
 */
export function uploadIfChanged(attr: THREE.BufferAttribute, count: number): void {
  const a = attr.array as Float32Array;
  const n = Math.min(a.length, count * attr.itemSize);
  let last = lastUploads.get(attr);
  let changed = !last || last.length !== a.length;
  if (!changed) for (let i = 0; i < n; i++) if (a[i] !== last![i]) {
    changed = true;
    break;
  }
  if (!changed) return;
  if (!last || last.length !== a.length) {
    last = new Float32Array(a.length);
    lastUploads.set(attr, last);
  }
  for (let i = 0; i < n; i++) last[i] = a[i]!;
  attr.clearUpdateRanges();
  attr.needsUpdate = true;
}

/** Every mesh under `root`, typed (an `instanceof THREE.Mesh` check yields `any` type arguments). */
export function meshesIn(root: THREE.Object3D): THREE.Mesh[] {
  const out: THREE.Mesh[] = [];
  root.traverse((o) => {
    if ((o as THREE.Mesh).isMesh) out.push(o as THREE.Mesh);
  });
  return out;
}

/** A mesh's material or materials as a list. */
export function materialsOf(m: THREE.Mesh): THREE.Material[] {
  return Array.isArray(m.material) ? m.material : [m.material];
}
