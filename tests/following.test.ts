/**
 * Following and breaking down on the cross aisle: a forklift keeps room between its body and the one in front (the
 * gap used to be measured centre to centre and was shorter than two bodies, so a loaded follower ran inside the one
 * ahead), and one that breaks down in a lane mouth limps out of it before it stops.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { footprintsOverlap } from './invariants';
import { FORKLIFT } from '../src/game/config/balance';
import { INTERIOR } from '../src/game/layout/siteLayout';
import { mouths } from '../src/game/pathfinding/navGraph';
import { bodyBack, bodyReach } from '../src/game/systems/junctions';
import { breakDown, pullOverSpot } from '../src/game/systems/eventSystem';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import type { Forklift } from '../src/types/game';

const EAST_LANE = INTERIOR.crossZ + FORKLIFT.laneOffset;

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
  f.heading = Math.atan2(path[1]!.z - path[0]!.z, path[1]!.x - path[0]!.x);
  f.speed = 0;
}

/** Room between f's front and o's body along the eastbound lane (m). */
const roomAhead = (f: Forklift, o: Forklift) => o.x - f.x - bodyReach(f).front - bodyBack(o, 1, 0);

test('a loaded forklift catching up a slow one in its lane follows with room between the bodies, never inside it', () => {
  const h = idleFleet();
  const lead = h.s.forklifts['FL-02']!;
  const f = h.s.forklifts['FL-01']!;
  // the one in front limps along on a flat battery (a little over half speed), the one behind carries a pallet
  drive(lead, [
    { x: -20, z: EAST_LANE },
    { x: 2, z: EAST_LANE },
  ]);
  lead.battery = FORKLIFT.criticalBattery - 1;
  drive(f, [
    { x: -30, z: EAST_LANE },
    { x: 8, z: EAST_LANE },
  ]);
  f.carried = Object.keys(h.s.pallets)[0]!;
  let least = Infinity;
  let touched = 0;
  // while the one in front is on that drive (once it ends, it goes off to park)
  h.run(30, () => {
    if (footprintsOverlap(f, lead)) touched++;
    least = Math.min(least, roomAhead(f, lead));
    return lead.x > 1.5;
  });
  assert.equal(touched, 0, 'never inside the one in front');
  assert.ok(least > 0.1, `kept room between the bodies (least ${least.toFixed(2)} m)`);
  assert.ok(least < 1.2, `it caught up and followed close behind (least ${least.toFixed(2)} m)`);
  assert.equal(f.ghostUntil, 0, 'without driving through');
  f.carried = null;
});

test('a forklift that breaks down in a lane mouth on the cross aisle limps to the next clear spot and stops there', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const mouth = mouths(L).find((m) => m.zone === 'dock:D3')!;
  drive(f, [
    { x: mouth.x - 4, z: EAST_LANE },
    { x: mouth.x + 12, z: EAST_LANE },
  ]);
  assert.ok(h.run(10, () => f.x > mouth.x - 0.5), 'driving through the mouth');
  const spot = pullOverSpot(L, f);
  assert.ok(spot, 'its body is in the mouth');
  breakDown(h.ctx(), f, 90);
  assert.equal(f.pullOver, true);
  assert.ok(h.run(12, () => !f.pullOver), 'the limp is over');
  assert.equal(f.status, 'broken', 'still broken down');
  assert.ok(Math.abs(f.x - spot.x) < 0.1 && Math.abs(f.z - EAST_LANE) < 0.1, `where it was meant to stop (${f.x.toFixed(2)} vs ${spot.x.toFixed(2)})`);
  assert.equal(pullOverSpot(L, f), null, 'clear of every mouth');
  const at = { x: f.x, z: f.z };
  h.run(20);
  assert.ok(Math.hypot(f.x - at.x, f.z - at.z) < 1e-6, 'and stays there');
  assert.ok(h.run(90, () => f.status !== 'broken'), 'back in service when the fault clears');
  assert.equal(f.pullOver, false);
});

test('a forklift that breaks down clear of the mouths, or across the aisle mid-turn, stops where it is', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  // on the open stretch east of the docks
  Object.assign(f, { x: -2, z: EAST_LANE, heading: 0, speed: 2 });
  assert.equal(pullOverSpot(L, f), null);
  // turning out of a lane, across both lanes of the aisle
  const mouth = mouths(L).find((m) => m.zone === 'dock:D2')!;
  Object.assign(f, { x: mouth.x, z: INTERIOR.crossZ, heading: Math.PI / 2 });
  assert.equal(pullOverSpot(L, f), null, 'not lined up with the aisle');
  breakDown(h.ctx(), f, 90);
  assert.ok(!f.pullOver && !f.steps.length);
  const at = { x: f.x, z: f.z };
  h.run(5);
  assert.ok(Math.hypot(f.x - at.x, f.z - at.z) < 1e-6);
});

test('a save made while a broken-down forklift limps out of a mouth loads and runs on exactly as the original', () => {
  const h = idleFleet();
  const L = h.L();
  const f = h.s.forklifts['FL-01']!;
  const mouth = mouths(L).find((m) => m.zone === 'dock:D3')!;
  drive(f, [
    { x: mouth.x - 4, z: EAST_LANE },
    { x: mouth.x + 12, z: EAST_LANE },
  ]);
  assert.ok(h.run(10, () => f.x > mouth.x - 0.5));
  breakDown(h.ctx(), f, 90);
  h.run(0.5);
  assert.ok(f.pullOver && f.steps.length, 'mid-limp');
  const loaded = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))));
  assert.ok(loaded);
  const copy = new Simulation(loaded.state);
  for (let i = 0; i < 30 * 15; i++) {
    h.sim.tick();
    copy.tick();
  }
  const a = h.s.forklifts['FL-01']!;
  const b = copy.state.forklifts['FL-01']!;
  assert.deepEqual([b.x, b.z, b.heading, b.pullOver, b.status], [a.x, a.z, a.heading, a.pullOver, a.status]);
});
