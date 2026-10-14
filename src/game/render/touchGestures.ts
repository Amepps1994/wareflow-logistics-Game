/**
 * Touch gesture recognition, free of the DOM so it can be unit-tested.
 *
 * Feed it pointer events from touch pointers (`down`/`move`/`up`/`cancel`,
 * each with a pointer id, screen position and timestamp in ms) and call
 * `tick(now)` once per frame so a long press can fire while the finger is
 * still. Every call returns the gestures it recognised:
 *
 * - one finger: `tap` (≤ 10 px of movement, lifted before the long press has
 *   fired, however long it was held: no press is too slow for a tap and too
 *   quick for the menu), `doubleTap` (second tap within 300 ms and 30 px of
 *   the first), `longPress` after 500 ms without moving (with
 *   `longPressProgress` while it fills and `longPressCancel` if it is
 *   abandoned; the finger is then ignored until it lifts, so reaching for the
 *   menu does not pan), or a pan once it moves further than the slop;
 * - two fingers: one combined gesture that pans by the midpoint, pinches by
 *   the distance ratio around the midpoint and twists by the angle change.
 *   Twisting only starts once the fingers have turned past a small threshold,
 *   so an ordinary pinch never rotates the view. `gestureEnd` reports whether
 *   it rotated (the view then snaps back to a 90° step).
 *
 * A second finger cancels a pending tap or long press. Fingers beyond the
 * first two are ignored.
 */

export interface TouchConfig {
  /** Movement (px) that turns a press into a drag. */
  slop: number;
  /** Gap (ms) and distance (px) between two taps for a double tap. */
  doubleTapTime: number;
  doubleTapDist: number;
  /** Hold time (ms) for a long press. */
  longPressTime: number;
  /** Delay (ms) before long-press progress is reported (so taps don't flash a ring). */
  longPressShowAfter: number;
  /** Twist (radians) before rotation starts. */
  twistThreshold: number;
}

export const TOUCH_DEFAULTS: TouchConfig = {
  slop: 10,
  doubleTapTime: 300,
  doubleTapDist: 30,
  longPressTime: 500,
  longPressShowAfter: 120,
  twistThreshold: 0.14,
};

export type GestureEvent =
  | { type: 'tap'; x: number; y: number }
  | { type: 'doubleTap'; x: number; y: number }
  | { type: 'longPressProgress'; x: number; y: number; progress: number }
  | { type: 'longPressCancel' }
  | { type: 'longPress'; x: number; y: number }
  /** A drag session starts (one finger past the slop, or two fingers down). */
  | { type: 'panStart'; x: number; y: number }
  /** Move the ground under (px, py) to (x, y); dt in seconds since the last pan. */
  | { type: 'pan'; px: number; py: number; x: number; y: number; dt: number }
  | { type: 'panEnd' }
  /** Zoom by `scale` (> 1 zooms in) keeping the point under (x, y) fixed. */
  | { type: 'pinch'; scale: number; x: number; y: number }
  /** Rotate the view by `dAngle` radians (screen angle of the fingers) around (x, y). */
  | { type: 'rotate'; dAngle: number; x: number; y: number }
  /** The two-finger gesture ended; `rotated` if it turned the view. */
  | { type: 'gestureEnd'; rotated: boolean };

interface Finger {
  id: number;
  x: number;
  y: number;
}

interface Press {
  id: number;
  x0: number;
  y0: number;
  /** When the finger went down (event time) … */
  t0: number;
  /** … and when we got to handle it (a stalled frame can delay this). */
  seenAt: number;
  /** Passed the slop: this finger now pans. */
  dragging: boolean;
  /** Long press already fired (the release is then ignored). */
  fired: boolean;
  /** A progress ring is visible (so a cancel must be reported). */
  showing: boolean;
  /** Taps/long presses are no longer possible (a second finger came down). */
  spoiled: boolean;
}

interface Pair {
  dist: number;
  angle: number;
  mx: number;
  my: number;
  /** Accumulated twist before rotation unlocked. */
  twist: number;
  rotating: boolean;
  rotated: boolean;
}

/**
 * Floor for the time between two pan steps (s). Pointer events for two fingers
 * can arrive a fraction of a millisecond apart; dividing by that would turn a
 * few pixels into an enormous fling speed.
 */
const MIN_PAN_DT = 1 / 120;

const wrapAngle = (a: number) => {
  while (a > Math.PI) a -= Math.PI * 2;
  while (a < -Math.PI) a += Math.PI * 2;
  return a;
};

export class TouchGestures {
  private fingers: Finger[] = [];
  private press: Press | null = null;
  private pair: Pair | null = null;
  /** A pan session is open (panStart sent, panEnd not yet). */
  private panning = false;
  private lastPanAt = 0;
  private lastTap: { x: number; y: number; t: number } | null = null;

  constructor(private cfg: TouchConfig = TOUCH_DEFAULTS) {}

  /** Number of touch pointers currently down. */
  get active(): number {
    return this.fingers.length;
  }

  /**
   * `t` is when the event happened; `seenAt` when it is being handled (defaults
   * to `t`). The long press counts from the later of the two, so a frame that
   * stalls while a finger goes down cannot fire it instantly.
   */
  down(id: number, x: number, y: number, t: number, seenAt = t): GestureEvent[] {
    const out: GestureEvent[] = [];
    if (this.fingers.some((f) => f.id === id)) return out;
    if (this.fingers.length >= 2) return out; // a third finger is ignored
    this.fingers.push({ id, x, y });
    if (this.fingers.length === 1) {
      this.press = { id, x0: x, y0: y, t0: t, seenAt: Math.max(t, seenAt), dragging: false, fired: false, showing: false, spoiled: false };
      return out;
    }
    // second finger: no tap or long press any more; start the two-finger gesture
    if (this.press) {
      if (this.press.showing) out.push({ type: 'longPressCancel' });
      this.press.showing = false;
      this.press.spoiled = true;
    }
    this.startPair();
    if (!this.panning) {
      const m = this.midpoint();
      out.push({ type: 'panStart', x: m.x, y: m.y });
      this.panning = true;
    }
    this.lastPanAt = t;
    return out;
  }

  move(id: number, x: number, y: number, t: number): GestureEvent[] {
    const out: GestureEvent[] = [];
    const f = this.fingers.find((k) => k.id === id);
    if (!f) return out;
    if (this.fingers.length === 2 && this.pair) {
      f.x = x;
      f.y = y;
      this.pairMove(t, out);
      return out;
    }
    const p = this.press;
    // the long press has opened the menu: the same finger sliding towards it must not pan the world under it
    if (p?.fired && !this.panning) {
      f.x = x;
      f.y = y;
      return out;
    }
    if (p && !p.dragging && !p.spoiled) {
      if (Math.hypot(x - p.x0, y - p.y0) <= this.cfg.slop) {
        f.x = x;
        f.y = y;
        return out;
      }
      // past the slop: this press becomes a pan (from where the finger went down)
      p.dragging = true;
      if (p.showing) out.push({ type: 'longPressCancel' });
      p.showing = false;
      if (!this.panning) {
        out.push({ type: 'panStart', x: p.x0, y: p.y0 });
        this.panning = true;
        this.lastPanAt = p.t0;
        f.x = p.x0;
        f.y = p.y0;
      }
    }
    if (this.panning) {
      out.push({ type: 'pan', px: f.x, py: f.y, x, y, dt: Math.max(MIN_PAN_DT, (t - this.lastPanAt) / 1000) });
      this.lastPanAt = t;
    }
    f.x = x;
    f.y = y;
    return out;
  }

  up(id: number, x: number, y: number, t: number): GestureEvent[] {
    const out: GestureEvent[] = [];
    const idx = this.fingers.findIndex((k) => k.id === id);
    if (idx < 0) return out;
    if (this.fingers.length === 2) {
      // two → one finger: finish the twist/pinch; the other finger keeps panning
      this.fingers[idx]!.x = x;
      this.fingers[idx]!.y = y;
      if (this.pair) out.push({ type: 'gestureEnd', rotated: this.pair.rotated });
      this.pair = null;
      this.fingers.splice(idx, 1);
      this.lastPanAt = t;
      return out;
    }
    this.fingers.splice(idx, 1);
    const p = this.press;
    this.press = null;
    if (this.panning) {
      out.push({ type: 'panEnd' });
      this.panning = false;
      return out;
    }
    if (!p || p.spoiled || p.dragging) return out;
    // a press the long press has not claimed is a tap, however long it was held: the long press fires on a frame tick,
    // so a cutoff of our own here would leave a gap between the two where lifting did nothing
    if (p.fired) return out;
    if (p.showing) out.push({ type: 'longPressCancel' });
    const lt = this.lastTap;
    if (lt && t - lt.t <= this.cfg.doubleTapTime && Math.hypot(p.x0 - lt.x, p.y0 - lt.y) <= this.cfg.doubleTapDist) {
      this.lastTap = null;
      out.push({ type: 'doubleTap', x: p.x0, y: p.y0 });
    } else {
      this.lastTap = { x: p.x0, y: p.y0, t };
      out.push({ type: 'tap', x: p.x0, y: p.y0 });
    }
    return out;
  }

  /** The browser took the pointer away (scroll, system gesture…): end whatever was going on. */
  cancel(id: number): GestureEvent[] {
    if (!this.fingers.some((k) => k.id === id)) return [];
    return this.reset();
  }

  /** Drop all fingers and close any open gesture. */
  reset(): GestureEvent[] {
    const out: GestureEvent[] = [];
    if (this.press?.showing) out.push({ type: 'longPressCancel' });
    if (this.pair) out.push({ type: 'gestureEnd', rotated: this.pair.rotated });
    if (this.panning) out.push({ type: 'panEnd' });
    this.fingers = [];
    this.press = null;
    this.pair = null;
    this.panning = false;
    return out;
  }

  /** Call every frame: reports long-press progress and fires the long press. */
  tick(t: number): GestureEvent[] {
    const p = this.press;
    if (!p || p.dragging || p.spoiled || p.fired || this.fingers.length !== 1) return [];
    const held = t - p.seenAt;
    if (held >= this.cfg.longPressTime) {
      p.fired = true;
      p.showing = false;
      return [{ type: 'longPress', x: p.x0, y: p.y0 }];
    }
    if (held < this.cfg.longPressShowAfter) return [];
    p.showing = true;
    return [{ type: 'longPressProgress', x: p.x0, y: p.y0, progress: held / this.cfg.longPressTime }];
  }

  private midpoint(): { x: number; y: number } {
    const [a, b] = this.fingers as [Finger, Finger];
    return { x: (a.x + b.x) / 2, y: (a.y + b.y) / 2 };
  }

  private startPair(): void {
    const [a, b] = this.fingers as [Finger, Finger];
    this.pair = {
      dist: Math.max(1, Math.hypot(b.x - a.x, b.y - a.y)),
      angle: Math.atan2(b.y - a.y, b.x - a.x),
      mx: (a.x + b.x) / 2,
      my: (a.y + b.y) / 2,
      twist: 0,
      rotating: false,
      rotated: false,
    };
  }

  private pairMove(t: number, out: GestureEvent[]): void {
    const pr = this.pair!;
    const [a, b] = this.fingers as [Finger, Finger];
    const mx = (a.x + b.x) / 2;
    const my = (a.y + b.y) / 2;
    const dist = Math.max(1, Math.hypot(b.x - a.x, b.y - a.y));
    const angle = Math.atan2(b.y - a.y, b.x - a.x);
    if (mx !== pr.mx || my !== pr.my) {
      out.push({ type: 'pan', px: pr.mx, py: pr.my, x: mx, y: my, dt: Math.max(MIN_PAN_DT, (t - this.lastPanAt) / 1000) });
      this.lastPanAt = t;
    }
    const scale = dist / pr.dist;
    if (Math.abs(scale - 1) > 1e-4) out.push({ type: 'pinch', scale, x: mx, y: my });
    const d = wrapAngle(angle - pr.angle);
    if (pr.rotating) {
      if (d !== 0) out.push({ type: 'rotate', dAngle: d, x: mx, y: my });
    } else {
      pr.twist += d;
      if (Math.abs(pr.twist) > this.cfg.twistThreshold) {
        // unlock: apply only the twist beyond the threshold, so the view doesn't jump
        pr.rotating = true;
        pr.rotated = true;
        out.push({ type: 'rotate', dAngle: pr.twist - Math.sign(pr.twist) * this.cfg.twistThreshold, x: mx, y: my });
      }
    }
    pr.mx = mx;
    pr.my = my;
    pr.dist = dist;
    pr.angle = angle;
  }
}
