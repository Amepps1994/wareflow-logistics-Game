/**
 * The site office: the office block beside the staff car park, rented and
 * fitted out in stages (Upgrades → Site → Site office) with desks for the
 * office roles. Office staff work the day shift at a desk in the building,
 * and each does something for the whole business that the floor cannot:
 *
 * - the operations manager runs the shifts: the yard autopilot reacts sooner
 *   and the floor staff learn faster under supervision;
 * - logistics coordinators run the paperwork of the goods' flow in and out
 *   (the inbound and outbound steps, systems/logisticsSteps.ts): suppliers'
 *   shipping notices are booked in ahead, so a delivery checks in quicker and
 *   goes straight from the gate to a free door; orders are processed and
 *   planned (stock allocated nearest their door, picks dispatched by
 *   deadline, fast movers replenished to the pick face sooner); and every
 *   order leaves with its shipping documents and tracking for the customer,
 *   who pays a little more for it;
 * - accountants chase the money: they dispute late-delivery penalties, damage
 *   claims and detention invoices, and negotiate the running costs down;
 * - IT technicians keep the warehouse system honest: stock records are put
 *   right from the system, mismatches are rarer and the scanners are quicker;
 * - account managers look after the clients: offers come in sooner and an
 *   unhappy client gives the site longer to put things right.
 *
 * Their effect is on while they are on the roster (a hire counts from the day
 * they start; someone let go stops counting at once), scaled by their skill
 * level and trait (officeSystem.officeStrength): training an office worker up
 * to Skilled or Expert (Staff tab) makes their work go a good deal further.
 * Units: dollars, game minutes.
 */
import type { OfficeRole } from '../../types/game';
import type { WarehouseSize } from './warehouse';

export const OFFICE_ROLES: OfficeRole[] = ['manager', 'logistics', 'accountant', 'it', 'sales'];

export function isOfficeRole(role: string): role is OfficeRole {
  return (OFFICE_ROLES as string[]).includes(role);
}

export interface OfficeRoleDef {
  id: OfficeRole;
  label: string;
  plural: string;
  /** Most of them the office takes. */
  max: number;
  /** What they do for the business, in a sentence. */
  does: string;
}

export const OFFICE_ROLE_DEFS: Record<OfficeRole, OfficeRoleDef> = {
  manager: {
    id: 'manager',
    label: 'Operations manager',
    plural: 'Operations managers',
    max: 1,
    does: 'Runs the shifts: the yard autopilot sends trucks to a free dock sooner, and the floor staff learn faster.',
  },
  logistics: {
    id: 'logistics',
    label: 'Logistics coordinator',
    plural: 'Logistics coordinators',
    max: 2,
    does: 'Runs the paperwork of goods in and out: deliveries are booked in from the suppliers’ shipping notices and go straight from the gate to a free door, orders are processed and planned before picking, and every order leaves with tracking the customer pays a little more for.',
  },
  accountant: {
    id: 'accountant',
    label: 'Accountant',
    plural: 'Accountants',
    max: 2,
    does: 'Disputes penalties, claims and detention invoices and negotiates the running costs down.',
  },
  it: {
    id: 'it',
    label: 'IT technician',
    plural: 'IT technicians',
    max: 2,
    does: 'Keeps the warehouse system honest: stock records are put right from the system, mismatches are rarer and the scanners are quicker.',
  },
  sales: {
    id: 'sales',
    label: 'Account manager',
    plural: 'Account managers',
    max: 2,
    does: 'Looks after the clients: contract offers come in sooner, and an unhappy client gives the site longer to put things right.',
  },
};

export interface OfficeLevelDef {
  level: 1 | 2 | 3;
  name: string;
  desks: number;
  cost: number;
  /** The building size the site needs to rent this much of the office block. */
  requiresSize: WarehouseSize;
  blurb: string;
}

/** The office block is rented a floor at a time; what each level gives (the blurb completes "N desks, …"). */
export const OFFICE_LEVELS: OfficeLevelDef[] = [
  { level: 1, name: 'Site office', desks: 2, cost: 8000, requiresSize: 1, blurb: 'a corner of the ground floor of the office block by the car park' },
  { level: 2, name: 'Ground floor', desks: 4, cost: 14000, requiresSize: 2, blurb: 'the whole ground floor' },
  { level: 3, name: 'Both floors', desks: 7, cost: 22000, requiresSize: 3, blurb: 'the first floor too, with room for every office role' },
];

/** A role's label in running text ("an accountant", "IT technicians"): lower case, but an acronym stays as it is. */
export function roleWords(label: string): string {
  return label.toLowerCase().replace(/\bit technician/, 'IT technician');
}

/** Desks at an office level (0 before the office is rented). */
export function officeDesks(level: number): number {
  return OFFICE_LEVELS[Math.min(OFFICE_LEVELS.length, Math.max(0, Math.round(level))) - 1]?.desks ?? 0;
}

/**
 * How far each role's work goes, per unit of strength (a rookie counts 1, an
 * expert 1.14, an organiser a fifth more). Shares are capped so two experts
 * never make the business immune.
 */
export const OFFICE = {
  /** How far one person's office work goes at each skill level (rookie, skilled, expert), before their trait. */
  skill: [1, 1.3, 1.6],
  /**
   * Logistics coordinators, per unit of strength: a pre-advised delivery's check-in at the gate is this much quicker
   * (down to the floor), and every order delivered earns this share more for its tracking (up to the cap).
   */
  checkInCut: 0.3,
  checkInFloor: 0.45,
  trackingShare: 0.03,
  trackingCap: 0.08,
  /** Penalties, claims and detention an accountant disputes: this share of each one per unit of strength, up to the cap. */
  disputeShare: 0.22,
  disputeCap: 0.45,
  /** Running costs (facility, equipment, energy) they negotiate down. */
  costShare: 0.08,
  costCap: 0.18,
  /** IT: inventory mismatches this much rarer per unit (down to the floor), scan and paperwork steps this much quicker, a record reconciled this often. */
  mismatchCut: 0.45,
  mismatchFloor: 0.2,
  scanPace: 0.25,
  reconcileMinutes: 10,
  /** Account managers: offers come this much sooner per unit (down to the floor); an unhappy client allows this many more shipments per unit. */
  offerCut: 0.25,
  offerFloor: 0.5,
  gracePer: 2,
  /** The operations manager: the yard autopilot reacts in this share of its time, and floor staff learn this much faster per unit. */
  autopilotFactor: 0.4,
  learnBonus: 0.25,
};
