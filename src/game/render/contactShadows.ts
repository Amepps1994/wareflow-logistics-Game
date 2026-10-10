/**
 * Soft contact shadows baked onto the ground: a darkening that fades out
 * within a metre or two of where a wall, a rack or a container meets the
 * floor. Real shadows (Graphics: High and Balanced) only fall away from the
 * sun; this is the ambient occlusion that grounds everything at every setting,
 * including Low, which draws no shadows at all. One merged, transparent mesh
 * per layer, built once.
 */
import * as THREE from 'three';

/** Fraction of the strength left at each ring, from the edge outwards (an approximation of an exponential fade). Few rings: the software renderer pays for every triangle. */
const RINGS: readonly [number, number][] = [
  [0, 1],
  [0.35, 0.32],
  [1, 0],
];

let material: THREE.MeshBasicMaterial | null = null;
function contactMaterial(): THREE.MeshBasicMaterial {
  material ??= new THREE.MeshBasicMaterial({
    color: '#1a2442',
    vertexColors: true,
    transparent: true,
    depthWrite: false,
    polygonOffset: true,
    polygonOffsetFactor: -1,
    polygonOffsetUnits: -2,
  });
  material.userData.shared = true;
  return material;
}

export class ContactShadows {
  private pos: number[] = [];
  private alpha: number[] = [];

  /** A flat triangle facing up (wound so its front faces the sky, which is all the camera ever sees). */
  private tri(ax: number, az: number, aa: number, bx: number, bz: number, ba: number, cx: number, cz: number, ca: number, y: number): void {
    if ((bz - az) * (cx - ax) - (bx - ax) * (cz - az) >= 0) {
      this.pos.push(ax, y, az, bx, y, bz, cx, y, cz);
      this.alpha.push(aa, ba, ca);
    } else {
      this.pos.push(ax, y, az, cx, y, cz, bx, y, bz);
      this.alpha.push(aa, ca, ba);
    }
  }

  /**
   * A shadow strip along the segment a→b that fades out over `r` metres in
   * direction (nx, nz) (a unit vector, normally away from the wall).
   */
  edge(ax: number, az: number, bx: number, bz: number, nx: number, nz: number, r: number, strength: number, y: number): this {
    for (let i = 0; i < RINGS.length - 1; i++) {
      const [d0, a0] = RINGS[i]!;
      const [d1, a1] = RINGS[i + 1]!;
      const o0x = nx * r * d0;
      const o0z = nz * r * d0;
      const o1x = nx * r * d1;
      const o1z = nz * r * d1;
      const s0 = strength * a0;
      const s1 = strength * a1;
      this.tri(ax + o0x, az + o0z, s0, bx + o0x, bz + o0z, s0, bx + o1x, bz + o1z, s1, y);
      this.tri(ax + o0x, az + o0z, s0, bx + o1x, bz + o1z, s1, ax + o1x, az + o1z, s1, y);
    }
    return this;
  }

  /** A rounded fade around the outside of a corner at (x, z), between the directions a0 and a1 (radians). */
  private corner(x: number, z: number, a0: number, a1: number, r: number, strength: number, y: number): void {
    const steps = 3;
    for (let k = 0; k < steps; k++) {
      const t0 = a0 + ((a1 - a0) * k) / steps;
      const t1 = a0 + ((a1 - a0) * (k + 1)) / steps;
      const c0 = Math.cos(t0);
      const s0 = Math.sin(t0);
      const c1 = Math.cos(t1);
      const s1 = Math.sin(t1);
      for (let i = 0; i < RINGS.length - 1; i++) {
        const [d0, al0] = RINGS[i]!;
        const [d1, al1] = RINGS[i + 1]!;
        const p0 = strength * al0;
        const p1 = strength * al1;
        // the innermost ring starts at the corner itself: one triangle, not a quad
        if (d0 > 0) this.tri(x + c0 * r * d0, z + s0 * r * d0, p0, x + c1 * r * d0, z + s1 * r * d0, p0, x + c1 * r * d1, z + s1 * r * d1, p1, y);
        this.tri(x + c0 * r * d0, z + s0 * r * d0, p0, x + c1 * r * d1, z + s1 * r * d1, p1, x + c0 * r * d1, z + s0 * r * d1, p1, y);
      }
    }
  }

  /**
   * Shadow all round a box standing on the ground from (x0, z0) to (x1, z1),
   * fading out over `r` metres; `fill` also darkens the ground under it (for
   * open frames such as racks), 0 for solid boxes.
   */
  around(x0: number, z0: number, x1: number, z1: number, r: number, strength: number, y: number, fill = 0): this {
    this.edge(x0, z0, x1, z0, 0, -1, r, strength, y);
    this.edge(x1, z1, x0, z1, 0, 1, r, strength, y);
    this.edge(x0, z1, x0, z0, -1, 0, r, strength, y);
    this.edge(x1, z0, x1, z1, 1, 0, r, strength, y);
    this.corner(x1, z0, -Math.PI / 2, 0, r, strength, y);
    this.corner(x1, z1, 0, Math.PI / 2, r, strength, y);
    this.corner(x0, z1, Math.PI / 2, Math.PI, r, strength, y);
    this.corner(x0, z0, Math.PI, Math.PI * 1.5, r, strength, y);
    if (fill > 0) {
      this.tri(x0, z0, fill, x1, z1, fill, x1, z0, fill, y);
      this.tri(x0, z0, fill, x0, z1, fill, x1, z1, fill, y);
    }
    return this;
  }

  /** `around` for a box centred at (x, z), `w` along x and `d` along z, optionally turned a quarter (rotated containers). */
  aroundBox(x: number, z: number, w: number, d: number, r: number, strength: number, y: number, quarterTurn = false): this {
    const hw = (quarterTurn ? d : w) / 2;
    const hd = (quarterTurn ? w : d) / 2;
    return this.around(x - hw, z - hd, x + hw, z + hd, r, strength, y);
  }

  get empty(): boolean {
    return this.pos.length === 0;
  }

  build(): THREE.Mesh {
    const g = new THREE.BufferGeometry();
    g.setAttribute('position', new THREE.Float32BufferAttribute(this.pos, 3));
    const colors = new Float32Array(this.alpha.length * 4);
    for (let i = 0; i < this.alpha.length; i++) {
      colors[i * 4] = 1;
      colors[i * 4 + 1] = 1;
      colors[i * 4 + 2] = 1;
      colors[i * 4 + 3] = this.alpha[i]!;
    }
    g.setAttribute('color', new THREE.BufferAttribute(colors, 4));
    g.computeBoundingSphere();
    const m = new THREE.Mesh(g, contactMaterial());
    m.name = 'contact-shadows';
    m.renderOrder = 1;
    this.pos = [];
    this.alpha = [];
    return m;
  }
}
