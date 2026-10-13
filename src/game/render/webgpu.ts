/**
 * The WebGPU side of the renderer: Three.js's WebGPURenderer, which Chromium
 * runs on Direct3D 12 on Windows and on Metal on macOS. Loaded only when the
 * game draws with WebGPU (see backend.ts), so the WebGL path never downloads
 * it. Everything the layers make (standard Three.js materials, sprites,
 * instanced meshes, canvas textures) WebGPURenderer converts by itself; the
 * one custom shader, the warehouse's interior light at night, is a TSL node
 * here instead of the GLSL patch the WebGL renderer uses.
 */
import { Color, LinearSRGBColorSpace, NeutralToneMapping, NoToneMapping, PMREMGenerator, SRGBColorSpace, WebGPURenderer, type Node, type Scene, type Texture } from 'three/webgpu';
import { context, diffuseColor, float, materialEmissive, positionWorld, step, toneMapping, uniform, workingToColorSpace } from 'three/tsl';
import { indoorLight, type LitMaterial } from './nightLights';
import { neutralToneMap } from './graphics';

export { createPost } from './postprocess';
export { createParticles } from './particles';

/**
 * A core WebGPU adapter and its device: a real GPU with every core feature, which in Chromium means Direct3D 12
 * on Windows and Metal on macOS (Dawn's D3D11 and OpenGL ES adapters are "compatibility" ones and never core).
 * Null when there is none, or only a software one; the game then draws with WebGL.
 */
export async function requestDevice(): Promise<{ device: GPUDevice; info: GPUAdapterInfo } | null> {
  const gpu = typeof navigator !== 'undefined' ? navigator.gpu : undefined;
  if (!gpu) return null;
  // Chromium on Windows ignores powerPreference (and says so in the console): the desktop app already asks
  // Windows for the fast GPU (desktop/main.mjs); on a Mac with two GPUs it picks the discrete one
  const windows = /Windows/.test(navigator.userAgent);
  // featureLevel is newer than the DOM typings: core (the default) is spelled out because compatibility is what Three asks for
  const options: GPURequestAdapterOptions & { featureLevel: 'core' } = { featureLevel: 'core', ...(windows ? {} : { powerPreference: 'high-performance' }) };
  const adapter = await gpu.requestAdapter(options).catch(() => null);
  if (!adapter || adapter.info.isFallbackAdapter) return null;
  try {
    const device = await adapter.requestDevice({ requiredFeatures: [...adapter.features] as GPUFeatureName[] });
    return { device, info: adapter.info };
  } catch {
    return null;
  }
}

/** The interior light as a TSL node: the same world-space box test as the GLSL patch, added to the emissive term. */
function indoorEmissive() {
  const { colour, box, top } = indoorLight;
  const p = positionWorld;
  const inside = step(box.x, p.x).mul(step(p.x, box.z)).mul(step(box.y, p.z)).mul(step(p.z, box.w)).mul(step(p.y, top));
  // the uniform holds the same Color object setNight() updates every frame
  return materialEmissive.add(diffuseColor.rgb.mul(uniform(colour)).mul(inside));
}

/** One node shared by every lit material, so they share their shaders too. */
let indoorNode: ReturnType<typeof indoorEmissive> | null = null;

/**
 * Gives a lit material the interior light. WebGPURenderer turns each standard material into its node
 * equivalent the first time it draws it, copying the material's fields, so an `emissiveNode` set here
 * comes along (the material's own emissive colour and strength stay in through `materialEmissive`).
 */
export function addIndoorLightNode(m: LitMaterial): void {
  indoorNode ??= indoorEmissive();
  Object.assign(m, { emissiveNode: indoorNode });
}

/**
 * Tone mapping and sRGB applied by each material as it draws, straight to the screen, the way the WebGL
 * renderer does it. Left to itself WebGPURenderer draws the whole frame into an off-screen half-float
 * buffer (multisampled) and tone-maps it in one more full-screen pass, which cost Intel Xe graphics 7–15 %
 * of their frame rate at 4K. A post-processing pass (ambient occlusion, bloom) brings that buffer back on
 * purpose.
 */
const screenOutput = context({
  // both nodes keep the alpha of a vec4 they are given (the tone-mapping node's vec3 typing notwithstanding)
  getOutput: (color: Node<'vec4'>) => workingToColorSpace(toneMapping(NeutralToneMapping, float(1), color as unknown as Node<'vec3'>), SRGBColorSpace),
});

export function createWebGPURenderer(device: GPUDevice): WebGPURenderer {
  return new WebGPURenderer({ device, antialias: true });
}

/**
 * How a frame reaches the screen: 'screen' as above, or 'post' through the post-processing pass
 * (postprocess.ts), which draws the world into a linear buffer and tone-maps it at the end itself.
 * Switching rebuilds the shaders (the renderer's context is part of their cache key).
 */
export type OutputMode = 'screen' | 'post';
const modes = new WeakMap<WebGPURenderer, OutputMode>();

export function setOutputMode(renderer: WebGPURenderer, mode: OutputMode): void {
  modes.set(renderer, mode);
  if (mode === 'screen') {
    renderer.toneMapping = NoToneMapping;
    renderer.outputColorSpace = LinearSRGBColorSpace;
    renderer.contextNode = screenOutput;
  } else {
    // read by the pass's final tone-mapping step, not by the materials
    renderer.toneMapping = NeutralToneMapping;
    renderer.outputColorSpace = SRGBColorSpace;
    renderer.contextNode = context();
  }
}

/** After the shared output settings (backend.ts): draw straight to the screen, as above. */
export function drawStraightToScreen(renderer: WebGPURenderer): void {
  setOutputMode(renderer, 'screen');
}

/** The sky and surroundings as a prefiltered environment map, generated on the GPU (in linear light, without the screen output). */
export function webgpuEnvironment(renderer: WebGPURenderer, scene: Scene, sigma: number): Texture {
  const output = renderer.contextNode;
  renderer.contextNode = context();
  const pmrem = new PMREMGenerator(renderer);
  const texture = pmrem.fromScene(scene, sigma).texture;
  pmrem.dispose();
  renderer.contextNode = output;
  return texture;
}

const clear = new Color();

/**
 * The sky behind everything. Through the post-processing pass it is the scene's background, tone-mapped
 * with the rest at the end; straight to the screen it is the clear colour, tone-mapped and in sRGB here
 * like the materials' output (the background is not drawn through them).
 */
export function clearTo(renderer: WebGPURenderer, scene: Scene, colour: Color): void {
  if (modes.get(renderer) === 'post') {
    if (scene.background instanceof Color) scene.background.copy(colour);
    else scene.background = colour.clone();
    return;
  }
  scene.background = null;
  // stored as the sRGB numbers themselves, which the renderer writes to the screen unchanged
  renderer.setClearColor(neutralToneMap(colour, clear).convertLinearToSRGB(), 1);
}
