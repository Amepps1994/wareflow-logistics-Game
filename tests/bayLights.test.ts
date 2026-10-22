/**
 * The bay lamps' light (render/bayLights.ts, nightLights.ts setBayLamps): at most BAY_LAMPS lit lamps, the ones nearest
 * the view, light the threshold inside their doors at night; none by day, with no lamp lit or with it switched off;
 * never at Low or Balanced; and the shared interior patch carries it to every lit material.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import * as THREE from 'three';
import { BAY_LIGHT, BayLights, type LitLamp } from '../src/game/render/bayLights';
import { BAY_LAMPS, bayLampState, indoorPatch } from '../src/game/render/nightLights';
import { GRAPHICS, devBayLights } from '../src/game/render/graphics';
import { DOCK_WALL_Z } from '../src/game/layout/siteLayout';

const lamp = (doorX: number): LitLamp => ({ x: doorX - 2.1, y: 2.4, z: DOCK_WALL_Z - 0.3, doorX });

test('off at Low and Balanced whatever the development switch; the presets leave it off until it is measured', () => {
  assert.equal(GRAPHICS.low.bayLights, false);
  assert.equal(GRAPHICS.balanced.bayLights, false);
  assert.equal(devBayLights('low'), false);
  assert.equal(devBayLights('balanced'), false);
});

test('the lit lamps nearest the view light their thresholds, a few at most, none by day or switched off', () => {
  const b = new BayLights();
  b.update([lamp(0)], 1, 0, 0);
  assert.equal(bayLampState().count, 0, 'off: nothing lit');
  b.setEnabled(true);
  const lamps = [-30, -20, -10, 0, 10, 20].map(lamp);
  b.update(lamps, 1, 6, DOCK_WALL_Z);
  const st = bayLampState();
  assert.equal(st.count, BAY_LAMPS);
  assert.deepEqual(st.lamps.map((l) => l[0]).sort((p, q) => p - q), [-10, 0, 10, 20], 'the nearest the view');
  assert.ok(st.lamps.every((l) => l[2] < DOCK_WALL_Z && l[3] === BAY_LIGHT.strength), 'inside the door, at full strength at night');
  b.update(lamps, 0.5, 6, DOCK_WALL_Z);
  assert.ok(bayLampState().lamps.every((l) => l[3] === BAY_LIGHT.strength / 2), 'dimmed with the dusk');
  b.update(lamps, 0, 6, DOCK_WALL_Z);
  assert.equal(bayLampState().count, 0, 'none by day');
  b.update([], 1, 6, DOCK_WALL_Z);
  assert.equal(bayLampState().count, 0, 'none with no lamp lit');
  b.update(lamps, 1, 6, DOCK_WALL_Z);
  b.setEnabled(false);
  assert.equal(bayLampState().count, 0, 'switched off: none');
});

test('the interior light and the lamps go into the diffuse light where each shader sums it (Standard: before totalDiffuse)', () => {
  for (const [lib, sum] of [
    ['standard', 'vec3 totalDiffuse = '],
    ['lambert', 'vec3 outgoingLight = '],
  ] as const) {
    const shader = { uniforms: {} as Record<string, THREE.IUniform>, vertexShader: THREE.ShaderLib[lib].vertexShader, fragmentShader: THREE.ShaderLib[lib].fragmentShader };
    indoorPatch(shader);
    const at = shader.fragmentShader.indexOf('wfIndoor * wfIn');
    assert.ok(at > 0, `${lib}: patched`);
    assert.ok(at < shader.fragmentShader.indexOf(sum), `${lib}: before the line that sums the diffuse light (after it, it lights nothing)`);
  }
});

test('the interior patch carries the lamps to every lit material: its uniforms and the term in the fragment shader', () => {
  const shader = { uniforms: {} as Record<string, THREE.IUniform>, vertexShader: THREE.ShaderLib.standard.vertexShader, fragmentShader: THREE.ShaderLib.standard.fragmentShader };
  indoorPatch(shader);
  assert.ok(shader.uniforms.wfLamps && shader.uniforms.wfLampCount, 'shared uniforms');
  assert.match(shader.fragmentShader, /if \( wfLampCount > 0 \)/, 'skipped while none is lit');
  assert.ok(shader.fragmentShader.includes(`uniform vec4 wfLamps[ ${BAY_LAMPS} ]`), 'at most BAY_LAMPS lamps');
});
