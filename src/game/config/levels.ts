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
    unlockText: 'A small van unit with two docks and two forklifts, and two clients already signed.',
  },
  {
    level: 2,
    name: 'Riverside Hub',
    xp: 1200,
    unlockText: 'Electronics and machine parts. Grow your unit into a warehouse (65 reputation) for lorries and medium contracts, or open Riverside Hub.',
  },
  {
    level: 3,
    name: 'Eastport Cold Chain',
    xp: 3500,
    unlockText: 'Frozen food (build a cold room to take it on). Grow a warehouse into a distribution centre (75 reputation) for artics and large contracts, or open Eastport Cold Chain.',
  },
  {
    level: 4,
    name: 'Regional Distribution Center',
    xp: 8500,
    unlockText: 'Major contract offers at distribution centres and hazardous goods. The Regional Distribution Center can open (82 reputation).',
  },
];

export function levelDef(level: number): LevelDef {
  return LEVELS[Math.max(0, Math.min(LEVELS.length - 1, level - 1))]!;
}
