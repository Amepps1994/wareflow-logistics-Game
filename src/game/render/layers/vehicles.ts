/**
 * Trucks and forklifts. Views are pooled by entity id and updated every frame
 * from the simulation, interpolating between the last two ticks. The wheels
 * are not part of the bodies: one instanced mesh per wheel size carries every
 * wheel on the site, rolled by the ground its vehicle has covered and steered
 * by where it is going (wheelMotion.ts), so a reversing truck's wheels turn
 * back and a forklift's rear pair swings as it turns.
 */
import * as THREE from 'three';
import type { Forklift, GameState, Truck, YardTractor } from '../../../types/game';
import { carrier } from '../../../data/carriers';
import { TRUCK_SPECS } from '../../config/vehicles';
import { FLOOR_Y } from '../../layout/siteLayout';
import { vehicleMaterial } from '../geo';
import { FORKLIFT_GUARD_Y, decalGeometry, forkliftGeometries, shutterGeometry, shutterTop, tractorGeometry, truckGeometries, wheelGeometry, type WheelSpec } from '../models/vehicles';
import { carrierDecal, glowTexture, rectShadow, tractorBayTexture } from '../textures';
import { TRACTOR, spotX } from '../../systems/yardSystem';
import { lerpAngle } from '../../../utils/math';
import { glowingMaterial, headlightBeam, litMaterial, type LitMaterial } from '../nightLights';
import { advanceWheels, newWheelState, wheelSpin, type WheelState } from '../wheelMotion';
import { MAST, mastTilts } from '../forkliftPose';
import { inService } from '../../systems/maintenance';

export const PICK_LAYER = 1;

const shadowMat = new THREE.MeshBasicMaterial({ map: rectShadow(), transparent: true, depthWrite: false, color: '#ffffff' });
const pickMat = new THREE.MeshBasicMaterial({ visible: false });
const reverseLightMat = new THREE.MeshBasicMaterial({ color: '#ffffff' });
const beaconOn = new THREE.MeshBasicMaterial({ color: '#ffb020' });
/**
 * The blue warning spot a forklift's lamp throws on the floor a few metres ahead of it (behind it when it reverses), as
 * forklifts in British warehouses carry, so people on foot see one coming round a corner. Shown while it drives.
 */
const BLUE_SPOT = { ahead: 3.4, behind: -2.8, size: 1.5, minSpeed: 0.25, max: 48 };
let blueSpotMat: THREE.MeshBasicMaterial | null = null;
function blueSpotMaterial(): THREE.MeshBasicMaterial {
  if (!blueSpotMat) {
    blueSpotMat = new THREE.MeshBasicMaterial({ map: glowTexture(), color: '#1f5cff', transparent: true, opacity: 0.9, depthWrite: false });
    blueSpotMat.userData.shared = true;
  }
  return blueSpotMat;
}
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

const Y_AXIS = new THREE.Vector3(0, 1, 0);
const Z_AXIS = new THREE.Vector3(0, 0, 1);

/**
 * Every wheel on the site, one instanced mesh per size (wheelGeometry). The vehicle views place their wheels
 * each frame from the body's position and heading, the axle's steer and the travel: a few draw calls for the
 * whole fleet rather than a mesh per wheel.
 */
class WheelSet {
  private sets = new Map<string, { im: THREE.InstancedMesh; n: number }>();
  private m = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private q2 = new THREE.Quaternion();
  private v = new THREE.Vector3();
  private one = new THREE.Vector3(1, 1, 1);

  constructor(private group: THREE.Group) {}

  private set(spec: WheelSpec): { im: THREE.InstancedMesh; n: number } {
    const key = `${spec.r}:${spec.w}`;
    let s = this.sets.get(key);
    if (!s) {
      s = { im: this.makeMesh(wheelGeometry(spec.r, spec.w), 32), n: 0 };
      this.sets.set(key, s);
    }
    if (s.n >= s.im.count && s.n >= (s.im.instanceMatrix.count ?? 0)) {
      // out of room: a bigger mesh (rare: the fleet grows a vehicle at a time)
      const bigger = this.makeMesh(s.im.geometry, s.im.instanceMatrix.count * 2);
      // with the wheels placed so far this frame (left behind, they drew at no size for a frame)
      (bigger.instanceMatrix.array as Float32Array).set(s.im.instanceMatrix.array);
      this.group.remove(s.im);
      s.im.dispose();
      s.im = bigger;
    }
    return s;
  }

  private makeMesh(geo: THREE.BufferGeometry, capacity: number): THREE.InstancedMesh {
    const im = new THREE.InstancedMesh(geo, vehicleMaterial(), capacity);
    im.castShadow = true;
    im.receiveShadow = true;
    im.frustumCulled = false;
    im.count = 0;
    this.group.add(im);
    return im;
  }

  begin(): void {
    for (const s of this.sets.values()) s.n = 0;
  }

  /** A vehicle's wheels at its position (x, y, z) on `heading`, its steered axle at `steer`, rolled by `travel`. */
  place(wheels: readonly WheelSpec[], x: number, y: number, z: number, heading: number, steer: number, travel: number): void {
    for (const w of wheels) {
      const s = this.set(w);
      if (s.n >= s.im.instanceMatrix.count) continue;
      this.q.setFromAxisAngle(Y_AXIS, -heading);
      this.v.set(w.x, w.r, w.z).applyQuaternion(this.q);
      this.v.x += x;
      this.v.y += y;
      this.v.z += z;
      if (w.steer) this.q.multiply(this.q2.setFromAxisAngle(Y_AXIS, -steer));
      this.q.multiply(this.q2.setFromAxisAngle(Z_AXIS, wheelSpin(travel, w.r)));
      this.m.compose(this.v, this.q, this.one);
      s.im.setMatrixAt(s.n++, this.m);
    }
  }

  end(): void {
    for (const s of this.sets.values()) {
      s.im.count = s.n;
      s.im.instanceMatrix.needsUpdate = true;
    }
  }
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
  /** The roller shutter over the rear opening: rolled up while the truck stands open at a dock (the simulation's `doors`). */
  shutter: THREE.Mesh;
  reverse: THREE.Mesh;
  /** Headlights on the road ahead (after dark, while driving forwards). */
  beam: THREE.Mesh;
  wheels: readonly WheelSpec[];
  trailerWheels: readonly WheelSpec[];
  /** The front axle's wheels (steered) and the trailer's. */
  roll: WheelState;
  trailerRoll: WheelState;
  seen: number;
}

interface ForkliftView {
  id: string;
  root: THREE.Group;
  pick: THREE.Mesh;
  /** The mast, pivoting at its foot (forkliftPose.ts): the carriage rides on it. */
  mast: THREE.Group;
  carriage: THREE.Mesh;
  beacon: THREE.Mesh;
  /** The work lamps' lenses: glowing while the forklift works, plain while it is parked. */
  lamps: THREE.Mesh;
  shadow: THREE.Mesh;
  beam: THREE.Mesh;
  roll: WheelState;
  seen: number;
}

interface TractorView {
  root: THREE.Group;
  pick: THREE.Mesh;
  beacon: THREE.Mesh;
  beam: THREE.Mesh;
  shadow: THREE.Mesh;
  bay: THREE.Mesh;
  roll: WheelState;
}

/** Tractor body length (bumper to bumper) and where its middle sits behind the front axle. */
const TRACTOR_LEN = TRACTOR.frontOverhang + TRACTOR.wheelbase + TRACTOR.rearOverhang;
const TRACTOR_MID = TRACTOR.frontOverhang - TRACTOR_LEN / 2;
/** A forklift's wheelbase (models/vehicles.ts: load wheels at x 0.38, the steered pair at -0.82). */
const FORKLIFT_WHEELBASE = 1.2;

/** How a moving vehicle rides: a few millimetres of bounce on its suspension, nothing like a hop. */
const TRUCK_BOB = 0.006;
const FORKLIFT_BOB = 0.006;

export class VehicleLayer {
  readonly group = new THREE.Group();
  private trucks = new Map<string, TruckView>();
  private forklifts = new Map<string, ForkliftView>();
  private tractor: TractorView | null = null;
  private wheels = new WheelSet(this.group);
  private frame = 0;
  private lastTime = -1;
  /** Pick proxies live in the scene too (invisible, layer 1). */
  readonly pickables: THREE.Object3D[] = [];

  /** Every driving forklift's blue spot, one instance each. */
  private spots: THREE.InstancedMesh;
  private spotM = new THREE.Matrix4();

  constructor() {
    this.group.name = 'vehicles';
    const spotGeo = new THREE.PlaneGeometry(BLUE_SPOT.size, BLUE_SPOT.size * 0.8);
    spotGeo.rotateX(-Math.PI / 2);
    this.spots = new THREE.InstancedMesh(spotGeo, blueSpotMaterial(), BLUE_SPOT.max);
    this.spots.name = 'forklift-blue-spots';
    this.spots.frustumCulled = false;
    this.spots.renderOrder = 3;
    this.spots.count = 0;
    this.spots.visible = false;
    this.group.add(this.spots);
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
    // the roller shutter, hung from the top of the rear opening (it rolls up by scaling towards there)
    const shutter = new THREE.Mesh(shutterGeometry(t.kind), vehicleMaterial());
    shutter.position.y = shutterTop(t.kind);
    shutter.castShadow = true;
    shutter.receiveShadow = true;
    (trailer ?? body).add(shutter);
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
    return { id: t.id, root, body, trailer, shadows, shadowRoot, decal, shutter, reverse, beam, wheels: geos.wheels, trailerWheels: geos.trailerWheels, roll: newWheelState(), trailerRoll: newWheelState(), seen: 0 };
  }

  private createForklift(f: Forklift): ForkliftView {
    const g = forkliftGeometries();
    const root = new THREE.Group();
    const body = new THREE.Mesh(g.body, vehicleMaterial());
    body.castShadow = true;
    body.receiveShadow = true;
    const carriage = new THREE.Mesh(g.carriage, vehicleMaterial());
    carriage.castShadow = true;
    // the mast and the carriage on it pivot at the foot of the uprights; the carriage's geometry is in the forklift's frame
    const mast = new THREE.Group();
    mast.position.set(MAST.x, MAST.y, 0);
    const mastMesh = new THREE.Mesh(g.mast, vehicleMaterial());
    mastMesh.castShadow = true;
    mastMesh.receiveShadow = true;
    carriage.position.x = -MAST.x;
    mast.add(mastMesh, carriage);
    const beacon = new THREE.Mesh(new THREE.SphereGeometry(0.11, 8, 6), beaconOff);
    beacon.position.set(-0.7, FORKLIFT_GUARD_Y + 0.27, 0);
    const lamps = new THREE.Mesh(g.lamps, lampsOff());
    const shadow = shadowPlane(2.6, 1.2);
    // the lamps on the guard light the floor from the mast forwards
    const beam = headlightBeam(0.75, 4.0, 2.2, 0.04);
    root.add(body, mast, beacon, lamps, beam);
    const pick = pickBox(3.2, 2.6, 1.6, 0.3, 1.3, 0, { kind: 'forklift', id: f.id });
    root.add(pick);
    this.pickables.push(pick);
    this.group.add(root, shadow);
    return { id: f.id, root, pick, mast, carriage, beacon, lamps, shadow, beam, roll: newWheelState(), seen: 0 };
  }

  private createTractor(y: YardTractor): TractorView {
    const root = new THREE.Group();
    const body = new THREE.Mesh(tractorGeometry().body, vehicleMaterial());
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
    return { root, pick, beacon, beam, shadow, bay, roll: newWheelState() };
  }

  private updateTractor(y: YardTractor | null, alpha: number, time: number, dt: number): void {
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
    const moving = !!y.leg && y.speed > 0.05;
    const bob = moving ? Math.sin(time * 30 + f.x) * 0.008 : 0;
    v.root.position.set(f.x, bob, f.z);
    v.root.rotation.y = -h;
    v.shadow.position.set(f.x + Math.cos(h) * TRACTOR_MID, 0.045, f.z + Math.sin(h) * TRACTOR_MID);
    v.shadow.rotation.z = -h;
    const on = (moving || y.status === 'assisting') && Math.floor(time * 2.5) % 2 === 0;
    v.beacon.material = on ? beaconOn : beaconOff;
    v.beam.visible = moving;
    advanceWheels(v.roll, f.x, f.z, h, dt, 'lead');
    this.wheels.place(tractorGeometry().wheels, f.x, bob, f.z, h, v.roll.steer, v.roll.travel);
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
    // real seconds since the last frame, for easing the steering (the first frame, and a long gap, count as none)
    const dt = this.lastTime < 0 ? 0 : Math.min(0.1, Math.max(0, time - this.lastTime));
    this.lastTime = time;
    this.wheels.begin();
    this.updateTractor(s.yard?.tractor ?? null, alpha, time, dt);
    for (const t of Object.values(s.trucks)) {
      if (!t.spawned || t.pts.length < 2) continue;
      let v = this.trucks.get(t.id);
      if (!v) {
        v = this.createTruck(t);
        this.trucks.set(t.id, v);
      }
      v.seen = this.frame;
      this.placeTruck(v, t, alpha, time, dt);
    }
    for (const [id, v] of this.trucks) {
      if (v.seen !== this.frame) {
        this.removeTruck(v);
        this.trucks.delete(id);
      }
    }
    const fg = forkliftGeometries();
    let spots = 0;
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
      // a little vibration when moving
      const y = FLOOR_Y + (f.speed > 0.2 ? Math.sin(time * 40 + x) * FORKLIFT_BOB : 0);
      v.root.position.set(x, y, z);
      v.root.rotation.y = -h;
      v.carriage.position.y = fork - MAST.y;
      // tilted back while it carries a load, level to pick up and set down (in sim time: a pause holds it)
      v.mast.rotation.z = mastTilts.advance(f, s.time);
      v.shadow.position.set(x - Math.cos(h) * 0.05, FLOOR_Y + 0.03, z - Math.sin(h) * 0.05);
      v.shadow.rotation.z = -h;
      const blinking = f.status !== 'idle' && f.status !== 'charging' && f.status !== 'broken';
      // the fault flash is for a breakdown: one standing for its service is switched off, like one parked
      const fault = f.status === 'broken' && !inService(s, f);
      const on = fault ? Math.floor(time * 3) % 2 === 0 : blinking && Math.floor(time * 2.5) % 2 === 0;
      v.beacon.material = on ? beaconOn : beaconOff;
      v.lamps.material = blinking ? glowingMaterial() : lampsOff();
      v.beam.visible = blinking;
      // the blue spot ahead while it drives forwards, behind while it reverses (from the way it moved this tick)
      const mx = f.x - f.prevX;
      const mz = f.z - f.prevZ;
      if (f.speed > BLUE_SPOT.minSpeed && mx * mx + mz * mz > 1e-8 && f.status !== 'broken' && spots < BLUE_SPOT.max) {
        const along = mx * Math.cos(h) + mz * Math.sin(h) >= 0 ? BLUE_SPOT.ahead : BLUE_SPOT.behind;
        this.spotM.makeRotationY(-h).setPosition(x + Math.cos(h) * along, FLOOR_Y + 0.045, z + Math.sin(h) * along);
        this.spots.setMatrixAt(spots++, this.spotM);
      }
      advanceWheels(v.roll, x, z, h, dt, 'rear', FORKLIFT_WHEELBASE);
      this.wheels.place(fg.wheels, x, y, z, h, v.roll.steer, v.roll.travel);
    }
    for (const [id, v] of this.forklifts) {
      if (v.seen !== this.frame) {
        this.removeForklift(v);
        this.forklifts.delete(id);
      }
    }
    mastTilts.keep(new Set(this.forklifts.keys()));
    this.spots.count = spots;
    this.spots.visible = spots > 0;
    if (spots) this.spots.instanceMatrix.needsUpdate = true;
    this.wheels.end();
  }

  private removeForklift(v: ForkliftView): void {
    this.group.remove(v.root, v.shadow);
    v.beam.geometry.dispose();
    v.beacon.geometry.dispose();
    v.shadow.geometry.dispose();
    const i = this.pickables.indexOf(v.pick);
    if (i >= 0) this.pickables.splice(i, 1);
  }

  private placeTruck(v: TruckView, t: Truck, alpha: number, time: number, dt: number): void {
    const n = t.pts.length;
    const p = (i: number) => {
      const a = t.prevPts[i] ?? t.pts[i]!;
      const b = t.pts[i]!;
      return { x: a.x + (b.x - a.x) * alpha, z: a.z + (b.z - a.z) * alpha };
    };
    const p0 = p(0);
    const p1 = p(1);
    const h0 = Math.atan2(p0.z - p1.z, p0.x - p1.x);
    const moving = !!t.motion && t.speed > 0.1;
    const bob = moving ? Math.sin(time * 18 + p0.x) * TRUCK_BOB : 0;
    v.body.position.set(p0.x, bob, p0.z);
    v.body.rotation.y = -h0;
    const spec = TRUCK_SPECS[t.kind];
    const placeShadow = (m: THREE.Mesh, cx: number, cz: number, h: number) => {
      m.position.set(cx, 0.045, cz);
      m.rotation.z = -h;
    };
    advanceWheels(v.roll, p0.x, p0.z, h0, dt, 'lead');
    this.wheels.place(v.wheels, p0.x, bob, p0.z, h0, v.roll.steer, v.roll.travel);
    if (v.trailer && n >= 3) {
      const p2 = p(2);
      const h1 = Math.atan2(p1.z - p2.z, p1.x - p2.x);
      const tbob = moving ? Math.sin(time * 18 + p1.x + 1.7) * TRUCK_BOB : 0;
      v.trailer.position.set(p1.x, tbob, p1.z);
      v.trailer.rotation.y = -h1;
      const tractorMid = (spec.frontOverhang - spec.links[0]!) / 2;
      placeShadow(v.shadows[0]!, p0.x + Math.cos(h0) * tractorMid, p0.z + Math.sin(h0) * tractorMid, h0);
      const tl = spec.links[1]! + spec.rearOverhang + 1.25;
      const trailerMid = 1.25 - tl / 2;
      placeShadow(v.shadows[1]!, p1.x + Math.cos(h1) * trailerMid, p1.z + Math.sin(h1) * trailerMid, h1);
      // the trailer's axles roll with the kingpin's travel along the trailer; nothing on them steers
      advanceWheels(v.trailerRoll, p1.x, p1.z, h1, dt, 'lead');
      this.wheels.place(v.trailerWheels, p1.x, tbob, p1.z, h1, 0, v.trailerRoll.travel);
    } else {
      const mid = spec.frontOverhang - spec.length / 2;
      placeShadow(v.shadows[0]!, p0.x + Math.cos(h0) * mid, p0.z + Math.sin(h0) * mid, h0);
    }
    // the shutter rolls up as the truck's doors open at a dock, and down again as they close (a slat's depth stays)
    v.shutter.scale.y = 1 - 0.93 * Math.min(1, Math.max(0, t.doors));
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
    mastTilts.clear();
    this.removeTractor();
    this.pickables.length = 0;
    this.wheels.begin();
    this.wheels.end();
  }
}
