/**
 * Staff welfare: how the people on site are looked after, and what it does
 * to their work. Real operators spend on the breakroom, the lockers and the
 * car park because a crew that has somewhere to sit, eat and park turns up on
 * time and works steadily. Here welfare is a score from 0 to 100, read from
 * the site every tick (staffSystem.siteWelfare):
 *
 * - the break area as built scores the base; the Staff breakroom and the
 *   Welfare suite (Upgrades → Site → Staff breakroom) add to it;
 * - an operations manager in the office adds a little (someone runs the shifts);
 * - a day the car park ran out, with people parked on the road, takes some off
 *   for each of them (up to a cap); more people on break than seats takes more off.
 *
 * The score sets a pace multiplier for everyone's own work (driving and
 * handling, pallets at the door, the gate, the sort benches): neutral at 60,
 * a few per cent either way at the extremes. Units: dollars.
 */
import type { WarehouseSize } from './warehouse';

export interface BreakroomLevelDef {
  level: 1 | 2;
  name: string;
  /** Seats in the break area at this level (the room as built has BREAK_SEATS[0]). */
  seats: number;
  cost: number;
  requiresSize: WarehouseSize;
  blurb: string;
}

export const BREAKROOM_LEVELS: BreakroomLevelDef[] = [
  { level: 1, name: 'Staff breakroom', seats: 12, cost: 5000, requiresSize: 2, blurb: 'a glazed room with a kitchen counter, a fridge and a vending machine' },
  { level: 2, name: 'Welfare suite', seats: 16, cost: 9000, requiresSize: 3, blurb: 'a sofa, a television and a water cooler, lockers for every crew' },
];

/** Seats in the break area by breakroom level (0: the corner by the staff door as built). */
export const BREAK_SEATS = [8, ...BREAKROOM_LEVELS.map((l) => l.seats)];

export function breakSeats(level: number): number {
  return BREAK_SEATS[Math.max(0, Math.min(BREAKROOM_LEVELS.length, Math.round(level)))]!;
}

export const WELFARE = {
  /** The break area as built: neutral, so a new site works at the pace the game was built on. */
  base: 60,
  /** What each breakroom level adds. */
  breakroom: [0, 14, 24],
  /** An operations manager on the roster. */
  manager: 6,
  /** Per person who parked on the road today, and the most that takes off. */
  roadEach: 3,
  roadCap: 12,
  /** More people on break than seats. */
  crowded: 10,
  /** Pace multiplier: 1 at `neutral`, this much more or less per point. */
  neutral: 60,
  perPoint: 0.002,
  /** The pace multiplier's range. */
  paceMin: 0.88,
  paceMax: 1.08,
};

/** The pace multiplier a welfare score gives. */
export function welfarePaceOf(score: number): number {
  return Math.max(WELFARE.paceMin, Math.min(WELFARE.paceMax, 1 + (score - WELFARE.neutral) * WELFARE.perPoint));
}
