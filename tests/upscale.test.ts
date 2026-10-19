/**
 * Upscaling: the graphics card behind a WebGL renderer string, which upscaler
 * the settings give it, NVIDIA's filter banks and constants, AMD's sharpness
 * mapping, and the settings themselves.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { describeGpu, lowLatencyCanvas, outputPixelRatio, pixelRatioFor, upscaleLabel, upscaleSetup, upscalerFor } from '../src/game/render/graphics';
import { EASU_FRAGMENT, RCAS_FRAGMENT, rcasSharpness } from '../src/game/render/upscale/fsr';
import { NIS_COEF_SCALE, NIS_COEF_USM, NIS_PHASES, NIS_SCALER_FRAGMENT, NIS_SHARPEN_FRAGMENT, nisCoefficients, nisConfig } from '../src/game/render/upscale/nis';
import { MIN_SCALE, Upscaler, makeSceneTarget } from '../src/game/render/upscale/pipeline';
import { DEFAULT_SETTINGS, RENDER_SCALES, sanitizeSettings, withDeviceSettings } from '../src/game/save/saveSystem';

const RTX = 'ANGLE (NVIDIA, NVIDIA GeForce RTX 5070 Ti (0x00002C05) Direct3D11 vs_5_0 ps_5_0, D3D11)';
const RADEON = 'ANGLE (AMD, AMD Radeon(TM) Graphics (0x00001638) Direct3D11 vs_5_0 ps_5_0, D3D11)';
const INTEL = 'ANGLE (Intel, Intel(R) UHD Graphics 620 (0x00005917) Direct3D11 vs_5_0 ps_5_0, D3D11)';
const SWIFTSHADER = 'ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device (Subzero) (0x0000C0DE)), SwiftShader driver)';

test('the graphics card is named plainly from the renderer string, and its vendor known', () => {
  assert.deepEqual(describeGpu(RTX), { name: 'NVIDIA GeForce RTX 5070 Ti', vendor: 'nvidia', software: false });
  assert.deepEqual(describeGpu(RADEON), { name: 'AMD Radeon Graphics', vendor: 'amd', software: false });
  assert.deepEqual(describeGpu(INTEL), { name: 'Intel UHD Graphics 620', vendor: 'intel', software: false });
  assert.deepEqual(describeGpu('ANGLE (Apple, ANGLE Metal Renderer: Apple M1, Unspecified Version)'), { name: 'Apple M1', vendor: 'apple', software: false });
  assert.deepEqual(describeGpu('Apple M1'), { name: 'Apple M1', vendor: 'apple', software: false });
  assert.equal(describeGpu('ANGLE (Microsoft, Microsoft Basic Render Driver Direct3D11 vs_5_0 ps_5_0, D3D11)').software, true);
  assert.deepEqual(describeGpu(SWIFTSHADER), { name: 'Software rendering', vendor: 'software', software: true });
  assert.deepEqual(describeGpu(''), { name: 'Unknown', vendor: 'other', software: false });
});

test('Auto takes the card\'s own upscaler on NVIDIA and AMD\'s FSR everywhere else; software gets none', () => {
  assert.equal(upscalerFor('nvidia'), 'nis');
  assert.equal(upscalerFor('amd'), 'fsr');
  assert.equal(upscalerFor('intel'), 'fsr');
  assert.equal(upscalerFor('apple'), 'fsr');
  const nvidia = describeGpu(RTX);
  assert.deepEqual(upscaleSetup(DEFAULT_SETTINGS, nvidia), { method: 'nis', scale: 1, sharpness: 0.5 }, 'the default: sharpening only, with the vendor\'s upscaler');
  assert.deepEqual(upscaleSetup({ ...DEFAULT_SETTINGS, renderScale: 67 }, describeGpu(INTEL)), { method: 'fsr', scale: 0.67, sharpness: 0.5 });
  assert.deepEqual(upscaleSetup({ ...DEFAULT_SETTINGS, upscaler: 'fsr', renderScale: 50 }, nvidia), { method: 'fsr', scale: 0.5, sharpness: 0.5 }, 'a choice overrides the vendor');
  assert.equal(upscaleSetup({ ...DEFAULT_SETTINGS, upscaler: 'off', renderScale: 50 }, nvidia), null);
  assert.equal(upscaleSetup({ ...DEFAULT_SETTINGS, renderScale: 50 }, describeGpu(SWIFTSHADER)), null, 'a PC drawing in software keeps plain drawing');
  assert.equal(upscaleLabel(upscaleSetup({ ...DEFAULT_SETTINGS, renderScale: 67 }, nvidia)), 'NIS 67%');
  assert.equal(upscaleLabel(upscaleSetup(DEFAULT_SETTINGS, describeGpu(RADEON))), 'FSR sharpen');
  assert.equal(upscaleLabel(null), '');
});

test('every render scale is one the upscalers are built for, and the canvas stays at the display\'s resolution', () => {
  for (const s of RENDER_SCALES) assert.ok(s / 100 >= MIN_SCALE && s / 100 <= 1, `${s}%`);
  assert.equal(RENDER_SCALES[0], 100, 'the first is no scaling');
  // the canvas is as sharp as the screen (Low stops at 1) and the world smaller than it
  assert.equal(outputPixelRatio('high', 1.5), 1.5);
  assert.equal(outputPixelRatio('ultra', 2), 2);
  assert.equal(outputPixelRatio('balanced', 2), 1.25);
  assert.equal(outputPixelRatio('low', 1.5), 1, 'Low draws at 1 with an upscaler, not under it');
  assert.ok(outputPixelRatio('low', 1) >= pixelRatioFor('low', 1));
});

test('NVIDIA\'s filter banks: 64 phases of six taps, the scaler summing to one, the sharpener to nothing, both mirrored about the middle', () => {
  assert.equal(NIS_COEF_SCALE.length, NIS_PHASES);
  assert.equal(NIS_COEF_USM.length, NIS_PHASES);
  const near = (a: number, b: number, tol: number) => Math.abs(a - b) <= tol;
  for (let p = 0; p < NIS_PHASES; p++) {
    const s = NIS_COEF_SCALE[p]!;
    const u = NIS_COEF_USM[p]!;
    assert.equal(s.length, 6, `scale phase ${p}`);
    assert.equal(u.length, 6, `usm phase ${p}`);
    assert.ok(near(s.reduce((a, b) => a + b, 0), 1, 0.003), `scale phase ${p} sums to ${s.reduce((a, b) => a + b, 0)}`);
    assert.ok(near(u.reduce((a, b) => a + b, 0), 0, 0.003), `usm phase ${p} sums to ${u.reduce((a, b) => a + b, 0)}`);
    if (p > 0) {
      // the filter for a point k/64 past one texel is the filter for 1 - k/64, read backwards
      assert.deepEqual([...NIS_COEF_SCALE[NIS_PHASES - p]!].reverse(), s, `scale phase ${p} mirrors ${NIS_PHASES - p}`);
      assert.deepEqual([...NIS_COEF_USM[NIS_PHASES - p]!].reverse(), u, `usm phase ${p} mirrors ${NIS_PHASES - p}`);
    }
  }
  assert.deepEqual(NIS_COEF_SCALE[0], [0, 0, 1, 0, 0, 0], 'phase 0 is the texel itself');
  // the texture: a row per phase, scaler taps in the first two texels, sharpener in the last two
  const data = nisCoefficients();
  assert.equal(data.length, 4 * NIS_PHASES * 4);
  const row = (p: number) => Array.from(data.subarray(p * 16, p * 16 + 16));
  assert.deepEqual(row(32).slice(0, 6), NIS_COEF_SCALE[32]!.map((v) => Math.fround(v)));
  assert.deepEqual(row(32).slice(8, 14), NIS_COEF_USM[32]!.map((v) => Math.fround(v)));
  assert.deepEqual(row(32).slice(6, 8), [0, 0]);
});

test('NVIDIA\'s constants: 50% is the SDK\'s default, 0% sharpens least and 100% most, never below its floors', () => {
  const mid = nisConfig(0.5);
  assert.ok(Math.abs(mid.kSharpStrengthMin - 0.4) < 1e-6 && Math.abs(mid.kSharpStrengthMin + mid.kSharpStrengthScale - 1.6) < 1e-6);
  assert.ok(Math.abs(mid.kSharpLimitMin - 0.14) < 1e-6 && Math.abs(mid.kSharpLimitMin + mid.kSharpLimitScale - 0.5) < 1e-6);
  assert.ok(Math.abs(mid.kDetectRatio - 2254 / 1024) < 1e-6 && mid.kDetectThres === 64 / 1024 && mid.kEps === 1 / 255 && mid.kContrastBoost === 1);
  assert.ok(Math.abs(mid.kRatioNorm - 1 / 8) < 1e-9 && Math.abs(mid.kSharpScaleY - 1 / 0.45) < 1e-9 && mid.kSharpStartY === 0.45);
  let prev = nisConfig(0);
  assert.equal(prev.kSharpStrengthMin, 0, 'no sharpening at all in the dark at 0%');
  for (let s = 0.1; s <= 1.0001; s += 0.1) {
    const c = nisConfig(s);
    assert.ok(c.kSharpStrengthMin >= prev.kSharpStrengthMin && c.kSharpStrengthMin + c.kSharpStrengthScale > prev.kSharpStrengthMin + prev.kSharpStrengthScale, `stronger at ${s}`);
    assert.ok(c.kSharpLimitMin >= 0.1 && c.kSharpLimitMin >= prev.kSharpLimitMin, `limit at ${s}`);
    prev = c;
  }
  assert.deepEqual(nisConfig(7), nisConfig(1), 'clamped');
  assert.deepEqual(nisConfig(-1), nisConfig(0));
});

test('AMD\'s sharpness: 100% is RCAS at its sharpest, each step down halves it', () => {
  assert.equal(rcasSharpness(1), 1);
  assert.equal(rcasSharpness(0.5), 0.5);
  assert.equal(rcasSharpness(0), 0.25);
  assert.equal(rcasSharpness(2), 1, 'clamped');
});

/** Rough shape checks on GLSL: balanced brackets, a main, and an output. */
function checkShader(name: string, src: string, uniforms: string[]): void {
  const count = (re: RegExp) => (src.match(re) ?? []).length;
  assert.equal(count(/\{/g), count(/\}/g), `${name}: braces`);
  assert.equal(count(/\(/g), count(/\)/g), `${name}: parentheses`);
  assert.equal(count(/\[/g), count(/\]/g), `${name}: brackets`);
  assert.match(src, /void main\(\)/, `${name}: main`);
  assert.match(src, /out vec4 fragColor;/, `${name}: output`);
  assert.doesNotMatch(src, /#version/, `${name}: three adds the version line`);
  for (const u of uniforms) assert.match(src, new RegExp(`uniform \\w+ ${u};`), `${name}: uniform ${u}`);
}

test('the shaders are well formed and declare what the pipeline sets', () => {
  checkShader('EASU', EASU_FRAGMENT, ['tex', 'inSize', 'outSize']);
  checkShader('RCAS', RCAS_FRAGMENT, ['tex', 'size', 'sharp']);
  const nis = Object.keys(nisConfig(0.5));
  checkShader('NVScaler', NIS_SCALER_FRAGMENT, ['tex', 'inSize', 'outSize', 'coef', ...nis]);
  checkShader('NVSharpen', NIS_SHARPEN_FRAGMENT, ['tex', 'inSize', 'outSize', ...nis]);
  // texelFetch keeps every read exact (no filtering surprises); NVScaler's one colour tap is bilinear by design
  assert.equal((NIS_SCALER_FRAGMENT.match(/\btexture\(/g) ?? []).length, 1);
  assert.doesNotMatch(EASU_FRAGMENT, /\btexture\(/);
});

test('the scene target is drawn into as the canvas is: display-referred, multisampled, 8-bit, and the depth buffer dropped', () => {
  const target = makeSceneTarget();
  assert.equal((target as unknown as { isXRRenderTarget: boolean }).isXRRenderTarget, true, 'three tone-maps and encodes into it like the canvas');
  assert.equal(target.texture.colorSpace, THREE.SRGBColorSpace);
  assert.equal(target.texture.type, THREE.UnsignedByteType);
  assert.equal(target.samples, 4);
  assert.ok(target.depthBuffer && !target.resolveDepthBuffer && !target.stencilBuffer);
  assert.equal(target.texture.minFilter, THREE.LinearFilter, 'NVScaler takes one bilinear colour tap');
  assert.equal(target.texture.internalFormat, 'RGBA8', 'the same plain format for the multisampled buffer and the texture it resolves into');
  target.dispose();
});

test('the pipeline sizes its targets to the render scale, and follows a change of method or scale', () => {
  const up = new Upscaler();
  try {
    up.configure({ method: 'fsr', scale: 0.67, sharpness: 0.5 });
    up.setSize(3819, 1993);
    assert.deepEqual(up.info, { method: 'fsr', scale: 0.67, sharpness: 0.5, input: [2559, 1335], output: [3819, 1993] });
    up.configure({ method: 'nis', scale: 1, sharpness: 1 });
    assert.deepEqual(up.info.input, [3819, 1993], 'at 100% the world is drawn at the canvas size');
    up.configure({ method: 'fsr', scale: 0.1, sharpness: 2 });
    assert.deepEqual([up.info.scale, up.info.sharpness], [MIN_SCALE, 1], 'clamped to what the upscalers are built for');
    up.setSize(0, 0);
    assert.deepEqual(up.info.output, [3819, 1993], 'an empty canvas changes nothing');
  } finally {
    up.dispose();
  }
});

test('the upscaling settings belong to this computer, and bad values fall back', () => {
  assert.equal(DEFAULT_SETTINGS.upscaler, 'auto');
  assert.equal(DEFAULT_SETTINGS.renderScale, 100);
  assert.equal(DEFAULT_SETTINGS.sharpness, 0.5);
  const saved = { ...DEFAULT_SETTINGS, upscaler: 'fsr' as const, renderScale: 50 as const, sharpness: 1 };
  const current = { ...DEFAULT_SETTINGS, upscaler: 'nis' as const, renderScale: 77 as const, sharpness: 0.2 };
  const out = withDeviceSettings(saved, current);
  assert.deepEqual([out.upscaler, out.renderScale, out.sharpness], ['nis', 77, 0.2], 'loading a save keeps this PC\'s upscaling');
  assert.equal(sanitizeSettings({ upscaler: 'dlss' }).upscaler, 'auto');
  assert.equal(sanitizeSettings({ upscaler: 'nis' }).upscaler, 'nis');
  assert.equal(sanitizeSettings({ renderScale: 80 }).renderScale, 100);
  assert.equal(sanitizeSettings({ renderScale: '67' }).renderScale, 100, 'a number, not a string');
  assert.equal(sanitizeSettings({ renderScale: 67 }).renderScale, 67);
  assert.equal(sanitizeSettings({ sharpness: 3 }).sharpness, 1);
  assert.equal(sanitizeSettings({ sharpness: -1 }).sharpness, 0);
  assert.equal(sanitizeSettings({ sharpness: 0.3 }).sharpness, 0.3);
  assert.equal(sanitizeSettings({ sharpness: 'max' }).sharpness, 0.5);
  assert.equal(sanitizeSettings({ sharpness: Number.NaN }).sharpness, 0.5);
});

test('the low-latency 3D view: Auto turns it on for Intel graphics only, On and Off decide for any card, and older settings get Auto', () => {
  assert.equal(lowLatencyCanvas('auto', describeGpu(INTEL)), true);
  for (const r of [RTX, RADEON, SWIFTSHADER, '']) assert.equal(lowLatencyCanvas('auto', describeGpu(r)), false, r || 'unknown card');
  for (const r of [RTX, INTEL, SWIFTSHADER]) {
    assert.equal(lowLatencyCanvas('on', describeGpu(r)), true);
    assert.equal(lowLatencyCanvas('off', describeGpu(r)), false);
  }
  const old = { ...DEFAULT_SETTINGS } as Partial<typeof DEFAULT_SETTINGS>;
  delete old.lowLatency;
  assert.equal(sanitizeSettings(old).lowLatency, 'auto', 'settings saved before it');
  assert.equal(sanitizeSettings({ ...DEFAULT_SETTINGS, lowLatency: 'sometimes' }).lowLatency, 'auto');
  assert.equal(sanitizeSettings({ ...DEFAULT_SETTINGS, lowLatency: 'off' }).lowLatency, 'off');
  // it belongs to the computer, not the career: loading a save keeps this PC's choice
  assert.equal(withDeviceSettings({ ...DEFAULT_SETTINGS, lowLatency: 'on' }, { ...DEFAULT_SETTINGS, lowLatency: 'off' }).lowLatency, 'off');
});
