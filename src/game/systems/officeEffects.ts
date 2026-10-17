/**
 * What the site office does for the business right now (config/office.ts),
 * read from the payroll: every office role on the roster counts, scaled by
 * skill level and trait, and each role turns its strength into one or two
 * multipliers the other systems read (penalties disputed, running costs cut,
 * mismatches rarer, scanners quicker, offers sooner, the autopilot's reaction
 * time, how fast the floor learns). Pure: state in, numbers out, cached per
 * tick because several systems ask every tick.
 */
import type { GameState, OfficeLedger, OfficeRole, StaffMember } from '../../types/game';
import { OFFICE, OFFICE_ROLES, isOfficeRole } from '../config/office';
import { TRAIT_BY_ID, skillLevel } from '../config/staff';

export interface OfficeEffects {
  /** Share of each penalty, claim and detention invoice the accountants dispute (0..disputeCap). */
  dispute: number;
  /** Share of the running costs they negotiate away (0..costCap). */
  costCut: number;
  /** Multiplier on how often inventory mismatches turn up (1 without IT, down to mismatchFloor). */
  mismatch: number;
  /** Duration multiplier for the forklifts' scan and paperwork steps (1 without IT, below 1 quicker). */
  scanPace: number;
  /** Multiplier on the wait between contract offers (1 without account managers, down to offerFloor). */
  offerPace: number;
  /** Shipments an unhappy client allows after its warning, on top of the agreed grace. */
  grace: number;
  /** Multiplier on the yard autopilot's reaction time (autopilotFactor with a manager). */
  autopilot: number;
  /** Multiplier on how fast the floor staff gain experience. */
  learn: number;
  /**
   * Logistics coordinators: deliveries come with a shipping notice booked in ahead (they go from the gate straight to
   * a free door), and orders are planned before picking (stock allocated nearest their door, picks dispatched by
   * deadline), as the operations software does it.
   */
  advised: boolean;
  /** Multiplier on a pre-advised delivery's check-in time at the gate (1 without logistics coordinators). */
  checkIn: number;
  /** Multiplier on the wait between re-slot moves that replenish the pick face (1 without logistics coordinators). */
  replenish: number;
  /** Share more each order earns for the tracking sent with it (0 without logistics coordinators). */
  tracking: number;
  /** People in each office role on the roster. */
  staffed: Record<OfficeRole, number>;
  /** Strength per role (people, weighted by skill and trait). */
  strength: Record<OfficeRole, number>;
}

export function emptyOfficeLedger(): OfficeLedger {
  return { disputedToday: 0, costSavedToday: 0, recordsFixedToday: 0, nextReconcileAt: 0, trackingToday: 0, advisedToday: 0 };
}

/** Office staff on the roster (not let go), in one role or any. */
export function officeStaff(s: GameState, role?: OfficeRole): StaffMember[] {
  const out: StaffMember[] = [];
  for (const m of Object.values(s.staff ?? {})) {
    if (m.dismissed || !isOfficeRole(m.role)) continue;
    if (!role || m.role === role) out.push(m);
  }
  return out;
}

/** How far one person's office work goes: a rookie 1, a skilled person 1.3, an expert 1.6 (OFFICE.skill), an organiser a fifth more. */
export function officeWeight(m: StaffMember): number {
  return OFFICE.skill[skillLevel(m.xp) - 1]! * (TRAIT_BY_ID[m.trait]?.office ?? 1);
}

/** The strength of one office role on the roster: its people, weighted. */
export function officeStrength(s: GameState, role: OfficeRole): number {
  let sum = 0;
  for (const m of officeStaff(s, role)) sum += officeWeight(m);
  return sum;
}

const NONE: OfficeEffects = {
  dispute: 0,
  costCut: 0,
  mismatch: 1,
  scanPace: 1,
  offerPace: 1,
  grace: 0,
  autopilot: 1,
  learn: 1,
  advised: false,
  checkIn: 1,
  replenish: 1,
  tracking: 0,
  staffed: { manager: 0, logistics: 0, accountant: 0, it: 0, sales: 0 },
  strength: { manager: 0, logistics: 0, accountant: 0, it: 0, sales: 0 },
};

const cache = new WeakMap<GameState, { tick: number; fx: OfficeEffects }>();

/** Cached for the tick: experience moves it a little every tick, the roster (hires, people let go) at once, see officeChanged. */
export function officeEffects(s: GameState): OfficeEffects {
  const hit = cache.get(s);
  if (hit && hit.tick === s.tick) return hit.fx;
  const fx = compute(s);
  cache.set(s, { tick: s.tick, fx });
  return fx;
}

/** The payroll changed (someone hired, let go, brought back, struck off or trained): the next read computes afresh. */
export function officeChanged(s: GameState): void {
  cache.delete(s);
}

function compute(s: GameState): OfficeEffects {
  if (!s.staff) return NONE;
  const staffed = { ...NONE.staffed };
  const strength = { ...NONE.strength };
  for (const m of officeStaff(s)) {
    const role = m.role as OfficeRole;
    staffed[role]++;
    strength[role] += officeWeight(m);
  }
  if (!OFFICE_ROLES.some((r) => staffed[r] > 0)) return NONE;
  const a = strength.accountant;
  const it = strength.it;
  const sales = strength.sales;
  const manager = strength.manager;
  const logistics = strength.logistics;
  return {
    dispute: Math.min(OFFICE.disputeCap, OFFICE.disputeShare * a),
    costCut: Math.min(OFFICE.costCap, OFFICE.costShare * a),
    mismatch: Math.max(OFFICE.mismatchFloor, 1 - OFFICE.mismatchCut * it),
    scanPace: 1 / (1 + OFFICE.scanPace * it),
    offerPace: Math.max(OFFICE.offerFloor, 1 - OFFICE.offerCut * sales),
    grace: Math.round(OFFICE.gracePer * sales),
    autopilot: manager > 0 ? OFFICE.autopilotFactor : 1,
    learn: 1 + OFFICE.learnBonus * manager,
    advised: logistics > 0,
    checkIn: Math.max(OFFICE.checkInFloor, 1 - OFFICE.checkInCut * logistics),
    replenish: 1 / (1 + logistics),
    tracking: Math.min(OFFICE.trackingCap, OFFICE.trackingShare * logistics),
    staffed,
    strength,
  };
}

/** Is anyone in the office at all? */
export function officeStaffed(s: GameState): boolean {
  const fx = officeEffects(s);
  return OFFICE_ROLES.some((r) => fx.staffed[r] > 0);
}
