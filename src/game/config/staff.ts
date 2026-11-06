/**
 * Staff and shift tuning: shift hours and pay premiums, wages per role,
 * walking speed, boarding and paperwork times, what gate clerks do to
 * check-in times, and skills: experience levels, training and traits. Units
 * as in balance.ts: metres, sim seconds (one sim second is ten game seconds),
 * dollars per game hour.
 */
import type { FloorRole, OfficeRole, ShiftId, StaffMember, StaffRole, StaffTraitId } from '../../types/game';
import { hourOf } from '../../utils/format';
import { personHash } from '../../data/people';
import { GAME_SECONDS_PER_SIM_SECOND, SIM_SECONDS_PER_GAME_MINUTE } from './balance';
import { OFFICE_ROLES, OFFICE_ROLE_DEFS, type OfficeRoleDef } from './office';
import { PEAK } from './peak';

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
/** The roles rostered per shift on the floor (sorters only once the site has a sorting area). */
export const FLOOR_ROLES: FloorRole[] = ['operator', 'checker', 'clerk', 'sorter'];
/** Every role on the payroll: the floor, then the office (day shift only, see config/office.ts). */
export const ROLES: StaffRole[] = [...FLOOR_ROLES, ...OFFICE_ROLES];

export const STAFF = {
  /** Wages per game hour on site, before the shift premium. */
  wagePerHour: { operator: 26, checker: 18, clerk: 18, sorter: 20, manager: 34, logistics: 32, accountant: 30, it: 32, sales: 31 } as Record<StaffRole, number>,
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
  /** Most dock checkers, gate clerks and sorters per shift. */
  maxCheckers: 5,
  maxClerks: 2,
  maxSorters: 5,
  /** Sim seconds a sorter takes to scan, check and label one pallet in the sorting area (40 game seconds, at a rookie's pace). */
  sortSeconds: 4,
  /** Cages a hub's sorter pushes to the holding rows in one trip, as a porter pulls a train of them. */
  cageTrain: 3,
  /** Sim seconds a sorter takes to repack a damaged cage at the hub's repack bench (70 game seconds, at a rookie's pace). */
  repackSeconds: 7,
  /** An idle dock checker waits by the door this long before heading to the break area (sim seconds). */
  idleReturnSeconds: 60,
  /** Someone whose shift is over waits at most this long for relief (sim seconds, 20 game minutes). */
  reliefGrace: 20 * SIM_SECONDS_PER_GAME_MINUTE,
  /** A driver going home without relief leaves a forklift that cannot find a parking spot after this long. */
  parkTimeout: 10,
  /**
   * Someone taken off the roster stays on the books this many game hours:
   * enlarging the shift again brings them back before anyone new is hired
   * (the person panel calls this "a day").
   */
  rehireHours: 24,
};

function officeLabels<T>(pick: (d: OfficeRoleDef) => T): Record<OfficeRole, T> {
  return Object.fromEntries(OFFICE_ROLES.map((r) => [r, pick(OFFICE_ROLE_DEFS[r])])) as Record<OfficeRole, T>;
}

export const ROLE_LABEL: Record<StaffRole, string> = { operator: 'Forklift operator', checker: 'Dock checker', clerk: 'Gate clerk', sorter: 'Sorter', ...officeLabels((d) => d.label) };
export const ROLE_PLURAL: Record<StaffRole, string> = { operator: 'Forklift operators', checker: 'Dock checkers', clerk: 'Gate clerks', sorter: 'Sorters', ...officeLabels((d) => d.plural) };
export const ROLE_SHORT: Record<StaffRole, string> = {
  operator: 'Operators',
  checker: 'Checkers',
  clerk: 'Clerks',
  sorter: 'Sorters',
  manager: 'Manager',
  logistics: 'Logistics',
  accountant: 'Accounts',
  it: 'IT',
  sales: 'Accounts mgr',
};
/** Hi-vis vest colours: orange operators, lime checkers, blue clerks, yellow sorters; office staff cross the yard in a white visitor's vest. */
export const VEST_COLOR: Record<StaffRole, string> = {
  operator: '#ff7a1a',
  checker: '#a3e635',
  clerk: '#2f7bff',
  sorter: '#ffd33d',
  manager: '#eef1f7',
  logistics: '#eef1f7',
  accountant: '#eef1f7',
  it: '#eef1f7',
  sales: '#eef1f7',
};

/**
 * The same roles told apart without colour vision (Settings → Display → Vest colours): orange, blue, white and a dark
 * grey, which differ in brightness as well as hue, so the lime and yellow pair that reads alike to most colour-blind
 * players is gone; office staff keep white, as the clerks then wear it with a blue band in the Staff tab's dots.
 */
export const VEST_COLOR_DISTINCT: Record<StaffRole, string> = {
  operator: '#ff7a1a',
  checker: '#f4f6fb',
  clerk: '#2f7bff',
  sorter: '#2b3550',
  manager: '#f4f6fb',
  logistics: '#f4f6fb',
  accountant: '#f4f6fb',
  it: '#f4f6fb',
  sales: '#f4f6fb',
};

let vestPalette: Record<StaffRole, string> = VEST_COLOR;

/** Choose the vest colours in use (the UI store sets it from the settings). */
export function setVestPalette(distinct: boolean): void {
  vestPalette = distinct ? VEST_COLOR_DISTINCT : VEST_COLOR;
}

/** The vest colour of a role under the palette in use. */
export function vestColor(role: StaffRole): string {
  return vestPalette[role];
}
/** What office staff wear at their desks (no hi-vis or hard hat in the office): a shirt colour each, by role. */
export const OFFICE_SHIRT: Record<StaffRole, string> = {
  operator: '#2b3550',
  checker: '#2b3550',
  clerk: '#2b3550',
  sorter: '#2b3550',
  manager: '#2d3a5c',
  logistics: '#3864f0',
  accountant: '#e9edf5',
  it: '#11a58c',
  sales: '#c8473d',
};

/** Hourly wage for a role on a shift (premium included), for a rookie or at a skill level. */
export function wageRate(role: StaffRole, shift: ShiftId, level: SkillLevel = 1): number {
  return (STAFF.wagePerHour[role] + SKILL.payRise[level - 1]!) * SHIFT_BY_ID[shift].premium;
}

/** What this person is paid per game hour on site (an agency temp for the peak season costs a premium: config/peak.ts). */
export function memberWage(m: StaffMember): number {
  return wageRate(m.role, m.shift, skillLevel(m.xp)) * (m.agency ? PEAK.crewPremium : 1);
}

// ---------------------------------------------------------------------------
// Skills: experience levels, training and traits
// ---------------------------------------------------------------------------

/** 1 rookie, 2 skilled, 3 expert. */
export type SkillLevel = 1 | 2 | 3;

export const SKILL = {
  /** Game hours at their post (doing the job: driving, at a dock door, at the gate) to reach each level. */
  xpFor: [0, 16, 48],
  label: ['Rookie', 'Skilled', 'Expert'],
  /**
   * How much faster they do their own work at each level: operators drive and
   * handle pallets, dock checkers speed the pallets at their door, gate clerks
   * check trucks in and out. A rookie works at the pace the game was built on.
   */
  pace: [1, 1.07, 1.14],
  /** Extra pay per game hour at each level, before the shift premium. */
  payRise: [0, 2, 4],
  /** Cost to train someone up to each level (from the one below), before the training centre's discount. */
  trainCost: [0, 600, 1500],
};

/** Skill level for a number of hours on the job. */
export function skillLevel(xp: number): SkillLevel {
  return xp >= SKILL.xpFor[2]! ? 3 : xp >= SKILL.xpFor[1]! ? 2 : 1;
}

export const skillLabel = (level: SkillLevel): string => SKILL.label[level - 1]!;

/** Training centre upgrade: experience on the job and the price of training (level 1), where new hires start (level 2). */
export const TRAINING_CENTRE = {
  learnRate: 1.5,
  costFactor: 0.75,
  /** Level 2: new hires start Skilled. */
  hireXp: SKILL.xpFor[1]!,
};

export interface TraitDef {
  id: StaffTraitId;
  label: string;
  /** What it does, in plain words. */
  text: string;
  /** Roles it turns up in, and how often against the others there (role strengths are twice as common). */
  roles: StaffRole[];
  weight: number;
  /** Only in this shift's crews. */
  shift?: ShiftId;
  /** Multipliers on their own work, 1 = no effect (speeds: above 1 is faster). */
  drive?: number;
  handling?: number;
  /** Battery drain of the forklift they drive (below 1 lasts longer). */
  drain?: number;
  /** Pallets at the door they check. */
  door?: number;
  /** Check-in and check-out at the gate. */
  gate?: number;
  /** Scanning and labelling pallets in the sorting area. */
  sort?: number;
  walk?: number;
  /** Everything they do on the job. */
  pace?: number;
  /** Experience gained. */
  learn?: number;
  /** Hours of experience they join with. */
  startXp?: number;
  /** Office staff: how much further their work goes (officeSystem.officeStrength). */
  office?: number;
}

const FLOOR: StaffRole[] = ['operator', 'checker', 'clerk', 'sorter'];
const ANY: StaffRole[] = [...FLOOR, ...OFFICE_ROLES];

export const TRAITS: TraitDef[] = [
  { id: 'leadFoot', label: 'Lead foot', text: 'Drives 10% faster, but the battery runs down 10% sooner.', roles: ['operator'], weight: 2, drive: 1.1, drain: 1.1 },
  { id: 'steadyHands', label: 'Steady hands', text: 'Lifts, picks up and sets down pallets 20% faster.', roles: ['operator'], weight: 2, handling: 1.2 },
  { id: 'ecoDriver', label: 'Eco driver', text: 'Drives gently: the battery lasts a third longer.', roles: ['operator'], weight: 2, drain: 0.75 },
  { id: 'quickCounter', label: 'Quick counter', text: 'Pallets change hands 20% faster at the door they check.', roles: ['checker'], weight: 2, door: 1.2 },
  { id: 'fastTypist', label: 'Fast typist', text: 'Checks trucks in and out 25% faster.', roles: ['clerk'], weight: 2, gate: 1.25 },
  { id: 'sharpEye', label: 'Sharp eye', text: 'Scans, checks and labels pallets 25% faster in the sorting area.', roles: ['sorter'], weight: 2, sort: 1.25 },
  { id: 'nightOwl', label: 'Night owl', text: 'At their best after dark: works 8% faster on the night shift.', roles: FLOOR, weight: 2, shift: 'night', pace: 1.08 },
  { id: 'quickLearner', label: 'Quick learner', text: 'Gains experience twice as fast.', roles: ANY, weight: 1, learn: 2 },
  { id: 'briskWalker', label: 'Brisk walker', text: 'Walks 30% faster, so they reach their post and take over sooner.', roles: ANY, weight: 1, walk: 1.3 },
  { id: 'veteran', label: 'Veteran', text: 'Years on the job elsewhere: joined already Skilled.', roles: ANY, weight: 1, startXp: SKILL.xpFor[1]! },
  { id: 'organiser', label: 'Organiser', text: 'Gets through the work: their office work goes 20% further.', roles: OFFICE_ROLES, weight: 2, office: 1.2 },
];

export const TRAIT_BY_ID: Record<StaffTraitId, TraitDef> = Object.fromEntries(TRAITS.map((t) => [t.id, t])) as Record<StaffTraitId, TraitDef>;

/**
 * The trait of staff member number `n` at a site with `seed`: picked with a
 * hash, like their name, so a site always has the same crew and hiring never
 * disturbs the simulation's random stream.
 */
export function traitFor(seed: number, n: number, role: StaffRole, shift: ShiftId): StaffTraitId {
  const pool = TRAITS.filter((t) => t.roles.includes(role) && (!t.shift || t.shift === shift));
  const total = pool.reduce((a, t) => a + t.weight, 0);
  let r = personHash(seed ^ 0x5bd1e995, n) % total;
  for (const t of pool) {
    if (r < t.weight) return t.id;
    r -= t.weight;
  }
  return pool[0]!.id;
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
