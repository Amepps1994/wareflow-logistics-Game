/**
 * Footprints: the rectangle on the ground (or floor) an entity occupies, used
 * for the selection, hover and order-preview rings. Pure functions of the
 * state and the interpolation factor between ticks.
 */
import type { EntityRef, GameState } from '../../types/game';
import { FLOOR_Y, LANES, dockDir, dockWallZ, dockX, type SiteLayout } from '../layout/siteLayout';
import { palletWorldPos, specOf } from '../simulation/helpers';
import { TRACTOR, tractorBody } from '../systems/yardSystem';
import { entityWorldPos } from '../ui-model/describe';
import type { Footprint } from './layers/markers';

/** A chain point interpolated between the previous and current tick. */
function lerpPoint(prev: { x: number; z: number } | undefined, cur: { x: number; z: number }, alpha: number): { x: number; z: number } {
  const a = prev ?? cur;
  return { x: a.x + (cur.x - a.x) * alpha, z: a.z + (cur.z - a.z) * alpha };
}

/** The box spanned by a front and rear point. */
function spanBox(front: { x: number; z: number }, rear: { x: number; z: number }, width: number): Footprint {
  return {
    x: (front.x + rear.x) / 2,
    z: (front.z + rear.z) / 2,
    y: 0,
    length: Math.hypot(front.x - rear.x, front.z - rear.z),
    width,
    heading: Math.atan2(front.z - rear.z, front.x - rear.x),
  };
}

export function footprintOf(s: GameState, L: SiteLayout, ref: EntityRef | null, alpha: number): Footprint | null {
  if (!ref) return null;
  switch (ref.kind) {
    case 'truck': {
      const t = s.trucks[ref.id];
      if (!t?.spawned || t.pts.length < 2) return null;
      const spec = specOf(t);
      const ip = (i: number) => lerpPoint(t.prevPts[i], t.pts[i]!, alpha);
      const n = t.pts.length;
      const f = ip(0);
      const f2 = ip(1);
      const r = ip(n - 1);
      const r2 = ip(n - 2);
      const fd = Math.atan2(f.z - f2.z, f.x - f2.x);
      const rd = Math.atan2(r.z - r2.z, r.x - r2.x);
      const front = { x: f.x + Math.cos(fd) * spec.frontOverhang, z: f.z + Math.sin(fd) * spec.frontOverhang };
      const rear = { x: r.x + Math.cos(rd) * spec.rearOverhang, z: r.z + Math.sin(rd) * spec.rearOverhang };
      return spanBox(front, rear, spec.width);
    }
    case 'staff': {
      const m = s.staff[ref.id];
      if (!m || m.status === 'offsite') return null;
      const f = m.post?.kind === 'forklift' && s.forklifts[m.post.id]?.driverId === m.id ? s.forklifts[m.post.id] : undefined;
      if (f) return footprintOf(s, L, { kind: 'forklift', id: f.id }, alpha);
      const x = m.prevX + (m.x - m.prevX) * alpha;
      const z = m.prevZ + (m.z - m.prevZ) * alpha;
      return { x, z, y: m.indoor ? FLOOR_Y : 0, length: 0.9, width: 0.9, heading: m.heading };
    }
    case 'tractor': {
      const y = s.yard.tractor;
      if (!y) return null;
      const body = tractorBody({ ...y, pts: [lerpPoint(y.prevPts[0], y.pts[0]!, alpha), lerpPoint(y.prevPts[1], y.pts[1]!, alpha)] });
      return spanBox(body[0]!, body[1]!, TRACTOR.width);
    }
    case 'forklift': {
      const f = s.forklifts[ref.id];
      if (!f) return null;
      const x = f.prevX + (f.x - f.prevX) * alpha;
      const z = f.prevZ + (f.z - f.prevZ) * alpha;
      return { x: x + Math.cos(f.heading) * 0.35, z: z + Math.sin(f.heading) * 0.35, y: FLOOR_Y, length: 3.3, width: 1.5, heading: f.heading };
    }
    case 'pallet': {
      const p = s.pallets[ref.id];
      if (!p) return null;
      const wp = palletWorldPos(s, L, p, alpha);
      if (!wp.visible) {
        // inside a truck: ring the truck
        const t = p.loc.kind === 'truck' ? s.trucks[p.loc.truckId] : undefined;
        return t ? footprintOf(s, L, { kind: 'truck', id: t.id }, alpha) : null;
      }
      return { x: wp.x, z: wp.z, y: wp.y, length: 1.3, width: 1.3, heading: wp.heading };
    }
    case 'dock':
      return { x: dockX(ref.id), z: dockWallZ(ref.id) + dockDir(ref.id) * 7.6, y: 0, length: 4.6, width: 15.6, heading: 0 };
    case 'slot': {
      const d = L.slots[ref.id];
      return d ? { x: d.x, z: d.z, y: d.y, length: 1.4, width: 1.5, heading: 0 } : null;
    }
    case 'stall': {
      const p = entityWorldPos(s, L, ref);
      return p ? { x: p.x, z: p.z, y: 0, length: 3.7, width: 15.6, heading: 0 } : null;
    }
    case 'charger': {
      const c = L.chargers.find((k) => k.id === ref.id);
      return c ? { x: c.x + 0.4, z: c.z, y: FLOOR_Y, length: 3, width: 2, heading: 0 } : null;
    }
    case 'warehouse':
      return {
        x: (L.building.x0 + L.building.x1) / 2,
        z: (L.building.z0 + L.building.z1) / 2,
        y: 0,
        length: L.building.x1 - L.building.x0,
        width: L.building.z1 - L.building.z0,
        heading: 0,
      };
    case 'gate':
      return { x: LANES.spine.x, z: LANES.gateZ, y: 0, length: 11, width: 7, heading: 0 };
    case 'shipment': {
      const sh = s.shipments[ref.id];
      return sh?.truckId ? footprintOf(s, L, { kind: 'truck', id: sh.truckId }, alpha) : null;
    }
    default:
      return null;
  }
}
