/**
 * Network levels. XP comes from completed shipments, mostly from on-time
 * ones; each level opens bigger contract offers (see TIERS in contracts.ts),
 * new kinds of goods and the next site. Levels never add traffic by
 * themselves: the work comes from the contracts the player signs.
 */

/** XP per pallet of a completed shipment (late ones earn a quarter), half as much again for rush orders. */
export const XP_PER_PALLET = { onTime: 12, late: 3, rushMult: 1.5 };

/**
 * The XP each level asks for. Level 2 takes `first`; each step after that is
 * `growth` times the one before, so the later levels take clearly longer:
 * 3,000 for level 2, 7,800 more for level 3 (10,800 in all) and 20,300 more
 * for level 4 (31,100). The simple player of `npm run sim:career` reaches
 * them on day 2, days 4 to 5 and days 8 to 10 (with the 1,200 / 3,500 / 8,500
 * of 1.5.2 it was days 1, 2 and 4, about a third of the time). Raise `first`
 * to slow every level, `growth` to stretch the later ones; totals are rounded
 * to `roundTo`.
 *
 * `version` is written into each career (Progress.xpCurve). When the numbers
 * change, bump it and add the totals it replaces to PAST_LEVEL_XP: a career
 * saved under the old ones keeps its level and its place on the bar.
 */
export const XP_CURVE = { version: 2, first: 3000, growth: 2.6, roundTo: 100 };

/** Total XP for each level (level 1 first) under earlier curves, by XP_CURVE version. 1: WareFlow 1.5.2 and before. */
export const PAST_LEVEL_XP: Record<number, readonly number[]> = {
  1: [0, 1200, 3500, 8500],
};

/** Total XP needed to reach `level` on the current curve. */
export function levelXp(level: number): number {
  if (level <= 1) return 0;
  const { first, growth, roundTo } = XP_CURVE;
  return Math.round((first * (Math.pow(growth, level - 1) - 1)) / (growth - 1) / roundTo) * roundTo;
}

export interface LevelDef {
  level: number;
  /** Network milestone name shown in the UI. */
  name: string;
  /** Total XP needed to reach this level (levelXp). */
  xp: number;
  unlockText: string;
}

export const LEVELS: LevelDef[] = [
  {
    level: 1,
    name: 'Southfield Depot',
    unlockText: 'A small van unit with two docks and two forklifts, and two clients already signed.',
  },
  {
    level: 2,
    name: 'Riverside Hub',
    unlockText: 'Electronics and machine parts. Grow your unit into a warehouse (65 reputation) for lorries and medium contracts, or open Riverside Hub.',
  },
  {
    level: 3,
    name: 'Eastport Cold Chain',
    unlockText: 'Frozen food (build a cold room to take it on). Grow a warehouse into a distribution centre (75 reputation) for artics and large contracts, or open Eastport Cold Chain.',
  },
  {
    level: 4,
    name: 'Regional Distribution Center',
    unlockText: 'Major contract offers at distribution centres and hazardous goods. The Regional Distribution Center can open (82 reputation).',
  },
].map((l) => ({ ...l, xp: levelXp(l.level) }));

export function levelDef(level: number): LevelDef {
  return LEVELS[Math.max(0, Math.min(LEVELS.length - 1, level - 1))]!;
}

/**
 * A career's XP carried over from the curve `from` (totals per level) to the current one. It keeps its level and
 * the same share of the way to the next level, so its bar stands where it did; at the top level the XP past the
 * top total carries over as it is. A level the old totals have no entry for keeps its XP.
 */
export function carryXp(level: number, xp: number, from: readonly number[]): number {
  const lvl = Math.max(1, Math.min(LEVELS.length, Math.round(level)));
  const oldFrom = from[lvl - 1];
  if (oldFrom === undefined) return xp;
  const newFrom = levelXp(lvl);
  const oldTo = from[lvl];
  if (lvl >= LEVELS.length || oldTo === undefined || oldTo <= oldFrom) return Math.max(newFrom, newFrom + (xp - oldFrom));
  const share = Math.max(0, Math.min(1, (xp - oldFrom) / (oldTo - oldFrom)));
  return Math.round(newFrom + share * (levelXp(lvl + 1) - newFrom));
}

/**
 * Bring a saved career's XP onto the current curve, once: a career without Progress.xpCurve was earned under
 * version 1. Returns true when it changed anything.
 */
export function upgradeXpCurve(progress: { level: number; xp: number; xpCurve?: number }): boolean {
  const v = typeof progress.xpCurve === 'number' ? progress.xpCurve : 1;
  if (v === XP_CURVE.version) return false;
  const from = PAST_LEVEL_XP[v];
  if (from) progress.xp = carryXp(progress.level, progress.xp, from);
  progress.xpCurve = XP_CURVE.version;
  return true;
}
