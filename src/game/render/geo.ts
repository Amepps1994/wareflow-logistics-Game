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

/** One shared material for all vertex-coloured geometry. */
let sharedVC: THREE.MeshLambertMaterial | null = null;
export function vertexColorMaterial(): THREE.MeshLambertMaterial {
  if (!sharedVC) sharedVC = new THREE.MeshLambertMaterial({ vertexColors: true });
  return sharedVC;
}

export function mesh(geo: THREE.BufferGeometry, material: THREE.Material = vertexColorMaterial(), shadows: 'both' | 'cast' | 'receive' | 'none' = 'both'): THREE.Mesh {
  const m = new THREE.Mesh(geo, material);
  m.castShadow = shadows === 'both' || shadows === 'cast';
  m.receiveShadow = shadows === 'both' || shadows === 'receive';
  return m;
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
