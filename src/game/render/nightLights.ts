/**
 * What lights up after dark, all driven by one number (`night`, 0 by day, 1
 * at night, see daylight.ts) so nothing here costs a real light:
 * - pools of lamplight on the ground under the yard lights and at the docks,
 *   and headlight beams, are additive decals that are skipped entirely by day;
 * - lit windows and lamp heads glow (an emissive material);
 * - the warehouse interior is lit from within: every lit material is patched
 *   so whatever stands inside the building (racks, forklifts, people, pallets)
 *   gets extra light, which is what makes the cutaway read at night.
 */
import * as THREE from 'three';
import { mergeGeometries } from 'three/examples/jsm/utils/BufferGeometryUtils.js';
import { BUILDING } from '../layout/siteLayout';
import { beamTexture, glowTexture } from './textures';

/** Shared by every patched material: how much light the warehouse interior adds, and where the interior is. */
const INDOOR = {
  wfIndoor: { value: new THREE.Color(0, 0, 0) },
  wfIndoorBox: { value: new THREE.Vector4(BUILDING.x0 + 0.05, BUILDING.z0 + 0.05, BUILDING.x1 - 0.05, BUILDING.z1 - 0.05) },
  wfIndoorTop: { value: BUILDING.height - 0.45 },
};
const INDOOR_LIGHT = new THREE.Color('#fff4e2');

/**
 * Adds the interior light to a Lambert material: a world-position test in the
 * fragment shader, a few instructions, no extra pass. Every patched material
 * shares one compiled program per variant (the cache key is this function).
 */
function indoorPatch(shader: THREE.WebGLProgramParametersWithUniforms): void {
  Object.assign(shader.uniforms, INDOOR);
  shader.vertexShader = shader.vertexShader.replace('#include <common>', '#include <common>\nvarying vec3 vWfWorld;').replace(
    '#include <project_vertex>',
    `#include <project_vertex>
	vec4 wfWorld = vec4( transformed, 1.0 );
	#ifdef USE_INSTANCING
	wfWorld = instanceMatrix * wfWorld;
	#endif
	vWfWorld = ( modelMatrix * wfWorld ).xyz;`,
  );
  shader.fragmentShader = shader.fragmentShader
    .replace('#include <common>', '#include <common>\nvarying vec3 vWfWorld;\nuniform vec3 wfIndoor;\nuniform vec4 wfIndoorBox;\nuniform float wfIndoorTop;')
    .replace(
      'vec3 outgoingLight = ',
      `float wfIn = step( wfIndoorBox.x, vWfWorld.x ) * step( vWfWorld.x, wfIndoorBox.z ) * step( wfIndoorBox.y, vWfWorld.z ) * step( vWfWorld.z, wfIndoorBox.w ) * step( vWfWorld.y, wfIndoorTop );
	reflectedLight.indirectDiffuse += diffuseColor.rgb * wfIndoor * wfIn;
	vec3 outgoingLight = `,
    );
}

/** A Lambert material that the interior lighting reaches. */
export function litMaterial(params: THREE.MeshLambertMaterialParameters = {}): THREE.MeshLambertMaterial {
  const m = new THREE.MeshLambertMaterial(params);
  m.onBeforeCompile = indoorPatch;
  return m;
}

let night = 0;
let glowing: THREE.MeshLambertMaterial | null = null;
let pool: THREE.MeshBasicMaterial | null = null;
let beam: THREE.MeshBasicMaterial | null = null;

/** Lit windows and lamp heads: their own colours by day, a warm glow at night. */
export function glowingMaterial(): THREE.MeshLambertMaterial {
  if (!glowing) {
    glowing = litMaterial({ vertexColors: true, emissive: '#ffd79a', emissiveIntensity: 0 });
    glowing.userData.shared = true;
    setNight(night);
  }
  return glowing;
}

function additive(map: THREE.Texture, color: string): THREE.MeshBasicMaterial {
  const m = new THREE.MeshBasicMaterial({ map, color, transparent: true, depthWrite: false, blending: THREE.AdditiveBlending, opacity: 0 });
  m.userData.shared = true;
  return m;
}

/** Pools of light on the ground (yard lamps, dock floodlights). */
function poolMaterial(): THREE.MeshBasicMaterial {
  if (!pool) {
    pool = additive(glowTexture(), '#ffc27a');
    setNight(night);
  }
  return pool;
}

/** Headlight beams on the ground in front of trucks, the yard tractor and forklifts. */
function beamMaterial(): THREE.MeshBasicMaterial {
  if (!beam) {
    beam = additive(beamTexture(), '#fff0d0');
    setNight(night);
  }
  return beam;
}

export interface PoolSpot {
  x: number;
  z: number;
  /** Radius, metres. */
  r: number;
  y?: number;
}

/** Pools of lamplight on the ground, merged into one mesh (drawn only after dark). */
export function lightPools(spots: readonly PoolSpot[]): THREE.Mesh {
  const parts = spots.map((p) => {
    const g = new THREE.PlaneGeometry(p.r * 2, p.r * 2);
    g.rotateX(-Math.PI / 2);
    g.translate(p.x, p.y ?? 0.06, p.z);
    return g;
  });
  const geo = parts.length ? mergeGeometries(parts, false) : new THREE.BufferGeometry();
  for (const g of parts) g.dispose();
  const m = new THREE.Mesh(geo, poolMaterial());
  m.name = 'lamplight';
  m.renderOrder = 3;
  return m;
}

/** A headlight beam `len` long and `width` wide starting at local x = `x0`, pointing along +x (the way vehicles are modelled). */
export function headlightBeam(x0: number, len: number, width: number, y: number): THREE.Mesh {
  const g = new THREE.PlaneGeometry(len, width);
  g.rotateX(-Math.PI / 2);
  g.translate(x0 + len / 2, y, 0);
  const m = new THREE.Mesh(g, beamMaterial());
  m.renderOrder = 3;
  return m;
}

/** Turn the night lighting up or down; called once a frame. */
export function setNight(value: number): void {
  const n = Math.max(0, Math.min(1, value));
  night = n;
  if (glowing) glowing.emissiveIntensity = n * 1.1;
  if (pool) {
    pool.opacity = n * 0.6;
    pool.visible = n > 0.01;
  }
  if (beam) {
    beam.opacity = n * 0.5;
    beam.visible = n > 0.01;
  }
  INDOOR.wfIndoor.value.copy(INDOOR_LIGHT).multiplyScalar(n * 0.62);
}
