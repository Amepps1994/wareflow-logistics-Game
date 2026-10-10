/**
 * Network levels. XP comes from completed shipments, mostly from on-time
 * ones; each level opens bigger contract offers (see TIERS in contracts.ts),
 * new kinds of goods and the next site. Levels never add traffic by
 * themselves: the work comes from the contracts the player signs.
 */

/** XP per pallet of a completed shipment (late ones earn a quarter), half as much again for rush orders. */
export const XP_PER_PALLET = { onTime: 12, late: 3, rushMult: 1.5 };
export interface LevelDef {
  level: number;
  /** Network milestone name shown in the UI. */
  name: string;
  /** Total XP needed to reach this level. */
  xp: number;
  unlockText: string;
}

export const LEVELS: LevelDef[] = [
  {
    level: 1,
    name: 'Southfield Depot',
    xp: 0,
    unlockText: 'One warehouse, three docks and two forklifts, with two clients already signed.',
  },
  {
    level: 2,
    name: 'Riverside Hub',
    xp: 1200,
    unlockText: 'Medium contract offers: electronics, machine parts and the first tractor-trailers. Riverside Hub can open.',
  },
  {
    level: 3,
    name: 'Eastport Cold Chain',
    xp: 3500,
    unlockText: 'Large contract offers and frozen food (build a cold room to take it on). Eastport Cold Chain can open.',
  },
  {
    level: 4,
    name: 'Regional Distribution Center',
    xp: 8500,
    unlockText: 'Major contract offers and hazardous goods. The Regional Distribution Center can open.',
  },
];

export function levelDef(level: number): LevelDef {
  return LEVELS[Math.max(0, Math.min(LEVELS.length - 1, level - 1))]!;
}
