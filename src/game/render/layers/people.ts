/**
 * Staff on foot and forklift drivers: low-poly people in hi-vis vests
 * (orange operators, lime dock checkers, blue gate clerks) with white hard
 * hats, drawn with instancing. Walkers swing their legs as they go; a driver
 * sits on every crewed forklift (an uncrewed forklift has an empty seat).
 */
import * as THREE from 'three';
import type { GameState, StaffMember } from '../../../types/game';
import { FLOOR_Y } from '../../layout/siteLayout';
import { VEST_COLOR } from '../../config/staff';
import { GeoBuilder } from '../geo';
import { litMaterial } from '../nightLights';
import { lerpAngle } from '../../../utils/math';
import { PICK_LAYER } from './vehicles';
import { FORKLIFT_SEAT_Y } from '../models/vehicles';

const HIP = 0.86;
const SKIN = '#c99a73';
const SHIRT = '#2b3550';
const TROUSERS = '#30384a';

function legGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.17, HIP - 0.08, 0.16, 0, -(HIP - 0.08) / 2, 0, TROUSERS);
  b.box(0.27, 0.09, 0.17, 0.04, -HIP + 0.045, 0, '#1d222c'); // boot
  return b.build();
}

function vestGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.rbox(0.3, 0.6, 0.47, 0.07, 0, HIP + 0.31, 0, '#ffffff');
  return b.build();
}

function bandGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(0.315, 0.06, 0.485, 0, HIP + 0.17, 0, '#ffffff');
  b.box(0.315, 0.05, 0.485, 0, HIP + 0.4, 0, '#ffffff');
  return b.build();
}

function bodyGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  for (const z of [-0.29, 0.29]) {
    b.box(0.13, 0.52, 0.12, 0, HIP + 0.3, z, SHIRT);
    b.box(0.11, 0.09, 0.1, 0.01, HIP + 0.02, z, SKIN);
  }
  b.box(0.1, 0.08, 0.1, 0, HIP + 0.64, 0, SKIN); // neck
  b.sphere(0.125, 0, HIP + 0.78, 0, SKIN, 10, 8);
  // hard hat: dome and brim
  b.sphere(0.145, 0, HIP + 0.84, 0, '#f6f8fc', 12, 6, { top: 1 });
  b.cyl(0.19, 0.19, 0.025, 14, 0.03, HIP + 0.83, 0, '#e9edf5');
  return b.build();
}

const MAX_START = 48;
const Z_AXIS = new THREE.Vector3(0, 0, 1);

export class PeopleLayer {
  readonly group = new THREE.Group();
  /** Invisible pick boxes (layer 1); instance i belongs to ids[i]. */
  pick: THREE.InstancedMesh;
  ids: string[] = [];
  /** Indoor flag per pick instance (picking inside needs the cutaway). */
  indoor: boolean[] = [];
  private body: THREE.InstancedMesh;
  private vest: THREE.InstancedMesh;
  private band: THREE.InstancedMesh;
  private legL: THREE.InstancedMesh;
  private legR: THREE.InstancedMesh;
  private capacity = 0;
  private m = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private e = new THREE.Euler();
  private v = new THREE.Vector3();
  private one = new THREE.Vector3(1, 1, 1);
  private color = new THREE.Color();
  private q2 = new THREE.Quaternion();
  private swingQ = new THREE.Quaternion();
  private hip = new THREE.Vector3();

  constructor() {
    this.group.name = 'people';
    this.body = this.make(bodyGeometry(), litMaterial({ vertexColors: true }));
    this.vest = this.make(vestGeometry(), litMaterial({ vertexColors: true }));
    this.band = this.make(bandGeometry(), new THREE.MeshBasicMaterial({ color: '#e6edf7' }));
    this.legL = this.make(legGeometry(), litMaterial({ vertexColors: true }));
    this.legR = this.make(legGeometry(), litMaterial({ vertexColors: true }));
    this.pick = this.makePick();
    this.grow(MAX_START);
  }

  private make(geo: THREE.BufferGeometry, mat: THREE.Material): THREE.InstancedMesh {
    const im = new THREE.InstancedMesh(geo, mat, 1);
    im.castShadow = true;
    im.frustumCulled = false;
    im.count = 0;
    return im;
  }

  private makePick(): THREE.InstancedMesh {
    const im = new THREE.InstancedMesh(new THREE.BoxGeometry(0.8, 1.9, 0.8).translate(0, 0.95, 0), new THREE.MeshBasicMaterial({ visible: false }), 1);
    im.layers.set(PICK_LAYER);
    im.count = 0;
    return im;
  }

  /** Re-create the instanced meshes with room for `n` people. */
  private grow(n: number): void {
    const swap = (old: THREE.InstancedMesh, colored = false) => {
      const im = new THREE.InstancedMesh(old.geometry, old.material, n);
      im.castShadow = old.castShadow;
      im.frustumCulled = false;
      im.layers.mask = old.layers.mask;
      im.count = 0;
      if (colored) im.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(n * 3).fill(1), 3);
      this.group.remove(old);
      this.group.add(im);
      return im;
    };
    this.body = swap(this.body);
    this.vest = swap(this.vest, true);
    this.band = swap(this.band);
    this.legL = swap(this.legL);
    this.legR = swap(this.legR);
    this.pick = swap(this.pick);
    // instances move every frame: keep the raycast bounds wide open
    this.pick.boundingSphere = new THREE.Sphere(new THREE.Vector3(), 1e5);
    this.capacity = n;
  }

  update(s: GameState, alpha: number): void {
    const people = Object.values(s.staff ?? {});
    const shown: { m: StaffMember; x: number; y: number; z: number; h: number; seated: boolean }[] = [];
    for (const m of people) {
      // at home, or at a desk inside the office block
      if (m.status === 'offsite' || (m.post?.kind === 'office' && m.status === 'working')) continue;
      const aboard = m.post?.kind === 'forklift' && (m.status === 'working' || m.status === 'handover') && s.forklifts[m.post.id]?.driverId === m.id;
      if (aboard) {
        const f = s.forklifts[(m.post as { id: string }).id]!;
        const x = f.prevX + (f.x - f.prevX) * alpha;
        const z = f.prevZ + (f.z - f.prevZ) * alpha;
        const h = lerpAngle(f.prevHeading, f.heading, alpha);
        // the seat is 0.38 m behind the forklift's centre; the hips go on its cushion
        shown.push({ m, x: x - Math.cos(h) * 0.38, y: FLOOR_Y + FORKLIFT_SEAT_Y - HIP, z: z - Math.sin(h) * 0.38, h, seated: true });
        continue;
      }
      const x = m.prevX + (m.x - m.prevX) * alpha;
      const z = m.prevZ + (m.z - m.prevZ) * alpha;
      const h = lerpAngle(m.prevHeading, m.heading, alpha);
      shown.push({ m, x, y: m.indoor ? FLOOR_Y : 0.02, z, h, seated: false });
    }
    if (shown.length > this.capacity) this.grow(Math.max(shown.length, this.capacity * 2));
    this.ids.length = 0;
    this.indoor.length = 0;
    shown.forEach((p, i) => {
      this.q.setFromEuler(this.e.set(0, -p.h, 0));
      this.v.set(p.x, p.y, p.z);
      this.m.compose(this.v, this.q, this.one);
      this.body.setMatrixAt(i, this.m);
      this.vest.setMatrixAt(i, this.m);
      this.band.setMatrixAt(i, this.m);
      this.vest.setColorAt(i, this.color.set(VEST_COLOR[p.m.role]));
      // legs swing from the hips while walking; tucked away when seated
      const swing = p.seated ? 0 : p.m.speed > 0.05 ? Math.sin(p.m.stride * 4.2) * 0.55 : 0;
      for (const [leg, side, sign] of [
        [this.legL, -0.11, 1],
        [this.legR, 0.11, -1],
      ] as const) {
        if (p.seated) {
          this.m.makeScale(0, 0, 0);
        } else {
          this.q2.copy(this.q).multiply(this.swingQ.setFromAxisAngle(Z_AXIS, swing * sign));
          this.hip.set(0, HIP, side).applyQuaternion(this.q).add(this.v);
          this.m.compose(this.hip, this.q2, this.one);
        }
        leg.setMatrixAt(i, this.m);
      }
      // pick box (walkers only: drivers are picked with their forklift)
      if (p.seated) this.m.makeScale(0, 0, 0);
      else this.m.compose(this.v, this.q, this.one);
      this.pick.setMatrixAt(i, this.m);
      this.ids.push(p.m.id);
      this.indoor.push(p.m.indoor);
    });
    for (const im of [this.body, this.vest, this.band, this.legL, this.legR, this.pick]) {
      im.count = shown.length;
      im.instanceMatrix.needsUpdate = true;
    }
    if (this.vest.instanceColor) this.vest.instanceColor.needsUpdate = true;
  }

  /** Where a label above someone's head goes. */
  anchorOf(s: GameState, id: string): THREE.Vector3 | null {
    const i = this.ids.indexOf(id);
    if (i < 0) return null;
    this.pick.getMatrixAt(i, this.m);
    const p = new THREE.Vector3().setFromMatrixPosition(this.m);
    const m = s.staff?.[id];
    if (!m) return null;
    return p.add(new THREE.Vector3(0, 2.3, 0));
  }

  clear(): void {
    for (const im of [this.body, this.vest, this.band, this.legL, this.legR, this.pick]) im.count = 0;
    this.ids.length = 0;
  }
}
