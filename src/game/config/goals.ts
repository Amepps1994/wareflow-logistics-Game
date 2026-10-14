/**
 * Career goals: a checklist that walks a new player through the game's
 * systems (contracts, upgrades, storage, staff, sites) and gives a long
 * career something to aim for after the last network level. Each pays a
 * cash reward once, to the company, when its condition is first met (see
 * Network.checkGoals). Goals are measured from the live state of every open
 * site, so nothing extra is tracked to know whether one is done. A goal the
 * opening clients would meet on their own counts only once the player has
 * signed a client of their own, so its reward follows a decision.
 */
import type { GameState, Progress } from '../../types/game';
import { LEVELS } from './levels';
import { SITES, upgradeLimit } from './sites';
import { UPGRADES, upgradeCost } from './upgrades';
import { skillLevel } from './staff';
import { cashBlocker, levelBlocker } from '../ui-model/blockers';
import { dayOf, simSecondsFromGameMinutes } from '../../utils/format';

/** What the goals are measured against: the whole company, every open site. */
export interface GoalFacts {
  shipments: number;
  level: number;
  xp: number;
  sites: number;
  /** Contracts the player signed (not the sites' opening clients), active or finished. */
  signed: number;
  /** Shipments completed for those clients. */
  signedShipments: number;
  /** Clients under contract right now, across the company. */
  clients: number;
  /** Upgrade levels bought, all sites together. */
  upgrades: number;
  experts: number;
  reputation: number;
  /** Some site stores by demand. */
  byDemand: boolean;
  /** Best day's net result for the company (null before the first midnight). */
  bestDayNet: number | null;
  /**
   * The same, counting only days that closed at least SIGNED_DAY_HOURS after
   * the player signed their first client (null before such a day closes).
   */
  bestSignedDayNet: number | null;
  /**
   * Best on-time share of one site's day with at least ON_TIME_DAY_MIN
   * shipments, among the days that count for bestSignedDayNet (0..1, null
   * before one). Each site on its own, so a newly opened site still finding
   * its feet does not pull the others' days down.
   */
  bestOnTimeDay: number | null;
  /** Company cash as the player sees it. */
  cash: number;
  /** Price of the cheapest upgrade any site can still buy at this network level (null when there is none). */
  cheapestUpgrade: number | null;
  /** The first site not yet open and what it takes to open it (null once all four are). */
  nextSite: { name: string; unlockLevel: number; openCost: number } | null;
}

export type GoalFormat = 'count' | 'money' | 'percent' | 'flag';

export interface GoalMeasure {
  value: number;
  target: number;
  /** Set when "done" is not simply value >= target. */
  done?: boolean;
}

export interface GoalDef {
  id: string;
  /** 0 Find your feet, 1 Grow the business, 2 Run the network. */
  chapter: 0 | 1 | 2;
  title: string;
  /** How to get there, in a sentence. */
  detail: string;
  reward: number;
  format: GoalFormat;
  measure(f: GoalFacts): GoalMeasure;
  /**
   * Why the goal cannot be reached right now (a level or cash the player does
   * not have, or no client of their own yet), in the words used everywhere
   * else (ui-model/blockers); null when nothing stands in the way. Only goals
   * with a real prerequisite define one.
   */
  blocker?(f: GoalFacts): string | null;
  /**
   * What the reward still waits for while the progress already counts (a client of the player's own), in a line;
   * null when nothing does. Unlike a blocker it does not lock the goal: it reads active, with its progress.
   */
  waitsFor?(f: GoalFacts): string | null;
}

export const GOAL_CHAPTERS = ['Find your feet', 'Grow the business', 'Run the network'] as const;

/** A day only counts for the on-time goal with at least this many shipments. */
export const ON_TIME_DAY_MIN = 20;
/**
 * The two day goals count a day only if the player's first client was signed
 * at least this many game hours before it closed at midnight (by 16:00), so a
 * late click does not collect a day the opening clients ran on their own.
 */
export const SIGNED_DAY_HOURS = 8;
/** The day's last signing time that still counts, for the goal texts ("16:00"). */
const SIGNED_BY = `${24 - SIGNED_DAY_HOURS}:00`;

const flag = (on: boolean): GoalMeasure => ({ value: on ? 1 : 0, target: 1 });
/** A measure that is only done once the player has signed a client (the progress shows either way). */
const signedOnly = (f: GoalFacts, m: GoalMeasure): GoalMeasure => ({ ...m, done: f.signed > 0 && (m.done ?? m.value >= m.target) });
const levelGoal = (level: number) => (f: GoalFacts): GoalMeasure => {
  const target = LEVELS[level - 1]!.xp;
  return { value: Math.min(f.xp, target), target, done: f.level >= level };
};
/** Opening the next site needs its network level first, then its opening cost. */
const nextSiteBlocker = (f: GoalFacts): string | null =>
  f.nextSite ? (levelBlocker(f.level, f.nextSite.unlockLevel) ?? cashBlocker(f.cash, f.nextSite.openCost, f.nextSite.name)) : null;
/** Goals the opening clients would meet on their own count once the player has signed a client. */
const signedBlocker = (f: GoalFacts): string | null => (f.signed > 0 ? null : 'Counts once you sign a client (Contracts tab).');
/** The same for a goal whose progress counts from the start (XP, reputation): only its reward waits. */
const signedPayout = (f: GoalFacts): string | null => (f.signed > 0 ? null : 'Pays out once you sign a client (Contracts tab).');

export const GOALS: GoalDef[] = [
  {
    id: 'sign',
    chapter: 0,
    title: 'Sign a new client',
    detail: 'Offers arrive in the Contracts tab every few hours. Take one that keeps the rush-hour workload under 85%.',
    reward: 1000,
    format: 'flag',
    measure: (f) => flag(f.signed > 0),
  },
  {
    id: 'ship-10',
    chapter: 0,
    title: 'Complete 10 shipments for new clients',
    detail: 'Every delivery and every order for a client you signed counts: dock its trucks and let the forklifts work.',
    reward: 500,
    format: 'count',
    measure: (f) => ({ value: Math.min(f.signedShipments, 10), target: 10 }),
    blocker: signedBlocker,
  },
  {
    id: 'upgrade',
    chapter: 0,
    title: 'Buy an upgrade',
    detail: 'The Upgrades tab: another forklift or dock is the usual first buy.',
    reward: 1000,
    format: 'flag',
    measure: (f) => flag(f.upgrades > 0),
    blocker: (f) => (f.cheapestUpgrade === null ? null : cashBlocker(f.cash, f.cheapestUpgrade, 'The cheapest upgrade')),
  },
  {
    id: 'profit-day',
    chapter: 0,
    title: 'Close a day in profit',
    detail: `Revenue beats wages, running costs and penalties by midnight, on the day you sign your first client (by ${SIGNED_BY}) or any day after.`,
    reward: 1000,
    format: 'flag',
    measure: (f) => flag((f.bestSignedDayNet ?? 0) > 0),
    blocker: signedBlocker,
  },
  {
    id: 'by-demand',
    chapter: 0,
    title: 'Store by demand',
    detail: 'Overview tab → Storage: fast movers go nearest the docks, so every pick is a shorter trip.',
    reward: 500,
    format: 'flag',
    measure: (f) => flag(f.byDemand),
  },
  {
    id: 'level-2',
    chapter: 0,
    title: 'Reach network level 2',
    detail: 'On-time shipments earn the most XP; level 2 brings bigger clients and Riverside Hub.',
    reward: 1000,
    format: 'count',
    measure: (f) => signedOnly(f, levelGoal(2)(f)),
    waitsFor: signedPayout,
  },
  {
    id: 'clients-5',
    chapter: 1,
    title: 'Have 5 clients at once',
    detail: 'Grow the client list, but only as far as forklifts and docks keep up.',
    reward: 2500,
    format: 'count',
    measure: (f) => ({ value: Math.min(f.clients, 5), target: 5 }),
  },
  {
    id: 'rep-90',
    chapter: 1,
    title: 'Reach 90 reputation',
    detail: 'On-time work and happy clients raise it; late orders and queues on the road cost it.',
    reward: 2500,
    format: 'count',
    measure: (f) => signedOnly(f, { value: Math.min(Math.floor(f.reputation), 90), target: 90 }),
    waitsFor: signedPayout,
  },
  {
    id: 'expert',
    chapter: 1,
    title: 'Have an Expert on the team',
    detail: 'Staff become Experts after 48 hours at their post, or sooner with training in the Staff tab.',
    reward: 2500,
    format: 'flag',
    measure: (f) => flag(f.experts > 0),
  },
  {
    id: 'second-site',
    chapter: 1,
    title: 'Open a second site',
    detail: 'The site menu in the top bar: Riverside Hub opens at level 2 for $30,000.',
    reward: 4000,
    format: 'count',
    measure: (f) => ({ value: Math.min(f.sites, 2), target: 2 }),
    blocker: nextSiteBlocker,
  },
  {
    id: 'on-time-day',
    chapter: 1,
    title: 'A day 95% on time',
    detail: `Close a day at one site with at least ${ON_TIME_DAY_MIN} shipments and 95% of them on time, on the day you sign your first client (by ${SIGNED_BY}) or any day after.`,
    reward: 3000,
    format: 'percent',
    measure: (f) => ({ value: Math.min(f.bestOnTimeDay ?? 0, 0.95), target: 0.95, done: (f.bestOnTimeDay ?? 0) >= 0.95 }),
    blocker: signedBlocker,
  },
  {
    id: 'level-4',
    chapter: 2,
    title: 'Reach network level 4',
    detail: 'The top level: major contracts, hazardous goods and the Regional Distribution Center.',
    reward: 8000,
    format: 'count',
    measure: levelGoal(4),
  },
  {
    id: 'all-sites',
    chapter: 2,
    title: 'Run all four sites',
    detail: 'Southfield, Riverside, Eastport and Regional, all open at once.',
    reward: 12000,
    format: 'count',
    measure: (f) => ({ value: Math.min(f.sites, 4), target: 4 }),
    blocker: nextSiteBlocker,
  },
  {
    id: 'big-day',
    chapter: 2,
    title: 'A $30,000 day',
    detail: 'Close a day $30,000 in profit across the company.',
    reward: 10000,
    format: 'money',
    measure: (f) => ({ value: Math.max(0, Math.min(f.bestDayNet ?? 0, 30000)), target: 30000 }),
  },
  {
    id: 'experts-10',
    chapter: 2,
    title: 'Have 10 Experts',
    detail: 'Train your best people and keep them: when a shift is cut, the least skilled go first.',
    reward: 8000,
    format: 'count',
    measure: (f) => ({ value: Math.min(f.experts, 10), target: 10 }),
  },
  {
    id: 'ship-2000',
    chapter: 2,
    title: 'Complete 2,000 shipments',
    detail: 'Every site counts towards it.',
    reward: 10000,
    format: 'count',
    measure: (f) => ({ value: Math.min(f.shipments, 2000), target: 2000 }),
  },
];

export const GOAL_BY_ID: Record<string, GoalDef> = Object.fromEntries(GOALS.map((g) => [g.id, g]));

export function goalFacts(states: GameState[], progress: Progress): GoalFacts {
  let signed = 0;
  let signedShipments = 0;
  /** Sim time the player signed their first client (Infinity before one). */
  let firstSigned = Infinity;
  let clients = 0;
  let upgrades = 0;
  let experts = 0;
  let byDemand = false;
  let cheapestUpgrade: number | null = null;
  // the company's days: each site's net result for the same day added together
  const days = new Map<number, number>();
  for (const s of states) {
    for (const c of Object.values(s.contracts.active)) if (c.status === 'active') clients++;
    for (const c of [...Object.values(s.contracts.active), ...s.contracts.past]) {
      if (c.starter) continue;
      signed++;
      signedShipments += c.shipments;
      firstSigned = Math.min(firstSigned, c.signedAt);
    }
    for (const n of Object.values(s.upgrades)) upgrades += n ?? 0;
    for (const u of UPGRADES) {
      const level = s.upgrades[u.id] ?? 0;
      if (u.requiresLevel > progress.level || level >= upgradeLimit(u, s.siteId)) continue;
      const cost = upgradeCost(u, level);
      if (cheapestUpgrade === null || cost < cheapestUpgrade) cheapestUpgrade = cost;
    }
    for (const p of Object.values(s.staff)) if (!p.dismissed && skillLevel(p.xp) === 3) experts++;
    if (s.slotting.strategy === 'demand') byDemand = true;
    for (const d of s.economy.days) days.set(d.day, (days.get(d.day) ?? 0) + d.revenue - d.costs - d.penalties);
  }
  const best = (a: number | null, b: number) => (a === null ? b : Math.max(a, b));
  // the first day that closes more than SIGNED_DAY_HOURS after the first signing (Infinity before one)
  const signedDay = dayOf(firstSigned + simSecondsFromGameMinutes(SIGNED_DAY_HOURS * 60));
  let bestDayNet: number | null = null;
  let bestSignedDayNet: number | null = null;
  for (const [day, net] of days) {
    bestDayNet = best(bestDayNet, net);
    if (day >= signedDay) bestSignedDayNet = best(bestSignedDayNet, net);
  }
  // the on-time day is each site's own
  let bestOnTimeDay: number | null = null;
  for (const s of states) {
    for (const d of s.economy.days) {
      if (d.day < signedDay || d.shipments < ON_TIME_DAY_MIN) continue;
      bestOnTimeDay = best(bestOnTimeDay, Math.max(0, d.shipments - d.late) / d.shipments);
    }
  }
  const next = SITES.find((def) => !states.some((s) => s.siteId === def.id));
  return {
    shipments: progress.shipmentsCompleted,
    level: progress.level,
    xp: progress.xp,
    sites: states.length,
    signed,
    signedShipments,
    clients,
    upgrades,
    experts,
    reputation: states[0]?.reputation ?? 0,
    byDemand,
    bestDayNet,
    bestSignedDayNet,
    bestOnTimeDay,
    cash: states[0]?.economy.cash ?? 0,
    cheapestUpgrade,
    nextSite: next ? { name: next.name, unlockLevel: next.unlockLevel, openCost: next.openCost } : null,
  };
}

export function goalStatus(g: GoalDef, f: GoalFacts): GoalMeasure & { done: boolean } {
  const m = g.measure(f);
  return { ...m, done: m.done ?? m.value >= m.target };
}

/** Goals already met (for a career from before goals existed: they count as done, without paying out). */
export function goalsMet(states: GameState[], progress: Progress): string[] {
  const f = goalFacts(states, progress);
  return GOALS.filter((g) => goalStatus(g, f).done).map((g) => g.id);
}
