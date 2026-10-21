/**
 * Service advice: which forklift, if any, is worth sending for its preventive service (systems/maintenance.ts), when,
 * and why, read from the site as it is. Pure and read-only: no random draw, no state changed, nothing saved; the
 * buttons it offers are the forklift's own Service commands, which check again before they spend anything.
 *
 * What the game itself says a service buys: for two days after it, half of the breakdowns that fall on that forklift
 * are caught first (SERVICE.catchShare, on a random stream of its own). Breakdowns come from the decision stream at
 * a site's own pace, about a quarter of one a game hour whatever the fleet (measured: the 1.15.0 suite's base runs,
 * grow 30 in 120 h, grown 23.5 in 96 h, Regional 4 19 and Regional 10 20.5 in 72 h), and fall on a forklift that is
 * free at the time (not carrying, not charging), picked at random: how hard a forklift works does not make it
 * likelier to break. So a forklift's share of them is about one in the fleet's size, and which forklift matters little.
 *
 * What a caught breakdown saves depends on how the player answers one: waited out (free, the decision's default) it
 * would have stopped the forklift for 15 game minutes; paid for, it would have cost the $600 call-out (FORKLIFT_REPAIR).
 * A service costs its fee and takes the forklift off the floor for 40 minutes at night. So against a player who waits
 * breakdowns out a service costs more forklift time than it saves on any fleet bigger than two, and money besides;
 * against a player who pays call-outs it can pay for itself, as long as the night it takes the forklift from is
 * quiet. Measured (scripts/peaks.ts --player=maintenance|service-advice|service-weigh|service-poor, with and without
 * --callouts; the post-v1.15 report, M3): services every night lost money on every kind of site, and an earlier
 * version of this advice that booked them when the rush was tight cost the grown site reputation and collapses,
 * because its nights are busy. Hence the rules below: the call-outs the player paid lately (the ledger) decide whether
 * there is money to save at all, and the night shift's load with one forklift off decides whether tonight is free.
 *
 * Figures are estimates: the faults a forklift is likely to see in two days is a rate times a share, not a promise
 * (a few, or none); the advice says so, and says what it leaves out.
 */
import type { Forklift, GameState, ShiftId } from '../../types/game';
import { SERVICE } from '../config/maintenance';
import { WORKLOAD } from '../config/contracts';
import { FORKLIFT_REPAIR, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import { capacityForecast, demandOf, shiftPeak, supplyOf } from '../systems/capacityForecast';
import { inService, serviceBlock } from '../systems/maintenance';
import { crewed } from '../systems/staffSystem';
import { clockString, hourOf } from '../../utils/format';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

export const ADVICE = {
  /** Breakdowns a site sees a game hour, measured (see above). */
  faultsPerHour: 0.25,
  /**
   * The share of a forklift's even share of them that falls on it in fact: a fault falls only on a forklift that is
   * free at the time, so a working fleet spares some. Measured with the advice followed (post-v1.15 report, D1): 0.83
   * of the faults expected were caught on the training seeds, 0.78 on the held-out ones.
   */
  faultShare: 0.8,
  /** Game minutes a breakdown waited out stops a forklift for (eventSystem: 90 sim seconds). */
  stopMinutes: 15,
  /** Load (with one forklift off) from which a shift is too busy to spare one: the night for a service, the rush for a fault. */
  busyFrom: 0.8,
  /** Call-outs saved against the fee: from this many times the fee a service is advised, from `weighFrom` worth weighing. */
  adviseFrom: 2,
  weighFrom: 1.2,
  /** A forklift whose cover has this many game hours left counts as covered. */
  coveredHours: 24,
  /** Cash to keep in hand after the fee (no advice to spend below it). */
  cashFloor: 4000,
  /** Fleets of this size or more take two services a night; smaller ones one. */
  twoANightFrom: 6,
};

export type ServiceVerdict = 'advise' | 'weigh' | 'none';

export interface ServicePick {
  id: string;
  /** Tonight, at the night rate, from SERVICE.nightHour once it is free (the advice never takes a forklift off now). */
  night: number;
  /** Game hours of cover it has left (0: none). */
  coverLeft: number;
  /** Faults likely to fall on it over the cover a service would add, and how many of them a service would catch (estimates). */
  faults: number;
  caught: number;
  /** What those caught faults would save: call-outs in dollars (if paid for), or game minutes of stoppage (if waited out). */
  savedCash: number;
  savedMinutes: number;
  why: string;
}

export interface ServiceAdvice {
  verdict: ServiceVerdict;
  /** One line: what to do. */
  headline: string;
  /** Why, in a sentence or two, with the figures it rests on. */
  reason: string;
  /** The forklifts to book, in order (one a night, two on a big fleet), with the next one's turn after. */
  picks: ServicePick[];
  /** How busy the rest of the fleet would be at the rush with one forklift down (null with no work in the forecast). */
  oneDown: number | null;
  /** The shift whose rush that is. */
  shift: ShiftId | null;
  /** Crewed forklifts on that shift. */
  crew: number;
  /** The night shift with one forklift off for a service: its crew and load (0 with nobody on at night). */
  night: { crew: number; load: number };
  /** Breakdown call-outs paid in the ledger's recent lines (the player's habit the savings rest on). */
  callOuts: number;
  /** What the figures leave out. */
  caveats: string[];
}

/** Game hours of cover a forklift's last service has left (0 with none, or run out). */
export function coverLeft(s: GameState, f: Forklift): number {
  if (f.servicedAt === undefined) return 0;
  const end = f.servicedAt + SERVICE.coverHours * HOUR;
  return Math.max(0, (end - s.time) / HOUR);
}

const pct = (u: number) => `${Math.round(Math.min(u, 9.99) * 100)}%`;
const money = (n: number) => `$${Math.round(n).toLocaleString('en-US')}`;
const one = (n: number) => (n >= 10 ? String(Math.round(n)) : n.toFixed(1));

/** Breakdown call-outs paid lately: the ledger's "Repair <forklift>" lines (it keeps its newest 80). */
function callOutsOf(s: GameState): number {
  return s.economy.ledger.filter((e) => e.label.startsWith('Repair ') && s.forklifts[e.label.slice(7)] !== undefined).length;
}

/** The forecast's forklift load at the night shift's busiest hour with one forklift taken off (its moves model, forecastFrom). */
function nightLoad(s: GameState): { crew: number; load: number } {
  const sup = supplyOf(s);
  const crew = Math.min(sup.forklifts, sup.crew.night);
  if (crew === 0) return { crew, load: 0 };
  const d = demandOf(s, sup);
  const conveyed = sup.sortingArea ? sup.conveyedShare : 0;
  const inMoves = conveyed + (1 - conveyed) * (sup.sortingArea ? WORKLOAD.sortedInboundMoves : 1);
  const demand = (d.inPallets * inMoves + d.outPallets * WORKLOAD.outboundMoves) * shiftPeak('night');
  if (demand <= 0) return { crew, load: 0 };
  if (crew === 1) return { crew, load: 9.99 };
  return { crew, load: demand / (WORKLOAD.movesPerHour * Math.pow(crew - 1, WORKLOAD.fleetExponent) * sup.speed) };
}

/** The advice for site `s` now (see above). */
export function serviceAdvice(s: GameState): ServiceAdvice {
  const caveats = [
    'Estimates: faults come at random, about a quarter of one a game hour at a site, on whichever forklift is free at the time; two days may bring none, or several.',
    'Whether you pay call-outs is read from your recent ledger. It leaves out what a stop costs on the day: one at the rush, or one that blocks an aisle, costs more than one in a quiet hour.',
  ];
  const fl = Object.values(s.forklifts);
  const fc = capacityForecast(s);
  const dim = fc.dimensions.find((d) => d.id === 'forklifts');
  const shift = (dim?.shift ?? null);
  const crew = shift ? Math.min(fl.length, supplyOf(s).crew[shift]) : fl.filter((f) => crewed(s, f)).length;
  const demand = dim?.demandPerHour ?? 0;
  const cap = dim?.capacityPerHour ?? 0;
  // the rest of the fleet at the rush with one forklift down: the forecast's own fleet model, one fewer crewed
  const oneDown = demand > 0 && cap > 0 && crew >= 2 ? demand / (cap * Math.pow((crew - 1) / crew, WORKLOAD.fleetExponent)) : demand > 0 && crew <= 1 ? Infinity : null;
  const night = nightLoad(s);
  const callOuts = callOutsOf(s);
  const payer = callOuts > 0;
  const none = (headline: string, reason: string, picks: ServicePick[] = []): ServiceAdvice => ({ verdict: 'none', headline, reason, picks, oneDown, shift, crew, night, callOuts, caveats });
  if (!fl.length) return none('No forklifts to service.', 'The site has no forklifts yet.');
  // a fault never stops a site's last free forklift (eventSystem needs two free ones), so one forklift needs no cover
  if (fl.length < 2) return none('No service needed with one forklift.', 'Breakdowns only come to a fleet of two or more.');
  if (oneDown === null) return none('No service needed: no work in the forecast.', 'With no contracts to work, a breakdown costs nothing to speak of.');
  // forklifts that could be booked: not in service, not booked already, not broken down
  const open = fl.filter((f) => !inService(s, f) && f.serviceAt === undefined && f.brokenUntil <= s.time);
  const booked = fl.filter((f) => f.serviceAt !== undefined || inService(s, f));
  const uncovered = open.filter((f) => coverLeft(s, f) < ADVICE.coveredHours);
  if (!uncovered.length) {
    return none(
      booked.length ? 'No more services needed for now.' : 'No service needed: your forklifts are covered.',
      booked.length ? `${booked.map((f) => f.id).join(', ')} ${booked.length === 1 ? 'is' : 'are'} booked or in service; the rest are covered for at least ${ADVICE.coveredHours} more hours.` : `Every forklift was serviced in the last day; their cover runs ${ADVICE.coveredHours} hours or more yet.`,
    );
  }
  // which first: no cover before some, then the least left; then the one free soonest (no job); then by number
  const order = [...uncovered].sort((a, b) => coverLeft(s, a) - coverLeft(s, b) || Number(!!a.taskId) - Number(!!b.taskId) || a.id.localeCompare(b.id));
  const perNight = fl.length >= ADVICE.twoANightFrom ? 2 : 1;
  const start = nextNightStart(s);
  // forklifts already booked for tonight, in service now or serviced earlier tonight take tonight's turns: never the
  // fleet off at once, nor one after another through the night
  const from = nightWindowStart(s);
  const tonight = fl.filter((f) => inService(s, f) || (f.serviceAt !== undefined && f.serviceAt < start + 10 * HOUR) || (f.servicedAt !== undefined && f.servicedAt >= from && f.servicedAt <= s.time)).length;
  const slots = Math.max(0, perNight - tonight);
  const share = 1 / fl.length;
  const picks: ServicePick[] = order.slice(0, slots + 1).map((f, i) => {
    const left = coverLeft(s, f);
    // the faults likely to fall on it over the cover a service would add (its own share of the site's)
    const faults = ADVICE.faultsPerHour * ADVICE.faultShare * (SERVICE.coverHours - left) * share;
    const caught = faults * SERVICE.catchShare;
    const cover = left > 0 ? `its cover runs out in about ${Math.round(left)} h` : f.servicedAt === undefined ? 'it has not been serviced' : 'its cover has run out';
    return {
      id: f.id,
      night: i < slots ? start : start + 24 * HOUR,
      coverLeft: left,
      faults,
      caught,
      savedCash: payer ? caught * FORKLIFT_REPAIR.cost : 0,
      savedMinutes: caught * (payer ? FORKLIFT_REPAIR.seconds / SIM_SECONDS_PER_GAME_MINUTE : ADVICE.stopMinutes),
      why: `${cover}; it would likely catch about ${one(caught)} of the faults due on it over two days (an estimate).`,
    };
  });
  const first = picks[0]!;
  const fee = SERVICE.feeNight;
  // what tonight's service is worth, both ways, in the player's own terms
  const ifPaid = first.caught * FORKLIFT_REPAIR.cost;
  const ifWaited = first.caught * ADVICE.stopMinutes;
  if (!payer) {
    // a service against stops waited out: forklift minutes for forklift minutes (and the fee); worth weighing only when
    // it saves more of them than it takes, at a rush with no room, from a night with nobody busy
    const weigh = ifWaited > SERVICE.minutes && (oneDown ?? 0) >= ADVICE.busyFrom && night.load < ADVICE.busyFrom;
    const reason =
      `You wait breakdowns out (free; each stops a forklift for ${ADVICE.stopMinutes} minutes). A service on ${first.id} costs ${money(fee)} and ${SERVICE.minutes} minutes off the floor and would save about ${Math.round(ifWaited)} minutes of stops over two days (an estimate)` +
      (weigh ? ', at a rush with no forklift to spare.' : `, so it costs more than it saves. If you paid ${money(FORKLIFT_REPAIR.cost)} call-outs, it would save about ${money(ifPaid)}.`);
    if (!weigh) return none('No service needed: it costs more than it saves.', reason, picks);
    if (s.economy.cash - fee < ADVICE.cashFloor) return none('No service advised: cash is tight.', `A service at the night rate (${money(fee)}) would leave less than ${money(ADVICE.cashFloor)} in hand.`, picks);
    return withTonight(s, 'weigh', picks, reason, { oneDown, shift, crew, night, callOuts, caveats, perNight });
  }
  if (s.economy.cash - fee < ADVICE.cashFloor) return none('No service advised: cash is tight.', `A service at the night rate (${money(fee)}) would leave less than ${money(ADVICE.cashFloor)} in hand.`, picks);
  const value = `You paid ${callOuts} breakdown call-out${callOuts === 1 ? '' : 's'} lately (${money(FORKLIFT_REPAIR.cost)} each). A service on ${first.id} (${money(fee)}, ${SERVICE.minutes} minutes off at night) would save about ${money(ifPaid)} in call-outs over two days (an estimate)`;
  if (ifPaid < fee * ADVICE.weighFrom) return none('No service needed: too few faults to catch.', `${value}: not enough to cover the fee on a fleet of ${fl.length}.`, picks);
  if (night.load >= ADVICE.busyFrom) {
    return none(
      'Not tonight: the night shift needs every forklift.',
      `${value}, but with one off at night the other ${night.crew - 1} would be about ${pct(night.load)} busy, so it would cost work. Book one on a quiet night, or wait breakdowns out.`,
      picks,
    );
  }
  const verdict: ServiceVerdict = ifPaid >= fee * ADVICE.adviseFrom ? 'advise' : 'weigh';
  return withTonight(s, verdict, picks, `${value}, and the night has a forklift to spare${night.crew ? ` (the other ${night.crew - 1} about ${pct(night.load)} busy)` : ' (nobody works it)'}.`, { oneDown, shift, crew, night, callOuts, caveats, perNight });
}

/** The verdict for the picks due tonight (or, when tonight's turns are taken, who is next). */
function withTonight(
  s: GameState,
  verdict: Exclude<ServiceVerdict, 'none'>,
  picks: ServicePick[],
  reason: string,
  rest: Pick<ServiceAdvice, 'oneDown' | 'shift' | 'crew' | 'night' | 'callOuts' | 'caveats'> & { perNight: number },
): ServiceAdvice {
  const { perNight, ...base } = rest;
  const start = picks[0]!.night;
  const firsts = picks.filter((p) => p.night === start);
  if (start > nextNightStart(s)) {
    return {
      ...base,
      verdict: 'none',
      headline: `Tonight's service is booked; next in line: ${picks[0]!.id}, tomorrow night.`,
      reason: `One forklift a night${perNight > 1 ? ' (two on a fleet this size)' : ''}, so the fleet is never short more than that at once.`,
      picks,
    };
  }
  const names = firsts.map((p) => p.id).join(' and ');
  const after = picks.length > firsts.length ? ` Then ${picks[picks.length - 1]!.id} the night after, so the fleet is never short two at once.` : '';
  return {
    ...base,
    verdict,
    headline: verdict === 'advise' ? `Book ${names} for tonight.` : `Worth weighing: ${names} tonight.`,
    reason: reason + after,
    picks,
  };
}

/** The start of the night service window under way (from SERVICE.nightHour; before 06:00, last evening's), or the next one. */
function nightWindowStart(s: GameState): number {
  const h = hourOf(s.time);
  if (h >= SERVICE.nightHour) return s.time - (h - SERVICE.nightHour) * HOUR;
  if (h < 6) return s.time - (h + 24 - SERVICE.nightHour) * HOUR;
  return s.time + (SERVICE.nightHour - h) * HOUR;
}

/** The start of the next night service window from now (tonight from SERVICE.nightHour; now if it is night already). */
function nextNightStart(s: GameState): number {
  const h = hourOf(s.time);
  if (h >= SERVICE.nightHour || h < 6) return s.time;
  return s.time + (SERVICE.nightHour - h) * HOUR;
}

/** One forklift's line for its panel: where it stands in the advice. */
export function servicePriority(s: GameState, f: Forklift, advice: ServiceAdvice = serviceAdvice(s)): { tone: 'good' | 'warn' | 'info'; text: string } {
  if (inService(s, f)) return { tone: 'info', text: `In service until ${clockString(f.serviceUntil!)}.` };
  if (f.serviceAt !== undefined) return { tone: 'info', text: `Booked for ${clockString(f.serviceAt)}.` };
  const i = advice.picks.findIndex((p) => p.id === f.id);
  if (i >= 0 && advice.verdict !== 'none') {
    const p = advice.picks[i]!;
    const when = p.night > s.time + 20 * HOUR ? 'tomorrow night' : 'tonight';
    return { tone: advice.verdict === 'advise' ? 'warn' : 'info', text: `${advice.verdict === 'advise' ? 'Advised' : 'Worth weighing'} ${when}: ${p.why}` };
  }
  const left = coverLeft(s, f);
  if (left >= ADVICE.coveredHours) return { tone: 'good', text: `Covered for another ${Math.round(left)} h.` };
  if (serviceBlock(s, f) === null && advice.verdict === 'none') return { tone: 'good', text: advice.headline };
  return { tone: 'info', text: advice.verdict === 'none' ? advice.headline : 'Not first in line: faults fall on forklifts at random, so the advice takes one at a time.' };
}
