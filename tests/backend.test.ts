/**
 * The graphics API: which one a setting asks for, what players see it called,
 * and the bits of the WebGPU path that are plain arithmetic (the sky's clear
 * colour) or wiring (the interior light's form), all without a GPU.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { AUTO_API, apiLabel, wantsWebGPU } from '../src/game/render/backend';
import { apiChoiceLabel, neutralToneMap, rendererChoices } from '../src/game/render/graphics';
import { indoorPatch, litMaterial, setMaterialTier, type LitMaterial } from '../src/game/render/nightLights';
import { DEFAULT_SETTINGS, withDeviceSettings } from '../src/game/save/saveSystem';

const WINDOWS = 'Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) WareFlow/1.4.0 Chrome/152.0.0.0 Electron/44.7.0 Safari/537.36';
const MAC = 'Mozilla/5.0 (Macintosh; Intel Mac OS X 10_15_7) AppleWebKit/537.36 (KHTML, like Gecko) WareFlow/1.4.0 Chrome/152.0.0.0 Electron/44.7.0 Safari/537.36';

test('Auto asks for WebGPU first; DirectX 11 never does', () => {
  assert.equal(AUTO_API, 'webgpu');
  assert.equal(wantsWebGPU('auto'), true);
  assert.equal(wantsWebGPU('webgpu'), true);
  assert.equal(wantsWebGPU('webgl'), false);
  assert.equal(DEFAULT_SETTINGS.renderer, 'auto');
});

test('the API is named the way players know it', () => {
  assert.equal(apiLabel('webgpu', '', WINDOWS), 'DirectX 12');
  assert.equal(apiLabel('webgpu', '', MAC), 'Metal');
  assert.equal(apiLabel('webgl', 'ANGLE (NVIDIA, NVIDIA GeForce RTX 5070 Ti (0x00002C05) Direct3D11 vs_5_0 ps_5_0, D3D11)', WINDOWS), 'DirectX 11');
  assert.equal(apiLabel('webgl', 'ANGLE (Apple, ANGLE Metal Renderer: Apple M3, Unspecified Version)', MAC), 'Metal');
  assert.equal(apiLabel('webgl', 'ANGLE (Google, Vulkan 1.3.0 (SwiftShader Device (Subzero) (0x0000C0DE)), SwiftShader driver)', WINDOWS), 'Software');

  assert.deepEqual(
    rendererChoices(WINDOWS).map((c) => c.label),
    ['Auto', 'DirectX 12', 'DirectX 11'],
  );
  assert.deepEqual(
    rendererChoices(MAC).map((c) => c.label),
    ['Auto', 'WebGPU', 'WebGL'],
  );
  assert.equal(apiChoiceLabel('webgl', WINDOWS), 'DirectX 11');
});

test('the graphics API belongs to the computer, not the save', () => {
  const saved = { ...DEFAULT_SETTINGS, renderer: 'webgl' as const, volume: 0.2 };
  const current = { ...DEFAULT_SETTINGS, renderer: 'webgpu' as const, volume: 0.9 };
  const out = withDeviceSettings(saved, current);
  assert.equal(out.renderer, 'webgpu');
  assert.equal(out.volume, 0.2);
});

test('the sky clear colour is tone-mapped the way the GPU maps everything else (Khronos PBR Neutral)', () => {
  const out = new THREE.Color();
  // below the knee only the small toe offset applies
  const dim = neutralToneMap({ r: 0.3, g: 0.4, b: 0.5 }, out);
  assert.ok(Math.abs(dim.r - 0.26) < 1e-9 && Math.abs(dim.g - 0.36) < 1e-9 && Math.abs(dim.b - 0.46) < 1e-9);
  assert.deepEqual(neutralToneMap({ r: 0, g: 0, b: 0 }, out).toArray(), [0, 0, 0]);
  // bright colours are compressed below 1 and keep their order
  const sky = neutralToneMap({ r: 0.81, g: 0.85, b: 0.94 }, new THREE.Color());
  assert.ok(sky.b < 0.94 && sky.b > sky.g && sky.g > sky.r);
  const white = neutralToneMap({ r: 4, g: 4, b: 4 }, new THREE.Color());
  assert.ok(white.r < 1 && white.r > 0.95);
});

test('the interior light comes as the GLSL patch unless the WebGPU renderer brings its own', () => {
  const marked: LitMaterial[] = [];
  try {
    setMaterialTier('pbr', (m) => marked.push(m));
    const m = litMaterial({ vertexColors: true });
    assert.deepEqual(marked, [m]);
    assert.notEqual((m as unknown as { onBeforeCompile: unknown }).onBeforeCompile, indoorPatch);
  } finally {
    setMaterialTier('pbr');
  }
  const back = litMaterial({ vertexColors: true });
  assert.equal((back as unknown as { onBeforeCompile: unknown }).onBeforeCompile, indoorPatch);
  assert.equal(marked.length, 1);
});
