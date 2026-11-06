/**
 * State invariants shared by the tests and the traffic check
 * (scripts/traffic.ts): lane locks, pallet locations, task ownership,
 * chargers and finite numbers. Each returns a list of readable violations.
 */
import type { Forklift, GameState } from '../src/types/game';
import { FORKLIFT } from '../src/game/config/balance';

export function lockViolations(s: GameState): string[] {
  const out: string[] = [];
  for (const [zone, holder] of Object.entries(s.locks)) {
    const f = s.forklifts[holder];
    if (!f) out.push(`${zone} is held by ${holder}, which does not exist`);
    else if (!f.locks.includes(zone)) out.push(`${zone} is held by ${holder}, which does not know it`);
  }
  const held = new Map<string, string>();
  for (const f of Object.values(s.forklifts)) {
    for (const z of f.locks) {
      if (s.locks[z] !== f.id) out.push(`${f.id} thinks it holds ${z}, held by ${s.locks[z] ?? 'nobody'}`);
      if (held.has(z) && held.get(z) !== f.id) out.push(`${z} is held by both ${held.get(z)} and ${f.id}`);
      held.set(z, f.id);
    }
  }
  return out;
}

export function palletViolations(s: GameState): string[] {
  const out: string[] = [];
  for (const p of Object.values(s.pallets)) {
    const loc = p.loc;
    if (loc.kind === 'slot') {
      if (s.slots[loc.slotId]?.palletId !== p.id) out.push(`${p.id} is in ${loc.slotId}, which holds ${s.slots[loc.slotId]?.palletId ?? 'nothing'}`);
    } else if (loc.kind === 'truck') {
      const t = s.trucks[loc.truckId];
      if (!t) out.push(`${p.id} is on ${loc.truckId}, which does not exist`);
      else if (t.cargo.filter((x) => x === p.id).length !== 1) out.push(`${p.id} is on ${loc.truckId} ${t.cargo.filter((x) => x === p.id).length} times`);
    } else if (loc.kind === 'forklift') {
      if (s.forklifts[loc.forkliftId]?.carried !== p.id) out.push(`${p.id} is on ${loc.forkliftId}, which carries ${s.forklifts[loc.forkliftId]?.carried ?? 'nothing'}`);
    } else if (loc.kind === 'staff') {
      const m = s.staff[loc.memberId];
      const inTrain = m?.train?.find((t) => t.id === p.id);
      if (m?.pushing !== p.id && !inTrain) out.push(`${p.id} is pushed by ${loc.memberId}, who pushes ${m?.pushing ?? 'nothing'}`);
      const to = m?.pushing === p.id ? m.pushTo : inTrain?.to;
      if (to && s.slots[to]?.reservedBy !== `push:${m!.id}`) out.push(`${p.id} is on its way to ${to}, which is held for ${s.slots[to]?.reservedBy ?? 'nobody'}`);
    } else if (loc.kind === 'conveyor') {
      if (!s.docks[loc.dockId]?.conveyor) out.push(`${p.id} is on the conveyor from ${loc.dockId}, which has none`);
      if (loc.lane && s.slots[loc.lane]?.reservedBy !== `belt:${p.id}`) out.push(`${p.id} is heading for ${loc.lane}, which is held for ${s.slots[loc.lane]?.reservedBy ?? 'nobody'}`);
      if (!Number.isFinite(loc.s) || loc.s < 0) out.push(`${p.id} is ${loc.s} m along ${loc.seg}`);
    }
    if (p.taskId && !s.tasks[p.taskId]) out.push(`${p.id} is reserved by ${p.taskId}, which no longer exists`);
  }
  for (const [id, st] of Object.entries(s.slots)) {
    if (!st.palletId) continue;
    const p = s.pallets[st.palletId];
    if (!p || p.loc.kind !== 'slot' || p.loc.slotId !== id) out.push(`${id} holds ${st.palletId}, which is elsewhere`);
  }
  for (const t of Object.values(s.trucks)) {
    for (const pid of t.cargo) {
      const p = s.pallets[pid];
      if (!p || p.loc.kind !== 'truck' || p.loc.truckId !== t.id) out.push(`${t.id} carries ${pid}, which is elsewhere`);
    }
  }
  for (const f of Object.values(s.forklifts)) {
    if (!f.carried) continue;
    const p = s.pallets[f.carried];
    if (!p || p.loc.kind !== 'forklift' || p.loc.forkliftId !== f.id) out.push(`${f.id} carries ${f.carried}, which is elsewhere`);
  }
  return out;
}

export function taskViolations(s: GameState): string[] {
  const out: string[] = [];
  for (const t of Object.values(s.tasks)) {
    if (t.status !== 'active') continue;
    const f = t.forkliftId ? s.forklifts[t.forkliftId] : undefined;
    if (!f || f.taskId !== t.id) out.push(`active ${t.type} ${t.id} belongs to ${t.forkliftId ?? 'nobody'}, which works on ${f?.taskId ?? 'nothing'}`);
  }
  for (const f of Object.values(s.forklifts)) {
    if (!f.taskId) continue;
    const t = s.tasks[f.taskId];
    if (!t || t.forkliftId !== f.id || t.status !== 'active') out.push(`${f.id} works on ${f.taskId}, which is ${t ? `${t.status} for ${t.forkliftId}` : 'gone'}`);
  }
  for (const [id, st] of Object.entries(s.slots)) {
    // a sort lane held for a cage on the conveyor, by that cage
    if (st.reservedBy?.startsWith('belt:')) {
      const p = s.pallets[st.reservedBy.slice(5)];
      if (p?.loc.kind !== 'conveyor' || p.loc.lane !== id) out.push(`${id} is held for ${st.reservedBy}, which is not heading for it`);
      continue;
    }
    if (st.reservedBy?.startsWith('push:')) {
      const m = s.staff[st.reservedBy.slice(5)];
      if (!m || (m.pushTo !== id && !m.train?.some((t) => t.to === id))) out.push(`${id} is held for ${st.reservedBy}, who is not pushing a cage to it`);
    } else if (st.reservedBy && !s.tasks[st.reservedBy]) out.push(`${id} is reserved by ${st.reservedBy}, which no longer exists`);
  }
  for (const c of Object.values(s.chargers)) {
    if (c.forkliftId && s.forklifts[c.forkliftId]?.chargerId !== c.id) out.push(`charger ${c.id} is held for ${c.forkliftId}, which is not using it`);
  }
  for (const f of Object.values(s.forklifts)) {
    if (f.chargerId && s.chargers[f.chargerId]?.forkliftId !== f.id) out.push(`${f.id} thinks it has charger ${f.chargerId}`);
  }
  return out;
}

export function numberViolations(s: GameState): string[] {
  const out: string[] = [];
  for (const f of Object.values(s.forklifts)) {
    for (const k of ['x', 'z', 'heading', 'speed', 'fork', 'battery', 'stepProgress'] as const) {
      if (!Number.isFinite(f[k])) out.push(`${f.id}.${k} is ${f[k]}`);
    }
    if (f.stepIndex < 0 || (f.steps.length && f.stepIndex > f.steps.length)) out.push(`${f.id} is at step ${f.stepIndex} of ${f.steps.length}`);
  }
  return out;
}

export function checkInvariants(s: GameState): string[] {
  return [...lockViolations(s), ...palletViolations(s), ...taskViolations(s), ...numberViolations(s)];
}

/**
 * How far two forklifts' bodies are inside one another (m): the least overlap along the separating axes of
 * their footprints, 0 when they do not touch. A few centimetres is a corner grazing a corner; half a metre
 * is one visibly inside the other.
 */
export function footprintDepth(a: Forklift, b: Forklift): number {
  if (Math.abs(a.x - b.x) > 5 || Math.abs(a.z - b.z) > 5) return 0;
  const pa = corners(a);
  const pb = corners(b);
  let depth = Infinity;
  for (const f of [a, b]) {
    for (const [ux, uz] of [
      [Math.cos(f.heading), Math.sin(f.heading)],
      [-Math.sin(f.heading), Math.cos(f.heading)],
    ] as const) {
      const ia = pa.map((p) => p.x * ux + p.z * uz);
      const ib = pb.map((p) => p.x * ux + p.z * uz);
      const d = Math.min(Math.max(...ia) - Math.min(...ib), Math.max(...ib) - Math.min(...ia));
      if (d <= 0) return 0;
      depth = Math.min(depth, d);
    }
  }
  return depth;
}

/** Corners of a forklift's body (forks and any load in front, counterweight behind), slightly inset. */
function corners(f: Forklift): { x: number; z: number }[] {
  const front = (f.carried ? FORKLIFT.bodyFront : FORKLIFT.bodyFront - 0.5) - 0.15;
  const rear = FORKLIFT.bodyRear - 0.15;
  const half = 0.5;
  const c = Math.cos(f.heading);
  const sn = Math.sin(f.heading);
  return [
    [front, half],
    [front, -half],
    [-rear, -half],
    [-rear, half],
  ].map(([a, b]) => ({ x: f.x + c * a! - sn * b!, z: f.z + sn * a! + c * b! }));
}

/** Do two forklifts' bodies overlap (separating axis test on their footprints)? */
export function footprintsOverlap(a: Forklift, b: Forklift): boolean {
  if (Math.abs(a.x - b.x) > 5 || Math.abs(a.z - b.z) > 5) return false;
  const pa = corners(a);
  const pb = corners(b);
  for (const poly of [pa, pb]) {
    for (let i = 0; i < 4; i++) {
      const p = poly[i]!;
      const q = poly[(i + 1) % 4]!;
      const nx = -(q.z - p.z);
      const nz = q.x - p.x;
      let amin = Infinity;
      let amax = -Infinity;
      let bmin = Infinity;
      let bmax = -Infinity;
      for (const v of pa) {
        const d = v.x * nx + v.z * nz;
        amin = Math.min(amin, d);
        amax = Math.max(amax, d);
      }
      for (const v of pb) {
        const d = v.x * nx + v.z * nz;
        bmin = Math.min(bmin, d);
        bmax = Math.max(bmax, d);
      }
      if (amax <= bmin || bmax <= amin) return false;
    }
  }
  return true;
}
