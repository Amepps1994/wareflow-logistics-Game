/**
 * Which graphics API draws the world, decided once as the game starts.
 *
 * - WebGPU: Three.js's WebGPURenderer (webgpu.ts, loaded only when used),
 *   which Chromium runs on Direct3D 12 on Windows and Metal on macOS. Only on
 *   a core adapter, which means a real GPU with every core feature.
 * - WebGL: the WebGLRenderer, which Chromium's ANGLE runs on Direct3D 11 on
 *   Windows (Metal on macOS), or in software where no GPU can be used. It is
 *   the fallback whenever WebGPU is missing or fails to start, and the only
 *   path in software, where it is much faster than Three's WebGL2 fallback.
 *
 * Settings → Display → Graphics API picks Auto (WebGPU where it can), DirectX
 * 12 or DirectX 11; the choice takes effect the next time the game starts.
 * Material tiers follow (nightLights.ts): physically based on a GPU, flat in
 * software.
 */
import * as THREE from 'three';
import type { WebGPURenderer } from 'three/webgpu';
import type { RendererChoice } from '../save/saveSystem';
import { drawsInSoftware, type Effects } from './graphics';
import type { Emitter } from './layers/vehicles';
import { setMaterialTier } from './nightLights';

export type GraphicsApi = 'webgpu' | 'webgl';

/**
 * What Auto draws with where WebGPU is available. WebGPU: on Intel Xe graphics at 1080p it runs within 7 %
 * of WebGL on Ultra to Balanced (faster on Low), everything well over 120 fps (docs/desktop-dx12-plan.md),
 * and the effects that come with it need it; DirectX 11 stays one setting away.
 */
export const AUTO_API: GraphicsApi = 'webgpu';

export interface Backend {
  readonly api: GraphicsApi;
  readonly renderer: THREE.WebGLRenderer | WebGPURenderer;
  /** No usable GPU: WebGL drawn by the CPU (SwiftShader, llvmpipe, the Basic Render Driver). */
  readonly software: boolean;
  /** What draws it, for Show FPS: DirectX 12, DirectX 11, Metal, OpenGL or Software. */
  readonly label: string;
  /** A prefiltered environment map of a scene, made on this renderer (PMREM). */
  environment(scene: THREE.Scene, sigma: number): THREE.Texture;
  /** The sky colour behind the world (the scene's background, or the screen's clear colour). */
  clearTo(scene: THREE.Scene, colour: THREE.Color): void;
  /** Called if the GPU device is lost for good (a driver reset under WebGPU); WebGL restores its own context. */
  onLost(handler: () => void): void;
  /** Draws a frame: through the post-processing pass when effects are on, else straight to the screen. */
  render(scene: THREE.Scene, camera: THREE.Camera): void;
  /**
   * The post-processing for a Graphics setting (postprocess.ts): ambient occlusion, bloom and SMAA on WebGPU;
   * null, or any effects on WebGL, means none. Returns whether any are on.
   */
  setEffects(scene: THREE.Scene, camera: THREE.Camera, effects: Effects | null): boolean;
  /** Exhaust and dust particles, simulated on the GPU (particles.ts): on WebGPU only. Returns whether they are on. */
  setParticles(scene: THREE.Scene, on: boolean): boolean;
  /** This frame's emitters and the real time that passed: the particles move on. */
  emit(emitters: readonly (Emitter | undefined)[], dt: number): void;
}

/** Whether a Graphics API setting asks for WebGPU first. */
export function wantsWebGPU(choice: RendererChoice): boolean {
  return choice === 'webgpu' || (choice === 'auto' && AUTO_API === 'webgpu');
}

/**
 * The name players know the API by: WebGPU is Direct3D 12 on Windows and Metal on a Mac (Chromium's Dawn
 * picks them); WebGL is whatever ANGLE says it runs on, from the GPU name Chromium reports.
 */
export function apiLabel(api: GraphicsApi, rendererName: string, userAgent: string): string {
  if (api === 'webgpu') return /Windows/.test(userAgent) ? 'DirectX 12' : /Mac OS X|Macintosh/.test(userAgent) ? 'Metal' : 'WebGPU';
  if (drawsInSoftware(rendererName)) return 'Software';
  if (/Direct3D11|D3D11/i.test(rendererName)) return 'DirectX 11';
  if (/Direct3D9|D3D9/i.test(rendererName)) return 'DirectX 9';
  if (/Metal/i.test(rendererName)) return 'Metal';
  if (/Vulkan/i.test(rendererName)) return 'Vulkan';
  return 'OpenGL';
}

/** What draws the WebGL: a GPU's name, or a software rasteriser's. */
function webglName(r: THREE.WebGLRenderer): string {
  const gl = r.getContext();
  const info = gl.getExtension('WEBGL_debug_renderer_info');
  return String(gl.getParameter(info ? info.UNMASKED_RENDERER_WEBGL : gl.RENDERER) ?? '');
}

/** Output settings both renderers share: sRGB, Neutral tone mapping, PCF shadows. */
function configure(r: THREE.WebGLRenderer | WebGPURenderer): void {
  r.outputColorSpace = THREE.SRGBColorSpace;
  r.toneMapping = THREE.NeutralToneMapping;
  r.toneMappingExposure = 1.0;
  r.shadowMap.enabled = true;
  r.shadowMap.type = THREE.PCFShadowMap;
}

async function createWebGPU(): Promise<Backend | null> {
  try {
    const webgpu = await import('./webgpu');
    const got = await webgpu.requestDevice();
    if (!got) return null;
    const renderer = webgpu.createWebGPURenderer(got.device);
    try {
      await renderer.init();
    } catch {
      void renderer.dispose();
      return null;
    }
    configure(renderer);
    webgpu.drawStraightToScreen(renderer);
    setMaterialTier('pbr', webgpu.addIndoorLightNode);
    let post: { effects: Effects; pipeline: { render(): void; dispose(): void } } | null = null;
    let particles: { update(emitters: readonly (Emitter | undefined)[], dt: number): void; dispose(): void } | null = null;
    return {
      api: 'webgpu',
      renderer,
      software: false,
      label: apiLabel('webgpu', '', navigator.userAgent),
      environment: (scene, sigma) => webgpu.webgpuEnvironment(renderer, scene, sigma),
      clearTo: (scene, colour) => webgpu.clearTo(renderer, scene, colour),
      onLost: (handler) => {
        renderer.onDeviceLost = (info) => {
          console.error(`WebGPU device lost: ${info.message}`);
          handler();
        };
      },
      render: (scene, camera) => {
        if (post) post.pipeline.render();
        else renderer.render(scene, camera);
      },
      setEffects: (scene, camera, effects) => {
        if (post?.effects === effects) return !!post;
        post?.pipeline.dispose();
        post = null;
        webgpu.setOutputMode(renderer, effects ? 'post' : 'screen');
        if (effects) post = { effects, pipeline: webgpu.createPost(renderer, scene, camera, effects) };
        return !!post;
      },
      setParticles: (scene, on) => {
        if (on === !!particles) return on;
        particles?.dispose();
        particles = on ? webgpu.createParticles(renderer, scene) : null;
        return on;
      },
      emit: (emitters, dt) => particles?.update(emitters, dt),
    };
  } catch {
    return null;
  }
}

function createWebGL(): Backend {
  const renderer = new THREE.WebGLRenderer({ antialias: true, powerPreference: 'high-performance', preserveDrawingBuffer: false });
  configure(renderer);
  const name = webglName(renderer);
  const software = drawsInSoftware(name);
  setMaterialTier(software ? 'flat' : 'pbr');
  return {
    api: 'webgl',
    renderer,
    software,
    label: apiLabel('webgl', name, navigator.userAgent),
    environment: (scene, sigma) => {
      const pmrem = new THREE.PMREMGenerator(renderer);
      const texture = pmrem.fromScene(scene, sigma).texture;
      pmrem.dispose();
      return texture;
    },
    clearTo: (scene, colour) => {
      if (scene.background instanceof THREE.Color) scene.background.copy(colour);
      else scene.background = colour.clone();
    },
    onLost: () => undefined,
    render: (scene, camera) => renderer.render(scene, camera),
    setEffects: () => false,
    setParticles: () => false,
    emit: () => undefined,
  };
}

/** The renderer for a Graphics API setting: WebGPU when asked for and available, else WebGL. Sets the material tier too. */
export async function createBackend(choice: RendererChoice): Promise<Backend> {
  return (wantsWebGPU(choice) ? await createWebGPU() : null) ?? createWebGL();
}
