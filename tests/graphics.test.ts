import { test } from 'node:test';
import assert from 'node:assert/strict';
import { FrameLimiter, FrameMeter, GRAPHICS, SLOW_FPS, pixelRatioFor } from '../src/game/render/graphics';

/** Frames drawn in `ms` on a display refreshing `hz` times a second, with a frame cap. */
function drawn(hz: number, cap: number, ms = 10_000): number {
  const lim = new FrameLimiter();
  let n = 0;
  for (let t = 0; t < ms; t += 1000 / hz) if (lim.allow(t, cap)) n++;
  return (n * 1000) / ms;
}

test('the frame cap keeps an even rate on fast displays and stays out of the way when off', () => {
  assert.ok(Math.abs(drawn(144, 60) - 60) < 1.5, `144 Hz capped at 60: ${drawn(144, 60)}`);
  assert.ok(Math.abs(drawn(165, 30) - 30) < 1.5, `165 Hz capped at 30: ${drawn(165, 30)}`);
  assert.ok(Math.abs(drawn(60, 60) - 60) < 1, 'a 60 Hz display loses no frames to a 60 cap');
  assert.ok(Math.abs(drawn(60, 30) - 30) < 1);
  assert.ok(Math.abs(drawn(144, 0) - 144) < 1, 'no cap: every frame');
  // after a stall (window hidden) it does not draw a burst to catch up
  const lim = new FrameLimiter();
  assert.ok(lim.allow(0, 60));
  assert.ok(lim.allow(5000, 60));
  assert.equal(lim.allow(5007, 60), false);
});

test('graphics presets: lower settings cap the resolution, Low drops the shadows', () => {
  assert.equal(pixelRatioFor('high', 1.5), 1.5);
  assert.equal(pixelRatioFor('high', 3), 2);
  assert.equal(pixelRatioFor('balanced', 2), 1.25);
  assert.equal(pixelRatioFor('balanced', 1), 1, 'never above the display');
  assert.ok(pixelRatioFor('low', 1) < 1);
  assert.ok(GRAPHICS.high.shadows && GRAPHICS.balanced.shadows && !GRAPHICS.low.shadows);
});

test('a slow game suggests lower graphics once, and only while it is being played', () => {
  const run = (fps: number, seconds: number, playing: boolean, meter = new FrameMeter()) => {
    let suggested = 0;
    for (let t = 0; t <= seconds * 1000; t += 1000 / fps) if (meter.frame(t, playing)) suggested++;
    return { suggested, meter };
  };
  assert.equal(run(60, 30, true).suggested, 0, 'smooth');
  assert.equal(run(SLOW_FPS / 2, 30, false).suggested, 0, 'slow on the title screen or paused does not count');
  const slow = run(SLOW_FPS / 2, 30, true);
  assert.equal(slow.suggested, 1, 'slow while playing: one suggestion');
  assert.ok(slow.meter.fps < SLOW_FPS);
  assert.equal(run(SLOW_FPS / 2, 30, true, slow.meter).suggested, 0, 'and never again');
  assert.equal(run(SLOW_FPS / 2, 5, true).suggested, 0, 'a short stutter is not enough');
});
