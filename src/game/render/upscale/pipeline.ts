/**
 * Upscaling pipeline: the world drawn at a lower resolution and brought up to
 * the display by AMD FSR 1 or NVIDIA Image Scaling, or sharpened in place at
 * full resolution. Both vendors want a display-referred picture (tone-mapped,
 * sRGB-encoded), which three's materials only produce when drawing straight to
 * the canvas or to a WebXR layer's target: so the scene target carries three's
 * `isXRRenderTarget` flag, which makes the materials tone-map and encode into
 * it exactly as they do for the canvas, into a plain 8-bit multisampled target
 * (three forces the linear format for such targets, so nothing is encoded
 * twice). The upscaler then draws that picture onto the canvas:
 *
 *   scene → sceneTarget (8-bit, MSAA) ─ FSR: EASU → upTarget → RCAS → canvas
 *                                     └ NIS: NVScaler → canvas
 *   at 100 %:            sceneTarget ─ FSR: RCAS → canvas
 *                                     └ NIS: NVSharpen → canvas
 *
 * WorldRenderer owns one of these while upscaling is on and sizes it to the
 * canvas; the render scale decides the scene target's size. The flag is a
 * three internal (WebGLPrograms and WebGLTextures read it; three's own WebXR
 * manager sets it the same way), so a three upgrade should be checked against
 * the picture: with the flag ignored the world would come out dark and flat.
 */
import * as THREE from 'three';
import { EASU_FRAGMENT, RCAS_FRAGMENT, rcasSharpness } from './fsr';
import { NIS_PHASES, NIS_SCALER_FRAGMENT, NIS_SHARPEN_FRAGMENT, nisCoefficients, nisConfig } from './nis';

export type UpscaleMethod = 'fsr' | 'nis';

export interface UpscaleSetup {
  method: UpscaleMethod;
  /** The world's resolution as a share of the display's, 0.5 to 1 (1: sharpening only). */
  scale: number;
  /** 0 (none) to 1 (the most). */
  sharpness: number;
}

/** The lowest render scale either upscaler is built for (both are tuned for up to 2× in each axis). */
export const MIN_SCALE = 0.5;

const VERTEX = /* glsl */ `
precision highp float;
in vec3 position;
void main() {
  gl_Position = vec4(position.xy, 0.0, 1.0);
}
`;

/**
 * A multisampled 8-bit target the materials draw into as they draw to the canvas: tone
 * mapped and sRGB-encoded (three's isXRRenderTarget flag, see above). The sRGB colour
 * space is what makes the materials encode; the internal format is pinned to plain RGBA8
 * so that neither the multisampled buffer nor the texture it resolves into is an sRGB
 * format (three would give the buffer one, and the resolve blit needs both alike), and so
 * the encoded bytes read back as written. Linear filtering for NVScaler's one bilinear
 * colour tap; the other passes fetch texels. The depth buffer is not needed after the
 * scene pass, so it is neither resolved nor kept.
 */
export function makeSceneTarget(): THREE.WebGLRenderTarget {
  const target = new THREE.WebGLRenderTarget(1, 1, {
    samples: 4,
    depthBuffer: true,
    stencilBuffer: false,
    resolveDepthBuffer: false,
    resolveStencilBuffer: false,
    colorSpace: THREE.SRGBColorSpace,
    internalFormat: 'RGBA8',
    minFilter: THREE.LinearFilter,
    magFilter: THREE.LinearFilter,
    generateMipmaps: false,
  });
  (target as unknown as { isXRRenderTarget: boolean }).isXRRenderTarget = true;
  return target;
}

function raw(fragmentShader: string, uniforms: Record<string, THREE.IUniform>): THREE.RawShaderMaterial {
  return new THREE.RawShaderMaterial({ glslVersion: THREE.GLSL3, vertexShader: VERTEX, fragmentShader, uniforms, depthTest: false, depthWrite: false });
}

/** One triangle covering the whole canvas. */
function fullscreenTriangle(): THREE.BufferGeometry {
  const g = new THREE.BufferGeometry();
  g.setAttribute('position', new THREE.Float32BufferAttribute([-1, 3, 0, -1, -1, 0, 3, -1, 0], 3));
  return g;
}

const size2 = () => ({ value: new THREE.Vector2(1, 1) });

export class Upscaler {
  private readonly sceneTarget = makeSceneTarget();
  private upTarget: THREE.WebGLRenderTarget | null = null;
  private readonly easu: THREE.RawShaderMaterial;
  private readonly rcas: THREE.RawShaderMaterial;
  private nis: { scaler: THREE.RawShaderMaterial; sharpen: THREE.RawShaderMaterial; coef: THREE.DataTexture } | null = null;
  private readonly quad: THREE.Mesh;
  private readonly camera = new THREE.OrthographicCamera(-1, 1, 1, -1, 0, 1);
  private method: UpscaleMethod = 'fsr';
  private scale = 1;
  private sharpness = 0.5;
  private outW = 0;
  private outH = 0;
  private inW = 0;
  private inH = 0;

  constructor() {
    this.easu = raw(EASU_FRAGMENT, { tex: { value: this.sceneTarget.texture }, inSize: size2(), outSize: size2() });
    this.rcas = raw(RCAS_FRAGMENT, { tex: { value: this.sceneTarget.texture }, size: size2(), sharp: { value: rcasSharpness(this.sharpness) } });
    this.quad = new THREE.Mesh(fullscreenTriangle(), this.rcas);
    this.quad.frustumCulled = false;
  }

  /** The NIS passes and their filter banks, made the first time NIS is chosen. */
  private nisMaterials(): { scaler: THREE.RawShaderMaterial; sharpen: THREE.RawShaderMaterial } {
    if (!this.nis) {
      const coef = new THREE.DataTexture(nisCoefficients(), 4, NIS_PHASES, THREE.RGBAFormat, THREE.FloatType);
      coef.minFilter = THREE.NearestFilter;
      coef.magFilter = THREE.NearestFilter;
      coef.needsUpdate = true;
      const common = (): Record<string, THREE.IUniform> => {
        const u: Record<string, THREE.IUniform> = { tex: { value: this.sceneTarget.texture }, inSize: size2(), outSize: size2() };
        for (const [k, v] of Object.entries(nisConfig(this.sharpness))) u[k] = { value: v };
        return u;
      };
      this.nis = {
        scaler: raw(NIS_SCALER_FRAGMENT, { ...common(), coef: { value: coef } }),
        sharpen: raw(NIS_SHARPEN_FRAGMENT, common()),
        coef,
      };
    }
    return this.nis;
  }

  /** What the world is drawn at and how it reaches the display (Show FPS, the benchmark). */
  get info(): { method: UpscaleMethod; scale: number; sharpness: number; input: [number, number]; output: [number, number] } {
    return { method: this.method, scale: this.scale, sharpness: this.sharpness, input: [this.inW, this.inH], output: [this.outW, this.outH] };
  }

  configure(setup: UpscaleSetup): void {
    this.method = setup.method;
    this.scale = Math.min(1, Math.max(MIN_SCALE, setup.scale));
    this.sharpness = Math.min(1, Math.max(0, setup.sharpness));
    this.rcas.uniforms.sharp!.value = rcasSharpness(this.sharpness);
    if (this.method === 'nis') {
      const { scaler, sharpen } = this.nisMaterials();
      for (const [k, v] of Object.entries(nisConfig(this.sharpness))) {
        (scaler.uniforms[k] as THREE.IUniform<number>).value = v;
        (sharpen.uniforms[k] as THREE.IUniform<number>).value = v;
      }
    }
    this.setSize(this.outW, this.outH);
  }

  /** The canvas's size in device pixels; the targets follow the render scale. */
  setSize(outW: number, outH: number): void {
    if (outW < 1 || outH < 1) return;
    this.outW = outW;
    this.outH = outH;
    this.inW = Math.max(1, Math.round(outW * this.scale));
    this.inH = Math.max(1, Math.round(outH * this.scale));
    if (this.sceneTarget.width !== this.inW || this.sceneTarget.height !== this.inH) this.sceneTarget.setSize(this.inW, this.inH);
    if (this.method === 'fsr' && this.scale < 1) {
      this.upTarget ??= new THREE.WebGLRenderTarget(outW, outH, { depthBuffer: false, stencilBuffer: false, minFilter: THREE.NearestFilter, magFilter: THREE.NearestFilter, generateMipmaps: false });
      if (this.upTarget.width !== outW || this.upTarget.height !== outH) this.upTarget.setSize(outW, outH);
    }
    (this.easu.uniforms.inSize!.value as THREE.Vector2).set(this.inW, this.inH);
    (this.easu.uniforms.outSize!.value as THREE.Vector2).set(outW, outH);
    (this.rcas.uniforms.size!.value as THREE.Vector2).set(outW, outH);
    if (this.nis) {
      for (const m of [this.nis.scaler, this.nis.sharpen]) {
        (m.uniforms.inSize!.value as THREE.Vector2).set(this.inW, this.inH);
        (m.uniforms.outSize!.value as THREE.Vector2).set(outW, outH);
      }
    }
  }

  private pass(renderer: THREE.WebGLRenderer, material: THREE.RawShaderMaterial, target: THREE.WebGLRenderTarget | null): void {
    this.quad.material = material;
    renderer.setRenderTarget(target);
    renderer.render(this.quad, this.camera);
  }

  /** The scene drawn through the pipeline onto the canvas. */
  render(renderer: THREE.WebGLRenderer, scene: THREE.Scene, camera: THREE.Camera): void {
    renderer.setRenderTarget(this.sceneTarget);
    renderer.render(scene, camera);
    // each pass covers the whole target, so nothing needs clearing first
    const autoClear = renderer.autoClear;
    renderer.autoClear = false;
    if (this.method === 'fsr') {
      if (this.scale < 1 && this.upTarget) {
        this.pass(renderer, this.easu, this.upTarget);
        this.rcas.uniforms.tex!.value = this.upTarget.texture;
      } else {
        this.rcas.uniforms.tex!.value = this.sceneTarget.texture;
      }
      this.pass(renderer, this.rcas, null);
    } else {
      const { scaler, sharpen } = this.nisMaterials();
      this.pass(renderer, this.scale < 1 ? scaler : sharpen, null);
    }
    renderer.autoClear = autoClear;
  }

  dispose(): void {
    this.sceneTarget.dispose();
    this.upTarget?.dispose();
    this.easu.dispose();
    this.rcas.dispose();
    if (this.nis) {
      this.nis.scaler.dispose();
      this.nis.sharpen.dispose();
      this.nis.coef.dispose();
    }
    this.quad.geometry.dispose();
  }
}
