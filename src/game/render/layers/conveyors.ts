/**
 * The inbound conveyors (layout/conveyors.ts): roller lines from the dock doors up over the aisles to the sorting
 * area, after the parcel hub in the brief's photo (silver rollers between blue side frames, a scanning station with
 * its screen beside the line), with the boom that reaches into a docked trailer, a scan arch inside each door, hangers to the roof for the
 * overhead runs, legs for the low ones, and a chute down to each sort lane. The cages and pallets on the line are
 * drawn as what they are made of, moving along it: grey post sacks, brown parcels, or cartons in the product's
 * colour. The line is rebuilt when a conveyor is fitted or taken out; the loads are instanced and placed every frame.
 */
import * as THREE from 'three';
import type { GameState, Pallet } from '../../../types/game';
import { PRODUCT_BY_SKU, SKU_COLORS, freightOf } from '../../../data/products';
import { CONVEYOR, ROOF_Y, chuteFoot, pointAt, type ConveyorNet, type ConveyorSegment, type Vec3 } from '../../layout/conveyors';
import { DOCK_WALL_Z, FLOOR_Y, type SiteLayout } from '../../layout/siteLayout';
import { GeoBuilder, materialsOf, mesh, meshesIn, vertexColorMaterial } from '../geo';
import { glowingMaterial } from '../nightLights';

const FRAME = '#5b6577';
const RAIL = '#2f5fe4';
const ROLLER = '#c7ced9';
const BED = '#3b4252';
const HANGER = '#8a94a6';

/** Half the height of the roller bed; the loads sit on its top. */
const BED_H = 0.12;

const MAX_ITEMS = 360;

/** The sub-items a consignment is drawn as, along the belt: offsets (m), sizes and which mesh. */
interface Piece {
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
function piecesOf(p: Pallet): Piece[] {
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
  const big = pr?.style === 'drums' || pr?.style === 'wrapped' ? 0.06 : 0;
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
  private booms = new Map<string, { mesh: THREE.Mesh; out: number }>();
  private items: Record<Piece['kind'], THREE.InstancedMesh>;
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
      const b = new GeoBuilder();
      if (kind === 'sack') {
        b.rbox(1, 1, 1, 0.38, 0, 0.5, 0, '#ffffff');
      } else {
        b.box(1, 1, 1, 0, 0.5, 0, '#ffffff', { top: 1.06 });
        // a strip of tape or an address label on the top
        b.box(1.002, 0.06, 0.22, 0, 0.98, 0, kind === 'parcel' ? '#d9d0c4' : '#e8e2d6');
      }
      const im = new THREE.InstancedMesh(b.build(), vertexColorMaterial(), MAX_ITEMS);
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
    }
    this.line.clear();
    this.booms.clear();
  }

  private build(net: ConveyorNet, L: SiteLayout): void {
    const g = new GeoBuilder();
    const lamps = new GeoBuilder();
    const w = CONVEYOR.width;
    for (const seg of Object.values(net.segments)) this.segment(g, seg);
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
      g.box(w + 0.16, 0.22, DOCK_WALL_Z - a.z + 0.05, x, CONVEYOR.doorY - 0.14, (a.z + DOCK_WALL_Z) / 2, FRAME);
      const archZ = (a.z + b.z) / 2;
      for (const s of [-1, 1]) g.block(0.09, 1.9, 0.12, x + s * (w / 2 + 0.16), FLOOR_Y, archZ, '#2d3a5c');
      g.box(w + 0.42, 0.16, 0.2, x, FLOOR_Y + 1.95, archZ, '#2d3a5c');
      lamps.box(w + 0.1, 0.05, 0.06, x, FLOOR_Y + 1.85, archZ - 0.08, '#5fd38d');
      g.box(0.36, 0.26, 0.04, x + w / 2 + 0.22, FLOOR_Y + 1.5, archZ - 0.08, '#1d222c');
      // the scanning station: a grey cabinet with a label printer, a hand scanner and a screen on a post
      const kx = x + 1.6;
      const kz = a.z - 0.55;
      g.block(0.55, 1.0, 0.62, kx, FLOOR_Y, kz, '#c7ced9', { ao: 0.88 });
      g.box(0.6, 0.04, 0.68, kx, FLOOR_Y + 1.02, kz, '#e9edf5');
      g.block(0.26, 0.2, 0.3, kx - 0.08, FLOOR_Y + 1.04, kz + 0.14, '#3a414f');
      g.block(0.08, 0.14, 0.05, kx + 0.12, FLOOR_Y + 1.04, kz - 0.2, '#f2c230');
      g.block(0.05, 0.42, 0.05, kx + 0.2, FLOOR_Y + 1.04, kz - 0.04, '#7d879a');
      g.box(0.05, 0.4, 0.62, kx + 0.24, FLOOR_Y + 1.6, kz - 0.04, '#1d222c');
      lamps.box(0.02, 0.34, 0.56, kx + 0.27, FLOOR_Y + 1.6, kz - 0.04, '#9ec1ff');
      g.flat(1.0, 1.4, x + 2.6, FLOOR_Y + 0.025, a.z - 0.5, '#f2c230');
      // the telescopic boom that reaches into the trailer (moved in and out every frame)
      // built one metre long reaching south (into the trailer) and stretched to its reach
      const boom = new GeoBuilder();
      boom.box(w - 0.04, 0.16, 1, 0, -0.08, 0.5, FRAME);
      for (let k = 0; k < 6; k++) boom.box(w - 0.12, 0.04, 0.05, 0, 0.02, 0.08 + k * 0.16, ROLLER);
      for (const s of [-1, 1]) boom.box(0.05, 0.08, 1, s * (w / 2 - 0.02), 0.02, 0.5, RAIL);
      const bm = mesh(boom.build());
      bm.position.set(x, CONVEYOR.doorY, DOCK_WALL_Z + 0.05);
      bm.scale.z = 0.001;
      this.line.add(bm);
      this.booms.set(dockId, { mesh: bm, out: 0 });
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
    this.line.add(mesh(g.build()));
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
      // rollers across the bed
      const n = Math.max(1, Math.floor(len / 0.32));
      for (let k = 0; k < n; k++) {
        const t = (k + 0.5) / n;
        g.box(0.06, 0.05, w - 0.1, a.x + dx * t, a.y + dy * t - 0.03, a.z + dz * t, ROLLER, rot);
      }
      // supports: legs where the line is low, hangers to the roof where it runs overhead
      const step = 2.6;
      const m = Math.max(1, Math.round(len / step));
      for (let k = 0; k <= m; k++) {
        if ((k === 0 && i > 1) || (k === m && i < seg.pts.length - 1)) continue; // one support per corner
        const t = m ? k / m : 0.5;
        const px = a.x + dx * t;
        const py = a.y + dy * t - BED_H * 1.5;
        const pz = a.z + dz * t;
        // never on the boom's fixed end in the doorway
        if (Math.abs(pz - DOCK_WALL_Z) < 0.8) continue;
        if (py - FLOOR_Y < 2.2) {
          for (const s of [-1, 1]) g.block(0.06, py - FLOOR_Y, 0.06, px + nx * s * (w / 2 - 0.04), FLOOR_Y, pz + nz * s * (w / 2 - 0.04), FRAME);
          g.box(w, 0.05, 0.06, px, FLOOR_Y + 0.3, pz, FRAME, { ry: -yaw + Math.PI / 2 });
        } else {
          for (const s of [-1, 1]) g.block(0.035, ROOF_Y - py, 0.035, px + nx * s * (w / 2 + 0.05), py, pz + nz * s * (w / 2 + 0.05), HANGER);
          g.box(w + 0.18, 0.06, 0.08, px, py, pz, HANGER, { ry: -yaw + Math.PI / 2 });
        }
      }
    }
  }

  /** Per frame: the booms reach into docked trailers, and the loads on the line move along it. */
  update(s: GameState, alpha: number, dt: number): void {
    const net = this.net;
    for (const [dockId, b] of this.booms) {
      const d = s.docks[dockId];
      const t = d?.truckId ? s.trucks[d.truckId] : undefined;
      const want = t && t.assignedDock === dockId && (t.status === 'unloading' || t.status === 'waiting') && t.direction === 'inbound' ? 1 : 0;
      b.out += (want - b.out) * (1 - Math.exp(-dt * 2.5));
      b.mesh.scale.z = Math.max(0.001, b.out * CONVEYOR.boom);
    }
    const counts = { sack: 0, parcel: 0, carton: 0 };
    if (net) {
      for (const p of Object.values(s.pallets)) {
        if (p.loc.kind !== 'conveyor') continue;
        const seg = net.segments[p.loc.seg];
        if (!seg) continue;
        const at = p.loc.ps + (p.loc.s - p.loc.ps) * alpha;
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
  }
}
