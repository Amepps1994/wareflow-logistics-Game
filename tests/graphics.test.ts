import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { FrameLimiter, FrameMeter, GRAPHICS, SLOW_FPS, drawsInSoftware, pixelRatioFor } from '../src/game/render/graphics';
import { daylightAt, FIXED_HOUR } from '../src/game/render/daylight';
import { ContactShadows } from '../src/game/render/contactShadows';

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
  assert.equal(pixelRatioFor('ultra', 3), 3);
  assert.equal(pixelRatioFor('balanced', 2), 1.25);
  assert.equal(pixelRatioFor('balanced', 1), 1, 'never above the display');
  assert.ok(pixelRatioFor('low', 1) < 1);
  assert.ok(GRAPHICS.ultra.shadows && GRAPHICS.high.shadows && GRAPHICS.balanced.shadows && !GRAPHICS.low.shadows);
  assert.ok(GRAPHICS.ultra.shadowRadius > GRAPHICS.high.shadowRadius && GRAPHICS.high.shadowRadius > GRAPHICS.balanced.shadowRadius, 'softer shadows the higher the setting');
  assert.ok(GRAPHICS.ultra.shadowMapSize > GRAPHICS.high.shadowMapSize && GRAPHICS.high.shadowMapSize > GRAPHICS.balanced.shadowMapSize);
  assert.ok(GRAPHICS.high.groundTexture && GRAPHICS.balanced.groundTexture, 'the ground is textured on High and Balanced');
  assert.equal(GRAPHICS.low.groundTexture, false, 'Low keeps a plain ground: software drawing pays for every texture read');
  assert.ok(GRAPHICS.ultra.anisotropy >= GRAPHICS.high.anisotropy && GRAPHICS.high.anisotropy > GRAPHICS.balanced.anisotropy);
  assert.ok(GRAPHICS.ultra.environment > 0 && GRAPHICS.high.environment > 0 && GRAPHICS.balanced.environment > 0, 'reflections on every GPU setting');
  assert.equal(GRAPHICS.low.environment, 0, 'Low skips the environment lookup');
  // post-processing (DirectX 12 / Metal only): occlusion, bloom and edge smoothing on Ultra; the other settings keep
  // the plain path, which an integrated GPU can run at full speed
  const ultra = GRAPHICS.ultra.effects!;
  assert.ok(ultra.ao && ultra.smaa && ultra.bloom, 'Ultra adds ambient occlusion, SMAA and bloom');
  assert.ok(ultra.ao.denoise, 'the occlusion is denoised: the raw result speckles');
  assert.equal(GRAPHICS.high.effects, null);
  assert.equal(GRAPHICS.balanced.effects, null);
  assert.equal(GRAPHICS.low.effects, null);
  // exhaust and dust on the GPU: cheap, so from High up; Balanced and Low are for GPUs with no room to spare
  assert.ok(GRAPHICS.ultra.particles && GRAPHICS.high.particles && !GRAPHICS.balanced.particles && !GRAPHICS.low.particles);
});

/** Light reaching the ground, roughly: sky fill plus the sun at its elevation. */
const groundLight = (hour: number) => {
  const d = daylightAt(hour);
  return d.hemiIntensity * (d.sky.r + d.sky.g + d.sky.b) / 3 + d.sunIntensity * Math.max(0, d.sunDir.y);
};

test('day and night: bright days, lit-up nights that stay playable', () => {
  assert.equal(daylightAt(13).night, 0, 'no lamps at midday');
  assert.equal(daylightAt(2).night, 1, 'lamps on in the small hours');
  assert.ok(daylightAt(20.5).night > 0.5, 'lamps on by dusk');
  assert.equal(daylightAt(FIXED_HOUR).night, 0, 'day and night off keeps it daytime');
  assert.ok(groundLight(13) > groundLight(2) * 1.6, `midday ${groundLight(13)} vs night ${groundLight(2)}`);
  assert.ok(groundLight(2) > 0.5, 'night is a blue hour, not darkness');
  // the light is overhead at midday, low at sunrise and dusk, and never under the ground
  assert.ok(daylightAt(12.5).sunDir.y > daylightAt(6).sunDir.y);
  assert.ok(daylightAt(18.8).sunDir.y < 0.4, 'long evening shadows');
  for (let h = 0; h < 24; h += 0.25) assert.ok(daylightAt(h).sunDir.y > 0, `light above the horizon at ${h}`);
  // the morning sun is in the east (+x), the evening sun in the west
  assert.ok(daylightAt(7).sunDir.x > 0 && daylightAt(18.8).sunDir.x < 0);
});

test('day and night change smoothly, through midnight too', () => {
  const step = 1 / 60; // a game minute
  let prev = daylightAt(0);
  for (let h = step; h <= 24.001; h += step) {
    const d = daylightAt(h);
    assert.ok(Math.abs(d.night - prev.night) < 0.02, `night jumps at ${h.toFixed(2)}`);
    assert.ok(Math.abs(d.sunIntensity - prev.sunIntensity) < 0.05, `sun jumps at ${h.toFixed(2)}`);
    assert.ok(d.sunDir.angleTo(prev.sunDir) < 0.03, `light swings at ${h.toFixed(2)}`);
    assert.ok(Math.abs(d.horizon.r - prev.horizon.r) < 0.02, `sky jumps at ${h.toFixed(2)}`);
    prev = d;
  }
  const a = daylightAt(23.99);
  const b = daylightAt(24.01);
  assert.ok(Math.abs(a.night - b.night) < 1e-6 && a.sunDir.angleTo(b.sunDir) < 1e-3, 'midnight joins up');
  assert.deepEqual(daylightAt(-1).sunDir.toArray(), daylightAt(23).sunDir.toArray(), 'hours wrap');
});

test('contact shadows face the sky and fade out to nothing', () => {
  const m = new ContactShadows().around(0, 0, 10, 4, 2, 0.3, 0.05).edge(0, 0, 5, 0, 0, 1, 1, 0.2, 0.05).build();
  const pos = m.geometry.attributes.position!;
  const col = m.geometry.attributes.color!;
  assert.equal(col.itemSize, 4, 'strength is in the vertex alpha');
  const a = new THREE.Vector3();
  const b = new THREE.Vector3();
  const c = new THREE.Vector3();
  for (let i = 0; i < pos.count; i += 3) {
    a.fromBufferAttribute(pos, i);
    b.fromBufferAttribute(pos, i + 1);
    c.fromBufferAttribute(pos, i + 2);
    const n = new THREE.Triangle(a, b, c).getNormal(new THREE.Vector3());
    assert.ok(n.y > 0.99, `triangle ${i / 3} faces up (drawn single-sided)`);
  }
  let strongest = 0;
  for (let i = 0; i < pos.count; i++) {
    const alpha = col.getW(i);
    strongest = Math.max(strongest, alpha);
    const x = pos.getX(i);
    const z = pos.getZ(i);
    // outside the box by the full radius: nothing left
    const out = Math.max(0 - x, x - 10, 0 - z, z - 4);
    if (out > 1.99 && z < 0) assert.equal(alpha, 0, `faded out at ${x}, ${z}`);
  }
  assert.ok(Math.abs(strongest - 0.3) < 1e-6, 'full strength against the wall');
  assert.ok(pos.count < 400, `a box costs few triangles (${pos.count / 3})`);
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
  // a PC drawing in software can take over half a second a frame, and needs the hint most
  assert.equal(run(1.6, 30, true).suggested, 1, 'under two frames a second still gets it');
});

test('WebGL drawn by the CPU is told apart from a GPU', () => {
  for (const name of [
    'ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device (Subzero) (0x0000C0DE)), SwiftShader driver)',
    'Google SwiftShader',
    'llvmpipe (LLVM 15.0.7, 256 bits)',
    'ANGLE (Microsoft, Microsoft Basic Render Driver Direct3D11 vs_5_0 ps_5_0, D3D11)',
  ])
    assert.ok(drawsInSoftware(name), name);
  for (const name of [
    'ANGLE (NVIDIA, NVIDIA GeForce RTX 3060 (0x00002504) Direct3D11 vs_5_0 ps_5_0, D3D11)',
    'ANGLE (Intel, Intel(R) UHD Graphics 620 (0x00005917) Direct3D11 vs_5_0 ps_5_0, D3D11)',
    'ANGLE (AMD, AMD Radeon(TM) Graphics (0x00001638) Direct3D11 vs_5_0 ps_5_0, D3D11)',
    'Apple M1',
    'WebKit WebGL',
    '',
  ])
    assert.ok(!drawsInSoftware(name), name);
});
