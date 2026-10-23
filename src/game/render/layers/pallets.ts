/**
 * Instanced pallets: one InstancedMesh for wooden bases and one per load look
 * (a style in one of its looks, whole or part-used: models/cargo.ts), plus an
 * invisible instanced pick proxy. Hundreds of pallets cost a handful of draw
 * calls: a look gets its mesh the first time a pallet needs it, and a mesh
 * with nothing to draw is skipped.
 */
import * as THREE from 'three';
import type { GameState, Truck } from '../../../types/game';
import { PRODUCT_BY_SKU, SKU_COLORS } from '../../../data/products';
import type { SiteLayout } from '../../layout/siteLayout';
import { palletWorldPos } from '../../simulation/helpers';
import { detailCaster, uploadIfChanged, vertexColorMaterial } from '../geo';
import { CAGE_STYLES, OWN_COLOUR_STYLES, loadLook, loadPieces, palletBaseGeometry, palletLoadGeometry } from '../models/cargo';
import { LOAD_SPACE } from '../models/vehicles';
import { palletShadow } from '../textures';
import { mastTilts, tiltedForkPoint } from '../forkliftPose';
import { FORKLIFT } from '../../config/balance';
import { FLOOR_Y } from '../../layout/siteLayout';
import { PICK_LAYER } from './vehicles';

const MAX = 700;
/** Room a load look's mesh starts with (it doubles when a site holds more of that look). */
const LOOK_START = 32;

/** One load look's instances this frame. */
interface LoadSet {
  im: THREE.InstancedMesh;
  n: number;
}

/**
 * What a pallet's load looks like: its style's look from the pallet's own variation seed, and how many of the load's
 * pieces show (a part-used pallet shows fewer cartons, crates, drums or boxes, layer by layer; wrapped water is drawn
 * shorter instead, `squash`; a cage or a machine always whole).
 */
export function loadOf(style: string, variant: number, fraction: number): { look: number; pieces: number; squash: number } {
  const look = loadLook(style, variant);
  const all = loadPieces(style, look);
  const f = Math.max(0, Math.min(1, fraction));
  if (all === null) return { look, pieces: Infinity, squash: style === 'wrapped' ? Math.max(0.38, f) : 1 };
  const pieces = Math.max(1, Math.min(all, Math.ceil(f * all - 1e-9)));
  return { look, pieces: pieces >= all ? Infinity : pieces, squash: 1 };
}

/**
 * Where a pallet aboard a truck stands in its load space, while the truck stands open at a dock (docked, its shutter
 * up: the simulation's `doors`), so the load shows through the open rear; null otherwise (the box is shut and nothing
 * shows). Two abreast, rows from the front of the box; a delivery's first pallet aboard stands at the rear (it comes
 * off first), an order's first one loaded at the front. A row is shortened only if the truck takes more rows than its
 * box has room for at full length (`along` < 1). From the truck's chain (front axle, kingpin, rear axle) as drawn.
 */
export function truckCargoSpot(t: Truck, palletId: string, alpha = 1): { x: number; y: number; z: number; yaw: number; along: number } | null {
  if (!(t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting') || t.doors <= 0.01 || t.pts.length < 2) return null;
  const i = t.cargo.indexOf(palletId);
  if (i < 0) return null;
  const n = t.cargo.length;
  const slot = t.direction === 'inbound' ? n - 1 - i : i;
  const ls = LOAD_SPACE[t.kind];
  const semi = t.kind === 'semi' && t.pts.length >= 3;
  const p = (k: number) => {
    const a = t.prevPts[k] ?? t.pts[k]!;
    const b = t.pts[k]!;
    return { x: a.x + (b.x - a.x) * alpha, z: a.z + (b.z - a.z) * alpha };
  };
  const o = semi ? p(1) : p(0);
  const behind = semi ? p(2) : p(1);
  const h = Math.atan2(o.z - behind.z, o.x - behind.x);
  const rows = Math.max(1, Math.ceil(Math.max(t.capacity, n) / 2));
  const room = ls.front - 0.08 - (ls.rear + 0.14);
  const spacing = Math.min(1.24, room / rows);
  const along = ls.front - 0.08 - (Math.floor(slot / 2) + 0.5) * spacing;
  const across = (slot % 2 ? 1 : -1) * 0.53;
  const c = Math.cos(h);
  const sn = Math.sin(h);
  return { x: o.x + along * c - across * sn, y: ls.bed + 0.006, z: o.z + along * sn + across * c, yaw: -h, along: Math.min(1, (spacing - 0.04) / 1.2) };
}

export class PalletLayer {
  readonly group = new THREE.Group();
  private base: THREE.InstancedMesh;
  private loads = new Map<string, LoadSet>();
  readonly pick: THREE.InstancedMesh;
  /** The soft shade under each pallet standing on something (the floor, a rack's deck, a trailer's floor): not under one on the forks. */
  private shade: THREE.InstancedMesh;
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
    this.base.name = 'pallet-bases';
    this.base.castShadow = true;
    this.base.receiveShadow = true;
    this.base.frustumCulled = false;
    this.group.add(this.base);
    this.base.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(MAX * 3), 3);
    // the footprint's shade lies a centimetre over what the pallet stands on, under its bottom boards; drawn after the
    // floor and its paint, without writing depth, so it never hides anything
    const shadeGeo = new THREE.PlaneGeometry(1.2 * 1.45, 1.0 * 1.6);
    shadeGeo.rotateX(-Math.PI / 2);
    this.shade = new THREE.InstancedMesh(shadeGeo, new THREE.MeshBasicMaterial({ map: palletShadow(), transparent: true, depthWrite: false, color: '#ffffff' }), MAX);
    this.shade.frustumCulled = false;
    this.shade.renderOrder = 2;
    this.shade.name = 'pallet-shades';
    this.shade.count = 0;
    this.group.add(this.shade);
    this.pick = new THREE.InstancedMesh(new THREE.BoxGeometry(1.25, 1.2, 1.1), new THREE.MeshBasicMaterial({ visible: false }), MAX);
    this.pick.layers.set(PICK_LAYER);
    this.pick.frustumCulled = false;
    this.group.add(this.pick);
  }

  /** The instances of one load look, with room for one more (a bigger mesh replaces a full one, keeping what it holds). */
  private loadSet(style: string, look: number, pieces: number): LoadSet {
    const key = `${style}:${look}:${pieces}`;
    let set = this.loads.get(key);
    if (!set) {
      set = { im: this.makeLoad(palletLoadGeometry(style, look, pieces), LOOK_START), n: 0 };
      this.loads.set(key, set);
    }
    const cap = set.im.instanceMatrix.count;
    if (set.n >= cap) {
      const bigger = this.makeLoad(set.im.geometry, Math.min(MAX, cap * 2));
      (bigger.instanceMatrix.array as Float32Array).set(set.im.instanceMatrix.array);
      (bigger.instanceColor!.array as Float32Array).set(set.im.instanceColor!.array);
      this.group.remove(set.im);
      set.im.dispose();
      set.im = bigger;
    }
    return set;
  }

  private makeLoad(geo: THREE.BufferGeometry, capacity: number): THREE.InstancedMesh {
    // the loads' shadows at High and Ultra (geo.detailCaster); below, the pallet's contact shade grounds them
    const im = detailCaster(new THREE.InstancedMesh(geo, vertexColorMaterial(), capacity));
    im.name = 'pallet-loads';
    im.receiveShadow = true;
    im.frustumCulled = false;
    im.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(capacity * 3), 3);
    im.count = 0;
    this.group.add(im);
    return im;
  }

  /** `hidden`: consignments drawn elsewhere for now (sliding down a chute into their cage: layers/hub.ts). */
  update(s: GameState, L: SiteLayout, alpha: number, interiorVisible: boolean, hidden?: ReadonlySet<string>): void {
    for (const set of this.loads.values()) set.n = 0;
    let n = 0;
    let shades = 0;
    /** Wooden pallets drawn (mail and parcels stand in roll cages, which have wheels of their own). */
    let bases = 0;
    this.ids.length = 0;
    for (const p of Object.values(s.pallets)) {
      if (n >= MAX) break;
      const pr = PRODUCT_BY_SKU[p.sku];
      if (!pr || hidden?.has(p.id)) continue;
      // aboard a truck: drawn in its load space while it stands open at a dock (the rest of the time the box is shut);
      // not pickable there (the truck is)
      const truck = p.loc.kind === 'truck' ? s.trucks[p.loc.truckId] : undefined;
      const aboard = truck ? truckCargoSpot(truck, p.id, alpha) : null;
      let along = 1;
      if (aboard) {
        this.e.set(0, aboard.yaw + (p.variant - 0.5) * 0.03, 0, 'YXZ');
        this.pos.set(aboard.x, aboard.y, aboard.z);
        along = aboard.along;
      } else {
        const wp = palletWorldPos(s, L, p, alpha);
        if (!wp.visible) continue;
        // pallets sit across the forks / rack depth; on the forks, tilted back with the mast about its pivot
        const tilt = p.loc.kind === 'forklift' ? mastTilts.of(p.loc.forkliftId) : 0;
        if (tilt !== 0) {
          const at = tiltedForkPoint(FORKLIFT.reach, wp.y - FLOOR_Y, tilt);
          const back = FORKLIFT.reach - at.along;
          wp.x -= Math.cos(wp.heading) * back;
          wp.z -= Math.sin(wp.heading) * back;
          wp.y = FLOOR_Y + at.up;
        }
        this.e.set(tilt, -(wp.heading + Math.PI / 2) + (p.variant - 0.5) * 0.06, 0, 'YXZ');
        this.pos.set(wp.x, wp.y, wp.z);
      }
      this.q.setFromEuler(this.e);
      this.scl.set(along, 1, 1);
      this.m.compose(this.pos, this.q, this.scl);
      const cage = CAGE_STYLES.has(pr.style);
      if (p.loc.kind !== 'forklift') {
        this.pos.y += 0.01;
        this.m.compose(this.pos, this.q, this.scl);
        this.shade.setMatrixAt(shades++, this.m);
        this.pos.y -= 0.01;
        this.m.compose(this.pos, this.q, this.scl);
      }
      if (!cage) {
        this.base.setMatrixAt(bases, this.m);
        this.base.setColorAt(bases, this.white);
        bases++;
      }
      // the load in its look, with as many of its pieces as the pallet still holds (a cage keeps its height: it is the
      // sacks or parcels in it that go)
      const look = loadOf(pr.style, p.variant, cage ? 1 : p.units / pr.unitsPerPallet);
      this.scl.set(along, look.squash, 1);
      this.m.compose(this.pos, this.q, this.scl);
      const set = this.loadSet(pr.style, look.look, look.pieces);
      set.im.setMatrixAt(set.n, this.m);
      // cages and machine parts are drawn in their own colours (grey sacks, brown parcels, timber); goods take their product's
      this.col.set(OWN_COLOUR_STYLES.has(pr.style) ? '#ffffff' : (SKU_COLORS[p.sku] ?? '#d6a96d'));
      if (p.damaged) this.col.lerp(this.damaged, 0.55);
      set.im.setColorAt(set.n, this.col);
      set.n++;
      // pick proxy
      this.pos.y += 0.6;
      this.scl.set(1, 1, 1);
      this.m.compose(this.pos, this.q, this.scl);
      const indoor = p.loc.kind === 'slot' || p.loc.kind === 'forklift' || p.loc.kind === 'staff';
      if (!aboard && (!indoor || interiorVisible)) {
        this.pick.setMatrixAt(this.ids.length, this.m);
        this.ids.push(p.id);
      }
      n++;
    }
    // only what is drawn, and only when it moved or changed, goes to the GPU (geo.uploadIfChanged: a stored pallet does
    // not move, and re-sending every buffer every frame made the Intel late by a frame now and then)
    this.shade.count = shades;
    uploadIfChanged(this.shade.instanceMatrix, shades);
    this.base.count = bases;
    uploadIfChanged(this.base.instanceMatrix, bases);
    if (this.base.instanceColor) uploadIfChanged(this.base.instanceColor, bases);
    for (const { im, n: count } of this.loads.values()) {
      im.count = count;
      im.visible = count > 0;
      if (count === 0) continue;
      uploadIfChanged(im.instanceMatrix, count);
      if (im.instanceColor) uploadIfChanged(im.instanceColor, count);
    }
    this.pick.count = this.ids.length;
    this.pick.instanceMatrix.needsUpdate = true;
    this.pick.computeBoundingSphere();
  }
}
