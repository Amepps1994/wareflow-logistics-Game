/**
 * View models for the Staff tab and the person panel. Pure: state in, data out.
 */
import type { FloorRole, GameState, ShiftId, StaffMember, StaffRole, StaffStatus } from '../../types/game';
import {
  FLOOR_ROLES,
  ROLE_LABEL,
  ROLE_PLURAL,
  ROLE_SHORT,
  SHIFTS,
  SHIFT_BY_ID,
  SKILL,
  STAFF,
  TRAINING_CENTRE,
  vestColor,
  memberWage,
  nextShiftChange,
  shiftAt,
  shiftHours,
  skillLabel,
  skillLevel,
  type SkillLevel,
} from '../config/staff';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import {
  baysInUse,
  checkerAt,
  clerksAtGate,
  dockNeedsChecker,
  learnRate,
  members,
  paceOf,
  parkedOnRoad,
  shiftWagePerHour,
  siteWelfare,
  sortersOnDuty,
  staffActivity,
  trainingCost,
  traitOf,
  uncrewedForklifts,
  wanted,
} from '../systems/staffSystem';
import { dockName, getLayout } from '../layout/siteLayout';
import { carParkCapacity } from '../layout/carPark';
import { breakSeats } from '../config/welfare';
import { SAFETY } from '../config/safety';
import { hasBarriers, hasSafetyTraining, siteSafety } from '../systems/safetySystem';
import { sortLaneCounts } from '../simulation/helpers';
import type { Tone } from './describe';
import { clockString, fmtDuration, gameMinutes } from '../../utils/format';
import { OFFICE_ROLE_DEFS, isOfficeRole } from '../config/office';
import { officeWeight } from '../systems/officeEffects';
import { officeView, type OfficeView } from './office';

export const STAFF_STATUS_LABEL: Record<StaffStatus, string> = {
  offsite: 'Off duty',
  arriving: 'Arriving',
  walking: 'Walking',
  waiting: 'Waiting',
  boarding: 'Boarding',
  working: 'On duty',
  idle: 'Standing by',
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
  /** 1 rookie, 2 skilled, 3 expert. */
  level: SkillLevel;
  levelLabel: string;
  trait: string;
  traitText: string;
  /** An agency temp for the peak season. */
  agency: boolean;
}

/** Someone in the training list: how far they are towards the next level and what training them costs. */
export interface TrainRow {
  id: string;
  name: string;
  role: StaffRole;
  vest: string;
  level: SkillLevel;
  levelLabel: string;
  trait: string;
  traitText: string;
  agency: boolean;
  /** "9 of 16 h to Skilled", or "Expert" at the top. */
  progressText: string;
  progress: number;
  /** Null for an expert. */
  cost: number | null;
}

export interface TrainingCrew {
  shift: ShiftId;
  label: string;
  rows: TrainRow[];
  /** What training everyone below expert up a level costs, and how many that is. */
  total: number;
  trainable: number;
  skilled: number;
  experts: number;
}

export interface RosterRow {
  shift: ShiftId;
  label: string;
  hours: string;
  premium: number;
  current: boolean;
  counts: Record<FloorRole, number>;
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
  /** People on site by role: the floor roles, then everyone from the office under one heading. */
  groups: { role: StaffRole | 'office'; label: string; rows: StaffRow[] }[];
  autoCrew: boolean;
  forklifts: number;
  roster: RosterRow[];
  /** The floor roles the roster shows: sorters only once the site has a sorting area. */
  floorRoles: FloorRole[];
  /** A parcel hub: its sorters push the cages from the chute bank to the holding rows as well as scanning them. */
  hub: boolean;
  max: Record<FloorRole, number>;
  wagesToday: number;
  issues: { key: string; text: string; tone: 'warn' | 'bad' }[];
  /** Each shift's crew with their skills, for the training list. */
  training: TrainingCrew[];
  /** The training centre's level (0: not built). */
  trainingCentre: number;
  /** Cash on hand (whole dollars), for what training is affordable. */
  cash: number;
  /** The site office: desks, who fills them and what they do. */
  office: OfficeView;
  /** The people at the office's desks with their skills, for training them where their work is described. */
  officeTeam: TrainRow[];
  /** The staff car park: bays and how many are taken, and the people parked on the road because it was full. */
  carPark: { level: number; bays: number; used: number; onRoad: number; overflowToday: number };
  /** Staff welfare: the score, the pace it sets (as a percentage either way) and what made it. */
  welfare: { score: number; pacePct: number; reasons: { label: string; delta: number }[]; seats: number; breakroom: number };
  /** Site safety (config/safety.ts): the score and what made it, today's near misses, recent accidents, and whether the two upgrades are in. */
  safety: { score: number; reasons: { label: string; delta: number }[]; nearMissesToday: number; accidentsRecent: number; accidents: number; barriers: boolean; training: boolean };
}

export function staffRow(s: GameState, m: StaffMember): StaffRow {
  const level = skillLevel(m.xp);
  const trait = traitOf(m);
  return {
    id: m.id,
    name: m.name,
    role: m.role,
    shift: m.shift,
    status: STAFF_STATUS_LABEL[m.status],
    tone: STAFF_STATUS_TONE[m.status],
    activity: staffActivity(s, m),
    vest: vestColor(m.role),
    level,
    levelLabel: skillLabel(level),
    trait: trait.label,
    traitText: trait.text,
    agency: !!m.agency,
  };
}

/** Hours on the job towards the next level. */
function progressOf(m: StaffMember): { text: string; progress: number } {
  const level = skillLevel(m.xp);
  if (level >= 3) return { text: `${Math.floor(m.xp)} h on the job`, progress: 1 };
  const from = SKILL.xpFor[level - 1]!;
  const to = SKILL.xpFor[level]!;
  return { text: `${Math.floor(m.xp)} of ${to} h to ${skillLabel((level + 1) as SkillLevel)}`, progress: Math.round(((m.xp - from) / (to - from)) * 100) / 100 };
}

function trainRow(s: GameState, m: StaffMember): TrainRow {
  const level = skillLevel(m.xp);
  const p = progressOf(m);
  const trait = traitOf(m);
  return {
    id: m.id,
    name: m.name,
    role: m.role,
    vest: vestColor(m.role),
    level,
    levelLabel: skillLabel(level),
    trait: trait.label,
    traitText: trait.text,
    agency: !!m.agency,
    progressText: p.text,
    progress: p.progress,
    cost: trainingCost(s, m),
  };
}

const ROLE_ORDER: Record<StaffRole, number> = { operator: 0, checker: 1, clerk: 2, sorter: 3, manager: 4, logistics: 5, accountant: 6, it: 7, sales: 8 };

/** Each shift's crew (everyone still on the roster) with their skills. */
export function trainingCrews(s: GameState): TrainingCrew[] {
  return SHIFTS.map((d) => {
    const crew = members(s)
      .filter((m) => m.shift === d.id && !m.dismissed)
      .sort((a, b) => ROLE_ORDER[a.role] - ROLE_ORDER[b.role] || a.name.localeCompare(b.name));
    const rows = crew.map((m) => trainRow(s, m));
    const priced = rows.filter((r) => r.cost !== null);
    return {
      shift: d.id,
      label: d.label,
      rows,
      total: priced.reduce((a, r) => a + r.cost!, 0),
      trainable: priced.length,
      skilled: rows.filter((r) => r.level === 2).length,
      experts: rows.filter((r) => r.level === 3).length,
    };
  });
}

const ORDER: Record<StaffStatus, number> = { working: 0, handover: 1, alighting: 1, boarding: 2, waiting: 3, walking: 4, idle: 5, arriving: 6, leaving: 7, offsite: 8 };

export function staffView(s: GameState): StaffView {
  const cur = shiftAt(s.time);
  const next = nextShiftChange(s.time);
  const here = members(s).filter((m) => m.status !== 'offsite');
  const sorted = (list: StaffMember[]) => list.sort((a, b) => ORDER[a.status] - ORDER[b.status] || ROLE_ORDER[a.role] - ROLE_ORDER[b.role] || a.name.localeCompare(b.name)).map((m) => staffRow(s, m));
  const groups: StaffView['groups'] = FLOOR_ROLES.map((role) => ({
    role,
    label: ROLE_PLURAL[role],
    rows: sorted(here.filter((m) => m.role === role)),
  }));
  const officeHere = here.filter((m) => isOfficeRole(m.role));
  if (officeHere.length) groups.push({ role: 'office', label: 'Office staff', rows: sorted(officeHere) });
  const L = getLayout(s);
  const sortingArea = L.sortingArea;
  if (!sortingArea) {
    const i = groups.findIndex((g) => g.role === 'sorter');
    if (i >= 0 && !groups[i]!.rows.length) groups.splice(i, 1);
  }
  const issues: StaffView['issues'] = [];
  for (const f of uncrewedForklifts(s).sort((a, b) => a.id.localeCompare(b.id))) {
    issues.push({ key: `fl:${f.id}`, text: `${f.id} has no operator: it stays parked.`, tone: 'bad' });
  }
  for (const d of Object.values(s.docks).sort((a, b) => a.number - b.number)) {
    if (dockNeedsChecker(s, d.id) && !checkerAt(s, d.id) && !here.some((m) => m.post?.kind === 'dock' && m.post.id === d.id)) {
      issues.push({
        key: `dk:${d.id}`,
        text: d.conveyor ? `No dock checker at ${dockName(d)}: the driver unloads onto the conveyor alone, at about half the pace.` : `No dock checker at ${dockName(d)}: each pallet takes about 50 s longer.`,
        tone: 'warn',
      });
    }
  }
  const clerks = clerksAtGate(s);
  if (clerks === 0 && !here.some((m) => m.role === 'clerk' && m.status !== 'leaving')) issues.push({ key: 'gate', text: 'Gate on self-service: check-in takes 2.5 times as long.', tone: 'warn' });
  if (sortingArea) {
    const lanes = sortLaneCounts(s, L);
    if (lanes.unsorted > 0 && sortersOnDuty(s) === 0) {
      const n = lanes.unsorted;
      // at the hub nobody else clears the chutes: the cages wait there and the line backs up to the inbound doors
      const text = L.hub
        ? `Nobody in the sort hall: ${n} cage${n === 1 ? ' waits' : 's wait'} at the chutes unscanned, and nothing reaches the holding rows until a sorter is on.`
        : `Nobody at the sort benches: ${n} pallet${n === 1 ? '' : 's'} in the sort lanes go into the racks unscanned.`;
      issues.push({ key: 'sort', text, tone: 'warn' });
    }
  }
  const onRoad = parkedOnRoad(s);
  if (onRoad > 0) issues.push({ key: 'carpark', text: `Car park full: ${onRoad} ${onRoad === 1 ? 'person is' : 'people are'} parked on the road and walk in through the gate.`, tone: 'warn' });
  const welfare = siteWelfare(s);
  if (welfare.reasons.some((r) => r.label.includes('on break'))) issues.push({ key: 'seats', text: `More people on break than seats: welfare suffers. A bigger breakroom (Upgrades → Site) has more.`, tone: 'warn' });
  const safety = siteSafety(s);
  const hurt = members(s).filter((m) => (m.injuredUntil ?? -1) > s.time);
  for (const m of hurt) issues.push({ key: `hurt:${m.id}`, text: `${m.name} is off work after an accident, back ${clockString(m.injuredUntil!)} tomorrow; the ${SHIFT_BY_ID[m.shift].label.toLowerCase()} shift runs one short.`, tone: 'bad' });
  if (safety.nearMissesToday >= SAFETY.warnMisses || safety.score < SAFETY.warnBelow) {
    issues.push({
      key: 'safety',
      text: `${safety.nearMissesToday} near miss${safety.nearMissesToday === 1 ? '' : 'es'} between people and forklifts today (safety ${safety.score}/100). ${hasBarriers(s) ? '' : 'Pedestrian barriers (Upgrades → Site) keep them apart. '}${hasSafetyTraining(s) ? '' : 'Safety training makes an accident less likely.'}`.trim(),
      tone: safety.accidentsRecent > 0 ? 'bad' : 'warn',
    });
  }
  const minutes = gameMinutes(next.at - s.time);
  return {
    shift: cur,
    shiftLabel: `${SHIFT_BY_ID[cur].label} shift`,
    hours: shiftHours(cur),
    nextLabel: SHIFT_BY_ID[next.shift].label.toLowerCase(),
    nextIn: minutes < 1 ? 'now' : fmtDuration(minutes),
    onSite: here.length,
    rateNow: Math.round(here.reduce((a, m) => a + memberWage(m), 0)),
    groups,
    autoCrew: s.staffing.roster.autoCrew,
    forklifts: Object.keys(s.forklifts).length,
    roster: SHIFTS.map((d) => ({
      shift: d.id,
      label: d.label,
      hours: shiftHours(d.id),
      premium: d.premium,
      current: d.id === cur,
      counts: { operator: wanted(s, d.id, 'operator'), checker: wanted(s, d.id, 'checker'), clerk: wanted(s, d.id, 'clerk'), sorter: wanted(s, d.id, 'sorter') },
      wagePerHour: Math.round(shiftWagePerHour(s, d.id)),
    })),
    floorRoles: FLOOR_ROLES.filter((r) => r !== 'sorter' || sortingArea),
    hub: L.hub,
    max: { operator: Object.keys(s.forklifts).length, checker: STAFF.maxCheckers, clerk: STAFF.maxClerks, sorter: STAFF.maxSorters },
    wagesToday: Math.round(s.staffing.wagesToday),
    issues,
    training: trainingCrews(s),
    trainingCentre: s.upgrades.trainingCentre ?? 0,
    cash: Math.round(s.economy.cash),
    office: officeView(s),
    officeTeam: members(s)
      .filter((m) => isOfficeRole(m.role) && !m.dismissed)
      .sort((a, b) => ROLE_ORDER[a.role] - ROLE_ORDER[b.role] || a.name.localeCompare(b.name))
      .map((m) => trainRow(s, m)),
    carPark: {
      level: s.upgrades.carPark ?? 0,
      bays: carParkCapacity(s.upgrades.carPark ?? 0),
      used: baysInUse(s),
      onRoad: parkedOnRoad(s),
      overflowToday: s.carPark?.overflowToday ?? 0,
    },
    safety: {
      score: Math.round(safety.score),
      reasons: safety.reasons,
      nearMissesToday: safety.nearMissesToday,
      accidentsRecent: safety.accidentsRecent,
      accidents: s.safety?.accidents ?? 0,
      barriers: hasBarriers(s),
      training: hasSafetyTraining(s),
    },
    welfare: {
      score: Math.round(welfare.score),
      pacePct: Math.round((welfare.pace - 1) * 100),
      reasons: welfare.reasons,
      seats: breakSeats(s.upgrades.breakroom ?? 0),
      breakroom: s.upgrades.breakroom ?? 0,
    },
  };
}

export interface PersonView extends StaffRow {
  roleLabel: string;
  shiftLabel: string;
  hours: string;
  wage: number;
  onSiteFor: string;
  post: { kind: 'forklift' | 'dock' | 'truck'; id: string; label: string }[];
  /** An office role: what their role does for the business. */
  officeText: string | null;
  /** A note when they have been taken off the roster (null while on it). */
  dismissed: string | null;
  /** Skill: progress to the next level, what their level does, what training costs. */
  progressText: string;
  progress: number;
  /** What their level and trait do for their work right now. */
  skillText: string;
  /** Experience per hour at the post, if not one ("2× as fast"). */
  learnText: string;
  trainCost: number | null;
  /** The level training would bring. */
  trainTo: string;
}

/** What someone's pace (level and trait) means for their role, e.g. "Drives and handles pallets 7% faster than the standard pace." (A hub's sorter pushes the cages as well.) */
function paceText(m: StaffMember, hub: boolean): string {
  const pct = Math.round((paceOf(m) - 1) * 100);
  if (isOfficeRole(m.role)) {
    const more = Math.round((officeWeight(m) - 1) * 100);
    return more > 0 ? `Their office work goes ${more}% further than a rookie's (skill and trait together).` : 'Their office work counts as one person; skilled and expert staff count for more.';
  }
  if (pct <= 0) return `Works at the standard pace; skilled staff work ${Math.round((SKILL.pace[1]! - 1) * 100)}% faster.`;
  switch (m.role) {
    case 'operator':
      return `Drives and handles pallets ${pct}% faster than the standard pace.`;
    case 'checker':
      return `Pallets change hands ${pct}% faster than the standard pace at the door they check.`;
    case 'clerk':
      return `Checks trucks in and out ${pct}% faster than the standard pace.`;
    case 'sorter':
      return hub ? `Scans the cages and pushes them to the holding rows ${pct}% faster than the standard pace.` : `Scans and labels pallets ${pct}% faster than the standard pace.`;
    default:
      return `Works ${pct}% faster than the standard pace.`;
  }
}

export function personView(s: GameState, id: string): PersonView | null {
  const m = s.staff?.[id];
  if (!m) return null;
  const post: PersonView['post'] = [];
  if (m.post?.kind === 'forklift') post.push({ kind: 'forklift', id: m.post.id, label: m.post.id });
  if (m.post?.kind === 'dock') {
    post.push({ kind: 'dock', id: m.post.id, label: s.docks[m.post.id] ? dockName(s.docks[m.post.id]!) : `Dock ${m.post.id.slice(1)}` });
    const d = s.docks[m.post.id];
    const t = d?.truckId ? s.trucks[d.truckId] : undefined;
    if (t) post.push({ kind: 'truck', id: t.id, label: t.id });
  }
  const mins = m.status !== 'offsite' ? (s.time - m.onSiteSince) / SIM_SECONDS_PER_GAME_MINUTE : -1;
  const level = skillLevel(m.xp);
  const p = progressOf(m);
  const learn = learnRate(s, m);
  return {
    ...staffRow(s, m),
    roleLabel: ROLE_LABEL[m.role],
    shiftLabel: `${SHIFT_BY_ID[m.shift].label} shift`,
    hours: shiftHours(m.shift),
    wage: Math.round(memberWage(m) * 100) / 100,
    onSiteFor: mins < 0 ? '—' : fmtDuration(mins),
    post,
    dismissed: m.dismissed
      ? `Taken off the roster: ${mins < 0 ? 'at home' : 'goes home at the end of this visit'}. Enlarging the shift again within a day brings them back before anyone new is hired.`
      : null,
    officeText: isOfficeRole(m.role) ? OFFICE_ROLE_DEFS[m.role].does : null,
    progressText: p.text,
    progress: p.progress,
    skillText: paceText(m, !!s.building?.hub),
    learnText: learn !== 1 ? `Learning ${learn === TRAINING_CENTRE.learnRate ? '50% faster' : `${+learn.toFixed(1)}× as fast`}` : '',
    trainCost: trainingCost(s, m),
    trainTo: level < 3 ? skillLabel((level + 1) as SkillLevel) : '',
  };
}

export { ROLE_SHORT };
