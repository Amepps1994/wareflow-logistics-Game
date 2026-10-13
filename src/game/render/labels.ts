/**
 * DOM labels over the canvas: selection/hover chips, smart status chips and
 * floating money/stock texts. Elements are pooled and moved with transforms.
 */
import * as THREE from 'three';
import type { CameraRig } from './CameraRig';

export type LabelTone = 'select' | 'hover' | 'good' | 'info' | 'warn' | 'bad' | 'neutral';

export interface LabelSpec {
  key: string;
  title: string;
  sub?: string;
  tone: LabelTone;
  pos: THREE.Vector3;
  progress?: number | null;
  compact?: boolean;
}

interface LabelEl {
  el: HTMLDivElement;
  title: HTMLSpanElement;
  sub: HTMLSpanElement;
  bar: HTMLElement;
  fill: HTMLElement;
  last: string;
  seen: number;
}

interface FloatEl {
  el: HTMLDivElement;
  pos: THREE.Vector3;
  age: number;
}

export class LabelLayer {
  readonly root: HTMLDivElement;
  private els = new Map<string, LabelEl>();
  private floats: FloatEl[] = [];
  private frame = 0;
  private sp = { x: 0, y: 0, visible: false };

  constructor(parent: HTMLElement) {
    this.root = document.createElement('div');
    this.root.className = 'wf-labels';
    this.root.setAttribute('aria-hidden', 'true');
    parent.appendChild(this.root);
  }

  private make(key: string): LabelEl {
    const el = document.createElement('div');
    el.className = 'wf-wl';
    const title = document.createElement('span');
    title.className = 'wf-wl__t';
    const sub = document.createElement('span');
    sub.className = 'wf-wl__s';
    const bar = document.createElement('i');
    bar.className = 'wf-wl__bar';
    const fill = document.createElement('b');
    bar.appendChild(fill);
    el.append(title, sub, bar);
    this.root.appendChild(el);
    const l: LabelEl = { el, title, sub, bar, fill, last: '', seen: 0 };
    this.els.set(key, l);
    return l;
  }

  update(specs: LabelSpec[], rig: CameraRig): void {
    this.frame++;
    for (const s of specs) {
      const l = this.els.get(s.key) ?? this.make(s.key);
      l.seen = this.frame;
      const sig = `${s.title}|${s.sub ?? ''}|${s.tone}|${s.compact ? 1 : 0}|${s.progress === null || s.progress === undefined ? '' : Math.round(s.progress * 100)}`;
      if (sig !== l.last) {
        l.last = sig;
        l.title.textContent = s.title;
        l.sub.textContent = s.sub ?? '';
        l.sub.style.display = s.sub ? '' : 'none';
        l.el.className = `wf-wl wf-wl--${s.tone}${s.compact ? ' wf-wl--compact' : ''}`;
        const show = s.progress !== null && s.progress !== undefined;
        l.bar.style.display = show ? '' : 'none';
        if (show) l.fill.style.width = `${Math.round(Math.max(0, Math.min(1, s.progress!)) * 100)}%`;
      }
      rig.worldToScreen(s.pos, this.sp);
      if (!this.sp.visible) {
        l.el.style.visibility = 'hidden';
        continue;
      }
      l.el.style.visibility = '';
      l.el.style.transform = `translate3d(${Math.round(this.sp.x)}px, ${Math.round(this.sp.y)}px, 0) translate(-50%, -100%)`;
    }
    for (const [key, l] of this.els) {
      if (l.seen !== this.frame) {
        l.el.remove();
        this.els.delete(key);
      }
    }
  }

  addFloat(x: number, y: number, z: number, text: string, tone: 'good' | 'bad' | 'info'): void {
    if (this.floats.length > 24) {
      const old = this.floats.shift();
      old?.el.remove();
    }
    const el = document.createElement('div');
    el.className = `wf-float wf-float--${tone}`;
    el.textContent = text;
    this.root.appendChild(el);
    this.floats.push({ el, pos: new THREE.Vector3(x, y, z), age: 0 });
  }

  /** Floats drift upwards as they fade; with `still` (reduced motion) they only fade. */
  updateFloats(dt: number, rig: CameraRig, still = false): void {
    const life = 2.2;
    this.floats = this.floats.filter((f) => {
      f.age += dt;
      if (f.age > life) {
        f.el.remove();
        return false;
      }
      rig.worldToScreen(f.pos, this.sp);
      const rise = still ? 0 : f.age * 26;
      const alpha = f.age < 0.2 ? f.age / 0.2 : 1 - Math.max(0, (f.age - 1.3) / (life - 1.3));
      f.el.style.opacity = String(alpha);
      f.el.style.visibility = this.sp.visible ? '' : 'hidden';
      f.el.style.transform = `translate3d(${Math.round(this.sp.x)}px, ${Math.round(this.sp.y - rise)}px, 0) translate(-50%, -100%)`;
      return true;
    });
  }

  clear(): void {
    for (const l of this.els.values()) l.el.remove();
    this.els.clear();
    for (const f of this.floats) f.el.remove();
    this.floats = [];
  }

  dispose(): void {
    this.clear();
    this.root.remove();
  }
}
