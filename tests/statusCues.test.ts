/**
 * Status cues drawn on the warehouse's machines, each from the simulation's own state and nothing else: a charger's
 * screen lights while a forklift charges there, with a bar at that forklift's battery, and goes dark when it leaves.
 * Nothing is saved, nothing moves on its own (pause and reduced motion leave it as the state is), and a charger with
 * no forklift never shows one. Each dock's signal on its bollard shows the dock's state, and stays drawn when the dock wall
 * is cut away (the Operations view), where the wall's own light goes with the wall.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { harness, quiet } from './harness';
import { WarehouseLayer, dockLightColor } from '../src/game/render/layers/warehouse';
import { ownedEdge } from '../src/game/layout/siteLayout';

/** The screens and bars the layer added over the chargers (lit-screen boxes at the west wall, by charger). */
function screens(layer: WarehouseLayer): { screen: THREE.Mesh; fill: THREE.Mesh }[] {
  const out: { screen: THREE.Mesh; fill: THREE.Mesh }[] = [];
  const all: THREE.Mesh[] = [];
  layer.group.traverse((o) => {
    if (o instanceof THREE.Mesh && o.geometry instanceof THREE.BoxGeometry && o.material instanceof THREE.MeshBasicMaterial) all.push(o);
  });
  const boxes = all.filter((m) => (m.geometry as THREE.BoxGeometry).parameters.width <= 0.02);
  for (let i = 0; i + 1 < boxes.length; i += 2) out.push({ screen: boxes[i]!, fill: boxes[i + 1]! });
  return out;
}

test('a charger’s screen lights while a forklift charges there, its bar at the battery, and goes dark when it is free', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const L = h.L();
  const layer = new WarehouseLayer();
  layer.sync(L, s.siteId, ownedEdge(s));
  const sc = screens(layer);
  assert.equal(sc.length, L.chargers.length, 'one screen and bar per charger');
  const color = (m: THREE.Mesh) => `#${(m.material as THREE.MeshBasicMaterial).color.getHexString()}`;
  layer.update(1 / 60, s, { x: 1, z: 1 }, 0);
  for (const x of sc) {
    assert.equal(color(x.screen), '#2c3a44', 'free: dark');
    assert.equal(x.fill.visible, false);
  }
  // a forklift on the first charger at 40%
  const c = L.chargers[0]!;
  const f = Object.values(s.forklifts)[0]!;
  s.chargers[c.id]!.forkliftId = f.id;
  f.chargerId = c.id;
  f.battery = 40;
  layer.update(1 / 60, s, { x: 1, z: 1 }, 0);
  assert.equal(color(sc[0]!.screen), '#1fbf72', 'charging: lit');
  assert.equal(sc[0]!.fill.visible, true);
  assert.ok(Math.abs(sc[0]!.fill.scale.y - 0.4) < 1e-9, 'the bar at its battery');
  for (const x of sc.slice(1)) assert.equal(x.fill.visible, false, 'the others stay dark');
  // the same state, the same picture (paused, or many frames): nothing moves on its own
  const before = sc[0]!.fill.scale.y;
  for (let i = 0; i < 120; i++) layer.update(1 / 60, s, { x: 1, z: 1 }, 0);
  assert.equal(sc[0]!.fill.scale.y, before);
  // charged and gone: dark again
  s.chargers[c.id]!.forkliftId = null;
  f.chargerId = null;
  layer.update(1 / 60, s, { x: 1, z: 1 }, 0);
  assert.equal(color(sc[0]!.screen), '#2c3a44');
  assert.equal(sc[0]!.fill.visible, false);
});

test('each dock’s signal on its bollard shows the dock’s state, the wall’s light’s colour, and stays when the wall is cut away', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const L = h.L();
  const layer = new WarehouseLayer();
  layer.sync(L, s.siteId, ownedEdge(s));
  const signals = new Map<string, THREE.Mesh>();
  layer.group.traverse((o) => {
    if (o instanceof THREE.Mesh && o.name.startsWith('dock-signal:')) signals.set(o.name.slice(12), o);
  });
  assert.equal(signals.size, L.docks.length, 'one signal a dock');
  const color = (m: THREE.Mesh) => `#${(m.material as THREE.MeshBasicMaterial).color.getHexString()}`;
  const visible = (o: THREE.Object3D) => {
    for (let p: THREE.Object3D | null = o; p; p = p.parent) if (!p.visible) return false;
    return true;
  };
  const [a, b, c] = Object.values(s.docks);
  a!.status = 'available';
  a!.truckId = null;
  b!.status = 'reserved';
  if (c) c.status = 'offline';
  // the roof lifted and the dock wall cut away, as in the Operations view: settle the cut over a few frames
  for (let i = 0; i < 240; i++) layer.update(1 / 60, s, { x: 0, z: 1 }, 1);
  for (const d of [a!, b!, ...(c ? [c] : [])]) {
    const m = signals.get(d.id)!;
    assert.equal(color(m), dockLightColor(d), `Dock ${d.number} (${d.status})`);
    assert.ok(visible(m), `Dock ${d.number}'s signal is drawn with the wall cut away`);
  }
  assert.equal(dockLightColor({ status: 'available' }), '#1f9d62');
  assert.equal(dockLightColor({ status: 'reserved' }), '#f0a020');
  assert.equal(dockLightColor({ status: 'occupied' }), '#e0483e');
  assert.equal(dockLightColor({ status: 'offline' }), '#e0483e');
  // nothing changes on its own: the same state, the same colours, however many frames
  const before = [...signals.values()].map(color).join();
  for (let i = 0; i < 120; i++) layer.update(1 / 60, s, { x: 0, z: 1 }, 1);
  assert.equal([...signals.values()].map(color).join(), before);
});
