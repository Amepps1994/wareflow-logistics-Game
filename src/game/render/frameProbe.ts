/**
 * A profiling probe for frame-time investigations (post-v1.16 M1), never on for players: how long each part of the
 * world's frame takes on the main thread (the simulation's ticks, the layers' updates, the markers, heat map and
 * labels, weather and light, the draw's WebGL calls), kept for the last frames by their animation-frame timestamp for
 * scripts/desktop-bench.mjs (WAREFLOW_BENCH_PROBE); and switches that hide one part of the scene, to time it
 * without it. On only when localStorage holds `wareflow.dev.probe` = "1" (the bench seeds it with --local), read once
 * when the game starts; off, a frame pays a null check per phase.
 */
import type * as THREE from 'three';

/** The parts of a frame, in the order WorldRenderer.frame runs them. */
export const PROBE_PHASES = ['sim', 'layers', 'overlay', 'light', 'draw'] as const;
export type ProbePhase = (typeof PROBE_PHASES)[number];

/** Frames kept: about a minute at 60 frames a second, a little under at the bench's uncapped rates. */
const KEEP = 8192;

export class FrameProbe {
  private rows: Float64Array[] = [];
  private row: Float64Array | null = null;
  private last = 0;
  /** Parts of the scene hidden by name (hide): kept so a new site's or setting's objects are hidden too. */
  readonly hidden = new Set<string>();
  /** Skip the DOM labels' update altogether (hide('labels')): their cost, not only their compositing. */
  skipLabels = false;

  begin(t: number): void {
    this.row = new Float64Array(PROBE_PHASES.length + 1);
    this.row[0] = t;
    this.last = performance.now();
  }

  /** The time since the last mark goes to this phase. */
  mark(phase: ProbePhase): void {
    if (!this.row) return;
    const now = performance.now();
    const k = PROBE_PHASES.indexOf(phase) + 1;
    this.row[k] = (this.row[k] ?? 0) + now - this.last;
    this.last = now;
  }

  end(): void {
    if (!this.row) return;
    this.rows.push(this.row);
    if (this.rows.length > KEEP) this.rows.splice(0, this.rows.length - KEEP);
    this.row = null;
  }

  /** The frames kept, oldest first, as {t, sim, layers, ...} in ms; and forget them. */
  take(): Record<string, number>[] {
    const out = this.rows.map((r) => {
      const o: Record<string, number> = { t: Math.round((r[0] ?? 0) * 100) / 100 };
      PROBE_PHASES.forEach((p, i) => (o[p] = Math.round((r[i + 1] ?? 0) * 1000) / 1000));
      return o;
    });
    this.rows = [];
    return out;
  }

  /**
   * Hide every object of the scene named `name` or `name:<anything>` from now on, whatever its layer sets (the probe
   * holds `visible` false). 'labels' stops the DOM labels' updates and hides them.
   */
  hide(scene: THREE.Object3D, names: string[]): number {
    for (const n of names) this.hidden.add(n);
    if (this.hidden.has('labels')) this.skipLabels = true;
    return this.apply(scene);
  }

  /** Hold hidden what hide() named (again after a site change builds new objects); how many objects that is. */
  apply(scene: THREE.Object3D): number {
    let n = 0;
    if (!this.hidden.size) return n;
    scene.traverse((o) => {
      const base = o.name.split(':')[0] ?? '';
      if (!this.hidden.has(o.name) && !this.hidden.has(base)) return;
      if (Object.getOwnPropertyDescriptor(o, 'visible')?.get) return;
      Object.defineProperty(o, 'visible', { get: () => false, set: () => {}, configurable: true });
      n++;
    });
    return n;
  }
}

function probeWanted(): boolean {
  try {
    return typeof localStorage !== 'undefined' && localStorage.getItem('wareflow.dev.probe') === '1';
  } catch {
    return false;
  }
}

/** The probe, when asked for (see the top); null for players. */
export const frameProbe: FrameProbe | null = probeWanted() ? new FrameProbe() : null;
