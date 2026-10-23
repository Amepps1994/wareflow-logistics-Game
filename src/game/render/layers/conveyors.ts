/**
 * The inbound conveyors (layout/conveyors.ts): roller lines from the dock doors up over the aisles to the sorting
 * area, after the parcel hub in the brief's photo (silver rollers between teal side frames, a scanning station with
 * its screen beside the line), with the boom that reaches into a docked trailer, a scan arch inside each door, hangers to the roof for the
 * overhead runs, legs for the low ones, and a chute down to each sort lane. The cages and pallets on the line are
 * drawn as what they are made of, moving along it: grey post sacks, brown parcels, or cartons in the product's
 * colour. The line is rebuilt when a conveyor is fitted or taken out; the loads are instanced and placed every frame.
 *
 * The rollers are one instanced mesh of their own (a steel tube with a dark mark on it, so the turn shows), not part
 * of the merged line: those on a stretch that is carrying a load turn, by the distance the loads on it moved this
 * frame (the belt's own motion: still when the game is paused or the stretch is waiting), the way the load moves.
 * A real roller at belt speed turns faster than a frame can show, so the turn is held below a step a frame that
 * still reads as forwards (ROLLER_STEP) rather than strobing backwards. With reduced motion they stand still.
 * The boom's rollers sit along its reach as it slides into the trailer, spaced as on the line, never stretched.
 *
 * At the parcel hub the line stands on legs, as the overhead runs in a real hub do (goalpost frames with knee braces on
 * foot plates, never where a forklift drives or someone walks: floorClear.ts), and the chute bank is a loop sorter: the
 * run over the chutes and its return leg round the bank's north side carry a chain of tilt trays on a centre track,
 * which goes round at the line's speed while the game runs (and stands still when it is paused), the way a real loop
 * sorter's trays never stop; the line's consignments ride on them over the chutes.
 */
import * as THREE from 'three';
import type { GameState, Pallet } from '../../../types/game';
import { PRODUCT_BY_SKU, SKU_COLORS, freightOf } from '../../../data/products';
import { CONVEYOR, ROOF_Y, ROOT, chuteFoot, pointAt, type ConveyorNet, type ConveyorSegment, type Vec3 } from '../../layout/conveyors';
import { FLOOR_Y, dockDir, dockWallZ, type SiteLayout } from '../../layout/siteLayout';
import { TICK } from '../../config/balance';
import { GeoBuilder, materialsOf, mesh, meshesIn, steelMaterial, vertexColorMaterial } from '../geo';
import { glowingMaterial } from '../nightLights';
import { conveyorPieceGeometry } from '../models/cargo';
import { floorClear } from '../floorClear';

/** Teal frames and rails, like the racking (palette.ts). */
const FRAME = '#1f6e64';
const RAIL = '#2f9483';
/** The scan arch over the line inside each door: a darker teal-slate. */
const ARCH = '#244a46';
const ROLLER = '#c9ced4';
const BED = '#2a2f37';
const HANGER = '#8e959c';

/** Half the height of the roller bed; the loads sit on its top. */
const BED_H = 0.12;

const MAX_ITEMS = 360;

/** Roller radius and spacing along the line (m). */
const ROLLER_R = 0.026;
const ROLLER_PITCH = 0.32;
/** Most a roller turns in one frame (radians): forwards-looking at any game speed or frame rate. */
export const ROLLER_STEP = 0.55;
/** Rollers along a fully reached boom. */
const BOOM_ROLLERS = Math.floor(CONVEYOR.boom / ROLLER_PITCH);

/**
 * The hub sorter's tilt trays: their pitch round the loop, size, colour, and the most one moves in a frame (m: at a
 * fast game speed the chain is held below half a pitch a frame, so it still reads as going forwards).
 */
const TRAY = { pitch: 0.62, len: 0.52, w: 0.72, color: '#56657a', lip: '#3d4757', maxStep: 0.27 };
/** The sorter's centre track under the trays. */
const TRACK = '#2d343e';
/** The legs under the overhead runs: their spacing, and how far out from the line's edge they stand. */
const LEG = { step: 3.2, out: 0.14 };

/** A closed polyline as a segment (its first point repeated last), for placing the trays round it. */
function loopSegment(pts: Vec3[]): ConveyorSegment {
  const cum = [0];
  for (let i = 1; i < pts.length; i++) {
    const a = pts[i - 1]!;
    const b = pts[i]!;
    cum.push(cum[i - 1]! + Math.hypot(b.x - a.x, b.y - a.y, b.z - a.z));
  }
  return { id: 'LOOP', pts, cum, length: cum[cum.length - 1]!, next: null, dock: null };
}

/**
 * The hub's loop sorter as drawn: an oval with the run over the chutes as its south side (from `xw`, just west of
 * where the line comes down onto it, past the last chute), a half circle at each end and the return leg along the
 * bank's north side a little higher; the line from the inbound doors comes down over its west end onto the run.
 * Closed (the first point repeated last); null at the classic building, whose sorting area is a plain roller line.
 */
export function sorterLoop(L: SiteLayout, net: ConveyorNet): { pts: Vec3[]; xw: number } | null {
  if (!L.hub || !L.sort) return null;
  const root = net.segments[ROOT];
  if (!root || root.pts.length < 4) return null;
  const end = root.pts[root.pts.length - 1]!;
  const z0 = L.sort.laneZ;
  const r = 1.3;
  const zc = z0 - r;
  const y0 = end.y;
  const ry = y0 + 0.2;
  const xw = root.pts[root.pts.length - 2]!.x - 0.25;
  const xe = end.x;
  const pts: Vec3[] = [{ x: xw, y: y0, z: z0 }, { x: xe, y: y0, z: z0 }];
  const n = 12;
  // the east end, climbing to the return leg's height; the return leg; the west end, down to the run again
  for (let k = 1; k <= n; k++) {
    const f = (k / n) * Math.PI;
    pts.push({ x: xe + r * Math.sin(f), y: y0 + (ry - y0) * (k / n), z: zc + r * Math.cos(f) });
  }
  for (let k = 0; k <= n; k++) {
    const f = (k / n) * Math.PI;
    pts.push({ x: xw - r * Math.sin(f), y: ry + (y0 - ry) * (k / n), z: zc - r * Math.cos(f) });
  }
  pts[pts.length - 1] = { ...pts[0]! };
  return { pts, xw };
}

/** One roller of the line: where it sits, the way its stretch runs, and which segment it belongs to. */
interface RollerSpec {
  seg: string;
  x: number;
  y: number;
  z: number;
  yaw: number;
  pitch: number;
}

/** A roller's geometry at the origin, its axle along z: a steel tube, its end caps, and a dark mark so it shows turning. */
function rollerGeometry(len: number): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.cyl(ROLLER_R, ROLLER_R, len, 8, 0, 0, 0, ROLLER, { rx: Math.PI / 2 });
  b.box(ROLLER_R * 0.9, ROLLER_R * 0.5, len * 0.94, 0, ROLLER_R * 0.82, 0, '#5d636b');
  return b.build();
}

/**
 * One tilt tray at the origin, running along x with its top at y 0: the tray, raised lips front and back (a parcel
 * slides off its open sides into a chute), and the carriage under it that runs on the track.
 */
function trayGeometry(): THREE.BufferGeometry {
  const b = new GeoBuilder();
  b.box(TRAY.len, 0.03, TRAY.w, 0, -0.015, 0, TRAY.color, { top: 1.08 });
  for (const s of [-1, 1]) b.box(0.03, 0.05, TRAY.w - 0.04, (s * TRAY.len) / 2, 0.01, 0, TRAY.lip);
  b.box(0.26, 0.07, 0.24, 0, -0.065, 0, TRACK);
  return b.build();
}

/**
 * How far a roller turns this frame for loads that moved `moved` metres along its stretch: the belt's distance over
 * the roller's radius, held to ROLLER_STEP (and none for a stretch that did not move, or backwards).
 */
export function rollerTurn(moved: number): number {
  if (!(moved > 0)) return 0;
  return Math.min(ROLLER_STEP, moved / ROLLER_R);
}

/** The sub-items a consignment is drawn as, along the belt: offsets (m), sizes and which mesh. */
export interface Piece {
  kind: 'sack' | 'parcel' | 'carton';
  along: number;
  across: number;
  w: number;
  h: number;
  d: number;
  color: string;
}

const PARCEL_COLORS = ['#c99c66', '#e3c093', '#f2f2ee', '#d9b07c'];

/** What one cage or pallet looks like on the belt. */
export function piecesOf(p: Pallet): Piece[] {
  const f = freightOf(p.sku);
  const v = Math.floor(p.variant * 97);
  if (f === 'mail')
    return [
      { kind: 'sack', along: -0.42, across: 0.05, w: 0.5, h: 0.34, d: 0.4, color: '#dfe3eb' },
      { kind: 'sack', along: 0.12, across: -0.06, w: 0.44, h: 0.3, d: 0.38, color: '#cfd5e1' },
      { kind: 'sack', along: 0.58, across: 0.04, w: 0.36, h: 0.26, d: 0.34, color: '#e9ecf2' },
    ];
  if (f === 'parcels')
    return [
      { kind: 'parcel', along: -0.5, across: -0.08, w: 0.42, h: 0.3, d: 0.36, color: PARCEL_COLORS[v % 4]! },
      { kind: 'parcel', along: -0.02, across: 0.1, w: 0.3, h: 0.2, d: 0.26, color: PARCEL_COLORS[(v + 1) % 4]! },
      { kind: 'parcel', along: 0.4, across: -0.05, w: 0.48, h: 0.36, d: 0.4, color: PARCEL_COLORS[(v + 2) % 4]! },
      { kind: 'parcel', along: 0.78, across: 0.12, w: 0.2, h: 0.14, d: 0.22, color: PARCEL_COLORS[(v + 3) % 4]! },
    ];
  const pr = PRODUCT_BY_SKU[p.sku];
  const color = SKU_COLORS[p.sku] ?? '#d6a96d';
  const big = pr?.style === 'drums' || pr?.style === 'wrapped' || pr?.style === 'machinery' ? 0.06 : 0;
  return [
    { kind: 'carton', along: -0.34, across: 0, w: 0.55 + big, h: 0.42 + big, d: 0.5, color },
    { kind: 'carton', along: 0.32, across: 0, w: 0.55 + big, h: 0.42 + big, d: 0.5, color },
  ];
}

/** The rotation that lays a box along a direction of travel (`yaw` about y, `pitch` up). */
function along(yaw: number, pitch: number): { rx: number; ry: number; rz: number } {
  // three applies the Euler XYZ as Rx·Ry·Rz: tip the box's x axis up by the pitch, then turn it to the heading
  return { rx: 0, ry: -yaw, rz: pitch };
}

export class ConveyorLayer {
  readonly group = new THREE.Group();
  private line = new THREE.Group();
  private key = '';
  private net: ConveyorNet | null = null;
  private booms = new Map<string, { mesh: THREE.Mesh; out: number; slot: number; x: number; shown: number; wallZ: number; dir: 1 | -1 }>();
  private rollers: THREE.InstancedMesh | null = null;
  private rollerSpecs: RollerSpec[] = [];
  /** How far each segment's rollers have turned (radians), and where each load on the line was last frame. */
  private phase = new Map<string, number>();
  private lastAt = new Map<string, { seg: string; at: number }>();
  private seenAt = new Map<string, { seg: string; at: number }>();
  private moved = new Map<string, number>();
  private items: Record<Piece['kind'], THREE.InstancedMesh>;
  /** The hub sorter's trays (null elsewhere): the loop they go round, how far round they have gone, and the sim time they were placed at. */
  private trays: THREE.InstancedMesh | null = null;
  private loop: ConveyorSegment | null = null;
  private trayAt = 0;
  private trayTime = -1;
  /** The layout the line was built for (the legs keep off its forklift routes and walkways). */
  private L: SiteLayout | null = null;
  private m = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private e = new THREE.Euler(0, 0, 0, 'XYZ');
  private v = new THREE.Vector3();
  private sc = new THREE.Vector3();
  private col = new THREE.Color();

  constructor() {
    this.group.name = 'conveyors';
    this.group.add(this.line);
    const unit = (kind: Piece['kind']) => {
      const im = new THREE.InstancedMesh(conveyorPieceGeometry(kind), vertexColorMaterial(), MAX_ITEMS);
      im.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(MAX_ITEMS * 3).fill(1), 3);
      im.castShadow = true;
      im.receiveShadow = true;
      im.frustumCulled = false;
      im.count = 0;
      this.group.add(im);
      return im;
    };
    this.items = { sack: unit('sack'), parcel: unit('parcel'), carton: unit('carton') };
  }

  /** Rebuild the line when the conveyors change (fitted, taken out, the layout under them). */
  sync(net: ConveyorNet | null, L: SiteLayout): void {
    const key = net?.key ?? '';
    if (key === this.key) return;
    this.key = key;
    this.net = net;
    this.dispose();
    if (net) this.build(net, L);
  }

  private dispose(): void {
    for (const o of meshesIn(this.line)) {
      o.geometry.dispose();
      for (const m of materialsOf(o)) if (!m.userData.shared) m.dispose();
      if ((o as THREE.InstancedMesh).isInstancedMesh) (o as THREE.InstancedMesh).dispose();
    }
    this.line.clear();
    this.booms.clear();
    this.rollers = null;
    this.rollerSpecs = [];
    this.phase.clear();
    this.lastAt.clear();
    this.trays = null;
    this.loop = null;
    this.trayTime = -1;
  }

  /** The rollers turned through `angle` on segment `seg`'s stretch, or a boom's at its reach. */
  private placeRoller(i: number, x: number, y: number, z: number, yaw: number, pitch: number, angle: number, scale = 1): void {
    // laid like the stretch (x along the travel, tipped up by its pitch), then turned about its axle (z): a load on top
    // moves the way the top of the roller does, forwards, so the turn is negative about +z
    this.e.set(0, -yaw, pitch - angle, 'XYZ');
    this.q.setFromEuler(this.e);
    this.v.set(x, y, z);
    this.sc.set(scale, scale, scale);
    this.m.compose(this.v, this.q, this.sc);
    this.rollers!.setMatrixAt(i, this.m);
  }

  private build(net: ConveyorNet, L: SiteLayout): void {
    const g = new GeoBuilder();
    const lamps = new GeoBuilder();
    const w = CONVEYOR.width;
    this.L = L;
    const loop = sorterLoop(L, net);
    for (const seg of Object.values(net.segments)) {
      if (loop && seg.id === ROOT) {
        // at the hub the run over the chutes is the loop sorter's: the line's rollers come down onto its trays
        const k = seg.pts.length - 2;
        const land = seg.pts[k]!;
        this.segment(g, { ...seg, pts: [...seg.pts.slice(0, k), { x: land.x - 0.05, y: land.y + 0.04, z: land.z }] });
      } else this.segment(g, seg);
    }
    // the hub's loop sorter: its centre track on legs, and the tilt trays that go round it (placed every frame)
    if (loop) {
      this.loop = loopSegment(loop.pts);
      this.sorterTrack(g, this.loop, L);
      const n = Math.floor(this.loop.length / TRAY.pitch);
      const trays = new THREE.InstancedMesh(trayGeometry(), vertexColorMaterial(), n);
      trays.castShadow = false;
      trays.receiveShadow = true;
      trays.frustumCulled = false;
      trays.name = 'sorter-trays';
      this.trays = trays;
      this.placeTrays(0);
      this.line.add(trays);
    }
    // the rollers of the line, then a boom's worth for each door (placed along its reach every frame)
    const specs = this.rollerSpecs;
    const rollers = new THREE.InstancedMesh(rollerGeometry(w - 0.1), steelMaterial(), specs.length + net.docks.length * BOOM_ROLLERS);
    rollers.castShadow = false;
    rollers.receiveShadow = true;
    rollers.name = 'conveyor-rollers';
    this.rollers = rollers;
    specs.forEach((r, i) => this.placeRoller(i, r.x, r.y, r.z, r.yaw, r.pitch, 0));
    for (let i = specs.length; i < rollers.count; i++) this.placeRoller(i, 0, -50, 0, 0, 0, 0, 0);
    rollers.instanceMatrix.needsUpdate = true;
    rollers.computeBoundingSphere();
    this.line.add(rollers);
    // the corners where a line turns or two lines meet: a plate under the join
    for (const seg of Object.values(net.segments)) {
      for (const p of seg.pts.slice(1, -1)) g.box(w + 0.12, BED_H * 1.6, w + 0.12, p.x, p.y - BED_H, p.z, FRAME);
      const end = seg.pts[seg.pts.length - 1]!;
      if (seg.next) g.box(w + 0.12, BED_H * 1.6, w + 0.12, end.x, end.y - BED_H, end.z, FRAME);
    }
    // at each door: the boom's fixed end, a scan arch over the flat run with a green light, the scanning station beside
    // the line where the dock checker works (its screen towards them), and the crew's mat
    for (const dockId of net.docks) {
      const seg = net.segments[net.feeder[dockId]!]!;
      const a = seg.pts[0]!;
      const b = seg.pts[1]!;
      const x = a.x;
      // the door's wall, and which way the trailer stands from it (+1 the south wall's yard, -1 the hub's north yard)
      const wallZ = dockWallZ(dockId);
      const dir = dockDir(dockId);
      g.box(w + 0.16, 0.22, Math.abs(wallZ - a.z) + 0.05, x, CONVEYOR.doorY - 0.14, (a.z + wallZ) / 2, FRAME);
      const archZ = (a.z + b.z) / 2;
      for (const s of [-1, 1]) g.block(0.09, 1.9, 0.12, x + s * (w / 2 + 0.16), FLOOR_Y, archZ, ARCH);
      g.box(w + 0.42, 0.16, 0.2, x, FLOOR_Y + 1.95, archZ, ARCH);
      lamps.box(w + 0.1, 0.05, 0.06, x, FLOOR_Y + 1.85, archZ - dir * 0.08, '#5fd38d');
      g.box(0.36, 0.26, 0.04, x + w / 2 + 0.22, FLOOR_Y + 1.5, archZ - dir * 0.08, '#1d222c');
      // the scanning station: a grey cabinet with a label printer, a hand scanner and a screen on a post
      const kx = x + 1.6;
      const kz = a.z - dir * 0.55;
      g.block(0.55, 1.0, 0.62, kx, FLOOR_Y, kz, '#c7ced9', { ao: 0.88 });
      g.box(0.6, 0.04, 0.68, kx, FLOOR_Y + 1.02, kz, '#e9edf5');
      g.block(0.26, 0.2, 0.3, kx - 0.08, FLOOR_Y + 1.04, kz + 0.14, '#3a414f');
      g.block(0.08, 0.14, 0.05, kx + 0.12, FLOOR_Y + 1.04, kz - 0.2, '#f2c230');
      g.block(0.05, 0.42, 0.05, kx + 0.2, FLOOR_Y + 1.04, kz - 0.04, '#7d879a');
      g.box(0.05, 0.4, 0.62, kx + 0.24, FLOOR_Y + 1.6, kz - 0.04, '#1d222c');
      lamps.box(0.02, 0.34, 0.56, kx + 0.27, FLOOR_Y + 1.6, kz - 0.04, '#9ec1ff');
      g.flat(1.0, 1.4, x + 2.6, FLOOR_Y + 0.025, a.z - dir * 0.5, '#f2c230');
      // the telescopic boom that reaches into the trailer (moved in and out every frame)
      // built one metre long reaching out of the door (into the trailer) and stretched to its reach
      // (its rollers are instanced along its reach: stretched with the boom they would turn into planks)
      const boom = new GeoBuilder();
      boom.box(w - 0.04, 0.16, 1, 0, -0.08, 0.5, FRAME);
      for (const s of [-1, 1]) boom.box(0.05, 0.08, 1, s * (w / 2 - 0.02), 0.02, 0.5, RAIL);
      const bm = mesh(boom.build());
      bm.position.set(x, CONVEYOR.doorY, wallZ + dir * 0.05);
      if (dir < 0) bm.rotation.y = Math.PI;
      bm.scale.z = 0.001;
      this.line.add(bm);
      this.booms.set(dockId, { mesh: bm, out: 0, slot: this.rollerSpecs.length + this.booms.size * BOOM_ROLLERS, x, shown: 0, wallZ, dir });
    }
    // a chute from the line over the sort lane down into each sort lane
    const root = net.segments.R!;
    for (const id of L.sortSlotIds) {
      const top = pointAt(root, net.chutes[id]!);
      const foot = chuteFoot(L, id);
      const side = Math.sign(foot.z - top.z);
      const from: Vec3 = { x: top.x, y: top.y - BED_H, z: top.z + side * (w / 2 + 0.02) };
      const dz = foot.z - from.z;
      const dy = foot.y - from.y;
      const len = Math.hypot(dz, dy);
      const tilt = Math.atan2(-dy, Math.abs(dz)) * side;
      const mid = { x: from.x, y: (from.y + foot.y) / 2, z: (from.z + foot.z) / 2 };
      g.box(0.62, 0.05, len, mid.x, mid.y, mid.z, '#aeb6c4', { rx: tilt });
      for (const s of [-1, 1]) g.box(0.04, 0.2, len, mid.x + s * 0.31, mid.y + 0.08, mid.z, '#7d879a', { rx: tilt });
    }
    this.line.add(mesh(g.build(), steelMaterial()));
    if (!lamps.empty) this.line.add(mesh(lamps.build(), glowingMaterial(), 'none'));
  }

  /** One segment of line: bed, rails and rollers along each stretch, and its supports. */
  private segment(g: GeoBuilder, seg: ConveyorSegment): void {
    const w = CONVEYOR.width;
    for (let i = 1; i < seg.pts.length; i++) {
      const a = seg.pts[i - 1]!;
      const b = seg.pts[i]!;
      const dx = b.x - a.x;
      const dy = b.y - a.y;
      const dz = b.z - a.z;
      const flat = Math.hypot(dx, dz);
      const len = Math.hypot(flat, dy);
      if (len < 0.05) continue;
      const yaw = Math.atan2(dz, dx);
      const pitch = Math.atan2(dy, flat);
      const rot = along(yaw, pitch);
      const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, z: (a.z + b.z) / 2 };
      // the bed (under the rollers) and the yellow side rails
      g.box(len, BED_H, w, mid.x, mid.y - BED_H, mid.z, BED, rot);
      const nx = -Math.sin(yaw);
      const nz = Math.cos(yaw);
      // (a touch shorter than the bed: their ends in the bed's end faces would flicker)
      for (const s of [-1, 1]) g.box(len - 0.03, 0.18, 0.05, mid.x + nx * s * (w / 2), mid.y - 0.05, mid.z + nz * s * (w / 2), RAIL, rot);
      // rollers across the bed (instanced, so they can turn: see update)
      const n = Math.max(1, Math.floor(len / ROLLER_PITCH));
      for (let k = 0; k < n; k++) {
        const t = (k + 0.5) / n;
        this.rollerSpecs.push({ seg: seg.id, x: a.x + dx * t, y: a.y + dy * t - ROLLER_R - 0.004, z: a.z + dz * t, yaw, pitch });
      }
      // supports: legs where the line is low, hangers to the roof where it runs overhead (at the hub, legs to the
      // floor wherever the floor below is clear: a frame that would stand in a forklift's or a walker's way is left out)
      const hub = !!this.L?.hub;
      const high = Math.min(a.y, b.y) - FLOOR_Y > 2.4;
      const step = hub && high ? LEG.step : 2.6;
      const m = Math.max(1, Math.round(len / step));
      for (let k = 0; k <= m; k++) {
        if ((k === 0 && i > 1) || (k === m && i < seg.pts.length - 1)) continue; // one support per corner
        const t = m ? k / m : 0.5;
        const px = a.x + dx * t;
        const py = a.y + dy * t - BED_H * 1.5;
        const pz = a.z + dz * t;
        // never on the boom's fixed end in the doorway
        if (seg.dock && Math.abs(pz - dockWallZ(seg.dock)) < 0.8) continue;
        if (py - FLOOR_Y < 2.2) {
          for (const s of [-1, 1]) g.block(0.06, py - FLOOR_Y, 0.06, px + nx * s * (w / 2 - 0.04), FLOOR_Y, pz + nz * s * (w / 2 - 0.04), FRAME);
          g.box(w, 0.05, 0.06, px, FLOOR_Y + 0.3, pz, FRAME, { ry: -yaw + Math.PI / 2 });
        } else if (hub) {
          this.legs(g, px, py, pz, yaw, w);
        } else {
          for (const s of [-1, 1]) g.block(0.035, ROOF_Y - py, 0.035, px + nx * s * (w / 2 + 0.05), py, pz + nz * s * (w / 2 + 0.05), HANGER);
          g.box(w + 0.18, 0.06, 0.08, px, py, pz, HANGER, { ry: -yaw + Math.PI / 2 });
        }
      }
    }
  }

  /**
   * A goalpost frame under an overhead run at the hub, `width` across: two square legs on foot plates either side,
   * a beam across under the bed and a knee brace from each leg up to it. Nothing is drawn (false) when either foot
   * would stand where a forklift drives or someone walks.
   */
  private legs(g: GeoBuilder, px: number, py: number, pz: number, yaw: number, width: number): boolean {
    const L = this.L;
    if (!L) return false;
    const nx = -Math.sin(yaw);
    const nz = Math.cos(yaw);
    const out = width / 2 + LEG.out;
    for (const s of [-1, 1]) if (!floorClear(L, px + nx * s * out, pz + nz * s * out, 0.12)) return false;
    // (the box's length turned across the line: three's Euler XYZ turns it by ry after tipping it by rz)
    const ry = -yaw + Math.PI / 2;
    const inner = width / 2 - 0.12;
    const rise = 0.45;
    const brace = Math.hypot(out - inner, rise);
    const tip = Math.atan2(rise, out - inner);
    for (const s of [-1, 1]) {
      const lx = px + nx * s * out;
      const lz = pz + nz * s * out;
      g.block(0.09, py - FLOOR_Y - 0.08, 0.09, lx, FLOOR_Y, lz, FRAME);
      // the foot plate a touch over the floor paint (in its plane it would flicker)
      g.block(0.24, 0.032, 0.24, lx, FLOOR_Y, lz, HANGER);
      const mid = (out + inner) / 2;
      g.box(brace, 0.045, 0.045, px + nx * s * mid, py - 0.1 - rise / 2, pz + nz * s * mid, FRAME, { ry, rz: s * tip });
    }
    g.box(width + 2 * LEG.out + 0.12, 0.1, 0.09, px, py - 0.05, pz, FRAME, { ry });
    return true;
  }

  /**
   * The loop sorter's centre track round its oval: a dark box section under the trays with a steel cap either side,
   * on goalpost legs. Along the run over the chutes the legs stand between the chutes, every second gap.
   */
  private sorterTrack(g: GeoBuilder, loop: ConveyorSegment, L: SiteLayout): void {
    const pts = loop.pts;
    for (let i = 1; i < pts.length; i++) {
      const a = pts[i - 1]!;
      const b = pts[i]!;
      const dx = b.x - a.x;
      const dy = b.y - a.y;
      const dz = b.z - a.z;
      const flat = Math.hypot(dx, dz);
      const len = Math.hypot(flat, dy);
      if (len < 0.02) continue;
      const yaw = Math.atan2(dz, dx);
      const rot = along(yaw, Math.atan2(dy, flat));
      const mid = { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2, z: (a.z + b.z) / 2 };
      // (a few centimetres longer than the stretch, so the round ends close up without gaps)
      g.box(len + 0.04, 0.22, 0.46, mid.x, mid.y - 0.2, mid.z, TRACK, rot);
      const nx = -Math.sin(yaw);
      const nz = Math.cos(yaw);
      for (const s of [-1, 1]) g.box(len + 0.04, 0.05, 0.05, mid.x + nx * s * 0.25, mid.y - 0.1, mid.z + nz * s * 0.25, RAIL, rot);
    }
    // legs: between the chutes along the run, and every few metres round the ends and along the return leg
    const run = pts[1]!;
    const lane = L.sort!.lanes[0]!;
    const bays = lane.bayXs;
    for (let k = 0; k + 1 < bays.length; k += 2) {
      const x = (bays[k]! + bays[k + 1]!) / 2;
      if (x < pts[0]!.x || x > run.x) continue;
      this.legs(g, x, run.y - 0.3, run.z, 0, 0.46);
    }
    let next = loop.cum[1]! + 1.6;
    while (next < loop.length - 0.8) {
      const p = pointAt(loop, next);
      this.legs(g, p.x, p.y - 0.3, p.z, p.yaw, 0.46);
      next += LEG.step;
    }
  }

  /** The trays round the loop, the first `at` metres from its start, the rest a pitch apart behind it. */
  private placeTrays(at: number): void {
    const trays = this.trays;
    const loop = this.loop;
    if (!trays || !loop) return;
    for (let i = 0; i < trays.count; i++) {
      const d = (((at + i * TRAY.pitch) % loop.length) + loop.length) % loop.length;
      const p = pointAt(loop, d);
      this.e.set(0, -p.yaw, p.pitch, 'XYZ');
      this.q.setFromEuler(this.e);
      this.v.set(p.x, p.y - 0.012, p.z);
      this.sc.set(1, 1, 1);
      this.m.compose(this.v, this.q, this.sc);
      trays.setMatrixAt(i, this.m);
    }
    trays.instanceMatrix.needsUpdate = true;
  }

  /** The sorter's trays move on with the sim's clock (the line's speed, held below half a pitch a frame), not when paused. */
  private moveTrays(s: GameState, alpha: number, calm: boolean): void {
    if (!this.trays) return;
    const now = s.time - TICK * (1 - alpha);
    const was = this.trayTime;
    this.trayTime = now;
    if (calm || was < 0) return;
    const step = Math.min(TRAY.maxStep, Math.max(0, now - was) * CONVEYOR.speed);
    if (step <= 0) return;
    this.trayAt = (this.trayAt + step) % (this.loop?.length ?? 1);
    this.placeTrays(this.trayAt);
  }

  /** Per frame: the booms reach into docked trailers, the loads on the line move along it, and its rollers turn under them. */
  update(s: GameState, alpha: number, dt: number, calm = false): void {
    const net = this.net;
    const counts = { sack: 0, parcel: 0, carton: 0 };
    // how far the loads on each segment moved since the last frame (a load that moved on to the next segment counts there next frame)
    const moved = this.moved;
    moved.clear();
    const seen = this.seenAt;
    seen.clear();
    if (net) {
      for (const p of Object.values(s.pallets)) {
        if (p.loc.kind !== 'conveyor') continue;
        const seg = net.segments[p.loc.seg];
        if (!seg) continue;
        const at = p.loc.ps + (p.loc.s - p.loc.ps) * alpha;
        const was = this.lastAt.get(p.id);
        if (was && was.seg === p.loc.seg && at > was.at) moved.set(p.loc.seg, Math.max(moved.get(p.loc.seg) ?? 0, at - was.at));
        seen.set(p.id, { seg: p.loc.seg, at });
        for (const piece of piecesOf(p)) {
          const im = this.items[piece.kind];
          const n = counts[piece.kind];
          if (n >= MAX_ITEMS) continue;
          // each piece rides where its own part of the belt is (round a corner they follow the line)
          const pos = pointAt(seg, at - piece.along);
          const cy = Math.cos(pos.yaw);
          const sy = Math.sin(pos.yaw);
          this.e.set(0, -pos.yaw, pos.pitch, 'XYZ');
          this.q.setFromEuler(this.e);
          this.v.set(pos.x - sy * piece.across, pos.y + 0.0, pos.z + cy * piece.across);
          this.sc.set(piece.w, piece.h, piece.d);
          this.m.compose(this.v, this.q, this.sc);
          im.setMatrixAt(n, this.m);
          im.setColorAt(n, this.col.set(piece.color));
          counts[piece.kind] = n + 1;
        }
      }
    }
    for (const kind of ['sack', 'parcel', 'carton'] as const) {
      const im = this.items[kind];
      im.count = counts[kind];
      im.instanceMatrix.needsUpdate = true;
      if (im.instanceColor) im.instanceColor.needsUpdate = true;
    }
    // keep this frame's positions for the next (the two maps swap, so nothing is allocated per frame)
    this.seenAt = this.lastAt;
    this.lastAt = seen;
    this.turnRollers(s, dt, calm);
    this.moveTrays(s, alpha, calm);
  }

  /** The rollers of each stretch that carried a load this frame turn by its motion; the booms slide and set out theirs. */
  private turnRollers(s: GameState, dt: number, calm: boolean): void {
    const rollers = this.rollers;
    if (!rollers || !this.net) return;
    let dirty = false;
    const turned = new Set<string>();
    if (!calm) {
      for (const [seg, d] of this.moved) {
        const step = rollerTurn(d);
        if (step <= 0) continue;
        this.phase.set(seg, ((this.phase.get(seg) ?? 0) + step) % (Math.PI * 2));
        turned.add(seg);
      }
    }
    if (turned.size) {
      this.rollerSpecs.forEach((r, i) => {
        if (turned.has(r.seg)) this.placeRoller(i, r.x, r.y, r.z, r.yaw, r.pitch, this.phase.get(r.seg)!);
      });
      dirty = true;
    }
    for (const [dockId, b] of this.booms) {
      const d = s.docks[dockId];
      const t = d?.truckId ? s.trucks[d.truckId] : undefined;
      const want = t && t.assignedDock === dockId && (t.status === 'unloading' || t.status === 'waiting') && t.direction === 'inbound' ? 1 : 0;
      b.out += (want - b.out) * (1 - Math.exp(-dt * 2.5));
      const reach = b.out * CONVEYOR.boom;
      b.mesh.scale.z = Math.max(0.001, reach);
      // its rollers along the reach, turning with the feeder (loads come off the boom onto it)
      const seg = this.net.feeder[dockId];
      const spin = seg && turned.has(seg);
      const shown = Math.min(BOOM_ROLLERS, Math.floor(reach / ROLLER_PITCH));
      if (shown === b.shown && !spin) continue;
      const angle = seg ? (this.phase.get(seg) ?? 0) : 0;
      for (let k = 0; k < BOOM_ROLLERS; k++) {
        const z = b.wallZ + b.dir * (0.05 + (k + 0.5) * ROLLER_PITCH);
        // loads travel off the boom towards the door: the stretch runs into the building
        if (k < shown) this.placeRoller(b.slot + k, b.x, CONVEYOR.doorY + 0.02 - ROLLER_R + 0.006, z, (-b.dir * Math.PI) / 2, 0, angle);
        else this.placeRoller(b.slot + k, 0, -50, 0, 0, 0, 0, 0);
      }
      b.shown = shown;
      dirty = true;
    }
    if (dirty) rollers.instanceMatrix.needsUpdate = true;
  }
}
