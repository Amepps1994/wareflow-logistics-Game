/**
 * Off-peak advice: for each client with deliveries, what agreeing off-peak deliveries (systems/offPeak.ts) would do,
 * before the player asks: what it costs a day (exact: the 5 % on its delivered pallets), how many fewer deliveries
 * come in the rush, how long a delivery is likely to wait for a door at the rush and in the hours after it (estimates,
 * the capacity forecast's door-queue model: systems/dockQueue.ts), and the forklifts' rush workload. Pure and
 * read-only: no random draw, nothing saved; the button is the client card's own "Ask for off-peak", which takes
 * effect at midnight as before.
 *
 * Every client books on the same daily curve (config/contracts rateAt), so moving one out of the rush takes its share
 * of the rush's deliveries away, and its deliveries come at the other hours instead, a little faster, with the one
 * booking each rush would have brought put back by the rush's length (the hours just after it get busier). The
 * comparison starts from the agreements in force at the next midnight (so a sixth client off-peak is weighed against
 * the five already off it), and the effects of several clients do not simply add up.
 *
 * What it does not do is recommend. Measured (post-v1.15 report, D): every client off-peak, the costliest client each
 * day, the clients this model rates best, and the clients a site late at its doors sends most of its rush from, each
 * played for the 36 runs. None improved on doing nothing reliably: they bought on-time deliveries with income at the
 * van unit and Regional 4, and at the grown site and Regional 10 they as often set off a jam in the hours after the
 * rush (a run or two lost tens of thousands). So a card says what the model expects as possible relief, with the exact
 * cost and the jam it could move, ranks the clients by relief for the money, and leaves the choice to the player.
 */
import type { Contract, DelayCause, GameState } from '../../types/game';
import { PEAK_LOAD, RATE_MEAN, TRAFFIC, WORKLOAD, inboundPallets, outboundPallets, rateAt } from '../config/contracts';
import { DOOR_QUEUE, queueWait } from '../systems/dockQueue';
import { supplyOf } from '../systems/capacityForecast';
import { dailyValue } from '../systems/contractSystem';
import { OFF_PEAK_RATE_MEAN } from '../systems/offPeak';

export type OffPeakVerdict = 'helps' | 'moves' | 'none' | 'already';

export interface OffPeakCard {
  contractId: string;
  client: string;
  /** Off-peak now, asked for from midnight, back to any time from midnight, or at any time. */
  status: 'off' | 'toOff' | 'toAny' | 'any';
  deliveriesPerDay: number;
  /** Dollars a day the 5 % takes off its deliveries (exact, from its terms). */
  costPerDay: number;
  /** The site's deliveries an hour at the rush, with the agreements as they stand and with this one too. */
  rushTrucks: [number, number];
  /** Likely game minutes a delivery waits for a door at the rush, and in the hours after it (estimates). */
  rushWait: [number, number];
  afterWait: [number, number];
  /** The forklifts' rush workload (share of their capacity), with and without (estimate). */
  forklifts: [number, number] | null;
  /** Their workload in the hours after the rush, where the deliveries go (estimate). */
  forkliftsAfter: [number, number] | null;
  verdict: OffPeakVerdict;
  /** One line on why. */
  why: string;
}

export interface OffPeakAdvice {
  cards: OffPeakCard[];
  /** Shipments late today for want of a door or a forklift (what off-peak deliveries free at the rush). */
  lateAtDoors: number;
  /** The clients whose deliveries the model expects to relieve the rush most for the money (verdict 'helps'), at most three. */
  best: string[];
  summary: string;
  caveats: string[];
}

/** The game hours after a rush that its put-back bookings and the off-peak clients' faster booking land in. */
const AFTER = TRAFFIC.rushHours.map(([a, b]) => [b, b + (b - a)] as [number, number]);
/** The booking rate just after each rush (both are normal hours). */
const AFTER_RATE = Math.max(...AFTER.map(([a]) => rateAt(a)));

const round1 = (x: number) => Math.round(x * 10) / 10;
/**
 * The causes of a late shipment that fewer deliveries at the rush relieve: waiting at the gate, for a door, at the
 * door for a forklift or for room in a lane, or on the public road behind a full yard (not stock, picking, sorting,
 * storage, faults, the weather or road traffic).
 */
const RELIEVED: DelayCause[] = ['gate', 'dock', 'assign', 'forklift', 'lanes', 'road'];
/** Late shipments today, for those causes, from which the site counts as pressed at the rush. */
export const PRESSED_FROM = 3;
/** Forklift load (share of capacity) from which an hour counts as busy: the forecast's warning mark. */
const BUSY = 0.85;

/** Is a contract's agreement in force from the next midnight on? */
function offFromMidnight(c: Contract): boolean {
  return c.offPeakChange ? c.offPeakChange.on : !!c.terms.offPeak;
}

/** What the doors see, for a set of clients off-peak (by contract id): deliveries an hour at the rush and after it, and the waits. */
function doorsWith(s: GameState, off: Set<string>): { rushTrucks: number; rushWait: number; afterWait: number; forklifts: number | null; forkliftsAfter: number | null } {
  const sup = supplyOf(s);
  const active = Object.values(s.contracts.active).filter((c) => c.status === 'active');
  let rushIn = 0;
  let afterIn = 0;
  let outRush = 0;
  let inMinutes = 0;
  let inTrucks = 0;
  let movesRush = 0;
  let movesAfter = 0;
  const conveyed = sup.conveyedShare;
  const inPer = conveyed * WORKLOAD.conveyorPerPallet + (1 - conveyed) * WORKLOAD.dockPerPallet;
  for (const c of active) {
    const t = c.terms;
    const perHour = t.inPerDay / 24;
    const pIn = Math.min(inboundPallets(t), (t.outPerDay * outboundPallets(t)) / Math.max(0.1, t.inPerDay));
    inMinutes += t.inPerDay * (WORKLOAD.dockBase + pIn * inPer);
    inTrucks += t.inPerDay;
    outRush += (t.outPerDay * PEAK_LOAD) / 24;
    const outMoves = t.outPerDay * outboundPallets(t) * WORKLOAD.outboundMoves;
    const inMoves = t.inPerDay * pIn * (conveyed + (1 - conveyed) * (sup.sortingArea ? WORKLOAD.sortedInboundMoves : 1));
    if (off.has(c.id)) {
      // none in the rush; the other hours a little busier, and each rush's one put-back booking after it
      const putBack = 1 / (AFTER[0]![1] - AFTER[0]![0]);
      afterIn += perHour * (AFTER_RATE / OFF_PEAK_RATE_MEAN) + putBack;
      movesRush += (outMoves * PEAK_LOAD) / 24;
      // its deliveries' moves land after the rush (a little faster booking, and the put-back one)
      movesAfter += (outMoves * (AFTER_RATE / RATE_MEAN)) / 24 + (inMoves * (AFTER_RATE / OFF_PEAK_RATE_MEAN)) / 24 + (inMoves / Math.max(0.1, t.inPerDay)) * putBack;
    } else {
      rushIn += perHour * PEAK_LOAD;
      afterIn += perHour * (AFTER_RATE / RATE_MEAN);
      movesRush += ((outMoves + inMoves) * PEAK_LOAD) / 24;
      movesAfter += ((outMoves + inMoves) * (AFTER_RATE / RATE_MEAN)) / 24;
    }
  }
  const minutes = inTrucks > 0 ? (inMinutes / inTrucks) * DOOR_QUEUE.inScale : 0;
  // the doors deliveries may use: their own and those open to both (the orders' overflow onto those is left out: an estimate)
  const doors = sup.conveyorDoors + sup.inForkliftDoors;
  const outShare = sup.bothDoors > 0 && sup.outDoors > 0 ? Math.max(0, (outRush * WORKLOAD.dockBase) / 60 - (sup.outDoors - sup.bothDoors) * 0.8) / Math.max(1, sup.bothDoors) : 0;
  const c = Math.max(0, doors - outShare);
  const wait = (lambda: number) => (lambda > 0 ? queueWait(Math.max(1, Math.round(c)), lambda, minutes, DOOR_QUEUE).wait + DOOR_QUEUE.assignMinutes : 0);
  // the forklifts at the rush: the forecast's fleet model on the crew of the tightest of the day's two rush shifts
  const crew = Math.min(sup.crew.day, sup.crew.evening);
  const cap = crew > 0 ? WORKLOAD.movesPerHour * Math.pow(crew, WORKLOAD.fleetExponent) * sup.speed : 0;
  return { rushTrucks: rushIn, rushWait: wait(rushIn), afterWait: wait(afterIn), forklifts: cap > 0 ? movesRush / cap : null, forkliftsAfter: cap > 0 ? movesAfter / cap : null };
}

/** The advice for every client with deliveries at site `s` (see above). */
export function offPeakAdvice(s: GameState): OffPeakAdvice {
  const caveats = [
    'Waits are estimates from the door model the Contracts tab uses: trucks come in bunches, and a full sorting area, a slow unload or a breakdown keep doors busy longer than it can see.',
    'Moving a client out of the rush moves its deliveries to the hours after it; several clients off-peak do not add up to the sum of each one alone.',
    'Off-peak trades income for room at the rush. In test games it sometimes raised on-time deliveries and sometimes set off a jam after the rush; nothing here predicts which.',
  ];
  const active = Object.values(s.contracts.active).filter((c) => c.status === 'active' && c.terms.inPerDay > 0);
  const base = new Set(active.filter(offFromMidnight).map((c) => c.id));
  const now = doorsWith(s, base);
  // what the site itself shows: orders and deliveries late today for want of a door or a forklift
  const lateAtDoors = RELIEVED.reduce((a, k) => a + (s.metrics.lateByCause[k] ?? 0), 0);
  const pressed = lateAtDoors >= PRESSED_FROM;
  const fair = now.rushTrucks / Math.max(1, active.filter((c) => !base.has(c.id)).length);
  const cards: OffPeakCard[] = active.map((c) => {
    const status: OffPeakCard['status'] = c.offPeakChange ? (c.offPeakChange.on ? 'toOff' : 'toAny') : c.terms.offPeak ? 'off' : 'any';
    const costPerDay = dailyValue({ ...c.terms, offPeak: false }) - dailyValue({ ...c.terms, offPeak: true });
    const isOff = base.has(c.id);
    // weigh this client off-peak against the rest as they stand (for one already off, what going back would undo)
    const without = new Set(base);
    without.delete(c.id);
    const before = isOff ? doorsWith(s, without) : now;
    const after = isOff ? now : doorsWith(s, new Set([...base, c.id]));
    const card: OffPeakCard = {
      contractId: c.id,
      client: c.client,
      status,
      deliveriesPerDay: c.terms.inPerDay,
      costPerDay,
      rushTrucks: [round1(before.rushTrucks), round1(after.rushTrucks)],
      rushWait: [round1(before.rushWait), round1(after.rushWait)],
      afterWait: [round1(before.afterWait), round1(after.afterWait)],
      forklifts: before.forklifts !== null && after.forklifts !== null ? [before.forklifts, after.forklifts] : null,
      forkliftsAfter: before.forkliftsAfter !== null && after.forkliftsAfter !== null ? [before.forkliftsAfter, after.forkliftsAfter] : null,
      verdict: 'none',
      why: '',
    };
    const saved = before.rushWait - after.rushWait;
    const spill = after.afterWait - before.afterWait;
    const fl = card.forklifts;
    const fa = card.forkliftsAfter;
    const busyRush = fl !== null && fl[0] >= BUSY;
    // the hours after the rush become the forklifts' new rush: the work moves rather than eases
    const newRush = fa !== null && fa[1] >= BUSY && fl !== null && fa[1] > fl[1];
    if (isOff) {
      card.verdict = 'already';
      card.why = `Off-peak${status === 'toAny' ? ' until midnight' : ''}: it takes about ${fmtWait(saved)} off a delivery's wait at the rush and costs $${Math.round(costPerDay)} a day.`;
    } else if (before.rushWait < DOOR_QUEUE.medium && !busyRush) {
      card.why = `No clear benefit: deliveries seldom wait for a door at the rush (about ${fmtWait(before.rushWait)}) and the forklifts have room then, so it would cost $${Math.round(costPerDay)} a day for little.`;
    } else if (saved >= 1.5 && after.afterWait <= after.rushWait + 1) {
      card.verdict = 'helps';
      card.why = `Possible relief: a delivery's wait at the rush about ${fmtWait(before.rushWait)} → ${fmtWait(after.rushWait)}, the hours after it ${fmtWait(before.afterWait)} → ${fmtWait(after.afterWait)}, for $${Math.round(costPerDay)} a day. An estimate: it can still set off a jam after the rush.`;
    } else if (spill > 0.5 || after.afterWait > after.rushWait + 1) {
      card.verdict = 'moves';
      card.why = `It moves the wait rather than taking it away: the rush ${fmtWait(before.rushWait)} → ${fmtWait(after.rushWait)}, the hours after ${fmtWait(before.afterWait)} → ${fmtWait(after.afterWait)}, for $${Math.round(costPerDay)} a day.`;
    } else if (busyRush && fl !== null && fl[0] - fl[1] >= 0.05 && newRush) {
      card.verdict = 'moves';
      card.why = `It moves the forklifts' busy hour rather than easing it: at the rush about ${Math.round(fl[0] * 100)}% → ${Math.round(fl[1] * 100)}% busy, but after it ${Math.round(fa[0] * 100)}% → ${Math.round(fa[1] * 100)}%, for $${Math.round(costPerDay)} a day.`;
    } else if (busyRush && fl !== null && fl[0] - fl[1] >= 0.05) {
      card.verdict = 'helps';
      card.why = `Possible relief: it eases the forklifts at the rush (about ${Math.round(fl[0] * 100)}% → ${Math.round(fl[1] * 100)}% busy${fa ? `, ${Math.round(fa[1] * 100)}% in the hours after` : ''}), for $${Math.round(costPerDay)} a day. An estimate: it can still set off a jam after the rush.`;
    } else {
      card.why = `No clear benefit: it takes little off the rush (a delivery's wait ${fmtWait(before.rushWait)} → ${fmtWait(after.rushWait)}) for $${Math.round(costPerDay)} a day.`;
    }
    // what the site itself shows, when the model sees little: said, not turned into advice. Asking a client off-peak
    // on the strength of the day's lates was measured (post-v1.15 report, D): it raised on-time deliveries at the van
    // unit and cost reputation and collapses at the grown site, so it stays the player's call
    if (card.verdict === 'none' && pressed && before.rushTrucks - after.rushTrucks >= fair * 0.75) {
      card.why += ` Still, ${lateAtDoors} shipments were late today for want of a door or a forklift, and ${c.client} sends about ${round1(before.rushTrucks - after.rushTrucks)} of the ${round1(before.rushTrucks)} deliveries an hour at the rush: asking may ease that, or move the jam into the hours after the rush. Your call.`;
    }
    return card;
  });
  // best value first: wait taken off the rush (and the forklifts' relief), net of what it adds after, per dollar a day
  const value = (k: OffPeakCard) =>
    (k.rushWait[0] - k.rushWait[1] - Math.max(0, k.afterWait[1] - k.afterWait[0]) + (k.forklifts ? (k.forklifts[0] - k.forklifts[1]) * 10 : 0) + (k.rushTrucks[0] - k.rushTrucks[1]) * 2) / Math.max(1, k.costPerDay);
  const helps = cards.filter((k) => k.verdict === 'helps').sort((a, b) => value(b) - value(a));
  const best = helps.slice(0, 3).map((k) => k.contractId);
  const summary = !cards.length
    ? 'No client sends deliveries yet.'
    : best.length
      ? `Most rush relief for the money, by the estimate: ${helps.slice(0, 3).map((k) => k.client).join(', ')}. A trade, not a fix: ask one at a time and watch the hours after the rush.`
      : now.rushWait < DOOR_QUEUE.medium
        ? `Off-peak deliveries would cost money for little here: deliveries wait about ${fmtWait(now.rushWait)} for a door at the rush.`
        : 'No client stands out: moving any one of them moves the wait into the hours after the rush rather than taking it away.';
  return { cards, lateAtDoors, best, summary, caveats };
}

function fmtWait(m: number): string {
  if (m < 0.75) return 'under a minute';
  if (m < 1.5) return 'a minute';
  return `${Math.round(m)} min`;
}
