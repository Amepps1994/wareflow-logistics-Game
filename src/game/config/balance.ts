/**
 * All gameplay tuning lives here. Units: metres, sim seconds, dollars.
 * One sim second advances the game clock by GAME_SECONDS_PER_SIM_SECOND, so a
 * real minute at 1× is ten minutes on the site clock.
 */

export const TICK = 1 / 30;
export const MAX_TICKS_PER_FRAME = 48;
export const MAX_FRAME_DT = 0.25;
export const GAME_SECONDS_PER_SIM_SECOND = 10;
export const SIM_SECONDS_PER_GAME_MINUTE = 60 / GAME_SECONDS_PER_SIM_SECOND;
export const SHIFT_START_HOUR = 8;
export const DAY_SIM_SECONDS = (24 * 3600) / GAME_SECONDS_PER_SIM_SECOND;

export const START_CASH = 25000;
export const START_REPUTATION = 72;
export const CREDIT_LIMIT = -15000;

export const TRUCK = {
  roadSpeed: 11,
  yardSpeed: 5.2,
  reverseSpeed: 1.9,
  accel: 3.2,
  decel: 6,
  turnSlowdownRadius: 8,
  checkInTime: 3,
  exitCheckTime: 1.2,
  /** Seconds a checked-in truck waits at the gate for a decision before going to staging. */
  gateDecisionWindow: 9,
  /** Distance kept to the vehicle ahead. */
  followGap: 2.4,
  /** Seconds blocked before a truck may ghost through (deadlock breaker). */
  ghostAfter: 9,
  /** Free road needed at the map edge before the next truck may enter. */
  spawnClearance: 16,
  /**
   * Seconds a delivery stuck at a door on full storage waits, with every staging bay full and an outbound truck
   * waiting for that door, before the autopilot sends it away.
   */
  jamSendAway: 30,
};

/**
 * Time an outbound truck allows from pulling out of its dock to checking out at the exit gate: about 4 game
 * minutes from most doors, nearly 6 from the far end of a busy yard. An order's leave-by time is this much
 * before its delivery deadline less the road trip.
 */
export const EXIT_ALLOWANCE = 6 * SIM_SECONDS_PER_GAME_MINUTE;

export const FORKLIFT = {
  speed: 4.4,
  loadedSpeed: 3.9,
  turnRate: 4.4,
  forkSpeed: 2.4,
  advanceSpeed: 1.9,
  transferTime: 0.45,
  travelForkHeight: 0.18,
  reach: 1.45,
  /** Battery % per second while driving / lifting / idling. */
  drainMove: 0.12,
  drainLift: 0.22,
  drainIdle: 0.008,
  chargeRate: 0.55,
  chargeTarget: 96,
  lowBattery: 20,
  criticalBattery: 8,
  /** Speed multiplier when the battery is nearly flat. */
  limpFactor: 0.55,
  followGap: 2.1,
  laneOffset: 0.85,
  /** Seconds held up behind a forklift standing still in its lane before pulling out to pass it (when the way is clear). */
  passAfter: 0.8,
  /** Seconds held up in a ring of forklifts each waiting for the next before one breaks it by driving through (last resort). */
  ghostAfter: 3.2,
  /** Seconds a forklift may stand still mid-drive, whatever it waits for, before it drives on regardless (the watchdog). */
  watchdog: 24,
  /** How far the body reaches ahead of (forks and load) and behind (counterweight) the forklift's position. */
  bodyFront: 2.0,
  bodyRear: 1.3,
  /** Half the width of a side lane's mouth on the cross aisle, with a margin: nobody waits in it. */
  mouthHalf: 1.2,
  /** A lane is handed to the next forklift once its last one is this far from the junction. */
  releaseClear: 2.6,
  /** Seconds a forklift waits for a lane inside another lane before backing out to let others in. */
  giveWayAfter: 15,
};

export const ECONOMY = {
  inboundPerPallet: 48,
  outboundPerPallet: 72,
  expressMult: 1.35,
  rushMult: 1.9,
  latePenaltyShare: 0.45,
  onTimeBonusShare: 0.12,
  /** Operating costs in dollars per game hour (staff wages are separate: config/staff.ts). */
  forkliftPerHour: 14,
  facilityPerHour: 27,
  energyPerPercent: 0.85,
  /** Free dwell time for a truck on site (game minutes) before detention fees. */
  detentionFreeMinutes: 50,
  detentionPerMinute: 4,
  /**
   * Reputation lost per game minute for each truck queued back to the road. From 1.0 to 1.11 the check (once a sim
   * second) multiplied by 5 game minutes instead of a sixth of one, so 0.04 cost 1.2 a minute; at that rate trucks on
   * the road took more reputation from a grown site than late deliveries did. 0.3 (a quarter of what it really cost)
   * is the owner's choice of 19 October 2026 (post-v1.11 report, section C).
   */
  roadQueueRepPerMinute: 0.3,
  recountCost: 120,
  repackCost: 350,
  reorderFee: 450,
};

export const REPUTATION = {
  onTime: 1.1,
  /**
   * An on-time shipment adds the full `onTime` while reputation has this much room below the top, and less in
   * proportion above that, so reputation settles a little above the on-time share instead of filling up: with
   * every late one costing 3, about 83 at 80% on time, 92 at 90%, 96 at 95% and 99 at 98%. Trucks queued on the
   * road, short loads, damaged goods and declined rush orders take it lower.
   */
  onTimeHeadroom: 25,
  late: -3,
  partial: -4,
  declinedRush: -1.5,
  min: 0,
  max: 100,
};

/** What an on-time shipment adds to reputation at this reputation (see REPUTATION.onTimeHeadroom). */
export function onTimeReputation(reputation: number): number {
  const room = Math.max(0, REPUTATION.max - reputation);
  return REPUTATION.onTime * Math.min(1, room / REPUTATION.onTimeHeadroom);
}

export const STORAGE = {
  /** Warehouse utilisation above which handling slows and alerts fire. */
  nearFull: 0.9,
  slowdownAtFull: 0.25,
  /** The storage alert names the stock left by clients who have gone once it fills this share of the racks. */
  leftoverShare: 0.25,
};

/**
 * Stock left by a client who has gone (no client left stocks the product) is collected by that client, a truckload
 * at a time (contractSystem). It waits a while first, so the client's last deliveries are in and the player can sign
 * someone who would use the stock instead. The client pays a handling fee for each pallet it takes: about what
 * picking and loading one costs (an operator at $26 an hour moves some 14 pallets, and a pallet out takes 1.6 moves)
 * with a little over, far below an order's $72 a pallet, so a client leaving never pays like one staying.
 */
export const COLLECTION = {
  /** Game minutes after the contract ends before its stock is collected. */
  afterMinutes: 120,
  feePerPallet: 20,
  /** Collections open at once, and the game minutes between their trucks. */
  maxOpen: 2,
  stagger: 20,
  /** Game minutes the truck has to load: a long window, since a collection has no deadline to miss. */
  windowMinutes: 480,
};

/** A dock door fault: what the repair crew costs and how long it takes (the fault itself lasts 120 s). The HUD prices the repair from here. */
export const DOCK_REPAIR = { cost: 800, seconds: 18 };

/** A forklift breakdown: what the call-out costs and how long the repair takes (the breakdown itself lasts 90 s). */
export const FORKLIFT_REPAIR = { cost: 600, seconds: 12 };

export const SLOTTING = {
  /** Demand halves every this many sim seconds (3.5 game hours). */
  halfLife: 3.5 * 60 * 6,
  /** Demand seeded at the start, spread over the products (≈ picks over one half-life). */
  seedTotal: 24,
  /** Share of all picks that makes a product class A, and A+B together. */
  aShare: 0.5,
  bShare: 0.8,
  /** Gap between re-slot moves (sim seconds; 2 game minutes). */
  reslotCooldown: 12,
  /** A re-slot must change a pallet's handling cost by at least this many metres. */
  reslotMinGain: 8,
  /** Re-slot jobs wait behind all real work. */
  reslotPriority: 12,
};

export const EVENTS = {
  /** Sim seconds between decision events (randomised in this range). */
  minGap: 150,
  maxGap: 260,
  firstAfter: 170,
  decisionTimeout: 45,
};

export const SAVE = {
  /** Slot 1; slots 2 and 3 add `.2` / `.3` (a save from before slots is slot 1). */
  key: 'wareflow.save',
  backupKey: 'wareflow.save.backup',
  /** Separate careers kept side by side. */
  slots: 3,
  settingsKey: 'wareflow.settings',
  /** The player's profile (save/profile.ts): one per computer, apart from the slots. */
  profileKey: 'wareflow.profile',
  autosaveSeconds: 30,
  /**
   * 11: the parcel hub (10: the weather and its forecast; 9: inbound conveyors, the office's logistics coordinators and the
   * shipments' logistics steps; 8: the site office and its roles; 7: staff traits and experience; 6: client contracts and
   * the delay breakdown; 5: staff and shifts, the yard tractor, storage strategies).
   */
  version: 11,
};

export const ON_TIME_WINDOW = 56;
