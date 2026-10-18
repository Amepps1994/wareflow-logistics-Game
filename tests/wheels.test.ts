/**
 * The wheels under the vehicles (render/wheelMotion.ts): they roll with the
 * distance travelled, backwards when reversing, hold still at a standstill,
 * and the steered axle points where the vehicle is going.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { MAX_STEER, advanceWheels, fold, newWheelState, wheelSpin } from '../src/game/render/wheelMotion';
import { forkliftGeometries, tractorGeometry, truckGeometries, wheelGeometry } from '../src/game/render/models/vehicles';
import { TRUCK_SPECS } from '../src/game/config/vehicles';

const near = (a: number, b: number, tol = 1e-6) => Math.abs(a - b) < tol;

test('wheels roll with the ground covered, the other way in reverse, and not at all standing still', () => {
  const s = newWheelState();
  advanceWheels(s, 0, 0, 0, 0.05, 'lead');
  assert.equal(s.travel, 0, 'the first sample primes the state');
  advanceWheels(s, 2, 0, 0, 0.05, 'lead');
  assert.ok(near(s.travel, 2), 'two metres forward');
  advanceWheels(s, 2, 0, 0, 0.05, 'lead');
  assert.ok(near(s.travel, 2), 'standing still rolls nothing');
  advanceWheels(s, -1, 0, 0, 0.05, 'lead');
  assert.ok(near(s.travel, -1), 'reversing winds the travel back');
  // the spin follows the radius: a small wheel turns more for the same ground
  assert.ok(Math.abs(wheelSpin(3, 0.25)) > Math.abs(wheelSpin(3, 0.5)));
  assert.ok(wheelSpin(1, 0.5) < 0 && wheelSpin(-1, 0.5) > 0, 'forward and back spin opposite ways');
});

test('a truck’s front axle points where it is going, folded when it reverses, and never past the lock', () => {
  const s = newWheelState();
  advanceWheels(s, 0, 0, 0, 0.1, 'lead');
  // the front axle drifting left of the heading over many frames: the wheels settle on that angle
  for (let k = 1; k <= 40; k++) advanceWheels(s, k * 0.1 * Math.cos(0.3), k * 0.1 * Math.sin(0.3), 0, 0.1, 'lead');
  assert.ok(near(s.steer, 0.3, 0.01), `steer ${s.steer} settles on the travel's angle`);
  // reversing along the same line: the wheels keep pointing the same way (the axle moves backwards along them)
  for (let k = 39; k >= 0; k--) advanceWheels(s, k * 0.1 * Math.cos(0.3), k * 0.1 * Math.sin(0.3), 0, 0.1, 'lead');
  assert.ok(near(s.steer, 0.3, 0.01), `steer ${s.steer} holds in reverse`);
  // a sharp turn is clamped to the lock
  const t = newWheelState();
  advanceWheels(t, 0, 0, 0, 0.1, 'lead');
  for (let k = 1; k <= 40; k++) advanceWheels(t, k * 0.1 * Math.cos(1.2), k * 0.1 * Math.sin(1.2), 0, 0.1, 'lead');
  assert.ok(near(t.steer, MAX_STEER, 0.01), `steer ${t.steer} at the lock`);
  assert.ok(near(fold(Math.PI + 0.2), 0.2) && near(fold(-Math.PI / 2 - 0.1), Math.PI / 2 - 0.1));
});

test('a forklift’s rear axle turns against the way the body is turning, and straightens on a straight run', () => {
  const s = newWheelState();
  advanceWheels(s, 0, 0, 0, 0.1, 'rear', 1.2);
  // driving forward while the heading swings one way: the rear wheels point the other way
  let h = 0;
  let x = 0;
  let z = 0;
  for (let k = 0; k < 40; k++) {
    h += 0.05;
    x += 0.2 * Math.cos(h);
    z += 0.2 * Math.sin(h);
    advanceWheels(s, x, z, h, 0.1, 'rear', 1.2);
  }
  assert.ok(s.steer < -0.15, `rear steer ${s.steer} against a left turn`);
  for (let k = 0; k < 40; k++) {
    x += 0.2 * Math.cos(h);
    z += 0.2 * Math.sin(h);
    advanceWheels(s, x, z, h, 0.1, 'rear', 1.2);
  }
  assert.ok(Math.abs(s.steer) < 0.02, `rear steer ${s.steer} straightens`);
});

test('every vehicle has its wheels listed, on its axles, with a steered pair and a shared geometry per size', () => {
  for (const kind of ['van', 'box', 'semi'] as const) {
    const g = truckGeometries(kind, '#e14b3f', false);
    const spec = TRUCK_SPECS[kind];
    assert.ok(g.wheels.length >= 4, `${kind}: ${g.wheels.length} wheels under the body`);
    assert.ok(g.wheels.some((w) => w.steer && Math.abs(w.x) < 1e-6), `${kind}: the front axle steers`);
    assert.ok(g.wheels.every((w) => Math.abs(w.z) < spec.width / 2), `${kind}: the wheels are inside the body`);
    assert.equal(g.trailerWheels.length, kind === 'semi' ? 4 : 0);
    assert.ok(g.trailerWheels.every((w) => !w.steer), 'a trailer’s axles do not steer');
  }
  const f = forkliftGeometries();
  assert.equal(f.wheels.filter((w) => w.steer).length, 2, 'the forklift steers with its rear pair');
  assert.ok(f.wheels.filter((w) => w.steer).every((w) => w.x < 0), 'at the back');
  const t = tractorGeometry();
  assert.equal(t.wheels.filter((w) => w.steer).length, 2);
  assert.equal(wheelGeometry(0.5, 0.36), wheelGeometry(0.5, 0.36), 'one geometry per size');
  assert.notEqual(wheelGeometry(0.5, 0.36), wheelGeometry(0.5, 0.5));
});
