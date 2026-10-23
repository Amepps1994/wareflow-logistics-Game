/**
 * The parcel hub's chute bank as it works (render only; the simulation is untouched):
 *
 *  - a roll cage under every chute: an empty one stands where no consignment is (the sorter wheels a fresh cage in
 *    as the full one goes), so the bank always has its row of cages, as in a real hub;
 *  - what drops off the sorter slides down its chute into the cage: the parcels, sacks or cartons it is made of go
 *    down one after another, and the cage is drawn with its load once they are in;
 *  - a put-to-light display over each chute, its number on a black board and a lamp on top: amber while a cage there
 *    waits to be scanned, green once it is scanned and waits for the sorter's train, red for a damaged one going to
 *    the repack bench, dark while the cage is empty;
 *  - the empty cage park by the bank: lines of nested empty cages in a painted bay, where the fresh ones come from.
 *
 * Nothing here stands where a forklift drives or someone walks (floorClear.ts).
 */
import * as THREE from 'three';
import type { GameState } from '../../../types/game';
import { CONVEYOR, ROOT, chuteFoot, pointAt, type ConveyorNet, type Vec3 } from '../../layout/conveyors';
import { FLOOR_Y, type SiteLayout } from '../../layout/siteLayout';
import { TICK } from '../../config/balance';
import { GeoBuilder, materialsOf, mesh, meshesIn, vertexColorMaterial } from '../geo';
import { P } from '../palette';
import { litMaterial } from '../nightLights';
import { conveyorPieceGeometry, emptyCageGeometry, nestedCagesGeometry } from '../models/cargo';
import { chuteNumbers, floorText } from '../textures';
import { floorClear } from '../floorClear';
import { piecesOf, type Piece } from './conveyors';

/** Sim seconds a consignment takes to slide down its chute into the cage, and the gap between its pieces. */
export const SLIDE = { pieces: 0.55, gap: 0.16, end: 1.0 };
/** The display lamp's colours: waiting to be scanned, scanned and waiting for the train, damaged, empty. */
const LAMP = { arrived: '#ffb02e', scanned: '#3ddc84', damaged: '#ff5a4f', empty: '#2a3038' };
/** The empty cage park: nested lines of cages, how many in a line, and how many lines it may hold. */
const PARK = { perLine: 6, pitch: 0.24, lineGap: 1.3, lines: 10 };
const MAX_PIECES = 64;

interface Drop {
  slot: string;
  at: number;
  pieces: Piece[];
}

export class HubLayer {
  readonly group = new THREE.Group();
  /** Consignments the pallet layer leaves out while they slide down into their cage. */
  readonly hidden = new Set<string>();
  private dressing = new THREE.Group();
  private key = '';
  private L: SiteLayout | null = null;
  private net: ConveyorNet | null = null;
  private cages: THREE.InstancedMesh;
  private lamps: THREE.InstancedMesh | null = null;
  private pieces: Record<Piece['kind'], THREE.InstancedMesh>;
  private drops = new Map<string, Drop>();
  /** The consignments on the line last frame (one that is in a chute's slot this frame has just dropped). */
  private onLine = new Set<string>();
  private nextOnLine = new Set<string>();
  private m = new THREE.Matrix4();
  private q = new THREE.Quaternion();
  private e = new THREE.Euler(0, 0, 0, 'XYZ');
  private v = new THREE.Vector3();
  private sc = new THREE.Vector3();
  private col = new THREE.Color();

  constructor() {
    this.group.name = 'hub';
    this.group.add(this.dressing);
    this.cages = new THREE.InstancedMesh(emptyCageGeometry(), vertexColorMaterial(), 24);
    this.cages.name = 'chute-cages';
    this.cages.castShadow = true;
    this.cages.receiveShadow = true;
    this.cages.frustumCulled = false;
    this.cages.count = 0;
    this.group.add(this.cages);
    const unit = (kind: Piece['kind']) => {
      const im = new THREE.InstancedMesh(conveyorPieceGeometry(kind), vertexColorMaterial(), MAX_PIECES);
      im.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(MAX_PIECES * 3).fill(1), 3);
      im.frustumCulled = false;
      im.castShadow = false;
      im.count = 0;
      this.group.add(im);
      return im;
    };
    this.pieces = { sack: unit('sack'), parcel: unit('parcel'), carton: unit('carton') };
  }

  /** Rebuild the bank's dressing when the layout or the line changes; nothing at the classic building. */
  sync(L: SiteLayout, net: ConveyorNet | null): void {
    const key = L.hub && net && L.sort ? `${L.signature}|${net.key}` : '';
    if (key === this.key) return;
    this.key = key;
    this.dispose();
    this.L = key ? L : null;
    this.net = key ? net : null;
    if (key) this.build(L, net!);
  }

  private dispose(): void {
    for (const o of meshesIn(this.dressing)) {
      o.geometry.dispose();
      for (const m of materialsOf(o)) if (!m.userData.shared) m.dispose();
      if ((o as THREE.InstancedMesh).isInstancedMesh) (o as THREE.InstancedMesh).dispose();
    }
    this.dressing.clear();
    this.lamps = null;
    this.drops.clear();
    this.hidden.clear();
    this.onLine.clear();
    this.cages.count = 0;
  }

  /** The point over a chute's slot where it leaves the sorter, and its foot over the cage. */
  private chute(id: string): { top: Vec3; foot: Vec3 } | null {
    const net = this.net;
    const L = this.L;
    if (!net || !L) return null;
    const root = net.segments[ROOT];
    const at = net.chutes[id];
    if (!root || at === undefined) return null;
    const p = pointAt(root, at);
    const foot = chuteFoot(L, id);
    const side = Math.sign(foot.z - p.z) || 1;
    return { top: { x: p.x, y: p.y + 0.02, z: p.z + side * (CONVEYOR.width / 2 + 0.05) }, foot };
  }

  private build(L: SiteLayout, net: ConveyorNet): void {
    void net;
    const g = new GeoBuilder();
    const ids = L.sortSlotIds;
    const n = ids.length;
    // the put-to-light displays: a black board over each chute's mouth on a bracket, facing the sorters
    const boards = new THREE.BufferGeometry();
    const pos: number[] = [];
    const uv: number[] = [];
    const idx: number[] = [];
    const lampAt: Vec3[] = [];
    ids.forEach((id, k) => {
      const c = this.chute(id);
      if (!c) return;
      const { foot } = c;
      const bx = foot.x;
      const by = foot.y + 0.42;
      const bz = foot.z + 0.12;
      // the bracket up from the chute's end, the board, its frame, and the chute's lip over the cage
      g.box(0.04, 0.42, 0.04, bx - 0.24, foot.y + 0.2, foot.z, '#7d879a');
      g.box(0.5, 0.26, 0.06, bx, by, bz - 0.04, '#1d222c');
      g.box(0.18, 0.03, 0.1, bx, by + 0.145, bz - 0.04, '#2b2f3a');
      g.box(0.62, 0.05, 0.12, foot.x, foot.y - 0.02, foot.z - 0.02, '#8e98a8', { rx: -0.5 });
      // the number on the board's face towards the sorters (+z), a slice of the shared strip
      const x0 = bx - 0.21;
      const x1 = bx + 0.21;
      const y0 = by - 0.11;
      const y1 = by + 0.11;
      const z = bz - 0.006;
      const base = pos.length / 3;
      pos.push(x0, y0, z, x1, y0, z, x1, y1, z, x0, y1, z);
      const u0 = k / n;
      const u1 = (k + 1) / n;
      uv.push(u0, 0, u1, 0, u1, 1, u0, 1);
      idx.push(base, base + 1, base + 2, base, base + 2, base + 3);
      lampAt.push({ x: bx, y: by + 0.185, z: bz - 0.04 });
    });
    boards.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
    boards.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
    boards.setIndex(idx);
    boards.computeVertexNormals();
    const numbers = new THREE.Mesh(boards, new THREE.MeshBasicMaterial({ map: chuteNumbers(n) }));
    numbers.name = 'chute-numbers';
    this.dressing.add(numbers);
    // the lamps: one instance each, coloured every frame
    const lamps = new THREE.InstancedMesh(new THREE.BoxGeometry(0.14, 0.07, 0.09), new THREE.MeshBasicMaterial({ color: '#ffffff' }), lampAt.length);
    lamps.instanceColor = new THREE.InstancedBufferAttribute(new Float32Array(lampAt.length * 3).fill(0.2), 3);
    lampAt.forEach((p, i) => {
      this.m.makeTranslation(p.x, p.y, p.z);
      lamps.setMatrixAt(i, this.m);
    });
    lamps.instanceMatrix.needsUpdate = true;
    lamps.name = 'chute-lamps';
    this.lamps = lamps;
    this.dressing.add(lamps);
    // the cage park and the waste corner, their steel and paint merged with the bank's (one draw each)
    const paint = new GeoBuilder();
    this.buildPark(L, paint);
    this.buildWaste(L, g, paint);
    this.dressing.add(mesh(g.build()));
    if (!paint.empty) this.dressing.add(mesh(paint.build(), undefined, 'receive'));
  }

  /**
   * The waste corner every warehouse has, by the east wall north of the break area: a cardboard baler with its bales
   * stacked beside it, a recycling cage of shrink wrap and two wheelie bins, in a painted bay, where the floor is clear.
   */
  private buildWaste(L: SiteLayout, g: GeoBuilder, paint: GeoBuilder): void {
    const x = L.building.x1 - 4.2;
    const z = -38.5;
    const ok = [-1.9, 1.9].every((dx) => [-1.6, 1.6].every((dz) => floorClear(L, x + dx, z + dz, 0.2)));
    if (!ok) return;
    // the baler: a tall steel body with its loading door, the control box and the hydraulic tank on top
    g.block(1.5, 2.5, 1.2, x - 0.9, FLOOR_Y, z - 0.6, '#3a6fd8', { ao: 0.85 });
    g.box(1.2, 0.9, 0.04, x - 0.9, FLOOR_Y + 1.05, z - 0.6 + 0.62, '#2b2f3a');
    g.box(0.3, 0.4, 0.15, x - 0.2, FLOOR_Y + 1.5, z - 0.6 + 0.62, '#e9edf5');
    g.box(0.06, 0.06, 0.04, x - 0.2, FLOOR_Y + 1.6, z - 0.6 + 0.7, '#e14b3f');
    g.block(0.9, 0.35, 0.6, x - 0.9, FLOOR_Y + 2.5, z - 0.8, '#2b2f3a');
    g.box(1.56, 0.08, 1.26, x - 0.9, FLOOR_Y + 0.6, z - 0.6, P.hazard);
    // the bales of cardboard it has made, strapped, on a pallet
    for (let k = 0; k < 3; k++) {
      g.block(1.0, 0.56, 0.75, x + 0.75, FLOOR_Y + 0.14 + k * 0.57, z - 0.7, k % 2 ? '#c99c66' : '#b88a55', { ao: 0.9 });
      for (const sx of [-0.3, 0.3]) g.block(0.03, 0.57, 0.77, x + 0.75 + sx, FLOOR_Y + 0.14 + k * 0.57, z - 0.7, '#5f6a80');
    }
    g.block(1.2, 0.14, 1.0, x + 0.75, FLOOR_Y, z - 0.7, '#a0784a');
    // a recycling cage of shrink wrap, and two wheelie bins
    g.block(0.95, 0.06, 0.8, x - 0.9, FLOOR_Y, z + 0.95, '#9aa3b5');
    for (const sx of [-0.45, 0.45]) for (const sz of [-0.37, 0.37]) g.block(0.04, 1.3, 0.04, x - 0.9 + sx, FLOOR_Y, z + 0.95 + sz, '#b9c1d0');
    g.rbox(0.82, 0.95, 0.68, 0.12, x - 0.9, FLOOR_Y + 0.06 + 0.475, z + 0.95, '#eef2f8');
    for (const [bx, c] of [
      [x + 0.45, '#1f9d62'],
      [x + 1.25, '#2b2f3a'],
    ] as const) {
      g.block(0.6, 1.05, 0.7, bx, FLOOR_Y + 0.05, z + 0.95, c, { ao: 0.85 });
      g.box(0.64, 0.05, 0.74, bx, FLOOR_Y + 1.12, z + 0.95, c);
      for (const sx of [-0.22, 0.22]) g.cyl(0.05, 0.05, 0.04, 8, bx + sx, FLOOR_Y + 0.05, z + 1.2, '#1d222c', { rz: Math.PI / 2 });
    }
    paint.outline(x - 1.8, z - 1.45, x + 1.8, z + 1.55, 0.08, FLOOR_Y + 0.021, '#f2c230');
  }

  /**
   * The empty cage park: lines of nested cages east of the bank (past the repack bench), each line where the floor
   * under it is clear of every forklift route and walkway, with a painted bay round them and its name on the floor.
   */
  private buildPark(L: SiteLayout, paint: GeoBuilder): void {
    const sort = L.sort!;
    const lane = sort.lanes[0]!;
    const repackX = L.repackSlotIds.length ? Math.max(...L.repackSlotIds.map((id) => L.slots[id]!.x)) : lane.bayXs[lane.bayXs.length - 1]!;
    const depth = 0.86 + PARK.pitch * (PARK.perLine - 1);
    const zBack = sort.laneZ - 0.4;
    const zFront = zBack + depth;
    const spots: number[] = [];
    for (let x = repackX + 3.2; spots.length < PARK.lines && x < L.building.x1 - 3; x += PARK.lineGap) {
      const ok = [zBack - 0.1, (zBack + zFront) / 2, zFront + 0.1].every((z) => [x - 0.6, x + 0.6].every((xx) => floorClear(L, xx, z, 0.2)));
      if (ok) spots.push(x);
      else if (spots.length) break;
    }
    if (spots.length < 2) return;
    const lineGeo = nestedCagesGeometry(PARK.perLine, PARK.pitch);
    const lines = new THREE.InstancedMesh(lineGeo, vertexColorMaterial(), spots.length);
    spots.forEach((x, i) => {
      this.m.makeTranslation(x, FLOOR_Y, zBack + 0.43);
      lines.setMatrixAt(i, this.m);
    });
    lines.instanceMatrix.needsUpdate = true;
    lines.castShadow = true;
    lines.receiveShadow = true;
    lines.name = 'cage-park';
    this.dressing.add(lines);
    // the bay painted round them in yellow, and its name in front
    const px0 = spots[0]! - 0.85;
    const px1 = spots[spots.length - 1]! + 0.85;
    paint.outline(px0, zBack - 0.25, px1, zFront + 0.25, 0.08, FLOOR_Y + 0.021, '#f2c230');
    const word = new THREE.Mesh(new THREE.PlaneGeometry(3.2, 0.8), litMaterial({ map: floorText('EMPTY CAGES', '#c9a01c'), transparent: true, depthWrite: false }));
    word.rotation.x = -Math.PI / 2;
    word.position.set((px0 + px1) / 2, FLOOR_Y + 0.03, zFront + 0.75);
    this.dressing.add(word);
  }

  /**
   * Per frame: the empty cages under free chutes, what is sliding down the chutes, and the display lamps. `alpha` is
   * how far the sim is into its next tick (the slides run on its clock: a pause holds them).
   */
  update(s: GameState, alpha: number, calm: boolean): void {
    const L = this.L;
    if (!L) {
      this.cages.count = 0;
      this.cages.visible = false;
      for (const im of Object.values(this.pieces)) {
        im.count = 0;
        im.visible = false;
      }
      return;
    }
    const now = s.time - TICK * (1 - alpha);
    // what dropped since the last frame: on the line then, in a chute's slot now
    const ids = L.sortSlotIds;
    for (const id of ids) {
      const pid = s.slots[id]?.palletId;
      if (pid && this.onLine.has(pid) && !this.drops.has(pid) && !calm) {
        const p = s.pallets[pid];
        if (p) this.drops.set(pid, { slot: id, at: now, pieces: piecesOf(p) });
      }
    }
    this.nextOnLine.clear();
    for (const p of Object.values(s.pallets)) if (p.loc.kind === 'conveyor') this.nextOnLine.add(p.id);
    [this.onLine, this.nextOnLine] = [this.nextOnLine, this.onLine];
    // a slide ends when its pieces are in (or the consignment has gone: a save loaded, a sorter quick off the mark)
    this.hidden.clear();
    for (const [pid, d] of this.drops) {
      const p = s.pallets[pid];
      const still = p?.loc.kind === 'slot' && p.loc.slotId === d.slot;
      if (!still || now - d.at > SLIDE.end || now < d.at) this.drops.delete(pid);
      else this.hidden.add(pid);
    }
    // empty cages under the chutes with nothing in their slot (or something still sliding into it), and the lamps
    let cages = 0;
    ids.forEach((id, k) => {
      const def = L.slots[id]!;
      const pid = s.slots[id]?.palletId;
      const p = pid ? s.pallets[pid] : undefined;
      if (!p || this.hidden.has(p.id)) {
        this.e.set(0, -(def.heading + Math.PI / 2), 0, 'YXZ');
        this.q.setFromEuler(this.e);
        this.v.set(def.x, def.y, def.z);
        this.sc.set(1, 1, 1);
        this.m.compose(this.v, this.q, this.sc);
        this.cages.setMatrixAt(cages++, this.m);
      }
      if (this.lamps && k < this.lamps.count) {
        const c = !p || this.hidden.has(p.id) ? LAMP.empty : p.damaged && p.sorted ? LAMP.damaged : p.sorted ? LAMP.scanned : LAMP.arrived;
        this.lamps.setColorAt(k, this.col.set(c));
      }
    });
    this.cages.count = cages;
    this.cages.visible = cages > 0;
    this.cages.instanceMatrix.needsUpdate = true;
    if (this.lamps?.instanceColor) this.lamps.instanceColor.needsUpdate = true;
    this.placeSlides(now);
  }

  /** The pieces of each sliding consignment: down the chute one after another, then a short drop into the cage. */
  private placeSlides(now: number): void {
    const counts = { sack: 0, parcel: 0, carton: 0 };
    for (const d of this.drops.values()) {
      const c = this.chute(d.slot);
      const def = this.L?.slots[d.slot];
      if (!c || !def) continue;
      const { top, foot } = c;
      const dz = foot.z - top.z;
      const dy = foot.y - top.y;
      const pitch = Math.atan2(dy, Math.abs(dz));
      const yaw = Math.atan2(dz, 0);
      d.pieces.forEach((piece, k) => {
        const t = (now - d.at - k * SLIDE.gap) / SLIDE.pieces;
        if (t < 0 || t > 1.25) return;
        const im = this.pieces[piece.kind];
        const n = counts[piece.kind];
        if (n >= MAX_PIECES) return;
        const x = top.x + piece.across * 0.6;
        let y: number;
        let z: number;
        let pt = pitch;
        if (t <= 1) {
          // down the chute, a little quicker towards the foot
          const u = t * t * 0.4 + t * 0.6;
          y = top.y + dy * u;
          z = top.z + dz * u;
        } else {
          // off the lip and down into the cage
          const f = (t - 1) / 0.25;
          y = foot.y + (def.y + 0.35 - foot.y) * f * f;
          z = foot.z + 0.25 * f;
          pt = pitch * (1 - f);
        }
        this.e.set(0, -yaw, pt, 'XYZ');
        this.q.setFromEuler(this.e);
        this.v.set(x, y, z);
        this.sc.set(piece.w, piece.h, piece.d);
        this.m.compose(this.v, this.q, this.sc);
        im.setMatrixAt(n, this.m);
        im.setColorAt(n, this.col.set(piece.color));
        counts[piece.kind] = n + 1;
      });
    }
    for (const kind of ['sack', 'parcel', 'carton'] as const) {
      const im = this.pieces[kind];
      im.count = counts[kind];
      // (nothing sliding: nothing drawn, not even an empty call)
      im.visible = im.count > 0;
      if (!im.visible) continue;
      im.instanceMatrix.needsUpdate = true;
      if (im.instanceColor) im.instanceColor.needsUpdate = true;
    }
  }
}
