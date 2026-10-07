/**
 * Forklift navigation over the warehouse lane graph.
 *
 * The graph is a handful of lanes: one shared east–west cross aisle ("main"),
 * and dead-end spurs for dock lanes, rack aisles, the charging lane, cold room
 * and hazard cage. A* with a straight-line heuristic is plenty for ~150 nodes.
 *
 * Narrow spurs are guarded by zone locks (see forkliftSystem): only one
 * forklift may be inside a dock lane or rack aisle at a time, and nobody ever
 * waits for a lock while holding another one, so the scheme cannot deadlock.
 */
import type { Vec2 } from '../../types/game';
import type { NavNode, SiteLayout } from '../layout/siteLayout';

interface OpenItem {
  id: string;
  f: number;
}

export function findPath(layout: SiteLayout, from: string, to: string): string[] | null {
  if (from === to) return [from];
  const { nodes, adj } = layout;
  const goal = nodes[to];
  if (!goal || !nodes[from]) return null;
  const g: Record<string, number> = { [from]: 0 };
  const came: Record<string, string> = {};
  const open: OpenItem[] = [{ id: from, f: 0 }];
  const closed = new Set<string>();
  while (open.length) {
    // small graph: linear scan for the best node is fine
    let bi = 0;
    for (let i = 1; i < open.length; i++) if (open[i]!.f < open[bi]!.f) bi = i;
    const cur = open.splice(bi, 1)[0]!;
    if (cur.id === to) {
      const path = [to];
      let c = to;
      while (came[c]) {
        c = came[c]!;
        path.push(c);
      }
      return path.reverse();
    }
    if (closed.has(cur.id)) continue;
    closed.add(cur.id);
    for (const e of adj[cur.id] ?? []) {
      if (closed.has(e.to)) continue;
      const ng = g[cur.id]! + e.cost;
      if (ng < (g[e.to] ?? Infinity)) {
        g[e.to] = ng;
        came[e.to] = cur.id;
        const n = nodes[e.to]!;
        open.push({ id: e.to, f: ng + Math.hypot(n.x - goal.x, n.z - goal.z) });
      }
    }
  }
  return null;
}

/** Nearest graph node to a position (optionally restricted to a zone). */
export function nearestNode(layout: SiteLayout, x: number, z: number, zone?: string): NavNode {
  let best: NavNode | null = null;
  let bd = Infinity;
  for (const n of Object.values(layout.nodes)) {
    if (zone && n.zone !== zone) continue;
    const d = (n.x - x) ** 2 + (n.z - z) ** 2;
    if (d < bd) {
      bd = d;
      best = n;
    }
  }
  return best ?? Object.values(layout.nodes)[0]!;
}

/** Zones that only one forklift may occupy at a time. */
export function isLockedZone(zone: string): boolean {
  return zone.startsWith('dock:') || zone.startsWith('aisle:') || zone === 'cold' || zone === 'hazard';
}

/**
 * Turn a node path into a drivable polyline. Segments on the shared cross aisle
 * are shifted to the right-hand side of travel so forklifts going opposite ways
 * pass each other instead of meeting head-on.
 */
export function nodesToPolyline(layout: SiteLayout, ids: string[], laneOffset: number): Vec2[] {
  const out: Vec2[] = [];
  for (let i = 0; i < ids.length; i++) {
    const n = layout.nodes[ids[i]!]!;
    let ox = 0;
    let oz = 0;
    if (n.zone === 'main') {
      const next = i + 1 < ids.length ? layout.nodes[ids[i + 1]!]! : null;
      const prev = i > 0 ? layout.nodes[ids[i - 1]!]! : null;
      let dx = 0;
      let dz = 0;
      if (next && next.zone === 'main') {
        dx = next.x - n.x;
        dz = next.z - n.z;
      } else if (prev && prev.zone === 'main') {
        dx = n.x - prev.x;
        dz = n.z - prev.z;
      }
      const l = Math.hypot(dx, dz);
      if (l > 1e-6) {
        // right-hand side of the travel direction
        ox = (-dz / l) * laneOffset;
        oz = (dx / l) * laneOffset;
      }
    }
    out.push({ x: n.x + ox, z: n.z + oz });
  }
  return out.filter((p, i) => i === 0 || Math.hypot(p.x - out[i - 1]!.x, p.z - out[i - 1]!.z) > 0.01);
}
