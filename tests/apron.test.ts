/**
 * The paint on the apron: a bay for each dock door the building has, and
 * none in front of the part of the building the company does not have yet.
 */
// the bay numbers and the tyre tracks are drawn on a canvas, which Node has none of
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Network } from '../src/game/simulation/Network';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { LEVELS } from '../src/game/config/levels';
import { DOCK_XS, NORTH_DOCK_XS, getLayout } from '../src/game/layout/siteLayout';
import { classicUnit } from './harness';
import { ApronLayer } from '../src/game/render/layers/apron';

test('the apron paints a bay for each dock door the building has, and the new one when the building grows', () => {
  const n = new Network([createInitialState({ tutorial: false, seed: 4, start: 'unit' })]);
  const s = n.active.state;
  const layer = new ApronLayer();
  const bays = () => layer.group.children.filter((o) => o.name.startsWith('bay-number:')).map((o) => [o.name.slice('bay-number:'.length), o.position.x]);
  // the hub: its two van doors on the yard, and the inbound door's bay on the north apron
  layer.sync(getLayout(s));
  assert.deepEqual(bays(), [
    ['D1', DOCK_XS[0]],
    ['D2', DOCK_XS[1]],
    ['N1', NORTH_DOCK_XS[0]],
  ]);
  // the classic unit, which has only the west end of the building
  classicUnit(s);
  layer.sync(getLayout(s));
  assert.deepEqual(bays(), [
    ['D1', DOCK_XS[0]],
    ['D2', DOCK_XS[1]],
  ]);
  // the guide lines stop at the second door's far side: nothing painted in front of the grey end of the building
  const lines = layer.group.getObjectByName('apron-lines') as unknown as { geometry: { boundingBox: { max: { x: number } } | null; computeBoundingBox(): void } };
  lines.geometry.computeBoundingBox();
  assert.ok(lines.geometry.boundingBox!.max.x < DOCK_XS[1]! + 4.2, 'no bay painted past dock 2');
  // grown into a warehouse: a third door, and its bay
  n.progress.level = 2;
  n.progress.xp = LEVELS[1]!.xp;
  s.reputation = 80;
  s.economy.cash = 100000;
  n.spread(s);
  assert.equal(createCommands(n.active).expandWarehouse().ok, true);
  layer.sync(getLayout(s));
  assert.deepEqual(
    bays().map(([k]) => k),
    ['D1', 'D2', 'D3'],
  );
  // nothing changed, nothing rebuilt
  const before = layer.group.children[0];
  layer.sync(getLayout(s));
  assert.equal(layer.group.children[0], before);
});
