/**
 * ProgressionSystem — network level-ups (bigger contract offers, new goods,
 * the next site; the traffic itself comes from the contracts signed) and the
 * first-session tutorial checks. The level is the company's, so the network
 * announces a new one through the site on screen (Network.tick).
 */
import { LEVELS } from '../config/levels';
import { EVENTS, EXIT_ALLOWANCE, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import type { GameState } from '../../types/game';
import type { SimContext } from '../simulation/context';
import { addLedger, notify } from '../simulation/helpers';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_REWARD, TUTORIAL_STEP, TUTORIAL_TRUCK } from '../config/tutorial';
import { contractSkus, refreshSkus, restartStarterFlows } from './contractSystem';
import { isSet } from '../../utils/format';

/** Products the site handles: those of its active client contracts (that it can store). */
export function activeSkusFor(s: GameState): string[] {
  return contractSkus(s);
}

/**
 * Refresh the active product list. Products a new contract brings start with
 * no stock, which is expected rather than an emergency, so they are marked as
 * already alerted until they recover.
 */
export function refreshActiveSkus(s: GameState): void {
  refreshSkus(s);
}

export function progressionSystem(ctx: SimContext): void {
  const { s } = ctx;
  if (s.tick % 30 !== 11) return;
  const next = LEVELS.find((l) => l.level === s.progress.level + 1);
  if (next && s.progress.xp >= next.xp) {
    s.progress.level = next.level;
    refreshActiveSkus(s);
  }
  if (activeSkusFor(s).length !== s.activeSkus.length) refreshActiveSkus(s);
  tutorialSystem(ctx);
}

export { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_REWARD, TUTORIAL_STEP, TUTORIAL_STEPS, TUTORIAL_TRUCK } from '../config/tutorial';

/** Time the guided shift gives the player, from the step that asks for it, to send its express order on its way. */
const TUTORIAL_OUTBOUND_SLACK = 45 * SIM_SECONDS_PER_GAME_MINUTE;

/**
 * The guided shift keeps the player on the inbound delivery and the stock list until both are done, so the express
 * order's clock starts when the player is free to act on it: until then its deadline keeps moving out to leave the
 * slack above (never in), and the time it stands waiting is not booked as a missed dock assignment.
 */
function holdTutorialOutbound(s: GameState): void {
  const out = s.trucks[TUTORIAL_OUTBOUND_TRUCK];
  const sh = out ? s.shipments[out.shipmentId] : undefined;
  if (!out || !sh || sh.status === 'inTransit' || sh.status === 'delivered' || sh.status === 'cancelled') return;
  const due = s.time + TUTORIAL_OUTBOUND_SLACK + EXIT_ALLOWANCE + sh.transitTime;
  if (sh.deadline < due) sh.deadline = out.deadline = due;
  // the wait the shift imposes is not a missed dock assignment, on the order or in today's totals (Where time went)
  const d = sh.delays;
  if (d?.assign) {
    const today = s.metrics.delayToday;
    if (today?.assign) today.assign = Math.max(0, today.assign - d.assign);
    d.assign = 0;
  }
  if (!out.assignedDock && isSet(out.waitStartAt)) out.waitStartAt = s.time;
}

/** End the guided shift: the autopilot takes the yard, the clients' trucks start coming, and a finished one pays. */
function finishTutorial(ctx: SimContext): void {
  const { s } = ctx;
  const tut = s.tutorial;
  tut.step = TUTORIAL_STEP.done;
  tut.active = false;
  tut.done = true;
  s.settings.autopilot = true;
  for (const t of Object.values(s.trucks)) t.tutorial = false;
  // a quiet landing: the first random decision waits the normal gap instead of landing on the completion toast
  s.scheduler.nextEventAt = Math.max(s.scheduler.nextEventAt, s.time + EVENTS.minGap);
  restartStarterFlows(ctx);
  s.economy.cash += TUTORIAL_REWARD.cash;
  addLedger(ctx, 'revenue', TUTORIAL_REWARD.cash, 'Mission: first shift');
  s.progress.xp += TUTORIAL_REWARD.xp;
  ctx.fx.push({ type: 'sound', id: 'cash' });
  notify(
    ctx,
    'success',
    'Tutorial complete',
    `First shift done: +$${TUTORIAL_REWARD.cash.toLocaleString('en-US')} and +${TUTORIAL_REWARD.xp} XP. The yard autopilot is on and your clients' trucks are on their way. Your career goals take it from here.`,
    null,
    true,
    'goals',
  );
}

/**
 * Steps (TUTORIAL_STEP): 0 welcome, 1 click the arriving van, 2 assign a dock, 3 watch the unload and put-away,
 * 4 the stock list, 5 load and send an order, 6 the crew, 7 a first upgrade, 8 contracts, 9 growing, 10 done.
 * Steps 1, 4, 6, 8 and 9 advance from the HUD, step 7 when an upgrade is bought; the rest from the state here.
 */
export function tutorialSystem(ctx: SimContext): void {
  const { s } = ctx;
  const tut = s.tutorial;
  if (!tut.active) return;
  // until the loading step the player is kept on the delivery and the stock list, so the express order's clock waits
  if (tut.step < TUTORIAL_STEP.load) holdTutorialOutbound(s);
  const truck = s.trucks[TUTORIAL_TRUCK];
  // the player turned the delivery away before docking it: there is nothing to unload, so on to the stock list
  if ((tut.step === TUTORIAL_STEP.arrival || tut.step === TUTORIAL_STEP.dock) && !truck) {
    tut.step = TUTORIAL_STEP.stock;
    notify(ctx, 'info', 'Delivery turned away', `Nothing to unload this time. Have a look at your stock, then send ${TUTORIAL_OUTBOUND_TRUCK}'s order out.`, null, true);
  }
  if (tut.step === TUTORIAL_STEP.dock && truck && truck.assignedDock) {
    tut.step = TUTORIAL_STEP.unload;
    truck.tutorial = false;
  }
  if (tut.step === TUTORIAL_STEP.unload) {
    const sh = Object.values(s.shipments).find((x) => x.truckId === TUTORIAL_TRUCK || x.id === truck?.shipmentId);
    if (!truck || sh?.status === 'delivered') {
      tut.step = TUTORIAL_STEP.stock;
      const belt = !!truck?.assignedDock && s.docks[truck.assignedDock]?.conveyor === 'fitted';
      notify(
        ctx,
        'success',
        'Shipment received',
        belt
          ? 'Every cage came off on the conveyor and dropped into the sorting area, where the sorter scans each one before it is put away.'
          : 'Every pallet was put away, and the stock count went up as each one landed in the racks.',
        null,
        false,
      );
    }
  }
  if (tut.step === TUTORIAL_STEP.load) {
    const out = s.trucks[TUTORIAL_OUTBOUND_TRUCK];
    const sh = out ? s.shipments[out.shipmentId] : Object.values(s.shipments).find((x) => x.truckId === TUTORIAL_OUTBOUND_TRUCK);
    const done = !out || !sh || sh.status === 'inTransit' || sh.status === 'delivered';
    if (done) {
      tut.step = TUTORIAL_STEP.staff;
      notify(ctx, 'success', 'Order on its way', 'Loaded and through the gate: the client pays once it is delivered, and more if it arrives on time.', null, false);
    }
  }
  if (tut.step >= TUTORIAL_STEP.done) finishTutorial(ctx);
}
