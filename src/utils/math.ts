import type { Vec2 } from '../types/game';

export const TAU = Math.PI * 2;

export const clamp = (v: number, lo: number, hi: number) => (v < lo ? lo : v > hi ? hi : v);
export const lerp = (a: number, b: number, t: number) => a + (b - a) * t;
export const smoothstep = (e0: number, e1: number, x: number) => {
  const t = clamp((x - e0) / (e1 - e0), 0, 1);
  return t * t * (3 - 2 * t);
};

export const dist = (a: Vec2, b: Vec2) => Math.hypot(a.x - b.x, a.z - b.z);
export const dist2 = (a: Vec2, b: Vec2) => (a.x - b.x) ** 2 + (a.z - b.z) ** 2;
export const v2 = (x: number, z: number): Vec2 => ({ x, z });
export const add = (a: Vec2, b: Vec2): Vec2 => ({ x: a.x + b.x, z: a.z + b.z });
export const sub = (a: Vec2, b: Vec2): Vec2 => ({ x: a.x - b.x, z: a.z - b.z });
export const scale = (a: Vec2, s: number): Vec2 => ({ x: a.x * s, z: a.z * s });
export const len = (a: Vec2) => Math.hypot(a.x, a.z);
export const norm = (a: Vec2): Vec2 => {
  const l = Math.hypot(a.x, a.z);
  return l > 1e-9 ? { x: a.x / l, z: a.z / l } : { x: 1, z: 0 };
};
export const dot = (a: Vec2, b: Vec2) => a.x * b.x + a.z * b.z;
/** Direction vector for a heading (0 = +x/east, π/2 = +z/south). */
export const dir = (heading: number): Vec2 => ({ x: Math.cos(heading), z: Math.sin(heading) });
export const headingOf = (v: Vec2) => Math.atan2(v.z, v.x);

/** Wrap an angle to (-π, π]. */
export function wrapAngle(a: number): number {
  let r = a % TAU;
  if (r <= -Math.PI) r += TAU;
  else if (r > Math.PI) r -= TAU;
  return r;
}

export function angleDiff(from: number, to: number): number {
  return wrapAngle(to - from);
}

/** Rotate `from` towards `to` by at most `maxStep` radians. */
export function approachAngle(from: number, to: number, maxStep: number): number {
  const d = angleDiff(from, to);
  if (Math.abs(d) <= maxStep) return to;
  return wrapAngle(from + Math.sign(d) * maxStep);
}

export function lerpAngle(a: number, b: number, t: number): number {
  return a + angleDiff(a, b) * t;
}

/** Exponential smoothing factor for frame-rate independent damping. */
export const damp = (lambda: number, dt: number) => 1 - Math.exp(-lambda * dt);

/** Cumulative arc lengths of a polyline. */
export function cumulative(path: Vec2[]): number[] {
  const out = [0];
  for (let i = 1; i < path.length; i++) out.push(out[i - 1]! + dist(path[i - 1]!, path[i]!));
  return out;
}

/** Point and tangent at arc length `s` along a polyline. */
export function sampleAt(path: Vec2[], cum: number[], s: number): { p: Vec2; t: Vec2; i: number } {
  const total = cum[cum.length - 1]!;
  if (path.length < 2) return { p: { ...path[0]! }, t: { x: 1, z: 0 }, i: 0 };
  const ss = clamp(s, 0, total);
  // binary search the segment
  let lo = 0;
  let hi = cum.length - 1;
  while (hi - lo > 1) {
    const mid = (lo + hi) >> 1;
    if (cum[mid]! <= ss) lo = mid;
    else hi = mid;
  }
  const a = path[lo]!;
  const b = path[hi]!;
  const segLen = cum[hi]! - cum[lo]! || 1e-6;
  const t = (ss - cum[lo]!) / segLen;
  return { p: { x: lerp(a.x, b.x, t), z: lerp(a.z, b.z, t) }, t: norm(sub(b, a)), i: lo };
}

/** The stretch of a polyline between arc lengths `from` and `to` (ends interpolated). */
export function subPath(path: Vec2[], cum: number[], from: number, to: number): Vec2[] {
  const total = cum[cum.length - 1] ?? 0;
  const a = clamp(from, 0, total);
  const b = clamp(to, a, total);
  const out: Vec2[] = [sampleAt(path, cum, a).p];
  for (let i = 0; i < path.length; i++) if (cum[i]! > a + 1e-6 && cum[i]! < b - 1e-6) out.push({ ...path[i]! });
  out.push(sampleAt(path, cum, b).p);
  return out;
}

/** Curvature-ish measure: turning angle within the next `ahead` metres. */
export function turnAhead(path: Vec2[], cum: number[], s: number, ahead: number): number {
  const a = sampleAt(path, cum, s).t;
  const b = sampleAt(path, cum, s + ahead).t;
  return Math.abs(angleDiff(headingOf(a), headingOf(b)));
}

/** Cubic Bézier sampled into a polyline. */
export function bezier(p0: Vec2, p1: Vec2, p2: Vec2, p3: Vec2, segments = 20): Vec2[] {
  const out: Vec2[] = [];
  for (let i = 0; i <= segments; i++) {
    const t = i / segments;
    const u = 1 - t;
    out.push({
      x: u * u * u * p0.x + 3 * u * u * t * p1.x + 3 * u * t * t * p2.x + t * t * t * p3.x,
      z: u * u * u * p0.z + 3 * u * u * t * p1.z + 3 * u * t * t * p2.z + t * t * t * p3.z,
    });
  }
  return out;
}

/**
 * Round the corners of a polyline with circular-ish fillets (quadratic Bézier
 * through each corner). `radius` is the distance trimmed from each side of a corner.
 */
export function filletPath(points: Vec2[], radius: number, segments = 6): Vec2[] {
  if (points.length < 3) return points.map((p) => ({ ...p }));
  const out: Vec2[] = [{ ...points[0]! }];
  for (let i = 1; i < points.length - 1; i++) {
    const prev = points[i - 1]!;
    const cur = points[i]!;
    const next = points[i + 1]!;
    const dIn = dist(prev, cur);
    const dOut = dist(cur, next);
    const r = Math.min(radius, dIn * 0.5, dOut * 0.5);
    const a = sub(cur, scale(norm(sub(cur, prev)), r));
    const b = add(cur, scale(norm(sub(next, cur)), r));
    const turn = Math.abs(angleDiff(headingOf(sub(cur, prev)), headingOf(sub(next, cur))));
    if (r < 0.05 || turn < 0.02) {
      out.push({ ...cur });
      continue;
    }
    for (let k = 0; k <= segments; k++) {
      const t = k / segments;
      const u = 1 - t;
      out.push({ x: u * u * a.x + 2 * u * t * cur.x + t * t * b.x, z: u * u * a.z + 2 * u * t * cur.z + t * t * b.z });
    }
  }
  out.push({ ...points[points.length - 1]! });
  // drop near-duplicate points
  return out.filter((p, i) => i === 0 || dist(p, out[i - 1]!) > 0.02);
}

/** Distance from point p to segment ab. */
export function pointSegDist(p: Vec2, a: Vec2, b: Vec2): number {
  const ab = sub(b, a);
  const l2 = ab.x * ab.x + ab.z * ab.z;
  const t = l2 > 0 ? clamp(dot(sub(p, a), ab) / l2, 0, 1) : 0;
  return dist(p, { x: a.x + ab.x * t, z: a.z + ab.z * t });
}

/** Minimum distance between segments ab and cd. */
export function segSegDist(a: Vec2, b: Vec2, c: Vec2, d: Vec2): number {
  return Math.min(pointSegDist(a, c, d), pointSegDist(b, c, d), pointSegDist(c, a, b), pointSegDist(d, a, b));
}

/** An oriented rectangle: centre, unit axis along its length, half length and half width. */
export interface Box {
  c: Vec2;
  u: Vec2;
  hl: number;
  hw: number;
}

/** Rectangles covering a vehicle outline given as a chain of points (bumper to bumper), `hw` either side. */
export function chainBoxes(chain: Vec2[], hw: number): Box[] {
  const out: Box[] = [];
  for (let i = 1; i < chain.length; i++) {
    const a = chain[i - 1]!;
    const b = chain[i]!;
    const dx = a.x - b.x;
    const dz = a.z - b.z;
    const l = Math.hypot(dx, dz) || 1e-6;
    out.push({ c: { x: (a.x + b.x) / 2, z: (a.z + b.z) / 2 }, u: { x: dx / l, z: dz / l }, hl: l / 2, hw });
  }
  return out;
}

/** A rectangle `length` long whose front edge is at `front`, facing `u`. */
export function boxBehind(front: Vec2, u: Vec2, length: number, hw: number): Box {
  return { c: { x: front.x - (u.x * length) / 2, z: front.z - (u.z * length) / 2 }, u, hl: length / 2, hw };
}

function boxRadius(b: Box, ax: Vec2): number {
  return Math.abs(b.u.x * ax.x + b.u.z * ax.z) * b.hl + Math.abs(-b.u.z * ax.x + b.u.x * ax.z) * b.hw;
}

/**
 * Clearance between two rectangles along their best separating axis: positive
 * when apart (a lower bound on the true gap), negative when they overlap.
 */
export function boxGap(a: Box, b: Box): number {
  const dx = b.c.x - a.c.x;
  const dz = b.c.z - a.c.z;
  let best = -Infinity;
  const axes = [a.u, { x: -a.u.z, z: a.u.x }, b.u, { x: -b.u.z, z: b.u.x }];
  for (const ax of axes) {
    const sep = Math.abs(dx * ax.x + dz * ax.z) - boxRadius(a, ax) - boxRadius(b, ax);
    if (sep > best) best = sep;
  }
  return best;
}

/**
 * Drag `follower` behind `leader` at distance `len` (a tractrix). `leaderDir` is
 * the leader's direction of travel; `kappa` adds alignment beyond the plain
 * tractrix so trailers and axles straighten out a little faster than physics would.
 */
export function dragFollower(leader: Vec2, follower: Vec2, len: number, leaderDir: Vec2, kappa: number, ds: number): Vec2 {
  let ux = follower.x - leader.x;
  let uz = follower.z - leader.z;
  const d = Math.hypot(ux, uz) || 1e-6;
  ux /= d;
  uz /= d;
  const k = 1 - Math.exp((-kappa * ds) / len);
  ux += (-leaderDir.x - ux) * k;
  uz += (-leaderDir.z - uz) * k;
  const l = Math.hypot(ux, uz) || 1e-6;
  return { x: leader.x + (ux / l) * len, z: leader.z + (uz / l) * len };
}
