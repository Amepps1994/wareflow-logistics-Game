/**
 * Preventive forklift service (config/maintenance.ts): the player sends a forklift for a service now, or books one for
 * tonight at the night rate. While in service it is off the floor the way a broken-down one is (brokenUntil), so the
 * dispatch, the lanes and the panels already know what to do with it; it must be free to start (no job, no pallet).
 * For SERVICE.coverHours after the service, a breakdown that falls on it is caught SERVICE.catchShare of the time: the
 * fault is found and fixed before it stops the forklift, and that decision does not happen.
 *
 * Whether a fault is caught is drawn from the service's own random stream (MaintenanceRecord.rng), never the game's:
 * a game in which nobody books a service draws nothing new and plays exactly as before, and the same services at the
 * same moments replay the same way. Breakdowns stay possible: half are caught, the other half still happen, and none
 * is caught once the cover has run out.
 */
import type { Forklift, GameState, MaintenanceEntry, MaintenanceRecord } from '../../types/game';
import { SERVICE } from '../config/maintenance';
import { SHIFT_START_HOUR, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import type { SimContext } from '../simulation/context';
import { creditLeft, notify, record, spend } from '../simulation/helpers';
import { creditBlocker } from '../ui-model/blockers';
import { clockString, gameMinutes, hourOf } from '../../utils/format';
import { dropLocks, leaveCharger } from './taskSystem';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

export function emptyMaintenance(seed = 1): MaintenanceRecord {
  return { rng: (seed ^ 0x5e2d1ce) | 0, log: [] };
}

/** One draw from the service's own stream (mulberry32, like the game's). */
function serviceRandom(m: MaintenanceRecord): number {
  let t = (m.rng = (m.rng + 0x6d2b79f5) | 0);
  t = Math.imul(t ^ (t >>> 15), t | 1);
  t ^= t + Math.imul(t ^ (t >>> 7), t | 61);
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
}

function log(s: GameState, entry: MaintenanceEntry): void {
  const m = (s.maintenance ??= emptyMaintenance(s.seed));
  m.log.push(entry);
  if (m.log.length > SERVICE.logSize) m.log.splice(0, m.log.length - SERVICE.logSize);
}

export const inService = (s: GameState, f: Forklift): boolean => (f.serviceUntil ?? -Infinity) > s.time;

/** Is a fault on this forklift covered by a recent service? */
export function serviceCovers(s: GameState, f: Forklift): boolean {
  return f.servicedAt !== undefined && s.time - f.servicedAt <= SERVICE.coverHours * 60 * MIN && s.time >= f.servicedAt;
}

/** A breakdown about to fall on this forklift: is it caught by its last service? (Draws only when it is covered.) */
export function faultCaught(ctx: SimContext, f: Forklift): boolean {
  const { s } = ctx;
  if (!serviceCovers(s, f)) return false;
  const m = (s.maintenance ??= emptyMaintenance(s.seed));
  if (serviceRandom(m) >= SERVICE.catchShare) return false;
  log(s, { at: s.time, forkliftId: f.id, kind: 'caught', cost: 0 });
  record(ctx, 'success', `${f.id}: a fault caught at its service`, `A worn hydraulic seal was replaced before it failed. Its service covers it until ${clockString(f.servicedAt! + SERVICE.coverHours * 60 * MIN)}.`, { kind: 'forklift', id: f.id });
  return true;
}

/** The next start of the night service window (SERVICE.nightHour), or now if it is already night before the day shift. */
export function nextNight(s: GameState): number {
  const h = hourOf(s.time);
  if (h >= SERVICE.nightHour || h < SHIFT_START_HOUR - 2) return s.time;
  return s.time + (SERVICE.nightHour - h) * 60 * MIN;
}

/** Why this forklift cannot start a service right now, or null. */
export function serviceBlock(s: GameState, f: Forklift | undefined): string | null {
  if (!f) return 'Unknown forklift.';
  if (inService(s, f)) return `${f.id} is in service until ${clockString(f.serviceUntil!)}.`;
  if (f.brokenUntil > s.time) return `${f.id} is broken down: it is repaired first.`;
  if (f.carried) return `${f.id} is carrying a pallet: book its service for tonight, or wait until it sets it down.`;
  if (f.taskId) return `${f.id} is on a job: book its service for tonight, or wait until it is free.`;
  if (f.locks.length || f.waitingFor) return `${f.id} is in a lane: book its service for tonight, or wait until it is out.`;
  return null;
}

/** Take a free forklift off the floor for its service, now. */
function startService(ctx: SimContext, f: Forklift): void {
  const { s } = ctx;
  const until = s.time + SERVICE.minutes * MIN;
  f.serviceUntil = until;
  f.brokenUntil = until;
  f.servicedAt = until;
  delete f.serviceAt;
  if (f.chargerId) leaveCharger(s, f);
  f.chargeAfterJob = false;
  // a parking trip cut short: it parks again afterwards (one already standing in its bay keeps it)
  if (f.steps.length) f.parkedAt = null;
  dropLocks(ctx, f);
  f.steps = [];
  f.stepIndex = 0;
  f.stepProgress = 0;
  f.speed = 0;
}

export interface ServiceResult {
  ok: boolean;
  message: string;
}

/** Service a forklift now (it must be free), or book it for tonight at the night rate. */
export function serviceForklift(ctx: SimContext, id: string, when: 'now' | 'tonight'): ServiceResult {
  const { s } = ctx;
  const f = s.forklifts[id];
  if (!f) return { ok: false, message: 'Unknown forklift.' };
  if (inService(s, f)) return { ok: false, message: `${f.id} is in service until ${clockString(f.serviceUntil!)}.` };
  if (when === 'tonight') {
    if (f.serviceAt !== undefined) return { ok: false, message: `${f.id}'s service is already booked for ${clockString(f.serviceAt)}.` };
    f.serviceAt = nextNight(s);
    log(s, { at: s.time, forkliftId: f.id, kind: 'booked', cost: 0 });
    return { ok: true, message: `${f.id}'s service is booked from ${clockString(f.serviceAt)}, when it is free ($${SERVICE.feeNight}, paid when it starts).` };
  }
  const block = serviceBlock(s, f) ?? creditBlocker(creditLeft(s), SERVICE.feeNow);
  if (block) return { ok: false, message: block };
  spend(ctx, SERVICE.feeNow, `Service ${f.id}`, 'fee');
  startService(ctx, f);
  log(s, { at: s.time, forkliftId: f.id, kind: 'serviced', cost: SERVICE.feeNow });
  return { ok: true, message: `${f.id} is in service until ${clockString(f.serviceUntil!)} ($${SERVICE.feeNow}).` };
}

/** Call off a booked service (one under way finishes). */
export function cancelService(ctx: SimContext, id: string): ServiceResult {
  const { s } = ctx;
  const f = s.forklifts[id];
  if (!f || f.serviceAt === undefined) return { ok: false, message: 'No service is booked for it.' };
  delete f.serviceAt;
  log(s, { at: s.time, forkliftId: f.id, kind: 'cancelled', cost: 0 });
  return { ok: true, message: `${f.id}'s service is called off.` };
}

/**
 * Once a sim second: start the night services that are due on forklifts that are free. Nothing when none is booked.
 * A booked service whose fee would pass the credit line (which ends the run) is called off instead, and the player told.
 */
export function maintenanceSystem(ctx: SimContext): void {
  const { s } = ctx;
  if (s.tick % 30 !== 0) return;
  for (const f of Object.values(s.forklifts)) {
    if (f.serviceAt === undefined || f.serviceAt > s.time || serviceBlock(s, f)) continue;
    const credit = creditBlocker(creditLeft(s), SERVICE.feeNight);
    if (credit) {
      delete f.serviceAt;
      log(s, { at: s.time, forkliftId: f.id, kind: 'cancelled', cost: 0 });
      notify(ctx, 'warning', `${f.id}'s service called off`, credit, { kind: 'forklift', id: f.id });
      continue;
    }
    spend(ctx, SERVICE.feeNight, `Service ${f.id} (night)`, 'fee');
    startService(ctx, f);
    log(s, { at: s.time, forkliftId: f.id, kind: 'serviced', cost: SERVICE.feeNight });
  }
}

/** What a forklift's panel says about its service: under way, booked, covered, or due. */
export function serviceLine(s: GameState, f: Forklift): string {
  if (inService(s, f)) return `In service until ${clockString(f.serviceUntil!)}.`;
  if (f.serviceAt !== undefined) return `Service booked from ${clockString(f.serviceAt)}, when it is free.`;
  if (serviceCovers(s, f)) {
    const left = Math.round(gameMinutes(f.servicedAt! + SERVICE.coverHours * 60 * MIN - s.time) / 60);
    return `Serviced: about half of its faults are caught for another ${left} h.`;
  }
  return 'No service in the last two days: a fault stops it as it comes.';
}

/** A maintenance record read back from a save: a finite stream state and well-formed log lines. */
export function readMaintenance(raw: unknown, seed: number): MaintenanceRecord {
  const out = emptyMaintenance(seed);
  if (!raw || typeof raw !== 'object') return out;
  const r = raw as Partial<MaintenanceRecord>;
  if (typeof r.rng === 'number' && Number.isFinite(r.rng)) out.rng = r.rng | 0;
  if (Array.isArray(r.log)) {
    for (const e of r.log) {
      if (!e || typeof e.at !== 'number' || typeof e.forkliftId !== 'string' || !['booked', 'serviced', 'cancelled', 'caught'].includes(e.kind)) continue;
      out.log.push({ at: e.at, forkliftId: e.forkliftId, kind: e.kind, cost: typeof e.cost === 'number' && Number.isFinite(e.cost) ? e.cost : 0 });
    }
    out.log.splice(0, Math.max(0, out.log.length - SERVICE.logSize));
  }
  return out;
}
