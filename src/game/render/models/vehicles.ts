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

/** A wheel: the tyre, a steel rim a touch proud of its sidewall and a hub cap proud of that. */
function wheels(b: GeoBuilder, x: number, track: number, r = WHEEL_R, dual = false) {
  const w = dual ? 0.5 : 0.36;
  for (const side of [-1, 1]) {
    b.cyl(r, r, w, 16, x, r, side * track, P.tyre, { rx: Math.PI / 2 });
    b.cyl(r * 0.62, r * 0.62, w + OFF, 12, x, r, side * track, P.rim, { rx: Math.PI / 2 });
    b.cyl(r * 0.3, r * 0.3, w + OFF * 2, 10, x, r, side * track, P.hub, { rx: Math.PI / 2 });
  }
}

/** A mudflap hanging behind a wheel (the wheel's centre is at x). */
function mudflap(b: GeoBuilder, x: number, track: number, r: number, wide: number) {
  for (const s of [-1, 1]) b.box(0.02, r * 1.0, wide, x - r - 0.12, r * 0.55, s * track, P.truckDark);
}

/**
 * Cab shared by all kinds; `x0` is the front bumper, the cab spans back to x1. A cab-over: the windscreen,
 * raked back a little, with its marker lights along the roof edge; the door with its window, outline, handle,
 * step and mirror on each side; the grille with its slats and badge over a bumper with the number plate, fog
 * lights, headlights and indicators. `tall` cabs (artics) get the roof fairing, a sun visor and side deflectors.
 */
function cab(b: GeoBuilder, x0: number, x1: number, width: number, h0: number, h1: number, color: string, tall: boolean, badge: string) {
  const len = x0 - x1;
  const cx = (x0 + x1) / 2;
  const hw = width / 2;
  const ch = h1 - h0;
  const seam = shade(color, 0.72);
  b.rbox(len, ch, width, 0.28, cx, (h0 + h1) / 2, 0, color, { ao: 0.86 });
  // windscreen (its top leans back) and the marker lights along the roof edge
  const wsY = h1 - ch * 0.27;
  b.box(0.06, ch * 0.4, width * 0.86, x0 + 0.01, wsY, 0, P.glass, { rz: 0.1 });
  if (!tall && ch < 2) {
    /* a van's roof is plain */
  } else for (let k = -2; k <= 2; k++) b.box(0.04, 0.05, 0.1, x0 - 0.1, h1 - 0.03, k * 0.38, P.amber);
  // the doors: window, outline, handle, two steps and the mirror on its arm
  const dx0 = x0 - len * 0.1;
  const dx1 = x1 + len * 0.1;
  const wx0 = x0 - len * 0.14;
  const wx1 = x1 + len * 0.45;
  const stepX = x1 + (tall ? 0.6 : 0.4);
  for (const s of [-1, 1]) {
    b.box(wx0 - wx1, ch * 0.28, 0.05, (wx0 + wx1) / 2, wsY, s * (hw + 0.005), P.glass);
    const lz = s * (hw + OFF);
    const dy0 = h0 + 0.08;
    const dy1 = h1 - 0.3;
    b.box(0.02, dy1 - dy0, 0.02, dx0, (dy0 + dy1) / 2, lz, seam);
    b.box(0.02, dy1 - dy0, 0.02, dx1, (dy0 + dy1) / 2, lz, seam);
    b.box(dx0 - dx1 + 0.02, 0.02, 0.02, (dx0 + dx1) / 2, dy0, lz, seam);
    b.box(0.16, 0.035, 0.03, dx1 + len * 0.22, wsY - ch * 0.19, s * (hw + 0.03), P.truckGrey);
    for (const y of [h0 - 0.26, h0 - 0.5]) b.box(0.4, 0.05, 0.3, stepX, y, s * (hw - 0.12), P.truckDark);
    b.box(0.05, 0.05, 0.14, x0 - 0.18, h1 - 0.62, s * (hw + 0.11), P.truckDark);
    b.box(0.12, 0.42, 0.1, x0 - 0.18, h1 - 0.75, s * (hw + 0.22), P.truckDark);
  }
  // grille with its slats and the maker's badge
  const gy = h0 + ch * 0.28;
  const gh = ch * 0.32;
  b.box(0.08, gh, width * 0.62, x0 + 0.01, gy, 0, P.truckDark);
  for (let k = -1; k <= 1; k++) b.box(0.02, 0.03, width * 0.58, x0 + 0.06, gy + k * gh * 0.28, 0, P.truckGrey);
  b.box(0.03, 0.14, 0.14, x0 + 0.065, gy, 0, badge);
  // bumper with the number plate and fog lights; headlights proud of the grille, indicators above them
  b.box(0.22, 0.32, width * 0.98, x0 - 0.05, h0 - 0.02, 0, P.truckGrey);
  b.box(0.015, 0.11, 0.52, x0 + 0.0675, h0 - 0.02, 0, P.plate);
  const ly = h0 + ch * 0.24;
  for (const s of [-1, 1]) {
    b.box(0.015, 0.08, 0.14, x0 + 0.0675, h0 - 0.02, s * width * 0.36, P.headlight);
    b.box(0.06, 0.18, 0.34, x0 + 0.03, ly, s * width * 0.37, P.headlight);
    b.box(0.06, 0.07, 0.3, x0 + 0.03, ly + 0.15, s * width * 0.37, P.amber);
  }
  if (tall) {
    // aerodynamic roof fairing, a sun visor over the windscreen, side deflectors behind the doors
    b.rbox(len * 0.62, 0.55, width * 0.94, 0.2, x1 + len * 0.31, h1 + 0.24, 0, color, { ao: 0.95 });
    b.box(0.3, 0.05, width * 0.9, x0 + 0.08, h1 - 0.12, 0, P.truckDark, { rz: -0.25 });
    for (const s of [-1, 1]) b.box(0.4, ch * 0.7, 0.4, x1 - 0.18, h0 + ch * 0.55, s * (hw - 0.21), color, { ao: 0.9 });
  }
}

/**
 * Cargo box with the carrier's accent band; spans x0 (front) .. x1 (rear). A rub rail along the bottom edge
 * with amber marker lights, rails and ribs on the roof; at the back, a pair of doors with their hinges and
 * locking bars, the lights, the number plate and the underride guard.
 */
function cargoBox(b: GeoBuilder, x0: number, x1: number, width: number, y0: number, y1: number, accent: string) {
  const len = x0 - x1;
  const cx = (x0 + x1) / 2;
  const hw = width / 2;
  const h = y1 - y0;
  const my = (y0 + y1) / 2;
  b.rbox(len, h, width, 0.14, cx, my, 0, P.truckWhite, { ao: 0.9, top: 0.97 });
  // accent band low on both sides, the rub rail under it and the marker lights between
  b.box(len * 0.995, 0.34, width + 0.02, cx, y0 + 0.42, 0, accent);
  b.box(len * 0.98, 0.06, width + 0.03, cx, y0 + 0.12, 0, P.truckGrey);
  for (const s of [-1, 1]) {
    for (const k of [0.15, 0.5, 0.85]) b.box(0.1, 0.05, 0.02, x1 + len * k, y0 + 0.19, s * (hw + 0.02), P.amber);
    b.box(len * 0.96, 0.05, 0.06, cx, y1 - 0.01, s * (hw - 0.02), P.truckGrey);
  }
  for (let k = 1; k <= 3; k++) b.box(0.05, 0.03, width * 0.9, x1 + (len * k) / 4, y1 + 0.005, 0, P.truckGrey);
  // rear doors: the panel, the seam between them, hinges, locking bars
  b.box(0.05, h * 0.92, width * 0.94, x1 - 0.005, my, 0, P.truckGrey);
  b.box(0.06, h * 0.9, 0.05, x1 - 0.02, my, 0, '#b9c1cf');
  for (const s of [-1, 1]) {
    for (const f of [0.2, 0.5, 0.8]) b.box(0.06, 0.12, 0.05, x1 - 0.02, y0 + h * f, s * (hw - 0.03), P.truckDark);
    for (const f of [0.12, 0.3]) b.box(0.04, h * 0.84, 0.04, x1 - 0.045, my, s * width * f, P.truckDark);
    b.box(0.05, 0.16, 0.22, x1 - 0.03, y0 + 0.25, s * width * 0.38, P.taillight);
  }
  b.box(0.02, 0.11, 0.5, x1 - 0.047, y0 + 0.25, 0, P.plate);
  // underride guard
  b.box(0.12, 0.12, width * 0.9, x1 + 0.1, y0 - 0.32, 0, P.truckDark);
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
  if (kind === 'semi') {
    const t = new GeoBuilder();
    const fo = spec.frontOverhang;
    const wb = spec.links[0]!;
    cab(t, fo, -1.75, width, 0.95, 3.15, cabColor, true, accent);
    // chassis rails & fifth wheel
    t.box(wb + 1.6, 0.32, 1.1, -(wb + 1.6) / 2 + 0.2, 0.78, 0, P.truckDark);
    t.cyl(0.62, 0.62, 0.12, 16, -wb, 1.02, 0, '#3a4150');
    // fuel tanks
    for (const s of [-1, 1]) t.cyl(0.32, 0.32, 1.1, 12, -1.9, 0.72, s * 0.95, P.truckGrey, { rz: Math.PI / 2 });
    wheels(t, 0, track);
    wheels(t, -wb + 0.55, track, WHEEL_R, true);
    wheels(t, -wb - 0.55, track, WHEEL_R, true);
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
    wheels(tr, -tl + 0.55, track, WHEEL_R, true);
    wheels(tr, -tl - 0.55, track, WHEEL_R, true);
    for (const s of [-1, 1]) tr.box(2.3, 0.06, 0.64, -tl, 1.03, s * track, P.truckDark);
    mudflap(tr, -tl - 0.55, track, WHEEL_R, 0.5);
    result = {
      body: t.build(),
      trailer: tr.build(),
      decal: { len: (front - rear) * 0.82, cx: (front + rear) / 2, y: 2.55, h: 2.0, onTrailer: true },
    };
  } else {
    const b = new GeoBuilder();
    const fo = spec.frontOverhang;
    const wb = spec.links[0]!;
    const rear = -(wb + spec.rearOverhang);
    const van = kind === 'van';
    const cabBack = van ? -0.95 : -1.25;
    const r = van ? 0.42 : WHEEL_R;
    cab(b, fo, cabBack, width, van ? 0.7 : 0.82, van ? 2.55 : 2.95, cabColor, false, accent);
    b.box(wb + spec.rearOverhang + 0.4, 0.3, 1.05, (rear + fo) / 2 - 0.2, 0.62, 0, P.truckDark);
    cargoBox(b, cabBack - 0.08, rear, width, van ? 0.85 : 1.0, van ? 3.0 : 3.55, accent);
    wheels(b, 0, track, r);
    wheels(b, -wb, track, r, !van);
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
    };
  }
  cache.set(key, result);
  return result;
}

let tractorCache: THREE.BufferGeometry | null = null;

/**
 * YT-1, a terminal tractor: one-seat cab offset to the left, low engine hood
 * beside it, a sloped rear deck with a fifth wheel and chunky wheels. Built
 * facing +x with the origin on the front axle; wheelbase 2.9 m.
 */
export function tractorGeometry(): THREE.BufferGeometry {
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
  // chunky wheels: singles at the front, duals at the back
  wheels(b, 0, W / 2 - 0.28, 0.56);
  wheels(b, -wb, W / 2 - 0.3, 0.56, true);
  tractorCache = b.build();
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
  carriage: THREE.BufferGeometry;
  /** The work lamps' lenses, on the guard's front corners, drawn with the glowing material so they light up at night while the forklift works. */
  lamps: THREE.BufferGeometry;
}

let forkliftCache: ForkliftGeometries | null = null;

export function forkliftGeometries(): ForkliftGeometries {
  if (forkliftCache) return forkliftCache;
  const b = new GeoBuilder();
  const steel = '#3a4150';
  // chassis and body, the counterweight behind, the battery cover between
  b.rbox(1.55, 0.72, 1.12, 0.16, -0.18, 0.64, 0, P.forkliftYellow, { ao: 0.78 });
  b.rbox(0.62, 0.86, 1.16, 0.14, -0.92, 0.72, 0, P.forkliftDark, { ao: 0.85 });
  b.box(0.5, 0.1, 1.0, -0.15, 1.04, 0, P.forkliftOrange);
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
  // mast: the outer uprights and their cross members, the inner rails, the lift cylinder and the chains
  for (const z of [-0.36, 0.36]) b.box(0.1, 2.3, 0.1, 0.7, 1.28, z, P.forkliftDark);
  b.box(0.1, 0.1, 0.82, 0.7, 2.4, 0, P.forkliftDark);
  b.box(0.1, 0.1, 0.82, 0.7, 0.24, 0, P.forkliftDark);
  for (const z of [-0.26, 0.26]) b.box(0.06, 2.0, 0.06, 0.71, 1.3, z, '#8a94a6');
  b.cyl(0.045, 0.045, 1.78, 8, 0.66, 1.21, 0, '#9aa5b7');
  for (const z of [-0.14, 0.14]) b.box(0.02, 1.7, 0.03, 0.66, 1.25, z, '#1d222c');
  // wheels with their hubs; fenders over the front pair
  for (const s of [-1, 1]) {
    b.cyl(0.3, 0.3, 0.26, 12, 0.38, 0.3, s * 0.5, P.tyre, { rx: Math.PI / 2 });
    b.cyl(0.14, 0.14, 0.26 + OFF, 10, 0.38, 0.3, s * 0.5, P.hub, { rx: Math.PI / 2 });
    b.cyl(0.25, 0.25, 0.24, 12, -0.82, 0.25, s * 0.48, P.tyre, { rx: Math.PI / 2 });
    b.cyl(0.12, 0.12, 0.24 + OFF, 10, -0.82, 0.25, s * 0.48, P.hub, { rx: Math.PI / 2 });
    b.box(0.72, 0.05, 0.3, 0.38, 0.655, s * 0.62, P.forkliftYellow);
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
  forkliftCache = { body: b.build(), carriage: c.build(), lamps: l.build() };
  return forkliftCache;
}

// ---------------------------------------------------------------------------
// Pallets (instanced). Geometry is white/grey so per-instance colour tints it.
// ---------------------------------------------------------------------------

let palletBaseGeo: THREE.BufferGeometry | null = null;
export function palletBaseGeometry(): THREE.BufferGeometry {
  if (palletBaseGeo) return palletBaseGeo;
  const b = new GeoBuilder();
  const wood = P.palletWood;
  const dark = P.palletWoodDark;
  for (let i = 0; i < 5; i++) b.box(1.2, 0.03, 0.15, 0, 0.125, -0.42 + i * 0.21, wood);
  for (const z of [-0.42, 0, 0.42]) for (const x of [-0.52, 0, 0.52]) b.box(0.14, 0.08, 0.14, x, 0.07, z, dark);
  for (const z of [-0.42, 0, 0.42]) b.box(1.2, 0.025, 0.14, 0, 0.0125, z, wood);
  palletBaseGeo = b.build();
  return palletBaseGeo;
}

const loadCache = new Map<string, THREE.BufferGeometry>();

/** Load styles that travel in a roll cage with its own wheeled base (no wooden pallet), drawn in their own colours. */
export const CAGE_STYLES: ReadonlySet<string> = new Set(['mailbags', 'parcels']);

const CAGE = { w: 1.1, d: 0.86, h: 1.42, base: 0.15, frame: '#b9c1d0' };

/** A roll cage: castors, a deck and mesh sides on three sides (the front stays open), its deck at y = CAGE.base. */
function rollCage(b: GeoBuilder): void {
  const { w, d, h, base, frame } = CAGE;
  for (const x of [-0.46, 0.46])
    for (const z of [-0.34, 0.34]) {
      b.cyl(0.055, 0.055, 0.045, 8, x, 0.055, z, '#2b2f3a', { rx: Math.PI / 2 });
      b.box(0.05, 0.05, 0.05, x, 0.12, z, frame);
    }
  b.box(w, 0.04, d, 0, base - 0.02, 0, '#9aa3b5');
  const x0 = -w / 2 + 0.02;
  const x1 = w / 2 - 0.02;
  const z0 = -d / 2 + 0.02;
  const z1 = d / 2 - 0.02;
  for (const x of [x0, x1]) for (const z of [z0, z1]) b.box(0.035, h, 0.035, x, base + h / 2, z, frame);
  // the mesh: rails along the back and both ends, and uprights between them
  for (let k = 1; k <= 6; k++) {
    const y = base + (k * h) / 6.1;
    for (const x of [x0, x1]) b.box(0.018, 0.018, d - 0.04, x, y, 0, frame);
    b.box(w - 0.04, 0.018, 0.018, 0, y, z0, frame);
  }
  for (let k = 1; k < 5; k++) b.box(0.014, h, 0.014, x0 + (k * (x1 - x0)) / 5, base + h / 2, z0, frame);
  for (let k = 1; k < 4; k++) for (const x of [x0, x1]) b.box(0.014, h, 0.014, x, base + h / 2, z0 + (k * (z1 - z0)) / 4, frame);
}

/** Load sitting on a pallet (base top at y = 0.14); mail and parcels in a roll cage of their own instead. */
export function palletLoadGeometry(style: string): THREE.BufferGeometry {
  const hit = loadCache.get(style);
  if (hit) return hit;
  const b = new GeoBuilder();
  const y0 = 0.14;
  const white = '#ffffff';
  const tape = '#d9d0c4';
  switch (style) {
    case 'mailbags': {
      // grey post sacks tied at the neck, two layers of four, a little out of line like real sacks
      rollCage(b);
      const sack = ['#e7eaf1', '#d5dae4', '#eef0f5', '#cfd5e1'];
      let k = 0;
      for (let l = 0; l < 2; l++)
        for (const x of [-0.25, 0.25])
          for (const z of [-0.19, 0.19]) {
            const y = CAGE.base + 0.22 + l * 0.44;
            const j = (k % 3) * 0.02 - 0.02;
            b.rbox(0.46, 0.42, 0.34, 0.15, x + j, y, z - j, sack[k % sack.length]!);
            b.cyl(0.045, 0.06, 0.08, 8, x + j, y + 0.24, z - j, '#8d96a8');
            k++;
          }
      b.box(0.3, 0.02, 0.2, 0.25, CAGE.base + 0.89, 0.19, '#e14b3f'); // a priority label on one sack
      break;
    }
    case 'parcels': {
      // a cage of parcels of every size, brown boxes and white mailers, address labels facing out
      rollCage(b);
      const brown = ['#d9b07c', '#c99c66', '#e3c093', '#f2f2ee', '#cfa572'];
      const boxes: [number, number, number, number, number, number][] = [
        // w, h, d, x, y (bottom above the deck), z
        [0.5, 0.36, 0.4, -0.26, 0, -0.18],
        [0.46, 0.3, 0.38, 0.27, 0, -0.18],
        [0.48, 0.4, 0.36, -0.25, 0, 0.2],
        [0.42, 0.26, 0.34, 0.25, 0, 0.2],
        [0.36, 0.3, 0.32, -0.3, 0.36, -0.16],
        [0.58, 0.24, 0.36, 0.18, 0.3, -0.2],
        [0.4, 0.34, 0.3, -0.22, 0.4, 0.18],
        [0.44, 0.22, 0.4, 0.26, 0.26, 0.18],
        [0.32, 0.26, 0.28, -0.3, 0.66, -0.12],
        [0.5, 0.3, 0.34, 0.15, 0.54, -0.14],
        [0.38, 0.2, 0.3, 0.24, 0.48, 0.2],
        [0.3, 0.22, 0.26, -0.2, 0.74, 0.2],
      ];
      boxes.forEach(([bw, bh, bd, x, y, z], i) => {
        const yc = CAGE.base + y + bh / 2;
        b.box(bw, bh, bd, x, yc, z, brown[i % brown.length]!, { top: 1 });
        if (i % 2 === 0) b.box(0.14, 0.1, 0.012, x, yc, z + bd / 2 + 0.006, '#ffffff'); // address label
        else b.box(bw + 0.005, 0.04, 0.06, x, yc + bh / 2 - 0.01, z, tape); // tape over the top
      });
      break;
    }
    case 'crates':
      for (let l = 0; l < 3; l++)
        for (const x of [-0.29, 0.29])
          for (const z of [-0.24, 0.24]) {
            const y = y0 + 0.17 + l * 0.33;
            b.box(0.55, 0.3, 0.46, x, y, z, '#dfe5ff');
            b.box(0.57, 0.05, 0.48, x, y + 0.14, z, white);
          }
      break;
    case 'wrapped':
      b.rbox(1.16, 0.95, 0.96, 0.08, 0, y0 + 0.48, 0, '#f2f8ff', { top: 0.98 });
      for (let i = 0; i < 4; i++)
        for (let j = 0; j < 3; j++) b.cyl(0.07, 0.07, 0.06, 6, -0.42 + i * 0.28, y0 + 0.98, -0.3 + j * 0.3, '#3a6ce8');
      b.box(1.18, 0.06, 0.98, 0, y0 + 0.3, 0, '#d6e6fb');
      b.box(1.18, 0.06, 0.98, 0, y0 + 0.66, 0, '#d6e6fb');
      break;
    case 'drums':
      for (const x of [-0.29, 0.29])
        for (const z of [-0.24, 0.24]) {
          b.cyl(0.25, 0.25, 0.88, 14, x, y0 + 0.44, z, white);
          b.cyl(0.255, 0.255, 0.04, 14, x, y0 + 0.3, z, '#c9ced8');
          b.cyl(0.255, 0.255, 0.04, 14, x, y0 + 0.62, z, '#c9ced8');
        }
      break;
    case 'frozen':
      for (let l = 0; l < 2; l++)
        for (const x of [-0.29, 0.29])
          for (const z of [-0.24, 0.24]) {
            const y = y0 + 0.24 + l * 0.48;
            b.box(0.56, 0.46, 0.46, x, y, z, white);
            b.box(0.565, 0.08, 0.465, x, y + 0.08, z, P.frozenBand);
          }
      break;
    case 'helmets':
      for (let l = 0; l < 2; l++)
        for (const x of [-0.29, 0.29])
          for (const z of [-0.24, 0.24]) {
            const y = y0 + 0.22 + l * 0.44;
            b.box(0.55, 0.42, 0.45, x + (l ? 0.01 : -0.01), y, z, '#f0d9a8');
            b.box(0.56, 0.05, 0.08, x, y + 0.2, z, tape);
          }
      b.sphere(0.2, 0.18, y0 + 0.92, 0.05, '#fff1b8', 10, 6);
      break;
    default: // cartons
      for (let l = 0; l < 2; l++)
        for (const x of [-0.29, 0.29])
          for (const z of [-0.24, 0.24]) {
            const jitter = ((x * 7 + z * 13 + l * 5) % 1) * 0.03;
            const y = y0 + 0.23 + l * 0.46;
            b.box(0.55, 0.44, 0.45, x + jitter, y, z - jitter, white, { top: 1 });
            b.box(0.56, 0.05, 0.09, x + jitter, y + 0.2, z - jitter, tape);
          }
      break;
  }
  const g = b.build();
  loadCache.set(style, g);
  return g;
}
