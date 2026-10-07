import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, fingerprint } from './harness';
import { MAX_TICKS_PER_FRAME } from '../src/game/config/balance';

test('the same seed produces the same game', () => {
  const a = harness({ seed: 77 });
  const b = harness({ seed: 77 });
  a.run(400);
  b.run(400);
  assert.equal(fingerprint(a.s), fingerprint(b.s));
});

test('different seeds diverge', () => {
  const a = harness({ seed: 77 });
  const b = harness({ seed: 78 });
  a.run(400);
  b.run(400);
  assert.notEqual(fingerprint(a.s), fingerprint(b.s));
});

test('1×, 2× and 4× run the same fixed ticks, only faster', () => {
  const runAt = (speed: 1 | 2 | 4, frames: number) => {
    const h = harness({ seed: 5 });
    h.sim.speed = speed;
    for (let i = 0; i < frames; i++) h.sim.advance(1 / 60);
    return h;
  };
  const slow = runAt(1, 2400); // 40 s of real time at 1×
  const fast = runAt(4, 600); // 10 s of real time at 4×
  // floating-point accumulation may leave them one tick apart; line them up
  while (slow.s.tick < fast.s.tick) slow.sim.tick();
  while (fast.s.tick < slow.s.tick) fast.sim.tick();
  assert.ok(slow.s.tick > 1100, `ran ${slow.s.tick} ticks`);
  assert.equal(fingerprint(slow.s), fingerprint(fast.s));
});

test('pause freezes the simulation', () => {
  const h = harness();
  h.sim.speed = 0;
  const before = fingerprint(h.s);
  for (let i = 0; i < 120; i++) h.sim.advance(1 / 60);
  assert.equal(fingerprint(h.s), before);
});

test('a long frame is clamped instead of exploding the simulation', () => {
  const h = harness();
  h.sim.speed = 4;
  const ticks = h.sim.advance(30);
  assert.ok(ticks <= MAX_TICKS_PER_FRAME, `${ticks} ticks in one frame`);
  assert.ok(h.s.time < 2, `sim advanced ${h.s.time.toFixed(2)} s`);
});

test('the game stops advancing after bankruptcy', () => {
  const h = harness();
  h.s.economy.cash = -1e6;
  h.sim.tick();
  assert.equal(h.s.gameOver, true);
  const t = h.s.time;
  h.sim.advance(0.2);
  assert.equal(h.s.time, t);
});
