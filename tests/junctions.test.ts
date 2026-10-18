import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { footprintsOverlap } from './invariants';
import { getLayout, INTERIOR } from '../src/game/layout/siteLayout';
import { mouths } from '../src/game/pathfinding/navGraph';
import { FORKLIFT } from '../src/game/config/balance';
import { CELL_BOTH, CELL_NORTH, CELL_SOUTH, bodyInBox, bodyReach, boxBlocker, junctionBoxes, passages } from '../src/game/systems/junctions';
import type { Forklift } from '../src/types/game';

const EAST_LANE = INTERIOR.crossZ + FORKLIFT.laneOffset;
const WEST_LANE = INTERIOR.crossZ - FORKLIFT.laneOffset;

test('every lane mouth lies in a junction box, and lanes whose mouths touch share one', () => {
  for (const upgrades of [{}, { extraDock: 2, expandedStorage: 3, coldRoom: 1, fastCharger: 1 }]) {
    const L = getLayout({ siteId: 'southfield', upgrades });
    const boxes = junctionBoxes(L);
    for (const m of mouths(L)) {
      const b = boxes.find((x) => x.x0 <= m.x - FORKLIFT.mouthHalf + 1e-6 && x.x1 >= m.x + FORKLIFT.mouthHalf - 1e-6);
      assert.ok(b, `${m.zone} at x=${m.x} has a box`);
    }
    // Dock 2 and aisle A2 meet the cross aisle at the same spot
    const a2 = mouths(L).find((m) => m.zone === 'aisle:A2')!;
    const d2 = mouths(L).find((m) => m.zone === 'dock:D2')!;
    assert.equal(boxes.find((b) => b.x0 <= a2.x && b.x1 >= a2.x), boxes.find((b) => b.x0 <= d2.x && b.x1 >= d2.x));
    for (let i = 1; i < boxes.length; i++) assert.ok(boxes[i]!.x0 > boxes[i - 1]!.x1, 'boxes do not overlap');
  }
});

test('driving straight along one lane takes that lane; turning into a side lane takes the whole junction', () => {
  const L = getLayout({ siteId: 'southfield', upgrades: {} });
  const box = junctionBoxes(L).find((b) => b.x0 < -30.4 && b.x1 > -30.4)!; // A2 and D2
  const straight = passages(L, [{ x: -36, z: EAST_LANE }, { x: -24, z: EAST_LANE }], 20);
  const p = straight.find((q) => q.box === box)!;
  assert.ok(p, 'the eastbound lane crosses the junction');
  assert.equal(p.cells, CELL_SOUTH);
  assert.equal(p.dir, 1);
  const west = passages(L, [{ x: -24, z: WEST_LANE }, { x: -36, z: WEST_LANE }], 20).find((q) => q.box === box)!;
  assert.equal(west.cells, CELL_NORTH);
  assert.equal(west.dir, -1);
  // out of aisle A2 (north of the cross aisle) and away east
  const turn = passages(L, [{ x: -30.4, z: -28 }, { x: -30.4, z: EAST_LANE }, { x: -24, z: EAST_LANE }], 20).find((q) => q.box === box)!;
  assert.equal(turn.cells, CELL_BOTH);
  assert.equal(turn.dir, 0);
});

test('forklifts going the same way share a junction; opposite ways and turns take turns', () => {
  const h = harness();
  const L = h.L();
  const box = junctionBoxes(L).find((b) => b.x0 < -30.4 && b.x1 > -30.4)!;
  const f = h.s.forklifts['FL-01']!;
  const o = h.s.forklifts['FL-02']!;
  Object.assign(o, { x: -30.4, z: EAST_LANE, heading: 0, speed: 2, junctions: [{ box: box.id, cells: CELL_SOUTH, dir: 1, entered: true, at: 0 }] });
  Object.assign(f, { x: -40, z: EAST_LANE, heading: 0, speed: 2 });
  const path = [{ x: -40, z: EAST_LANE }, { x: -20, z: EAST_LANE }];
  const want = (cells: number, dir: number) => [{ box, cells, dir, dIn: 7, dOut: 10 }];
  assert.equal(boxBlocker(h.s, f, want(CELL_SOUTH, 1), path), null, 'following along the same lane');
  assert.equal(boxBlocker(h.s, f, want(CELL_NORTH, -1), path), null, 'the other lane is free');
  assert.equal(boxBlocker(h.s, f, want(CELL_BOTH, 0), path), o.id, 'a turn waits');
  o.junctions = [{ box: box.id, cells: CELL_BOTH, dir: 0, entered: true, at: 0 }];
  assert.equal(boxBlocker(h.s, f, want(CELL_SOUTH, 1), path), o.id, 'a turning forklift has the whole junction');
});

/** Both forklifts idle on the open floor, nothing else going on, no autopilot. */
function idleFleet() {
  const h = harness();
  quiet(h.s);
  h.run(240, () => Object.values(h.s.forklifts).every((f) => !f.taskId && !f.steps.length) && !h.s.trucks['TRK-2206']);
  for (const k of Object.values(h.s.tasks)) delete h.s.tasks[k.id];
  for (const p of Object.values(h.s.pallets)) p.taskId = null;
  h.cmd.setAutopilot(false);
  return h;
}

function drive(f: Forklift, path: { x: number; z: number }[]) {
  f.steps = [{ op: 'drive', path }];
  f.stepIndex = 0;
  f.stepProgress = 0;
  f.parkedAt = null;
  f.parked = 0;
  f.x = path[0]!.x;
  f.z = path[0]!.z;
  f.speed = 0;
}

test('a forklift stops short of a junction another holds, and goes once it is handed on', () => {
  const h = idleFleet();
  const L = h.L();
  const box = junctionBoxes(L).find((b) => b.x0 < -30.4 && b.x1 > -30.4)!;
  const holder = h.s.forklifts['FL-02']!;
  const f = h.s.forklifts['FL-01']!;
  // FL-02 stands broken down in the middle of the junction with the right of way through it
  Object.assign(holder, { x: -30.4, z: INTERIOR.crossZ, heading: Math.PI / 2, speed: 0, steps: [], brokenUntil: h.s.time + 1000, parkedAt: null, parked: 0 });
  holder.junctions = [{ box: box.id, cells: CELL_BOTH, dir: 0, entered: true, at: h.s.time }];
  Object.assign(f, { heading: 0 });
  drive(f, [
    { x: -42, z: EAST_LANE },
    { x: -20, z: EAST_LANE },
  ]);
  h.run(6);
  assert.ok(f.speed < 0.05, 'it has stopped');
  // (by the reach of its body as the junctions model it: empty forks are shorter than a loaded pair)
  assert.ok(f.x + bodyReach(f).front < box.x0 + 0.05, `its forks stay out of the junction (x=${f.x.toFixed(2)})`);
  assert.equal(f.blockedBy, holder.id);
  assert.ok(!bodyInBox(f, box));
  // the breakdown is repaired and the forklift drives off into the aisle: the junction is handed on
  holder.brokenUntil = 0;
  drive(holder, [
    { x: -30.4, z: INTERIOR.crossZ },
    { x: -30.4, z: -34 },
  ]);
  assert.ok(h.run(12, () => f.x > -24), `FL-01 got through (x=${f.x.toFixed(1)})`);
  assert.equal(f.ghostUntil, 0, 'without driving through anyone');
});

test('held up behind a forklift standing in its lane, a forklift pulls out, passes and pulls back in', () => {
  const h = idleFleet();
  const stuck = h.s.forklifts['FL-02']!;
  const f = h.s.forklifts['FL-01']!;
  // a broken-down forklift in the eastbound lane on the open stretch east of the docks
  Object.assign(stuck, { x: -10, z: EAST_LANE, heading: 0, speed: 0, steps: [], brokenUntil: h.s.time + 1000, parkedAt: null, parked: 0 });
  Object.assign(f, { heading: 0 });
  drive(f, [
    { x: -19, z: EAST_LANE },
    { x: -1, z: EAST_LANE },
  ]);
  let touched = 0;
  let outInOtherLane = false;
  assert.ok(
    h.run(20, () => {
      if (footprintsOverlap(f, stuck)) touched++;
      if (f.z < INTERIOR.crossZ - 0.3) outInOtherLane = true;
      return f.x > -6;
    }),
    `FL-01 got past (x=${f.x.toFixed(1)})`,
  );
  assert.ok(outInOtherLane, 'it used the other lane');
  assert.equal(f.ghostUntil, 0, 'without driving through');
  assert.equal(touched, 0, 'without touching the other forklift');
  assert.ok(h.run(10, () => !f.steps.length), 'and finished its drive');
  assert.ok(Math.abs(f.z - EAST_LANE) < 0.2, 'back in its own lane');
});
