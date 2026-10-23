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
import { GeoBuilder, claddingMaterial, materialsOf, mesh, meshesIn } from '../geo';
import { P } from '../palette';
import { ContactShadows } from '../contactShadows';
import { glowingMaterial, litMaterial } from '../nightLights';
import { wallSign } from '../textures';
import { WALK } from '../../layout/walkways';
import { BUILDING, LANES, type BuildingBox } from '../../layout/siteLayout';
import { footpathX } from '../../layout/walkways';
import { OFFICE_BLOCK, OFFICE_CORRIDOR, OFFICE_DESKS, OFFICE_ROOMS, type OfficeDesk } from '../../layout/officeDesks';
import { OFFICE_LEVELS, officeDesks } from '../../config/office';
import { CAR, bayAt, carParkBays, roadSpot } from '../../layout/carPark';
import { personHash } from '../../../data/people';

export { OFFICE_BLOCK };

/** Car colours, picked per person like their name. */
const CAR_COLORS = ['#2d3138', '#eef0f2', '#5b6470', '#1f2a44', '#9aa0a8', '#f4f6fb', '#3a414f', '#8a2a2a', '#c9ced6', '#2a4a72'];

function rng(seed: number) {
  let s = seed;
  return () => {
    s = (s * 1664525 + 1013904223) % 4294967296;
    return s / 4294967296;
  };
}

/**
 * A hatchback, nose along +x: the body (white, tinted per car: the lower body with the bonnet and boot, and the
 * cabin set back on it) and the parts that are not (the raked windscreen and rear window, the side windows either
 * side of a pillar, door seams, mirrors, bumpers with number plates, lights, and the wheels with their hub caps).
 */
function carBodyGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.rbox(CAR.length, 0.62, CAR.width, 0.16, 0, 0.61, 0, '#ffffff', { ao: 0.8 });
  b.rbox(2.2, 0.6, CAR.width - 0.22, 0.22, -0.38, 1.2, 0, '#ffffff', { ao: 0.9 });
  return b.build();
}

function carTrimGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  const L = CAR.length;
  const W = CAR.width;
  const hw = W / 2;
  const seam = '#9aa3b5';
  b.box(0.05, 0.56, W - 0.4, 0.68, 1.22, 0, P.glass, { rz: 0.3 });
  b.box(0.05, 0.5, W - 0.44, -1.45, 1.22, 0, P.glass, { rz: -0.35 });
  for (const s of [-1, 1]) {
    const z = s * (hw - 0.11 + 0.012);
    b.box(0.85, 0.4, 0.05, 0.1, 1.24, z, P.glass);
    b.box(0.75, 0.4, 0.05, -0.85, 1.24, z, P.glass);
    b.box(0.1, 0.08, 0.16, 0.62, 1.1, s * (hw - 0.01), P.truckDark);
    for (const x of [0.35, -0.65]) b.box(0.015, 0.5, 0.02, x, 0.62, s * (hw + 0.012), seam);
    for (const x of [-1.3, 1.3]) {
      b.cyl(0.32, 0.32, 0.24, 12, x, 0.32, s * 0.75, P.tyre, { rx: Math.PI / 2 });
      b.cyl(0.17, 0.17, 0.26, 10, x, 0.32, s * 0.75, P.hub, { rx: Math.PI / 2 });
    }
    b.box(0.04, 0.16, 0.4, L / 2 - 0.01, 0.74, s * 0.55, P.headlight);
    b.box(0.04, 0.14, 0.36, -L / 2 + 0.01, 0.74, s * 0.57, P.taillight);
  }
  for (const s of [-1, 1]) {
    b.box(0.12, 0.16, W - 0.1, s * (L / 2 - 0.02), 0.42, 0, P.truckDark);
    b.box(0.02, 0.11, 0.5, s * (L / 2 + 0.045), 0.42, 0, P.plate);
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
  private upperMat = litMaterial({ vertexColors: true, transparent: false }, { roughness: 0.62, metalness: 0.18 });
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

  /** Rebuild the buildings when the site, how much of the office block the company rents, the car park's size or the pedestrian barriers change. */
  sync(siteId: string, officeLevel: number, carParkLevel: number, barriers = false, building: BuildingBox = BUILDING): void {
    const key = `${siteId}:${officeLevel}:${carParkLevel}:${barriers ? 1 : 0}:${building.x1}`;
    if (key === this.key) return;
    this.key = key;
    this.building = building;
    this.dispose();
    this.build(Math.max(0, Math.min(OFFICE_LEVELS.length, Math.round(officeLevel))), carParkLevel);
    if (barriers) this.buildBarriers();
  }

  /** The warehouse the footpath leads to (the hub's longer building puts its staff door further east). */
  private building: BuildingBox = BUILDING;

  /**
   * Pedestrian barriers (config/safety.ts): yellow guard rails along the yard's footpaths on the side the traffic
   * passes, posts every two metres with a top rail and a knee rail, and a black-and-yellow chevron plate at each end.
   */
  private buildBarriers(): void {
    const g = new GeoBuilder();
    const yellow = '#f2b63a';
    const black = '#2b2f36';
    const rail = (ax: number, az: number, bx: number, bz: number) => {
      const len = Math.hypot(bx - ax, bz - az);
      if (len < 1) return;
      const ux = (bx - ax) / len;
      const uz = (bz - az) / len;
      const ry = -Math.atan2(uz, ux);
      const mx = (ax + bx) / 2;
      const mz = (az + bz) / 2;
      // the rails run the whole length; posts every two metres with one at each end
      g.box(len, 0.07, 0.07, mx, 1.05, mz, yellow, { ry });
      g.box(len, 0.06, 0.06, mx, 0.6, mz, yellow, { ry });
      const n = Math.max(1, Math.round(len / 2));
      for (let i = 0; i <= n; i++) {
        const t = i / n;
        g.box(0.09, 1.1, 0.09, ax + ux * len * t, 0.55, az + uz * len * t, yellow, { ry });
      }
      for (const [px, pz] of [[ax, az], [bx, bz]] as const) {
        g.box(0.12, 0.34, 0.5, px + ux * 0.1, 0.84, pz + uz * 0.1, black, { ry });
        g.box(0.13, 0.12, 0.5, px + ux * 0.1, 0.84, pz + uz * 0.1, yellow, { ry });
      }
    };
    // the footpath down the east of the yard, on the side of the entrance lane; the path along the building's east wall
    // on its south side, towards the apron and the tractor's bay; and the gate's pavement beside the barrier lane
    const px = footpathX({ building: this.building });
    const off = 0.85;
    rail(px - off, 26.2, px - off, -15.4);
    rail(px - 1.2, -16.6 + off, this.building.x1 + 1.6, -16.6 + off);
    rail(31.0 - off, LANES.gateZ - 2.4, 31.0 - off, LANES.gateZ + 2.6);
    const m = mesh(g.build(), undefined, 'cast');
    m.name = 'pedestrian-barriers';
    this.buildings.add(m);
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
    const frame = rented ? P.officeTrim : P.roofGrey;
    // the glazing's mullions: dark anodised once rented, grey before
    const mullion = rented ? P.trimNavy : P.roofTrimGrey;
    const d = WALK.officeDoor;
    const base = new GeoBuilder();
    base.block(x1 - x0 + 1, floorY, z1 - z0 + 1, cx, 0, cz, P.curb);
    // the ground floor inside: carpet once rented, bare concrete before
    base.flat(x1 - x0 - 2 * T, z1 - z0 - 2 * T, cx, floorY + 0.012, cz, rented ? '#c9d2e3' : '#dfe3ea');
    // the step outside the door
    base.block(1.8, 0.2, 1.4, d.x, 0, z1 + 0.7, P.curb);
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
    /**
     * A bay of the curtain glazing: a tall pane (darker towards the sill, as glass reflecting the ground reads),
     * dark mullions every 0.58 m, the transoms top and bottom, and a sill. Bays sit side by side at a 2.4 m pitch,
     * so each floor reads as one ribbon of glass. `nx, nz` is the wall's outward normal; `along` is the bay's
     * centre along the wall.
     */
    const GLASS_H = 2.1;
    const glazing = (side: Side, nx: number, nz: number, wx: number, wz: number, y: number, lit: boolean) => {
      const w = walls[side];
      const horiz = nz !== 0;
      const place = (into: GeoBuilder, out: number, h: number, wide: number, yy: number, off: number, color: string, opts?: { ao?: number }) =>
        into.box(horiz ? wide : 0.05, h, horiz ? 0.05 : wide, wx + nx * out + (horiz ? off : 0), yy, wz + nz * out + (horiz ? 0 : off), color, opts);
      place(lit ? w.lit : w.d, 0.03, GLASS_H, 2.32, y + GLASS_H / 2, 0, P.window, { ao: 0.72 });
      for (const off of [-1.16, -0.58, 0, 0.58, 1.16]) place(w.d, 0.075, GLASS_H + 0.06, 0.06, y + GLASS_H / 2, off, mullion);
      for (const yy of [y + 0.0, y + GLASS_H]) place(w.d, 0.075, 0.06, 2.4, yy, 0, mullion);
      place(w.d, 0.09, 0.05, 2.4, y - 0.04, 0, frame);
    };
    [1.0, 4.3].forEach((y, floor) => {
      for (let z = z0 + 1.5; z < z1 - 0.5; z += 2.4) glazing('W', -1, 0, x0, z + 0.6, y, rw() < litShare(floor, x0, z + 0.6));
      for (let x = x0 + 1.4; x < x1 - 0.6; x += 2.4) {
        // no window where the door is
        if (floor === 0 && Math.abs(x + 0.5 - d.x) < 1.6) continue;
        glazing('S', 0, 1, x + 0.5, z1, y, rw() < litShare(floor, x + 0.5, z1));
      }
      // the east side has windows too
      for (let z = z0 + 1.5; z < z1 - 0.5; z += 2.4) glazing('E', 1, 0, x1, z + 0.6, y, rw() < litShare(floor, x1, z + 0.6));
    });
    // a band round the block between the floors, in the company's blue once rented
    const band = rented ? P.wallBlue : P.wallGrey;
    walls.S.d.box(x1 - x0 + 0.32, 0.12, 0.16, cx, 3.2, z1 + 0.08, band);
    walls.N.d.box(x1 - x0 + 0.32, 0.12, 0.16, cx, 3.2, z0 - 0.08, band);
    walls.W.d.box(0.16, 0.12, z1 - z0, x0 - 0.08, 3.2, cz, band);
    walls.E.d.box(0.16, 0.12, z1 - z0, x1 + 0.08, 3.2, cz, band);
    // the door on the south face, by the car park: frame, glazing, a lamp over it and a canopy on two posts
    const dz = z1 + 0.02;
    walls.S.d.block(1.3, 2.3, 0.08, d.x, 0.2, dz, P.trimNavy);
    walls.S.d.box(0.5, 1.6, 0.05, d.x - 0.3, 1.4, dz + 0.04, P.window);
    walls.S.d.box(0.5, 1.6, 0.05, d.x + 0.3, 1.4, dz + 0.04, P.window);
    walls.S.lit.box(0.3, 0.08, 0.12, d.x, 2.44, z1 + 0.14, '#eef2f8');
    walls.S.d.block(1.9, 0.1, 1.2, d.x, 2.55, z1 + 0.6, rented ? P.wallBlueDark : P.wallGreyDark);
    for (const s of [-1, 1]) walls.S.d.block(0.08, 2.35, 0.08, d.x + s * 0.85, 0.2, z1 + 1.1, '#9aa5b7');
    if (rented) {
      // the company's flag beside the entrance
      walls.S.d.cyl(0.15, 0.18, 0.1, 10, x0 + 1.2, 0.05, z1 + 1.6, '#9aa5b7');
      walls.S.d.cyl(0.035, 0.045, 5.6, 8, x0 + 1.2, 2.9, z1 + 1.6, '#c7ced9');
      walls.S.d.box(0.9, 0.55, 0.02, x0 + 1.68, 5.35, z1 + 1.6, P.wallBlue);
    }
    for (const s of ['N', 'S', 'E', 'W'] as Side[]) {
      const part: OfficeSide = { side: s, solid: new THREE.Group(), details: new THREE.Group(), cut: 0 };
      this.officeSides.push(part);
      this.buildings.add(part.solid, part.details);
      part.solid.add(mesh(walls[s].g.build(), claddingMaterial()));
      if (!walls[s].d.empty) part.details.add(mesh(walls[s].d.build()));
      if (!walls[s].lit.empty) part.details.add(mesh(walls[s].lit.build(), glowingMaterial()));
    }
    // the first floor and the roof: they lift away with the cutaway
    const up = new GeoBuilder();
    up.box(x1 - x0 - 2 * T, 0.2, z1 - z0 - 2 * T, cx, upperY, cz, '#e4e8f0');
    up.block(x1 - x0 + 0.3, 0.4, z1 - z0 + 0.3, cx, H + floorY - 0.2, cz, trim);
    for (const hx of [x0 + 3, x0 + 6]) {
      up.block(1.6, 1.1, 1.2, hx, H + floorY + 0.2, z0 + 4, P.hvac);
      up.cyl(0.42, 0.42, 0.05, 12, hx, H + floorY + 1.325, z0 + 4, P.hvacDark);
    }
    const upper = new THREE.Mesh(up.build(), this.upperMat);
    upper.castShadow = true;
    upper.receiveShadow = true;
    this.officeUpper.add(upper);
    this.buildings.add(this.officeUpper);
    if (rented) {
      this.furnish(level);
      // the company's sign over the door
      const sign = new THREE.Mesh(new THREE.PlaneGeometry(2.6, 0.65), new THREE.MeshBasicMaterial({ map: wallSign('WareFlow', 'Site office'), transparent: true }));
      sign.position.set(d.x, 3.5, z1 + 0.2); // on the band between the floors, clear of the window frames beside the door
      this.officeSides.find((o) => o.side === 'S')!.details.add(sign);
    }
  }

  /**
   * The ground floor the company rents, fitted out room by room (layout/officeDesks.ts OFFICE_ROOMS): the reception
   * by the door with its counter, visitor chairs and a live dashboard on the wall; the open-plan desk pods, each desk
   * with a screen, a keyboard and a chair the person sits on; the operations manager's glass office with the yard
   * window and a screen of the yard; the IT room with its server racks; the meeting room with its table and
   * whiteboard; and the kitchenette. The partitions are always there; the rooms are furnished as the office levels
   * rent them. Screens and the ceiling lights glow after dark like lit windows.
   */
  private furnish(level: number): void {
    const { x0, x1, floorY, upperY } = OFFICE_BLOCK;
    const R = OFFICE_ROOMS;
    const g = new GeoBuilder();
    const glow = new GeoBuilder();
    const y = floorY;
    const H = 2.4;
    // a partition from (ax, az) to (bx, bz): glass over a low panel, or solid, with a door gap `gap` wide at `at` along it
    const partition = (ax: number, az: number, bx: number, bz: number, glass: boolean, at?: number, gap = 1.1) => {
      const horiz = Math.abs(az - bz) < 1e-3;
      const runs: [number, number][] = [];
      const lo = horiz ? Math.min(ax, bx) : Math.min(az, bz);
      const hi = horiz ? Math.max(ax, bx) : Math.max(az, bz);
      if (at === undefined) runs.push([lo, hi]);
      else runs.push([lo, at - gap / 2], [at + gap / 2, hi]);
      for (const [a, b] of runs) {
        const len = b - a;
        if (len <= 0.05) continue;
        const mid = (a + b) / 2;
        const px = horiz ? mid : ax;
        const pz = horiz ? az : mid;
        if (glass) {
          g.block(horiz ? len : 0.06, 0.9, horiz ? 0.06 : len, px, y, pz, '#d9e0ee', { ao: 0.9 });
          g.box(horiz ? len : 0.04, H - 0.95, horiz ? 0.04 : len, px, y + 0.9 + (H - 0.95) / 2, pz, '#b9d2fb');
        } else g.block(horiz ? len : 0.06, H - 0.05, horiz ? 0.06 : len, px, y, pz, '#e4e8f0', { ao: 0.88 });
        g.box(horiz ? len + 0.1 : 0.1, 0.08, horiz ? 0.1 : len + 0.1, px, y + H, pz, '#f4f7fd');
        for (const e of [a, b]) g.block(0.12, H, 0.12, horiz ? e : ax, y, horiz ? az : e, '#7d879a');
      }
    };
    // the manager's office and the meeting room are glazed; the IT room and the kitchen have solid walls
    partition(R.manager.x1, R.manager.z0, R.manager.x1, R.manager.z1, true, OFFICE_DESKS[4]!.z);
    partition(R.manager.x0, R.manager.z1, R.manager.x1, R.manager.z1, true);
    partition(R.it.x0, R.it.z0, R.it.x0, R.it.z1, false, OFFICE_DESKS[5]!.z);
    partition(R.it.x0, R.it.z1, R.it.x1, R.it.z1, false);
    partition(R.meeting.x0, R.meeting.z0, R.meeting.x0, R.meeting.z1, true, (R.meeting.z0 + R.meeting.z1) / 2);
    partition(R.meeting.x0, R.meeting.z0, R.meeting.x1, R.meeting.z0, true);
    partition(R.meeting.x0, R.meeting.z1, R.meeting.x1, R.meeting.z1, true);
    partition(R.kitchen.x0, R.kitchen.z0, R.kitchen.x0, R.kitchen.z1, false, (R.kitchen.z0 + R.kitchen.z1) / 2);
    partition(R.kitchen.x0, R.kitchen.z0, R.kitchen.x1, R.kitchen.z0, false);
    // a low glass screen with planters between the reception and the desks
    g.block(R.reception.x1 - R.reception.x0 - 1.2, 0.5, 0.3, (R.reception.x0 + R.reception.x1) / 2 - 0.6, y, R.reception.z0, '#7d879a', { ao: 0.88 });
    g.box(R.reception.x1 - R.reception.x0 - 1.3, 0.7, 0.04, (R.reception.x0 + R.reception.x1) / 2 - 0.6, y + 0.85, R.reception.z0, '#b9d2fb');
    for (let k = 0; k < 4; k++) g.sphere(0.2, R.reception.x0 + 0.5 + k * 1.0, y + 0.66, R.reception.z0, '#37a24b', 8, 6);

    // a desk with its chair: the person sits at (desk.x, desk.z) facing `heading`; the desk, screen and divider in front
    const deskAt = (desk: OfficeDesk, divider: boolean, i: number) => {
      const h = desk.heading;
      const f = { x: Math.cos(h), z: Math.sin(h) };
      const r = { x: -Math.sin(h), z: Math.cos(h) };
      const at = (a: number, b: number) => ({ x: desk.x + f.x * a + r.x * b, z: desk.z + f.z * a + r.z * b });
      const piece = (into: GeoBuilder, wF: number, hgt: number, dR: number, a: number, b: number, yy: number, color: string, top = false) => {
        const p = at(a, b);
        into.box(wF, hgt, dR, p.x, yy, p.z, color, top ? { ry: -h, top: 1 } : { ry: -h });
      };
      piece(g, 0.72, 0.04, 1.5, 0.62, 0, y + 0.72, '#e8d3b0', true);
      for (const b of [-0.7, 0.7]) piece(g, 0.66, 0.7, 0.04, 0.62, b, y + 0.35, '#9aa5b7');
      piece(g, 0.06, 0.3, 0.06, 0.84, 0, y + 0.91, '#2b2f3a');
      piece(g, 0.04, 0.42, 0.66, 0.86, 0, y + 1.24, '#1d222c');
      piece(glow, 0.02, 0.36, 0.6, 0.83, 0, y + 1.24, i % 2 ? '#9ec1ff' : '#b9d2fb');
      piece(g, 0.18, 0.02, 0.46, 0.5, 0, y + 0.77, '#3a414f');
      piece(g, 0.22, 0.01, 0.3, 0.48, 0.5, y + 0.765, '#f4f6fa');
      piece(g, 0.1, 0.08, 0.1, 0.52, -0.5, y + 0.78, '#e14b3f'); // a mug
      // the chair: seat, back and a five-star base
      piece(g, 0.48, 0.08, 0.48, 0, 0, y + 0.46, '#2d3a5c');
      piece(g, 0.08, 0.5, 0.46, -0.26, 0, y + 0.75, '#2d3a5c');
      const c = at(0, 0);
      g.cyl(0.03, 0.03, 0.4, 6, c.x, y + 0.22, c.z, '#7d879a');
      g.cyl(0.26, 0.26, 0.04, 10, c.x, y + 0.04, c.z, '#3a414f');
      if (divider) piece(g, 0.04, 1.2, 1.6, 1.2, 0, y + 0.6, '#b9c6dd');
    };
    const desks = officeDesks(level);
    OFFICE_DESKS.slice(0, desks).forEach((d, i) => deskAt(d, d.room === 'pod' && d.heading === 0, i));
    // a drawer pedestal beside each pod and a printer with a paper tray by the corridor
    g.block(0.42, 0.62, 0.5, 35.65, y, 13.9, '#c7ced9', { ao: 0.9 });
    g.block(0.6, 0.9, 0.5, OFFICE_CORRIDOR.x + 0.9, y, 11.0, '#e9edf5', { ao: 0.9 });
    g.box(0.5, 0.06, 0.42, OFFICE_CORRIDOR.x + 0.9, y + 0.93, 11.0, '#3a414f');

    // the reception: a counter facing the door with a screen and a sign-in book, visitor chairs and a low table by the
    // west wall, a plant, and the live dashboard on the wall (what the Overview tab shows, for whoever walks in)
    {
      const cx = 36.0;
      const cz = 19.6;
      g.block(2.4, 1.05, 0.6, cx, y, cz, '#2d3a5c', { ao: 0.9 });
      g.box(2.46, 0.05, 0.66, cx, y + 1.075, cz, '#f4f6fa');
      g.box(0.6, 0.04, 0.9, cx, y + 0.76, cz + 0.05, '#e8d3b0'); // the receptionist's desk behind it
      g.box(0.04, 0.3, 0.44, cx - 0.5, y + 1.3, cz - 0.1, '#1d222c');
      glow.box(0.02, 0.26, 0.4, cx - 0.47, y + 1.3, cz - 0.1, '#b9d2fb');
      g.box(0.3, 0.02, 0.22, cx + 0.7, y + 1.11, cz - 0.12, '#f4f6fa');
      for (const vz of [20.1, 21.0]) {
        g.block(0.46, 0.44, 0.46, x0 + 0.7, y, vz, '#3864f0');
        g.box(0.06, 0.4, 0.46, x0 + 0.5, y + 0.66, vz, '#3864f0');
      }
      g.block(0.6, 0.4, 0.5, x0 + 1.5, y, 20.55, '#e8d3b0');
      g.cyl(0.22, 0.17, 0.42, 10, x0 + 0.6, y + 0.21, 18.9, '#c8473d');
      g.sphere(0.36, x0 + 0.6, y + 0.72, 18.9, '#37a24b', 8, 6);
      g.box(0.05, 0.8, 1.4, x0 + 0.32, y + 1.9, 19.6, '#1d222c');
      glow.box(0.02, 0.72, 1.3, x0 + 0.355, y + 1.9, 19.6, '#5a7ff0');
      // the company's sign behind the counter
      g.box(1.6, 0.4, 0.04, cx, y + 2.0, R.reception.z0 + 0.1, '#2554e8');
    }
    if (level >= 2) {
      // the meeting room: a table, six chairs, a whiteboard and a wall screen
      const m = R.meeting;
      const mx = (m.x0 + m.x1) / 2 + 0.2;
      const mz = (m.z0 + m.z1) / 2;
      g.box(1.3, 0.05, 2.6, mx, y + 0.74, mz, '#f4f6fa');
      g.block(0.14, 0.72, 0.14, mx, y, mz - 0.9, '#7d879a');
      g.block(0.14, 0.72, 0.14, mx, y, mz + 0.9, '#7d879a');
      for (const sx of [-1, 1]) for (const sz of [-0.85, 0, 0.85]) g.block(0.42, 0.45, 0.42, mx + sx * 1.0, y, mz + sz, '#3864f0');
      g.box(0.04, 1.1, 2.2, m.x1 - 0.06, y + 1.6, mz, '#f4f6fa');
      g.box(0.06, 0.06, 2.3, m.x1 - 0.07, y + 1.02, mz, '#9aa5b7');
      g.box(1.2, 0.7, 0.04, mx, y + 1.9, m.z0 + 0.07, '#1d222c');
      glow.box(1.1, 0.62, 0.02, mx, y + 1.9, m.z0 + 0.1, '#5a7ff0');
      // the kitchenette: a counter along the east wall with a microwave and a kettle, a fridge, a water cooler, a table
      const k = R.kitchen;
      const kx = k.x1 - 0.35;
      g.block(0.6, 0.9, 2.4, kx, y, (k.z0 + k.z1) / 2, '#e8d3b0', { ao: 0.9 });
      g.box(0.64, 0.05, 2.44, kx, y + 0.92, (k.z0 + k.z1) / 2, '#f4f6fa');
      g.block(0.5, 0.3, 0.4, kx, y + 0.95, k.z1 - 0.6, '#2b2f3a');
      g.cyl(0.09, 0.08, 0.22, 10, kx, y + 1.06, k.z0 + 0.7, '#e9edf5');
      g.block(0.6, 1.8, 0.65, k.x0 + 0.5, y, k.z1 - 0.5, '#f4f6fa', { ao: 0.9 });
      g.cyl(0.18, 0.2, 1.0, 10, k.x0 + 0.5, y + 0.5, k.z0 + 0.55, '#e9edf5');
      g.cyl(0.14, 0.14, 0.4, 10, k.x0 + 0.5, y + 1.2, k.z0 + 0.55, '#b9d2fb');
      g.cyl(0.4, 0.4, 0.04, 12, 42.2, y + 0.74, 20.2, '#f4f6fa');
      g.block(0.1, 0.72, 0.1, 42.2, y, 20.2, '#7d879a');
      for (const sx of [-0.6, 0.6]) g.block(0.4, 0.45, 0.4, 42.2 + sx, y, 20.2, '#c8473d');
    }
    if (level >= 3) {
      // the manager's office: a cabinet, a visitor's chair, and a screen of the yard on the wall
      const o = R.manager;
      g.block(1.2, 0.8, 0.45, o.x0 + 0.9, y, o.z0 + 0.5, '#c7ced9', { ao: 0.9 });
      g.block(0.42, 0.45, 0.42, OFFICE_DESKS[4]!.x, y, OFFICE_DESKS[4]!.z + 1.5, '#3864f0');
      g.box(1.4, 0.8, 0.04, o.x0 + 2.5, y + 1.9, o.z0 + 0.07, '#1d222c');
      glow.box(1.3, 0.72, 0.02, o.x0 + 2.5, y + 1.9, o.z0 + 0.1, '#9ec1ff');
      g.cyl(0.22, 0.17, 0.42, 10, o.x1 - 0.5, y + 0.21, o.z1 - 0.5, '#c8473d');
      g.sphere(0.36, o.x1 - 0.5, y + 0.72, o.z1 - 0.5, '#37a24b', 8, 6);
      // the IT room: three server racks against the north wall, their lights on, a cable tray, and a spares shelf
      const t = R.it;
      for (let k = 0; k < 3; k++) {
        const rx = t.x0 + 0.9 + k * 0.9;
        g.block(0.7, 2.0, 0.8, rx, y, t.z0 + 0.6, '#1d222c', { ao: 0.9 });
        for (let u = 0; u < 6; u++) glow.box(0.5, 0.04, 0.02, rx, y + 0.4 + u * 0.26, t.z0 + 1.01, u % 2 ? '#5fd38d' : '#9ec1ff');
      }
      g.box(0.1, 0.06, t.x1 - t.x0 - 1.0, t.x0 + 0.5, y + 2.25, (t.z0 + t.z1) / 2, '#9aa5b7', { ry: Math.PI / 2 });
      g.block(0.8, 1.6, 0.4, t.x1 - 0.6, y, t.z1 - 0.4, '#9aa5b7', { ao: 0.9 });
    }
    // ceiling lights: strips under the first floor, over the corridor and the rooms
    for (const lz of [6.4, 11.3, 16.2, 20.2]) glow.box(x1 - x0 - 3, 0.04, 0.3, (x0 + x1) / 2, upperY - 0.13, lz, '#f4f6fa');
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
