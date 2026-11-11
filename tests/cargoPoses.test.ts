/**
 * What the cargo, the people at their posts and the forklifts' masts show, each from the game's own state:
 *
 *  - a pallet's look comes from its own variation seed (the same wherever it goes), and a part-used one shows fewer of
 *    its pieces, never more than a full one;
 *  - the load of a truck standing open at a dock is drawn in its load space, each pallet once, keeping its place as
 *    pallets come off or go on, and not at all while the shutter is down or the truck is on the move;
 *  - a dock checker holds a tablet while a truck is docked and turns to scan a pallet a forklift is handling at the
 *    door; a sorter scans, labels and confirms in step with the sort's own timer;
 *  - a forklift's mast tilts back while it carries a load, in sim time (a pause holds it), and the pallet goes with it;
 *  - standing water shows only while the yard is wet, as strongly as it is, and none under snow.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { LOAD_LOOKS, loadLook, loadPieces } from '../src/game/render/models/cargo';
import { PalletLayer, loadOf, truckCargoSpot } from '../src/game/render/layers/pallets';
import { LOAD_SPACE } from '../src/game/render/models/vehicles';
import { turnTowards, workPose } from '../src/game/render/layers/people';
import { MAST, MastTilts, mastTarget, tiltedForkPoint } from '../src/game/render/forkliftPose';
import { setGroundWeather, wetDecalMaterial } from '../src/game/render/geo';
import { puddleTexture } from '../src/game/render/textures';
import { buildYardWear } from '../src/game/render/yardWear';
import { PRODUCTS } from '../src/data/products';
import { STAFF } from '../src/game/config/staff';
import { sortPace } from '../src/game/systems/staffSystem';
import { DOCK_WALL_Z } from '../src/game/layout/siteLayout';
import type { Truck } from '../src/types/game';
import type * as THREE from 'three';

test('a pallet keeps its look wherever it goes, and a part-used one shows fewer of its pieces', () => {
  for (const p of PRODUCTS) {
    const n = LOAD_LOOKS[p.style] ?? 1;
    for (const v of [0, 0.2, 0.5, 0.8, 0.9999, 1]) {
      const look = loadLook(p.style, v);
      assert.ok(look >= 0 && look < n, `${p.sku}: look ${look} of ${n}`);
      assert.equal(loadLook(p.style, v), look, 'the same seed, the same look');
    }
    const full = loadOf(p.style, 0.3, 1);
    assert.equal(full.pieces, Infinity, `${p.sku}: a full pallet shows its whole load`);
    const all = loadPieces(p.style, full.look);
    if (all === null) continue;
    let last = 0;
    for (const f of [0.05, 0.25, 0.5, 0.75, 0.99]) {
      const part = loadOf(p.style, 0.3, f);
      const shown: number = part.pieces === Infinity ? all : part.pieces;
      assert.ok(shown >= 1 && shown <= all && shown >= last, `${p.sku} at ${f}: ${shown} of ${all}`);
      last = shown;
    }
  }
  // wrapped water is drawn shorter instead; a cage or a machine always whole
  assert.equal(loadOf('wrapped', 0.1, 0.5).squash, 0.5);
  assert.equal(loadOf('mailbags', 0.1, 0.5).pieces, Infinity);
  assert.equal(loadOf('machinery', 0.9, 0.2).pieces, Infinity);
});

/** A docked truck of the new site, open, with `n` pallets aboard (made from the site's own stock). */
function openTruck(): { h: ReturnType<typeof harness>; t: Truck } {
  const h = harness();
  quiet(h.s);
  const t = Object.values(h.s.trucks).find((x) => x.assignedDock && ['loading', 'unloading', 'waiting'].includes(x.status))!;
  t.doors = 1;
  return { h, t };
}

test('the load of a truck standing open at a dock is drawn in its load space, each pallet in its place as others come off', () => {
  const { h, t } = openTruck();
  const s = h.s;
  assert.ok(t.cargo.length > 0, 'the truck at the door has a load');
  const ls = LOAD_SPACE[t.kind];
  const spots = new Map(t.cargo.map((id) => [id, truckCargoSpot(t, id)!]));
  for (const [id, at] of spots) {
    assert.ok(at, `${id} is drawn`);
    assert.ok(Math.abs(at.y - (ls.bed + 0.006)) < 1e-9, 'on the trailer floor');
    assert.ok(at.z > DOCK_WALL_Z, 'outside the wall, in the trailer');
  }
  const keys = [...spots.values()].map((p) => `${p.x.toFixed(3)},${p.z.toFixed(3)}`);
  assert.equal(new Set(keys).size, keys.length, 'no two pallets in one place');
  // a delivery's pallets come off from the rear: the rest stay where they are
  if (t.direction === 'inbound' && t.cargo.length > 1) {
    const first = t.cargo.shift()!;
    for (const id of t.cargo) {
      const now = truckCargoSpot(t, id)!;
      const was = spots.get(id)!;
      assert.ok(Math.hypot(now.x - was.x, now.z - was.z) < 1e-9, `${id} kept its place after ${first} came off`);
    }
  }
  // the shutter down, or the truck moving: nothing drawn
  t.doors = 0;
  assert.equal(truckCargoSpot(t, t.cargo[0]!), null);
  t.doors = 1;
  t.status = 'leaving';
  assert.equal(truckCargoSpot(t, t.cargo[0]!), null);
  void s;
});

test('the pallet layer draws each pallet once, with a shade under it unless it is on the forks', () => {
  const { h, t } = openTruck();
  const s = h.s;
  const layer = new PalletLayer();
  layer.update(s, h.L(), 1, true);
  let loads = 0;
  let shades = 0;
  let bases = 0;
  layer.group.traverse((o) => {
    const im = o as THREE.InstancedMesh;
    if (!im.isInstancedMesh || !im.visible) return;
    if (im.layers.mask !== 1) return; // the pick proxy
    const mat = im.material as THREE.MeshBasicMaterial;
    if (mat.transparent) shades += im.count;
    else if (im.geometry.boundingBox && im.geometry.boundingBox.max.y < 0.2) bases += im.count;
    else loads += im.count;
  });
  const drawn = Object.values(s.pallets).filter((p) => p.loc.kind === 'slot' || p.loc.kind === 'forklift' || (p.loc.kind === 'truck' && p.loc.truckId === t.id)).length;
  assert.equal(loads, drawn, 'one load a pallet drawn');
  const onForks = Object.values(s.pallets).filter((p) => p.loc.kind === 'forklift').length;
  assert.equal(shades, drawn - onForks, 'a shade under each, none under one on the forks');
  // nothing in the state changed by drawing it
  const before = JSON.stringify(s);
  for (let i = 0; i < 5; i++) layer.update(s, h.L(), 1, true);
  assert.equal(JSON.stringify(s), before);
  void bases;
});

test('a dock checker checks the load on a tablet, and turns to scan the pallet a forklift handles at the door', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  // let the shift settle at their posts
  h.run(60);
  const checker = Object.values(s.staff).find((m) => m.role === 'checker' && m.status === 'working' && m.post?.kind === 'dock');
  assert.ok(checker, 'a checker at a door');
  const d = s.docks[(checker.post as { id: string }).id]!;
  const was = { truckId: d.truckId };
  d.truckId = null;
  assert.equal(workPose(s, checker)?.pose, 'ready', 'no truck: scanner low');
  d.truckId = was.truckId;
  const t = d.truckId ? s.trucks[d.truckId] : undefined;
  if (t && ['loading', 'unloading', 'waiting'].includes(t.status)) {
    const pose = workPose(s, checker)!;
    assert.ok(pose.pose === 'check' || pose.pose === 'scan', pose.pose);
    if (pose.pose === 'scan') {
      assert.ok(pose.face, 'faces the pallet');
      assert.ok(Math.abs(turnTowards(checker.heading, checker.x, checker.z, pose.face)) <= 1.2 + 1e-9, 'a bounded turn');
    }
  }
  // a sorter's phases follow the sort's timer
  const sorter = { ...checker, role: 'sorter' as const, post: { kind: 'sort' as const, slot: 0 }, sorting: Object.keys(s.pallets)[0]!, speed: 0, timer: s.time };
  const span = STAFF.sortSeconds / sortPace(s, sorter);
  const at = (k: number) => workPose({ ...s, time: sorter.timer + k * span }, sorter)?.pose;
  assert.equal(at(0.1), 'scan');
  assert.equal(at(0.5), 'label');
  assert.equal(at(0.9), 'confirm');
  assert.equal(workPose(s, { ...sorter, sorting: null })?.pose, 'ready');
  assert.equal(workPose(s, { ...sorter, speed: 1.2 })?.pose, 'ready', 'walking to the stand');
});

test('the mast tilts back with a load, in sim time, and the pallet goes with it', () => {
  assert.equal(mastTarget({ carried: null, status: 'moving' }), 0, 'empty: level');
  assert.equal(mastTarget({ carried: 'P1', status: 'pickingUp' }), 0, 'picking up: level');
  assert.equal(mastTarget({ carried: 'P1', status: 'droppingOff' }), 0);
  assert.equal(mastTarget({ carried: 'P1', status: 'carrying' }), MAST.back);
  const tilts = new MastTilts();
  const f = { id: 'FL-01', carried: null as string | null, status: 'moving' as const };
  assert.equal(tilts.advance(f, 100), 0);
  const carrying = { ...f, carried: 'P1', status: 'carrying' as const };
  // paused: no sim time, no movement
  for (let i = 0; i < 10; i++) assert.equal(tilts.advance(carrying, 100), 0);
  const a = tilts.advance(carrying, 100.1);
  assert.ok(a > 0 && a < MAST.back, 'on its way');
  // a longer step (8x) gets there sooner, never past
  assert.equal(tilts.advance(carrying, 105), MAST.back);
  assert.equal(tilts.of('FL-01'), MAST.back);
  // no tilt, no move; tilted back, the fork tips rise and come back a touch
  assert.deepEqual(tiltedForkPoint(1.45, 0.3, 0), { along: 1.45, up: 0.3 });
  const p = tiltedForkPoint(1.45, 0.3, MAST.back);
  assert.ok(p.up > 0.3 && p.along < 1.45 + 1e-9);
});

test('standing water shows only while the yard is wet, as strongly as it is, and none under snow', () => {
  const m = wetDecalMaterial(puddleTexture());
  setGroundWeather(0, 0);
  assert.equal(m.visible, false, 'dry: none');
  setGroundWeather(1, 0);
  assert.ok(m.visible && m.opacity > 0.5, 'after rain: water');
  setGroundWeather(0.5, 0);
  assert.ok(m.visible && m.opacity < 0.5);
  setGroundWeather(1, 1);
  assert.equal(m.visible, false, 'under snow: none');
  setGroundWeather(0, 0);
  // the same site, the same puddles and wear, every time
  const a = buildYardWear('southfield');
  const b = buildYardWear('southfield');
  const pos = (g: THREE.Object3D) => {
    const out: number[] = [];
    g.traverse((o) => {
      const mesh = o as THREE.Mesh;
      if (mesh.isMesh) out.push(...(mesh.geometry.attributes.position!.array as Float32Array));
    });
    return out.join(',');
  };
  assert.equal(pos(a), pos(b));
});
