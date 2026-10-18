/**
 * The conveyor's rollers turn under the loads they carry (render/layers/conveyors.ts) and the warehouse floor's wear
 * and tone decals follow the Graphics setting (render/geo.ts): pure parts and the layer's bookkeeping, headless.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import type * as THREE from 'three';
import { harness, quiet } from './harness';
import { ConveyorLayer, ROLLER_STEP, rollerTurn } from '../src/game/render/layers/conveyors';
import { conveyorDocks, conveyorNet } from '../src/game/layout/conveyors';
import { floorDecalMaterial, setGroundDetail } from '../src/game/render/geo';
import { floorToneTexture, floorWearTexture } from '../src/game/render/textures';
import { createPallet } from '../src/game/entities/factories';

test('a roller turns by the distance its loads moved over its radius, forwards only, and never more than a step a frame', () => {
  assert.equal(rollerTurn(0), 0, 'a stretch that did not move');
  assert.equal(rollerTurn(-0.2), 0, 'nor backwards');
  assert.equal(rollerTurn(Number.NaN), 0);
  const small = rollerTurn(0.005);
  assert.ok(small > 0 && small < ROLLER_STEP, 'a slow belt turns it a little');
  assert.equal(rollerTurn(5), ROLLER_STEP, 'a fast one (8x, or a slow frame) is held to a step that still reads forwards');
  assert.ok(ROLLER_STEP < Math.PI / 2, 'well short of the half turn where a turning mark seems to go backwards');
});

/** A site with a conveyor fitted and its line drawn, and the rollers' matrices as they stand. */
function line() {
  const h = harness({ start: 'unit' });
  quiet(h.s);
  const L = h.L();
  const belts = conveyorDocks(h.s.docks);
  assert.ok(belts.length, 'a new career has a conveyor dock');
  const net = conveyorNet(L, belts)!;
  const layer = new ConveyorLayer();
  layer.sync(net, L);
  const rollers = layer.group.getObjectByName('conveyor-rollers') as THREE.InstancedMesh;
  assert.ok(rollers?.isInstancedMesh, 'the rollers are one instanced mesh');
  const snap = () => Array.from(rollers.instanceMatrix.array);
  return { h, L, net, layer, rollers, snap };
}

test('the rollers under a moving load turn, the rest of the line stands still, and with reduced motion nothing turns', () => {
  const { h, net, layer, rollers, snap } = line();
  const feeder = net.feeder[net.docks[0]!]!;
  const sku = Object.values(h.s.pallets)[0]!.sku;
  const at = (s: number) => ({ kind: 'conveyor' as const, dockId: net.docks[0]!, seg: feeder, s, ps: s, lane: null, held: 0 });
  const p = createPallet(h.s, sku, at(1));
  layer.update(h.s, 1, 1 / 60);
  const start = snap();
  // the load moves 4 cm along its stretch between two frames
  p.loc = at(1.04);
  layer.update(h.s, 1, 1 / 60);
  const moved = snap();
  let changed = 0;
  for (let i = 0; i < start.length; i += 16) if (start.slice(i, i + 16).some((v, k) => Math.abs(v - moved[i + k]!) > 1e-6)) changed++;
  assert.ok(changed > 0, 'some rollers turned');
  assert.ok(changed < rollers.count, 'not the whole line');
  // reduced motion: the load moves on, the rollers stay as they are
  p.loc = at(1.08);
  layer.update(h.s, 1, 1 / 60, true);
  assert.deepEqual(snap(), moved, 'still with reduced motion');
});

test('the rollers are rebuilt with the line and let go when it is taken out', () => {
  const { L, layer, rollers } = line();
  let freed = false;
  rollers.addEventListener('dispose', () => (freed = true));
  layer.sync(null, L);
  assert.equal(layer.group.getObjectByName('conveyor-rollers'), undefined);
  assert.ok(freed, 'the instanced mesh was disposed');
});

test('the floor wear and tone decals are drawn with the ground texture only (not on Low or the software renderer)', () => {
  const wear = floorDecalMaterial(floorWearTexture());
  const tone = floorDecalMaterial(floorToneTexture());
  assert.equal(floorDecalMaterial(floorWearTexture()), wear, 'one shared material per texture');
  assert.equal(wear.transparent, true);
  assert.equal(wear.depthWrite, false, 'never in the depth buffer: the floor paint stays on top');
  setGroundDetail(false, 1);
  assert.equal(wear.visible, false);
  assert.equal(tone.visible, false);
  setGroundDetail(true, 8);
  assert.equal(wear.visible, true);
  assert.equal(tone.visible, true);
});
