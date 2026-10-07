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
import { P } from '../palette';

const WHEEL_R = 0.5;

function wheels(b: GeoBuilder, x: number, track: number, r = WHEEL_R, dual = false) {
  const w = dual ? 0.5 : 0.36;
  for (const side of [-1, 1]) {
    b.cyl(r, r, w, 14, x, r, side * track, P.tyre, { rx: Math.PI / 2 });
    b.cyl(r * 0.45, r * 0.45, w + 0.02, 10, x, r, side * track, P.hub, { rx: Math.PI / 2 });
  }
}

/** Cab shared by all kinds; `x0` is the front bumper, cab spans back to x1. */
function cab(b: GeoBuilder, x0: number, x1: number, width: number, h0: number, h1: number, color: string, tall: boolean) {
  const len = x0 - x1;
  const cx = (x0 + x1) / 2;
  b.rbox(len, h1 - h0, width, 0.28, cx, (h0 + h1) / 2, 0, color, { ao: 0.86 });
  // windscreen and side windows
  b.box(0.06, (h1 - h0) * 0.36, width * 0.86, x0 + 0.005, h1 - (h1 - h0) * 0.27, 0, P.glass);
  for (const s of [-1, 1]) {
    b.box(len * 0.42, (h1 - h0) * 0.28, 0.05, x0 - len * 0.3, h1 - (h1 - h0) * 0.27, s * (width / 2 + 0.005), P.glass);
    // mirrors
    b.box(0.12, 0.42, 0.1, x0 - 0.18, h1 - 0.75, s * (width / 2 + 0.16), P.truckDark);
  }
  // grille, bumper, lights
  b.box(0.08, (h1 - h0) * 0.32, width * 0.62, x0 + 0.01, h0 + (h1 - h0) * 0.28, 0, P.truckDark);
  b.box(0.22, 0.32, width * 0.98, x0 - 0.05, h0 - 0.02, 0, P.truckGrey);
  for (const s of [-1, 1]) b.box(0.06, 0.18, 0.34, x0 + 0.02, h0 + (h1 - h0) * 0.24, s * width * 0.37, P.headlight);
  if (tall) {
    // aerodynamic roof fairing
    b.rbox(len * 0.62, 0.55, width * 0.94, 0.2, x1 + len * 0.31, h1 + 0.24, 0, color, { ao: 0.95 });
  }
}

/** Cargo box with accent band; spans x0 (front) .. x1 (rear). */
function cargoBox(b: GeoBuilder, x0: number, x1: number, width: number, y0: number, y1: number, accent: string) {
  const len = x0 - x1;
  const cx = (x0 + x1) / 2;
  b.rbox(len, y1 - y0, width, 0.14, cx, (y0 + y1) / 2, 0, P.truckWhite, { ao: 0.9, top: 0.97 });
  // accent band low on both sides
  b.box(len * 0.995, 0.34, width + 0.02, cx, y0 + 0.42, 0, accent);
  // rear door seam and frame
  b.box(0.05, (y1 - y0) * 0.92, width * 0.94, x1 - 0.005, (y0 + y1) / 2, 0, P.truckGrey);
  b.box(0.06, (y1 - y0) * 0.9, 0.05, x1 - 0.02, (y0 + y1) / 2, 0, '#b9c1cf');
  for (const s of [-1, 1]) b.box(0.05, 0.16, 0.22, x1 - 0.03, y0 + 0.25, s * width * 0.38, P.taillight);
  // underride guard
  b.box(0.12, 0.12, width * 0.9, x1 + 0.1, y0 - 0.32, 0, P.truckDark);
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
  if (kind === 'semi') {
    const t = new GeoBuilder();
    const fo = spec.frontOverhang;
    cab(t, fo, -1.75, width, 0.95, 3.15, cabColor, true);
    // chassis rails & fifth wheel
    t.box(spec.links[0]! + 1.6, 0.32, 1.1, -(spec.links[0]! + 1.6) / 2 + 0.2, 0.78, 0, P.truckDark);
    t.cyl(0.62, 0.62, 0.12, 16, -spec.links[0]!, 1.02, 0, '#3a4150');
    // fuel tanks
    for (const s of [-1, 1]) t.cyl(0.32, 0.32, 1.1, 12, -1.9, 0.72, s * 0.95, P.truckGrey, { rz: Math.PI / 2 });
    wheels(t, 0, track);
    wheels(t, -spec.links[0]! + 0.55, track, WHEEL_R, true);
    wheels(t, -spec.links[0]! - 0.55, track, WHEEL_R, true);
    const tr = new GeoBuilder();
    const front = 1.25;
    const rear = -(spec.links[1]! + spec.rearOverhang);
    cargoBox(tr, front, rear, width, 1.3, 4.05, accent);
    tr.box(spec.links[1]! + 1.2, 0.26, 1.0, rear / 2 + 0.2, 1.12, 0, P.truckDark);
    // landing gear
    for (const s of [-1, 1]) tr.box(0.14, 0.95, 0.14, -1.6, 0.6, s * 0.85, P.truckDark);
    tr.box(0.5, 0.08, 0.3, -1.6, 0.12, 0.85, P.truckDark);
    tr.box(0.5, 0.08, 0.3, -1.6, 0.12, -0.85, P.truckDark);
    wheels(tr, -spec.links[1]! + 0.55, track, WHEEL_R, true);
    wheels(tr, -spec.links[1]! - 0.55, track, WHEEL_R, true);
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
    cab(b, fo, cabBack, width, van ? 0.7 : 0.82, van ? 2.55 : 2.95, cabColor, false);
    b.box(wb + spec.rearOverhang + 0.4, 0.3, 1.05, (rear + fo) / 2 - 0.2, 0.62, 0, P.truckDark);
    cargoBox(b, cabBack - 0.08, rear, width, van ? 0.85 : 1.0, van ? 3.0 : 3.55, accent);
    wheels(b, 0, track, van ? 0.42 : WHEEL_R);
    wheels(b, -wb, track, van ? 0.42 : WHEEL_R, !van);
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

let forkliftCache: { body: THREE.BufferGeometry; carriage: THREE.BufferGeometry } | null = null;

export function forkliftGeometries(): { body: THREE.BufferGeometry; carriage: THREE.BufferGeometry } {
  if (forkliftCache) return forkliftCache;
  const b = new GeoBuilder();
  // chassis and body
  b.rbox(1.55, 0.72, 1.12, 0.16, -0.18, 0.64, 0, P.forkliftYellow, { ao: 0.78 });
  b.rbox(0.62, 0.86, 1.16, 0.14, -0.92, 0.72, 0, P.forkliftDark, { ao: 0.85 });
  b.box(0.5, 0.1, 1.0, -0.15, 1.04, 0, P.forkliftOrange);
  // seat and steering
  b.rbox(0.42, 0.38, 0.5, 0.08, -0.38, 1.24, 0, P.forkliftSeat);
  b.rbox(0.12, 0.5, 0.42, 0.04, -0.6, 1.42, 0, P.forkliftSeat);
  b.cyl(0.03, 0.03, 0.45, 6, 0.2, 1.26, 0, P.forkliftDark, { rz: -0.5 });
  b.cyl(0.16, 0.16, 0.04, 12, 0.08, 1.48, 0, P.forkliftDark, { rz: -0.5 });
  // overhead guard
  for (const [x, z] of [
    [0.42, 0.5],
    [0.42, -0.5],
    [-0.78, 0.5],
    [-0.78, -0.5],
  ] as const) {
    b.box(0.07, 1.15, 0.07, x, 1.62, z, P.forkliftDark);
  }
  b.box(1.32, 0.06, 1.08, -0.18, 2.22, 0, P.forkliftDark);
  for (let k = -2; k <= 2; k++) b.box(1.2, 0.07, 0.04, -0.18, 2.27, k * 0.2, P.forkliftDark);
  // mast
  for (const z of [-0.36, 0.36]) b.box(0.1, 2.3, 0.1, 0.7, 1.28, z, P.forkliftDark);
  b.box(0.1, 0.1, 0.82, 0.7, 2.4, 0, P.forkliftDark);
  b.box(0.1, 0.1, 0.82, 0.7, 0.24, 0, P.forkliftDark);
  // wheels
  for (const s of [-1, 1]) {
    b.cyl(0.3, 0.3, 0.26, 12, 0.38, 0.3, s * 0.5, P.tyre, { rx: Math.PI / 2 });
    b.cyl(0.25, 0.25, 0.24, 12, -0.82, 0.25, s * 0.48, P.tyre, { rx: Math.PI / 2 });
  }
  // hazard light mount
  b.box(0.12, 0.08, 0.12, -0.7, 2.3, 0, P.forkliftDark);
  const c = new GeoBuilder();
  c.box(0.08, 0.62, 0.84, 0.8, 0.33, 0, '#3a4150');
  for (const z of [-0.3, 0.3]) {
    c.box(1.12, 0.05, 0.12, 1.38, 0.03, z, P.fork);
    c.box(0.06, 0.55, 0.12, 0.84, 0.3, z, P.fork);
  }
  forkliftCache = { body: b.build(), carriage: c.build() };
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

/** Load sitting on a pallet (base top at y = 0.14). */
export function palletLoadGeometry(style: string): THREE.BufferGeometry {
  const hit = loadCache.get(style);
  if (hit) return hit;
  const b = new GeoBuilder();
  const y0 = 0.14;
  const white = '#ffffff';
  const tape = '#d9d0c4';
  switch (style) {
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
