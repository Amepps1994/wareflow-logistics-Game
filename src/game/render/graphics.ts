/**
 * Graphics quality presets: how sharp the world is drawn, whether it casts
 * shadows and whether the ground carries its concrete and grass texture. The
 * HUD and the world labels are HTML, so they stay crisp at every setting; only
 * the 3D view gets softer. Low suits integrated graphics, older laptops and PCs
 * that draw in software; a laptop on battery lasts longer with a frame cap.
 * Also what is known about the graphics card, and how the upscaling settings
 * (AMD FSR 1, NVIDIA Image Scaling; render/upscale) apply to it.
 */
import type { GraphicsQuality, LowLatencyChoice, UiSettings } from '../save/saveSystem';
import type { UpscaleMethod, UpscaleSetup } from './upscale/pipeline';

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
  /**
   * Shadows from the small parts too (geo.detailCaster): the dock gear and the loads on pallets, which their contact
   * shades ground without one. Off at every setting for now: on the Intel they made frames late at High and Balanced
   * and raised Ultra's p95 frame time about a fifth (post-v1.16 K3); a setting that wants them turns them on here.
   */
  detailShadows: boolean;
  /** The people's part matrices in one buffer (layers/people.ts): fewer uploads at High and Ultra (post-v1.16 K3). */
  packPeople: boolean;
  /**
   * Light from the lit loading-bay lamps at night on what works under them (render/bayLights.ts: a diffuse term in the
   * shared interior patch, no shadow). Off at a setting unless measured within its budget (post-v1.16 M3);
   * `wareflow.dev.bayLights` = "1" in localStorage turns it on at High and Ultra to measure it.
   */
  bayLights: boolean;
}

export const GRAPHICS: Record<GraphicsQuality, GraphicsPreset> = {
  ultra: { maxPixelRatio: 3, shadows: true, shadowMapSize: 4096, shadowRadius: 5, groundTexture: true, anisotropy: 16, environment: 1, detailShadows: false, packPeople: true, bayLights: false },
  high: { maxPixelRatio: 2, shadows: true, shadowMapSize: 2048, shadowRadius: 3.5, groundTexture: true, anisotropy: 8, environment: 1, detailShadows: false, packPeople: true, bayLights: false },
  balanced: { maxPixelRatio: 1.25, shadows: true, shadowMapSize: 1024, shadowRadius: 2, groundTexture: true, anisotropy: 2, environment: 1, detailShadows: false, packPeople: false, bayLights: false },
  low: { maxPixelRatio: 0.85, shadows: false, shadowMapSize: 1024, shadowRadius: 1, groundTexture: false, anisotropy: 1, environment: 0, detailShadows: false, packPeople: false, bayLights: false },
};

/** The bay-light pilot asked for in a development run (`wareflow.dev.bayLights` = "1"): at High and Ultra only. */
export function devBayLights(quality: GraphicsQuality): boolean {
  if (quality !== 'high' && quality !== 'ultra') return false;
  try {
    return typeof localStorage !== 'undefined' && localStorage.getItem('wareflow.dev.bayLights') === '1';
  } catch {
    return false;
  }
}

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

export type GpuVendor = 'nvidia' | 'amd' | 'intel' | 'apple' | 'other' | 'software';

export interface GpuInfo {
  /** The graphics card as its driver names it, without ANGLE's wrapping, device codes and shader models. */
  name: string;
  vendor: GpuVendor;
  /** WebGL drawn by the CPU (drawsInSoftware). */
  software: boolean;
}

/**
 * The graphics card behind a WebGL renderer string, such as
 * "ANGLE (NVIDIA, NVIDIA GeForce RTX 5070 Ti (0x00002C05) Direct3D11 vs_5_0 ps_5_0, D3D11)".
 */
export function describeGpu(renderer: string): GpuInfo {
  const raw = String(renderer ?? '').trim();
  if (!raw) return { name: 'Unknown', vendor: 'other', software: false };
  if (drawsInSoftware(raw)) return { name: 'Software rendering', vendor: 'software', software: true };
  let name = raw;
  const angle = /^ANGLE \((.*)\)$/.exec(raw);
  if (angle) {
    // "vendor, device and backend, API"
    const parts = angle[1]!.split(', ');
    name = parts.length >= 2 ? parts[1]! : parts[0]!;
  }
  name = name
    .replace(/^.*?:\s+/, '') // "ANGLE Metal Renderer: Apple M1"
    .replace(/\s*\(0x[0-9a-f]+\)/gi, '')
    .replace(/\s+(Direct3D|OpenGL|Vulkan|Metal).*$/i, '')
    .replace(/\((R|TM|C)\)/gi, '')
    .replace(/\s{2,}/g, ' ')
    .trim();
  const l = raw.toLowerCase();
  const vendor: GpuVendor = /nvidia|geforce|quadro/.test(l) ? 'nvidia' : /\bamd\b|radeon|\bati\b/.test(l) ? 'amd' : /intel|\biris\b|\buhd\b/.test(l) ? 'intel' : /apple/.test(l) ? 'apple' : 'other';
  return { name: name || raw, vendor, software: false };
}

/**
 * Whether the 3D view is a low-latency (`desynchronized`) WebGL canvas, which Windows presents as its own layer instead
 * of having Chromium composite it with the page's HTML every frame. On this project's Intel test PC that compositing
 * let the GPU process's private memory climb 2-4 MB a second while the HUD was shown, until about 3.5 GB was handed
 * back at once; drawn as a low-latency canvas it stayed flat at the same frame rate and frame times (post-v1.11
 * report, M3). Auto turns it on for Intel graphics only, where that was measured; On and Off decide for any card.
 */
export function lowLatencyCanvas(choice: LowLatencyChoice, gpu: GpuInfo): boolean {
  if (choice !== 'auto') return choice === 'on';
  return gpu.vendor === 'intel' && !gpu.software;
}

/** The upscaler Auto picks: the card's own on NVIDIA, and AMD's FSR everywhere else, since it runs on any card. */
export function upscalerFor(vendor: GpuVendor): UpscaleMethod {
  return vendor === 'nvidia' ? 'nis' : 'fsr';
}

/**
 * What the renderer does with the upscaling settings on this graphics card, or
 * null for plain drawing. A PC drawing in software gets none: the full-resolution
 * passes would cost it more than the smaller world saves.
 */
export function upscaleSetup(settings: Pick<UiSettings, 'upscaler' | 'renderScale' | 'sharpness'>, gpu: GpuInfo): UpscaleSetup | null {
  if (settings.upscaler === 'off' || gpu.software) return null;
  const method = settings.upscaler === 'auto' ? upscalerFor(gpu.vendor) : settings.upscaler;
  return { method, scale: settings.renderScale / 100, sharpness: settings.sharpness };
}

/** The canvas's pixel ratio with an upscaler on: the display's own, so the upscaled picture is as sharp as the screen (Low stops at 1). */
export function outputPixelRatio(quality: GraphicsQuality, devicePixelRatio: number): number {
  return Math.min(devicePixelRatio || 1, Math.max(1, GRAPHICS[quality].maxPixelRatio));
}

/** A short tag for the FPS counter: the upscaler in use and the render scale. */
export function upscaleLabel(setup: UpscaleSetup | null): string {
  if (!setup) return '';
  const name = setup.method === 'nis' ? 'NIS' : 'FSR';
  return setup.scale < 1 ? `${name} ${Math.round(setup.scale * 100)}%` : `${name} sharpen`;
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
