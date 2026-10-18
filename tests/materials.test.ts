/**
 * Surfaces: the two material tiers (physically based on a GPU, flat in
 * software) and the interior-light shader patch they share.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { SURFACE_DEFAULT, indoorPatch, litMaterial, materialTier, setMaterialTier } from '../src/game/render/nightLights';
import { claddingMaterial, steelMaterial, vehicleMaterial, vertexColorMaterial } from '../src/game/render/geo';

/** The shader patch a material compiles with (read as data, not called). */
const hook = (m: THREE.Material): unknown => (m as unknown as { onBeforeCompile: unknown }).onBeforeCompile;

test('on a GPU, lit materials are physically based with a surface of their own; in software they are flat', () => {
  const was = materialTier();
  try {
    setMaterialTier('pbr');
    const paint = litMaterial({ vertexColors: true });
    assert.ok(paint instanceof THREE.MeshStandardMaterial);
    assert.equal(paint.roughness, SURFACE_DEFAULT.roughness);
    assert.equal(paint.metalness, SURFACE_DEFAULT.metalness);
    assert.ok(paint.vertexColors);
    const body = litMaterial({ vertexColors: true }, { roughness: 0.4, metalness: 0.1 });
    assert.ok(body instanceof THREE.MeshStandardMaterial && body.roughness === 0.4 && body.metalness === 0.1);
    assert.ok(paint.roughness > body.roughness, 'bodywork is shinier than cladding and cartons');
    const decal = litMaterial({ transparent: true, opacity: 0.8, depthWrite: false });
    assert.ok(decal.transparent && decal.opacity === 0.8 && !decal.depthWrite);
    assert.equal(hook(paint), indoorPatch, 'the interior light reaches it');

    setMaterialTier('flat');
    const flat = litMaterial({ vertexColors: true }, { roughness: 0.4 });
    assert.ok(flat instanceof THREE.MeshLambertMaterial);
    assert.ok(flat.vertexColors);
    assert.equal(hook(flat), indoorPatch);
  } finally {
    setMaterialTier(was);
  }
});

test('the shared surfaces are made once each, and rank cartons duller than cladding, cladding duller than steel, steel duller than bodywork', () => {
  const was = materialTier();
  try {
    setMaterialTier('pbr');
    const paint = vertexColorMaterial() as THREE.MeshStandardMaterial;
    const clad = claddingMaterial() as THREE.MeshStandardMaterial;
    const steel = steelMaterial() as THREE.MeshStandardMaterial;
    const body = vehicleMaterial() as THREE.MeshStandardMaterial;
    for (const m of [paint, clad, steel, body]) assert.ok(m.userData.shared && m.vertexColors, 'shared and vertex coloured');
    assert.equal(claddingMaterial(), clad);
    assert.equal(steelMaterial(), steel);
    assert.ok(paint.roughness > clad.roughness && clad.roughness > steel.roughness && steel.roughness > body.roughness, 'rougher to shinier');
    assert.ok(steel.metalness > clad.metalness && clad.metalness > paint.metalness, 'steel reads most as metal');
  } finally {
    setMaterialTier(was);
  }
});

test('the interior-light patch finds its hooks in both shaders', () => {
  for (const name of ['lambert', 'standard'] as const) {
    const lib = THREE.ShaderLib[name];
    const shader = { uniforms: {}, vertexShader: lib.vertexShader, fragmentShader: lib.fragmentShader };
    indoorPatch(shader);
    assert.ok(shader.vertexShader.includes('vWfWorld'), `${name}: world position passed on`);
    assert.ok(shader.fragmentShader.includes('wfIndoor * wfIn'), `${name}: interior light added`);
    assert.ok('wfIndoor' in shader.uniforms && 'wfIndoorBox' in shader.uniforms, `${name}: uniforms`);
  }
});
