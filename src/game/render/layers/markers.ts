/**
 * Selection and hover brackets, route previews, target markers and alert pins.
 */
import * as THREE from 'three';
import type { Vec2 } from '../../../types/game';
import { P } from '../palette';
import { pinTexture, ringTexture } from '../textures';
import { uploadIfChanged } from '../geo';

export interface Footprint {
  x: number;
  z: number;
  y: number;
  length: number;
  width: number;
  heading: number;
}

/** Four L-shaped corner brackets plus a translucent fill. */
class Brackets {
  readonly group = new THREE.Group();
  private bars: THREE.Mesh[] = [];
  private fill: THREE.Mesh;
  private barMat: THREE.MeshBasicMaterial;

  constructor(color: string, fillOpacity: number, opacity = 1) {
    const mat = new THREE.MeshBasicMaterial({ color, transparent: opacity < 1, opacity, depthWrite: false });
    this.barMat = mat;
    for (let i = 0; i < 8; i++) {
      const m = new THREE.Mesh(new THREE.BoxGeometry(1, 0.06, 1), mat);
      m.renderOrder = 4;
      this.bars.push(m);
      this.group.add(m);
    }
    this.fill = new THREE.Mesh(
      new THREE.PlaneGeometry(1, 1),
      new THREE.MeshBasicMaterial({ color, transparent: true, opacity: fillOpacity, depthWrite: false }),
    );
    this.fill.rotation.x = -Math.PI / 2;
    this.fill.renderOrder = 3;
    this.group.add(this.fill);
    this.group.visible = false;
  }

  /** Corners drawn over whatever stands in front of them (racks, a forklift's own load), or hidden by it as usual. */
  set seeThrough(on: boolean) {
    this.barMat.depthTest = !on;
  }

  set(f: Footprint | null, pad: number, thickness: number): void {
    if (!f) {
      this.group.visible = false;
      return;
    }
    this.group.visible = true;
    this.group.position.set(f.x, f.y + 0.06, f.z);
    this.group.rotation.y = -f.heading;
    const L = f.length + pad * 2;
    const W = f.width + pad * 2;
    const arm = Math.min(1.6, Math.min(L, W) * 0.32);
    let i = 0;
    for (const sx of [-1, 1]) {
      for (const sz of [-1, 1]) {
        const cx = (sx * L) / 2;
        const cz = (sz * W) / 2;
        const a = this.bars[i++]!;
        a.scale.set(arm, 1, thickness);
        a.position.set(cx - (sx * arm) / 2, 0, cz - (sz * thickness) / 2);
        const b = this.bars[i++]!;
        b.scale.set(thickness, 1, arm);
        b.position.set(cx - (sx * thickness) / 2, 0, cz - (sz * arm) / 2);
      }
    }
    this.fill.scale.set(L, W, 1);
  }
}

/** Flat ribbon following a polyline. */
class Ribbon {
  readonly mesh: THREE.Mesh;
  private key = '';
  constructor(color: string, opacity: number) {
    this.mesh = new THREE.Mesh(new THREE.BufferGeometry(), new THREE.MeshBasicMaterial({ color, transparent: true, opacity, depthWrite: false, side: THREE.DoubleSide }));
    this.mesh.renderOrder = 3;
    this.mesh.visible = false;
  }

  set(points: Vec2[] | null, width: number, y: number, key: string): void {
    if (!points || points.length < 2) {
      this.mesh.visible = false;
      this.key = '';
      return;
    }
    this.mesh.visible = true;
    if (key === this.key) return;
    this.key = key;
    const pos: number[] = [];
    const idx: number[] = [];
    for (let i = 0; i < points.length; i++) {
      const a = points[Math.max(0, i - 1)]!;
      const b = points[Math.min(points.length - 1, i + 1)]!;
      let dx = b.x - a.x;
      let dz = b.z - a.z;
      const l = Math.hypot(dx, dz) || 1;
      dx /= l;
      dz /= l;
      const p = points[i]!;
      pos.push(p.x - dz * width * 0.5, y, p.z + dx * width * 0.5, p.x + dz * width * 0.5, y, p.z - dx * width * 0.5);
      if (i > 0) {
        const k = i * 2;
        idx.push(k - 2, k - 1, k, k - 1, k + 1, k);
      }
    }
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    g.setIndex(idx);
    this.mesh.geometry.dispose();
    this.mesh.geometry = g;
  }
}

/** Dots spaced along a polyline (instanced discs). */
class Dots {
  readonly mesh: THREE.InstancedMesh;
  private key = '';
  constructor(color: string, max = 220) {
    const g = new THREE.CircleGeometry(0.28, 12);
    g.rotateX(-Math.PI / 2);
    this.mesh = new THREE.InstancedMesh(g, new THREE.MeshBasicMaterial({ color, transparent: true, opacity: 0.95, depthWrite: false }), max);
    this.mesh.renderOrder = 4;
    this.mesh.count = 0;
    this.mesh.frustumCulled = false;
  }
  set(points: Vec2[] | null, spacing: number, y: number, key: string, phase = 0): void {
    if (!points || points.length < 2) {
      this.mesh.count = 0;
      this.key = '';
      return;
    }
    if (key === this.key && phase === 0) return;
    this.key = key;
    const m = new THREE.Matrix4();
    let n = 0;
    let carry = phase % spacing;
    for (let i = 1; i < points.length && n < this.mesh.instanceMatrix.count; i++) {
      const a = points[i - 1]!;
      const b = points[i]!;
      const l = Math.hypot(b.x - a.x, b.z - a.z);
      let s = carry;
      while (s < l && n < this.mesh.instanceMatrix.count) {
        const t = s / l;
        m.makeTranslation(a.x + (b.x - a.x) * t, y, a.z + (b.z - a.z) * t);
        this.mesh.setMatrixAt(n++, m);
        s += spacing;
      }
      carry = s - l;
    }
    this.mesh.count = n;
    uploadIfChanged(this.mesh.instanceMatrix, n);
  }
}

export interface PinSpec {
  x: number;
  y: number;
  z: number;
  color: 'blue' | 'amber' | 'red';
}

export class MarkerLayer {
  readonly group = new THREE.Group();
  readonly selection = new Brackets(P.select, 0.13);
  readonly hover = new Brackets(P.hover, 0.06, 0.85);
  readonly preview = new Brackets('#1f9d62', 0.16);
  readonly route = new Ribbon(P.route, 0.8);
  readonly routeDots = new Dots(P.route);
  /** What holds the selected forklift (or the selected dock's truck) up: amber brackets on it and a dotted line to it. */
  readonly cause = new Brackets(P.pinAmber, 0.1);
  readonly causeDots = new Dots(P.pinAmber, 60);
  private target: THREE.Mesh;
  private targetPin: THREE.Sprite;
  private pins: THREE.Sprite[] = [];
  private pinMats: Record<PinSpec['color'], THREE.SpriteMaterial>;

  constructor() {
    this.group.name = 'markers';
    this.group.add(this.selection.group, this.hover.group, this.preview.group, this.route.mesh, this.routeDots.mesh, this.cause.group, this.causeDots.mesh);
    // what holds the selection up is drawn over its route where the two run together (into the lane it waits for)
    for (const m of this.cause.group.children) m.renderOrder += 1;
    this.causeDots.mesh.renderOrder = 5;
    this.target = new THREE.Mesh(
      new THREE.PlaneGeometry(4.4, 4.4),
      new THREE.MeshBasicMaterial({ map: ringTexture(), color: P.select, transparent: true, depthWrite: false }),
    );
    this.target.rotation.x = -Math.PI / 2;
    this.target.renderOrder = 4;
    this.target.visible = false;
    this.pinMats = {
      blue: new THREE.SpriteMaterial({ map: pinTexture(P.pinBlue), depthWrite: false }),
      amber: new THREE.SpriteMaterial({ map: pinTexture(P.pinAmber), depthWrite: false }),
      red: new THREE.SpriteMaterial({ map: pinTexture(P.pinRed), depthWrite: false }),
    };
    this.targetPin = new THREE.Sprite(this.pinMats.blue);
    this.targetPin.scale.set(1.5, 1.9, 1);
    this.targetPin.center.set(0.5, 0);
    this.targetPin.visible = false;
    this.group.add(this.target, this.targetPin);
  }

  /**
   * What WebGL should build ahead (WorldRenderer.warmUp): a pin of each colour, and their textures. The pins over the
   * interior first show when the roof lifts (the Operations view's first press), or when a forklift first breaks down;
   * built then, they cost a stalled frame.
   */
  warmObjects(): THREE.Object3D[] {
    return Object.values(this.pinMats).map((m) => new THREE.Sprite(m));
  }

  /** The pins' textures (uploaded ahead with warmObjects). */
  warmTextures(): THREE.Texture[] {
    return Object.values(this.pinMats).flatMap((m) => (m.map ? [m.map] : []));
  }

  setTarget(p: { x: number; y: number; z: number } | null, time: number): void {
    if (!p) {
      this.target.visible = false;
      this.targetPin.visible = false;
      return;
    }
    this.target.visible = true;
    this.targetPin.visible = true;
    const pulse = 1 + Math.sin(time * 4) * 0.06;
    this.target.scale.set(pulse, pulse, 1);
    this.target.position.set(p.x, p.y + 0.07, p.z);
    this.targetPin.position.set(p.x, p.y + 3.2 + Math.sin(time * 3) * 0.25, p.z);
  }

  setPins(pins: PinSpec[], time: number): void {
    while (this.pins.length < pins.length) {
      const sp = new THREE.Sprite(this.pinMats.blue);
      sp.center.set(0.5, 0);
      sp.scale.set(1.3, 1.65, 1);
      sp.renderOrder = 6;
      this.pins.push(sp);
      this.group.add(sp);
    }
    this.pins.forEach((sp, i) => {
      const p = pins[i];
      if (!p) {
        sp.visible = false;
        return;
      }
      sp.visible = true;
      sp.material = this.pinMats[p.color];
      sp.position.set(p.x, p.y + Math.sin(time * 2.6 + i) * 0.22, p.z);
    });
  }
}
