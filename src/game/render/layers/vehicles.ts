/**
 * Trucks and forklifts. Views are pooled by entity id and updated every frame
 * from the simulation, interpolating between the last two ticks.
 */
import * as THREE from 'three';
import type { Forklift, GameState, Truck, YardTractor } from '../../../types/game';
import { carrier } from '../../../data/carriers';
import { TRUCK_SPECS } from '../../config/vehicles';
import { FLOOR_Y } from '../../layout/siteLayout';
import { vehicleMaterial } from '../geo';
import { FORKLIFT_GUARD_Y, decalGeometry, forkliftGeometries, tractorGeometry, truckGeometries } from '../models/vehicles';
import { carrierDecal, rectShadow, tractorBayTexture } from '../textures';
import { TRACTOR, spotX } from '../../systems/yardSystem';
import { lerpAngle } from '../../../utils/math';
import { glowingMaterial, headlightBeam, litMaterial, type LitMaterial } from '../nightLights';

export const PICK_LAYER = 1;

const shadowMat = new THREE.MeshBasicMaterial({ map: rectShadow(), transparent: true, depthWrite: false, color: '#ffffff' });
const pickMat = new THREE.MeshBasicMaterial({ visible: false });
const reverseLightMat = new THREE.MeshBasicMaterial({ color: '#ffffff' });
const beaconOn = new THREE.MeshBasicMaterial({ color: '#ffb020' });
const beaconOff = new THREE.MeshLambertMaterial({ color: '#c2731a' });
const decalMats = new Map<string, LitMaterial>();
let lampsOffMat: LitMaterial | null = null;

/** A forklift's lamp lenses while it is parked: their own pale colour, no glow after dark (made once the material tier is known). */
function lampsOff(): LitMaterial {
  if (!lampsOffMat) {
    lampsOffMat = litMaterial({ vertexColors: true }, { roughness: 0.3 });
    lampsOffMat.userData.shared = true;
  }
  return lampsOffMat;
}

function decalMat(name: string, accent: string): LitMaterial {
  let m = decalMats.get(name);
  if (!m) {
    m = litMaterial({ map: carrierDecal(name, accent), transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -2 }, { roughness: 0.5 });
    decalMats.set(name, m);
  }
  return m;
}

function shadowPlane(len: number, width: number): THREE.Mesh {
  const m = new THREE.Mesh(new THREE.PlaneGeometry(len + 1.2, width + 1.1), shadowMat);
  m.rotation.x = -Math.PI / 2;
  m.renderOrder = 2;
  return m;
}

function pickBox(w: number, h: number, d: number, x: number, y: number, z: number, entity: { kind: string; id: string }): THREE.Mesh {
  const m = new THREE.Mesh(new THREE.BoxGeometry(w, h, d), pickMat);
  m.position.set(x, y, z);
  m.layers.set(PICK_LAYER);
  m.userData.entity = entity;
  return m;
}

interface TruckView {
  id: string;
  root: THREE.Group;
  body: THREE.Group;
  trailer: THREE.Group | null;
  shadows: THREE.Mesh[];
  shadowRoot: THREE.Group;
  /** Carrier livery panel (its own geometry: sized to the body). */
  decal: THREE.Mesh;
  reverse: THREE.Mesh;
  /** Headlights on the road ahead (after dark, while driving forwards). */
  beam: THREE.Mesh;
  seen: number;
}

interface ForkliftView {
  id: string;
  root: THREE.Group;
  pick: THREE.Mesh;
  carriage: THREE.Mesh;
  beacon: THREE.Mesh;
  /** The work lamps' lenses: glowing while the forklift works, plain while it is parked. */
  lamps: THREE.Mesh;
  shadow: THREE.Mesh;
  beam: THREE.Mesh;
  seen: number;
}

interface TractorView {
  root: THREE.Group;
  pick: THREE.Mesh;
  beacon: THREE.Mesh;
  beam: THREE.Mesh;
  shadow: THREE.Mesh;
  bay: THREE.Mesh;
}

/** Tractor body length (bumper to bumper) and where its middle sits behind the front axle. */
const TRACTOR_LEN = TRACTOR.frontOverhang + TRACTOR.wheelbase + TRACTOR.rearOverhang;
const TRACTOR_MID = TRACTOR.frontOverhang - TRACTOR_LEN / 2;

export class VehicleLayer {
  readonly group = new THREE.Group();
  private trucks = new Map<string, TruckView>();
  private forklifts = new Map<string, ForkliftView>();
  private tractor: TractorView | null = null;
  private frame = 0;
  /** Pick proxies live in the scene too (invisible, layer 1). */
  readonly pickables: THREE.Object3D[] = [];

  constructor() {
    this.group.name = 'vehicles';
  }

  private createTruck(t: Truck): TruckView {
    const c = carrier(t.carrierId);
    const spec = TRUCK_SPECS[t.kind];
    const geos = truckGeometries(t.kind, c.accent, c.cab === 'accent');
    const root = new THREE.Group();
    const body = new THREE.Group();
    const bodyMesh = new THREE.Mesh(geos.body, vehicleMaterial());
    bodyMesh.castShadow = true;
    bodyMesh.receiveShadow = true;
    body.add(bodyMesh);
    let trailer: THREE.Group | null = null;
    const entity = { kind: 'truck', id: t.id };
    const d = geos.decal;
    const decal = new THREE.Mesh(decalGeometry(d.len, d.h, d.cx, d.y, spec.width), decalMat(c.name, c.accent));
    const shadowRoot = new THREE.Group();
    const shadows: THREE.Mesh[] = [];
    if (geos.trailer) {
      trailer = new THREE.Group();
      const tm = new THREE.Mesh(geos.trailer, vehicleMaterial());
      tm.castShadow = true;
      tm.receiveShadow = true;
      trailer.add(tm, decal);
      const tl = spec.links[1]! + spec.rearOverhang + 1.25;
      trailer.add(pickBox(tl, 3, spec.width, 1.25 - tl / 2, 2.4, 0, entity));
      body.add(pickBox(spec.links[0]! + spec.frontOverhang + 0.6, 3.3, spec.width, (spec.frontOverhang - spec.links[0]! - 0.6) / 2, 1.8, 0, entity));
      shadows.push(shadowPlane(spec.links[0]! + spec.frontOverhang + 1, spec.width), shadowPlane(tl, spec.width));
    } else {
      body.add(decal);
      const len = spec.length;
      body.add(pickBox(len, 3.2, spec.width, spec.frontOverhang - len / 2, 1.8, 0, entity));
      shadows.push(shadowPlane(len, spec.width));
    }
    for (const sh of shadows) shadowRoot.add(sh);
    // reverse lights at the very back
    const reverse = new THREE.Mesh(new THREE.BoxGeometry(0.06, 0.16, spec.width * 0.55), reverseLightMat);
    reverse.visible = false;
    const rearX = trailer ? -(spec.links[1]! + spec.rearOverhang) - 0.05 : -(spec.links[0]! + spec.rearOverhang) - 0.05;
    reverse.position.set(rearX, trailer ? 1.55 : 1.3, 0);
    (trailer ?? body).add(reverse);
    const beam = headlightBeam(spec.frontOverhang + 0.2, 10, 3.6, 0.07);
    body.add(beam);
    root.add(body);
    if (trailer) root.add(trailer);
    this.group.add(root, shadowRoot);
    root.traverse((o) => {
      if (o.layers.isEnabled(PICK_LAYER) && !o.layers.isEnabled(0)) this.pickables.push(o);
    });
    return { id: t.id, root, body, trailer, shadows, shadowRoot, decal, reverse, beam, seen: 0 };
  }

  private createForklift(f: Forklift): ForkliftView {
    const g = forkliftGeometries();
    const root = new THREE.Group();
    const body = new THREE.Mesh(g.body, vehicleMaterial());
    body.castShadow = true;
    body.receiveShadow = true;
    const carriage = new THREE.Mesh(g.carriage, vehicleMaterial());
    carriage.castShadow = true;
    const beacon = new THREE.Mesh(new THREE.SphereGeometry(0.11, 8, 6), beaconOff);
    beacon.position.set(-0.7, FORKLIFT_GUARD_Y + 0.27, 0);
    const lamps = new THREE.Mesh(g.lamps, lampsOff());
    const shadow = shadowPlane(2.6, 1.2);
    // the lamps on the guard light the floor from the mast forwards
    const beam = headlightBeam(0.75, 4.0, 2.2, 0.04);
    root.add(body, carriage, beacon, lamps, beam);
    const pick = pickBox(3.2, 2.6, 1.6, 0.3, 1.3, 0, { kind: 'forklift', id: f.id });
    root.add(pick);
    this.pickables.push(pick);
    this.group.add(root, shadow);
    return { id: f.id, root, pick, carriage, beacon, lamps, shadow, beam, seen: 0 };
  }

  private createTractor(y: YardTractor): TractorView {
    const root = new THREE.Group();
    const body = new THREE.Mesh(tractorGeometry(), vehicleMaterial());
    body.castShadow = true;
    body.receiveShadow = true;
    const beacon = new THREE.Mesh(new THREE.SphereGeometry(0.13, 8, 6), beaconOff);
    beacon.position.set(-0.15, 3.03, 0.6);
    const pick = pickBox(TRACTOR_LEN + 0.3, 3.2, TRACTOR.width + 0.2, TRACTOR_MID, 1.6, 0, { kind: 'tractor', id: y.id });
    const beam = headlightBeam(TRACTOR.frontOverhang + 0.1, 7, 3, 0.07);
    root.add(body, beacon, pick, beam);
    this.pickables.push(pick);
    const shadow = shadowPlane(TRACTOR_LEN, TRACTOR.width);
    // the painted bay east of the building (nose to the north)
    const bay = new THREE.Mesh(
      new THREE.PlaneGeometry(3.3, 5.8),
      litMaterial({ map: tractorBayTexture(), transparent: true, depthWrite: false, polygonOffset: true, polygonOffsetFactor: -1 }),
    );
    bay.rotation.x = -Math.PI / 2;
    const bx = spotX('bay');
    bay.position.set(bx, 0.035, -6 + TRACTOR.wheelbase / 2 + 0.05);
    bay.renderOrder = 1;
    this.group.add(root, shadow, bay);
    return { root, pick, beacon, beam, shadow, bay };
  }

  private updateTractor(y: YardTractor | null, alpha: number, time: number): void {
    if (!y) {
      if (this.tractor) this.removeTractor();
      return;
    }
    const v = (this.tractor ??= this.createTractor(y));
    const ip = (i: number) => {
      const a = y.prevPts[i] ?? y.pts[i]!;
      const b = y.pts[i]!;
      return { x: a.x + (b.x - a.x) * alpha, z: a.z + (b.z - a.z) * alpha };
    };
    const f = ip(0);
    const r = ip(1);
    const h = Math.atan2(f.z - r.z, f.x - r.x);
    v.root.position.set(f.x, 0, f.z);
    v.root.rotation.y = -h;
    v.shadow.position.set(f.x + Math.cos(h) * TRACTOR_MID, 0.045, f.z + Math.sin(h) * TRACTOR_MID);
    v.shadow.rotation.z = -h;
    const moving = !!y.leg && y.speed > 0.05;
    const on = (moving || y.status === 'assisting') && Math.floor(time * 2.5) % 2 === 0;
    v.beacon.material = on ? beaconOn : beaconOff;
    v.beam.visible = moving;
    v.root.position.y = moving ? Math.sin(time * 30 + f.x) * 0.008 : 0;
  }

  private removeTractor(): void {
    const v = this.tractor;
    if (!v) return;
    this.group.remove(v.root, v.shadow, v.bay);
    // what was made for this view alone; the body geometry, textures and the shared materials stay cached
    v.beam.geometry.dispose();
    v.beacon.geometry.dispose();
    v.shadow.geometry.dispose();
    v.bay.geometry.dispose();
    (v.bay.material as THREE.Material).dispose();
    const i = this.pickables.indexOf(v.pick);
    if (i >= 0) this.pickables.splice(i, 1);
    this.tractor = null;
  }

  update(s: GameState, alpha: number, time: number): void {
    this.frame++;
    this.updateTractor(s.yard?.tractor ?? null, alpha, time);
    for (const t of Object.values(s.trucks)) {
      if (!t.spawned || t.pts.length < 2) continue;
      let v = this.trucks.get(t.id);
      if (!v) {
        v = this.createTruck(t);
        this.trucks.set(t.id, v);
      }
      v.seen = this.frame;
      this.placeTruck(v, t, alpha);
    }
    for (const [id, v] of this.trucks) {
      if (v.seen !== this.frame) {
        this.removeTruck(v);
        this.trucks.delete(id);
      }
    }
    for (const f of Object.values(s.forklifts)) {
      let v = this.forklifts.get(f.id);
      if (!v) {
        v = this.createForklift(f);
        this.forklifts.set(f.id, v);
      }
      v.seen = this.frame;
      const x = f.prevX + (f.x - f.prevX) * alpha;
      const z = f.prevZ + (f.z - f.prevZ) * alpha;
      const h = lerpAngle(f.prevHeading, f.heading, alpha);
      const fork = f.prevFork + (f.fork - f.prevFork) * alpha;
      v.root.position.set(x, FLOOR_Y, z);
      v.root.rotation.y = -h;
      v.carriage.position.y = fork;
      v.shadow.position.set(x - Math.cos(h) * 0.05, FLOOR_Y + 0.03, z - Math.sin(h) * 0.05);
      v.shadow.rotation.z = -h;
      const blinking = f.status !== 'idle' && f.status !== 'charging' && f.status !== 'broken';
      const on = f.status === 'broken' ? Math.floor(time * 3) % 2 === 0 : blinking && Math.floor(time * 2.5) % 2 === 0;
      v.beacon.material = on ? beaconOn : beaconOff;
      v.lamps.material = blinking ? glowingMaterial() : lampsOff();
      v.beam.visible = blinking;
      // a little vibration when moving
      v.root.position.y = FLOOR_Y + (f.speed > 0.2 ? Math.sin(time * 40 + x) * 0.006 : 0);
    }
    for (const [id, v] of this.forklifts) {
      if (v.seen !== this.frame) {
        this.removeForklift(v);
        this.forklifts.delete(id);
      }
    }
  }

  private removeForklift(v: ForkliftView): void {
    this.group.remove(v.root, v.shadow);
    v.beam.geometry.dispose();
    v.beacon.geometry.dispose();
    v.shadow.geometry.dispose();
    const i = this.pickables.indexOf(v.pick);
    if (i >= 0) this.pickables.splice(i, 1);
  }

  private placeTruck(v: TruckView, t: Truck, alpha: number): void {
    const n = t.pts.length;
    const p = (i: number) => {
      const a = t.prevPts[i] ?? t.pts[i]!;
      const b = t.pts[i]!;
      return { x: a.x + (b.x - a.x) * alpha, z: a.z + (b.z - a.z) * alpha };
    };
    const p0 = p(0);
    const p1 = p(1);
    const h0 = Math.atan2(p0.z - p1.z, p0.x - p1.x);
    v.body.position.set(p0.x, 0, p0.z);
    v.body.rotation.y = -h0;
    const spec = TRUCK_SPECS[t.kind];
    const placeShadow = (m: THREE.Mesh, cx: number, cz: number, h: number) => {
      m.position.set(cx, 0.045, cz);
      m.rotation.z = -h;
    };
    if (v.trailer && n >= 3) {
      const p2 = p(2);
      const h1 = Math.atan2(p1.z - p2.z, p1.x - p2.x);
      v.trailer.position.set(p1.x, 0, p1.z);
      v.trailer.rotation.y = -h1;
      const tractorMid = (spec.frontOverhang - spec.links[0]!) / 2;
      placeShadow(v.shadows[0]!, p0.x + Math.cos(h0) * tractorMid, p0.z + Math.sin(h0) * tractorMid, h0);
      const tl = spec.links[1]! + spec.rearOverhang + 1.25;
      const trailerMid = 1.25 - tl / 2;
      placeShadow(v.shadows[1]!, p1.x + Math.cos(h1) * trailerMid, p1.z + Math.sin(h1) * trailerMid, h1);
    } else {
      const mid = spec.frontOverhang - spec.length / 2;
      placeShadow(v.shadows[0]!, p0.x + Math.cos(h0) * mid, p0.z + Math.sin(h0) * mid, h0);
    }
    v.reverse.visible = !!t.motion?.reverse && Math.floor(performance.now() / 300) % 2 === 0;
    v.beam.visible = !!t.motion && !t.motion.reverse;
  }

  private removeTruck(v: TruckView): void {
    this.group.remove(v.root, v.shadowRoot);
    v.root.traverse((o) => {
      const i = this.pickables.indexOf(o);
      if (i >= 0) this.pickables.splice(i, 1);
    });
    // per-truck geometries (the body comes from the shared cache)
    for (const s of v.shadows) s.geometry.dispose();
    v.beam.geometry.dispose();
    v.decal.geometry.dispose();
    v.reverse.geometry.dispose();
  }

  /** World-space anchor for labels above a vehicle. */
  anchorOf(kind: 'truck' | 'forklift' | 'tractor', id: string): THREE.Vector3 | null {
    if (kind === 'tractor') {
      const v = this.tractor;
      if (!v) return null;
      const h = -v.root.rotation.y;
      return v.root.position.clone().add(new THREE.Vector3(Math.cos(h) * TRACTOR_MID, 3.9, Math.sin(h) * TRACTOR_MID));
    }
    if (kind === 'truck') {
      const v = this.trucks.get(id);
      if (!v) return null;
      // the position set this frame (root and the layer group are never transformed); matrixWorld only updates when the scene is drawn,
      // which comes after the labels, so a truck made this frame would sit at the origin and a moving one a frame behind
      const p = (v.trailer ?? v.body).position;
      return new THREE.Vector3(p.x, 4.6, p.z);
    }
    const f = this.forklifts.get(id);
    if (!f) return null;
    return f.root.position.clone().add(new THREE.Vector3(0, 3.2, 0));
  }

  clear(): void {
    for (const v of this.trucks.values()) this.removeTruck(v);
    this.trucks.clear();
    for (const v of this.forklifts.values()) this.removeForklift(v);
    this.forklifts.clear();
    this.removeTractor();
    this.pickables.length = 0;
  }
}
