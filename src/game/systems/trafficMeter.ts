/**
 * The forklift traffic meter behind the heat map: once a sim second it reads, for every lane a forklift has to itself
 * (each rack aisle, each dock door's lane, the sorting area, the cold room, the hazard cage) and for the cross aisle in
 * three stretches, whether a forklift is in it, how many queue for it, how many jobs it holds back, and how many went in;
 * the readings go into ten-game-minute buckets, the last six game hours kept (TRAFFIC).
 *
 * Passive: nothing in the simulation reads the record, and reading it draws no random number, so a game plays the same
 * with or without it (the multi-day suite is byte-identical). Bounded: the zones are the layout's, the buckets a fixed
 * number, whatever the length of the career. A paused game reads nothing; a loaded game carries on from its record.
 */
import type { GameState, TrafficBucket, TrafficRecord } from '../../types/game';
import { BUILDING, INTERIOR, getLayout, type SiteLayout } from '../layout/siteLayout';
import type { SimContext } from '../simulation/context';
import { isLockedZone } from '../pathfinding/navGraph';

export const TRAFFIC = {
  /** Sim seconds in a bucket (ten game minutes). */
  bucketSeconds: 60,
  /** Buckets kept: six game hours. */
  keep: 36,
  /** Half the cross aisle's width, for the stretches' areas and who is on them (m). */
  crossHalf: 1.6,
};

export type TrafficZoneKind = 'aisle' | 'dock' | 'sort' | 'hold' | 'cold' | 'hazard' | 'charge' | 'cross';

export interface TrafficZone {
  id: string;
  label: string;
  kind: TrafficZoneKind;
  /** Its floor area (for the overlay), padded to the lane's width. */
  x0: number;
  x1: number;
  z0: number;
  z1: number;
}

export function emptyTraffic(): TrafficRecord {
  return { buckets: [], holders: {} };
}

const LANE_HALF = 1.25;

function labelOf(id: string): { label: string; kind: TrafficZoneKind } {
  if (id.startsWith('aisle:')) return { label: `Aisle ${id.slice(7)}`, kind: 'aisle' };
  if (id.startsWith('dock:')) return { label: `Dock ${id.slice(6)} lane`, kind: 'dock' };
  if (id === 'sort') return { label: 'Sorting area', kind: 'sort' };
  if (id === 'sort2') return { label: 'Sorting area, east lane', kind: 'sort' };
  if (id === 'hold') return { label: 'Holding strip', kind: 'hold' };
  if (id === 'cold') return { label: 'Cold room', kind: 'cold' };
  if (id === 'hazard') return { label: 'Hazard cage', kind: 'hazard' };
  return { label: id, kind: 'charge' };
}

const zoneCache = new Map<string, TrafficZone[]>();

/**
 * The zones of a layout: every lockable lane (the nav graph's zones, bounded by their nodes and padded to a lane's
 * width) and the cross aisle in three stretches, west to east. Ids are the lanes' own ('aisle:A2', 'dock:D1', 'sort')
 * and 'cross:W', 'cross:M', 'cross:E', the same on every site and in every save.
 */
export function trafficZones(L: SiteLayout): TrafficZone[] {
  const hit = zoneCache.get(L.signature);
  if (hit) return hit;
  const bounds = new Map<string, { x0: number; x1: number; z0: number; z1: number }>();
  let cx0 = Infinity;
  let cx1 = -Infinity;
  for (const n of Object.values(L.nodes)) {
    if (n.zone === 'main') {
      cx0 = Math.min(cx0, n.x);
      cx1 = Math.max(cx1, n.x);
      continue;
    }
    // lanes a forklift has to itself only (the charger lane and parking are open to all)
    if (!isLockedZone(n.zone)) continue;
    const b = bounds.get(n.zone) ?? { x0: Infinity, x1: -Infinity, z0: Infinity, z1: -Infinity };
    b.x0 = Math.min(b.x0, n.x);
    b.x1 = Math.max(b.x1, n.x);
    b.z0 = Math.min(b.z0, n.z);
    b.z1 = Math.max(b.z1, n.z);
    bounds.set(n.zone, b);
  }
  const out: TrafficZone[] = [];
  for (const [id, b] of [...bounds].sort((a, c) => (a[0] < c[0] ? -1 : 1))) {
    // stop a lane at the cross aisle's edge, so the two never overlap on the floor
    const cz = INTERIOR.crossZ;
    let z0 = b.z0 - LANE_HALF;
    let z1 = b.z1 + LANE_HALF;
    if (z1 > cz - TRAFFIC.crossHalf && z0 < cz - TRAFFIC.crossHalf) z1 = Math.min(z1, cz - TRAFFIC.crossHalf);
    if (z0 < cz + TRAFFIC.crossHalf && z1 > cz + TRAFFIC.crossHalf) z0 = Math.max(z0, cz + TRAFFIC.crossHalf);
    out.push({ id, ...labelOf(id), x0: b.x0 - LANE_HALF, x1: b.x1 + LANE_HALF, z0, z1 });
  }
  if (Number.isFinite(cx0)) {
    const x0 = Math.max(cx0, BUILDING.x0);
    const x1 = Math.min(cx1, BUILDING.x1);
    const third = (x1 - x0) / 3;
    const names = [
      ['cross:W', 'Cross aisle, west'],
      ['cross:M', 'Cross aisle, middle'],
      ['cross:E', 'Cross aisle, east'],
    ] as const;
    names.forEach(([id, label], k) => out.push({ id, label, kind: 'cross', x0: x0 + k * third, x1: x0 + (k + 1) * third, z0: INTERIOR.crossZ - TRAFFIC.crossHalf, z1: INTERIOR.crossZ + TRAFFIC.crossHalf }));
  }
  if (zoneCache.size > 32) zoneCache.clear();
  zoneCache.set(L.signature, out);
  return out;
}

/** The bucket the reading at this sim time goes in (made, and the oldest dropped, when a new one starts). */
function bucketFor(rec: TrafficRecord, time: number): TrafficBucket {
  const at = Math.floor(time / TRAFFIC.bucketSeconds);
  const last = rec.buckets[rec.buckets.length - 1];
  if (last && last.at === at) return last;
  const b: TrafficBucket = { at, secs: 0, zones: {} };
  rec.buckets.push(b);
  if (rec.buckets.length > TRAFFIC.keep) rec.buckets.splice(0, rec.buckets.length - TRAFFIC.keep);
  return b;
}

/** Once a sim second: read every zone into the current bucket. */
export function trafficSystem(ctx: SimContext): void {
  const { s } = ctx;
  if (s.tick % 30 !== 0) return;
  const rec = (s.traffic ??= emptyTraffic());
  const zones = trafficZones(getLayout(s));
  const b = bucketFor(rec, s.time);
  b.secs++;
  const add = (id: string, held: number, queued: number, jobs: number, went: number) => {
    const z = (b.zones[id] ??= [0, 0, 0, 0]);
    z[0] += held;
    z[1] += queued;
    z[2] += jobs;
    z[3] += went;
  };
  // jobs each lane holds back, and who queues for which lane
  const jobs: Record<string, number> = {};
  for (const t of Object.values(s.tasks)) if (t.status === 'pending' && t.heldBy) jobs[t.heldBy] = (jobs[t.heldBy] ?? 0) + 1;
  const queued: Record<string, number> = {};
  const cross = { W: [0, 0], M: [0, 0], E: [0, 0] } as Record<'W' | 'M' | 'E', [number, number]>;
  const crossZones = zones.filter((z) => z.kind === 'cross');
  for (const f of Object.values(s.forklifts)) {
    if (f.waitingFor) queued[f.waitingFor] = (queued[f.waitingFor] ?? 0) + 1;
    if (Math.abs(f.z - INTERIOR.crossZ) > TRAFFIC.crossHalf) continue;
    const seg = crossZones.find((z) => f.x >= z.x0 && f.x < z.x1);
    if (!seg) continue;
    const c = cross[seg.id.slice(6) as 'W' | 'M' | 'E'];
    c[0] = 1;
    // held up on the cross aisle: by traffic, or at a junction box
    if (f.status === 'blocked' || f.junctionWait) c[1]++;
  }
  for (const z of zones) {
    if (z.kind === 'cross') {
      const c = cross[z.id.slice(6) as 'W' | 'M' | 'E'];
      add(z.id, c[0], c[1], 0, 0);
      continue;
    }
    const holder = s.locks[z.id];
    const went = holder && rec.holders[z.id] !== holder ? 1 : 0;
    if (holder) rec.holders[z.id] = holder;
    else delete rec.holders[z.id];
    add(z.id, holder ? 1 : 0, queued[z.id] ?? 0, jobs[z.id] ?? 0, went);
  }
}

/** A traffic record read back from a save: well-formed buckets only, no more than TRAFFIC.keep. */
export function readTraffic(raw: unknown): TrafficRecord {
  const out = emptyTraffic();
  if (!raw || typeof raw !== 'object') return out;
  const r = raw as Partial<TrafficRecord>;
  const num = (v: unknown) => typeof v === 'number' && Number.isFinite(v);
  if (Array.isArray(r.buckets)) {
    for (const b of r.buckets) {
      if (!b || !num(b.at) || !num(b.secs) || !b.zones || typeof b.zones !== 'object') continue;
      const zones: TrafficBucket['zones'] = {};
      for (const [id, v] of Object.entries(b.zones)) if (Array.isArray(v) && v.length === 4 && v.every(num)) zones[id] = [v[0], v[1], v[2], v[3]];
      out.buckets.push({ at: b.at, secs: b.secs, zones });
    }
    out.buckets.sort((a, c) => a.at - c.at);
    if (out.buckets.length > TRAFFIC.keep) out.buckets.splice(0, out.buckets.length - TRAFFIC.keep);
  }
  if (r.holders && typeof r.holders === 'object') for (const [k, v] of Object.entries(r.holders)) if (typeof v === 'string') out.holders[k] = v;
  return out;
}

/** Sum of a zone's readings over buckets [from, to) counted back from the newest (0 = the one filling now). */
export function trafficSum(s: GameState, zone: string, back: number, span: number): { secs: number; held: number; queued: number; jobs: number; went: number } {
  const bs = s.traffic?.buckets ?? [];
  const sum = { secs: 0, held: 0, queued: 0, jobs: 0, went: 0 };
  for (let k = bs.length - 1 - back; k >= Math.max(0, bs.length - back - span); k--) {
    const b = bs[k]!;
    sum.secs += b.secs;
    const z = b.zones[zone];
    if (!z) continue;
    sum.held += z[0];
    sum.queued += z[1];
    sum.jobs += z[2];
    sum.went += z[3];
  }
  return sum;
}
