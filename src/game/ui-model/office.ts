/**
 * View model for the site office (the Staff tab's Office section and the
 * Performance tab's Office figures). Pure: state in, data out.
 */
import type { GameState, OfficeRole } from '../../types/game';
import { OFFICE, OFFICE_LEVELS, OFFICE_ROLES, OFFICE_ROLE_DEFS, officeDesks } from '../config/office';
import { officeEffects, officeStaffed, type OfficeEffects } from '../systems/officeEffects';
import { fmtMoney } from '../../utils/format';
import { emptyOffice } from '../systems/staffSystem';

export interface OfficeRoleRow {
  role: OfficeRole;
  label: string;
  plural: string;
  /** Desks filled in this role, and the most the office takes (the role's limit, or the desks left). */
  count: number;
  max: number;
  /** What they do (nobody in the role yet), or what the people in it are doing for the business now. */
  text: string;
}

export interface OfficeView {
  /** The office level rented (0: none yet) and its name. */
  level: number;
  name: string;
  desks: number;
  used: number;
  /** The next level, for the hint when the desks are full, or null at the top. */
  next: { name: string; cost: number } | null;
  rows: OfficeRoleRow[];
  /** Anyone in the office at all. */
  staffed: boolean;
  /** Today's figures, for the Performance tab (whole dollars). */
  disputedToday: number;
  costSavedToday: number;
  recordsFixedToday: number;
  /** Paid for tracking today, and deliveries booked in ahead from shipping notices (logistics coordinators). */
  trackingToday: number;
  advisedToday: number;
}

const pct = (x: number) => `${Math.round(x * 100)}%`;

/** One line on what a role's people are doing for the business right now. */
export function officeEffectText(role: OfficeRole, fx: OfficeEffects): string {
  switch (role) {
    case 'manager':
      return `The yard autopilot reacts ${pct(1 - fx.autopilot)} sooner, and the floor learns ${pct(fx.learn - 1)} faster.`;
    case 'logistics':
      return `Deliveries are booked in ahead: they check in ${pct(1 - fx.checkIn)} quicker and go straight to a free door. Orders are planned before picking, the pick face is replenished ${pct(1 - fx.replenish)} sooner, and tracking earns ${pct(fx.tracking)} more on every order.`;
    case 'accountant':
      return `Disputes ${pct(fx.dispute)} of every penalty, claim and detention invoice, and cuts the running costs by ${pct(fx.costCut)}.`;
    case 'it':
      return `Inventory mismatches ${pct(1 - fx.mismatch)} rarer, scanners ${pct(1 / fx.scanPace - 1)} quicker, a stock record reconciled every ${Math.round(OFFICE.reconcileMinutes / Math.max(1, fx.staffed.it))} min.`;
    case 'sales':
      return `Contract offers come ${pct(1 - fx.offerPace)} sooner, and an unhappy client allows ${fx.grace} more shipment${fx.grace === 1 ? '' : 's'} before leaving.`;
  }
}

export function officeView(s: GameState): OfficeView {
  const level = s.upgrades.siteOffice ?? 0;
  const desks = officeDesks(level);
  const office = s.staffing.office ?? emptyOffice();
  const used = OFFICE_ROLES.reduce((a, r) => a + (office[r] ?? 0), 0);
  const fx = officeEffects(s);
  const nextDef = OFFICE_LEVELS[level];
  return {
    level,
    name: level ? OFFICE_LEVELS[level - 1]!.name : 'No office yet',
    desks,
    used,
    next: nextDef ? { name: nextDef.name, cost: nextDef.cost } : null,
    rows: OFFICE_ROLES.map((role) => {
      const def = OFFICE_ROLE_DEFS[role];
      const count = office[role] ?? 0;
      return {
        role,
        label: def.label,
        plural: def.plural,
        count,
        max: Math.min(def.max, count + Math.max(0, desks - used)),
        text: count > 0 ? officeEffectText(role, fx) : def.does,
      };
    }),
    staffed: officeStaffed(s),
    disputedToday: Math.round(s.office?.disputedToday ?? 0),
    costSavedToday: Math.round(s.office?.costSavedToday ?? 0),
    recordsFixedToday: s.office?.recordsFixedToday ?? 0,
    trackingToday: Math.round(s.office?.trackingToday ?? 0),
    advisedToday: s.office?.advisedToday ?? 0,
  };
}

/** "$312 disputed, $140 of running costs saved, 2 records fixed" for the day report and notices. */
export function officeSummary(v: OfficeView): string {
  const parts: string[] = [];
  if (v.disputedToday) parts.push(`${fmtMoney(v.disputedToday)} of penalties disputed`);
  if (v.costSavedToday) parts.push(`${fmtMoney(v.costSavedToday)} of running costs saved`);
  if (v.recordsFixedToday) parts.push(`${v.recordsFixedToday} stock record${v.recordsFixedToday === 1 ? '' : 's'} fixed`);
  if (v.trackingToday) parts.push(`${fmtMoney(v.trackingToday)} paid for tracking`);
  if (v.advisedToday) parts.push(`${v.advisedToday} deliver${v.advisedToday === 1 ? 'y' : 'ies'} booked in ahead`);
  return parts.join(', ');
}
