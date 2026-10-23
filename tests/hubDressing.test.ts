/**
 * The parcel hub's chute bank as drawn (layers/hub.ts, layers/conveyors.ts) and the floor it keeps clear
 * (render/floorClear.ts): drawing only, read from the simulation's state.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { harness, quiet } from './harness';
import { HubLayer, SLIDE } from '../src/game/render/layers/hub';
import { ConveyorLayer, sorterLoop } from '../src/game/render/layers/conveyors';
import { floorClear } from '../src/game/render/floorClear';
import { conveyorDocks, conveyorNet } from '../src/game/layout/conveyors';
import { walkGraph } from '../src/game/layout/walkways';
import { createPallet } from '../src/game/entities/factories';

function hub() {
  const h = harness({ start: 'unit' });
  quiet(h.s);
  const L = h.L();
  const net = conveyorNet(L, conveyorDocks(h.s.docks))!;
  return { h, L, net };
}

test('the hub’s loop sorter is a closed oval whose run passes over every chute', () => {
  const { L, net } = hub();
  assert.ok(L.hub && net, 'a hub with its line');
  const loop = sorterLoop(L, net)!;
  assert.ok(loop, 'a loop at the hub');
  const first = loop.pts[0]!;
  const last = loop.pts[loop.pts.length - 1]!;
  assert.deepEqual(first, last, 'closed');
  const run = loop.pts[1]!;
  for (const id of L.sortSlotIds) {
    const x = L.slots[id]!.x;
    assert.ok(x > first.x && x < run.x, `${id} (x ${x}) under the run ${first.x}..${run.x}`);
  }
  // the classic building's sorting area is a plain roller line
  const c = harness();
  const cn = conveyorNet(c.L(), conveyorDocks(c.s.docks));
  assert.equal(cn ? sorterLoop(c.L(), cn) : null, null);
});

test('the floor kept clear: no frame on a forklift route, a walkway or a sort stand, and the open floor is free', () => {
  const { L } = hub();
  for (const n of Object.values(L.nodes)) if (n.zone === 'main' || n.entry !== null) assert.equal(floorClear(L, n.x, n.z), false, `forklift node ${n.zone} at ${n.x},${n.z}`);
  const g = walkGraph(L);
  for (const id of g.indoor) assert.equal(floorClear(L, g.nodes[id]!.x, g.nodes[id]!.z), false, `walkway ${id}`);
  for (const st of L.sortStands) assert.equal(floorClear(L, st.x, st.z), false, 'sort stand');
  // the floor east of the repack bench, where the empty cages stand
  assert.equal(floorClear(L, 24, -32.5), true);
});

test('the line’s legs at the hub stand on clear floor', () => {
  const { L, net } = hub();
  const layer = new ConveyorLayer();
  layer.sync(net, L);
  layer.group.updateMatrixWorld(true);
  // every foot plate (a thin 0.24 m square on the floor) the line was built with stands where floorClear allows
  let feet = 0;
  const pos = new THREE.Vector3();
  layer.group.traverse((o) => {
    const m = o as THREE.Mesh;
    if (!m.isMesh || (m as THREE.InstancedMesh).isInstancedMesh) return;
    const p = m.geometry.attributes.position!;
    // foot plates: the vertices lying 0.032 m over the floor in a 0.24 m square; gathered into one per plate
    const tops: { x0: number; z0: number; x: number; z: number; n: number }[] = [];
    for (let i = 0; i < p.count; i++) {
      pos.fromBufferAttribute(p, i).applyMatrix4(m.matrixWorld);
      if (Math.abs(pos.y - (1.2 + 0.032)) > 1e-4) continue;
      let t = tops.find((q) => Math.hypot(q.x0 - pos.x, q.z0 - pos.z) < 0.3);
      if (!t) tops.push((t = { x0: pos.x, z0: pos.z, x: 0, z: 0, n: 0 }));
      t.x += pos.x;
      t.z += pos.z;
      t.n++;
    }
    for (const t of tops) {
      feet++;
      assert.ok(floorClear(L, t.x / t.n, t.z / t.n, 0), `a foot at ${(t.x / t.n).toFixed(2)},${(t.z / t.n).toFixed(2)} on a route or walkway`);
    }
  });
  assert.ok(feet > 20, `${feet} feet`);
});

test('a cage under every free chute, the display lamps by what waits there, and a drop slides down before it shows', () => {
  const { h, L, net } = hub();
  const s = h.s;
  const layer = new HubLayer();
  layer.sync(L, net);
  layer.update(s, 1, false);
  const cages = layer.group.getObjectByName('chute-cages') as THREE.InstancedMesh;
  const free = () => L.sortSlotIds.filter((id) => !s.slots[id]!.palletId).length;
  assert.equal(cages.count, free(), 'an empty cage under every free chute');
  // a consignment on the line, then in a chute's slot: it dropped, and slides into the cage before the pallet layer draws it
  const slot = L.sortSlotIds.find((id) => !s.slots[id]!.palletId)!;
  const p = createPallet(s, 'PCL-M', { kind: 'conveyor', dockId: net.docks[0]!, seg: 'R', s: net.chutes[slot]! - 0.5, ps: net.chutes[slot]! - 0.5, lane: slot, held: 0 });
  layer.update(s, 1, false);
  p.loc = { kind: 'slot', slotId: slot };
  s.slots[slot]!.palletId = p.id;
  layer.update(s, 1, false);
  assert.ok(layer.hidden.has(p.id), 'sliding: drawn by the chute, not yet in its cage');
  assert.equal(cages.count, free() + 1, 'its empty cage stands until the parcels are in');
  const lamps = layer.group.getObjectByName('chute-lamps') as THREE.InstancedMesh;
  const k = L.sortSlotIds.indexOf(slot);
  const colour = () => {
    const c = new THREE.Color();
    lamps.getColorAt(k, c);
    return `#${c.getHexString()}`;
  };
  const dark = colour();
  s.time += SLIDE.end + 0.1;
  layer.update(s, 1, false);
  assert.equal(layer.hidden.has(p.id), false, 'in its cage');
  assert.equal(cages.count, free(), 'the empty cage gone: the full one is drawn');
  const amber = colour();
  assert.notEqual(amber, dark, 'the lamp lights while it waits to be scanned');
  p.sorted = true;
  layer.update(s, 1, false);
  assert.notEqual(colour(), amber, 'another colour once scanned');
});
