/** The guided first shift's trucks, steps and reward (the steps themselves run in systems/progressionSystem.ts). */

export const TUTORIAL_TRUCK = 'TRK-2481';
export const TUTORIAL_OUTBOUND_TRUCK = 'TRK-2489';

/**
 * The guided first shift, a mission in steps that walks through the whole game: a delivery arrives and is unloaded
 * and put away, the stock list, an order picked and loaded, the crew, a first upgrade, contracts, and how the
 * business grows. The steps that happen in the yard advance from the simulation (tutorialSystem); the ones that look
 * at a tab advance from the HUD (tutorialAdvance), the upgrade step when something is bought.
 */
export const TUTORIAL_STEP = {
  welcome: 0,
  arrival: 1,
  dock: 2,
  unload: 3,
  stock: 4,
  load: 5,
  staff: 6,
  upgrades: 7,
  contracts: 8,
  grow: 9,
  done: 10,
} as const;

/** Steps shown in the card (the welcome counts as the first). */
export const TUTORIAL_STEPS = TUTORIAL_STEP.done;

/** Paid when the guided shift is finished (not when it is skipped): a start on the first upgrade or two. */
export const TUTORIAL_REWARD = { cash: 2000, xp: 150 };
