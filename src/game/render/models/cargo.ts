/**
 * Cargo: the wooden pallet, what stands on it for each load style, the roll
 * cages that mail and parcels travel in, and the pieces that ride the
 * conveyors. A load is drawn in near-whites and greys so the pallet layer can
 * tint the whole of it with its product's colour (an instance colour
 * multiplies the vertex colours): a strip of tape is drawn darker than the
 * box, a label lighter. The same builders dress the empty pallet stacks and the
 * cartons on the benches around the site, given a `tint` of their own.
 */
import type * as THREE from 'three';
import { GeoBuilder } from '../geo';
import { P, shade } from '../palette';

const WHITE = '#ffffff';
/** Cardboard, before the product's colour: a little under white, so a label shows lighter on it. */
const CARD = '#e8e4dc';
const TAPE = '#c4b9a6';
const INK = '#4a4a4a';

/** Two colours multiplied, as an instance colour tints vertex colours. */
export function mul(a: string, b: string): string {
  const x = parseInt(a.slice(1), 16);
  const y = parseInt(b.slice(1), 16);
  const ch = (s: number) => Math.round((((x >> s) & 255) * ((y >> s) & 255)) / 255);
  return `#${((ch(16) << 16) | (ch(8) << 8) | ch(0)).toString(16).padStart(6, '0')}`;
}

/** The top of a pallet's deck above its origin: its load stands here. */
export const PALLET_TOP = 0.14;

/**
 * A wooden pallet, 1.2 × 1.0 m, built the way a Euro pallet is: three bottom boards, nine blocks on them, three
 * stringers across the blocks and five deck boards (wide, narrow, wide, narrow, wide) on top, at y .. y + PALLET_TOP.
 */
export function pallet(b: GeoBuilder, x: number, y: number, z: number): void {
  const wood = P.palletWood;
  const light = shade(wood, 1.07);
  for (const dz of [-0.42, 0, 0.42]) b.box(1.2, 0.025, 0.1, x, y + 0.0125, z + dz, shade(wood, 0.94));
  for (const dz of [-0.42, 0, 0.42]) for (const dx of [-0.52, 0, 0.52]) b.box(0.145, 0.063, 0.145, x + dx, y + 0.0565, z + dz, P.palletWoodDark);
  for (const dx of [-0.52, 0, 0.52]) b.box(0.145, 0.022, 1.0, x + dx, y + 0.099, z, shade(wood, 0.9));
  const deck: [number, number][] = [
    [-0.42, 0.15],
    [-0.215, 0.1],
    [0, 0.15],
    [0.215, 0.1],
    [0.42, 0.15],
  ];
  deck.forEach(([dz, w], i) => b.box(1.2, 0.03, w, x, y + 0.125, z + dz, i % 2 ? light : wood, { top: 1.03 }));
}

let baseGeo: THREE.BufferGeometry | null = null;

/** The instanced pallet (origin on the ground under its middle). */
export function palletBaseGeometry(): THREE.BufferGeometry {
  if (!baseGeo) {
    const b = new GeoBuilder();
    pallet(b, 0, 0, 0);
    baseGeo = b.build();
  }
  return baseGeo;
}

/**
 * A carton standing on y: the box, a strip of tape over its flaps and, with `label`, a shipping label with a
 * barcode on its +x face. `tint` colours it for a carton drawn on its own (the instanced loads are tinted later).
 */
export function carton(b: GeoBuilder, w: number, h: number, d: number, x: number, y: number, z: number, tint?: string, label = false): void {
  const c = (hex: string) => (tint ? mul(hex, tint) : hex);
  b.box(w, h, d, x, y + h / 2, z, c(CARD), { top: 1 });
  b.box(w + 0.004, 0.006, Math.min(0.09, d * 0.2), x, y + h + 0.003, z, c(TAPE));
  if (label) {
    const lx = x + w / 2;
    b.box(0.004, h * 0.26, Math.min(0.16, d * 0.34), lx + 0.002, y + h * 0.56, z, c(WHITE));
    for (const dy of [-0.025, 0.02]) b.box(0.003, 0.012, Math.min(0.11, d * 0.24), lx + 0.0055, y + h * 0.56 + dy, z, c(INK));
  }
}

/** A plastic crate standing on y: ribbed long sides, a handle slot in each end and a rim round the top. */
function crate(b: GeoBuilder, x: number, y: number, z: number, c: (hex: string) => string): void {
  const w = 0.55;
  const h = 0.3;
  const d = 0.46;
  b.box(w, h, d, x, y + h / 2, z, c('#dfe5ff'));
  b.box(w + 0.02, 0.04, d + 0.02, x, y + h - 0.015, z, c(WHITE));
  for (const s of [-1, 1]) {
    for (const dx of [-0.17, 0, 0.17]) b.box(0.03, h - 0.1, 0.012, x + dx, y + h / 2 - 0.03, z + s * (d / 2 + 0.006), c('#cdd5f0'));
    b.box(0.012, 0.05, 0.16, x + s * (w / 2 + 0.006), y + h - 0.1, z, c('#5a6480'));
  }
}

/** A steel drum standing on y: the body, its chimes top and bottom, two rolling hoops, the bungs and a hazard label. */
function drum(b: GeoBuilder, x: number, y: number, z: number, c: (hex: string) => string): void {
  b.cyl(0.25, 0.25, 0.88, 14, x, y + 0.44, z, c(WHITE));
  b.cyl(0.265, 0.265, 0.03, 14, x, y + 0.015, z, c('#e4e8ef'));
  b.cyl(0.265, 0.265, 0.03, 14, x, y + 0.87, z, c('#e4e8ef'));
  for (const hy of [0.3, 0.6]) b.cyl(0.258, 0.258, 0.035, 14, x, y + hy, z, c('#c9ced8'));
  b.cyl(0.035, 0.035, 0.02, 8, x + 0.12, y + 0.895, z, c('#7d879a'));
  b.cyl(0.025, 0.025, 0.02, 8, x - 0.12, y + 0.895, z + 0.04, c('#7d879a'));
  b.box(0.008, 0.2, 0.16, x + 0.254, y + 0.45, z, c(WHITE));
  b.box(0.006, 0.085, 0.085, x + 0.262, y + 0.45, z, c('#3a3a3a'), { rx: Math.PI / 4 });
}

/** A hard hat lying on y, its peak turned `ry` round. */
function helmet(b: GeoBuilder, x: number, y: number, z: number, ry: number, c: (hex: string) => string): void {
  const shell = c('#fff1b8');
  b.sphere(0.165, x, y + 0.07, z, shell, 10, 6, { top: 1 });
  b.cyl(0.19, 0.19, 0.02, 14, x, y + 0.03, z, shell);
  b.box(0.07, 0.02, 0.12, x + 0.2 * Math.cos(ry), y + 0.03, z - 0.2 * Math.sin(ry), shell, { ry });
}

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

/**
 * The load of one pallet standing on a pallet at (x, y, z), by style: cartons, plastic crates, a stretch-wrapped
 * stack of water with its corner boards and straps, drums, insulated frozen-food boxes, cartons of helmets with a
 * couple on top; mail and parcels come in a roll cage of their own instead. Without a `tint` the goods are drawn
 * near-white for the pallet layer to colour; the cages are always in their own colours.
 */
export function loadInto(b: GeoBuilder, style: string, x: number, y: number, z: number, tint?: string): void {
  const c = (hex: string) => (tint ? mul(hex, tint) : hex);
  const y0 = y + PALLET_TOP;
  switch (style) {
    case 'mailbags': {
      // grey post sacks tied at the neck, two layers of four, a little out of line like real sacks, a tag on some
      rollCage(b);
      const sack = ['#e7eaf1', '#d5dae4', '#eef0f5', '#cfd5e1'];
      let k = 0;
      for (let l = 0; l < 2; l++)
        for (const sx of [-0.25, 0.25])
          for (const sz of [-0.19, 0.19]) {
            const sy = CAGE.base + 0.22 + l * 0.44;
            const j = (k % 3) * 0.02 - 0.02;
            b.rbox(0.46, 0.42, 0.34, 0.15, sx + j, sy, sz - j, sack[k % sack.length]!);
            b.cyl(0.045, 0.06, 0.08, 8, sx + j, sy + 0.24, sz - j, '#8d96a8');
            if (k % 3 === 1) b.box(0.05, 0.07, 0.012, sx + j + 0.12, sy + 0.02, sz - j + 0.176, '#f2c230');
            k++;
          }
      b.box(0.3, 0.02, 0.2, 0.25, CAGE.base + 0.89, 0.19, '#e14b3f'); // a priority label on one sack
      break;
    }
    case 'parcels': {
      // a cage of parcels of every size, brown boxes and white mailers, address labels facing out, fragile tape on a few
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
      boxes.forEach(([bw, bh, bd, bx, by, bz], i) => {
        const yc = CAGE.base + by + bh / 2;
        b.box(bw, bh, bd, bx, yc, bz, brown[i % brown.length]!, { top: 1 });
        if (i % 2 === 0) b.box(0.14, 0.1, 0.012, bx, yc, bz + bd / 2 + 0.006, '#ffffff'); // address label
        else b.box(bw + 0.005, 0.04, 0.06, bx, yc + bh / 2 - 0.01, bz, '#d9d0c4'); // tape over the top
        if (i % 4 === 1) b.box(bw + 0.006, 0.03, 0.012, bx, yc - bh * 0.2, bz + bd / 2 + 0.006, '#e14b3f'); // fragile tape
      });
      break;
    }
    case 'crates':
      for (let l = 0; l < 3; l++) for (const sx of [-0.29, 0.29]) for (const sz of [-0.24, 0.24]) crate(b, x + sx, y0 + 0.02 + l * 0.33, z + sz, c);
      break;
    case 'wrapped':
      // trays of bottles under stretch wrap: the caps show through the top, corner boards and two straps hold it
      b.rbox(1.16, 0.95, 0.96, 0.08, x, y0 + 0.48, z, c('#f2f8ff'), { top: 0.98 });
      for (let i = 0; i < 4; i++) for (let j = 0; j < 3; j++) b.cyl(0.07, 0.07, 0.06, 6, x - 0.42 + i * 0.28, y0 + 0.98, z - 0.3 + j * 0.3, c('#3a6ce8'));
      for (const sx of [-1, 1]) for (const sz of [-1, 1]) b.box(0.06, 0.93, 0.06, x + sx * 0.555, y0 + 0.475, z + sz * 0.455, c('#d9cbb0'));
      for (const sy of [0.3, 0.66]) b.box(1.18, 0.03, 0.98, x, y0 + sy, z, c('#5f6a80'));
      break;
    case 'drums':
      for (const sx of [-0.29, 0.29]) for (const sz of [-0.24, 0.24]) drum(b, x + sx, y0, z + sz, c);
      break;
    case 'frozen':
      // insulated boxes with a lid, a blue band and a snowflake on it
      for (let l = 0; l < 2; l++)
        for (const sx of [-0.29, 0.29])
          for (const sz of [-0.24, 0.24]) {
            const by = y0 + l * 0.48;
            b.box(0.56, 0.46, 0.46, x + sx, by + 0.23, z + sz, c('#f7faff'));
            b.box(0.58, 0.06, 0.48, x + sx, by + 0.435, z + sz, c('#e6edf9'));
            b.box(0.572, 0.08, 0.472, x + sx, by + 0.14, z + sz, c(P.frozenBand));
            for (const a of [-1, 1]) b.box(0.006, 0.1, 0.016, x + sx + 0.291, by + 0.14, z + sz, c(WHITE), { rx: (a * Math.PI) / 4 });
          }
      break;
    case 'helmets':
      for (let l = 0; l < 2; l++)
        for (const sx of [-0.29, 0.29])
          for (const sz of [-0.24, 0.24]) carton(b, 0.55, 0.42, 0.45, x + sx + (l ? 0.01 : -0.01), y0 + l * 0.44, z + sz, tint ?? undefined, l === 1 && sz > 0);
      helmet(b, x + 0.2, y0 + 0.88, z + 0.05, 0.4, c);
      helmet(b, x - 0.25, y0 + 0.88, z - 0.12, -2.2, c);
      break;
    default: // cartons
      for (let l = 0; l < 2; l++)
        for (const sx of [-0.29, 0.29])
          for (const sz of [-0.24, 0.24]) {
            const jitter = ((sx * 7 + sz * 13 + l * 5) % 1) * 0.03;
            carton(b, 0.55, 0.44, 0.45, x + sx + jitter, y0 + l * 0.46, z + sz - jitter, tint ?? undefined, (l + (sx > 0 ? 1 : 0) + (sz > 0 ? 1 : 0)) % 2 === 0);
          }
      break;
  }
}

const loadCache = new Map<string, THREE.BufferGeometry>();

/** The instanced load of a style, standing on a pallet at the origin (near-white: the pallet layer tints it). */
export function palletLoadGeometry(style: string): THREE.BufferGeometry {
  const hit = loadCache.get(style);
  if (hit) return hit;
  const b = new GeoBuilder();
  loadInto(b, style, 0, 0, 0);
  const g = b.build();
  loadCache.set(style, g);
  return g;
}

/**
 * A unit piece that rides the conveyors, a metre each way, scaled to size and tinted by the conveyor layer: a post
 * sack tied at the neck, a parcel taped both ways with an address label, or a carton with tape and a label.
 */
export function conveyorPieceGeometry(kind: 'sack' | 'parcel' | 'carton'): THREE.BufferGeometry {
  const b = new GeoBuilder();
  if (kind === 'sack') {
    b.rbox(1, 1, 1, 0.38, 0, 0.5, 0, '#f4f4f4');
    b.cyl(0.11, 0.15, 0.14, 8, 0, 1.03, 0, '#8d96a8');
  } else {
    b.box(1, 1, 1, 0, 0.5, 0, '#ececec', { top: 1.06 });
    b.box(1.002, 0.06, 0.22, 0, 0.98, 0, kind === 'parcel' ? '#d2c8ba' : '#dcd5c8');
    if (kind === 'parcel') b.box(0.22, 0.06, 1.002, 0, 0.985, 0, '#d2c8ba');
    b.box(0.012, 0.3, 0.42, 0.506, 0.55, 0, WHITE);
    b.box(0.008, 0.05, 0.3, 0.514, 0.5, 0, INK);
  }
  return b.build();
}
