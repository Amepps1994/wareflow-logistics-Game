/**
 * EconomySystem — running costs (facility, equipment, energy; wages are paid
 * by staffSystem), detention fees for
 * trucks kept too long, reputation loss for queues backing up onto the public
 * road, day rollover and bankruptcy. The low-cash warning is the company's,
 * so the network raises it (Network.checkCash) with every site's wages added up.
 */
import type { GameState } from '../../types/game';
import { CREDIT_LIMIT, ECONOMY, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { SHIFT_BY_ID, nextShiftChange } from '../config/staff';
import type { SimContext } from '../simulation/context';
import { addLedger, adjustReputation, isOnSite, notify, penalize, record, stockOnHand } from '../simulation/helpers';
import { dayOf, gameMinutes, isSet, plural } from '../../utils/format';
import { LANES } from '../layout/siteLayout';
import { shiftWagePerHour } from './staffSystem';
import { facilityPerHour } from '../config/warehouse';
import { officeEffects } from './officeEffects';

const GAME_HOUR = SIM_SECONDS_PER_GAME_MINUTE * 60;

/**
 * What the next shift's wages come to as rostered (the shift's hours at its
 * hourly rate), or eight hours of running costs in a state from before staffing.
 */
export function nextShiftWages(s: GameState): number {
  if (!s.staff || !s.staffing) return (Object.keys(s.forklifts).length * ECONOMY.forkliftPerHour + facilityPerHour(s, ECONOMY.facilityPerHour)) * 8;
  const { shift } = nextShiftChange(s.time);
  const def = SHIFT_BY_ID[shift];
  const hours = (def.end - def.start + 24) % 24;
  return shiftWagePerHour(s, shift) * hours;
}

export function economySystem(ctx: SimContext): void {
  const { s, dt } = ctx;
  const e = s.economy;
  const forklifts = Object.keys(s.forklifts).length;
  // a bigger building costs more to run (config/warehouse.ts); accountants in the office negotiate some of it away
  const perSecond = (forklifts * ECONOMY.forkliftPerHour + facilityPerHour(s, ECONOMY.facilityPerHour)) / GAME_HOUR;
  const cut = officeEffects(s).costCut;
  if (cut > 0 && s.office) s.office.costSavedToday += perSecond * cut * dt;
  e.costAccumulator += perSecond * (1 - cut) * dt;
  // book running costs in chunks so the ledger stays readable
  if (e.costAccumulator >= 25) {
    const amount = Math.floor(e.costAccumulator);
    e.costAccumulator -= amount;
    e.cash -= amount;
    e.costsToday += amount;
    e.costsTotal += amount;
    const last = e.ledger[e.ledger.length - 1];
    if (last && last.kind === 'cost' && last.label === 'Facility, equipment & energy' && s.time - last.t < 60) {
      last.amount -= amount;
      last.t = s.time;
    } else addLedger(ctx, 'cost', -amount, 'Facility, equipment & energy');
  }

  if (s.tick % 30 === 3) {
    // Detention: carriers bill for time on site beyond the free window. A collection's truck waits its turn on
    // purpose (it has no deadline), so it bills none.
    for (const t of Object.values(s.trucks)) {
      if (!isOnSite(t) || !isSet(t.gateInAt) || s.shipments[t.shipmentId]?.collection) continue;
      const dwell = gameMinutes(s.time - t.gateInAt);
      const over = dwell - ECONOMY.detentionFreeMinutes;
      if (over <= 0) continue;
      const owed = Math.floor(over * ECONOMY.detentionPerMinute * ctx.mods.detention);
      const due = owed - t.detentionCharged;
      if (due >= 20) {
        t.detentionCharged += due;
        penalize(ctx, due, `Detention ${t.id}`);
      }
    }
    // Queue backing up onto the road hurts reputation (this runs once a sim second: a sixth of a game minute).
    const roadQueue = Object.values(s.trucks).filter(
      (t) => t.status === 'approaching' && t.speed < 0.4 && t.pts[0]!.z > LANES.gateZ + 2 && t.motion && t.motion.cum[t.motion.cum.length - 1]! - t.motion.s > 1,
    ).length;
    if (roadQueue > 0) {
      adjustReputation(s, (-ECONOMY.roadQueueRepPerMinute * roadQueue) / SIM_SECONDS_PER_GAME_MINUTE, 'road');
      if (s.time - s.lastQueueAlert > 200) {
        s.lastQueueAlert = s.time;
        notify(ctx, 'warning', 'Trucks queuing on the public road', `${plural(roadQueue, 'truck')} ${roadQueue === 1 ? 'is' : 'are'} waiting outside the gate. Free up docks or staging bays.`, { kind: 'gate', id: 'gate' });
      }
    }
  }

  // Day rollover at midnight on the site clock.
  const day = dayOf(s.time);
  if (day > s.day) {
    e.days.push({
      day: s.day,
      revenue: e.revenueToday,
      costs: e.costsToday,
      penalties: e.penaltiesToday,
      shipments: s.metrics.completedToday,
      late: s.metrics.lateToday,
      delays: { ...s.metrics.delayToday },
      xp: s.metrics.xpToday ?? 0,
    });
    if (e.days.length > 14) e.days.shift();
    e.revenueToday = 0;
    e.costsToday = 0;
    e.penaltiesToday = 0;
    e.feesToday = 0;
    e.wagesPaidToday = 0;
    const m = s.metrics;
    m.completedToday = 0;
    m.lateToday = 0;
    m.delayToday = {};
    m.lateByCause = {};
    m.repToday = {};
    m.putawayToday = 0;
    m.outboundTrucksToday = 0;
    m.inboundTrucksToday = 0;
    m.shrinkToday = 0;
    m.sortedToday = 0;
    m.forkliftWorkToday = 0;
    m.forkliftWaitToday = 0;
    m.conveyedToday = 0;
    m.crossDockedToday = 0;
    m.perfectToday = 0;
    m.xpToday = 0;
    m.travelYesterday = m.travelToday;
    m.travelMovesYesterday = m.travelMovesToday;
    m.travelToday = 0;
    m.travelMovesToday = 0;
    s.slotting.movesToday = 0;
    s.slotting.reslotTravelToday = 0;
    s.slotting.day = day;
    if (s.yard?.tractor) {
      s.yard.tractor.helpedToday = 0;
      s.yard.tractor.savedToday = 0;
      s.yard.tractor.helped = [];
    }
    if (s.office) {
      s.office.disputedToday = 0;
      s.office.costSavedToday = 0;
      s.office.recordsFixedToday = 0;
      s.office.trackingToday = 0;
      s.office.advisedToday = 0;
    }
    if (s.carPark) s.carPark.overflowToday = 0;
    if (s.safety) s.safety.nearMissesToday = 0;
    m.dockBusy = 0;
    m.dockTotal = 0;
    m.forkliftBusy = 0;
    m.forkliftTotal = 0;
    m.stockAtDayStart = stockOnHand(s, ctx.L);
    m.onTimeAtDayStart = m.onTimeWindow.length ? m.onTimeWindow.filter(Boolean).length / m.onTimeWindow.length : 1;
    for (const d of Object.values(s.docks)) d.trucksToday = 0;
    for (const f of Object.values(s.forklifts)) {
      f.movesToday = 0;
      f.distanceToday = 0;
    }
    for (const c of Object.values(s.chargers)) {
      c.sessionsToday = 0;
      c.energyToday = 0;
    }
    s.day = day;
    record(ctx, 'info', `Day ${day} begins`, 'Daily counters have been reset.');
  }

  if (!s.gameOver && e.cash < CREDIT_LIMIT) {
    s.gameOver = true;
    notify(ctx, 'critical', 'Credit line exhausted', 'WareFlow can no longer pay its bills. Start a new game to try again.');
  }
}
