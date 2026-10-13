/**
 * Career goals: a checklist that walks a new player through the game's
 * systems (contracts, upgrades, storage, staff, sites) and gives a long
 * career something to aim for after the last network level. Each pays a
 * cash reward once, to the company, when its condition is first met (see
 * Network.checkGoals). Goals are measured from the live state of every open
 * site, so nothing extra is tracked to know whether one is done.
 */
import type { GameState, Progress } from '../../types/game';
import { LEVELS } from './levels';
import { SITES, upgradeLimit } from './sites';
import { UPGRADES, upgradeCost } from './upgrades';
import { skillLevel } from './staff';
import { cashBlocker, levelBlocker } from '../ui-model/blockers';

/** What the goals are measured against: the whole company, every open site. */
export interface GoalFacts {
  shipments: number;
  level: number;
  xp: number;
  sites: number;
  /** Contracts the player signed (not the sites' opening clients), active or finished. */
  signed: number;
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
  /** Best on-time share of a day with at least ON_TIME_DAY_MIN shipments (0..1, null before one). */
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
   * not have), in the words used everywhere else (ui-model/blockers); null when
   * nothing stands in the way. Only goals with a real prerequisite define one.
   */
  blocker?(f: GoalFacts): string | null;
}

export const GOAL_CHAPTERS = ['Find your feet', 'Grow the business', 'Run the network'] as const;

/** A day only counts for the on-time goal with at least this many shipments. */
export const ON_TIME_DAY_MIN = 20;

const flag = (on: boolean): GoalMeasure => ({ value: on ? 1 : 0, target: 1 });
const levelGoal = (level: number) => (f: GoalFacts): GoalMeasure => {
  const target = LEVELS[level - 1]!.xp;
  return { value: Math.min(f.xp, target), target, done: f.level >= level };
};
/** Opening the next site needs its network level first, then its opening cost. */
const nextSiteBlocker = (f: GoalFacts): string | null =>
  f.nextSite ? (levelBlocker(f.level, f.nextSite.unlockLevel) ?? cashBlocker(f.cash, f.nextSite.openCost, f.nextSite.name)) : null;

export const GOALS: GoalDef[] = [
  {
    id: 'ship-10',
    chapter: 0,
    title: 'Complete 10 shipments',
    detail: 'Dock the trucks and let the forklifts work. Every delivery and every order that leaves counts.',
    reward: 500,
    format: 'count',
    measure: (f) => ({ value: Math.min(f.shipments, 10), target: 10 }),
  },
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
    detail: 'Revenue beats wages, running costs and penalties by midnight.',
    reward: 1000,
    format: 'flag',
    measure: (f) => flag((f.bestDayNet ?? 0) > 0),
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
    chapter: 1,
    title: 'Reach network level 2',
    detail: 'On-time shipments earn the most XP. Level 2 brings bigger clients and Riverside Hub.',
    reward: 2500,
    format: 'count',
    measure: levelGoal(2),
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
    measure: (f) => ({ value: Math.min(Math.floor(f.reputation), 90), target: 90 }),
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
    detail: `Close a day with at least ${ON_TIME_DAY_MIN} shipments and 95% of them on time, all sites together.`,
    reward: 3000,
    format: 'percent',
    measure: (f) => ({ value: Math.min(f.bestOnTimeDay ?? 0, 0.95), target: 0.95, done: (f.bestOnTimeDay ?? 0) >= 0.95 }),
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
  let clients = 0;
  let upgrades = 0;
  let experts = 0;
  let byDemand = false;
  let cheapestUpgrade: number | null = null;
  // the company's days: each site's record for the same day added together
  const days = new Map<number, { net: number; shipments: number; late: number }>();
  for (const s of states) {
    for (const c of Object.values(s.contracts.active)) {
      if (c.status === 'active') clients++;
      if (!c.starter) signed++;
    }
    for (const c of s.contracts.past) if (!c.starter) signed++;
    for (const n of Object.values(s.upgrades)) upgrades += n ?? 0;
    for (const u of UPGRADES) {
      const level = s.upgrades[u.id] ?? 0;
      if (u.requiresLevel > progress.level || level >= upgradeLimit(u, s.siteId)) continue;
      const cost = upgradeCost(u, level);
      if (cheapestUpgrade === null || cost < cheapestUpgrade) cheapestUpgrade = cost;
    }
    for (const p of Object.values(s.staff)) if (!p.dismissed && skillLevel(p.xp) === 3) experts++;
    if (s.slotting.strategy === 'demand') byDemand = true;
    for (const d of s.economy.days) {
      const day = days.get(d.day) ?? { net: 0, shipments: 0, late: 0 };
      day.net += d.revenue - d.costs - d.penalties;
      day.shipments += d.shipments;
      day.late += d.late;
      days.set(d.day, day);
    }
  }
  let bestDayNet: number | null = null;
  let bestOnTimeDay: number | null = null;
  for (const d of days.values()) {
    bestDayNet = bestDayNet === null ? d.net : Math.max(bestDayNet, d.net);
    if (d.shipments >= ON_TIME_DAY_MIN) {
      const share = Math.max(0, d.shipments - d.late) / d.shipments;
      bestOnTimeDay = bestOnTimeDay === null ? share : Math.max(bestOnTimeDay, share);
    }
  }
  const next = SITES.find((def) => !states.some((s) => s.siteId === def.id));
  return {
    shipments: progress.shipmentsCompleted,
    level: progress.level,
    xp: progress.xp,
    sites: states.length,
    signed,
    clients,
    upgrades,
    experts,
    reputation: states[0]?.reputation ?? 0,
    byDemand,
    bestDayNet,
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
