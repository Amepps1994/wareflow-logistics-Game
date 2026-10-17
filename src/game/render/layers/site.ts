/**
 * The site's own buildings beside the yard that change as the company grows:
 * the office block and the staff car park. Before the company rents it the
 * block stands empty and grey; rented a floor at a time (Upgrades →
 * Site office), its cladding and trim take the company's colours, its door
 * gets a sign and more of its windows are lit after dark. The car park's
 * bays follow its upgrade level, and the cars in them come and go with the
 * people on site (one each, by their bay; on the kerb outside the gate when
 * the car park was full). The buildings are rebuilt only when the site or a
 * level changes; the cars are instanced and placed every frame.
 */
import * as THREE from 'three';
import type { GameState } from '../../../types/game';
import { GeoBuilder, materialsOf, mesh, meshesIn } from '../geo';
import { P } from '../palette';
import { ContactShadows } from '../contactShadows';
import { glowingMaterial, litMaterial } from '../nightLights';
import { wallSign } from '../textures';
import { WALK } from '../../layout/walkways';
import { OFFICE_BLOCK, OFFICE_DESKS } from '../../layout/officeDesks';
import { OFFICE_LEVELS, officeDesks } from '../../config/office';
import { CAR, bayAt, carParkBays, roadSpot } from '../../layout/carPark';
import { personHash } from '../../../data/people';

export { OFFICE_BLOCK };

/** Car colours, picked per person like their name. */
const CAR_COLORS = ['#e14b3f', '#f4f6fb', '#2554e8', '#3a414f', '#11a58c', '#f4f6fb', '#c9d2e8', '#f0a020', '#6b7a99', '#9fb6ee'];

function rng(seed: number) {
  let s = seed;
  return () => {
    s = (s * 1664525 + 1013904223) % 4294967296;
    return s / 4294967296;
  };
}

/** A hatchback, nose along +x: the body (white, tinted per car) and the parts that are not (glass, tyres, lights). */
function carBodyGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.rbox(CAR.length, 0.75, CAR.width, 0.28, 0, 0.6, 0, '#ffffff', { ao: 0.8 });
  return b.build();
}

function carTrimGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.rbox(2.2, 0.55, 1.5, 0.22, -0.3, 1.2, 0, P.glass);
  for (const x of [-1.25, 1.25]) b.cyl(0.32, 0.32, CAR.width + 0.05, 10, x, 0.32, 0, P.tyre, { rx: Math.PI / 2 });
  for (const z of [-0.6, 0.6]) {
    b.box(0.05, 0.14, 0.3, CAR.length / 2 - 0.02, 0.72, z, P.headlight);
    b.box(0.05, 0.14, 0.3, -CAR.length / 2 + 0.02, 0.72, z, P.taillight);
  }
  return b.build();
}

const MAX_CARS = 48;

type Side = 'N' | 'S' | 'E' | 'W';
const OFFICE_NORMALS: Record<Side, [number, number]> = { N: [0, -1], S: [0, 1], E: [1, 0], W: [-1, 0] };

interface OfficeSide {
  side: Side;
  solid: THREE.Group;
  details: THREE.Group;
  cut: number;
}

export class SiteLayer {
  readonly group = new THREE.Group();
  private buildings = new THREE.Group();
  private key = '';
  private officeSides: OfficeSide[] = [];
  /** The office block's first floor and roof, which lift away with the cutaway. */
  private officeUpper = new THREE.Group();
  private upperMat = litMaterial({ vertexColors: true, transparent: false });
  private upperCut = 0;
  private bodies: THREE.InstancedMesh;
  private trims: THREE.InstancedMesh;
  private m = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private e = new THREE.Euler();
  private v = new THREE.Vector3();
  private one = new THREE.Vector3(1, 1, 1);
  private color = new THREE.Color();

  constructor() {
    this.group.name = 'site-buildings';
    this.group.add(this.buildings);
    this.bodies = new THREE.InstancedMesh(carBodyGeometry(), litMaterial({ vertexColors: true }, { roughness: 0.35, metalness: 0.2 }), MAX_CARS);
    this.bodies.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(MAX_CARS * 3).fill(1), 3);
    this.trims = new THREE.InstancedMesh(carTrimGeometry(), litMaterial({ vertexColors: true }), MAX_CARS);
    for (const im of [this.bodies, this.trims]) {
      im.castShadow = true;
      im.receiveShadow = true;
      im.frustumCulled = false;
      im.count = 0;
      this.group.add(im);
    }
  }

  /** Rebuild the buildings when the site, how much of the office block the company rents, or the car park's size changes. */
  sync(siteId: string, officeLevel: number, carParkLevel: number): void {
    const key = `${siteId}:${officeLevel}:${carParkLevel}`;
    if (key === this.key) return;
    this.key = key;
    this.dispose();
    this.build(Math.max(0, Math.min(OFFICE_LEVELS.length, Math.round(officeLevel))), carParkLevel);
  }

  /** One car per person on site, in their bay (or on the kerb outside the gate). */
  updateCars(s: GameState): void {
    let n = 0;
    const level = s.upgrades.carPark ?? 0;
    for (const m of Object.values(s.staff ?? {})) {
      if (m.status === 'offsite' || m.bay === undefined || n >= MAX_CARS) continue;
      const spot = m.bay >= 0 ? bayAt(level, m.bay) : roadSpot(-1 - m.bay);
      if (!spot) continue;
      this.q.setFromEuler(this.e.set(0, -spot.heading, 0));
      this.v.set(spot.x, 0.02, spot.z);
      this.m.compose(this.v, this.q, this.one);
      this.bodies.setMatrixAt(n, this.m);
      this.trims.setMatrixAt(n, this.m);
      this.bodies.setColorAt(n, this.color.set(CAR_COLORS[personHash(s.seed, Number(m.id.slice(3)) || 0) % CAR_COLORS.length]!));
      n++;
    }
    for (const im of [this.bodies, this.trims]) {
      im.count = n;
      im.instanceMatrix.needsUpdate = true;
    }
    if (this.bodies.instanceColor) this.bodies.instanceColor.needsUpdate = true;
  }

  private dispose(): void {
    for (const o of meshesIn(this.buildings)) {
      o.geometry.dispose();
      for (const m of materialsOf(o)) {
        if (m.userData.shared || m === this.upperMat) continue;
        (m as THREE.MeshBasicMaterial).map?.dispose();
        m.dispose();
      }
    }
    this.buildings.clear();
    this.officeSides = [];
    this.officeUpper = new THREE.Group();
  }

  private build(level: number, carParkLevel: number): void {
    this.buildOffice(level);
    this.buildCarPark(carParkLevel);
  }

  /** Painted bays for every row the car park has at this level, and a hatched kerb outside the gate for the overflow. */
  private buildCarPark(level: number): void {
    const g = new GeoBuilder();
    for (const bay of carParkBays(level)) {
      const along = Math.abs(Math.cos(bay.heading)) > 0.5;
      const w = along ? CAR.length + 0.5 : CAR.width + 0.4;
      const d = along ? CAR.width + 0.4 : CAR.length + 0.5;
      // a touch above the footpath's edge lines, which some bays' lines cross
      g.outline(bay.x - w / 2, bay.z - d / 2, bay.x + w / 2, bay.z + d / 2, 0.1, 0.034, P.laneWhite);
    }
    this.buildings.add(mesh(g.build(), undefined, 'receive'));
  }

  private buildOffice(level: number): void {
    const { x0, x1, z0, z1, height: H, floorY, upperY } = OFFICE_BLOCK;
    const rented = level > 0;
    const contact = new ContactShadows();
    const cx = (x0 + x1) / 2;
    const cz = (z0 + z1) / 2;
    const T = 0.25;
    // an empty block is clad in grey with grey trim, like the end of a warehouse the company has not grown into
    const wall = rented ? P.office : P.wallGreyLight;
    const trim = rented ? P.officeTrim : P.roofTrimGrey;
    const d = WALK.officeDoor;
    const base = new GeoBuilder();
    base.block(x1 - x0 + 1, floorY, z1 - z0 + 1, cx, 0, cz, P.curb);
    // the ground floor inside: carpet once rented, bare concrete before
    base.flat(x1 - x0 - 2 * T, z1 - z0 - 2 * T, cx, floorY + 0.012, cz, rented ? '#c9d2e3' : '#dfe3ea');
    // the step outside the door
    base.block(1.8, 0.2, 1.4, d.x, 0, z1 + 0.7, '#d9e0ee');
    contact.around(x0 - 0.5, z0 - 0.5, x1 + 0.5, z1 + 0.5, 2.0, 0.28, 0.045);
    this.buildings.add(mesh(base.build(), undefined, 'receive'));
    this.buildings.add(contact.build());
    // windows: the floors the company rents are lit after dark (a corner of the ground floor, the whole floor, both floors)
    const rw = rng(5);
    const litShare = (floor: number, x: number, z: number) => {
      if (level === 0) return 0;
      if (floor === 1) return level >= 3 ? 0.68 : 0;
      if (level >= 2) return 0.68;
      // the first level is a corner by the door: the windows nearest it
      return Math.hypot(x - WALK.officeDoor.x, z - WALK.officeDoor.z) < 6 ? 0.8 : 0;
    };
    // the four walls, each its own part so the ones facing the camera can drop to a sill for the cutaway (like the warehouse)
    const walls: Record<Side, { g: GeoBuilder; d: GeoBuilder; lit: GeoBuilder }> = {
      N: { g: new GeoBuilder(), d: new GeoBuilder(), lit: new GeoBuilder() },
      S: { g: new GeoBuilder(), d: new GeoBuilder(), lit: new GeoBuilder() },
      E: { g: new GeoBuilder(), d: new GeoBuilder(), lit: new GeoBuilder() },
      W: { g: new GeoBuilder(), d: new GeoBuilder(), lit: new GeoBuilder() },
    };
    // the long walls run over the corners; the short ones fit between them
    walls.S.g.block(x1 - x0, H, T, cx, floorY, z1 - T / 2, wall, { ao: 0.84 });
    walls.N.g.block(x1 - x0, H, T, cx, floorY, z0 + T / 2, wall, { ao: 0.84 });
    walls.W.g.block(T, H, z1 - z0 - 2 * T, x0 + T / 2, floorY, cz, wall, { ao: 0.84 });
    walls.E.g.block(T, H, z1 - z0 - 2 * T, x1 - T / 2, floorY, cz, wall, { ao: 0.84 });
    [1.3, 4.6].forEach((y, floor) => {
      for (let z = z0 + 1.5; z < z1 - 0.5; z += 2.4) (rw() < litShare(floor, x0, z + 0.6) ? walls.W.lit : walls.W.d).box(0.08, 1.7, 1.8, x0 - 0.02, y + 0.85, z + 0.6, P.window);
      for (let x = x0 + 1.4; x < x1 - 0.6; x += 2.4) {
        // no window where the door is
        if (floor === 0 && Math.abs(x + 0.5 - d.x) < 1.6) continue;
        (rw() < litShare(floor, x + 0.5, z1) ? walls.S.lit : walls.S.d).box(1.8, 1.7, 0.08, x + 0.5, y + 0.85, z1 + 0.02, P.window);
      }
      // the east side has windows too
      for (let z = z0 + 1.5; z < z1 - 0.5; z += 2.4) (rw() < litShare(floor, x1, z + 0.6) ? walls.E.lit : walls.E.d).box(0.08, 1.7, 1.8, x1 + 0.02, y + 0.85, z + 0.6, P.window);
    });
    // a band between the floors, in the company's blue once rented
    walls.W.d.box(0.6, 0.12, 4, x0 - 0.3, 3.2, cz, rented ? P.wallBlue : P.wallGrey);
    // the door on the south face, by the car park: frame, glazing and a canopy
    const dz = z1 + 0.02;
    walls.S.d.block(1.3, 2.3, 0.08, d.x, 0.2, dz, '#2d3a5c');
    walls.S.d.box(0.5, 1.6, 0.05, d.x - 0.3, 1.4, dz + 0.04, '#9ec1ff');
    walls.S.d.box(0.5, 1.6, 0.05, d.x + 0.3, 1.4, dz + 0.04, '#9ec1ff');
    walls.S.d.block(1.9, 0.1, 1.2, d.x, 2.55, z1 + 0.6, rented ? P.wallBlueDark : P.wallGreyDark);
    for (const s of ['N', 'S', 'E', 'W'] as Side[]) {
      const part: OfficeSide = { side: s, solid: new THREE.Group(), details: new THREE.Group(), cut: 0 };
      this.officeSides.push(part);
      this.buildings.add(part.solid, part.details);
      part.solid.add(mesh(walls[s].g.build()));
      if (!walls[s].d.empty) part.details.add(mesh(walls[s].d.build()));
      if (!walls[s].lit.empty) part.details.add(mesh(walls[s].lit.build(), glowingMaterial()));
    }
    // the first floor and the roof: they lift away with the cutaway
    const up = new GeoBuilder();
    up.box(x1 - x0 - 2 * T, 0.2, z1 - z0 - 2 * T, cx, upperY, cz, '#e4e8f0');
    up.block(x1 - x0 + 0.3, 0.4, z1 - z0 + 0.3, cx, H + floorY - 0.2, cz, trim);
    up.block(1.6, 1.1, 1.2, x0 + 3, H + floorY + 0.2, z0 + 4, P.hvac);
    up.block(1.6, 1.1, 1.2, x0 + 6, H + floorY + 0.2, z0 + 4, P.hvac);
    const upper = new THREE.Mesh(up.build(), this.upperMat);
    upper.castShadow = true;
    upper.receiveShadow = true;
    this.officeUpper.add(upper);
    this.buildings.add(this.officeUpper);
    if (rented) {
      this.furnish(level);
      // the company's sign over the door
      const sign = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 0.65), new THREE.MeshBasicMaterial({ map: wallSign('WareFlow', 'Site office'), transparent: true }));
      sign.position.set(d.x, 3.35, z1 + 0.08); // clear of the windows beside the door, which stand out from the wall
      this.officeSides.find((o) => o.side === 'S')!.details.add(sign);
    }
  }

  /**
   * The ground floor the company rents, fitted out: a desk with a screen and a chair for each desk the office level
   * has (layout/officeDesks.ts; the office staff sit at them), a reception counter by the door, a meeting table, a
   * printer, plants and a whiteboard. Screens and the ceiling lights glow after dark like lit windows.
   */
  private furnish(level: number): void {
    const { x0, x1, z0, z1, floorY, upperY } = OFFICE_BLOCK;
    const g = new GeoBuilder();
    const glow = new GeoBuilder();
    const y = floorY;
    OFFICE_DESKS.slice(0, officeDesks(level)).forEach((desk, i) => {
      // the desk in front of the chair (people face west), a screen on it facing them, a keyboard, papers
      const dx = desk.x - 0.62;
      g.block(0.8, 0.04, 1.5, dx, y + 0.72, desk.z, '#e8d3b0');
      for (const sz of [-0.68, 0.68]) g.block(0.7, 0.72, 0.04, dx, y, desk.z + sz, '#9aa5b7');
      g.block(0.06, 0.3, 0.06, dx - 0.22, y + 0.76, desk.z, '#2b2f3a');
      g.box(0.04, 0.42, 0.66, dx - 0.22, y + 1.24, desk.z, '#1d222c');
      glow.box(0.02, 0.36, 0.6, dx - 0.19, y + 1.24, desk.z, i % 2 ? '#9ec1ff' : '#b9d2fb');
      g.box(0.18, 0.02, 0.46, dx + 0.12, y + 0.77, desk.z, '#3a414f');
      g.box(0.22, 0.01, 0.3, dx + 0.1, y + 0.765, desk.z + 0.5, '#f4f6fa');
      // the chair: seat, back and a five-star base
      g.block(0.48, 0.08, 0.48, desk.x, y + 0.42, desk.z, '#2d3a5c');
      g.box(0.08, 0.5, 0.46, desk.x + 0.26, y + 0.75, desk.z, '#2d3a5c');
      g.cyl(0.03, 0.03, 0.4, 6, desk.x, y + 0.22, desk.z, '#7d879a');
      g.cyl(0.26, 0.26, 0.04, 10, desk.x, y + 0.04, desk.z, '#3a414f');
      // a low screen between facing desks
      g.block(0.04, 1.2, 1.6, dx - 0.42, y, desk.z, '#b9c6dd');
    });
    // reception counter by the door
    const door = WALK.officeDoor;
    g.block(2.2, 1.05, 0.6, door.x + 1.8, y, z1 - 2.6, '#2d3a5c', { ao: 0.9 });
    g.box(2.26, 0.05, 0.66, door.x + 1.8, y + 1.075, z1 - 2.6, '#f4f6fa');
    // a meeting table with chairs, and a whiteboard on the north wall, once the whole floor is rented
    if (level >= 2) {
      const mx = 41.6;
      const mz = 7.4;
      g.block(1.2, 0.05, 2.4, mx, y + 0.72, mz, '#f4f6fa');
      g.block(0.12, 0.72, 0.12, mx, y, mz, '#7d879a');
      for (const sx of [-1, 1]) for (const sz of [-0.8, 0.0, 0.8]) g.block(0.42, 0.45, 0.42, mx + sx * 0.95, y, mz + sz, '#3864f0');
      g.box(2.4, 1.2, 0.04, mx, y + 1.6, z0 + 0.3, '#f4f6fa');
      g.box(2.5, 0.06, 0.06, mx, y + 0.98, z0 + 0.34, '#9aa5b7');
    }
    // a printer, a water cooler and plants
    g.block(0.6, 0.9, 0.5, x1 - 0.7, y, z1 - 4.4, '#e9edf5', { ao: 0.9 });
    g.box(0.5, 0.06, 0.42, x1 - 0.7, y + 0.93, z1 - 4.4, '#3a414f');
    g.cyl(0.18, 0.2, 1.0, 10, x1 - 0.6, y + 0.5, z0 + 1.6, '#e9edf5');
    g.cyl(0.14, 0.14, 0.4, 10, x1 - 0.6, y + 1.2, z0 + 1.6, '#b9d2fb');
    for (const [px, pz] of [
      [x0 + 0.7, z1 - 0.8],
      [x1 - 0.7, z1 - 0.8],
      [x0 + 0.7, z0 + 0.8],
    ] as const) {
      g.cyl(0.22, 0.17, 0.42, 10, px, y + 0.21, pz, '#c8473d');
      g.sphere(0.36, px, y + 0.72, pz, '#37a24b', 8, 6);
    }
    // ceiling lights: strips under the first floor
    for (const lz of [9, 13.5, 18]) glow.box(6, 0.04, 0.3, (x0 + x1) / 2, upperY - 0.13, lz, '#f4f6fa');
    this.buildings.add(mesh(g.build()));
    this.buildings.add(mesh(glow.build(), glowingMaterial(), 'none'));
  }

  /**
   * Per frame: the office block's walls facing the camera drop to a sill and its first floor and roof lift away, as
   * the warehouse's do, so the desks and the people at them show. `cut` 0..1 is how far.
   */
  update(dt: number, camDir: { x: number; z: number }, cut: number): void {
    const k = 1 - Math.exp(-dt * 7);
    const { height: H, floorY } = OFFICE_BLOCK;
    for (const w of this.officeSides) {
      const [nx, nz] = OFFICE_NORMALS[w.side];
      const facing = nx * camDir.x + nz * camDir.z > 0.18;
      const target = facing ? cut : 0;
      w.cut += (target - w.cut) * k;
      if (Math.abs(target - w.cut) < 0.002) w.cut = target;
      // scaled about the ground: the sill is a metre above the floor
      w.solid.scale.y = 1 - (1 - (floorY + 1.0) / (H + floorY)) * w.cut;
      w.details.visible = w.cut < 0.35;
    }
    this.upperCut += (cut - this.upperCut) * k;
    if (Math.abs(cut - this.upperCut) < 0.002) this.upperCut = cut;
    const rc = this.upperCut;
    this.officeUpper.visible = rc < 0.985;
    this.officeUpper.position.y = rc * 6;
    const transparent = rc > 0.01;
    if (this.upperMat.transparent !== transparent) {
      this.upperMat.transparent = transparent;
      this.upperMat.needsUpdate = true;
    }
    this.upperMat.opacity = 1 - rc;
    this.upperMat.depthWrite = rc < 0.5;
  }
}
