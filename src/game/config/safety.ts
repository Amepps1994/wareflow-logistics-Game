/**
 * Site safety: people on foot and forklifts share the floor and the yard, and
 * where they cross paths there are near misses, and now and then an accident.
 * In the real industry most forklift incidents that hurt someone are a
 * pedestrian struck in a shared space, and the cure is segregation: guard
 * rails and marked walkways, then training. So the site has a safety score
 * from the near misses and accidents, and two upgrades that move it.
 *
 * A near miss is a forklift passing fast and close by someone walking
 * (systems/safetySystem.ts). It counts against the day's score; a few per
 * cent of them end in someone being struck, who is then off work for a day,
 * with a claim to pay and reputation lost. Units: metres, sim seconds,
 * dollars, game hours.
 */
export const SAFETY = {
  /** A forklift moving faster than this (m/s) within this distance (m) of someone walking is a near miss. */
  nearSpeed: 1.6,
  nearDistance: 1.35,
  /** Sim seconds before the same person can be in another near miss. */
  cooldown: 25,
  /** The chance a near miss is an accident: the person is struck. */
  accidentChance: 0.05,
  /** What an accident costs: the injury claim, the reputation lost, and the game hours the person is off work. */
  claim: 1500,
  reputation: -2,
  offHours: 24,
  /** The score: the floor as built, what each near miss today and each accident in the last few days takes off, and what the upgrades add. */
  base: 80,
  nearMiss: -4,
  accident: -20,
  accidentDays: 3,
  barriers: 12,
  training: 8,
  /** Pedestrian barriers: the share of close passes that still count as near misses (the rail was between them). */
  barriersNearMiss: 0.35,
  /** Safety training: what it does to the chance a near miss ends in an accident. */
  trainingAccident: 0.45,
  /** The Staff tab and Needs attention raise the alarm from this many near misses in a day, or below this score. */
  warnMisses: 3,
  warnBelow: 60,
};
