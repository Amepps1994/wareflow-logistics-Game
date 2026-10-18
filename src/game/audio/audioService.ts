/**
 * AudioService — every sound in the game.
 *
 * Sounds are MP3 samples in public/audio, cut from freely licensed
 * recordings (see ./samples.ts, ./credits.ts and scripts/build-audio.py).
 * They load once audio is unlocked by the first user gesture (browsers refuse
 * to start audio before that). Until a sample has loaded, or if it fails to
 * load, a small WebAudio synth plays that one-shot instead, so the game never
 * depends on the files.
 *
 * - One-shots (`play`) are attenuated by distance from the camera's look-at
 *   point when they have a position, and rate-limited per sound.
 * - Three loops (truck engines, forklift motors, yard ambience) run
 *   continuously as the bed; `setLoopLevels` sets how loud each is (from
 *   ./soundscape.ts), ramping smoothly. Without their samples they stay silent.
 * - A small pool of voices (`setVoices`): the nearest few trucks and forklifts
 *   each get a loop source of their own, panned to where they are on screen
 *   (a StereoPannerNode) and pitched by their speed, so they are heard moving.
 *   One-shots with a position are panned the same way.
 * - Sound off or volume 0 silences everything; the Ambience setting silences
 *   only the loops and the voices; audio suspends while the tab is hidden.
 */
import type { SoundId } from '../../types/game';
import { LOOP_CHANNELS, LOOP_FILES, LOOP_SECONDS, SOUND_FILES, loopWindow, sampleFiles, sampleUrl, type LoopChannel, type LoopLevels } from './samples';
import { SOUNDSCAPE, panOf, type Voice, type VoiceKind } from './soundscape';

type Synth = (ctx: AudioContext, out: AudioNode, t: number) => void;

/** The made-here loops' keys in the buffer map (no files of those names exist). */
const RAIN_SYNTH = 'rain (generated)';
const MADE_HERE: Partial<Record<LoopChannel, string>> = { rain: RAIN_SYNTH, roof: 'roof rain (generated)', conveyor: 'conveyor rollers (generated)' };

interface SoundDef {
  /** Fallback while the sample is missing. */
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
  // foley on live events: a roll-up door, a mast lifting, a scanner and its printer, a pallet on a rack, a motor failing
  dockDoor: { synth: (c, o, t) => noise(c, o, t, 1.2, 900, 0.18), cooldown: 0.8, gain: 0.7 },
  forkLift: { synth: (c, o, t) => tone(c, o, t, 240, 0.7, 'sawtooth', 0.025, 90), cooldown: 0.9, gain: 0.55 },
  scan: {
    synth: (c, o, t) => {
      tone(c, o, t, 2200, 0.06, 'square', 0.05);
      tone(c, o, t + 0.09, 2200, 0.06, 'square', 0.05);
    },
    cooldown: 0.5,
    gain: 0.7,
  },
  rackClunk: { synth: (c, o, t) => noise(c, o, t, 0.2, 1400, 0.4), cooldown: 0.12, gain: 0.8 },
  breakdown: {
    synth: (c, o, t) => {
      noise(c, o, t, 0.9, 260, 0.3);
      tone(c, o, t, 160, 1.1, 'sawtooth', 0.04, -110);
    },
    cooldown: 2,
    gain: 0.8,
  },
  // Engines and forklift motors are continuous loops now; these one-shots remain for scripted use.
  forklift: { synth: (c, o, t) => tone(c, o, t, 180, 0.5, 'sawtooth', 0.03, 120), cooldown: 0.6, gain: 0.6 },
  engineIdle: { synth: (c, o, t) => noise(c, o, t, 0.8, 140, 0.25), cooldown: 2, gain: 0.5 },
};

/** Mix level of each loop at full strength (the samples are pre-levelled; loops sit under the one-shots). */
const LOOP_MIX: Record<LoopChannel, number> = { engine: 0.85, forklift: 0.8, ambience: 0.55, rain: 0.5, roof: 0.42, conveyor: 0.3 };

/** A seeded random source, so the made-here loops sound the same every time the game starts. */
function seeded(seed: number): () => number {
  let s = seed >>> 0;
  return () => {
    s = (s * 1664525 + 1013904223) >>> 0;
    return s / 4294967296;
  };
}

/** Level a buffer to `peak` and cross-fade its last `fade` seconds into its first, so it loops without a click. */
function levelAndJoin(buf: AudioBuffer, peak: number, fade: number): void {
  const data = buf.getChannelData(0);
  const len = data.length;
  let top = 0;
  for (let i = 0; i < len; i++) top = Math.max(top, Math.abs(data[i]!));
  const gain = top > 0 ? peak / top : 1;
  for (let i = 0; i < len; i++) data[i] = data[i]! * gain;
  const n = Math.floor(buf.sampleRate * fade);
  for (let i = 0; i < n; i++) {
    const t = i / n;
    data[i] = data[i]! * t + data[len - n + i]! * (1 - t);
  }
}

/**
 * Rain on the warehouse's steel roof, heard from inside: a deeper, denser wash than the rain on the yard, with the
 * soft ring of drops on sheet metal (short sine bursts high in the sheet's range) and a low drum of the panels.
 */
function roofRainBuffer(ctx: AudioContext, seconds: number): AudioBuffer {
  const rate = ctx.sampleRate;
  const len = Math.floor(rate * seconds);
  const buf = ctx.createBuffer(1, len, rate);
  const data = buf.getChannelData(0);
  const r = seeded(4242);
  let lp = 0;
  let lp2 = 0;
  for (let i = 0; i < len; i++) {
    const w = r() * 2 - 1;
    lp += (w - lp) * 0.09;
    lp2 += (lp - lp2) * 0.02;
    data[i] = lp * 0.5 + lp2 * 1.4;
  }
  // drops ringing on the sheet: a few hundred short, decaying sine bursts
  const drops = Math.floor(seconds * 70);
  for (let d = 0; d < drops; d++) {
    const at = Math.floor(r() * (len - rate * 0.05));
    const f = 900 + r() * 1700;
    const amp = 0.05 + r() * 0.12;
    const dur = Math.floor(rate * (0.012 + r() * 0.03));
    for (let j = 0; j < dur; j++) data[at + j] = data[at + j]! + Math.sin((2 * Math.PI * f * j) / rate) * amp * Math.exp((-6 * j) / dur);
  }
  levelAndJoin(buf, 0.55, 0.06);
  return buf;
}

/**
 * Conveyor rollers running under loads: the drive's low hum (whole cycles in the loop), the steady clack of rollers
 * passing under a load (16 to the loop), and a soft wash of belt noise. Made here, levelled to sit under the yard.
 */
function conveyorBuffer(ctx: AudioContext, seconds: number): AudioBuffer {
  const rate = ctx.sampleRate;
  const len = Math.floor(rate * seconds);
  const buf = ctx.createBuffer(1, len, rate);
  const data = buf.getChannelData(0);
  const r = seeded(777);
  let lp = 0;
  // whole cycles of the hum and its harmonics over the loop, so it joins without a step
  const hum = Math.round(100 * seconds) / seconds;
  for (let i = 0; i < len; i++) {
    const t = i / rate;
    lp += (r() * 2 - 1 - lp) * 0.06;
    const wobble = 1 + 0.15 * Math.sin((2 * Math.PI * t) / seconds);
    data[i] = (Math.sin(2 * Math.PI * hum * t) * 0.35 + Math.sin(2 * Math.PI * 2 * hum * t) * 0.12 + Math.sin(2 * Math.PI * 3 * hum * t) * 0.05) * wobble + lp * 0.5;
  }
  const clacks = 16;
  for (let k = 0; k < clacks; k++) {
    const at = Math.floor(((k + 0.15 * (r() - 0.5)) / clacks) * len);
    const amp = 0.18 + r() * 0.08;
    const dur = Math.floor(rate * 0.008);
    for (let j = 0; j < dur && at + j < len; j++) data[at + j] = data[at + j]! + (r() * 2 - 1) * amp * (1 - j / dur);
  }
  levelAndJoin(buf, 0.5, 0.03);
  return buf;
}

/**
 * Rain, made rather than recorded (so the game keeps its promise that every sound is free): a few seconds of noise
 * shaped like rain on a yard and a roof, with a soft patter of heavier drops, levelled to sit under the ambience.
 */
function rainBuffer(ctx: AudioContext, seconds: number): AudioBuffer {
  const rate = ctx.sampleRate;
  const len = Math.floor(rate * seconds);
  const buf = ctx.createBuffer(1, len, rate);
  const data = buf.getChannelData(0);
  // pink-ish noise (a one-pole low-pass over white) for the wash, and a second, deeper band for the roof
  let lp = 0;
  let lp2 = 0;
  for (let i = 0; i < len; i++) {
    const w = Math.random() * 2 - 1;
    lp += (w - lp) * 0.18;
    lp2 += (lp - lp2) * 0.035;
    data[i] = lp * 0.55 + lp2 * 0.9;
  }
  // heavier drops: short decaying ticks scattered through the loop
  const drops = Math.floor(seconds * 28);
  for (let d = 0; d < drops; d++) {
    const at = Math.floor(Math.random() * (len - rate * 0.03));
    const amp = 0.25 + Math.random() * 0.45;
    const dur = Math.floor(rate * (0.004 + Math.random() * 0.012));
    for (let j = 0; j < dur; j++) data[at + j] = data[at + j]! + (Math.random() * 2 - 1) * amp * (1 - j / dur);
  }
  // level, and a seamless join: the first and last few hundred samples cross-fade into each other
  let peak = 0;
  for (let i = 0; i < len; i++) peak = Math.max(peak, Math.abs(data[i]!));
  const gain = peak > 0 ? 0.6 / peak : 1;
  for (let i = 0; i < len; i++) data[i] = data[i]! * gain;
  const fade = Math.floor(rate * 0.05);
  for (let i = 0; i < fade; i++) {
    const t = i / fade;
    data[i] = data[i]! * t + data[len - fade + i]! * (1 - t);
  }
  return buf;
}
/** Seconds for loop levels to settle after a change. */
const LOOP_RAMP = 0.25;
/** Mix level of a voice at full gain, by kind (a little under the bed's loop, since several can play at once). */
const VOICE_MIX: Record<VoiceKind, number> = { engine: 0.7, forklift: 0.7 };
/** Which loop sample a voice of each kind plays. */
const VOICE_LOOP: Record<VoiceKind, LoopChannel> = { engine: 'engine', forklift: 'forklift' };
/** Seconds for a voice's pan and pitch to follow the vehicle (the soundscape is sampled a few times a second). */
const VOICE_FOLLOW = 0.12;

interface LoopVoice {
  gain: GainNode;
  source: AudioBufferSourceNode | null;
}

/** One slot of the voice pool: a loop source with its own gain, pan and pitch, lent to one vehicle at a time. */
interface VoiceSlot {
  kind: VoiceKind;
  gain: GainNode;
  pan: StereoPannerNode | null;
  source: AudioBufferSourceNode | null;
  /** The vehicle it is lent to, or null while it fades out. */
  id: string | null;
}

class AudioService {
  private ctx: AudioContext | null = null;
  private master: GainNode | null = null;
  private loopBus: GainNode | null = null;
  /** Decoded samples by file name. */
  private buffers = new Map<string, AudioBuffer>();
  private failed = new Set<string>();
  private loops = new Map<LoopChannel, LoopVoice>();
  private slots: VoiceSlot[] = [];
  private levels: LoopLevels = { engine: 0, forklift: 0, ambience: 0, rain: 0, roof: 0, conveyor: 0 };
  private last = new Map<SoundId, number>();
  enabled = true;
  volume = 0.5;
  ambience = true;
  /** Listener position (camera target) for distance attenuation, with the camera's yaw for panning. */
  listener: { x: number; z: number; zoom: number; yaw?: number; indoor?: number } = { x: 0, z: 0, zoom: 1 };

  unlock(): void {
    if (this.ctx) {
      if (this.ctx.state === 'suspended' && !this.hidden()) void this.ctx.resume();
      return;
    }
    const Ctor = (globalThis as { AudioContext?: typeof AudioContext; webkitAudioContext?: typeof AudioContext }).AudioContext ??
      (globalThis as { webkitAudioContext?: typeof AudioContext }).webkitAudioContext;
    if (!Ctor) return;
    try {
      const ctx = new Ctor();
      this.ctx = ctx;
      this.master = ctx.createGain();
      this.master.gain.value = this.masterLevel();
      this.master.connect(ctx.destination);
      this.loopBus = ctx.createGain();
      this.loopBus.gain.value = this.ambience ? 1 : 0;
      this.loopBus.connect(this.master);
      for (const ch of LOOP_CHANNELS) {
        const gain = ctx.createGain();
        gain.gain.value = 0;
        gain.connect(this.loopBus);
        this.loops.set(ch, { gain, source: null });
      }
      // the voice pool, silent until a vehicle is lent a slot; panned where the browser can (every current one)
      for (const kind of ['engine', 'forklift'] as const) {
        for (let i = 0; i < SOUNDSCAPE.voices; i++) {
          const gain = ctx.createGain();
          gain.gain.value = 0;
          const pan = typeof ctx.createStereoPanner === 'function' ? ctx.createStereoPanner() : null;
          if (pan) gain.connect(pan).connect(this.loopBus);
          else gain.connect(this.loopBus);
          this.slots.push({ kind, gain, pan, source: null, id: null });
        }
      }
      if (typeof document !== 'undefined') {
        document.addEventListener('visibilitychange', () => {
          if (!this.ctx) return;
          if (this.hidden()) void this.ctx.suspend();
          else void this.ctx.resume();
        });
      }
      // the rain, the roof and the conveyor need no file: they are made here and start at once (silent until needed)
      this.buffers.set(RAIN_SYNTH, rainBuffer(ctx, LOOP_SECONDS.rain));
      this.buffers.set(MADE_HERE.roof!, roofRainBuffer(ctx, LOOP_SECONDS.roof));
      this.buffers.set(MADE_HERE.conveyor!, conveyorBuffer(ctx, LOOP_SECONDS.conveyor));
      for (const ch of ['rain', 'roof', 'conveyor'] as const) this.startLoop(ch);
      void this.loadAll();
    } catch {
      this.ctx = null;
    }
  }

  private hidden(): boolean {
    return typeof document !== 'undefined' && document.visibilityState === 'hidden';
  }

  private masterLevel(): number {
    return this.enabled ? this.volume * 0.6 : 0;
  }

  private async loadAll(): Promise<void> {
    const base = import.meta.env?.BASE_URL ?? './';
    await Promise.all(
      sampleFiles().map(async (file) => {
        const ctx = this.ctx;
        if (!ctx) return;
        try {
          const res = await fetch(sampleUrl(file, base));
          if (!res.ok) throw new Error(`${res.status}`);
          const buf = await ctx.decodeAudioData(await res.arrayBuffer());
          this.buffers.set(file, buf);
          for (const ch of LOOP_CHANNELS) if (LOOP_FILES[ch] === file) this.startLoop(ch);
          for (const slot of this.slots) if (LOOP_FILES[VOICE_LOOP[slot.kind]] === file) this.startVoice(slot);
        } catch {
          this.failed.add(file); // one-shots fall back to the synth; a loop stays silent
        }
      }),
    );
  }

  /** Start a loop's source once its sample is in; it then runs for good (silent at level 0). */
  private startLoop(ch: LoopChannel): void {
    const ctx = this.ctx;
    const voice = this.loops.get(ch);
    const buf = this.buffers.get(LOOP_FILES[ch] ?? MADE_HERE[ch] ?? '');
    if (!ctx || !voice || !buf || voice.source) return;
    const src = ctx.createBufferSource();
    src.buffer = buf;
    src.loop = true;
    const win = LOOP_FILES[ch] ? loopWindow(buf.duration, LOOP_SECONDS[ch], quietHead(buf)) : null;
    if (win) {
      src.loopStart = win.start;
      src.loopEnd = win.end;
    }
    src.connect(voice.gain);
    // start each loop at a different point so they never pulse together
    const offset = (win?.start ?? 0) + ((LOOP_CHANNELS.indexOf(ch) * 0.37) % LOOP_SECONDS[ch]);
    src.start(0, offset);
    voice.source = src;
    this.applyLoop(ch);
  }

  private applyLoop(ch: LoopChannel): void {
    const ctx = this.ctx;
    const voice = this.loops.get(ch);
    if (!ctx || !voice) return;
    const target = Math.max(0, Math.min(1, this.levels[ch])) * LOOP_MIX[ch];
    voice.gain.gain.setTargetAtTime(target, ctx.currentTime, LOOP_RAMP / 3);
  }

  /** A voice slot's own copy of its loop, running for good once the sample is in (silent at gain 0). */
  private startVoice(slot: VoiceSlot): void {
    const ctx = this.ctx;
    const ch = VOICE_LOOP[slot.kind];
    const buf = this.buffers.get(LOOP_FILES[ch] ?? '');
    if (!ctx || !buf || slot.source) return;
    const src = ctx.createBufferSource();
    src.buffer = buf;
    src.loop = true;
    const win = loopWindow(buf.duration, LOOP_SECONDS[ch], quietHead(buf));
    if (win) {
      src.loopStart = win.start;
      src.loopEnd = win.end;
    }
    src.connect(slot.gain);
    // each slot starts at its own point in the loop, so two voices never beat in step
    src.start(0, (win?.start ?? 0) + ((this.slots.indexOf(slot) * 0.53) % LOOP_SECONDS[ch]));
    slot.source = src;
  }

  /**
   * The vehicles heard on their own right now (soundscape.ts): each keeps the slot it had, a newcomer takes a free
   * one, and a slot whose vehicle has gone fades out. Gain, pan and pitch follow smoothly.
   */
  setVoices(voices: readonly Voice[]): void {
    const ctx = this.ctx;
    if (!ctx || !this.slots.length) return;
    const now = ctx.currentTime;
    const wanted = new Map(voices.map((v) => [v.id, v]));
    // free the slots of vehicles no longer heard
    for (const slot of this.slots) {
      if (slot.id && !wanted.has(slot.id)) {
        slot.id = null;
        slot.gain.gain.setTargetAtTime(0, now, LOOP_RAMP / 3);
      }
    }
    for (const v of voices) {
      let slot = this.slots.find((s) => s.id === v.id);
      if (!slot) {
        slot = this.slots.find((s) => s.kind === v.kind && s.id === null);
        if (!slot) continue; // every slot of this kind is taken: it stays in the bed
        slot.id = v.id;
        // a newcomer joins at its own place in the field, not sweeping across from wherever the slot last was
        if (slot.pan) slot.pan.pan.setValueAtTime(v.pan, now);
        slot.source?.playbackRate.setValueAtTime(v.pitch, now);
      }
      slot.gain.gain.setTargetAtTime(Math.max(0, Math.min(1, v.gain)) * VOICE_MIX[v.kind], now, LOOP_RAMP / 3);
      if (slot.pan) slot.pan.pan.setTargetAtTime(v.pan, now, VOICE_FOLLOW);
      slot.source?.playbackRate.setTargetAtTime(v.pitch, now, VOICE_FOLLOW);
    }
  }

  /** How loud each loop should be (0..1); changes ramp in over about a quarter of a second. */
  setLoopLevels(levels: LoopLevels): void {
    // skip imperceptible changes, but always let a loop fall to true silence
    const changed = LOOP_CHANNELS.some((ch) => Math.abs(levels[ch] - this.levels[ch]) > 0.004 || (levels[ch] === 0 && this.levels[ch] !== 0));
    if (!changed) return;
    this.levels = { ...levels };
    for (const ch of LOOP_CHANNELS) this.applyLoop(ch);
  }

  setVolume(v: number): void {
    if (v === this.volume) return;
    this.volume = v;
    this.rampMaster();
  }

  setEnabled(on: boolean): void {
    if (on === this.enabled) return;
    this.enabled = on;
    this.rampMaster();
  }

  /** Background loops on or off (one-shots unaffected). */
  setAmbience(on: boolean): void {
    if (on === this.ambience) return;
    this.ambience = on;
    if (this.ctx && this.loopBus) this.loopBus.gain.setTargetAtTime(on ? 1 : 0, this.ctx.currentTime, 0.08);
  }

  private rampMaster(): void {
    if (this.ctx && this.master) this.master.gain.setTargetAtTime(this.masterLevel(), this.ctx.currentTime, 0.04);
  }

  play(id: SoundId, pos?: { x?: number; z?: number }): void {
    if (!this.enabled || !this.ctx || !this.master || this.ctx.state !== 'running') return;
    const def = SOUND_REGISTRY[id];
    const now = this.ctx.currentTime;
    if (now - (this.last.get(id) ?? -10) < def.cooldown) return;
    let gain = def.gain;
    let pan = 0;
    if (pos && pos.x !== undefined && pos.z !== undefined) {
      const d = Math.hypot(pos.x - this.listener.x, pos.z - this.listener.z);
      const reach = 45 / Math.max(0.5, this.listener.zoom);
      gain *= Math.max(0, 1 - d / reach);
      if (gain < 0.05) return;
      pan = panOf(pos.x, pos.z, this.listener);
    }
    this.last.set(id, now);
    const out = this.ctx.createGain();
    out.gain.value = gain;
    // a placed sound comes from where it happened on screen (a reversing truck's beeper from its door)
    if (pan !== 0 && typeof this.ctx.createStereoPanner === 'function') {
      const panner = this.ctx.createStereoPanner();
      panner.pan.value = pan;
      out.connect(panner).connect(this.master);
    } else out.connect(this.master);
    const buf = this.buffers.get(SOUND_FILES[id]);
    if (buf) {
      const src = this.ctx.createBufferSource();
      src.buffer = buf;
      src.connect(out);
      src.start(now);
    } else def.synth(this.ctx, out, now);
  }

  /** What is loaded, how loud the loops are and which vehicles have a voice (for tests and the debug tools). */
  debugState(): {
    context: string;
    loaded: string[];
    failed: string[];
    loops: Record<LoopChannel, { playing: boolean; gain: number }>;
    levels: LoopLevels;
    voices: { kind: VoiceKind; id: string | null; playing: boolean; gain: number; pan: number }[];
  } {
    const loops = {} as Record<LoopChannel, { playing: boolean; gain: number }>;
    for (const ch of LOOP_CHANNELS) {
      const v = this.loops.get(ch);
      loops[ch] = { playing: !!v?.source, gain: v ? Math.round(v.gain.gain.value * 1000) / 1000 : 0 };
    }
    return {
      context: this.ctx?.state ?? 'locked',
      loaded: [...this.buffers.keys()].sort(),
      failed: [...this.failed].sort(),
      loops,
      levels: { ...this.levels },
      voices: this.slots.map((s) => ({ kind: s.kind, id: s.id, playing: !!s.source, gain: Math.round(s.gain.gain.value * 1000) / 1000, pan: s.pan ? Math.round(s.pan.pan.value * 100) / 100 : 0 })),
    };
  }
}

/** True when a decoded buffer starts with near-silence (an MP3 decoder that kept the encoder's priming). */
function quietHead(buf: AudioBuffer): boolean {
  const data = buf.getChannelData(0);
  const head = Math.min(data.length, Math.round(0.02 * buf.sampleRate));
  let headSum = 0;
  for (let i = 0; i < head; i++) headSum += data[i]! * data[i]!;
  let sum = 0;
  const step = Math.max(1, Math.floor(data.length / 20000));
  let n = 0;
  for (let i = 0; i < data.length; i += step, n++) sum += data[i]! * data[i]!;
  const headRms = Math.sqrt(headSum / Math.max(1, head));
  const rms = Math.sqrt(sum / Math.max(1, n));
  return headRms < rms * 0.1;
}

export const audio = new AudioService();
