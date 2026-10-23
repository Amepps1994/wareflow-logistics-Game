/**
 * Where something can stand on the warehouse floor without being in anyone's way: off every forklift route (the
 * nav graph's edges, a forklift's width either side), off every walkway inside (the walk graph's edges, a person's
 * width either side) and off the sort stands. The conveyors' legs and the hub's dressing ask it before they are
 * placed, so nothing drawn stands where a forklift drives or someone walks. From the layout alone; cached per layout.
 */
import { walkGraph } from '../layout/walkways';
import type { SiteLayout } from '../layout/siteLayout';

interface Run {
  ax: number;
  az: number;
  bx: number;
  bz: number;
  /** Half the width kept clear either side of the run. */
  half: number;
}

/** A forklift's half width with room to pass, and a person's. */
const FORKLIFT_HALF = 1.3;
const WALKER_HALF = 0.6;

const cache = new Map<string, Run[]>();

function runsOf(L: SiteLayout): Run[] {
  const hit = cache.get(L.signature);
  if (hit) return hit;
  const runs: Run[] = [];
  const seen = new Set<string>();
  // (a zone with no way in from the cross aisle is no forklift's: the hub's chute bank keeps its nodes for the slots)
  const driven = (n: { zone: string; entry: string | null }) => n.zone === 'main' || n.entry !== null;
  for (const [a, outs] of Object.entries(L.adj)) {
    const p = L.nodes[a];
    if (!p || !driven(p)) continue;
    for (const { to } of outs) {
      const key = a < to ? `${a}|${to}` : `${to}|${a}`;
      const q = L.nodes[to];
      if (!q || !driven(q) || seen.has(key)) continue;
      seen.add(key);
      runs.push({ ax: p.x, az: p.z, bx: q.x, bz: q.z, half: FORKLIFT_HALF });
    }
  }
  const g = walkGraph(L);
  for (const [a, outs] of Object.entries(g.adj)) {
    if (!g.indoor.has(a)) continue;
    const p = g.nodes[a]!;
    for (const b of outs) {
      const key = a < b ? `w${a}|${b}` : `w${b}|${a}`;
      if (seen.has(key) || !g.indoor.has(b)) continue;
      seen.add(key);
      const q = g.nodes[b]!;
      runs.push({ ax: p.x, az: p.z, bx: q.x, bz: q.z, half: WALKER_HALF });
    }
  }
  for (const st of L.sortStands) runs.push({ ax: st.x, az: st.z, bx: st.x, bz: st.z, half: WALKER_HALF });
  if (cache.size > 16) cache.clear();
  cache.set(L.signature, runs);
  return runs;
}

/** Distance from (x, z) to the segment of a run. */
function distTo(r: Run, x: number, z: number): number {
  const dx = r.bx - r.ax;
  const dz = r.bz - r.az;
  const len2 = dx * dx + dz * dz;
  const t = len2 > 1e-9 ? Math.max(0, Math.min(1, ((x - r.ax) * dx + (z - r.az) * dz) / len2)) : 0;
  return Math.hypot(x - (r.ax + dx * t), z - (r.az + dz * t));
}

/** Is a footprint of radius `r` at (x, z) clear of every forklift route, walkway and sort stand? */
export function floorClear(L: SiteLayout, x: number, z: number, r = 0.15): boolean {
  for (const run of runsOf(L)) if (distTo(run, x, z) < run.half + r) return false;
  return true;
}
