/**
 * Surfaces of the buildings drawn in the same place. Two faces that face the
 * same way, lie in one plane and overlap fight over every pixel they share:
 * the depth test cannot tell them apart, so which one shows changes from pixel
 * to pixel and from frame to frame as the view moves, and the spot flickers
 * when the player zooms in (the warehouse wall tops did, once the roof lifted
 * away). The warehouse, the office block, the car park and the scenery are
 * built here as the game builds them, and every overlapping pair of coplanar
 * faces of different colours is a failure. Faces of one colour cannot be told
 * apart on screen, and blended decals (contact shadows, light pools, floor
 * numbers) never write depth, so neither counts.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { harness, type Harness } from './harness';
import { WarehouseLayer } from '../src/game/render/layers/warehouse';
import { ConveyorLayer } from '../src/game/render/layers/conveyors';
import { HubLayer } from '../src/game/render/layers/hub';
import { conveyorDocks, conveyorNet } from '../src/game/layout/conveyors';
import { SiteLayer } from '../src/game/render/layers/site';
import { ApronLayer } from '../src/game/render/layers/apron';
import { buildStaticWorld } from '../src/game/render/layers/staticWorld';
import { forkliftGeometries, shutterGeometry, shutterTop, tractorGeometry, truckGeometries, wheelGeometry, type WheelSpec } from '../src/game/render/models/vehicles';
import { vehicleMaterial } from '../src/game/render/geo';
import { litMaterial } from '../src/game/render/nightLights';
import { ownedEdge } from '../src/game/layout/siteLayout';
import { SITES } from '../src/game/config/sites';
import { TRUCK_SPECS } from '../src/game/config/vehicles';
import type { TruckKind, UpgradeId } from '../src/types/game';
import type { WarehouseSize } from '../src/game/config/warehouse';

type V3 = [number, number, number];
type V2 = [number, number];

interface Face {
  /** A triangle, or the quad its two triangles make up. */
  p: V3[];
  n: V3;
  /** Plane distance along the normal. */
  d: number;
  mesh: string;
  /** What the face would be shaded with: vertex colour, material colour, or a texture. */
  colour: string;
  rgb: V3 | null;
}

interface Overlap {
  a: string;
  b: string;
  area: number;
  n: V3;
  d: number;
  at: V3;
}

/** Faces of one colour (within a few steps of 255) shade the same, so a fight between them shows nothing. */
const SAME_COLOUR = 6;
/** Planes closer than this (m) count as one. */
const TOL = 0.0006;
/** Overlaps smaller than this (m²) are below a pixel at the closest zoom. */
const MIN_AREA = 0.002;

function path(o: THREE.Object3D): string {
  const names: string[] = [];
  for (let e: THREE.Object3D | null = o; e; e = e.parent) if (e.name) names.unshift(e.name);
  return names.join('/') || o.type;
}

/** Every face drawn with depth: opaque, visible and on the camera's layer. */
function facesOf(root: THREE.Object3D): Face[] {
  root.updateMatrixWorld(true);
  const out: Face[] = [];
  let index = 0;
  const inst = new THREE.Matrix4();
  root.traverse((o) => {
    const m = o as THREE.Mesh;
    if (!m.isMesh) return;
    const im = m as THREE.InstancedMesh;
    // instanced meshes are left out, except those marked to be checked (the dock gear: an instance a door), whose
    // every instance counts as a mesh of its own (one folded away at no size is skipped)
    if (im.isInstancedMesh && !im.userData.coplanarCheck) return;
    for (let e: THREE.Object3D | null = o; e; e = e.parent) if (!e.visible) return;
    const mat = (Array.isArray(m.material) ? m.material[0] : m.material) as THREE.MeshBasicMaterial | undefined;
    if (!mat || mat.transparent || !mat.depthWrite || !mat.visible || !(o.layers.mask & 1)) return;
    if (!im.isInstancedMesh) {
      faces(o, m, mat, o.matrixWorld.elements, `${path(o)}#${index++}`);
      return;
    }
    for (let i = 0; i < im.count; i++) {
      im.getMatrixAt(i, inst);
      if (Math.abs(inst.determinant()) < 1e-12) continue;
      faces(o, m, mat, inst.premultiply(o.matrixWorld).elements, `${path(o)}[${i}]#${index++}`);
    }
  });
  return out;

  function faces(o: THREE.Object3D, m: THREE.Mesh, mat: THREE.MeshBasicMaterial, e: THREE.Matrix4['elements'], mesh: string): void {
    const pos = m.geometry.attributes.position;
    if (!pos) return;
    const col = m.geometry.attributes.color;
    const idx = m.geometry.index;
    const world = (i: number): V3 => {
      const x = pos.getX(i);
      const y = pos.getY(i);
      const z = pos.getZ(i);
      return [e[0] * x + e[4] * y + e[8] * z + e[12], e[1] * x + e[5] * y + e[9] * z + e[13], e[2] * x + e[6] * y + e[10] * z + e[14]];
    };
    const count = idx ? idx.count : pos.count;
    const first = out.length;
    for (let t = 0; t + 2 < count; t += 3) {
      const ia = idx ? idx.getX(t) : t;
      const ib = idx ? idx.getX(t + 1) : t + 1;
      const ic = idx ? idx.getX(t + 2) : t + 2;
      const a = world(ia);
      const b = world(ib);
      const c = world(ic);
      const u: V3 = [b[0] - a[0], b[1] - a[1], b[2] - a[2]];
      const v: V3 = [c[0] - a[0], c[1] - a[1], c[2] - a[2]];
      const n: V3 = [u[1] * v[2] - u[2] * v[1], u[2] * v[0] - u[0] * v[2], u[0] * v[1] - u[1] * v[0]];
      const len = Math.hypot(...n);
      if (len < 1e-9) continue;
      n[0] /= len;
      n[1] /= len;
      n[2] /= len;
      let rgb: V3 | null = null;
      let colour: string;
      if (col && mat.vertexColors) {
        rgb = [0, 1, 2].map((k) => Math.round(((col.getComponent(ia, k) + col.getComponent(ib, k) + col.getComponent(ic, k)) / 3) * 255)) as V3;
        colour = rgb.join(',');
      } else if (mat.map) colour = `map:${mat.map.uuid.slice(0, 8)}`;
      else {
        rgb = [mat.color.r, mat.color.g, mat.color.b].map((x) => Math.round(x * 255)) as V3;
        colour = rgb.join(',');
      }
      out.push({ p: [a, b, c], n, d: n[0] * a[0] + n[1] * a[1] + n[2] * a[2], mesh, colour, rgb });
    }
    joinQuads(out, first);
    void o;
  }
}

const samePoint = (a: V3, b: V3) => Math.abs(a[0] - b[0]) < 1e-6 && Math.abs(a[1] - b[1]) < 1e-6 && Math.abs(a[2] - b[2]) < 1e-6;

/**
 * A box's side is two triangles on one diagonal; as one quad it can be seen to cover, or be covered by, the
 * matching side of the box against it, whichever way the other box's diagonal runs.
 */
function joinQuads(faces: Face[], from: number): void {
  let w = from;
  for (let r = from; r < faces.length; r++) {
    const a = faces[r]!;
    const b = faces[r + 1];
    if (b && a.colour === b.colour && Math.abs(a.d - b.d) < 1e-6 && a.n[0] * b.n[0] + a.n[1] * b.n[1] + a.n[2] * b.n[2] > 0.9999) {
      const shared = a.p.filter((p) => b.p.some((q) => samePoint(p, q)));
      if (shared.length === 2) {
        const ra = a.p.find((p) => !shared.some((q) => samePoint(p, q)))!;
        const rb = b.p.find((p) => !shared.some((q) => samePoint(p, q)))!;
        faces[w++] = { ...a, p: [ra, shared[0]!, rb, shared[1]!] };
        r++;
        continue;
      }
    }
    faces[w++] = a;
  }
  faces.length = w;
}

function sameColour(a: Face, b: Face): boolean {
  if (a.colour === b.colour) return true;
  if (!a.rgb || !b.rgb) return false;
  return Math.max(Math.abs(a.rgb[0] - b.rgb[0]), Math.abs(a.rgb[1] - b.rgb[1]), Math.abs(a.rgb[2] - b.rgb[2])) <= SAME_COLOUR;
}

const area2 = (poly: V2[]): number => {
  let s = 0;
  for (let i = 0; i < poly.length; i++) {
    const p = poly[i]!;
    const q = poly[(i + 1) % poly.length]!;
    s += p[0] * q[1] - q[0] * p[1];
  }
  return s / 2;
};

/** The part of `subject` inside the convex `clip` (Sutherland–Hodgman). */
function clipPoly(subject: V2[], clip: V2[]): V2[] {
  let out = subject;
  const ccw = area2(clip) > 0;
  for (let i = 0; i < clip.length && out.length; i++) {
    const A = clip[i]!;
    const B = clip[(i + 1) % clip.length]!;
    const side = (p: V2) => {
      const s = (B[0] - A[0]) * (p[1] - A[1]) - (B[1] - A[1]) * (p[0] - A[0]);
      return ccw ? s : -s;
    };
    const inp = out;
    out = [];
    for (let j = 0; j < inp.length; j++) {
      const P = inp[j]!;
      const Q = inp[(j + 1) % inp.length]!;
      const sp = side(P);
      const sq = side(Q);
      if (sp >= 0) out.push(P);
      if (sp >= 0 !== sq >= 0) {
        const t = sp / (sp - sq);
        out.push([P[0] + (Q[0] - P[0]) * t, P[1] + (Q[1] - P[1]) * t]);
      }
    }
  }
  return out;
}

const planeKey = (n: V3, d: number, shift = 0) => `${Math.round(n[0] * 200)}:${Math.round(n[1] * 200)}:${Math.round(n[2] * 200)}:${Math.round(d / TOL) + shift}`;

function byPlane(faces: Face[]): Map<string, Face[]> {
  const buckets = new Map<string, Face[]>();
  for (const f of faces) {
    const k = planeKey(f.n, f.d);
    let list = buckets.get(k);
    if (!list) buckets.set(k, (list = []));
    list.push(f);
  }
  return buckets;
}

interface Flat {
  poly: V2[];
  x0: number;
  x1: number;
  y0: number;
  y1: number;
}

/** A face's outline in its plane, with the plane's dominant axis dropped. */
function flatten(f: Face, n: V3): Flat {
  const abs = n.map(Math.abs);
  const drop = abs[0]! > abs[1]! && abs[0]! > abs[2]! ? 0 : abs[1]! > abs[2]! ? 1 : 2;
  const ax = [0, 1, 2].filter((i) => i !== drop) as [number, number];
  const poly = f.p.map((p) => [p[ax[0]], p[ax[1]]] as V2);
  const xs = poly.map((p) => p[0]);
  const ys = poly.map((p) => p[1]);
  return { poly, x0: Math.min(...xs), x1: Math.max(...xs), y0: Math.min(...ys), y1: Math.max(...ys) };
}

const apart = (a: Flat, b: Flat) => a.x1 <= b.x0 + 1e-4 || b.x1 <= a.x0 + 1e-4 || a.y1 <= b.y0 + 1e-4 || b.y1 <= a.y0 + 1e-4;

/**
 * Without the faces lying flat against a bigger face that looks the other way: the end of a wall inside the
 * next wall, a block's top under the block on it. Nothing can see them, so they fight with nothing.
 */
function exposed(faces: Face[]): Face[] {
  const buckets = byPlane(faces);
  return faces.filter((f) => {
    const back: V3 = [-f.n[0], -f.n[1], -f.n[2]];
    const covers = [-1, 0, 1].flatMap((s) => buckets.get(planeKey(back, -f.d, s)) ?? []);
    if (!covers.length) return true;
    const me = flatten(f, f.n);
    const area = Math.abs(area2(me.poly));
    return !covers.some((g) => {
      if (Math.abs(g.d + f.d) > TOL) return false;
      const other = flatten(g, f.n);
      return !apart(me, other) && Math.abs(area2(clipPoly(me.poly, other.poly))) >= area * 0.999;
    });
  });
}

/** Overlapping, coplanar, same-facing faces of different colours, grouped by the pair of meshes and colours. */
function overlaps(all: Face[]): Overlap[] {
  // the camera is always above, so faces looking down are never seen
  const buckets = byPlane(exposed(all).filter((f) => f.n[1] >= -0.5));
  const found = new Map<string, Overlap>();
  for (const [k, list] of buckets) {
    const n = list[0]!.n;
    const faces = list.concat(buckets.get(planeKey(n, list[0]!.d, 1)) ?? []);
    const flat = faces.map((f) => flatten(f, n));
    for (let i = 0; i < list.length; i++) {
      for (let j = i + 1; j < faces.length; j++) {
        const A = list[i]!;
        const B = faces[j]!;
        if (Math.abs(A.d - B.d) > TOL || sameColour(A, B) || apart(flat[i]!, flat[j]!)) continue;
        const area = Math.abs(area2(clipPoly(flat[i]!.poly, flat[j]!.poly)));
        if (area < 1e-5) continue;
        const id = `${A.mesh} (${A.colour}) × ${B.mesh} (${B.colour}) ${k}`;
        let o = found.get(id);
        if (!o) {
          const at = [0, 1, 2].map((q) => Math.round((A.p.reduce((sum, p) => sum + p[q]!, 0) / A.p.length) * 100) / 100) as V3;
          found.set(id, (o = { a: `${A.mesh} (${A.colour})`, b: `${B.mesh} (${B.colour})`, area: 0, n: n.map((x) => Math.round(x * 100) / 100) as V3, d: Math.round(A.d * 1000) / 1000, at }));
        }
        o.area += area;
      }
    }
  }
  return [...found.values()].filter((o) => o.area >= MIN_AREA).sort((x, y) => y.area - x.area);
}

function describe(found: Overlap[]): string {
  return found.map((o) => `  ${o.area.toFixed(3)} m² facing ${JSON.stringify(o.n)} at ${JSON.stringify(o.at)}: ${o.a} × ${o.b}`).join('\n');
}

/** The whole site as drawn: scenery, the warehouse with its decor and conveyors, and the office block and car park. */
function scene(h: Harness, decor: { sorter: boolean; breakroom: number }, office: number, carPark: number): THREE.Group {
  const s = h.s;
  const L = h.L();
  const root = new THREE.Group();
  root.add(buildStaticWorld(s.siteId));
  const warehouse = new WarehouseLayer();
  const belts = conveyorDocks(s.docks);
  const outbound = Object.values(s.docks)
    .filter((d) => !d.conveyor && d.mode === 'outbound')
    .map((d) => d.id);
  warehouse.setDecor({ ...decor, conveyors: belts, outbound }, L, s.siteId);
  warehouse.sync(L, s.siteId, ownedEdge(s));
  root.add(warehouse.group);
  const conveyors = new ConveyorLayer();
  conveyors.sync(conveyorNet(L, belts), L);
  root.add(conveyors.group);
  const site = new SiteLayer();
  site.sync(s.siteId, office, carPark);
  root.add(site.group);
  const apron = new ApronLayer();
  apron.sync(L);
  root.add(apron.group);
  return root;
}

function grown(upgrades: UpgradeId[]): Harness {
  const h = harness();
  h.s.progress.level = 6;
  for (const u of upgrades) {
    h.s.economy.cash += 200000;
    h.cmd.purchaseUpgrade(u);
  }
  return h;
}

test('nothing on a fully grown site is drawn twice in one plane', () => {
  const h = grown(['extraDock', 'extraDock', 'expandedStorage', 'expandedStorage', 'sortingArea', 'automatedSorting', 'coldRoom']);
  assert.equal(h.L().docks.length, 5);
  assert.ok(h.L().sortingArea && h.L().coldRoom, 'the sorting area and cold room are built');
  assert.ok(conveyorDocks(h.s.docks).length > 0, 'with a conveyor');
  const faces = facesOf(scene(h, { sorter: true, breakroom: 2 }, 3, 2));
  assert.ok(faces.length > 20000, `${faces.length} faces`);
  const found = overlaps(faces);
  assert.equal(found.length, 0, `coplanar overlaps:\n${describe(found)}`);
});

test('nothing on a site still growing into its building is drawn twice in one plane', () => {
  for (const size of [1, 2] as WarehouseSize[]) {
    const h = harness({ start: 'unit' });
    h.s.building = { size, expansions: 0 };
    const office = size - 1;
    const found = overlaps(facesOf(scene(h, { sorter: false, breakroom: office }, office, office)));
    assert.equal(found.length, 0, `size ${size}: coplanar overlaps:\n${describe(found)}`);
  }
});

test('nothing at a parcel hub is drawn twice in one plane', () => {
  // the hub's building at the distribution centre's size, grown, with its loop sorter, chute bank dressing and cage park
  const h = harness({ start: 'unit' });
  h.s.progress.level = 6;
  h.s.building = { ...h.s.building!, size: 3 };
  for (const u of ['extraDock', 'extraDock', 'inboundDock', 'inboundDock', 'expandedStorage', 'coldRoom'] as UpgradeId[]) {
    h.s.economy.cash += 200000;
    h.cmd.purchaseUpgrade(u);
  }
  const L = h.L();
  assert.ok(L.hub && L.sort, 'a hub with its chute bank');
  assert.ok(conveyorDocks(h.s.docks).length >= 2, 'with its inbound doors');
  const root = scene(h, { sorter: false, breakroom: 2 }, 2, 2);
  const hub = new HubLayer();
  hub.sync(L, conveyorNet(L, conveyorDocks(h.s.docks)));
  root.add(hub.group);
  const found = overlaps(facesOf(root));
  assert.equal(found.length, 0, `coplanar overlaps:
${describe(found)}`);
});

test('nothing in any site’s scenery is drawn twice in one plane', () => {
  for (const site of SITES) {
    const found = overlaps(facesOf(buildStaticWorld(site.id)));
    assert.equal(found.length, 0, `${site.id}: coplanar overlaps:\n${describe(found)}`);
  }
});

test('no vehicle is drawn twice in one plane', () => {
  const root = new THREE.Group();
  let x = 0;
  const add = (geo: THREE.BufferGeometry | null, name: string, material: THREE.Material = vehicleMaterial()) => {
    if (!geo) return;
    const m = new THREE.Mesh(geo, material);
    m.name = name;
    m.position.x = x;
    root.add(m);
  };
  // the wheels are instanced by the vehicle layer; here each sits on its axle as a mesh of its own, against the body
  const addWheels = (wheels: readonly WheelSpec[], name: string) => {
    for (const w of wheels) {
      const m = new THREE.Mesh(wheelGeometry(w.r, w.w), vehicleMaterial());
      m.name = `${name} wheel`;
      m.position.set(x + w.x, w.r, w.z);
      root.add(m);
    }
  };
  const forklift = forkliftGeometries();
  add(forklift.body, 'forklift');
  add(forklift.carriage, 'forklift carriage');
  // the mast pivots at the foot of its uprights (render/forkliftPose.ts); here it stands upright, as it does empty
  add(forklift.mast, 'forklift mast');
  root.children[root.children.length - 1]!.position.set(x + 0.7, 0.24, 0);
  add(forklift.lamps, 'forklift lamps', litMaterial({ vertexColors: true }));
  addWheels(forklift.wheels, 'forklift');
  x += 30;
  const tractor = tractorGeometry();
  add(tractor.body, 'tractor');
  addWheels(tractor.wheels, 'tractor');
  for (const kind of Object.keys(TRUCK_SPECS) as TruckKind[]) {
    x += 30;
    const t = truckGeometries(kind, '#e14b3f', kind === 'box');
    add(t.body, `${kind} body`);
    addWheels(t.wheels, `${kind} body`);
    // the roller shutter, shut, hanging from the top of the rear opening of the part that carries the box
    if (kind !== 'semi') {
      add(shutterGeometry(kind), `${kind} shutter`);
      root.children[root.children.length - 1]!.position.y = shutterTop(kind);
    }
    x += 15; // the trailer is drawn behind the cab, on its own pivot
    add(t.trailer, `${kind} trailer`);
    addWheels(t.trailerWheels, `${kind} trailer`);
    if (kind === 'semi') {
      add(shutterGeometry(kind), `${kind} shutter`);
      root.children[root.children.length - 1]!.position.y = shutterTop(kind);
    }
  }
  const found = overlaps(facesOf(root));
  assert.equal(found.length, 0, `coplanar overlaps:\n${describe(found)}`);
});
