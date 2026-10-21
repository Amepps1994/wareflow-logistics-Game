/**
 * A read-only snapshot of one site, for tracing a quiet or stuck spell (scripts/career.ts `--trace`): what is booked
 * and when, the trucks by where they stand, each door, the outbound orders with their leave-by times and stock, the
 * waiting jobs and why they wait, the forklifts (battery, charger, driver), the staff on each role, and the day's
 * completions. It reads the state and changes nothing (no random draw, no new entity), so a traced run plays exactly
 * as an untraced one.
 */
import type { GameState, TruckStatus } from '../../src/types/game';
import { leaveBy } from '../../src/game/simulation/helpers';
import { crewed } from '../../src/game/systems/staffSystem';
import { clockString, gameMinutes } from '../../src/utils/format';

const WHERE: Partial<Record<TruckStatus, string>> = {
  scheduled: 'booked',
  delayed: 'booked',
  approaching: 'road',
  waitingAtGate: 'gate',
  queued: 'yard',
  movingToDock: 'toDoor',
  docking: 'toDoor',
  loading: 'door',
  unloading: 'door',
  waiting: 'doorWait',
  leaving: 'leaving',
};

/** Game minutes from now to sim time `t` (negative: already passed). */
const minsTo = (s: GameState, t: number) => Math.round(gameMinutes(t - s.time));

/** The completion counters the career check watches: orders delivered plus trucks finished at a door today. */
export function completions(s: GameState): number {
  return s.progress.shipmentsCompleted + s.metrics.outboundTrucksToday + s.metrics.inboundTrucksToday;
}

export function snapshot(s: GameState): string[] {
  const out: string[] = [];
  const head = `${clockString(s.time)} d${s.day}`;
  // bookings: when each contract books its next delivery and order
  const booked = Object.values(s.contracts.active)
    .filter((c) => c.status === 'active')
    .map((c) => `${c.id} in ${minsTo(s, c.nextInAt)}m out ${minsTo(s, c.nextOutAt)}m (${c.terms.inPerDay}/${c.terms.outPerDay} a day)`);
  out.push(`${head} bookings: ${booked.join('; ') || 'no contracts'}`);
  // trucks by where they are, per direction
  const by: Record<string, number> = {};
  for (const t of Object.values(s.trucks)) {
    if (t.status === 'inTransit' || t.status === 'completed') continue;
    const w = WHERE[t.status] ?? t.status;
    const k = `${t.direction === 'inbound' ? 'in' : 'out'}:${t.spawned ? w : 'booked'}`;
    by[k] = (by[k] ?? 0) + 1;
  }
  out.push(`  trucks: ${Object.entries(by).sort().map(([k, n]) => `${k} ${n}`).join(', ') || 'none'}`);
  // trucks running late on the road (a traffic event or the weather pushed their arrival back)
  const late = Object.values(s.trucks).filter((t) => !t.spawned && (t.delayMinutes > 0 || (t.weatherMinutes ?? 0) > 0));
  if (late.length) out.push(`  late on the road: ${late.map((t) => `${t.id} ${t.direction} due in ${minsTo(s, t.eta)}m (+${t.delayMinutes}m traffic, +${t.weatherMinutes ?? 0}m weather)`).join('; ')}`);
  // each door
  const doors = Object.values(s.docks)
    .sort((a, b) => a.number - b.number)
    .map((d) => {
      const t = d.truckId ? s.trucks[d.truckId] : undefined;
      const mode = d.conveyor === 'fitted' ? 'in+belt' : d.mode;
      const at = t ? `${t.id} ${t.direction} ${t.status}${t.waitCause ? `(${t.waitCause})` : ''}` : 'free';
      return `D${d.number} ${mode} ${d.status} ${at}${d.queue.length ? ` q${d.queue.length}` : ''}`;
    });
  out.push(`  doors: ${doors.join(' | ')}`);
  // outbound orders on site or due, with what they still need
  const orders = Object.values(s.shipments)
    .filter((sh) => sh.type === 'outbound' && !['inTransit', 'delivered', 'cancelled'].includes(sh.status))
    .map((sh) => {
      const t = sh.truckId ? s.trucks[sh.truckId] : undefined;
      return `${sh.id} leave-by ${minsTo(s, leaveBy(sh))}m picked ${sh.picked}/${sh.totalPallets} loaded ${sh.loaded} short ${sh.short} truck ${t ? (t.spawned ? (WHERE[t.status] ?? t.status) : 'booked') : '-'}`;
    });
  out.push(`  orders: ${orders.join('; ') || 'none'}`);
  const deliveries = Object.values(s.shipments).filter((sh) => sh.type === 'inbound' && !['delivered', 'cancelled'].includes(sh.status));
  out.push(`  deliveries open: ${deliveries.length}${deliveries.length ? ` (${deliveries.map((sh) => `${sh.id} eta ${minsTo(s, sh.eta)}m ${sh.picked}/${sh.totalPallets}`).join('; ')})` : ''}`);
  // jobs waiting, by why, and the oldest
  const pending = Object.values(s.tasks).filter((k) => k.status === 'pending');
  const why: Record<string, number> = {};
  for (const k of pending) {
    const w = k.heldBy ? `held:${k.heldBy}` : k.blockedReason ? `blocked:${k.blockedReason.slice(0, 40)}` : 'free';
    const key = `${k.type} ${w}`;
    why[key] = (why[key] ?? 0) + 1;
  }
  const oldest = pending.reduce((m, k) => Math.max(m, s.time - k.createdAt), 0);
  const active = Object.values(s.tasks).filter((k) => k.status === 'active').length;
  out.push(`  jobs: ${active} under way, ${pending.length} waiting${pending.length ? ` (oldest ${Math.round(gameMinutes(oldest))}m: ${Object.entries(why).map(([k, n]) => `${k} ${n}`).join(', ')})` : ''}`);
  // the fleet
  const fl = Object.values(s.forklifts).map((f) => {
    const job = f.taskId ? s.tasks[f.taskId]?.type ?? '?' : '-';
    const bits = [`${f.id} ${f.status} ${Math.round(f.battery)}%`, f.chargerId ? `on ${f.chargerId}` : '', `job ${job}`, crewed(s, f) ? 'crewed' : 'no crew'];
    if (f.brokenUntil > s.time) bits.push('broken');
    if (f.waitingFor) bits.push(`waits ${f.waitingFor}`);
    return bits.filter(Boolean).join(' ');
  });
  out.push(`  forklifts: ${fl.join(' | ')}`);
  // staff by role on site
  const roles: Record<string, number> = {};
  for (const m of Object.values(s.staff)) if (m.status !== 'offsite') roles[`${m.role} ${m.status}`] = (roles[`${m.role} ${m.status}`] ?? 0) + 1;
  out.push(`  staff: ${Object.entries(roles).sort().map(([k, n]) => `${k} ${n}`).join(', ') || 'none on site'}`);
  out.push(
    `  done: orders delivered ${s.progress.shipmentsCompleted}, trucks finished today in ${s.metrics.inboundTrucksToday} out ${s.metrics.outboundTrucksToday}; late today ${s.metrics.lateToday}; reputation ${s.reputation.toFixed(1)}; stock pallets ${Object.values(s.pallets).filter((p) => p.loc.kind === 'slot').length}`,
  );
  return out;
}
