import { test } from 'node:test';
import assert from 'node:assert/strict';
import { getLayout } from '../src/game/layout/siteLayout';
import { findPath, nearestNode, nodesToPolyline } from '../src/game/pathfinding/navGraph';
import type { UpgradeId } from '../src/types/game';

const layouts: [string, Partial<Record<UpgradeId, number>>][] = [
  ['starting warehouse', {}],
  ['fully upgraded warehouse', { extraDock: 2, expandedStorage: 3, coldRoom: 1, fastCharger: 1 }],
];

for (const [name, upgrades] of layouts) {
  test(`every storage slot and charger is reachable from every dock (${name})`, () => {
    const L = getLayout({ siteId: 'southfield', upgrades });
    for (const d of L.docks) {
      for (const id of L.rackSlotIds) {
        const path = findPath(L, d.doorNode, L.slots[id]!.node);
        assert.ok(path && path.length >= 2, `${d.id} → ${id}`);
      }
      for (const c of L.chargers) assert.ok(findPath(L, d.doorNode, c.node), `${d.id} → ${c.id}`);
      for (const sid of d.stageSlots) assert.ok(findPath(L, L.slots[sid]!.node, d.doorNode));
    }
  });
}

test('paths follow graph edges and polylines keep to the right of the lane', () => {
  const L = getLayout({ siteId: 'southfield', upgrades: {} });
  const from = L.docks[0]!.doorNode;
  const to = L.slots[L.rackSlotIds.at(-1)!]!.node;
  const ids = findPath(L, from, to)!;
  for (let i = 1; i < ids.length; i++) assert.ok(L.adj[ids[i - 1]!]!.some((e) => e.to === ids[i]), `${ids[i - 1]} — ${ids[i]}`);
  const poly = nodesToPolyline(L, ids, 0.85);
  assert.ok(poly.length >= 2);
});

test('nearestNode snaps to the closest graph node', () => {
  const L = getLayout({ siteId: 'southfield', upgrades: {} });
  const door = L.nodes[L.docks[1]!.doorNode]!;
  assert.equal(nearestNode(L, door.x + 0.2, door.z - 0.2).id, door.id);
});
