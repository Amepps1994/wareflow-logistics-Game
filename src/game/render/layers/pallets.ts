/**
 * Instanced pallets: one InstancedMesh for wooden bases and one per load
 * style, plus an invisible instanced pick proxy. Hundreds of pallets cost a
 * handful of draw calls.
 */
import * as THREE from 'three';
import type { GameState, LoadStyle } from '../../../types/game';
import { PRODUCT_BY_SKU, SKU_COLORS } from '../../../data/products';
import type { SiteLayout } from '../../layout/siteLayout';
import { palletWorldPos } from '../../simulation/helpers';
import { vertexColorMaterial } from '../geo';
import { CAGE_STYLES, palletBaseGeometry, palletLoadGeometry } from '../models/vehicles';
import { PICK_LAYER } from './vehicles';

const MAX = 700;
const STYLES: LoadStyle[] = ['cartons', 'crates', 'wrapped', 'drums', 'frozen', 'helmets', 'mailbags', 'parcels'];

export class PalletLayer {
  readonly group = new THREE.Group();
  private base: THREE.InstancedMesh;
  private loads = new Map<LoadStyle, THREE.InstancedMesh>();
  readonly pick: THREE.InstancedMesh;
  /** instanceId → pallet id for picking. */
  ids: string[] = [];
  private m = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private e = new THREE.Euler();
  private pos = new THREE.Vector3();
  private scl = new THREE.Vector3();
  private col = new THREE.Color();
  private damaged = new THREE.Color('#e86a5c');
  private white = new THREE.Color('#ffffff');

  constructor() {
    this.group.name = 'pallets';
    const mat = vertexColorMaterial();
    this.base = new THREE.InstancedMesh(palletBaseGeometry(), mat, MAX);
    this.base.castShadow = true;
    this.base.receiveShadow = true;
    this.base.frustumCulled = false;
    this.group.add(this.base);
    for (const st of STYLES) {
      const im = new THREE.InstancedMesh(palletLoadGeometry(st), mat, MAX);
      im.castShadow = true;
      im.receiveShadow = true;
      im.frustumCulled = false;
      im.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(MAX * 3), 3);
      this.loads.set(st, im);
      this.group.add(im);
    }
    this.base.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(MAX * 3), 3);
    this.pick = new THREE.InstancedMesh(new THREE.BoxGeometry(1.25, 1.2, 1.1), new THREE.MeshBasicMaterial({ visible: false }), MAX);
    this.pick.layers.set(PICK_LAYER);
    this.pick.frustumCulled = false;
    this.group.add(this.pick);
  }

  update(s: GameState, L: SiteLayout, alpha: number, interiorVisible: boolean): void {
    const counts = new Map<LoadStyle, number>();
    let n = 0;
    /** Wooden pallets drawn (mail and parcels stand in roll cages, which have wheels of their own). */
    let bases = 0;
    this.ids.length = 0;
    for (const p of Object.values(s.pallets)) {
      if (n >= MAX) break;
      const wp = palletWorldPos(s, L, p, alpha);
      if (!wp.visible) continue;
      const pr = PRODUCT_BY_SKU[p.sku];
      if (!pr) continue;
      // pallets sit across the forks / rack depth
      const yaw = -(wp.heading + Math.PI / 2) + (p.variant - 0.5) * 0.06;
      this.e.set(0, yaw, 0);
      this.q.setFromEuler(this.e);
      this.pos.set(wp.x, wp.y, wp.z);
      this.scl.set(1, 1, 1);
      this.m.compose(this.pos, this.q, this.scl);
      const cage = CAGE_STYLES.has(pr.style);
      if (!cage) {
        this.base.setMatrixAt(bases, this.m);
        this.base.setColorAt(bases, this.white);
        bases++;
      }
      // load (shorter when the pallet is partly used; a cage keeps its height, it is the sacks or parcels in it that go)
      const frac = cage ? 1 : Math.max(0.38, Math.min(1, p.units / pr.unitsPerPallet));
      this.scl.set(1, frac, 1);
      this.m.compose(this.pos, this.q, this.scl);
      const im = this.loads.get(pr.style)!;
      const k = counts.get(pr.style) ?? 0;
      im.setMatrixAt(k, this.m);
      // a cage is drawn in its own colours (grey sacks, brown parcels); goods take their product's colour
      this.col.set(cage ? '#ffffff' : (SKU_COLORS[p.sku] ?? '#d6a96d'));
      if (p.damaged) this.col.lerp(this.damaged, 0.55);
      im.setColorAt(k, this.col);
      counts.set(pr.style, k + 1);
      // pick proxy
      this.pos.y += 0.6;
      this.scl.set(1, 1, 1);
      this.m.compose(this.pos, this.q, this.scl);
      const indoor = p.loc.kind === 'slot' || p.loc.kind === 'forklift';
      if (!indoor || interiorVisible) {
        this.pick.setMatrixAt(this.ids.length, this.m);
        this.ids.push(p.id);
      }
      n++;
    }
    this.base.count = bases;
    this.base.instanceMatrix.needsUpdate = true;
    if (this.base.instanceColor) this.base.instanceColor.needsUpdate = true;
    for (const [st, im] of this.loads) {
      im.count = counts.get(st) ?? 0;
      im.instanceMatrix.needsUpdate = true;
      if (im.instanceColor) im.instanceColor.needsUpdate = true;
    }
    this.pick.count = this.ids.length;
    this.pick.instanceMatrix.needsUpdate = true;
    this.pick.computeBoundingSphere();
  }
}
