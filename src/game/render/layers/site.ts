/**
 * The site's own buildings beside the yard that change as the company grows:
 * the office block and the staff car park. Before the company rents it the
 * block stands grey with a To let board; rented a floor at a time (Upgrades →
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
import { toLetSign, wallSign } from '../textures';
import { WALK } from '../../layout/walkways';
import { OFFICE_LEVELS } from '../../config/office';
import { CAR, bayAt, carParkBays, roadSpot } from '../../layout/carPark';
import { personHash } from '../../../data/people';

/** The office block's footprint (x east, z south). */
export const OFFICE_BLOCK = { x0: 33, x1: 45, z0: 4, z1: 22, height: 7.2 };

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

export class SiteLayer {
  readonly group = new THREE.Group();
  private buildings = new THREE.Group();
  private key = '';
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
        if (m.userData.shared) continue;
        (m as THREE.MeshBasicMaterial).map?.dispose();
        m.dispose();
      }
    }
    this.buildings.clear();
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
      g.outline(bay.x - w / 2, bay.z - d / 2, bay.x + w / 2, bay.z + d / 2, 0.1, 0.03, P.laneWhite);
    }
    this.buildings.add(mesh(g.build(), undefined, 'receive'));
  }

  private buildOffice(level: number): void {
    const { x0, x1, z0, z1, height: H } = OFFICE_BLOCK;
    const rented = level > 0;
    const b = new GeoBuilder();
    const lit = new GeoBuilder();
    const contact = new ContactShadows();
    const cx = (x0 + x1) / 2;
    const cz = (z0 + z1) / 2;
    // an empty block is clad in grey with grey trim, like the end of a warehouse the company has not grown into
    const wall = rented ? P.office : P.wallGreyLight;
    const trim = rented ? P.officeTrim : P.roofTrimGrey;
    b.block(x1 - x0 + 1, 0.2, z1 - z0 + 1, cx, 0, cz, P.curb);
    b.block(x1 - x0, H, z1 - z0, cx, 0.2, cz, wall, { ao: 0.84 });
    b.block(x1 - x0 + 0.3, 0.4, z1 - z0 + 0.3, cx, H + 0.2, cz, trim);
    contact.around(x0 - 0.5, z0 - 0.5, x1 + 0.5, z1 + 0.5, 2.0, 0.28, 0.045);
    // windows: the floors the company rents are lit after dark (a corner of the ground floor, the whole floor, both floors)
    const rw = rng(5);
    const litShare = (floor: number, x: number, z: number) => {
      if (level === 0) return 0;
      if (floor === 1) return level >= 3 ? 0.68 : 0;
      if (level >= 2) return 0.68;
      // the first level is a corner by the door: the windows nearest it
      return Math.hypot(x - WALK.officeDoor.x, z - WALK.officeDoor.z) < 6 ? 0.8 : 0;
    };
    [1.3, 4.6].forEach((y, floor) => {
      for (let z = z0 + 1.5; z < z1 - 0.5; z += 2.4) (rw() < litShare(floor, x0, z + 0.6) ? lit : b).box(0.08, 1.7, 1.8, x0 - 0.02, y + 0.85, z + 0.6, P.window);
      for (let x = x0 + 1.4; x < x1 - 0.6; x += 2.4) {
        // no window where the door is
        if (floor === 0 && Math.abs(x + 0.5 - WALK.officeDoor.x) < 1.6) continue;
        (rw() < litShare(floor, x + 0.5, z1) ? lit : b).box(1.8, 1.7, 0.08, x + 0.5, y + 0.85, z1 + 0.02, P.window);
      }
    });
    // a band between the floors, in the company's blue once rented
    b.box(0.6, 0.12, 4, x0 - 0.3, 3.2, cz, rented ? P.wallBlue : P.wallGrey);
    b.block(1.6, 1.1, 1.2, x0 + 3, H + 0.6, z0 + 4, P.hvac);
    b.block(1.6, 1.1, 1.2, x0 + 6, H + 0.6, z0 + 4, P.hvac);
    // the door on the south face, by the car park: frame, glazing, canopy and a step
    const d = WALK.officeDoor;
    const dz = z1 + 0.02;
    b.block(1.3, 2.3, 0.08, d.x, 0.2, dz, '#2d3a5c');
    b.box(0.5, 1.6, 0.05, d.x - 0.3, 1.4, dz + 0.04, '#9ec1ff');
    b.box(0.5, 1.6, 0.05, d.x + 0.3, 1.4, dz + 0.04, '#9ec1ff');
    b.block(1.9, 0.1, 1.2, d.x, 2.55, z1 + 0.6, rented ? P.wallBlueDark : P.wallGreyDark);
    b.block(1.8, 0.2, 1.4, d.x, 0, z1 + 0.7, '#d9e0ee');
    this.buildings.add(mesh(b.build()));
    if (!lit.empty) this.buildings.add(mesh(lit.build(), glowingMaterial()));
    this.buildings.add(contact.build());
    // the sign over the door, or the To let boards on the faces that look at the yard
    if (rented) {
      const sign = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 0.65), new THREE.MeshBasicMaterial({ map: wallSign('WareFlow', 'Site office'), transparent: true }));
      sign.position.set(d.x, 3.3, z1 + 0.06);
      this.buildings.add(sign);
    } else {
      const board = (w: number, h: number) => new THREE.Mesh(new THREE.PlaneGeometry(w, h), new THREE.MeshBasicMaterial({ map: toLetSign('Offices: rent them from Upgrades'), transparent: true }));
      const west = board(7, 1.75);
      west.position.set(x0 - 0.06, H - 1.6, cz);
      west.rotation.y = -Math.PI / 2;
      const south = board(5.6, 1.4);
      south.position.set(x0 + 4.2, H - 1.5, z1 + 0.06);
      this.buildings.add(west, south);
    }
  }
}
