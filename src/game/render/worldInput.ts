/**
 * Pointer input on the world canvas. Mouse and pen: left click selects, left
 * drag pans, middle drag rotates (snapping to 90° on release), the wheel zooms
 * towards the pointer, double click focuses and right click opens the orders
 * menu. Touch goes through the gesture recogniser: tap, double tap, one- and
 * two-finger pan, pinch, twist and long press (orders menu).
 */
import type { EntityRef } from '../../types/game';
import { useUiStore } from '../../stores/uiStore';
import { audio } from '../audio/audioService';
import type { CameraRig } from './CameraRig';
import type { PickResult } from './picking';
import { TouchGestures, type GestureEvent } from './touchGestures';

/** What the input layer needs from the renderer. */
export interface InputHost {
  readonly rig: CameraRig;
  pickAt(x: number, y: number): PickResult;
  focusEntity(ref: EntityRef, follow: boolean, zoom?: number): void;
  /** Right click or long press: show the orders menu for what is under the point. */
  context(pick: PickResult, screen: { x: number; y: number }): void;
}

interface PressState {
  x: number;
  y: number;
  button: number;
  px: number;
  py: number;
  t: number;
  dragging: boolean;
}

export class WorldInput {
  /** The mouse over the canvas: hover picking runs when it has moved. */
  readonly pointer = { x: 0, y: 0, inside: false, moved: false };
  private down: PressState | null = null;
  private touch = new TouchGestures();
  private lastTouchAt = -1e9;
  private pressRing: HTMLDivElement;
  private abort = new AbortController();

  constructor(
    private canvas: HTMLCanvasElement,
    container: HTMLElement,
    private host: InputHost,
  ) {
    this.pressRing = document.createElement('div');
    this.pressRing.className = 'wf-press';
    this.pressRing.hidden = true;
    this.pressRing.setAttribute('aria-hidden', 'true');
    container.appendChild(this.pressRing);
    this.bind();
  }

  /** A mouse drag is under way (hover picking pauses). */
  get dragging(): boolean {
    return !!this.down?.dragging;
  }

  /** Time-based gestures (the long press) advance once per frame. */
  tick(now: number): void {
    if (this.touch.active) this.onGestures(this.touch.tick(now));
  }

  dispose(): void {
    this.abort.abort();
    this.pressRing.remove();
  }

  private bind(): void {
    const canvas = this.canvas;
    const rig = this.host.rig;
    const on = <K extends keyof HTMLElementEventMap>(type: K, fn: (e: HTMLElementEventMap[K]) => void, opts: AddEventListenerOptions = {}) =>
      canvas.addEventListener(type, fn, { ...opts, signal: this.abort.signal });
    const isTouch = (e: PointerEvent) => e.pointerType === 'touch';
    const recentTouch = () => performance.now() - this.lastTouchAt < 900;
    // When the event happened (not when a busy frame let us handle it), so taps time correctly.
    const when = (e: PointerEvent) => {
      const now = performance.now();
      return e.timeStamp > now - 5000 && e.timeStamp <= now + 50 ? e.timeStamp : now;
    };
    on('pointerdown', (e) => {
      audio.unlock();
      canvas.focus({ preventScroll: true });
      if (isTouch(e)) {
        this.lastTouchAt = performance.now();
        useUiStore.getState().openContextMenu(null);
        this.onGestures(this.touch.down(e.pointerId, e.offsetX, e.offsetY, when(e), performance.now()));
        return;
      }
      if (e.button === 2) return;
      // a press whose release was never delivered (focus left the window mid-drag) ends here, so the rig cannot stay in drag mode
      this.finish(when(e));
      canvas.setPointerCapture(e.pointerId);
      this.down = { x: e.offsetX, y: e.offsetY, button: e.button, px: e.offsetX, py: e.offsetY, t: performance.now(), dragging: false };
      useUiStore.getState().openContextMenu(null);
    });
    on('pointermove', (e) => {
      if (isTouch(e)) {
        this.lastTouchAt = performance.now();
        this.onGestures(this.touch.move(e.pointerId, e.offsetX, e.offsetY, when(e)));
        return;
      }
      this.pointer.x = e.offsetX;
      this.pointer.y = e.offsetY;
      this.pointer.inside = true;
      this.pointer.moved = true;
      const d = this.down;
      if (!d) return;
      // the button is no longer held: the release was lost (Alt+Tab, a prompt stealing focus), so the press is over
      if ((e.buttons & (d.button === 1 ? 4 : 1)) === 0) {
        this.finish(when(e));
        return;
      }
      if (!d.dragging && Math.hypot(e.offsetX - d.x, e.offsetY - d.y) > 5) {
        d.dragging = true;
        if (d.button === 0) {
          rig.beginDrag();
          useUiStore.getState().setFollowing(false);
        }
      }
      if (d.dragging) {
        const now = performance.now();
        const dt = Math.max(0.001, (now - d.t) / 1000);
        // the pan is stamped with the event's own time, like the release, so a move handled late does not shorten the hold measured at letting go
        if (d.button === 0) rig.dragPan(d.px, d.py, e.offsetX, e.offsetY, dt, when(e));
        else if (d.button === 1) rig.rotateFree((e.offsetX - d.px) * 0.006);
        d.px = e.offsetX;
        d.py = e.offsetY;
        d.t = now;
      }
    });
    on('pointerup', (e) => {
      if (isTouch(e)) {
        this.lastTouchAt = performance.now();
        this.onGestures(this.touch.up(e.pointerId, e.offsetX, e.offsetY, when(e)));
        return;
      }
      const d = this.down;
      if (!d) return;
      if (canvas.hasPointerCapture(e.pointerId)) canvas.releasePointerCapture(e.pointerId);
      // the event's own time, so a busy frame delivering the last move and the release together is not taken for a hold
      this.finish(when(e));
      if (!d.dragging && d.button === 0) this.select(this.host.pickAt(e.offsetX, e.offsetY));
    });
    on('pointercancel', (e) => {
      if (isTouch(e)) {
        this.onGestures(this.touch.cancel(e.pointerId));
        return;
      }
      this.finish(when(e));
    });
    // capture can be lost without a pointerup (the OS took the pointer); the window losing focus mid-drag is the same case
    on('lostpointercapture', (e) => {
      if (!isTouch(e)) this.finish(when(e));
    });
    window.addEventListener('blur', () => this.finish(), { signal: this.abort.signal });
    on('pointerleave', (e) => {
      if (isTouch(e)) return;
      this.pointer.inside = false;
      useUiStore.getState().setHover(null);
    });
    on('dblclick', (e) => {
      if (recentTouch()) return; // double taps are handled by the recogniser
      const pick = this.host.pickAt(e.offsetX, e.offsetY);
      if (pick.entity) this.host.focusEntity(pick.entity, false, 1.9);
    });
    on(
      'wheel',
      (e) => {
        e.preventDefault();
        const delta = e.deltaMode === 1 ? e.deltaY * 32 : e.deltaY;
        rig.zoomAt(Math.exp(-delta * 0.0013), e.offsetX, e.offsetY);
      },
      { passive: false },
    );
    on('contextmenu', (e) => {
      e.preventDefault();
      if (recentTouch()) return; // a long press opens the orders menu through the recogniser
      audio.unlock();
      this.host.context(this.host.pickAt(e.offsetX, e.offsetY), { x: e.clientX, y: e.clientY });
    });
  }

  /** End the mouse or pen press, if any: a drag releases the rig (`now` is when the press ended, ms). */
  private finish(now = performance.now()): void {
    const d = this.down;
    if (!d) return;
    this.down = null;
    if (!d.dragging) return;
    this.host.rig.endDrag(now);
    if (d.button === 1) this.host.rig.snapYaw();
  }

  private select(pick: PickResult): void {
    useUiStore.getState().select(pick.entity);
    if (pick.entity) audio.play('click');
  }

  /** Act on recognised touch gestures. Positions are canvas-relative pixels. */
  private onGestures(events: GestureEvent[]): void {
    const rig = this.host.rig;
    for (const g of events) {
      switch (g.type) {
        case 'tap':
          useUiStore.getState().openContextMenu(null);
          this.select(this.host.pickAt(g.x, g.y));
          break;
        case 'doubleTap': {
          const pick = this.host.pickAt(g.x, g.y);
          if (pick.entity) {
            useUiStore.getState().select(pick.entity);
            this.host.focusEntity(pick.entity, false, 1.9);
          }
          break;
        }
        case 'longPressProgress':
          this.showPressRing(g.x, g.y, g.progress);
          break;
        case 'longPressCancel':
          this.pressRing.hidden = true;
          break;
        case 'longPress': {
          this.pressRing.hidden = true;
          try {
            navigator.vibrate?.(10);
          } catch {
            /* vibration is optional */
          }
          const rect = this.canvas.getBoundingClientRect();
          this.host.context(this.host.pickAt(g.x, g.y), { x: rect.left + g.x, y: rect.top + g.y });
          break;
        }
        case 'panStart':
          rig.beginDrag();
          useUiStore.getState().setFollowing(false);
          break;
        case 'pan':
          rig.dragPan(g.px, g.py, g.x, g.y, g.dt);
          break;
        case 'panEnd':
          rig.endDrag();
          break;
        case 'pinch':
          rig.zoomAtNow(g.scale, g.x, g.y);
          break;
        case 'rotate':
          rig.rotateAt(g.dAngle, g.x, g.y);
          break;
        case 'gestureEnd':
          // no fling after a pinch or twist: two-finger midpoints are too jittery to coast on
          rig.stopInertia();
          if (g.rotated) rig.snapYaw();
          break;
      }
    }
  }

  private showPressRing(x: number, y: number, progress: number): void {
    const el = this.pressRing;
    el.hidden = false;
    el.style.transform = `translate(${x}px, ${y}px)`;
    el.style.setProperty('--p', String(Math.min(1, Math.max(0, progress))));
  }
}
