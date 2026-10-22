/**
 * Instance buffers go to the GPU only when what they draw changed, and then whole (render/geo.ts uploadIfChanged, the
 * 1.16.1 Intel fix): a model of the GPU's copy, fed by a random sequence of frames, never draws a stale instance. An
 * attribute's `version` counts the uploads three makes of it. (The conveyor's loads, parked cars and wheels are still
 * sent every frame: sent only when they changed, they made the Intel drop frames by day, post-v1.16 M1.)
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { uploadIfChanged } from '../src/game/render/geo';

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
