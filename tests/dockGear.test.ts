/**
 * The dock doors' machinery (render/dockPose.ts, layers/warehouse.ts): the leveller's deck and lip, the shelter's
 * curtains and the bay lamp, posed from the dock's and its truck's own state and nothing else. A free or expected
 * door keeps everything stowed; a docked truck gets the lip on its floor once the door is up and the lamp lit; the lip
 * drops the moment a departing trailer leaves the bumpers; a fault shows nothing working. The same state draws the
 * same pose however many frames pass and however long they are (a pause, 1x or 8x), and nothing is added to the save.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { harness, quiet } from './harness';
import { DOCK_GEAR, dockPose, rearGapAt } from '../src/game/render/dockPose';
import { WarehouseLayer } from '../src/game/render/layers/warehouse';
import { DOCK_WALL_Z, FLOOR_Y, ownedEdge } from '../src/game/layout/siteLayout';
import { dockedChain } from '../src/game/layout/truckRoutes';
import { TRUCK_SPECS } from '../src/game/config/vehicles';
import { LOAD_SPACE } from '../src/game/render/models/vehicles';
import type { Dock, Truck, TruckKind, TruckStatus } from '../src/types/game';

const dock = (over: Partial<Dock> = {}): Pick<Dock, 'id' | 'status' | 'door' | 'conveyor' | 'truckId'> => ({ id: 'D1', status: 'occupied', door: 1, truckId: 'T1', ...over });
const truck = (status: TruckStatus, kind: TruckKind = 'semi', over: Partial<Truck> = {}): Pick<Truck, 'id' | 'kind' | 'status' | 'assignedDock'> => ({
  id: 'T1',
  kind,
  status,
  assignedDock: status === 'leaving' ? null : 'D1',
  ...over,
});

test('a free, expected or faulty door keeps its leveller stowed, its curtains free and its lamp dark', () => {
  for (const [d, t, phase] of [
    [dock({ status: 'available', truckId: null, door: 0 }), undefined, 'clear'],
    [dock({ status: 'reserved', door: 0 }), truck('movingToDock'), 'expected'],
    [dock({ status: 'offline', truckId: null, door: 0 }), undefined, 'fault'],
    [dock({ status: 'available', truckId: null, door: 0, conveyor: 'fitting' }), undefined, 'fitting'],
  ] as const) {
    const p = dockPose(d, t, null);
    assert.equal(p.phase, phase);
    assert.equal(p.lip, 0, `${phase}: the lip hangs in its keepers`);
    assert.equal(p.deck, 0, `${phase}: the deck lies level`);
    assert.equal(p.seal, 0);
    assert.equal(p.lamp, 0);
    assert.equal(p.lampLit, false);
  }
});

test('a trailer reversing in presses the curtains as its rear comes into the shelter; the leveller waits for it to dock', () => {
  const reach = DOCK_GEAR.shelter.front - DOCK_GEAR.shelter.docked;
  const far = dockPose(dock({ status: 'reserved', door: 0 }), truck('docking'), 3);
  assert.equal(far.phase, 'reversing');
  assert.equal(far.seal, 0, 'not in the shelter yet');
  const half = dockPose(dock({ status: 'reserved', door: 0 }), truck('docking'), reach / 2, TRUCK_SPECS.semi.width);
  assert.ok(half.seal > 0.4 && half.seal < 0.6, `half in: ${half.seal}`);
  assert.ok(half.trailer && Math.abs(half.trailer.halfWidth - TRUCK_SPECS.semi.width / 2) < 1e-9 && half.trailer.roof === LOAD_SPACE.semi.roof);
  assert.equal(half.lip, 0, 'no bridge before it is docked');
  assert.equal(half.lampLit, false);
});

test('docked: the lip swings out onto the trailer floor as the door rolls up, the deck settles level, the lamp lights', () => {
  for (const kind of ['semi', 'box', 'van'] as TruckKind[]) {
    for (const status of ['unloading', 'loading', 'waiting'] as TruckStatus[]) {
      const shut = dockPose(dock({ door: 0 }), truck(status, kind), 0);
      assert.equal(shut.phase, 'docked');
      assert.equal(shut.lip, 0, 'the door still down: the lip waits');
      assert.equal(shut.seal, 1, 'the curtains against the trailer');
      const up = dockPose(dock({ door: 1 }), truck(status, kind), 0);
      assert.equal(up.lip, 1, `${kind} ${status}: the lip out`);
      assert.ok(Math.abs(up.lipDrop - (LOAD_SPACE[kind].bed - FLOOR_Y)) < 1e-9, 'resting on that kind of trailer floor');
      assert.ok(Math.abs(up.deck) < 1e-9, 'the deck level again under a forklift');
      assert.equal(up.lampLit, true);
      // part-way, the deck lifts while the lip moves (no further than its lift)
      const mid = dockPose(dock({ door: 0.65 }), truck(status, kind), 0);
      assert.ok(mid.deck > 0 && mid.deck <= DOCK_GEAR.lift + 1e-9);
    }
  }
  // a van's floor is 35 cm down, an artic's 10 cm up: the lip slopes both ways
  assert.ok(dockPose(dock(), truck('unloading', 'van'), 0).lipDrop < -0.3);
  assert.ok(dockPose(dock(), truck('unloading', 'semi'), 0).lipDrop > 0);
});

test('a departing trailer leaves no bridge behind it: the lip drops as its rear leaves the bumpers', () => {
  const leaving = truck('leaving', 'box', { assignedDock: null });
  const atBumpers = dockPose(dock({ truckId: null, status: 'available', door: 1 }), leaving, 0);
  assert.equal(atBumpers.phase, 'departing');
  assert.equal(atBumpers.lip, 1, 'still resting on its floor the instant before it moves');
  const away = dockPose(dock({ truckId: null, status: 'available', door: 0.97 }), leaving, 0.06);
  assert.equal(away.lip, 0, 'dropped: the trailer has pulled off it');
  assert.equal(away.lampLit, false);
  const gone = dockPose(dock({ truckId: null, status: 'available', door: 0 }), leaving, null);
  assert.equal(gone.lip, 0);
  assert.equal(gone.lamp, 0, 'folded back with the door');
});

test('a truck held at a faulty door keeps the lip on its floor; the phase says fault (the bollard says red), the lamp stays dark', () => {
  const p = dockPose(dock({ status: 'offline', door: 1 }), truck('waiting'), 0);
  assert.equal(p.phase, 'fault');
  assert.equal(p.lip, 1);
  assert.equal(p.lampLit, false, 'no work lamp at a door out of order');
  assert.equal(dockPose(dock({ door: 1 }), truck('waiting'), 0).lampLit, true, 'the same door working is lit');
});

test('a docked trailer’s rear is lined up with its door and stands at the bumpers; one off the door is not in line', () => {
  for (const kind of ['semi', 'box', 'van'] as TruckKind[]) {
    const spec = TRUCK_SPECS[kind];
    const chain = dockedChain(spec, -30);
    const gap = rearGapAt(chain, spec.rearOverhang, -30, DOCK_WALL_Z);
    assert.ok(gap !== null && Math.abs(gap) < 1e-6, `${kind}: ${gap}`);
    assert.equal(rearGapAt(chain, spec.rearOverhang, -22, DOCK_WALL_Z), null, 'the next door along');
    // pulled forward 2 m: out of the shelter
    const out = chain.map((p) => ({ x: p.x, z: p.z + 2 }));
    assert.ok(Math.abs(rearGapAt(out, spec.rearOverhang, -30, DOCK_WALL_Z)! - 2) < 1e-6);
    // facing the wall nose first: not a trailer at the door
    const reversed = [...chain].reverse();
    assert.equal(rearGapAt(reversed, spec.rearOverhang, -30, DOCK_WALL_Z), null);
  }
});

/** The deck, lip and lamp arm of each dock, by dock id, from the layer's groups. */
function gear(layer: WarehouseLayer): Map<string, { deck: THREE.Object3D; lip: THREE.Object3D }> {
  const out = new Map<string, { deck: THREE.Object3D; lip: THREE.Object3D }>();
  layer.group.traverse((o) => {
    if (o.name.startsWith('leveller:')) out.set(o.name.slice(9), { deck: o, lip: o.children.find((c) => c instanceof THREE.Group)! });
  });
  return out;
}

test('the warehouse poses each door’s leveller from its dock and truck, and holds the pose however many frames pass', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const layer = new WarehouseLayer();
  layer.sync(h.L(), s.siteId, ownedEdge(s));
  const g = gear(layer);
  assert.equal(g.size, h.L().docks.length, 'a leveller a door');
  // the first dock with a truck docked at it, the door up: its lip out; the others stowed
  const docked = Object.values(s.docks).find((d) => d.truckId && ['loading', 'unloading', 'waiting'].includes(s.trucks[d.truckId]!.status));
  assert.ok(docked, 'the new site starts with a truck at a door');
  const t = s.trucks[docked.truckId!]!;
  docked.door = 1;
  t.doors = 1;
  const before = JSON.stringify(s);
  layer.update(1 / 60, s, { x: 1, z: 1 }, 0, 1);
  const lip = g.get(docked.id)!.lip.rotation.x;
  const rest = Math.asin(-(LOAD_SPACE[t.kind].bed - FLOOR_Y) / DOCK_GEAR.lip.l);
  assert.ok(Math.abs(lip - rest) < 1e-6, `the lip at rest on the trailer floor: ${lip} vs ${rest}`);
  for (const [id, x] of g) if (id !== docked.id && !s.docks[id]!.truckId) assert.ok(Math.abs(x.lip.rotation.x - Math.PI / 2) < 1e-9, `${id}: hanging`);
  // paused (no sim time) or at any speed: the same state, the same pose, frame after frame and whatever their length
  for (const dt of [1 / 60, 8 / 60, 0, 0.25]) for (let i = 0; i < 30; i++) layer.update(dt, s, { x: 1, z: 1 }, 0, 1);
  assert.equal(g.get(docked.id)!.lip.rotation.x, lip);
  // drawing never touches the game
  assert.equal(JSON.stringify(s), before, 'nothing in the state changed');
  // the door coming down with the truck gone: the lip hangs again
  docked.door = 0;
  docked.truckId = null;
  docked.status = 'available';
  t.status = 'leaving';
  t.assignedDock = null;
  t.clearingDock = null;
  layer.update(1 / 60, s, { x: 1, z: 1 }, 0, 1);
  assert.ok(Math.abs(g.get(docked.id)!.lip.rotation.x - Math.PI / 2) < 1e-9);
});
