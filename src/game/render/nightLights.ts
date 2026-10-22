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

/** Lit bay lamps whose light reaches what stands near them, at most (render/bayLights.ts sets them). */
export const BAY_LAMPS = 4;

/** Shared by every patched material: how much light the warehouse interior adds, and where the interior is. */
const INDOOR = {
  wfIndoor: { value: new THREE.Color(0, 0, 0) },
  wfIndoorBox: { value: new THREE.Vector4(BUILDING.x0 + 0.05, BUILDING.z0 + 0.05, BUILDING.x1 - 0.05, BUILDING.z1 - 0.05) },
  wfIndoorTop: { value: BUILDING.height - 0.45 },
  // the bay lamps' light (setBayLamps): each lamp's point (xyz) and strength (w), how many are lit, colour and reach
  wfLamps: { value: Array.from({ length: BAY_LAMPS }, () => new THREE.Vector4()) },
  wfLampCount: { value: 0 },
  wfLampColor: { value: new THREE.Color('#ffd7a0') },
  wfLampReach: { value: 6 },
};
const INDOOR_LIGHT = new THREE.Color('#fff4e2');
/**
 * How strong the interior's own light is at full night, by material tier. The flat tier's was tuned when it was the
 * only one it reached; the physically based tier's (first lit post-v1.16, M3) is lower, set from matched night shots
 * so the high-bay pools and the dock lamps still read on the floor and the racks keep their contrast.
 */
const INDOOR_STRENGTH = { pbr: 0.32, flat: 0.62 };

/**
 * Adds the interior light to a lit material: a world-position test in the
 * fragment shader, a few instructions, no extra pass. Every patched material
 * shares one compiled program per variant (the cache key is this function).
 * The light goes into the diffuse light where each shader sums it: the Standard
 * shader (the GPU tier) adds it up into `totalDiffuse` before its `outgoingLight`
 * line, the Lambert one in that line. Added at `outgoingLight` in a Standard
 * shader it came too late and lit nothing (found post-v1.16, M3: on every GPU
 * the interior had no light of its own at night).
 */
export function indoorPatch(shader: { uniforms: Record<string, THREE.IUniform>; vertexShader: string; fragmentShader: string }): void {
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
  const light = `float wfIn = step( wfIndoorBox.x, vWfWorld.x ) * step( vWfWorld.x, wfIndoorBox.z ) * step( wfIndoorBox.y, vWfWorld.z ) * step( vWfWorld.z, wfIndoorBox.w ) * step( vWfWorld.y, wfIndoorTop );
	reflectedLight.indirectDiffuse += material.diffuseColor * wfIndoor * wfIn;
	if ( wfLampCount > 0 ) {
		vec3 wfN = inverseTransformDirection( normal, viewMatrix );
		for ( int wfI = 0; wfI < ${BAY_LAMPS}; wfI ++ ) {
			if ( wfI >= wfLampCount ) break;
			vec3 wfL = wfLamps[ wfI ].xyz - vWfWorld;
			float wfD = length( wfL );
			float wfF = max( 0.0, 1.0 - wfD / wfLampReach );
			reflectedLight.indirectDiffuse += material.diffuseColor * wfLampColor * ( wfLamps[ wfI ].w * wfF * wfF * max( dot( wfN, wfL / max( wfD, 1e-3 ) ), 0.0 ) );
		}
	}
	`;
  const fs = shader.fragmentShader.replace(
    '#include <common>',
    `#include <common>\nvarying vec3 vWfWorld;\nuniform vec3 wfIndoor;\nuniform vec4 wfIndoorBox;\nuniform float wfIndoorTop;\nuniform vec4 wfLamps[ ${BAY_LAMPS} ];\nuniform int wfLampCount;\nuniform vec3 wfLampColor;\nuniform float wfLampReach;`,
  );
  const hook = fs.includes('vec3 totalDiffuse = ') ? 'vec3 totalDiffuse = ' : 'vec3 outgoingLight = ';
  shader.fragmentShader = fs.replace(hook, light + hook);
}

/**
 * How surfaces are shaded. 'pbr' (the default on a GPU): physically based
 * MeshStandardMaterial, with roughness and metalness per kind of surface and
 * the environment map's reflections (see WorldRenderer). 'flat': the cheaper
 * MeshLambertMaterial, for PCs that draw WebGL in software, where every
 * fragment instruction shows. Chosen once, before the first material is made.
 */
export type MaterialTier = 'pbr' | 'flat';
let tier: MaterialTier = 'pbr';

export function setMaterialTier(t: MaterialTier): void {
  tier = t;
}

export function materialTier(): MaterialTier {
  return tier;
}

/** A lit material of either tier: everything the layers read or set is on both. */
export type LitMaterial = THREE.MeshLambertMaterial | THREE.MeshStandardMaterial;

/** The parameters the layers use, common to both material classes. */
export type LitParams = Pick<
  THREE.MeshStandardMaterialParameters,
  'map' | 'color' | 'vertexColors' | 'emissive' | 'emissiveIntensity' | 'transparent' | 'opacity' | 'depthWrite' | 'polygonOffset' | 'polygonOffsetFactor' | 'polygonOffsetUnits' | 'side'
>;

/**
 * What a surface is made of, for the PBR tier. Roughness 1 is matt (cardboard,
 * concrete), 0 a mirror; metalness 1 is bare metal, 0 paint, plastic, wood.
 */
export interface Surface {
  roughness?: number;
  metalness?: number;
}

/** Painted and coated things: the default for everything not given a surface of its own. */
export const SURFACE_DEFAULT: Required<Surface> = { roughness: 0.82, metalness: 0 };

/** A lit material that the interior lighting reaches (Standard or Lambert, by tier). */
export function litMaterial(params: LitParams = {}, surface: Surface = {}): LitMaterial {
  const m =
    tier === 'pbr'
      ? new THREE.MeshStandardMaterial({ ...params, roughness: surface.roughness ?? SURFACE_DEFAULT.roughness, metalness: surface.metalness ?? SURFACE_DEFAULT.metalness })
      : new THREE.MeshLambertMaterial(params);
  m.onBeforeCompile = indoorPatch;
  return m;
}

let night = 0;
/** The interior's own light at night: on for players; screenshots turn it off to compare (WorldRenderer.debugIndoor). */
let indoorOn = true;
/** How wet the ground is (0..1): lamplight spreads a little brighter on wet asphalt and concrete (setWetness). */
let wetness = 0;
let glowing: LitMaterial | null = null;
let pool: THREE.MeshBasicMaterial | null = null;
let beam: THREE.MeshBasicMaterial | null = null;

/** Lit windows and lamp heads: their own colours by day, a warm glow at night. */
export function glowingMaterial(): LitMaterial {
  if (!glowing) {
    glowing = litMaterial({ vertexColors: true, emissive: '#ffd79a', emissiveIntensity: 0 }, { roughness: 0.6 });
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

/** How wet the ground is (geo.ts setGroundWeather): after dark the pools of lamplight show a little brighter on it. */
export function setWetness(value: number): void {
  const w = Math.max(0, Math.min(1, value));
  if (w === wetness) return;
  wetness = w;
  setNight(night);
}

/**
 * The lit bay lamps' light for every patched material (render/bayLights.ts): up to BAY_LAMPS points, each with its
 * strength (0 dark); none switches it off. Diffuse light that falls off with distance onto the surfaces turned towards
 * it: no shadow, no highlight, no extra pass, nothing per fragment while none is lit.
 */
export function setBayLamps(lamps: readonly { x: number; y: number; z: number; strength: number }[]): void {
  const n = Math.min(BAY_LAMPS, lamps.length);
  for (let i = 0; i < n; i++) {
    const l = lamps[i]!;
    INDOOR.wfLamps.value[i]!.set(l.x, l.y, l.z, l.strength);
  }
  INDOOR.wfLampCount.value = n;
}

/** The bay lamps' light as set (tests). */
export function bayLampState(): { count: number; lamps: [number, number, number, number][] } {
  return { count: INDOOR.wfLampCount.value, lamps: INDOOR.wfLamps.value.slice(0, INDOOR.wfLampCount.value).map((v) => [v.x, v.y, v.z, v.w]) };
}

/** Turn the night lighting up or down; called once a frame. */
export function setNight(value: number): void {
  const n = Math.max(0, Math.min(1, value));
  night = n;
  if (glowing) glowing.emissiveIntensity = n * 1.1;
  if (pool) {
    pool.opacity = n * (0.6 + 0.28 * wetness);
    pool.visible = n > 0.01;
  }
  if (beam) {
    beam.opacity = n * 0.5;
    beam.visible = n > 0.01;
  }
  INDOOR.wfIndoor.value.copy(INDOOR_LIGHT).multiplyScalar(indoorOn ? n * INDOOR_STRENGTH[tier] : 0);
}

/** Turn the interior's own light off or back on (screenshots compare without it). */
export function setIndoorLight(on: boolean): void {
  if (on === indoorOn) return;
  indoorOn = on;
  setNight(night);
}
