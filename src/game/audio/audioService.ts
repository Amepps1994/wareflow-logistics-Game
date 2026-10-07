/**
 * AudioService — sound hooks for the game.
 *
 * Every sound has an id; by default it is synthesised with WebAudio so the
 * game needs no asset files. To use recorded audio, set `url` for an id in
 * SOUND_REGISTRY (put files in /public/audio) and the service will load and
 * play the sample instead. Positional sounds are attenuated by distance from
 * the camera's look-at point. Browsers require a user gesture before audio
 * can start: call `unlock()` from the first click.
 */
import type { SoundId } from '../../types/game';

type Synth = (ctx: AudioContext, out: AudioNode, t: number) => void;

interface SoundDef {
  /** Optional recorded asset, e.g. '/audio/reverse-beep.ogg'. */
  url?: string;
  synth: Synth;
  /** Minimum seconds between plays. */
  cooldown: number;
  gain: number;
}

function tone(ctx: AudioContext, out: AudioNode, t: number, freq: number, dur: number, type: OscillatorType = 'sine', vol = 0.3, slide = 0) {
  const o = ctx.createOscillator();
  const g = ctx.createGain();
  o.type = type;
  o.frequency.setValueAtTime(freq, t);
  if (slide) o.frequency.exponentialRampToValueAtTime(Math.max(30, freq + slide), t + dur);
  g.gain.setValueAtTime(0.0001, t);
  g.gain.exponentialRampToValueAtTime(vol, t + 0.012);
  g.gain.exponentialRampToValueAtTime(0.0001, t + dur);
  o.connect(g).connect(out);
  o.start(t);
  o.stop(t + dur + 0.02);
}

function noise(ctx: AudioContext, out: AudioNode, t: number, dur: number, cutoff: number, vol: number) {
  const len = Math.floor(ctx.sampleRate * dur);
  const buf = ctx.createBuffer(1, len, ctx.sampleRate);
  const data = buf.getChannelData(0);
  for (let i = 0; i < len; i++) data[i] = (Math.random() * 2 - 1) * (1 - i / len);
  const src = ctx.createBufferSource();
  src.buffer = buf;
  const f = ctx.createBiquadFilter();
  f.type = 'lowpass';
  f.frequency.value = cutoff;
  const g = ctx.createGain();
  g.gain.value = vol;
  src.connect(f).connect(g).connect(out);
  src.start(t);
}

export const SOUND_REGISTRY: Record<SoundId, SoundDef> = {
  click: { synth: (c, o, t) => tone(c, o, t, 1300, 0.05, 'triangle', 0.14), cooldown: 0.03, gain: 1 },
  chime: {
    synth: (c, o, t) => {
      tone(c, o, t, 880, 0.35, 'sine', 0.18);
      tone(c, o, t + 0.11, 1320, 0.45, 'sine', 0.14);
    },
    cooldown: 0.4,
    gain: 1,
  },
  success: {
    synth: (c, o, t) => {
      tone(c, o, t, 660, 0.22, 'triangle', 0.16);
      tone(c, o, t + 0.09, 880, 0.25, 'triangle', 0.15);
      tone(c, o, t + 0.18, 1175, 0.4, 'triangle', 0.13);
    },
    cooldown: 0.5,
    gain: 1,
  },
  warning: {
    synth: (c, o, t) => {
      tone(c, o, t, 520, 0.18, 'square', 0.07);
      tone(c, o, t + 0.2, 390, 0.26, 'square', 0.07);
    },
    cooldown: 1.2,
    gain: 1,
  },
  cash: {
    synth: (c, o, t) => {
      tone(c, o, t, 1568, 0.12, 'sine', 0.12);
      tone(c, o, t + 0.07, 2093, 0.3, 'sine', 0.1);
    },
    cooldown: 0.25,
    gain: 1,
  },
  loadClunk: { synth: (c, o, t) => noise(c, o, t, 0.16, 380, 0.45), cooldown: 0.12, gain: 0.8 },
  reverseBeep: {
    synth: (c, o, t) => {
      for (let i = 0; i < 3; i++) tone(c, o, t + i * 0.42, 1040, 0.22, 'square', 0.05);
    },
    cooldown: 1.4,
    gain: 0.9,
  },
  forklift: { synth: (c, o, t) => tone(c, o, t, 180, 0.5, 'sawtooth', 0.03, 120), cooldown: 0.6, gain: 0.6 },
  engineIdle: { synth: (c, o, t) => noise(c, o, t, 0.8, 140, 0.25), cooldown: 2, gain: 0.5 },
};

class AudioService {
  private ctx: AudioContext | null = null;
  private master: GainNode | null = null;
  private buffers = new Map<string, AudioBuffer>();
  private last = new Map<SoundId, number>();
  enabled = true;
  volume = 0.5;
  /** Listener position (camera target) for distance attenuation. */
  listener = { x: 0, z: 0, zoom: 1 };

  unlock(): void {
    if (this.ctx) {
      if (this.ctx.state === 'suspended') void this.ctx.resume();
      return;
    }
    const Ctor = (globalThis as { AudioContext?: typeof AudioContext; webkitAudioContext?: typeof AudioContext }).AudioContext ??
      (globalThis as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!Ctor) return;
    try {
      this.ctx = new Ctor();
      this.master = this.ctx.createGain();
      this.master.gain.value = this.volume * 0.6;
      this.master.connect(this.ctx.destination);
      for (const [id, def] of Object.entries(SOUND_REGISTRY)) if (def.url) void this.load(id, def.url);
    } catch {
      this.ctx = null;
    }
  }

  private async load(id: string, url: string): Promise<void> {
    if (!this.ctx) return;
    try {
      const res = await fetch(url);
      const data = await res.arrayBuffer();
      this.buffers.set(id, await this.ctx.decodeAudioData(data));
    } catch {
      /* fall back to the synth */
    }
  }

  setVolume(v: number): void {
    this.volume = v;
    if (this.master) this.master.gain.value = v * 0.6;
  }

  setEnabled(on: boolean): void {
    this.enabled = on;
  }

  play(id: SoundId, pos?: { x?: number; z?: number }): void {
    if (!this.enabled || !this.ctx || !this.master || this.ctx.state !== 'running') return;
    const def = SOUND_REGISTRY[id];
    const now = this.ctx.currentTime;
    if (now - (this.last.get(id) ?? -10) < def.cooldown) return;
    let gain = def.gain;
    if (pos && pos.x !== undefined && pos.z !== undefined) {
      const d = Math.hypot(pos.x - this.listener.x, pos.z - this.listener.z);
      const reach = 45 / Math.max(0.5, this.listener.zoom);
      gain *= Math.max(0, 1 - d / reach);
      if (gain < 0.05) return;
    }
    this.last.set(id, now);
    const out = this.ctx.createGain();
    out.gain.value = gain;
    out.connect(this.master);
    const buf = this.buffers.get(id);
    if (buf) {
      const src = this.ctx.createBufferSource();
      src.buffer = buf;
      src.connect(out);
      src.start(now);
    } else def.synth(this.ctx, out, now);
  }
}

export const audio = new AudioService();
