/**
 * Procedural truck and forklift models.
 *
 * Trucks are built facing +x with the origin on the front axle (ground level).
 * Semi trailers have their origin on the kingpin. Forklifts are built facing
 * +x around their centre; the fork carriage is a separate mesh so it can lift.
 */
import * as THREE from 'three';
import type { TruckKind } from '../../../types/game';
import { TRUCK_SPECS } from '../../config/vehicles';
import { GeoBuilder } from '../geo';
import { P, shade } from '../palette';

const WHEEL_R = 0.5;

/**
 * Details stand off the surfaces they sit on by at least this much. Two faces in one plane fight over every
 * pixel (tests/coplanar.test.ts), so every lamp, line, plate and rail here has a plane of its own.
 */
const OFF = 0.012;

/**
 * A wheel of a vehicle: where its hub sits in the vehicle's frame (x along the vehicle, z across it, the axle
 * along z), its radius and width, and whether it turns with the steering. The wheels are not part of the body
 * geometry: the vehicle layer draws them from one instanced mesh per size, rolled by the distance travelled and
 * steered by the way the vehicle is turning (render/layers/vehicles.ts, render/wheelMotion.ts).
 */
export interface WheelSpec {
  x: number;
  z: number;
  r: number;
  w: number;
  steer: boolean;
}

/** A wheel's geometry at the origin, its axle along z: the tyre, a steel rim a touch proud of its sidewall and a hub cap proud of that. */
const wheelCache = new Map<string, THREE.BufferGeometry>();
export function wheelGeometry(r: number, w: number): THREE.BufferGeometry {
  const key = `${r}:${w}`;
  const hit = wheelCache.get(key);
  if (hit) return hit;
  const b = new GeoBuilder();
  b.cyl(r, r, w, 16, 0, 0, 0, P.tyre, { rx: Math.PI / 2 });
  b.cyl(r * 0.62, r * 0.62, w + OFF, 12, 0, 0, 0, P.rim, { rx: Math.PI / 2 });
  b.cyl(r * 0.3, r * 0.3, w + OFF * 2, 10, 0, 0, 0, P.hub, { rx: Math.PI / 2 });
  // a tread block on the tyre, so the roll shows
  b.box(r * 0.5, 0.03, w * 0.6, 0, r - 0.008, 0, shade(P.tyre, 1.35));
  const g = b.build();
  wheelCache.set(key, g);
  return g;
}

/** The pair of wheels on an axle at x: single or dual tyres, `steer` for a steered axle. */
function axle(into: WheelSpec[], x: number, track: number, r = WHEEL_R, dual = false, steer = false): void {
  const w = dual ? 0.5 : 0.36;
  for (const side of [-1, 1]) into.push({ x, z: side * track, r, w, steer });
}

/** A mudflap hanging behind a wheel (the wheel's centre is at x). */
function mudflap(b: GeoBuilder, x: number, track: number, r: number, wide: number) {
  for (const s of [-1, 1]) b.box(0.02, r * 1.0, wide, x - r - 0.12, r * 0.55, s * track, P.truckDark);
}

/**
 * Cab shared by all kinds; `x0` is the front bumper, the cab spans back to x1. A cab-over: the big windscreen,
 * raked back a little in a black surround with its wipers, the marker lights along the roof edge and a sun visor; the
 * door with its window, outline, handle and steps on each side, a charcoal skirt along the foot and a dark well over the
 * front wheel, the main and kerb mirrors out on their arms; the charcoal grille with its slats and badge over a black
 * bumper with the number plate, the headlamp clusters in its corners, indicators and fog lights. `tall` cabs (artics)
 * get the roof fairing, a sun visor and side deflectors. (Graphics 2.0: the 1.14 cab read as a toy at the dock.)
 */
function cab(b: GeoBuilder, x0: number, x1: number, width: number, h0: number, h1: number, color: string, tall: boolean, badge: string, wheelR: number) {
  const len = x0 - x1;
  const cx = (x0 + x1) / 2;
  const hw = width / 2;
  const ch = h1 - h0;
  const seam = shade(color, 0.72);
  b.rbox(len, ch, width, 0.28, cx, (h0 + h1) / 2, 0, color, { ao: 0.86 });
  // the big windscreen of a cab-over (its top leans back) in a black surround, with its wipers parked along the
  // bottom; the marker lights along the roof edge; a sun visor over it
  const wsY = h1 - ch * 0.3;
  const wsH = ch * 0.46;
  b.box(0.05, wsH + 0.08, width * 0.93, x0 + 0.006, wsY, 0, P.truckDark, { rz: 0.08 });
  b.box(0.05, wsH, width * 0.88, x0 + 0.022, wsY, 0, P.cabGlass, { rz: 0.08 });
  for (const s of [-1, 1]) b.box(0.03, 0.03, width * 0.34, x0 + 0.06, wsY - wsH / 2 + 0.06, s * width * 0.2, P.truckDark, { rz: 0.08 });
  if (!tall && ch < 2) {
    /* a van's roof is plain */
  } else for (let k = -2; k <= 2; k++) b.box(0.04, 0.05, 0.1, x0 - 0.1, h1 - 0.03, k * 0.38, P.amber);
  if (!tall) b.box(0.26, 0.05, width * 0.9, x0 + 0.07, h1 - 0.07, 0, P.truckDark, { rz: -0.22 });
  // the doors: window, outline, handle, two steps; the main and kerb mirrors out on their arms
  const dx0 = x0 - len * 0.1;
  const dx1 = x1 + len * 0.1;
  const wx0 = x0 - len * 0.14;
  const wx1 = x1 + len * 0.45;
  const stepX = x1 + (tall ? 0.6 : 0.4);
  for (const s of [-1, 1]) {
    b.box(wx0 - wx1, ch * 0.3, 0.05, (wx0 + wx1) / 2, wsY + ch * 0.01, s * (hw + 0.005), P.cabGlass);
    const lz = s * (hw + OFF);
    const dy0 = h0 + 0.24;
    const dy1 = h1 - 0.3;
    b.box(0.02, dy1 - dy0, 0.02, dx0, (dy0 + dy1) / 2, lz, seam);
    b.box(0.02, dy1 - dy0, 0.02, dx1, (dy0 + dy1) / 2, lz, seam);
    b.box(0.16, 0.035, 0.03, dx1 + len * 0.22, wsY - ch * 0.19, s * (hw + 0.03), P.truckGrey);
    for (const y of [h0 - 0.26, h0 - 0.5]) b.box(0.4, 0.05, 0.3, stepX, y, s * (hw - 0.12), P.truckDark);
    // the charcoal skirt along the cab's foot and the dark well over the front wheel
    b.box(len - 0.3, 0.2, 0.02, cx - 0.05, h0 + 0.1, s * (hw + OFF), P.truckDark);
    const archTop = Math.max(h0 + 0.3, 2 * wheelR + 0.12);
    b.box(2 * wheelR + 0.24, archTop - h0, 0.02, 0, (archTop + h0) / 2, s * (hw + 2 * OFF), '#1d222c');
    // mirror arm from the windscreen pillar, the main mirror and the kerb mirror under it
    b.box(0.34, 0.04, 0.04, x0 - 0.02, h1 - 0.5, s * (hw + 0.14), P.truckDark, { ry: -s * 0.55 });
    b.box(0.1, 0.56, 0.17, x0 + 0.1, h1 - 0.74, s * (hw + 0.3), P.truckDark);
    b.box(0.02, 0.48, 0.13, x0 + 0.155, h1 - 0.74, s * (hw + 0.3), P.mirror);
    b.box(0.08, 0.18, 0.13, x0 + 0.1, h1 - 1.16, s * (hw + 0.29), P.truckDark);
  }
  // the charcoal face under the windscreen: grille with its slats and the maker's badge
  const gy = h0 + ch * 0.24;
  const gh = ch * 0.3;
  b.box(0.08, gh, width * 0.7, x0 + 0.01, gy, 0, P.truckDark);
  for (let k = -1; k <= 1; k++) b.box(0.02, 0.03, width * 0.64, x0 + 0.06, gy + k * gh * 0.28, 0, shade(P.truckDark, 1.6));
  b.box(0.03, 0.14, 0.14, x0 + 0.065, gy + gh * 0.5 + 0.1, 0, badge);
  // a black bumper with the number plate, the headlamp clusters in its corners and the indicators outboard of them
  b.box(0.26, 0.4, width * 1.0, x0 - 0.04, h0 - 0.01, 0, P.truckDark);
  b.box(0.015, 0.11, 0.52, x0 + 0.0975, h0 - 0.06, 0, P.plate);
  for (const s of [-1, 1]) {
    b.box(0.03, 0.16, 0.42, x0 + 0.105, h0 + 0.07, s * width * 0.32, P.headlight);
    b.box(0.03, 0.16, 0.12, x0 + 0.105, h0 + 0.07, s * width * 0.45, P.amber);
    b.box(0.02, 0.07, 0.14, x0 + 0.1, h0 - 0.12, s * width * 0.3, P.headlight);
  }
  if (tall) {
    // aerodynamic roof fairing, a sun visor over the windscreen, side deflectors behind the doors
    b.rbox(len * 0.62, 0.55, width * 0.94, 0.2, x1 + len * 0.31, h1 + 0.24, 0, color, { ao: 0.95 });
    b.box(0.3, 0.05, width * 0.9, x0 + 0.08, h1 - 0.12, 0, P.truckDark, { rz: -0.25 });
    for (const s of [-1, 1]) b.box(0.4, ch * 0.7, 0.4, x1 - 0.18, h0 + ch * 0.55, s * (hw - 0.21), color, { ao: 0.9 });
  }
}

/**
 * The load space of each kind of truck, in the frame of the part that carries it (the rigid body's front axle, the
 * trailer's kingpin): the box from `front` to `rear` (x), its floor (`bed`, the top of the floor above the ground)
 * and its roof. The dock's leveller reaches the bed (render/dockPose.ts), the cargo stands on it (layers/pallets.ts).
 */
export interface LoadSpace {
  front: number;
  rear: number;
  bed: number;
  roof: number;
  /** Inside, wall to wall. */
  inner: number;
}

const SEMI_TRAILER_REAR = -(TRUCK_SPECS.semi.links[1]! + TRUCK_SPECS.semi.rearOverhang);
export const LOAD_SPACE: Record<TruckKind, LoadSpace> = {
  van: { front: -1.03, rear: -(TRUCK_SPECS.van.links[0]! + TRUCK_SPECS.van.rearOverhang), bed: 0.85, roof: 3.0, inner: TRUCK_SPECS.van.width - 0.16 },
  box: { front: -1.33, rear: -(TRUCK_SPECS.box.links[0]! + TRUCK_SPECS.box.rearOverhang), bed: 1.0, roof: 3.55, inner: TRUCK_SPECS.box.width - 0.16 },
  semi: { front: 1.25, rear: SEMI_TRAILER_REAR, bed: 1.3, roof: 4.05, inner: TRUCK_SPECS.semi.width - 0.16 },
};

/** The rear frame round the door opening: its posts, its header, and the roller shutter's housing under the roof. */
const REAR = { post: 0.1, header: 0.3, depth: 0.12 };

/**
 * Cargo box with the carrier's accent band; spans x0 (front) .. x1 (rear), its floor's top at y0 (the bed). Built
 * hollow, walls, floor and roof, lined inside in grey ply, so the load shows through the open rear: a rub rail along
 * the bottom edge with amber marker lights, rails and ribs on the roof; at the back, a steel frame round the opening
 * (the roller shutter that closes it is a mesh of its own, rolled up while the truck stands open at a dock:
 * shutterGeometry), the lights, the number plate and the underride guard.
 */
function cargoBox(b: GeoBuilder, x0: number, x1: number, width: number, y0: number, y1: number, accent: string) {
  const len = x0 - x1;
  const cx = (x0 + x1) / 2;
  const hw = width / 2;
  const h = y1 - y0;
  const wall = 0.05;
  const floor = 0.12;
  // the shell: two side walls, the front wall between them, the floor under and the roof over (rounded at its edges)
  for (const s of [-1, 1]) b.rbox(len, h - 0.1, wall, 0.02, cx, y0 + (h - 0.1) / 2, s * (hw - wall / 2), P.truckWhite, { ao: 0.9 });
  b.box(0.06, h - 0.1, width - 2 * wall, x0 - 0.03, y0 + (h - 0.1) / 2, 0, P.truckWhite, { ao: 0.9 });
  b.box(len, floor, width, cx, y0 - floor / 2, 0, P.truckGrey);
  b.rbox(len, 0.1, width, 0.04, cx, y1 - 0.05, 0, P.truckWhite, { top: 0.97 });
  // the lining: ply walls and a darker deck, a little in from the shell (light reaches only so far in)
  const lining = '#a39a8c';
  const ix0 = x1 + REAR.depth + 0.01;
  const ilen = x0 - 0.065 - ix0;
  for (const s of [-1, 1]) b.box(ilen, h - 0.16, 0.012, ix0 + ilen / 2, y0 + (h - 0.16) / 2 + 0.01, s * (hw - wall - 0.007), lining);
  b.box(0.012, h - 0.16, width - 2 * wall - 0.03, x0 - 0.067, y0 + (h - 0.16) / 2 + 0.01, 0, shade(lining, 0.86));
  b.box(ilen, 0.006, width - 2 * wall - 0.03, ix0 + ilen / 2, y0 + 0.003, 0, '#6e655a');
  b.box(ilen, 0.012, width - 2 * wall - 0.03, ix0 + ilen / 2, y1 - 0.106, 0, shade(lining, 0.75));
  // accent band low on both sides, the rub rail under it and the marker lights between (one strip a side: across
  // the box they would cut through the load space)
  for (const s of [-1, 1]) {
    b.box(len * 0.995, 0.34, 0.02, cx, y0 + 0.42, s * (hw + 0.01), accent);
    b.box(len * 0.98, 0.06, 0.03, cx, y0 + 0.12, s * (hw + 0.015), P.truckGrey);
    for (const k of [0.15, 0.5, 0.85]) b.box(0.1, 0.05, 0.02, x1 + len * k, y0 + 0.19, s * (hw + 0.035), P.amber);
    b.box(len * 0.96, 0.05, 0.06, cx, y1 + 0.025, s * (hw - 0.04), P.truckGrey);
  }
  for (let k = 1; k <= 3; k++) b.box(0.05, 0.03, width * 0.84, x1 + (len * k) / 4, y1 + 0.015, 0, P.truckGrey);
  // the rear frame: a post each side, the header with the shutter's housing, the sill over the floor's end
  const fx = x1 + REAR.depth / 2 - 0.012;
  for (const s of [-1, 1]) b.box(REAR.depth, h - 0.1, REAR.post, fx, y0 + (h - 0.1) / 2, s * (hw - REAR.post / 2 + 0.012), P.truckGrey);
  b.box(REAR.depth, REAR.header, width - 2 * REAR.post + 0.024, fx, y1 - 0.1 - REAR.header / 2, 0, P.truckGrey);
  b.box(REAR.depth + 0.02, 0.05, width - 2 * REAR.post + 0.024, fx - 0.005, y0 - 0.019, 0, P.truckDark);
  for (const s of [-1, 1]) {
    b.box(0.05, 0.16, 0.08, x1 - 0.035, y0 + 0.25, s * (hw - 0.05), P.taillight);
    b.box(0.05, 0.12, 0.06, x1 - 0.035, y1 - 0.25, s * (hw - 0.05), P.amber);
  }
  b.box(0.02, 0.11, 0.5, x1 - 0.022, y0 - 0.17, 0, P.plate);
  // underride guard
  b.box(0.12, 0.12, width * 0.9, x1 + 0.1, y0 - 0.32, 0, P.truckDark);
}

const shutterCache = new Map<TruckKind, THREE.BufferGeometry>();

/**
 * A truck's roller shutter, closing the rear frame's opening: slats with their ribs and a bottom rail with its
 * handle, built with its top edge at y = 0 and hanging down (the vehicle layer places it at the top of the opening
 * and rolls it up by scaling it there, as the dock doors roll), in the frame of the part carrying the box.
 */
export function shutterGeometry(kind: TruckKind): THREE.BufferGeometry {
  const hit = shutterCache.get(kind);
  if (hit) return hit;
  const ls = LOAD_SPACE[kind];
  const spec = TRUCK_SPECS[kind];
  const w = spec.width - 2 * REAR.post + 0.02;
  const h = shutterDrop(kind);
  const x = ls.rear + 0.02;
  const b = new GeoBuilder();
  b.box(0.03, h, w, x, -h / 2, 0, '#d9dee5');
  const ribs = Math.max(4, Math.round(h / 0.22));
  for (let k = 1; k < ribs; k++) b.box(0.012, 0.025, w - 0.04, x - 0.02, -(k * h) / ribs, 0, '#b9c1cf');
  b.box(0.046, 0.08, w - 0.004, x - 0.012, -h + 0.04, 0, '#8f98a8');
  b.box(0.03, 0.04, 0.3, x - 0.045, -h + 0.12, 0, P.truckDark);
  const g = b.build();
  shutterCache.set(kind, g);
  return g;
}

/** How far the shutter hangs from the top of the opening to the sill when shut (m). */
export function shutterDrop(kind: TruckKind): number {
  const ls = LOAD_SPACE[kind];
  return ls.roof - 0.1 - REAR.header - ls.bed;
}

/** The top of the rear opening, where the shutter rolls up to (m above the ground). */
export function shutterTop(kind: TruckKind): number {
  const ls = LOAD_SPACE[kind];
  return ls.roof - 0.1 - REAR.header;
}

/** Side underrun bars between the wheels, from x0 back to x1. */
function underrunBars(b: GeoBuilder, x0: number, x1: number, hw: number, y: number) {
  const len = x0 - x1;
  if (len < 1) return;
  for (const s of [-1, 1]) {
    for (const dy of [0, 0.24]) b.box(len, 0.06, 0.06, (x0 + x1) / 2, y + dy, s * (hw - 0.08), P.truckGrey);
    for (const x of [x0 - 0.3, x1 + 0.3]) b.box(0.06, 0.34, 0.08, x, y + 0.12, s * (hw - 0.16), P.truckDark);
  }
}

export interface TruckGeometries {
  /** Cab (+ box for rigid trucks). */
  body: THREE.BufferGeometry;
  /** Semi trailer, origin at kingpin. */
  trailer: THREE.BufferGeometry | null;
  /** Length of the decal panel and its centre x (in the frame of the part carrying it). */
  decal: { len: number; cx: number; y: number; h: number; onTrailer: boolean };
  /** The wheels under the cab and the rigid body, in the body's frame. */
  wheels: WheelSpec[];
  /** The trailer's wheels, in its frame (empty for a rigid truck). */
  trailerWheels: WheelSpec[];
}

const cache = new Map<string, TruckGeometries>();

export function truckGeometries(kind: TruckKind, accent: string, cabAccent: boolean): TruckGeometries {
  const key = `${kind}:${accent}:${cabAccent}`;
  const hit = cache.get(key);
  if (hit) return hit;
  const spec = TRUCK_SPECS[kind];
  const cabColor = cabAccent ? accent : P.truckWhite;
  const width = spec.width;
  const track = width / 2 - 0.22;
  let result: TruckGeometries;
  const hw = width / 2;
  const wheels: WheelSpec[] = [];
  const trailerWheels: WheelSpec[] = [];
  if (kind === 'semi') {
    const t = new GeoBuilder();
    const fo = spec.frontOverhang;
    const wb = spec.links[0]!;
    cab(t, fo, -1.75, width, 0.95, 3.15, cabColor, true, accent, WHEEL_R);
    // chassis rails & fifth wheel
    t.box(wb + 1.6, 0.32, 1.1, -(wb + 1.6) / 2 + 0.2, 0.78, 0, P.truckDark);
    t.cyl(0.62, 0.62, 0.12, 16, -wb, 1.02, 0, '#3a4150');
    // fuel tanks
    for (const s of [-1, 1]) t.cyl(0.32, 0.32, 1.1, 12, -1.9, 0.72, s * 0.95, P.truckGrey, { rz: Math.PI / 2 });
    axle(wheels, 0, track, WHEEL_R, false, true);
    axle(wheels, -wb + 0.55, track, WHEEL_R, true);
    axle(wheels, -wb - 0.55, track, WHEEL_R, true);
    // mudguards over the drive axles and flaps behind them
    for (const s of [-1, 1]) t.box(2.3, 0.06, 0.64, -wb, 1.03, s * track, P.truckDark);
    mudflap(t, -wb - 0.55, track, WHEEL_R, 0.5);
    const tr = new GeoBuilder();
    const front = 1.25;
    const tl = spec.links[1]!;
    const rear = -(tl + spec.rearOverhang);
    cargoBox(tr, front, rear, width, 1.3, 4.05, accent);
    tr.box(tl + 1.2, 0.26, 1.0, rear / 2 + 0.2, 1.12, 0, P.truckDark);
    // landing gear
    for (const s of [-1, 1]) tr.box(0.14, 0.95, 0.14, -1.6, 0.6, s * 0.85, P.truckDark);
    tr.box(0.5, 0.08, 0.3, -1.6, 0.12, 0.85, P.truckDark);
    tr.box(0.5, 0.08, 0.3, -1.6, 0.12, -0.85, P.truckDark);
    underrunBars(tr, -2.1, -tl + 1.3, hw, 0.6);
    axle(trailerWheels, -tl + 0.55, track, WHEEL_R, true);
    axle(trailerWheels, -tl - 0.55, track, WHEEL_R, true);
    for (const s of [-1, 1]) tr.box(2.3, 0.06, 0.64, -tl, 1.03, s * track, P.truckDark);
    mudflap(tr, -tl - 0.55, track, WHEEL_R, 0.5);
    result = {
      body: t.build(),
      trailer: tr.build(),
      decal: { len: (front - rear) * 0.82, cx: (front + rear) / 2, y: 2.55, h: 2.0, onTrailer: true },
      wheels,
      trailerWheels,
    };
  } else {
    const b = new GeoBuilder();
    const fo = spec.frontOverhang;
    const wb = spec.links[0]!;
    const rear = -(wb + spec.rearOverhang);
    const van = kind === 'van';
    const cabBack = van ? -0.95 : -1.25;
    const r = van ? 0.42 : WHEEL_R;
    cab(b, fo, cabBack, width, van ? 0.7 : 0.82, van ? 2.55 : 2.95, cabColor, false, accent, r);
    b.box(wb + spec.rearOverhang + 0.4, 0.3, 1.05, (rear + fo) / 2 - 0.2, 0.62, 0, P.truckDark);
    cargoBox(b, cabBack - 0.08, rear, width, van ? 0.85 : 1.0, van ? 3.0 : 3.55, accent);
    axle(wheels, 0, track, r, false, true);
    axle(wheels, -wb, track, r, !van);
    mudflap(b, -wb, track, r, van ? 0.4 : 0.5);
    if (!van) {
      // a lorry's rear duals get mudguards under the box; underrun bars fill the gap between the axles
      for (const s of [-1, 1]) b.box(1.3, 0.06, 0.64, -wb, 1.02, s * track, P.truckDark);
      underrunBars(b, cabBack - 0.35, -wb + 1.3, hw, 0.5);
    }
    const front = cabBack - 0.08;
    result = {
      body: b.build(),
      trailer: null,
      decal: { len: (front - rear) * 0.84, cx: (front + rear) / 2, y: van ? 2.05 : 2.35, h: van ? 1.55 : 1.85, onTrailer: false },
      wheels,
      trailerWheels,
    };
  }
  cache.set(key, result);
  return result;
}

export interface TractorGeometries {
  body: THREE.BufferGeometry;
  wheels: WheelSpec[];
}

let tractorCache: TractorGeometries | null = null;

/**
 * YT-1, a terminal tractor: one-seat cab offset to the left, low engine hood
 * beside it, a sloped rear deck with a fifth wheel and chunky wheels. Built
 * facing +x with the origin on the front axle; wheelbase 2.9 m.
 */
export function tractorGeometry(): TractorGeometries {
  if (tractorCache) return tractorCache;
  const b = new GeoBuilder();
  const wb = 2.9;
  const fo = 0.9;
  const ro = 0.8;
  const W = 2.4;
  const O = P.tractorOrange;
  const OD = P.tractorOrangeDark;
  // chassis rails
  b.box(wb + fo + ro - 0.15, 0.36, 1.05, (fo - wb - ro) / 2, 0.78, 0, P.truckDark);
  // front bumper with step
  b.box(0.26, 0.34, W * 0.96, fo - 0.12, 0.62, 0, P.truckDark);
  b.box(0.3, 0.06, 0.7, fo - 0.2, 0.42, 0.62, P.truckGrey);
  // engine hood on the right
  b.rbox(1.85, 0.75, 1.1, 0.12, fo - 1.05, 1.32, -0.6, O, { ao: 0.9 });
  b.box(0.05, 0.36, 0.86, fo - 0.12, 1.3, -0.6, P.truckDark); // grille
  b.box(0.05, 0.12, 0.26, fo - 0.11, 1.52, -0.98, P.headlight);
  // cab on the left: steel frame with lots of glass
  const cx0 = fo - 0.2;
  const cx1 = -1.0;
  const ccx = (cx0 + cx1) / 2;
  const cl = cx0 - cx1;
  b.rbox(cl, 0.62, 1.12, 0.1, ccx, 1.31, 0.6, O, { ao: 0.88 });
  b.rbox(cl, 1.25, 1.12, 0.12, ccx, 2.24, 0.6, O, { ao: 0.95 });
  b.box(0.05, 0.86, 0.94, cx0 + 0.005, 2.28, 0.6, P.glass); // windscreen
  b.box(0.05, 0.86, 0.94, cx1 - 0.005, 2.28, 0.6, P.glass); // rear window
  b.box(cl * 0.8, 0.8, 0.05, ccx, 2.28, 1.165, P.glass); // door window
  b.box(cl * 0.8, 0.8, 0.05, ccx, 2.28, 0.035, P.glass);
  b.rbox(cl + 0.12, 0.1, 1.22, 0.04, ccx, 2.9, 0.6, P.truckWhite); // roof
  b.box(0.08, 0.06, 0.62, cx0 + 0.02, 2.82, 0.6, P.headlight); // roof work lights
  // grab handle and mirror
  b.box(0.05, 0.7, 0.05, cx0 - 0.15, 1.6, 1.2, P.truckGrey);
  b.box(0.1, 0.36, 0.1, cx0 + 0.08, 2.35, 1.3, P.truckDark);
  // exhaust stack behind the hood
  b.cyl(0.07, 0.07, 1.7, 8, -0.85, 2.05, -0.95, P.truckDark);
  // sloped rear deck: high behind the cab, dropping to the rear
  const d0 = -1.05;
  const d1 = -(wb + ro) + 0.05;
  const dl = d0 - d1;
  b.box(dl, 0.12, 1.9, (d0 + d1) / 2, 1.28, 0, OD, { rz: 0.08 });
  // fifth wheel with its jaw slot and lift arms
  b.cyl(0.58, 0.58, 0.14, 18, -2.35, 1.42, 0, '#3a4150');
  b.box(0.75, 0.16, 0.18, -2.75, 1.44, 0, P.truckDark);
  for (const s of [-1, 1]) b.box(0.9, 0.12, 0.12, -1.85, 1.1, s * 0.45, P.truckGrey, { rz: -0.35 });
  // mudguards and rear light bar
  for (const s of [-1, 1]) b.box(1.1, 0.08, 0.6, -wb, 1.22, s * (W / 2 - 0.3), OD);
  b.box(0.08, 0.14, W * 0.8, -(wb + ro) + 0.02, 0.98, 0, P.taillight);
  // chunky wheels: singles at the front, which steer, duals at the back
  const wheels: WheelSpec[] = [];
  axle(wheels, 0, W / 2 - 0.28, 0.56, false, true);
  axle(wheels, -wb, W / 2 - 0.3, 0.56, true);
  tractorCache = { body: b.build(), wheels };
  return tractorCache;
}

/** Two-sided decal panel geometry for a body of the given width. */
export function decalGeometry(len: number, h: number, cx: number, y: number, width: number): THREE.BufferGeometry {
  const right = new THREE.PlaneGeometry(len, h);
  right.translate(cx, y, width / 2 + 0.03);
  const left = new THREE.PlaneGeometry(len, h);
  left.rotateY(Math.PI);
  left.translate(cx, y, -(width / 2 + 0.03));
  const g = new THREE.BufferGeometry();
  const pos: number[] = [];
  const uv: number[] = [];
  const nrm: number[] = [];
  for (const part of [right, left]) {
    const p = part.toNonIndexed();
    pos.push(...(p.attributes.position!.array as Float32Array));
    uv.push(...(p.attributes.uv!.array as Float32Array));
    nrm.push(...(p.attributes.normal!.array as Float32Array));
  }
  g.setAttribute('position', new THREE.Float32BufferAttribute(pos, 3));
  g.setAttribute('uv', new THREE.Float32BufferAttribute(uv, 2));
  g.setAttribute('normal', new THREE.Float32BufferAttribute(nrm, 3));
  return g;
}

// ---------------------------------------------------------------------------
// Forklift
// ---------------------------------------------------------------------------

/** Where the driver sits: the seat cushion's top (layers/people.ts puts the driver's hips here). */
export const FORKLIFT_SEAT_Y = 1.16;
/** The underside of the overhead guard's roof: the driver's hard hat must end below it. */
export const FORKLIFT_GUARD_Y = 2.27;

interface ForkliftGeometries {
  body: THREE.BufferGeometry;
  /**
   * The mast: its uprights and cross members, the inner rails, the lift cylinder, the chains, the hoses and the sheave,
   * built about its pivot at the foot of the uprights (render/forkliftPose.ts MAST), so it tilts there; the carriage
   * rides on it.
   */
  mast: THREE.BufferGeometry;
  carriage: THREE.BufferGeometry;
  /** The work lamps' lenses, on the guard's front corners, drawn with the glowing material so they light up at night while the forklift works. */
  lamps: THREE.BufferGeometry;
  /** The load wheels at the front and the steered pair at the back (a counterbalance truck steers with its rear axle). */
  wheels: WheelSpec[];
}

let forkliftCache: ForkliftGeometries | null = null;

export function forkliftGeometries(): ForkliftGeometries {
  if (forkliftCache) return forkliftCache;
  const b = new GeoBuilder();
  const steel = '#3a4150';
  // chassis and body, the counterweight behind, the battery cover between
  b.rbox(1.55, 0.72, 1.12, 0.16, -0.18, 0.64, 0, P.forkliftBody, { ao: 0.78 });
  b.rbox(0.62, 0.86, 1.16, 0.14, -0.92, 0.72, 0, P.forkliftDark, { ao: 0.85 });
  b.box(0.5, 0.1, 1.0, -0.15, 1.04, 0, P.forkliftTrim);
  // the operator's floor plate, the dash with its battery gauge, and a step either side
  b.box(0.45, 0.03, 0.9, 0.33, 1.015, 0, '#1d222c');
  b.box(0.12, 0.3, 0.56, 0.52, 1.17, 0, P.forkliftDark);
  b.box(0.02, 0.1, 0.16, 0.455, 1.25, 0, '#5fd38d');
  for (const s of [-1, 1]) b.box(0.5, 0.04, 0.18, 0.05, 1.0, s * 0.64, P.forkliftDark);
  // seat and steering: a low cushion, so a seated driver's hard hat stays under the guard
  b.rbox(0.42, 0.2, 0.5, 0.06, -0.38, FORKLIFT_SEAT_Y - 0.1, 0, P.forkliftSeat);
  b.rbox(0.12, 0.5, 0.42, 0.04, -0.6, FORKLIFT_SEAT_Y + 0.22, 0, P.forkliftSeat);
  b.cyl(0.03, 0.03, 0.45, 6, 0.2, 1.26, 0, P.forkliftDark, { rz: -0.5 });
  b.cyl(0.16, 0.16, 0.04, 12, 0.08, 1.48, 0, P.forkliftDark, { rz: -0.5 });
  // overhead guard
  const postTop = FORKLIFT_GUARD_Y + 0.025;
  for (const [x, z] of [
    [0.42, 0.5],
    [0.42, -0.5],
    [-0.78, 0.5],
    [-0.78, -0.5],
  ] as const) {
    b.box(0.07, postTop - 1.045, 0.07, x, (postTop + 1.045) / 2, z, P.forkliftDark);
  }
  b.box(1.32, 0.06, 1.08, -0.18, FORKLIFT_GUARD_Y + 0.03, 0, P.forkliftDark);
  for (let k = -2; k <= 2; k++) b.box(1.2, 0.07, 0.04, -0.18, FORKLIFT_GUARD_Y + 0.08, k * 0.2, P.forkliftDark);
  // a fire extinguisher on the rear left post
  b.box(0.04, 0.04, 0.08, -0.74, 1.5, 0.56, P.forkliftDark);
  b.cyl(0.045, 0.045, 0.3, 8, -0.72, 1.5, 0.61, '#c8473d');
  // work lamps on the guard's front corners (their lenses are the separate `lamps` geometry) and tail lights on the counterweight
  for (const s of [-1, 1]) {
    b.box(0.1, 0.1, 0.16, 0.35, FORKLIFT_GUARD_Y + 0.11, s * 0.44, P.forkliftDark);
    b.box(0.02, 0.08, 0.14, -1.235, 0.95, s * 0.36, P.taillight);
  }
  // tow pin on the counterweight
  b.cyl(0.035, 0.035, 0.12, 8, -1.27, 0.5, 0, P.forkliftDark, { rz: Math.PI / 2 });
  // mast (about its pivot at the foot of the uprights, x 0.7 and y 0.24 here): the outer uprights and their cross
  // members, the inner rails, the lift cylinder and the chains
  const m = new GeoBuilder();
  const mx = 0.7;
  const my = 0.24;
  for (const z of [-0.36, 0.36]) m.box(0.1, 2.3, 0.1, 0.7 - mx, 1.28 - my, z, P.forkliftDark);
  m.box(0.1, 0.1, 0.82, 0.7 - mx, 2.4 - my, 0, P.forkliftDark);
  m.box(0.1, 0.1, 0.82, 0.7 - mx, 0.24 - my, 0, P.forkliftDark);
  for (const z of [-0.26, 0.26]) m.box(0.06, 2.0, 0.06, 0.71 - mx, 1.3 - my, z, '#8a94a6');
  m.cyl(0.045, 0.045, 1.78, 8, 0.66 - mx, 1.21 - my, 0, '#9aa5b7');
  for (const z of [-0.14, 0.14]) m.box(0.02, 1.7, 0.03, 0.66 - mx, 1.25 - my, z, '#1d222c');
  // the tilt cylinders from the frame to the mast, the hose sheave on the mast head and the hoses down its inner rails
  // (Graphics 2.0: the 1.14 mast read as two posts), the battery cover's vents and a grab handle on the rear post
  for (const s of [-1, 1]) {
    b.cyl(0.05, 0.05, 0.36, 8, 0.52, 0.98, s * 0.47, '#9aa5b7', { rz: -1.15 });
    b.cyl(0.035, 0.035, 0.2, 8, 0.62, 1.04, s * 0.47, P.forkliftDark, { rz: -1.15 });
    m.box(0.025, 1.9, 0.025, 0.735 - mx, 1.32 - my, s * 0.2, '#1d222c');
    for (const y of [0.78, 0.88, 0.98]) b.box(0.42, 0.025, 0.02, -0.2, y, s * (0.56 + OFF + 0.01), P.forkliftDark);
  }
  m.cyl(0.07, 0.07, 0.36, 10, 0.73 - mx, 2.47 - my, 0, P.forkliftDark, { rx: Math.PI / 2 });
  b.box(0.04, 0.32, 0.04, -0.84, 1.42, 0.5, '#e8b423');
  // fenders over the front wheels (the wheels themselves are instanced: `wheels` below)
  for (const s of [-1, 1]) b.box(0.72, 0.05, 0.3, 0.38, 0.655, s * 0.62, P.forkliftBody);
  const wheels: WheelSpec[] = [];
  for (const s of [-1, 1]) {
    wheels.push({ x: 0.38, z: s * 0.5, r: 0.3, w: 0.26, steer: false });
    wheels.push({ x: -0.82, z: s * 0.48, r: 0.25, w: 0.24, steer: true });
  }
  // hazard light mount (the beacon sits on it: layers/vehicles.ts)
  b.box(0.12, 0.08, 0.12, -0.7, FORKLIFT_GUARD_Y + 0.15, 0, P.forkliftDark);
  // the carriage: the plate, the forks and the load backrest rising from it
  const c = new GeoBuilder();
  c.box(0.08, 0.62, 0.84, 0.8, 0.33, 0, steel);
  for (const z of [-0.3, 0.3]) {
    c.box(1.12, 0.05, 0.12, 1.38, 0.03, z, P.fork);
    c.box(0.06, 0.55, 0.12, 0.84, 0.3, z, P.fork);
  }
  for (const z of [-0.38, 0.38]) c.box(0.04, 0.9, 0.05, 0.8, 1.09, z, steel);
  for (const y of [0.95, 1.25, 1.52]) c.box(0.04, 0.04, 0.8, 0.8, y, 0, steel);
  const l = new GeoBuilder();
  for (const s of [-1, 1]) l.box(0.06, 0.09, 0.14, 0.43, FORKLIFT_GUARD_Y + 0.105, s * 0.44, P.headlight);
  forkliftCache = { body: b.build(), mast: m.build(), carriage: c.build(), lamps: l.build(), wheels };
  return forkliftCache;
}
