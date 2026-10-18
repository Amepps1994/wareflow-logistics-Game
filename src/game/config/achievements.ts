/**
 * Achievements: thirty things a career can be proud of, in three groups. The
 * career ones mark the road every player walks (a first client, the levels,
 * the sites); the mastery ones take a well-run company (a perfect day, a
 * golden week, a peak season seen through); the oddities reward playing in
 * the margins (the night shift, the weather, every door and forklift busy at
 * once). Each is read from the live state and the day records, like the
 * goals, plus a small tally the shipment system keeps (Progress.tally), so
 * nothing else is tracked. The network checks them once a sim second and
 * announces each once (Network.checkAchievements); a career that has used the
 * developer tools earns none, and a career from before achievements gets the
 * ones it has already earned quietly when it first loads. Steam's own list
 * takes the same ids once the game is there. One earned is never taken back:
 * Head office once counted the office, the tractor and the sorting area across
 * different sites, and a career that earned it that way keeps it.
 */
import type { GameState, Progress, WeatherKind } from '../../types/game';
import { goalFacts, type GoalFacts } from './goals';
import { hasBarriers, hasSafetyTraining } from '../systems/safetySystem';
import { SAFETY } from './safety';

export type AchievementGroup = 'career' | 'mastery' | 'oddities';

export const ACHIEVEMENT_GROUPS: Record<AchievementGroup, string> = { career: 'The career', mastery: 'Mastery', oddities: 'Oddities' };

/** What the shipment system counts for the oddities: on-time shipments by night and in weather. */
export interface AchievementTally {
  night: number;
  rain: number;
  fog: number;
  snow: number;
  heat: number;
}

export const emptyTally = (): AchievementTally => ({ night: 0, rain: 0, fog: 0, snow: 0, heat: 0 });

/** The weather an on-time shipment counts under (clear and overcast count for nothing). */
export const TALLY_WEATHER: Partial<Record<WeatherKind, keyof AchievementTally>> = { rain: 'rain', fog: 'fog', snow: 'snow', heat: 'heat' };

export interface AchievementFacts extends GoalFacts {
  /** Goals already met (config/goals.ts ids). */
  goals: Set<string>;
  tally: AchievementTally;
  /** The company's day records by day: shipments, late, net, XP. */
  days: Map<number, { shipments: number; late: number; net: number; xp: number }>;
  /** Best single site-day: shipments, and shipments on a day with none late. */
  bestSiteDay: number;
  bestPerfectSiteDay: number;
  peaksReported: number;
  /** Some one site has the site office and the yard tractor rented and a sorting area (three sites with one each do not count). */
  headOffice: boolean;
  /** Most conveyor docks at one site. */
  conveyors: number;
  /** Some site has both safety upgrades and no accident in the last SAFETY.accidentDays days, a few days in. */
  safeSite: boolean;
  /** At some site every dock has a truck and every forklift is on the move right now (three or more of each). */
  fullHouse: boolean;
  /** The newest day on record. */
  day: number;
}

export interface AchievementDef {
  id: string;
  group: AchievementGroup;
  title: string;
  /** How it is earned, in a sentence. */
  detail: string;
  /** Shown as "A hidden achievement" until earned. */
  hidden?: boolean;
  done(f: AchievementFacts): boolean;
}

const DAY_MIN = 20;

export function achievementFacts(states: GameState[], progress: Progress): AchievementFacts {
  const base = goalFacts(states, progress);
  const days = new Map<number, { shipments: number; late: number; net: number; xp: number }>();
  let bestSiteDay = 0;
  let bestPerfectSiteDay = 0;
  let day = 0;
  for (const s of states) {
    day = Math.max(day, s.day);
    for (const d of s.economy.days) {
      const row = days.get(d.day) ?? { shipments: 0, late: 0, net: 0, xp: 0 };
      row.shipments += d.shipments;
      row.late += d.late;
      row.net += d.revenue - d.costs - d.penalties;
      row.xp += d.xp ?? 0;
      days.set(d.day, row);
      bestSiteDay = Math.max(bestSiteDay, d.shipments);
      if (d.late === 0) bestPerfectSiteDay = Math.max(bestPerfectSiteDay, d.shipments);
    }
  }
  const safeSite = states.some((s) => hasBarriers(s) && hasSafetyTraining(s) && s.day >= SAFETY.accidentDays + 1 && !(s.safety?.accidentDays ?? []).some((d) => s.day - d < SAFETY.accidentDays));
  const fullHouse = states.some((s) => {
    const docks = Object.values(s.docks);
    const forklifts = Object.values(s.forklifts);
    return docks.length >= 3 && forklifts.length >= 3 && docks.every((d) => d.truckId) && forklifts.every((f) => Math.abs(f.speed) > 0.5);
  });
  return {
    ...base,
    goals: new Set(progress.goals ?? []),
    tally: progress.tally ?? emptyTally(),
    days,
    bestSiteDay,
    bestPerfectSiteDay,
    peaksReported: progress.peak?.reportedYear === undefined ? 0 : progress.peak.reportedYear + 1,
    headOffice: states.some((s) => (s.upgrades.siteOffice ?? 0) > 0 && (s.upgrades.yardTractor ?? 0) > 0 && (!!s.building?.sorting || (s.upgrades.sortingArea ?? 0) > 0)),
    conveyors: Math.max(0, ...states.map((s) => Object.values(s.docks).filter((d) => d.conveyor === 'fitted').length)),
    safeSite,
    fullHouse,
    day,
  };
}

/** Seven company days in a row with at least ten shipments each and nine in ten on time. */
function goldenWeek(f: AchievementFacts): boolean {
  let run = 0;
  const last = f.day;
  for (let d = Math.max(1, last - 30); d < last; d++) {
    const r = f.days.get(d);
    run = r && r.shipments >= 10 && (r.shipments - r.late) / r.shipments >= 0.9 ? run + 1 : 0;
    if (run >= 7) return true;
  }
  return false;
}

const someDay = (f: AchievementFacts, test: (r: { shipments: number; late: number; net: number; xp: number }) => boolean): boolean => [...f.days.values()].some(test);

export const ACHIEVEMENTS: AchievementDef[] = [
  // the career
  { id: 'first-client', group: 'career', title: 'Open for business', detail: 'Sign your first client.', done: (f) => f.signed > 0 },
  { id: 'first-upgrade', group: 'career', title: 'Capital expenditure', detail: 'Buy your first upgrade.', done: (f) => f.upgrades > 0 },
  { id: 'level-2', group: 'career', title: 'Regional operator', detail: 'Reach network level 2.', done: (f) => f.level >= 2 },
  { id: 'level-3', group: 'career', title: 'Logistics group', detail: 'Reach network level 3.', done: (f) => f.level >= 3 },
  { id: 'level-4', group: 'career', title: 'National carrier', detail: 'Reach network level 4.', done: (f) => f.level >= 4 },
  { id: 'warehouse', group: 'career', title: 'Bigger doors', detail: 'Grow a building into a warehouse.', done: (f) => f.expansions > 0 || f.goals.has('grow-warehouse') },
  { id: 'dc', group: 'career', title: 'Distribution centre', detail: 'Grow a building into a distribution centre.', done: (f) => f.grownToDc || f.goals.has('grow-dc') },
  { id: 'second-site', group: 'career', title: 'Two sites', detail: 'Open a second site.', done: (f) => f.sites >= 2 },
  { id: 'all-sites', group: 'career', title: 'The whole network', detail: 'Open all four sites.', done: (f) => f.sites >= 4 },
  { id: 'ship-100', group: 'career', title: 'A hundred loads', detail: 'Complete 100 shipments.', done: (f) => f.shipments >= 100 },
  { id: 'ship-1000', group: 'career', title: 'A thousand loads', detail: 'Complete 1,000 shipments.', done: (f) => f.shipments >= 1000 },
  { id: 'ship-5000', group: 'career', title: 'Five thousand loads', detail: 'Complete 5,000 shipments.', done: (f) => f.shipments >= 5000 },
  { id: 'reputation-90', group: 'career', title: 'Trusted', detail: 'Reach 90 reputation.', done: (f) => f.reputation >= 90 },
  // mastery
  { id: 'perfect-day', group: 'mastery', title: 'Perfect day', detail: `A site day of ${DAY_MIN} or more shipments with none late.`, done: (f) => f.bestPerfectSiteDay >= DAY_MIN },
  { id: 'big-day', group: 'mastery', title: 'Fifty a day', detail: 'A site completes 50 shipments in one day.', done: (f) => f.bestSiteDay >= 50 },
  { id: 'golden-week', group: 'mastery', title: 'Golden week', detail: 'Seven days in a row with at least ten shipments a day and nine in ten on time.', done: goldenWeek },
  { id: 'thirty-k', group: 'mastery', title: 'A $30,000 day', detail: 'A net result of $30,000 in one day across the company.', done: (f) => (f.bestDayNet ?? 0) >= 30000 },
  { id: 'xp-day', group: 'mastery', title: 'A thousand XP', detail: 'Earn 1,000 XP in one day.', done: (f) => someDay(f, (r) => r.xp >= 1000) },
  { id: 'peak', group: 'mastery', title: 'Peak season', detail: 'See a peak season through to its report.', done: (f) => f.peaksReported > 0 },
  { id: 'ten-experts', group: 'mastery', title: 'Old hands', detail: 'Ten Experts on the payroll at once.', done: (f) => f.experts >= 10 },
  { id: 'safe-site', group: 'mastery', title: 'Safe hands', detail: `Pedestrian barriers and safety training at a site, and no accident for ${SAFETY.accidentDays} days.`, done: (f) => f.safeSite },
  { id: 'two-belts', group: 'mastery', title: 'Conveyor country', detail: 'Two docks with conveyors at one site.', done: (f) => f.conveyors >= 2 },
  // oddities
  { id: 'night-shift', group: 'oddities', title: 'Night shift', detail: '25 shipments on time between 22:00 and 06:00.', done: (f) => f.tally.night >= 25 },
  { id: 'rain', group: 'oddities', title: 'Right as rain', detail: '25 shipments on time in the rain.', done: (f) => f.tally.rain >= 25 },
  { id: 'fog', group: 'oddities', title: 'Fog lights', detail: '10 shipments on time in fog.', done: (f) => f.tally.fog >= 10 },
  { id: 'snow', group: 'oddities', title: 'Snow day', detail: '10 shipments on time in snow.', done: (f) => f.tally.snow >= 10 },
  { id: 'heat', group: 'oddities', title: 'Heat of the moment', detail: '10 shipments on time in a heatwave.', done: (f) => f.tally.heat >= 10 },
  { id: 'full-house', group: 'oddities', title: 'Full house', detail: 'Every dock busy and every forklift on the move at once (three or more of each).', hidden: true, done: (f) => f.fullHouse },
  { id: 'hundred-day', group: 'oddities', title: 'The hundred club', detail: '100 shipments across the company in one day.', done: (f) => someDay(f, (r) => r.shipments >= 100) },
  { id: 'the-office', group: 'oddities', title: 'Head office', detail: 'Rent the site office and the yard tractor at the same site, with a sorting area.', hidden: true, done: (f) => f.headOffice },
];

export const ACHIEVEMENT_BY_ID: Record<string, AchievementDef> = Object.fromEntries(ACHIEVEMENTS.map((a) => [a.id, a]));
