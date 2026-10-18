/**
 * Sound sample files and loop channels.
 *
 * Every sound is an MP3 in public/audio, made from freely licensed recordings
 * by scripts/build-audio.py (credits in ./credits.ts and
 * public/audio/CREDITS.md). Pure data and helpers, no WebAudio, so the mapping
 * can be tested in Node.
 */
import type { SoundId } from '../../types/game';

/**
 * The continuous sounds whose levels follow the view (and the weather): engines, forklift motors, the yard, the rain
 * on the yard, the rain drumming on the warehouse roof (heard from inside), and the conveyors' rollers running.
 */
export type LoopChannel = 'engine' | 'forklift' | 'ambience' | 'rain' | 'roof' | 'conveyor';

export const LOOP_CHANNELS: readonly LoopChannel[] = ['engine', 'forklift', 'ambience', 'rain', 'roof', 'conveyor'];

/** Loop levels, 0 (silent) to 1 (full). */
export type LoopLevels = Record<LoopChannel, number>;

/** Sample file (name without extension) for every sound id. */
export const SOUND_FILES: Record<SoundId, string> = {
  click: 'click',
  chime: 'chime',
  success: 'success',
  warning: 'warning',
  cash: 'cash',
  loadClunk: 'load-clunk',
  reverseBeep: 'reverse-beep',
  dockDoor: 'dock-door',
  forkLift: 'fork-lift',
  scan: 'scan',
  rackClunk: 'rack-clunk',
  breakdown: 'breakdown',
  // continuous sounds, normally carried by the loop channels below
  engineIdle: 'engine-idle',
  forklift: 'forklift-motor',
};

/** Sample file for each loop channel; the rain, the roof and the conveyor are made by the game itself (audioService.ts), so they have none. */
export const LOOP_FILES: Record<LoopChannel, string | null> = {
  engine: 'engine-idle',
  forklift: 'forklift-motor',
  ambience: 'yard-ambience',
  rain: null,
  roof: null,
  conveyor: null,
};

/** Length of each loop in seconds (LOOP in scripts/build-audio.py cuts them to exactly this; the rain's is its generated buffer). */
export const LOOP_SECONDS: Record<LoopChannel, number> = {
  engine: 1.375,
  forklift: 1.6,
  ambience: 12,
  rain: 4,
  // (not a multiple of the rain's, so the two never line up)
  roof: 3.7,
  conveyor: 2.4,
};

/** Every distinct file the game loads. */
export function sampleFiles(): string[] {
  return [...new Set([...Object.values(SOUND_FILES), ...Object.values(LOOP_FILES).filter((f): f is string => !!f)])];
}

/** URL of a sample under the app's base URL (Vite's BASE_URL: './' for relative builds, '/' or '/sub/' otherwise). */
export function sampleUrl(file: string, base: string): string {
  const root = base === '' ? './' : base.endsWith('/') ? base : `${base}/`;
  return `${root}audio/${encodeURIComponent(file)}.mp3`;
}

/** Encoder plus decoder delay of an MP3 made by LAME (576 + 529 samples at 44.1 kHz). */
export const MP3_PRIMING = 1105 / 44100;

/**
 * Loop points for a decoded loop buffer, or null to loop the whole buffer.
 *
 * A browser that honours the MP3's gapless header decodes exactly the loop
 * length, and the whole buffer loops seamlessly. One that keeps the encoder's
 * priming (near-silence at the start, `quietHead`) and/or padding (at the
 * end) returns a few tens of milliseconds more: then only the real loop is
 * played. A buffer of any other length (a replaced recording) loops whole.
 */
export function loopWindow(duration: number, loopSeconds: number, quietHead: boolean): { start: number; end: number } | null {
  const extra = duration - loopSeconds;
  if (extra < 0.005 || extra > 0.1) return null;
  const start = quietHead ? MP3_PRIMING : 0;
  return { start, end: start + loopSeconds };
}
