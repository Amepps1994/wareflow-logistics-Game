/**
 * Graphics quality presets: how sharp the world is drawn, whether it casts
 * shadows and whether the ground carries its concrete and grass texture. The
 * HUD and the world labels are HTML, so they stay crisp at every setting; only
 * the 3D view gets softer. Low suits integrated graphics, older laptops and PCs
 * that draw in software; a laptop on battery lasts longer with a frame cap.
 */
import type * as THREE from 'three';
import type { GraphicsQuality, RendererChoice } from '../save/saveSystem';

export interface GraphicsPreset {
  /** Render resolution as device pixels per CSS pixel, at most (the display's own ratio caps it too). */
  maxPixelRatio: number;
  shadows: boolean;
  shadowMapSize: number;
  /** How far the shadow filter reaches (texels): wider is softer-edged and costs a few more texture reads per pixel. */
  shadowRadius: number;
  /** Concrete slabs and grain on the ground (a texture read for most of the screen); left plain where WebGL draws in software (drawsInSoftware). */
  groundTexture: boolean;
  /** Ground texture filtering: higher keeps the slab joints sharp towards the horizon. */
  anisotropy: number;
  /** Strength of the sky's reflections on paint, metal and sealed floors (0: none, and no environment lookup per pixel). */
  environment: number;
  /** Post-processing on DirectX 12 / Metal (render/postprocess.ts); null draws straight to the screen with MSAA, as DirectX 11 always does. */
  effects: Effects | null;
  /** Exhaust and dust from the trucks and the tractor, simulated on the GPU (render/particles.ts; DirectX 12 / Metal only). */
  particles: boolean;
}

/** What the post-processing pass does (WebGPU only). */
export interface Effects {
  /** Ambient occlusion: how many directions it samples, at what fraction of the screen's resolution, and whether the result is denoised. */
  ao: { samples: number; resolution: number; denoise: boolean } | null;
  /** Lamp heads, lit windows and headlights glow after dark. */
  bloom: boolean;
  /** Edge smoothing on the finished frame (in place of MSAA). */
  smaa: boolean;
}

export const GRAPHICS: Record<GraphicsQuality, GraphicsPreset> = {
  ultra: {
    maxPixelRatio: 3,
    shadows: true,
    shadowMapSize: 4096,
    shadowRadius: 5,
    groundTexture: true,
    anisotropy: 16,
    environment: 1,
    effects: { ao: { samples: 16, resolution: 0.5, denoise: true }, bloom: true, smaa: true },
    particles: true,
  },
  high: {
    maxPixelRatio: 2,
    shadows: true,
    shadowMapSize: 2048,
    shadowRadius: 3.5,
    groundTexture: true,
    anisotropy: 8,
    environment: 1,
    // the post pass halves an integrated GPU's frame rate at 1080p (73 fps with occlusion and SMAA, docs/desktop-dx12-plan.md): Ultra's
    effects: null,
    particles: true,
  },
  balanced: { maxPixelRatio: 1.25, shadows: true, shadowMapSize: 1024, shadowRadius: 2, groundTexture: true, anisotropy: 2, environment: 1, effects: null, particles: false },
  low: { maxPixelRatio: 0.85, shadows: false, shadowMapSize: 1024, shadowRadius: 1, groundTexture: false, anisotropy: 1, environment: 0, effects: null, particles: false },
};

export function pixelRatioFor(quality: GraphicsQuality, devicePixelRatio: number): number {
  return Math.min(devicePixelRatio || 1, GRAPHICS[quality].maxPixelRatio);
}

/**
 * WebGL drawn by the CPU because there is no usable GPU: Chromium's SwiftShader, Mesa's llvmpipe,
 * Windows' Basic Render Driver. The ground texture costs about a third of the frame rate there.
 */
export function drawsInSoftware(renderer: string): boolean {
  return /swiftshader|llvmpipe|softpipe|basic render|software/i.test(renderer);
}

/**
 * Settings → Graphics API, in the names players know: DirectX on Windows; on a Mac both run on Metal, so the
 * choice is between the APIs themselves (render/backend.ts).
 */
export function rendererChoices(userAgent: string): { value: RendererChoice; label: string }[] {
  const windows = !/Mac OS X|Macintosh/.test(userAgent);
  return [
    { value: 'auto', label: 'Auto' },
    { value: 'webgpu', label: windows ? 'DirectX 12' : 'WebGPU' },
    { value: 'webgl', label: windows ? 'DirectX 11' : 'WebGL' },
  ];
}

/** One choice's name on this computer. */
export function apiChoiceLabel(choice: RendererChoice, userAgent = navigator.userAgent): string {
  return rendererChoices(userAgent).find((c) => c.value === choice)?.label ?? choice;
}

/**
 * Khronos PBR Neutral tone mapping, as Three's NeutralToneMapping does it on the GPU, written into `out`
 * (exposure 1). The WebGPU renderer clears the screen to the sky colour mapped this way (webgpu.ts).
 */
export function neutralToneMap(c: { r: number; g: number; b: number }, out: THREE.Color): THREE.Color {
  const start = 0.8 - 0.04;
  const desaturation = 0.15;
  const x = Math.min(c.r, c.g, c.b);
  const offset = x < 0.08 ? x - 6.25 * x * x : 0.04;
  out.setRGB(c.r - offset, c.g - offset, c.b - offset);
  const peak = Math.max(out.r, out.g, out.b);
  if (peak < start) return out;
  const d = 1 - start;
  const newPeak = 1 - (d * d) / (peak + d - start);
  out.multiplyScalar(newPeak / peak);
  const g = 1 - 1 / (desaturation * (peak - newPeak) + 1);
  return out.setRGB(out.r + (newPeak - out.r) * g, out.g + (newPeak - out.g) * g, out.b + (newPeak - out.b) * g);
}

/** Below this many frames per second, sustained, the game suggests a lower setting. */
export const SLOW_FPS = 24;

/**
 * Frames per second over a sliding window, and whether the game has run slowly
 * long enough to suggest lower graphics (once per session, only while playing).
 */
export class FrameMeter {
  fps = 0;
  private frames = 0;
  private windowStart = -1;
  private slowWindows = 0;
  private suggested = false;

  /** Count a drawn frame; returns true when the game has been slow for `slowAfter` windows in a row. */
  frame(now: number, playing: boolean, slowAfter = 4): boolean {
    if (this.windowStart < 0) this.windowStart = now;
    this.frames++;
    const elapsed = now - this.windowStart;
    if (elapsed < 2000) return false;
    this.fps = (this.frames * 1000) / elapsed;
    this.frames = 0;
    this.windowStart = now;
    this.slowWindows = playing && this.fps < SLOW_FPS ? this.slowWindows + 1 : 0;
    if (this.suggested || this.slowWindows < slowAfter) return false;
    this.suggested = true;
    return true;
  }

  /** A pause in drawing (window hidden) is not a slow frame. */
  reset(): void {
    this.windowStart = -1;
    this.frames = 0;
  }
}

/** Lets frames through at most `cap` times a second (0: every frame), keeping an even cadence on displays faster than the cap. */
export class FrameLimiter {
  private next = 0;

  allow(now: number, cap: number): boolean {
    if (!cap) {
      this.next = 0;
      return true;
    }
    if (now < this.next - 1) return false; // a millisecond of slack for vsync jitter
    const interval = 1000 / cap;
    // after a stall, start the cadence again rather than drawing a burst of frames to catch up
    this.next = this.next + interval < now - interval ? now + interval : this.next + interval;
    return true;
  }
}
