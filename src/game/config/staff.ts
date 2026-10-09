/**
 * Staff and shift tuning: shift hours and pay premiums, wages per role,
 * walking speed, boarding and paperwork times and what gate clerks do to
 * check-in times. Units as in balance.ts: metres, sim seconds (one sim second
 * is ten game seconds), dollars per game hour.
 */
import type { ShiftId, StaffRole } from '../../types/game';
import { hourOf } from '../../utils/format';
import { GAME_SECONDS_PER_SIM_SECOND, SIM_SECONDS_PER_GAME_MINUTE } from './balance';

export interface ShiftDef {
  id: ShiftId;
  label: string;
  /** Hour of day the shift starts and ends. */
  start: number;
  end: number;
  /** Pay multiplier. */
  premium: number;
}

export const SHIFTS: ShiftDef[] = [
  { id: 'day', label: 'Day', start: 6, end: 14, premium: 1 },
  { id: 'evening', label: 'Evening', start: 14, end: 22, premium: 1.1 },
  { id: 'night', label: 'Night', start: 22, end: 6, premium: 1.3 },
];

export const SHIFT_BY_ID: Record<ShiftId, ShiftDef> = { day: SHIFTS[0]!, evening: SHIFTS[1]!, night: SHIFTS[2]! };
export const SHIFT_IDS: ShiftId[] = ['day', 'evening', 'night'];
export const ROLES: StaffRole[] = ['operator', 'checker', 'clerk'];

export const STAFF = {
  /** Wages per game hour on site, before the shift premium. */
  wagePerHour: { operator: 26, checker: 18, clerk: 18 } as Record<StaffRole, number>,
  /** Walking speed (m per sim second); forklifts drive at about three times this. */
  walkSpeed: 1.5,
  /** Turning speed on foot (rad per sim second). */
  turnRate: 9,
  /** The next crew leaves the car park this many game minutes before their shift starts. */
  callLeadMinutes: 12,
  /** Sim seconds to climb onto or off a forklift. */
  boardSeconds: 1.6,
  /** Extra sim seconds per pallet at a truck door with no dock checker (50 game seconds). */
  paperworkSeconds: 5,
  /** Check-in and check-out time multipliers: no clerk (self-service kiosk), one clerk, two or more. */
  gateNoClerk: 2.5,
  gateOneClerk: 1,
  gateTwoClerks: 0.6,
  /** Walkers stop when a moving forklift is this close ahead (m). */
  yieldDistance: 2.5,
  /** After waiting this long for traffic a walker steps round it (sim seconds). */
  giveWayAfter: 8,
  /** Most dock checkers and gate clerks per shift. */
  maxCheckers: 5,
  maxClerks: 2,
  /** An idle dock checker waits by the door this long before heading to the break area (sim seconds). */
  idleReturnSeconds: 60,
  /** Someone whose shift is over waits at most this long for relief (sim seconds, 20 game minutes). */
  reliefGrace: 20 * SIM_SECONDS_PER_GAME_MINUTE,
  /** A driver going home without relief leaves a forklift that cannot find a parking spot after this long. */
  parkTimeout: 10,
};

export const ROLE_LABEL: Record<StaffRole, string> = { operator: 'Forklift operator', checker: 'Dock checker', clerk: 'Gate clerk' };
export const ROLE_PLURAL: Record<StaffRole, string> = { operator: 'Forklift operators', checker: 'Dock checkers', clerk: 'Gate clerks' };
export const ROLE_SHORT: Record<StaffRole, string> = { operator: 'Operators', checker: 'Checkers', clerk: 'Clerks' };
/** Hi-vis vest colours: orange operators, lime checkers, blue clerks. */
export const VEST_COLOR: Record<StaffRole, string> = { operator: '#ff7a1a', checker: '#a3e635', clerk: '#2f7bff' };

/** Hourly wage for a role on a shift (premium included). */
export function wageRate(role: StaffRole, shift: ShiftId): number {
  return STAFF.wagePerHour[role] * SHIFT_BY_ID[shift].premium;
}

/** Shift on the clock at a sim time. */
export function shiftAt(simTime: number): ShiftId {
  const h = hourOf(simTime) + 1e-7;
  if (h >= 6 && h < 14) return 'day';
  if (h >= 14 && h < 22) return 'evening';
  return 'night';
}

const SECONDS_PER_HOUR = 3600 / GAME_SECONDS_PER_SIM_SECOND;

/** The next shift change after `simTime`: which shift starts and when (sim time). */
export function nextShiftChange(simTime: number): { shift: ShiftId; at: number } {
  const h = hourOf(simTime);
  let best = Infinity;
  let shift: ShiftId = 'day';
  for (const def of SHIFTS) {
    let dh = def.start - h;
    if (dh <= 1e-7) dh += 24;
    if (dh < best) {
      best = dh;
      shift = def.id;
    }
  }
  return { shift, at: simTime + best * SECONDS_PER_HOUR };
}

/** Sim time the shift in progress at `simTime` began. */
export function shiftStartedAt(simTime: number): number {
  const def = SHIFT_BY_ID[shiftAt(simTime)];
  let dh = hourOf(simTime) - def.start;
  if (dh < -1e-7) dh += 24;
  return simTime - dh * SECONDS_PER_HOUR;
}

/** "06:00–14:00" */
export function shiftHours(id: ShiftId): string {
  const d = SHIFT_BY_ID[id];
  const hh = (n: number) => `${String(n).padStart(2, '0')}:00`;
  return `${hh(d.start)}–${hh(d.end)}`;
}
