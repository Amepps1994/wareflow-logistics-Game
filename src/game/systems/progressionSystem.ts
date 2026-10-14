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
import { notify } from '../simulation/helpers';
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

export const TUTORIAL_TRUCK = 'TRK-2481';
export const TUTORIAL_OUTBOUND_TRUCK = 'TRK-2489';

/** Time the guided shift gives the player, from the step that asks for it, to send its express order on its way. */
const TUTORIAL_OUTBOUND_SLACK = 45 * SIM_SECONDS_PER_GAME_MINUTE;

/**
 * The guided shift keeps the player on the inbound delivery until it is put away, so the express order's clock
 * starts when the player is free to act on it: until then its deadline keeps moving out to leave the slack above
 * (never in), and the time it stands waiting is not booked as a missed dock assignment.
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

/**
 * Steps: 0 welcome, 1 click the arriving truck, 2 assign a dock, 3 watch the
 * unload, 4 complete an outbound delivery, 5 done. Step 1 advances from the UI
 * (selection); the rest advance from simulation state here.
 */
export function tutorialSystem(ctx: SimContext): void {
  const { s } = ctx;
  const tut = s.tutorial;
  if (!tut.active) return;
  // until step 4 the player is kept on the inbound delivery, so the express order's clock waits with it
  if (tut.step < 4) holdTutorialOutbound(s);
  const truck = s.trucks[TUTORIAL_TRUCK];
  // the player turned the delivery away before docking it: there is nothing left to unload, so on to the outbound order
  if ((tut.step === 1 || tut.step === 2) && !truck) {
    tut.step = 4;
    notify(ctx, 'info', 'Delivery turned away', `Let's send an order out instead: assign ${TUTORIAL_OUTBOUND_TRUCK} to Dock 3.`, null, true);
  }
  if (tut.step === 2 && truck && truck.assignedDock) {
    tut.step = 3;
    truck.tutorial = false;
  }
  if (tut.step === 3) {
    const sh = Object.values(s.shipments).find((x) => x.truckId === TUTORIAL_TRUCK || x.id === truck?.shipmentId);
    if (!truck || sh?.status === 'delivered') {
      tut.step = 4;
      notify(ctx, 'success', 'Shipment received', 'Every pallet was put away and the stock count went up as each one landed.', null, false);
    }
  }
  if (tut.step === 4) {
    const out = s.trucks[TUTORIAL_OUTBOUND_TRUCK];
    const sh = out ? s.shipments[out.shipmentId] : Object.values(s.shipments).find((x) => x.truckId === TUTORIAL_OUTBOUND_TRUCK);
    const done = !out || !sh || sh.status === 'inTransit' || sh.status === 'delivered';
    if (done) {
      tut.step = 5;
      tut.active = false;
      tut.done = true;
      s.settings.autopilot = true;
      // a quiet landing: the first random decision waits the normal gap instead of landing on the completion toast
      s.scheduler.nextEventAt = Math.max(s.scheduler.nextEventAt, s.time + EVENTS.minGap);
      restartStarterFlows(ctx);
      notify(
        ctx,
        'success',
        'Tutorial complete',
        `Your outbound delivery is on its way and the yard autopilot is on. New clients will offer contracts: weigh them against your workload in the Contracts tab.`,
        null,
        true,
        'contracts',
      );
    }
  }
}
