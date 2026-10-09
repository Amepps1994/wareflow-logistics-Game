/**
 * View models for the Staff tab and the person panel. Pure: state in, data out.
 */
import type { GameState, ShiftId, StaffMember, StaffRole, StaffStatus } from '../../types/game';
import { ROLES, ROLE_LABEL, ROLE_SHORT, SHIFTS, SHIFT_BY_ID, STAFF, VEST_COLOR, nextShiftChange, shiftAt, shiftHours, wageRate } from '../config/staff';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { checkerAt, clerksAtGate, crewed, dockNeedsChecker, members, shiftWagePerHour, staffActivity, wanted } from '../systems/staffSystem';
import type { Tone } from './describe';
import { fmtDuration, gameMinutes } from '../../utils/format';

export const STAFF_STATUS_LABEL: Record<StaffStatus, string> = {
  offsite: 'Off duty',
  arriving: 'Arriving',
  walking: 'Walking',
  waiting: 'Waiting',
  boarding: 'Boarding',
  working: 'On duty',
  idle: 'On break',
  handover: 'Handing over',
  alighting: 'Handing over',
  leaving: 'Going home',
};

export const STAFF_STATUS_TONE: Record<StaffStatus, Tone> = {
  offsite: 'neutral',
  arriving: 'info',
  walking: 'info',
  waiting: 'warn',
  boarding: 'info',
  working: 'good',
  idle: 'neutral',
  handover: 'accent',
  alighting: 'accent',
  leaving: 'neutral',
};

export interface StaffRow {
  id: string;
  name: string;
  role: StaffRole;
  shift: ShiftId;
  status: string;
  tone: Tone;
  activity: string;
  vest: string;
}

export interface RosterRow {
  shift: ShiftId;
  label: string;
  hours: string;
  premium: number;
  current: boolean;
  counts: Record<StaffRole, number>;
  wagePerHour: number;
}

export interface StaffView {
  shift: ShiftId;
  shiftLabel: string;
  hours: string;
  nextLabel: string;
  nextIn: string;
  onSite: number;
  rateNow: number;
  groups: { role: StaffRole; label: string; rows: StaffRow[] }[];
  autoCrew: boolean;
  forklifts: number;
  roster: RosterRow[];
  max: Record<StaffRole, number>;
  wagesToday: number;
  issues: { key: string; text: string; tone: 'warn' | 'bad' }[];
}

export function staffRow(s: GameState, m: StaffMember): StaffRow {
  return {
    id: m.id,
    name: m.name,
    role: m.role,
    shift: m.shift,
    status: STAFF_STATUS_LABEL[m.status],
    tone: STAFF_STATUS_TONE[m.status],
    activity: staffActivity(s, m),
    vest: VEST_COLOR[m.role],
  };
}

const ORDER: Record<StaffStatus, number> = { working: 0, handover: 1, alighting: 1, boarding: 2, waiting: 3, walking: 4, idle: 5, arriving: 6, leaving: 7, offsite: 8 };

export function staffView(s: GameState): StaffView {
  const cur = shiftAt(s.time);
  const next = nextShiftChange(s.time);
  const here = members(s).filter((m) => m.status !== 'offsite');
  const groups = ROLES.map((role) => ({
    role,
    label: role === 'operator' ? 'Forklift operators' : role === 'checker' ? 'Dock checkers' : 'Gate clerks',
    rows: here
      .filter((m) => m.role === role)
      .sort((a, b) => ORDER[a.status] - ORDER[b.status] || a.name.localeCompare(b.name))
      .map((m) => staffRow(s, m)),
  }));
  const issues: StaffView['issues'] = [];
  for (const f of Object.values(s.forklifts).sort((a, b) => a.id.localeCompare(b.id))) {
    if (!crewed(s, f) && !here.some((m) => m.post?.kind === 'forklift' && m.post.id === f.id)) issues.push({ key: `fl:${f.id}`, text: `${f.id} has no operator: it stays parked.`, tone: 'bad' });
  }
  for (const d of Object.values(s.docks).sort((a, b) => a.number - b.number)) {
    if (dockNeedsChecker(s, d.id) && !checkerAt(s, d.id) && !here.some((m) => m.post?.kind === 'dock' && m.post.id === d.id)) {
      issues.push({ key: `dk:${d.id}`, text: `No dock checker at Dock ${d.number}: each pallet takes about 50 s longer.`, tone: 'warn' });
    }
  }
  const clerks = clerksAtGate(s);
  if (clerks === 0 && !here.some((m) => m.role === 'clerk' && m.status !== 'leaving')) issues.push({ key: 'gate', text: 'Gate on self-service: check-in takes 2.5 times as long.', tone: 'warn' });
  const minutes = gameMinutes(next.at - s.time);
  return {
    shift: cur,
    shiftLabel: `${SHIFT_BY_ID[cur].label} shift`,
    hours: shiftHours(cur),
    nextLabel: SHIFT_BY_ID[next.shift].label.toLowerCase(),
    nextIn: minutes < 1 ? 'now' : fmtDuration(minutes),
    onSite: here.length,
    rateNow: Math.round(here.reduce((a, m) => a + wageRate(m.role, m.shift), 0)),
    groups,
    autoCrew: s.staffing.roster.autoCrew,
    forklifts: Object.keys(s.forklifts).length,
    roster: SHIFTS.map((d) => ({
      shift: d.id,
      label: d.label,
      hours: shiftHours(d.id),
      premium: d.premium,
      current: d.id === cur,
      counts: { operator: wanted(s, d.id, 'operator'), checker: wanted(s, d.id, 'checker'), clerk: wanted(s, d.id, 'clerk') },
      wagePerHour: Math.round(shiftWagePerHour(s, d.id)),
    })),
    max: { operator: Object.keys(s.forklifts).length, checker: STAFF.maxCheckers, clerk: STAFF.maxClerks },
    wagesToday: Math.round(s.staffing.wagesToday),
    issues,
  };
}

export interface PersonView extends StaffRow {
  roleLabel: string;
  shiftLabel: string;
  hours: string;
  wage: number;
  onSiteFor: string;
  post: { kind: 'forklift' | 'dock' | 'truck'; id: string; label: string }[];
  dismissed: boolean;
}

export function personView(s: GameState, id: string): PersonView | null {
  const m = s.staff?.[id];
  if (!m) return null;
  const post: PersonView['post'] = [];
  if (m.post?.kind === 'forklift') post.push({ kind: 'forklift', id: m.post.id, label: m.post.id });
  if (m.post?.kind === 'dock') {
    post.push({ kind: 'dock', id: m.post.id, label: `Dock ${m.post.id.slice(1)}` });
    const d = s.docks[m.post.id];
    const t = d?.truckId ? s.trucks[d.truckId] : undefined;
    if (t) post.push({ kind: 'truck', id: t.id, label: t.id });
  }
  const mins = m.status !== 'offsite' ? (s.time - m.onSiteSince) / SIM_SECONDS_PER_GAME_MINUTE : -1;
  return {
    ...staffRow(s, m),
    roleLabel: ROLE_LABEL[m.role],
    shiftLabel: `${SHIFT_BY_ID[m.shift].label} shift`,
    hours: shiftHours(m.shift),
    wage: Math.round(wageRate(m.role, m.shift) * 100) / 100,
    onSiteFor: mins < 0 ? '—' : fmtDuration(mins),
    post,
    dismissed: m.dismissed,
  };
}

export { ROLE_SHORT };
