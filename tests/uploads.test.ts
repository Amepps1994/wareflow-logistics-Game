/**
 * Instance buffers go to the GPU only when what they draw changed, and then whole (render/geo.ts uploadIfChanged, the
 * 1.16.1 Intel fix): a model of the GPU's copy, fed by a random sequence of frames, never draws a stale instance; and
 * the conveyor's loads, the parked cars and the vehicles' wheels, re-sent every frame until post-v1.16 M1 (half the
 * bytes a frame uploaded), now hold still on the GPU while nothing on them moves. An attribute's `version` counts the
 * uploads three makes of it.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { harness, quiet } from './harness';
import { uploadIfChanged } from '../src/game/render/geo';
import { ConveyorLayer } from '../src/game/render/layers/conveyors';
import { conveyorDocks, conveyorNet } from '../src/game/layout/conveyors';
import { createPallet } from '../src/game/entities/factories';

test('uploadIfChanged: nothing sent while the drawn instances are unchanged, the whole buffer when one changed', () => {
  const a = new THREE.InstancedBufferAttribute(new Float32Array(8 * 4), 4);
  uploadIfChanged(a, 3);
  const v0 = a.version;
  assert.ok(v0 > 0, 'the first frame sends it');
  uploadIfChanged(a, 3);
  assert.equal(a.version, v0, 'unchanged: nothing sent');
  a.setXYZW(1, 1, 2, 3, 4);
  uploadIfChanged(a, 3);
  assert.equal(a.version, v0 + 1, 'changed: sent');
  assert.equal(a.updateRanges.length, 0, 'whole, never a partial range (the Intel driver waits on those)');
  a.setXYZW(6, 9, 9, 9, 9);
  uploadIfChanged(a, 3);
  assert.equal(a.version, v0 + 1, 'a change past what is drawn is not sent');
});

test('uploadIfChanged: whatever the frames, what the GPU holds for the drawn instances is what was written', () => {
  const size = 4;
  const cap = 24;
  const a = new THREE.InstancedBufferAttribute(new Float32Array(cap * size), size);
  let gpu = new Float32Array(cap * size);
  let seen = a.version;
  let seed = 7;
  const rand = () => ((seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648);
  for (let frame = 0; frame < 4000; frame++) {
    // as the layers write: this frame's count, and only instances under it (some moved, most not)
    const count = Math.floor(rand() * (cap + 1));
    for (let i = 0; i < count; i++) if (rand() < 0.15) a.setXYZW(i, Math.floor(rand() * 4), 0, 0, 0);
    uploadIfChanged(a, count);
    if (a.version !== seen) {
      seen = a.version;
      gpu = new Float32Array(a.array as Float32Array);
    }
    for (let k = 0; k < count * size; k++) assert.equal(gpu[k], (a.array as Float32Array)[k], `frame ${frame}: instance ${Math.floor(k / size)} stale`);
  }
});

test('the conveyor sends its loads only when they moved: nothing a frame with none on it, or with the line still', () => {
  const h = harness({ start: 'unit' });
  quiet(h.s);
  const L = h.L();
  const net = conveyorNet(L, conveyorDocks(h.s.docks))!;
  const layer = new ConveyorLayer();
  layer.sync(net, L);
  const items = layer.group.children.filter((o): o is THREE.InstancedMesh => (o as THREE.InstancedMesh).isInstancedMesh && o.name !== 'conveyor-rollers');
  assert.equal(items.length, 3, 'sacks, parcels and cartons');
  const versions = () => items.flatMap((im) => [im.instanceMatrix.version, im.instanceColor?.version ?? 0]).join(',');
  layer.update(h.s, 1, 1 / 60);
  const empty = versions();
  for (let i = 0; i < 5; i++) layer.update(h.s, 1, 1 / 60);
  assert.equal(versions(), empty, 'an empty line sends nothing frame after frame');
  const feeder = net.feeder[net.docks[0]!]!;
  const at = (s: number) => ({ kind: 'conveyor' as const, dockId: net.docks[0]!, seg: feeder, s, ps: s, lane: null, held: 0 });
  const p = createPallet(h.s, Object.values(h.s.pallets)[0]!.sku, at(1));
  layer.update(h.s, 1, 1 / 60);
  const loaded = versions();
  assert.notEqual(loaded, empty, 'a load on the line is sent');
  layer.update(h.s, 1, 1 / 60);
  assert.equal(versions(), loaded, 'standing still: not sent again');
  p.loc = at(1.05);
  layer.update(h.s, 1, 1 / 60);
  assert.notEqual(versions(), loaded, 'moved: sent');
});
