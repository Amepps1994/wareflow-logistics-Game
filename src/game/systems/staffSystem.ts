/**
 * StaffSystem — people on foot and shift scheduling.
 *
 * Three shifts (day 06–14, evening 14–22, night 22–06) and three roles:
 * forklift operators drive the forklifts (a forklift with nobody aboard takes
 * no work), dock checkers stand at doors where trucks are docked (without one
 * the operator signs for each pallet at the door), and gate clerks check
 * trucks in and out (none: a slow self-service kiosk; two: a fast lane).
 *
 * Each shift's crew is called about 12 game minutes before the shift starts:
 * they walk in from the car park (operators and checkers through the
 * personnel door to the break area, clerks to the gate booth). At the change
 * the new crew takes over: drivers finish the job in hand, park and hand the
 * forklift to the incoming operator standing beside it (one holding position
 * for the player is handed over where it stands), checkers and clerks
 * leave when relieved, and anyone without relief goes home once the work in
 * hand is done. Wages are paid by the game hour for everyone on site.
 *
 * Everyone has a trait (a personal strength, picked like their name) and
 * grows from rookie to skilled to expert with hours at their post, or by
 * training: their own work gets faster and their pay rises. The forklift
 * system asks here how fast the operator aboard drives and handles pallets
 * and how quickly the checker at a door speeds pallets through; the gate's
 * check-in time follows its clerks.
 *
 * Runs after the forklift system; walkers give way to moving forklifts.
 */
import type { Forklift, GameState, OfficeRole, ShiftId, StaffMember, StaffPost, StaffRole, StaffRoster, Staffing, Vec2 } from '../../types/game';
import { FORKLIFT, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import {
  ROLES,
  ROLE_LABEL,
  SHIFT_BY_ID,
  SHIFT_IDS,
  SKILL,
  STAFF,
  TRAINING_CENTRE,
  TRAIT_BY_ID,
  memberWage,
  nextShiftChange,
  shiftAt,
  shiftStartedAt,
  skillLabel,
  skillLevel,
  traitFor,
  wageRate,
  type SkillLevel,
  type TraitDef,
} from '../config/staff';
import { isOfficeRole } from '../config/office';
import { effectiveFixtures } from '../config/sites';
import { WELFARE, breakSeats, welfarePaceOf } from '../config/welfare';
import { officeChanged, officeEffects } from './officeEffects';
import { staffName } from '../../data/people';
import { BREAK_SLOTS, BREAK_TABLE, WALK, breakSlotAt, chargerSide, checkerSpot, nearestWalkNode, parkSide, sortStand, walkGraph, walkRoute, type WalkGraph } from '../layout/walkways';
import { BUILDING, HUB, dockName, getLayout, type SiteLayout } from '../layout/siteLayout';
import { bayAt, carParkBays, roadSpot } from '../layout/carPark';
import { OFFICE_DOOR_IN, deskRoute, inOfficeBlock, officeDesk, pickDesk } from '../layout/officeDesks';
import { officeDesks } from '../config/office';
import type { SimContext } from '../simulation/context';
import { addLedger, notify, slotAccepts, slotFree } from '../simulation/helpers';
import { crossDock } from './inventorySystem';
import { stockedInbound } from './forkliftSystem';
import type { Pallet } from '../../types/game';
import { approachAngle, dist } from '../../utils/math';
import { clockString, dayOf } from '../../utils/format';

const GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;
const NOT_ON_SITE = -1;
const NOT_DISMISSED = -1;
/** Statuses of people who are on site and not on their way home. */
const PRESENT = new Set<StaffMember['status']>(['arriving', 'walking', 'waiting', 'boarding', 'working', 'idle', 'handover']);

// ---------------------------------------------------------------------------
// Roster
// ---------------------------------------------------------------------------

/** Every forklift crewed, a dock checker for every door and one gate clerk, on every shift; sorters come with the sorting area. */
export function defaultRoster(docks = 3): StaffRoster {
  const c = () => ({ operator: 2, checker: docks, clerk: 1, sorter: 0 });
  return { autoCrew: true, counts: { day: c(), evening: c(), night: c() } };
}

/** Nobody in the office until it is rented and the desks filled (Staff tab → Office). */
export function emptyOffice(): Record<OfficeRole, number> {
  return { manager: 0, logistics: 0, accountant: 0, it: 0, sales: 0 };
}

export function emptyStaffing(docks = 3): Staffing {
  return { roster: defaultRoster(docks), office: emptyOffice(), agency: 0, seq: 0, wagesToday: 0, wagesTotal: 0, wageAccumulator: 0, wageDay: 1 };
}

/**
 * People wanted on a shift in a role (with "crew every forklift", one operator per forklift). Office roles work
 * the day shift only: the desks filled in the office count there and nowhere else. The peak season's agency crews
 * come on top of the roster (agencyExtra).
 */
export function wanted(s: GameState, shift: ShiftId, role: StaffRole): number {
  if (isOfficeRole(role)) return shift === 'day' ? (s.staffing.office?.[role] ?? 0) : 0;
  if (role === 'operator' && s.staffing.roster.autoCrew) return Object.keys(s.forklifts).length;
  const base = s.staffing.roster.counts[shift][role];
  return base + agencyExtra(s, role, base);
}

/**
 * What the peak season's agency crews (config/peak.ts) add to a shift's roster in a role, over its `base` count: a
 * sorter per crew where the site has a sorting area (up to the benches' most), and a second gate clerk with the
 * first crew (the fast lane). Nothing in the other roles.
 */
export function agencyExtra(s: GameState, role: StaffRole, base: number): number {
  const crews = s.staffing.agency ?? 0;
  if (crews <= 0) return 0;
  if (role === 'sorter' && effectiveFixtures(s).sortingArea) return Math.max(0, Math.min(STAFF.maxSorters, base + crews) - base);
  if (role === 'clerk') return Math.max(0, Math.min(STAFF.maxClerks, Math.max(base, 2)) - base);
  return 0;
}

/** What one agency crew adds at this site, in words: "a sorter on every shift and a second gate clerk". */
export function agencyCrewAdds(s: GameState): string {
  const sorts = effectiveFixtures(s).sortingArea;
  const clerks = Math.max(...SHIFT_IDS.map((sh) => s.staffing.roster.counts[sh].clerk));
  const parts = [sorts ? 'a sorter on every shift' : '', clerks < 2 ? 'a second gate clerk' : ''].filter(Boolean);
  return parts.length ? parts.join(' and ') : 'nothing more here: the sort benches and the gate are already fully crewed';
}

/** Wages per game hour for a full shift crew as rostered (premium and skill included; anyone still to be hired as a rookie). */
export function shiftWagePerHour(s: GameState, shift: ShiftId): number {
  let sum = 0;
  for (const r of ROLES) {
    const want = wanted(s, shift, r);
    const crew = members(s)
      .filter((m) => m.shift === shift && m.role === r && !m.dismissed)
      .slice(0, want);
    sum += crew.reduce((a, m) => a + memberWage(m), 0) + Math.max(0, want - crew.length) * wageRate(r, shift);
  }
  return sum;
}

/** The payroll as a list, kept until someone is hired or removed (several queries a tick read it). */
const memberLists = new WeakMap<Record<string, StaffMember>, StaffMember[]>();

export function members(s: GameState): StaffMember[] {
  const staff = s.staff as GameState['staff'] | undefined; // absent in states from before staffing
  if (!staff) return [];
  let list = memberLists.get(staff);
  if (!list) {
    list = Object.values(staff);
    memberLists.set(staff, list);
  }
  return list;
}

/** Call after adding or deleting someone in `s.staff`. */
function payrollChanged(s: GameState): void {
  if (s.staff) memberLists.delete(s.staff);
}

export const onSite = (m: StaffMember) => m.status !== 'offsite';

function hire(s: GameState, role: StaffRole, shift: ShiftId, name?: string): StaffMember {
  const n = ++s.staffing.seq;
  const id = `ST-${String(n).padStart(3, '0')}`;
  const trait = traitFor(s.seed, n, role, shift);
  const m: StaffMember = {
    id,
    name: name ?? staffName(s.seed, n),
    role,
    shift,
    status: 'offsite',
    x: WALK.car.x,
    z: WALK.car.z,
    heading: -Math.PI / 2,
    prevX: WALK.car.x,
    prevZ: WALK.car.z,
    prevHeading: -Math.PI / 2,
    path: [],
    speed: 0,
    stride: 0,
    post: null,
    indoor: false,
    timer: 0,
    yieldTo: null,
    blockedFor: 0,
    onSiteSince: NOT_ON_SITE,
    dismissed: false,
    dismissedAt: NOT_DISMISSED,
    trait,
    xp: Math.max(TRAIT_BY_ID[trait].startXp ?? 0, (s.upgrades.trainingCentre ?? 0) >= 2 ? TRAINING_CENTRE.hireXp : 0),
  };
  s.staff[id] = m;
  payrollChanged(s);
  return m;
}

/**
 * Hire or let go so each shift has the people the roster asks for. Someone
 * let go stays on the books for a day (STAFF.rehireHours) and comes back,
 * the most experienced first, before anyone new is hired; they cost nothing
 * while at home (no wages off site, and due() never calls them in).
 */
export function syncRoster(s: GameState): void {
  // strike off anyone let go a day ago who is at home
  for (const m of members(s)) {
    if (!m.dismissed || onSite(m) || s.time - m.dismissedAt < STAFF.rehireHours * GAME_HOUR) continue;
    // (a cage still in their hands would go with them: it goes down in a row first)
    setDownHeld(s, getLayout(s), m);
    delete s.staff[m.id];
    payrollChanged(s);
  }
  for (const shift of SHIFT_IDS) {
    for (const role of ROLES) {
      const want = wanted(s, shift, role);
      // the roster's own people; anyone hired beyond them is an agency temp for the peak season
      const own = isOfficeRole(role) ? want : want - agencyExtra(s, role, s.staffing.roster.counts[shift][role]);
      const list = members(s).filter((m) => m.shift === shift && m.role === role && !m.dismissed);
      if (list.length < want) {
        // bring back the people who were let go (on site or at home), the most experienced first, then hire
        const back = members(s)
          .filter((m) => m.shift === shift && m.role === role && m.dismissed)
          .sort((a, b) => b.xp - a.xp);
        for (const m of back.slice(0, want - list.length)) {
          m.dismissed = false;
          m.dismissedAt = NOT_DISMISSED;
          list.push(m);
        }
        for (let k = list.length; k < want; k++) {
          const m = hire(s, role, shift);
          if (k >= own) m.agency = true;
        }
      } else if (list.length > want) {
        // agency temps go first; then keep the most skilled: let go of the least skilled, those at home before those on
        // site, the newest first
        const order = [...list].sort((a, b) => Number(!!b.agency) - Number(!!a.agency) || skillLevel(a.xp) - skillLevel(b.xp) || Number(onSite(a)) - Number(onSite(b)) || b.id.localeCompare(a.id));
        for (const m of order.slice(0, list.length - want)) {
          m.dismissed = true;
          m.dismissedAt = s.time;
        }
      }
    }
  }
  // the office's effect follows its roster at once
  officeChanged(s);
}

// ---------------------------------------------------------------------------
// Queries used by other systems and the UI
// ---------------------------------------------------------------------------

export function driverOf(s: GameState, f: Forklift): StaffMember | null {
  return f.driverId ? (s.staff?.[f.driverId] ?? null) : null;
}

/** Someone is aboard and driving. */
export function crewed(s: GameState, f: Forklift): boolean {
  const d = driverOf(s, f);
  return !!d && (d.status === 'working' || d.status === 'handover');
}

/** The shift a member belongs to is on (or about to start and they are here early). */
function shiftActive(s: GameState, m: StaffMember): boolean {
  return m.shift === shiftAt(s.time) && !m.dismissed;
}

/** May this forklift take new work? Crewed, by someone whose shift is on. */
export function canWork(s: GameState, f: Forklift): boolean {
  if (!s.staff) return true;
  const d = driverOf(s, f);
  return !!d && d.status === 'working' && shiftActive(s, d);
}

/** Forklifts with nobody aboard and nobody on the way to take them over. */
export function uncrewedForklifts(s: GameState): Forklift[] {
  if (!s.staff) return [];
  const coming = new Set<string>();
  for (const m of members(s)) if (m.post?.kind === 'forklift' && PRESENT.has(m.status)) coming.add(m.post.id);
  for (const m of members(s)) if (m.status === 'alighting' && m.post?.kind === 'forklift') coming.add(m.post.id);
  return Object.values(s.forklifts).filter((f) => !crewed(s, f) && !coming.has(f.id));
}

/** Dock checker standing at this dock's door, if any. */
export function checkerAt(s: GameState, dockId: string): StaffMember | null {
  for (const m of members(s)) {
    if (m.role === 'checker' && m.status === 'working' && m.post?.kind === 'dock' && m.post.id === dockId) return m;
  }
  return null;
}

export function clerksAtGate(s: GameState): number {
  let n = 0;
  for (const m of members(s)) if (m.role === 'clerk' && m.status === 'working' && m.post?.kind === 'gate') n++;
  return n;
}

/** Sorters on site this shift (at the benches, on their way to them, or walking in): the sort lanes will be cleared. */
export function sortersOnDuty(s: GameState): number {
  let n = 0;
  for (const m of members(s)) if (m.role === 'sorter' && PRESENT.has(m.status) && shiftActive(s, m)) n++;
  return n;
}

/** How fast a sorter scans and labels pallets: skill, trait and welfare, and twice as fast with the automated sorter. */
export function sortPace(s: GameState, m: StaffMember): number {
  return paceOf(m) * (traitOf(m).sort ?? 1) * welfarePace(s) * ((s.upgrades.automatedSorting ?? 0) > 0 ? 2 : 1);
}

/** Gate check-in/out time multiplier from the clerks on duty (how many, and how quick they are). */
export function gateFactor(s: GameState): number {
  if (!s.staff) return 1;
  let n = 0;
  let speed = 0;
  for (const m of members(s)) {
    if (m.role !== 'clerk' || m.status !== 'working' || m.post?.kind !== 'gate') continue;
    n++;
    speed += paceOf(m) * (traitOf(m).gate ?? 1) * welfarePace(s);
  }
  if (n === 0) return STAFF.gateNoClerk;
  return (n === 1 ? STAFF.gateOneClerk : STAFF.gateTwoClerks) / (speed / n);
}

// ---------------------------------------------------------------------------
// Welfare: how the crews are looked after, and the pace it sets
// ---------------------------------------------------------------------------

export interface Welfare {
  /** 0..100. */
  score: number;
  /** The pace multiplier for everyone's own work (1 at the neutral score). */
  pace: number;
  /** What made the score, in order: the break area, the breakroom, the office, the car park, crowding. */
  reasons: { label: string; delta: number }[];
}

const welfareCache = new WeakMap<GameState, { tick: number; w: Welfare }>();

/** The site's staff welfare right now (config/welfare.ts), cached for the tick. */
export function siteWelfare(s: GameState): Welfare {
  const hit = welfareCache.get(s);
  if (hit && hit.tick === s.tick) return hit.w;
  const reasons: Welfare['reasons'] = [{ label: 'Break area', delta: WELFARE.base }];
  const level = s.upgrades.breakroom ?? 0;
  if (level > 0) reasons.push({ label: level >= 2 ? 'Welfare suite' : 'Staff breakroom', delta: WELFARE.breakroom[Math.min(2, level)]! });
  if (officeEffects(s).staffed.manager > 0) reasons.push({ label: 'Operations manager', delta: WELFARE.manager });
  const road = s.carPark?.overflowToday ?? 0;
  if (road > 0) reasons.push({ label: `${road} parked on the road today`, delta: -Math.min(WELFARE.roadCap, road * WELFARE.roadEach) });
  let onBreak = 0;
  for (const m of members(s)) if (m.status !== 'offsite' && m.post?.kind === 'break') onBreak++;
  const seats = breakSeats(level);
  if (onBreak > seats) reasons.push({ label: `${onBreak} on break, ${seats} seats`, delta: -WELFARE.crowded });
  const score = Math.max(0, Math.min(100, reasons.reduce((a, r) => a + r.delta, 0)));
  const w = { score, pace: welfarePaceOf(score), reasons };
  welfareCache.set(s, { tick: s.tick, w });
  return w;
}

/** The pace multiplier staff welfare gives everyone's own work right now. */
export function welfarePace(s: GameState): number {
  return s.staff ? siteWelfare(s).pace : 1;
}

/** Something welfare reads was changed by hand (tests, the debug tools): the next read computes afresh. */
export function welfareChanged(s: GameState): void {
  welfareCache.delete(s);
}

// ---------------------------------------------------------------------------
// Skills and traits
// ---------------------------------------------------------------------------

const NO_TRAIT: Omit<TraitDef, 'id'> = { label: '', text: '', roles: [], weight: 0 };

export function traitOf(m: StaffMember): Omit<TraitDef, 'id'> {
  return TRAIT_BY_ID[m.trait] ?? NO_TRAIT;
}

/** How much faster than a rookie someone does all their work (level and trait). */
export function paceOf(m: StaffMember): number {
  return SKILL.pace[skillLevel(m.xp) - 1]! * (traitOf(m).pace ?? 1);
}

export interface OperatorPace {
  /** Driving speed and fork-work speed multipliers (above 1 is faster). */
  drive: number;
  handling: number;
  /** Battery drain multiplier. */
  drain: number;
}

const ROOKIE_PACE: OperatorPace = { drive: 1, handling: 1, drain: 1 };

/** How the operator aboard a forklift drives it (a rookie with no driving trait at neutral welfare: the forklift as specified). */
export function operatorPace(s: GameState, f: Forklift): OperatorPace {
  const d = driverOf(s, f);
  if (!d) return ROOKIE_PACE;
  const t = traitOf(d);
  const p = paceOf(d) * welfarePace(s);
  return { drive: p * (t.drive ?? 1), handling: p * (t.handling ?? 1), drain: t.drain ?? 1 };
}

/** How much faster pallets change hands at a truck door thanks to the dock checker there (1 without one). */
export function doorPace(s: GameState, dockId: string): number {
  const c = checkerAt(s, dockId);
  return c ? paceOf(c) * (traitOf(c).door ?? 1) * welfarePace(s) : 1;
}

/** Experience gained per hour at the post (trait and training centre; the floor learns faster under an operations manager). */
export function learnRate(s: GameState, m: StaffMember): number {
  const coaching = isOfficeRole(m.role) ? 1 : officeEffects(s).learn;
  return (traitOf(m).learn ?? 1) * ((s.upgrades.trainingCentre ?? 0) >= 1 ? TRAINING_CENTRE.learnRate : 1) * coaching;
}

/** What training this person up one level costs, or null when they are an expert already. */
export function trainingCost(s: GameState, m: StaffMember): number | null {
  const level = skillLevel(m.xp);
  if (level >= 3) return null;
  const base = SKILL.trainCost[level]!;
  return Math.round(base * ((s.upgrades.trainingCentre ?? 0) >= 1 ? TRAINING_CENTRE.costFactor : 1));
}

/** Train someone up to the next level (the caller pays). Returns the new level. */
export function trainUp(m: StaffMember): SkillLevel {
  const next = Math.min(3, skillLevel(m.xp) + 1) as SkillLevel;
  m.xp = Math.max(m.xp, SKILL.xpFor[next - 1]!);
  return next;
}

/** Someone's level or trait was set by hand (training, the debug tools, tests): the office's effect follows at once. */
export { officeChanged };

/** Fill in traits and experience for staff from a save made before they existed. */
export function ensureSkills(s: GameState): void {
  for (const m of members(s)) {
    if (!TRAIT_BY_ID[m.trait]) m.trait = traitFor(s.seed, Number(m.id.slice(3)) || 0, m.role, m.shift);
    if (typeof m.xp !== 'number' || !Number.isFinite(m.xp)) m.xp = TRAIT_BY_ID[m.trait].startXp ?? 0;
  }
}

/** Doing the job at their post: driving, at a dock door, at the gate. */
function onTheJob(m: StaffMember): boolean {
  return (m.status === 'working' || m.status === 'handover') && !!m.post && m.post.kind !== 'break';
}

function gainExperience(ctx: SimContext, m: StaffMember): void {
  if (!onTheJob(m)) return;
  const { s, dt } = ctx;
  const before = skillLevel(m.xp);
  m.xp += (dt / GAME_HOUR) * learnRate(s, m);
  const after = skillLevel(m.xp);
  if (after > before) levelledUp(ctx, m, after, 'experience');
}

/** A member of staff reached a new level, on the job or by training. */
export function levelledUp(ctx: SimContext, m: StaffMember, level: SkillLevel, how: 'experience' | 'training'): void {
  const faster = Math.round((SKILL.pace[level - 1]! - 1) * 100);
  const rise = SKILL.payRise[level - 1]!;
  const title = `${m.name} is now ${skillLabel(level)}`;
  const body = `${how === 'experience' ? 'Experience on the job' : 'Training'}: works ${faster}% faster than a rookie ${ROLE_LABEL[m.role].toLowerCase()}, paid $${rise}/h more.`;
  notify(ctx, 'success', title, body, { kind: 'staff', id: m.id }, how === 'experience');
}

// ---------------------------------------------------------------------------
// Placing people
// ---------------------------------------------------------------------------

const insideBuilding = (p: Vec2) => p.x > BUILDING.x0 && p.x < BUILDING.x1 && p.z > BUILDING.z0 && p.z < BUILDING.z1;

function place(m: StaffMember, p: Vec2, heading = m.heading): void {
  m.x = m.prevX = p.x;
  m.z = m.prevZ = p.z;
  m.heading = m.prevHeading = heading;
  m.path = [];
  m.speed = 0;
  m.indoor = insideBuilding(p);
}

/** Where a forklift is waiting for its operator, and the spot to climb aboard from. */
export function boardingSpot(L: SiteLayout, f: Forklift): Vec2 {
  if (f.chargerId) {
    const c = L.chargers.find((k) => k.id === f.chargerId);
    if (c) return chargerSide(c.z);
  }
  if (f.parkedAt?.startsWith('P:')) {
    const px = Number(f.parkedAt.slice(2));
    if (Number.isFinite(px)) return parkSide(px);
  }
  // beside it, on the side towards the dock wall
  const side = Math.sin(f.heading) > 0.5 ? -1 : 1;
  return { x: f.x - Math.sin(f.heading) * 1.25 * side, z: f.z + Math.cos(f.heading) * 1.25 * side };
}

/**
 * Where to meet a forklift to take it over: beside its parking spot or
 * charger, or beside it if it stands still; null while it is out working
 * (the operator waits in the break area until it parks).
 */
function meetingSpot(L: SiteLayout, f: Forklift): Vec2 | null {
  if (f.chargerId || f.parkedAt?.startsWith('P:') || freeForHandover(f)) return boardingSpot(L, f);
  return null;
}

/** A free seat in the break area (the seats the breakroom level gives; everyone shares when it is full). */
function breakSlot(s: GameState, m: StaffMember): number {
  const seats = Math.min(BREAK_SLOTS.length, breakSeats(s.upgrades.breakroom ?? 0));
  const used = new Set<number>();
  for (const o of members(s)) if (o !== m && o.post?.kind === 'break' && onSite(o)) used.add(o.post.slot);
  let best = 0;
  for (let i = 0; i < seats; i++) {
    if (!used.has(i)) {
      best = i;
      break;
    }
    best = (m.id.charCodeAt(m.id.length - 1) + i) % seats;
  }
  return best;
}

function postSpot(s: GameState, L: SiteLayout, post: StaffPost): Vec2 | null {
  switch (post.kind) {
    case 'break':
      return breakSlotAt(L, post.slot);
    case 'office':
      return WALK.officeDoor;
    case 'sort':
      return sortStand(L, post.slot);
    case 'repack':
      return L.repack?.stand ?? null;
    case 'gate':
      return WALK.gateSlots[post.slot] ?? WALK.gateSlots[0]!;
    case 'dock': {
      const d = L.docks.find((k) => k.id === post.id);
      return d ? checkerSpot(d) : null;
    }
    case 'forklift': {
      const f = s.forklifts[post.id];
      return f ? meetingSpot(L, f) : null;
    }
  }
}

function postNode(L: SiteLayout, g: WalkGraph, post: StaffPost, spot: Vec2): string {
  switch (post.kind) {
    case 'break':
      return `seat${post.slot % BREAK_SLOTS.length}`;
    case 'office':
      return 'officeDoor';
    case 'sort': {
      const n = Math.max(1, L.sortStands.length);
      return `srt${((post.slot % n) + n) % n}`;
    }
    case 'repack':
      return 'rpk';
    case 'gate':
      return `gate${post.slot}`;
    case 'dock':
      return `dk:${post.id}`;
    case 'forklift': {
      // the walkway node closest to the boarding spot
      let best = 'brk';
      let bd = Infinity;
      for (const [id, n] of Object.entries(g.nodes)) {
        if (!g.indoor.has(id) || id.startsWith('seat')) continue;
        const d = Math.hypot(n.x - spot.x, n.z - spot.z);
        if (d < bd) {
          bd = d;
          best = id;
        }
      }
      void L;
      return best;
    }
  }
}

/** Send someone on their way to a post. */
function goTo(s: GameState, L: SiteLayout, m: StaffMember, post: StaffPost, status: StaffMember['status'] = 'walking'): void {
  const spot = postSpot(s, L, post);
  m.post = post;
  m.status = status;
  if (!spot) {
    // nowhere to go yet: wait in the break area
    const g = walkGraph(L);
    const seat = breakSlotAt(L, breakSlot(s, m));
    m.path = dist(m, seat) > 0.3 && m.indoor ? walkRoute(g, { x: m.x, z: m.z }, true, 'brk', seat) : m.indoor ? [] : walkRoute(g, { x: m.x, z: m.z }, false, 'brk', seat);
    return;
  }
  const g = walkGraph(L);
  const node = postNode(L, g, post, spot);
  const exact = g.nodes[node] && dist(g.nodes[node], spot) < 0.05;
  m.path = walkRoute(g, { x: m.x, z: m.z }, m.indoor, node, exact ? undefined : spot);
}

// ---------------------------------------------------------------------------
// The car park: everyone drives in
// ---------------------------------------------------------------------------

/** Bays taken by the people on site (bay numbers), and the spots along the kerb (k) taken by those parked on the road instead. */
function carsParked(s: GameState, except?: StaffMember): { taken: Set<number>; road: Set<number> } {
  const taken = new Set<number>();
  const road = new Set<number>();
  for (const o of members(s)) {
    if (o === except || o.status === 'offsite' || o.bay === undefined) continue;
    if (o.bay >= 0) taken.add(o.bay);
    else road.add(-1 - o.bay);
  }
  return { taken, road };
}

/**
 * Park a car on arrival: the first free bay, or, with every bay taken, the first free spot on the public road outside
 * the gate (bay -1-k for spot k; a car that has left frees its spot), which the day's welfare remembers. Returns where
 * the driver stands by the car.
 */
function parkCar(s: GameState, m: StaffMember, count = true): Vec2 {
  const bays = carParkBays(s.upgrades.carPark ?? 0);
  const { taken, road } = carsParked(s, m);
  const free = bays.find((b) => !taken.has(b.id));
  if (free) {
    m.bay = free.id;
    return free.front;
  }
  let k = 0;
  while (road.has(k)) k++;
  m.bay = -1 - k;
  if (count && s.carPark) s.carPark.overflowToday++;
  return roadSpot(k).front;
}

/** Where someone's car stands (the spot beside it they walk to and from); the footpath junction for anyone without one. */
export function carSpot(s: GameState, m: StaffMember): Vec2 {
  if (m.bay === undefined) return WALK.car;
  if (m.bay < 0) return roadSpot(-1 - m.bay).front;
  return bayAt(s.upgrades.carPark ?? 0, m.bay)?.front ?? WALK.car;
}

/** Everyone on site without a car yet (a new game, a save from before the car park) gets a bay, or the road. */
export function assignBays(s: GameState): void {
  for (const m of members(s)) if (m.status !== 'offsite' && m.bay === undefined) parkCar(s, m, false);
}

/** People on site whose car is on the public road because the car park was full. */
export function parkedOnRoad(s: GameState): number {
  return carsParked(s).road.size;
}

/** Bays in use right now. */
export function baysInUse(s: GameState): number {
  return carsParked(s).taken.size;
}

function sendHome(s: GameState, L: SiteLayout, m: StaffMember): void {
  // a cage in their hands goes down in a row before they go: in nobody's hands it would be stock lost
  setDownHeld(s, L, m);
  const g = walkGraph(L);
  const car = carSpot(s, m);
  // from inside the office block: back along the corridor and out through its door, then on to the car
  const inside = m.post?.kind === 'office' && inOfficeBlock(m);
  const desk = m.post?.kind === 'office' ? officeDesk(m.post.slot) : null;
  m.post = null;
  m.sorting = null;
  // a train gathered at the bank but not pushed stays there for the others
  m.gathered = [];
  m.status = 'leaving';
  if (inside && desk) {
    const out = [...deskRoute(desk)].reverse();
    // from wherever they are on the way in or at the desk: the rest of the way out
    const at = out.findIndex((p) => dist(p, m) < 0.3);
    m.path = [...out.slice(at >= 0 ? at + 1 : 0), OFFICE_DOOR_IN, WALK.officeDoor, ...walkRoute(g, WALK.officeDoor, false, nearestWalkNode(g, car, false), car)];
    return;
  }
  // back to the car, wherever it was left
  m.path = walkRoute(g, { x: m.x, z: m.z }, m.indoor, nearestWalkNode(g, car, false), car);
}

function arrive(s: GameState, L: SiteLayout, m: StaffMember): void {
  place(m, parkCar(s, m), -Math.PI / 2);
  m.onSiteSince = s.time;
  m.blockedFor = 0;
  m.yieldTo = null;
  if (m.role === 'clerk') {
    // wait by the booth until a window is free
    m.post = null;
    m.status = 'arriving';
    m.path = walkRoute(walkGraph(L), { x: m.x, z: m.z }, false, 'g2');
  } else if (isOfficeRole(m.role)) goTo(s, L, m, { kind: 'office', slot: freeDesk(s, m) }, 'arriving');
  else goTo(s, L, m, { kind: 'break', slot: breakSlot(s, m) }, 'arriving');
}

/**
 * Put the crew of the shift on the clock at their posts straight away: for a
 * new game, a newly opened site, or a save from before staff existed.
 * Operators already aboard are named after the forklift's previous operator
 * when `keepNames` is set.
 */
export function crewAtPosts(s: GameState, L: SiteLayout, keepNames = false): void {
  s.staff ??= {};
  s.staffing ??= emptyStaffing();
  syncRoster(s);
  const cur = shiftAt(s.time);
  const crew = members(s).filter((m) => m.shift === cur && !m.dismissed);
  // they came in at the start of the shift
  const since = Math.min(s.time, shiftStartedAt(s.time));
  for (const m of crew) m.onSiteSince = since;
  const forklifts = Object.values(s.forklifts).sort((a, b) => a.id.localeCompare(b.id));
  const ops = crew.filter((m) => m.role === 'operator');
  forklifts.forEach((f, i) => {
    const m = ops[i];
    if (!m) {
      f.driverId = null;
      f.operator = 'No operator';
      return;
    }
    if (keepNames && f.operator && f.operator !== 'No operator') m.name = f.operator;
    seat(s, m, f);
  });
  for (const m of ops.slice(forklifts.length)) {
    m.post = { kind: 'break', slot: breakSlot(s, m) };
    m.status = 'idle';
    place(m, breakSlotAt(L, m.post.slot), 0);
  }
  let gateSlot = 0;
  for (const m of crew) {
    if (m.role === 'operator') continue;
    if (m.role === 'clerk' && gateSlot < WALK.gateSlots.length) {
      m.post = { kind: 'gate', slot: gateSlot++ };
      m.status = 'working';
      place(m, WALK.gateSlots[m.post.slot]!, Math.PI);
    } else if (m.role === 'checker') {
      const busy = L.docks.find((d) => dockNeedsChecker(s, d.id) && !checkerAt(s, d.id));
      if (busy) {
        m.post = { kind: 'dock', id: busy.id };
        m.status = 'working';
        place(m, checkerSpot(busy), busy.side === 'north' ? -Math.PI / 2 : Math.PI / 2);
      } else {
        m.post = { kind: 'break', slot: breakSlot(s, m) };
        m.status = 'idle';
        place(m, breakSlotAt(L, m.post.slot), 0);
      }
    } else if (isOfficeRole(m.role)) {
      // at their desk in the office block
      m.post = { kind: 'office', slot: freeDesk(s, m) };
      m.status = 'working';
      sitAtDesk(m);
    } else if (m.role === 'sorter') {
      // in the break area until the next pass sends them to the sort benches
      m.post = { kind: 'break', slot: breakSlot(s, m) };
      m.status = 'idle';
      place(m, breakSlotAt(L, m.post.slot), 0);
    } else {
      m.post = null;
      m.status = 'idle';
      place(m, { x: WALK.gateSlots[0]!.x + 2, z: LANES_GATE_WAIT_Z }, Math.PI);
    }
  }
  // their cars are in the car park already
  assignBays(s);
}

const LANES_GATE_WAIT_Z = WALK.gateSlots[0]!.z - 3.4;

/** The desk in the office block for someone of this role: their room's when the office has it, else a free pod desk (layout/officeDesks.ts). */
function freeDesk(s: GameState, m: StaffMember): number {
  const taken = new Set<number>();
  for (const o of members(s)) if (o !== m && o.post?.kind === 'office' && o.status !== 'offsite' && o.status !== 'leaving') taken.add(o.post.slot);
  const slot = pickDesk(m.role as OfficeRole, Math.max(1, officeDesks(s.upgrades.siteOffice ?? 0)), taken);
  return slot >= 0 ? slot : 0;
}

/** At their desk (the office block is not the warehouse: `indoor` stays false). */
function sitAtDesk(m: StaffMember): void {
  const desk = officeDesk(m.post?.kind === 'office' ? m.post.slot : 0);
  place(m, desk, desk.heading);
  m.indoor = false;
}

function seat(s: GameState, m: StaffMember, f: Forklift): void {
  m.post = { kind: 'forklift', id: f.id };
  m.status = 'working';
  if (m.onSiteSince === NOT_ON_SITE) m.onSiteSince = s.time;
  f.driverId = m.id;
  f.operator = m.name;
  place(m, { x: f.x, z: f.z }, f.heading);
  m.indoor = true;
}

// ---------------------------------------------------------------------------
// The shift timeline: calling crews, handing over, going home
// ---------------------------------------------------------------------------

/** Is this member's crew due on site now (their shift, or the next one about to start)? */
function due(s: GameState, m: StaffMember): boolean {
  // off the roster, or off work after an accident (systems/safetySystem.ts)
  if (m.dismissed || (m.injuredUntil ?? -1) > s.time) return false;
  if (m.shift === shiftAt(s.time)) return true;
  const next = nextShiftChange(s.time);
  return m.shift === next.shift && next.at - s.time <= STAFF.callLeadMinutes * SIM_SECONDS_PER_GAME_MINUTE;
}

export function dockNeedsChecker(s: GameState, dockId: string): boolean {
  const d = s.docks[dockId];
  const t = d?.truckId ? s.trucks[d.truckId] : undefined;
  if (!t || t.assignedDock !== dockId) return false;
  // on its way in, reversing on, or at the door
  return t.status === 'movingToDock' || t.status === 'docking' || t.status === 'loading' || t.status === 'unloading' || t.status === 'waiting';
}

/** A forklift is free to change drivers: no job in hand and not driving anywhere. */
function freeForHandover(f: Forklift): boolean {
  if (f.taskId || f.carried) return false;
  const step = f.steps[f.stepIndex];
  return !f.steps.length || step?.op === 'charge';
}

function assignPosts(ctx: SimContext, cur: ShiftId): void {
  const { s, L } = ctx;
  const crew = members(s).filter((m) => m.shift === cur && !m.dismissed && PRESENT.has(m.status));
  const arrived = (m: StaffMember) => m.status === 'idle' || (m.status === 'walking' && m.post?.kind === 'break');
  const free = (role: StaffRole) => crew.filter((m) => m.role === role && arrived(m) && (!m.post || m.post.kind === 'break'));

  // operators: every forklift without a driver of this shift gets one
  const ops = crew.filter((m) => m.role === 'operator');
  const covered = new Set(ops.filter((m) => m.post?.kind === 'forklift').map((m) => (m.post as { id: string }).id));
  const idleOps = free('operator');
  for (const f of Object.values(s.forklifts).sort((a, b) => a.id.localeCompare(b.id))) {
    if (covered.has(f.id) || f.brokenUntil > s.time + 600) continue;
    const m = idleOps.shift();
    if (!m) break;
    goTo(s, L, m, { kind: 'forklift', id: f.id });
    covered.add(f.id);
  }

  // dock checkers: docks with a truck on them (a checker whose truck has gone can move on)
  const checkers = crew.filter((m) => m.role === 'checker');
  const idleCheckers = [
    ...free('checker'),
    ...checkers.filter((m) => m.post?.kind === 'dock' && !dockNeedsChecker(s, m.post.id) && (m.status === 'working' || m.status === 'walking')),
  ];
  for (const d of L.docks) {
    if (!dockNeedsChecker(s, d.id)) continue;
    if (checkers.some((m) => m.post?.kind === 'dock' && m.post.id === d.id)) continue;
    if (!idleCheckers.length) break;
    const spot = checkerSpot(d);
    idleCheckers.sort((a, b) => dist(a, spot) - dist(b, spot));
    goTo(s, L, idleCheckers.shift()!, { kind: 'dock', id: d.id });
  }
  // a checker whose truck has gone waits a minute by the door, then goes back to the break area
  for (const m of checkers) {
    if (m.post?.kind !== 'dock') continue;
    if (dockNeedsChecker(s, m.post.id)) {
      m.timer = s.time;
      continue;
    }
    if (m.status === 'working' && s.time - m.timer > STAFF.idleReturnSeconds) goTo(s, L, m, { kind: 'break', slot: breakSlot(s, m) });
  }

  // gate clerks: the booth window first, then the barrier
  const clerks = crew.filter((m) => m.role === 'clerk');
  const idleClerks = crew.filter((m) => m.role === 'clerk' && !m.post && (m.status === 'idle' || m.status === 'arriving' || m.status === 'walking'));
  for (let slot = 0; slot < WALK.gateSlots.length; slot++) {
    if (clerks.some((m) => m.post?.kind === 'gate' && m.post.slot === slot)) continue;
    const m = idleClerks.shift();
    if (!m) break;
    goTo(s, L, m, { kind: 'gate', slot });
  }

  // sorters: a stand each at the sort benches (without a sorting area they wait in the break area)
  if (L.sortingArea) {
    const stands = Math.max(1, L.sortStands.length);
    const taken = new Set(crew.filter((m) => m.role === 'sorter' && m.post?.kind === 'sort').map((m) => (m.post as { slot: number }).slot % stands));
    for (const m of free('sorter')) {
      let slot = 0;
      while (slot < stands && taken.has(slot)) slot++;
      slot %= stands;
      taken.add(slot);
      goTo(s, L, m, { kind: 'sort', slot });
    }
  }
}

/**
 * A sorter's beat: scanning the cage at their stand (STAFF.sortSeconds at the member's pace), or walking to the
 * nearest cage that wants scanning. At the hub a scanned cage joins the sorter's cage train, and the train is
 * pushed to the holding rows once it is full (STAFF.cageTrain) or nothing more is waiting at the bank, as a porter
 * pulls a train of cages; a damaged cage goes to the repack bench on its own, and is repacked there on the same
 * beat, at the bench's stand, over STAFF.repackSeconds.
 */
function sortBeat(ctx: SimContext, m: StaffMember): void {
  const { s, L, dt } = ctx;
  if (m.pushing) {
    pushBeat(ctx, m);
    return;
  }
  if (m.path.length) {
    walk(ctx, m);
    return;
  }
  m.speed = 0;
  face(m, Math.PI / 2, dt);
  const kindOf = (p: Pallet) => (p.loc.kind === 'slot' ? L.slots[p.loc.slotId]?.kind : undefined);
  const cur = m.sorting ? s.pallets[m.sorting] : undefined;
  if (cur && kindOf(cur) === 'sort' && !cur.sorted && !cur.taskId) {
    if (s.time - m.timer >= STAFF.sortSeconds / sortPace(s, m)) {
      finishSort(ctx, m, cur);
      if (L.hub) {
        // scanned: an open order short of it has it on its books from here (the pick is made from the holding row)
        if (!cur.damaged && cur.loc.kind === 'slot') crossDock(ctx, cur, cur.loc.slotId, false);
        gather(ctx, m, cur);
      }
    }
    return;
  }
  if (cur && kindOf(cur) === 'repack' && cur.damaged && !cur.taskId) {
    if (s.time - m.timer >= STAFF.repackSeconds / sortPace(s, m)) {
      finishRepack(ctx, m, cur);
      if (L.hub) startPush(ctx, m, [cur]);
    }
    return;
  }
  m.sorting = null;
  // what the others are on (their scan, their train), and this sorter's own train, which waits for its push
  const claimed = new Set<string>();
  for (const o of members(s)) {
    if (o === m) continue;
    if (o.sorting) claimed.add(o.sorting);
    for (const id of o.gathered ?? []) claimed.add(id);
  }
  for (const id of m.gathered ?? []) claimed.add(id);
  let best: { p: Pallet; post: StaffPost; stand: Vec2 } | null = null;
  let bd = Infinity;
  for (const sid of L.sortSlotIds) {
    const pid = s.slots[sid]?.palletId;
    const p = pid ? s.pallets[pid] : undefined;
    // at the hub a sorted cage still at the bank waits to be pushed (nowhere to put it before, or its sorter went off shift)
    if (!p || (p.sorted && !L.hub) || p.taskId || claimed.has(p.id)) continue;
    const def = L.slots[sid]!;
    const d = Math.abs(def.x - m.x);
    if (d < bd) {
      bd = d;
      best = { p, post: { kind: 'sort', slot: def.bay }, stand: sortStand(L, def.bay) };
    }
  }
  if (L.repack) {
    for (const sid of L.repackSlotIds) {
      const pid = s.slots[sid]?.palletId;
      const p = pid ? s.pallets[pid] : undefined;
      if (!p || (!p.damaged && !L.hub) || p.taskId || claimed.has(p.id)) continue;
      const d = Math.abs(L.slots[sid]!.x - m.x);
      if (d < bd) {
        bd = d;
        best = { p, post: { kind: 'repack' }, stand: L.repack.stand };
      }
    }
  }
  if (!best) {
    // nothing more at the bank: the train goes as it is
    if (L.hub && m.gathered?.length) pushGathered(ctx, m);
    return;
  }
  // a full train goes before another cage is scanned
  if (L.hub && (m.gathered?.length ?? 0) >= STAFF.cageTrain) {
    pushGathered(ctx, m);
    return;
  }
  m.sorting = best.p.id;
  m.timer = s.time;
  // to the stand by that lane (or the repack bench), if not there already (arriving sets the timer again)
  const there = m.post?.kind === best.post.kind && (best.post.kind !== 'sort' || (m.post as { slot: number }).slot === best.post.slot) && dist(m, best.stand) <= 0.3;
  if (!there) goTo(s, L, m, best.post, 'walking');
  else if (L.hub && (best.p.sorted || best.post.kind === 'repack') && !(best.post.kind === 'repack' && best.p.damaged)) {
    // already sorted (or repacked): into the train (a damaged one goes to the bench on its own)
    m.sorting = null;
    if (best.p.damaged && best.post.kind === 'sort') startPush(ctx, m, [best.p]);
    else gather(ctx, m, best.p);
  }
}

/**
 * A scanned cage joins the sorter's train (it stays at its chute until the push), and the train goes once it is
 * full. A damaged cage goes to the repack bench on its own: a train in hand goes first, and the damaged cage waits
 * at the bank for the next beat.
 */
function gather(ctx: SimContext, m: StaffMember, p: Pallet): void {
  if (p.damaged) {
    if (m.gathered?.length) pushGathered(ctx, m);
    else startPush(ctx, m, [p]);
    return;
  }
  (m.gathered ??= []).push(p.id);
  if (m.gathered.length >= STAFF.cageTrain) pushGathered(ctx, m);
}

/** The gathered train sets off (what is still at the bank of it; the rest is cleared). */
function pushGathered(ctx: SimContext, m: StaffMember): void {
  const { s, L } = ctx;
  const cages = (m.gathered ?? [])
    .map((id) => s.pallets[id])
    .filter((p): p is Pallet => !!p && p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'sort' && !p.taskId);
  m.gathered = [];
  if (cages.length) startPush(ctx, m, cages);
}

/**
 * The hub's sorter pushes a train of cages on from the bank: one that arrived damaged to the repack bench (when it
 * has a free position, on its own), the others to holding row positions side by side, the first the nearest free
 * one by the walk (nearestRowSlot) and the rest beside it. Nowhere to put one: it waits at the bank for a later beat.
 */
function startPush(ctx: SimContext, m: StaffMember, cages: Pallet[]): void {
  const { s, L } = ctx;
  const list = cages.filter((p) => p.loc.kind === 'slot' && !p.taskId);
  const first = list[0];
  if (!first || first.loc.kind !== 'slot') return;
  const from = L.slots[first.loc.slotId]!;
  const booked: { p: Pallet; to: string }[] = [];
  let node: string;
  let spot: Vec2;
  if (first.damaged && from.kind === 'sort') {
    const to = L.repackSlotIds.find((id) => slotFree(s, id)) ?? null;
    if (!to || !L.repack) return;
    booked.push({ p: first, to });
    node = 'rpk';
    spot = L.repack.stand;
  } else {
    const lead = nearestRowSlot(ctx, first.sku, from.x);
    if (!lead) return;
    booked.push({ p: first, to: lead });
    const at = L.slots[lead]!;
    const near = { x: L.nodes[at.node]?.x ?? at.x, z: at.z };
    for (const p of list.slice(1)) {
      if (p.damaged) continue;
      const to = nearestRowSlot(ctx, p.sku, from.x, near, new Set(booked.map((b) => b.to)));
      if (to) booked.push({ p, to });
    }
    node = `w:${at.node}`;
    spot = near;
  }
  for (const { p, to } of booked) {
    s.slots[to]!.reservedBy = `push:${m.id}`;
    if (p.loc.kind === 'slot') s.slots[p.loc.slotId]!.palletId = null;
    p.loc = { kind: 'staff', memberId: m.id };
  }
  m.pushing = booked[0]!.p.id;
  m.pushTo = booked[0]!.to;
  m.train = booked.slice(1).map((b) => ({ id: b.p.id, to: b.to }));
  m.sorting = null;
  const g = walkGraph(L);
  const gn = g.nodes[node];
  m.path = gn ? walkRoute(g, { x: m.x, z: m.z }, true, node, dist(gn, spot) < 0.05 ? undefined : spot) : [spot];
  m.status = 'walking';
}

/**
 * The holding row position a cage is pushed to: the nearest free one by the walk (along the aisle mouths from the
 * bank, then down the aisle), or, for the rest of a train, the nearest to the first's (`near`, the same aisle before
 * the next). Cold and hazard goods still go to their rooms (slotAccepts); `taken` are the positions the train has.
 */
function nearestRowSlot(ctx: SimContext, sku: string, fromX: number, near?: Vec2, taken?: Set<string>): string | null {
  const { s, L } = ctx;
  let best: string | null = null;
  let bd = Infinity;
  for (const id of L.rackSlotIds) {
    if (taken?.has(id) || !slotFree(s, id)) continue;
    const def = L.slots[id]!;
    if (!slotAccepts(def, sku)) continue;
    const nx = L.nodes[def.node]?.x ?? def.x;
    const d = near ? Math.abs(nx - near.x) * 4 + Math.abs(def.z - near.z) : Math.abs(nx - fromX) + Math.abs(def.z - HUB.rowBays[0]!) + def.level * 6;
    if (d < bd) {
      bd = d;
      best = id;
    }
  }
  return best;
}

/** Where a pusher stands to set a cage down in `slotId`. */
function pushSpot(L: SiteLayout, slotId: string): Vec2 {
  const def = L.slots[slotId]!;
  if (def.kind === 'repack' && L.repack) return L.repack.stand;
  return { x: L.nodes[def.node]?.x ?? def.x, z: def.z };
}

/** A cage set down in a position: its books kept as a forklift's put-away keeps them (forkliftSystem.doDrop). */
function setDown(ctx: SimContext, m: StaffMember, p: Pallet, slotId: string): void {
  setDownAt(ctx.s, ctx.L, m, p, slotId);
}

/**
 * Everything a sorter holds goes down now: each cage of the train into its booked position (or the nearest free one
 * of its kind, or back into a free chute lane at the bank), every booking of theirs cleared, the errand dropped. For a
 * pusher taken off the floor at once (struck by a forklift, systems/safetySystem), sent home or struck off the roster:
 * a cage left in the hands of someone who is not there is stock lost, and its booking a position lost. (Before
 * 24 October 2026 an injured sorter kept the train in hand off site, and a dismissed one took it off the books.)
 */
export function setDownHeld(s: GameState, L: SiteLayout, m: StaffMember): void {
  const held = Object.values(s.pallets).filter((p) => p.loc.kind === 'staff' && p.loc.memberId === m.id);
  const booked = new Map<string, string>();
  if (m.pushing && m.pushTo) booked.set(m.pushing, m.pushTo);
  for (const t of m.train ?? []) booked.set(t.id, t.to);
  const used = new Set<string>();
  for (const p of held) {
    const to = booked.get(p.id);
    const pool = to && L.slots[to]?.kind === 'repack' ? L.repackSlotIds : L.rackSlotIds;
    let slotId = to && s.slots[to] && !s.slots[to].palletId && !used.has(to) ? to : null;
    slotId ??= pool.find((id) => !used.has(id) && slotFree(s, id) && slotAccepts(L.slots[id]!, p.sku)) ?? null;
    slotId ??= L.sortSlotIds.find((id) => !used.has(id) && slotFree(s, id)) ?? null;
    // nowhere at all (every position taken): it stays in hand for the next beat's chance
    if (!slotId) continue;
    used.add(slotId);
    setDownAt(s, L, m, p, slotId);
  }
  for (const st of Object.values(s.slots)) if (st.reservedBy === `push:${m.id}`) st.reservedBy = null;
  if (held.every((p) => p.loc.kind !== 'staff')) {
    m.pushing = null;
    m.pushTo = null;
    m.train = [];
  }
  m.gathered = [];
}

function setDownAt(s: GameState, L: SiteLayout, m: StaffMember, p: Pallet, slotId: string): void {
  const st = s.slots[slotId]!;
  st.palletId = p.id;
  if (st.reservedBy === `push:${m.id}`) st.reservedBy = null;
  p.loc = { kind: 'slot', slotId };
  s.metrics.pushedToday = (s.metrics.pushedToday ?? 0) + 1;
  const def = L.slots[slotId]!;
  if (def.kind === 'rack') {
    const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
    if (!sh || sh.type === 'inbound') {
      if (sh) {
        sh.loaded++;
        stockedInbound(s, sh);
      }
      p.shipmentId = null;
    }
    s.metrics.putawayToday++;
    p.receivedAt = s.time;
  }
}

/**
 * On the way with the train, and at the end of it: every cage set down in its position (or the nearest free one of
 * the same kind, if its own went), and on to the next cage from here. A pusher sent elsewhere meanwhile (a break, a
 * handover) walks on to the position first.
 */
function pushBeat(ctx: SimContext, m: StaffMember): void {
  const { s, L } = ctx;
  const p = m.pushing ? s.pallets[m.pushing] : undefined;
  const to = m.pushTo ? s.slots[m.pushTo] : undefined;
  if (!p || !to || p.loc.kind !== 'staff' || p.loc.memberId !== m.id) {
    // the lead cage or its position went (a save from another day, a sold-off row): the errand is dropped, each
    // cage still in hand set down in the nearest free position
    for (const t of [p ? { id: p.id, to: m.pushTo ?? '' } : null, ...(m.train ?? [])]) {
      if (!t) continue;
      const q = s.pallets[t.id];
      if (!q || q.loc.kind !== 'staff' || q.loc.memberId !== m.id) continue;
      const free = (s.slots[t.to] && !s.slots[t.to]!.palletId ? t.to : null) ?? L.rackSlotIds.find((id) => slotFree(s, id)) ?? null;
      if (free) setDown(ctx, m, q, free);
    }
    for (const id of [m.pushTo, ...(m.train ?? []).map((t) => t.to)]) if (id && s.slots[id]?.reservedBy === `push:${m.id}`) s.slots[id].reservedBy = null;
    m.pushing = null;
    m.pushTo = null;
    m.train = [];
    return;
  }
  if (m.path.length) {
    walk(ctx, m);
    return;
  }
  // not there (sent somewhere else meanwhile): back on the way to the position
  const spot = pushSpot(L, m.pushTo!);
  if (dist(m, spot) > 1.2) {
    const g = walkGraph(L);
    const node = L.slots[m.pushTo!]!.kind === 'repack' ? 'rpk' : `w:${L.slots[m.pushTo!]!.node}`;
    const gn = g.nodes[node];
    m.path = gn ? walkRoute(g, { x: m.x, z: m.z }, m.indoor, node, dist(gn, spot) < 0.05 ? undefined : spot) : [spot];
    m.status = 'walking';
    if (!m.path.length) m.path = [spot];
    return;
  }
  // arrived: every cage of the train goes down where it was booked (or the nearest free position of its kind)
  const drops = [{ id: p.id, to: m.pushTo! }, ...(m.train ?? [])];
  const used = new Set<string>();
  for (const t of drops) {
    const q = s.pallets[t.id];
    if (!q || q.loc.kind !== 'staff' || q.loc.memberId !== m.id) continue;
    let slotId: string | null = t.to;
    if (!s.slots[slotId] || s.slots[slotId]!.palletId || used.has(slotId)) {
      const def = L.slots[t.to];
      slotId = (def?.kind === 'repack' ? L.repackSlotIds : L.rackSlotIds).find((id) => !used.has(id) && slotFree(s, id)) ?? null;
    }
    if (!slotId) {
      // nowhere at all: this one waits in hand, the errand goes on next beat
      m.pushing = t.id;
      m.pushTo = t.to;
      m.train = drops.filter((d) => d.id !== t.id && s.pallets[d.id]?.loc.kind === 'staff');
      m.speed = 0;
      return;
    }
    used.add(slotId);
    if (s.slots[t.to]?.reservedBy === `push:${m.id}` && t.to !== slotId) s.slots[t.to]!.reservedBy = null;
    setDown(ctx, m, q, slotId);
  }
  m.pushing = null;
  m.pushTo = null;
  m.train = [];
  m.timer = s.time;
  const def = L.slots[drops[0]!.to] ?? L.slots[[...used][0]!]!;
  ctx.fx.push({ type: 'sound', id: 'loadClunk', x: def.x, z: def.z });
  // and on to the next cage (sortBeat), from here
  if (m.post?.kind !== 'sort' && m.post?.kind !== 'repack') m.post = { kind: 'sort', slot: 0 };
  m.status = 'working';
  m.path = [];
}

function finishSort(ctx: SimContext, m: StaffMember, p: Pallet): void {
  const { s, L } = ctx;
  p.sorted = true;
  const diff = p.recordedUnits - p.units;
  if (diff !== 0) {
    // scanned and counted: the records are right from here on
    p.recordedUnits = p.units;
    s.metrics.shrinkToday += diff;
  }
  s.metrics.sortedToday = (s.metrics.sortedToday ?? 0) + 1;
  m.sorting = null;
  m.timer = s.time;
  const def = p.loc.kind === 'slot' ? L.slots[p.loc.slotId] : undefined;
  if (def) {
    ctx.fx.push({ type: 'float', x: def.x, y: def.y + 1.5, z: def.z, text: 'Sorted', tone: 'info' });
    // the scanner reads the label and the printer runs off the new one
    ctx.fx.push({ type: 'sound', id: 'scan', x: def.x, z: def.z });
  }
}

/** A damaged cage repacked at the hub's repack bench: sound again, so no claim follows it to the customer. */
function finishRepack(ctx: SimContext, m: StaffMember, p: Pallet): void {
  const { s, L } = ctx;
  p.damaged = false;
  p.repacked = true;
  s.metrics.repackedToday = (s.metrics.repackedToday ?? 0) + 1;
  m.sorting = null;
  m.timer = s.time;
  const def = p.loc.kind === 'slot' ? L.slots[p.loc.slotId] : undefined;
  if (def) {
    ctx.fx.push({ type: 'float', x: def.x, y: def.y + 1.5, z: def.z, text: 'Repacked', tone: 'info' });
    ctx.fx.push({ type: 'sound', id: 'scan', x: def.x, z: def.z });
  }
}

/** People whose shift is over (or who were let go) hand over and go home. */
function releaseOutgoing(ctx: SimContext, cur: ShiftId): void {
  const { s, L } = ctx;
  const shiftEnd = shiftStartedAt(s.time);
  const late = s.time - shiftEnd;
  for (const m of members(s)) {
    if (!PRESENT.has(m.status) || (!m.dismissed && due(s, m))) continue;
    // a cage on its way to a row goes there first
    if (m.pushing) continue;
    const post = m.post;
    // relief: someone of the current shift heading for (or at) the same post
    const reliefFor = (p: StaffPost) =>
      members(s).find(
        (o) =>
          o !== m &&
          o.shift === cur &&
          !o.dismissed &&
          o.role === m.role &&
          PRESENT.has(o.status) &&
          o.post?.kind === p.kind &&
          // the same window at the gate or the same vehicle or door; any stand at the sort benches
          (p.kind === 'gate' ? (o.post as { slot: number }).slot === p.slot : p.kind === 'sort' ? true : (o.post as { id: string }).id === (p as { id: string }).id),
      );
    if (post?.kind === 'forklift') {
      const f = s.forklifts[post.id];
      if (!f || f.driverId !== m.id) {
        sendHome(s, L, m);
        continue;
      }
      if (m.status === 'working') m.status = 'handover';
      const relief = reliefFor(post);
      // the handover itself happens when the relief is standing beside the forklift (see step)
      if (relief && late < STAFF.reliefGrace) continue;
      if (!freeForHandover(f)) continue;
      // Plugged in, on a shift rostered with fewer operators than forklifts: one nobody will drive this shift would
      // keep the charger all shift, and the crew on shift would queue to charge. Once every operator of the shift has
      // a forklift (and not this one), the driver lets a charge under way finish and waits for a bay to come free (as
      // long as they would wait for relief), then unplugs it and parks it there (the forklift system, next tick)
      // before going home; with no bay free by then it stays plugged in. With every forklift crewed (or rostered)
      // nothing changes. (taskSystem's leaveCharger, spelled out: see below.)
      if (!relief && f.chargerId && f.brokenUntil <= s.time && leftUncrewed(s, cur, f) !== false) {
        const settled = leftUncrewed(s, cur, f) === true;
        const charging = f.steps[f.stepIndex]?.op === 'charge' && f.battery < (f.chargeTarget || FORKLIFT.chargeTarget);
        const bay = freeBay(s, L, f);
        if ((!settled || charging || !bay) && late < STAFF.reliefGrace) continue;
        if (settled && bay) {
          const c = s.chargers[f.chargerId];
          if (c && c.forkliftId === f.id) c.forkliftId = null;
          f.chargerId = null;
          f.chargeTarget = 0;
          f.steps = [];
          f.stepIndex = 0;
          f.stepProgress = 0;
          f.idleSince = Math.min(f.idleSince, s.time - 2);
          continue;
        }
      }
      // Holding position for the player with nobody to take over: left empty there it could not make way for
      // traffic, so the hold ends and the driver parks it (the forklift system, next tick) before going home
      // (taskSystem's holdingPosition, spelled out: that module imports this one).
      if (f.manual && typeof f.holdX === 'number' && !f.parkedAt && !f.chargerId && f.brokenUntil <= s.time) {
        f.manual = false;
        f.holdX = null;
        f.idleSince = Math.min(f.idleSince, s.time - 2);
        notify(ctx, 'info', `${f.id} parked at the shift change`, `Nobody came to take over from ${m.name}, so it stopped holding position and was parked.`, { kind: 'forklift', id: f.id });
        continue;
      }
      alight(s, m, f);
      continue;
    }
    if (post?.kind === 'dock' || post?.kind === 'gate' || post?.kind === 'sort') {
      const relief = reliefFor(post);
      if (relief && relief.status === 'working') sendHome(s, L, m);
      else if (!relief && late > 2 * SIM_SECONDS_PER_GAME_MINUTE) sendHome(s, L, m);
      else if (late > STAFF.reliefGrace) sendHome(s, L, m);
      continue;
    }
    sendHome(s, L, m);
  }
}

/**
 * Will `f` stand without an operator this shift? False on a shift rostered with as many operators as forklifts (or
 * with every forklift crewed); true once every operator of the shift on site has a forklift and none has this one;
 * null while that is not settled yet (operators still arriving).
 */
function leftUncrewed(s: GameState, cur: ShiftId, f: Forklift): boolean | null {
  const want = wanted(s, cur, 'operator');
  if (want >= Object.keys(s.forklifts).length) return false;
  let claimed = 0;
  for (const o of members(s)) {
    if (o.shift !== cur || o.dismissed || o.role !== 'operator' || !PRESENT.has(o.status) || o.post?.kind !== 'forklift') continue;
    if (o.post.id === f.id) return false;
    claimed++;
  }
  return claimed >= want ? true : null;
}

/**
 * A parking bay `f` could be parked in: nobody booked on it and no forklift standing in it (as the forklift system
 * judges it when it parks one).
 */
function freeBay(s: GameState, L: SiteLayout, f: Forklift): boolean {
  const all = Object.values(s.forklifts);
  return L.parkSpots.some(
    (p) => !all.some((o) => o !== f && (o.parkedAt === `P:${p.x}` || (Math.abs(o.x - p.x) < 1.2 && Math.abs(o.z - p.z) < 2.2))),
  );
}

function alight(s: GameState, m: StaffMember, f: Forklift): void {
  m.status = 'alighting';
  m.timer = s.time;
  f.driverId = null;
  f.operator = 'No operator';
  m.x = m.prevX = f.x;
  m.z = m.prevZ = f.z;
}

// ---------------------------------------------------------------------------
// Moving and the short beats (boarding, climbing off)
// ---------------------------------------------------------------------------

/** A moving forklift close ahead (or right beside) a walker. */
function trafficAhead(s: GameState, m: StaffMember, dx: number, dz: number): string | null {
  if (!m.indoor) return null;
  const l = Math.hypot(dx, dz) || 1;
  const ux = dx / l;
  const uz = dz / l;
  for (const f of Object.values(s.forklifts)) {
    if (f.speed < 0.2) continue;
    const ox = f.x - m.x;
    const oz = f.z - m.z;
    const d = Math.hypot(ox, oz);
    if (d > STAFF.yieldDistance + 1.6) continue;
    const ahead = ox * ux + oz * uz;
    const lateral = Math.abs(-ox * uz + oz * ux);
    // in our way, or heading at us
    const toward = (Math.cos(f.heading) * -ox + Math.sin(f.heading) * -oz) / (d || 1);
    if ((ahead > -0.4 && ahead < STAFF.yieldDistance + 1.2 && lateral < 1.7) || (d < 2.4 && toward > 0.3)) return f.id;
  }
  return null;
}

function walk(ctx: SimContext, m: StaffMember): boolean {
  const { s, dt } = ctx;
  if (!m.path.length) {
    m.speed = 0;
    return true;
  }
  const target = m.path[0]!;
  const dx = target.x - m.x;
  const dz = target.z - m.z;
  const d = Math.hypot(dx, dz);
  if (d < 0.05) {
    m.path.shift();
    return !m.path.length;
  }
  const yieldTo = m.blockedFor < STAFF.giveWayAfter ? trafficAhead(s, m, dx, dz) : null;
  if (yieldTo) {
    if (!m.yieldTo) m.yieldSince = s.time;
    m.yieldTo = yieldTo;
    m.speed = 0;
    m.blockedFor += dt;
    return false;
  }
  if (m.blockedFor >= STAFF.giveWayAfter) m.blockedFor = Math.max(0, m.blockedFor - dt * 0.5);
  else m.blockedFor = 0;
  m.yieldTo = null;
  m.heading = approachAngle(m.heading, Math.atan2(dz, dx), STAFF.turnRate * dt);
  // rain, snow and heat slow a walk across the yard; indoors the pace is the same in any weather
  m.speed = Math.min(STAFF.walkSpeed * (traitOf(m).walk ?? 1) * (m.indoor ? 1 : ctx.mods.walk), m.speed + 3 * dt);
  const step = Math.min(m.speed * dt, d);
  m.x += (dx / d) * step;
  m.z += (dz / d) * step;
  m.stride += step;
  m.indoor = insideBuilding(m);
  if (step >= d - 1e-6) m.path.shift();
  return !m.path.length;
}

/** Face something while standing. */
function face(m: StaffMember, heading: number, dt: number): void {
  m.heading = approachAngle(m.heading, heading, STAFF.turnRate * dt);
}

function step(ctx: SimContext, m: StaffMember, cur: ShiftId): void {
  const { s, L, dt } = ctx;
  m.prevX = m.x;
  m.prevZ = m.z;
  m.prevHeading = m.heading;
  // a cage on its way to a row goes there whatever else happened to its pusher (a shift change, a break): the errand
  // ends with the cage set down, and only then does the rest of the day go on
  if (m.pushing && m.status !== 'offsite' && m.status !== 'leaving') {
    pushBeat(ctx, m);
    return;
  }
  switch (m.status) {
    case 'offsite':
      return;
    case 'leaving':
      if (walk(ctx, m)) {
        // someone let go stays on the books at home for a day (see syncRoster); the car goes with them
        m.status = 'offsite';
        m.onSiteSince = NOT_ON_SITE;
        m.post = null;
        delete m.bay;
      }
      return;
    case 'alighting':
      m.speed = 0;
      if (s.time - m.timer >= STAFF.boardSeconds) {
        const f = m.post?.kind === 'forklift' ? s.forklifts[m.post.id] : undefined;
        if (f) {
          const spot = boardingSpot(L, f);
          place(m, { x: spot.x + Math.cos(f.heading) * 0.7, z: spot.z + Math.sin(f.heading) * 0.7 }, m.heading);
        }
        // the relief climbs aboard
        const relief = f ? members(s).find((o) => o !== m && o.post?.kind === 'forklift' && o.post.id === f.id && o.status === 'waiting') : undefined;
        if (relief) {
          relief.status = 'boarding';
          relief.timer = s.time;
        }
        sendHome(s, L, m);
      }
      return;
    case 'boarding': {
      m.speed = 0;
      const f = m.post?.kind === 'forklift' ? s.forklifts[m.post.id] : undefined;
      if (!f) {
        m.status = 'idle';
        m.post = null;
        return;
      }
      face(m, Math.atan2(f.z - m.z, f.x - m.x), dt);
      if (s.time - m.timer >= STAFF.boardSeconds) {
        if (f.driverId && f.driverId !== m.id) {
          m.status = 'waiting';
          return;
        }
        seat(s, m, f);
      }
      return;
    }
    case 'working':
    case 'handover': {
      if (m.post?.kind === 'forklift') {
        const f = s.forklifts[m.post.id];
        if (!f || f.driverId !== m.id) {
          m.status = 'idle';
          m.post = null;
          return;
        }
        m.x = f.x;
        m.z = f.z;
        m.heading = f.heading;
        m.indoor = true;
        m.speed = f.speed;
        return;
      }
      if (m.post?.kind === 'sort' || m.post?.kind === 'repack') {
        sortBeat(ctx, m);
        return;
      }
      if (m.path.length) {
        walk(ctx, m);
        return;
      }
      m.speed = 0;
      if (m.post?.kind === 'dock') face(m, Math.PI / 2, dt);
      else if (m.post?.kind === 'gate') face(m, m.post.slot === 0 ? Math.PI : Math.PI * 0.75, dt);
      return;
    }
    case 'arriving':
    case 'walking':
    case 'idle':
    case 'waiting': {
      const post = m.post;
      // follow a forklift that has moved since we set off
      if (post?.kind === 'forklift' && s.tick % 15 === 7) {
        const f = s.forklifts[post.id];
        const spot = f ? meetingSpot(L, f) : null;
        if (spot) {
          const end = m.path[m.path.length - 1] ?? { x: m.x, z: m.z };
          if (dist(end, spot) > 1.0) goTo(s, L, m, post, 'walking');
        }
      }
      const done = walk(ctx, m);
      if (!done) return;
      m.speed = 0;
      if (!post) {
        if (m.status === 'arriving') m.status = 'idle';
        return;
      }
      if (post.kind === 'break') {
        if (m.status === 'arriving' || m.status === 'walking') m.status = 'idle';
        face(m, Math.atan2(BREAK_TABLE.z - m.z, (m.x < BREAK_TABLE.x - 1 ? BREAK_TABLE.x - 0.6 : m.x > BREAK_TABLE.x + 1 ? BREAK_TABLE.x + 0.6 : m.x) - m.x + 1e-3), dt);
        return;
      }
      if (post.kind === 'office') {
        // at the door of the office block: in and along the corridor to their desk; at the desk: sit down and work
        const desk = officeDesk(post.slot);
        if (dist(m, desk) < 0.3) {
          m.status = 'working';
          m.timer = s.time;
          sitAtDesk(m);
        } else {
          m.status = 'walking';
          m.path = [OFFICE_DOOR_IN, ...deskRoute(desk)];
        }
        return;
      }
      if (post.kind === 'dock' || post.kind === 'gate' || post.kind === 'sort' || post.kind === 'repack') {
        m.status = 'working';
        m.timer = s.time;
        return;
      }
      // beside the forklift
      const f = s.forklifts[post.id];
      if (!f) {
        m.post = null;
        m.status = 'idle';
        return;
      }
      const meet = meetingSpot(L, f);
      if (!meet || dist(m, meet) > 1.2) return; // still out working, or it moved: the re-route above catches up
      face(m, Math.atan2(f.z - m.z, f.x - m.x), dt);
      const driver = driverOf(s, f);
      if (!driver) {
        if (freeForHandover(f) || f.steps[f.stepIndex]?.op === 'charge' || !f.steps.length) {
          m.status = 'boarding';
          m.timer = s.time;
        } else m.status = 'waiting';
        return;
      }
      m.status = 'waiting';
      // the outgoing driver hands over once the forklift is free and their shift is over
      if (driver.shift !== cur && freeForHandover(f) && (driver.status === 'working' || driver.status === 'handover')) alight(s, driver, f);
      return;
    }
  }
}

// ---------------------------------------------------------------------------
// Wages
// ---------------------------------------------------------------------------

function payWages(ctx: SimContext): void {
  const { s, dt } = ctx;
  const st = s.staffing;
  const day = dayOf(s.time);
  if (day !== st.wageDay) {
    st.wageDay = day;
    st.wagesToday = 0;
    st.hoursToday = 0;
  }
  let rate = 0;
  let here = 0;
  for (const m of members(s)) {
    if (m.status === 'offsite') continue;
    rate += memberWage(m);
    here++;
  }
  st.hoursToday = (st.hoursToday ?? 0) + (here * dt) / GAME_HOUR;
  const amount = (rate / GAME_HOUR) * dt;
  st.wageAccumulator += amount;
  st.wagesToday += amount;
  st.wagesTotal += amount;
  if (st.wageAccumulator >= 25) {
    const due = Math.floor(st.wageAccumulator);
    st.wageAccumulator -= due;
    const e = s.economy;
    e.cash -= due;
    e.costsToday += due;
    e.costsTotal += due;
    e.wagesPaidToday += due;
    const last = e.ledger[e.ledger.length - 1];
    if (last && last.kind === 'cost' && last.label === 'Wages' && s.time - last.t < 60) {
      last.amount -= due;
      last.t = s.time;
    } else addLedger(ctx, 'cost', -due, 'Wages');
  }
}

// ---------------------------------------------------------------------------

export function staffSystem(ctx: SimContext): void {
  const { s, L } = ctx;
  if (!s.staff || !s.staffing) return;
  const cur = shiftAt(s.time);
  if (s.tick % 15 === 0) {
    syncRoster(s);
    // call the crews that are due
    for (const m of members(s)) if (m.status === 'offsite' && due(s, m)) arrive(s, L, m);
    assignPosts(ctx, cur);
    releaseOutgoing(ctx, cur);
  }
  for (const m of members(s)) {
    step(ctx, m, cur);
    gainExperience(ctx, m);
  }
  payWages(ctx);
  // keep each forklift's operator name in step with who is aboard
  if (s.tick % 30 === 0) {
    for (const f of Object.values(s.forklifts)) {
      const d = driverOf(s, f);
      f.operator = d && (d.status === 'working' || d.status === 'handover') ? d.name : 'No operator';
      if (f.driverId && !d) f.driverId = null;
    }
  }
}

/** What each office role is up to at its desk, for the activity line. */
const OFFICE_DOING: Record<OfficeRole, string> = {
  manager: 'running the shifts',
  logistics: 'booking in deliveries, processing orders and sending tracking',
  accountant: 'chasing invoices and disputing penalties',
  it: 'reconciling stock records',
  sales: 'talking to clients',
};

/** "Dock 2" or "Inbound door 1", from the dock's own record (or its id, for one no longer there). */
function doorName(s: GameState, dockId: string): string {
  const d = s.docks[dockId];
  return d ? dockName(d) : `Dock ${dockId.slice(1)}`;
}

/** One line on what someone is doing right now. */
export function staffActivity(s: GameState, m: StaffMember): string {
  const where = (p: StaffPost | null): string => {
    if (!p) return '';
    if (p.kind === 'forklift') return p.id;
    if (p.kind === 'dock') return doorName(s, p.id);
    if (p.kind === 'gate') return p.slot === 0 ? 'the gate booth' : 'the entry barrier';
    if (p.kind === 'office') return 'the office';
    if (p.kind === 'sort') return 'the sorting area';
    if (p.kind === 'repack') return 'the repack bench';
    return 'the break area';
  };
  switch (m.status) {
    case 'offsite':
      if ((m.injuredUntil ?? -1) > s.time) return `Off work after an accident, back ${clockString(m.injuredUntil!)} tomorrow`;
      return m.dismissed ? 'At home, off the roster' : `Off duty until the ${SHIFT_BY_ID[m.shift].label.toLowerCase()} shift`;
    case 'arriving': {
      const from = (m.bay ?? 0) < 0 ? 'the road (the car park was full)' : 'the car park';
      return m.role === 'clerk' ? `Walking in from ${from} to the gate` : isOfficeRole(m.role) ? `Walking from ${from} to the office` : `Walking in from ${from}`;
    }
    case 'walking':
      if (m.post?.kind === 'forklift') return `Walking to ${m.post.id} to take it over`;
      if (m.post?.kind === 'break') return 'Walking to the break area';
      return `Walking to ${where(m.post)}`;
    case 'waiting': {
      const f = m.post?.kind === 'forklift' ? s.forklifts[m.post.id] : undefined;
      const d = f ? driverOf(s, f) : null;
      return d ? `Waiting to take over ${f!.id} from ${d.name.split(' ')[0]}` : `Waiting for ${where(m.post)}`;
    }
    case 'boarding':
      return `Climbing onto ${where(m.post)}`;
    case 'alighting':
      return `Handing ${where(m.post)} over`;
    case 'handover': {
      const f = m.post?.kind === 'forklift' ? s.forklifts[m.post.id] : undefined;
      return f?.taskId ? `Finishing the job in hand on ${f.id} before handing over` : `Parking ${f?.id ?? 'the forklift'} to hand it over`;
    }
    case 'working': {
      if (m.post?.kind === 'forklift') {
        const f = s.forklifts[m.post.id];
        if (!f) return 'Driving';
        if (f.chargerId && f.steps[f.stepIndex]?.op === 'charge') return `Charging ${f.id}`;
        return f.taskId ? `Driving ${f.id}` : `On ${f.id}, waiting for work`;
      }
      if (m.post?.kind === 'dock') {
        const d = s.docks[m.post.id];
        const t = d?.truckId ? s.trucks[d.truckId] : undefined;
        const door = doorName(s, m.post.id);
        if (t && d?.conveyor === 'fitted' && t.direction === 'inbound') return `Unloading ${t.id} onto the conveyor at ${door}`;
        return t ? `Checking pallets for ${t.id} at ${door}` : `By the door at ${door}`;
      }
      if (m.post?.kind === 'gate') return m.post.slot === 0 ? 'Checking trucks in and out at the gate booth' : 'Running the fast lane at the barrier';
      if (m.post?.kind === 'office') return `At their desk in the site office: ${OFFICE_DOING[m.role as OfficeRole] ?? 'working'}`;
      if (m.post?.kind === 'sort') return m.sorting ? `Scanning and labelling ${m.sorting} in the sorting area` : 'At the sort benches, waiting for a delivery';
      if (m.post?.kind === 'repack') return m.sorting ? `Repacking ${m.sorting} at the repack bench` : 'At the repack bench';
      return 'Working';
    }
    case 'idle':
      return m.role === 'clerk' ? 'Waiting by the gate booth' : 'In the break area';
    case 'leaving':
      return (m.bay ?? 0) < 0 ? 'Going home: walking out to the car on the road' : 'Going home';
  }
}

