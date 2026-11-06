/**
 * View models for the Contracts tab: the site's capacity forecast (ui-model/capacity), open offers (with what each
 * would do to it) and running contracts with their service level.
 */
import type { Contract, ContractOffer, ContractTerms, GameState, TruckKind } from '../../types/game';
import { capacityForecast, type CapacityForecast } from '../systems/capacityForecast';
import { capacityView, offerCapacity, type CapacityView } from './capacity';
import { product } from '../../data/products';
import { OFFERS, SLA, STANDARD, payForReputation, tierDef } from '../config/contracts';
import { siteSize, siteTier, sizeDef } from '../config/warehouse';
import { cancelFee, dailyValue, dailyXp, inStarterGrace, inStarterTerm, judgedFrom, meanPallets, missingFor, onTimeShare, perDay } from '../systems/contractSystem';
import { clockString, fmtDuration, fmtInt, fmtMoney, gameMinutes, plural } from '../../utils/format';
import { EXIT_ALLOWANCE, SIM_SECONDS_PER_GAME_MINUTE } from '../config/balance';
import type { Tone } from './describe';
import { OFF_PEAK } from '../config/appointments';
import { rushWords } from '../systems/offPeak';

const minutesToSim = (m: number) => m * SIM_SECONDS_PER_GAME_MINUTE;

export { LOAD_MARK, loadTone } from './capacity';

const KIND_NAME: Record<TruckKind, string> = { van: 'vans', box: 'lorries', semi: 'artics' };

function trucksText(kinds: TruckKind[]): string {
  const uniq = [...new Set(kinds)];
  return uniq.map((k) => KIND_NAME[k]).join(', ');
}

/** "9 deliveries + 10 orders a day". */
export function flowsText(t: ContractTerms): string {
  return `${perDay(t.inPerDay)} deliveries + ${perDay(t.outPerDay)} orders a day`;
}

function termsLines(t: ContractTerms): { pallets: string; trucks: string; windows: string; pay: string; daily: string; sla: string } {
  return {
    pallets: `${t.pallets[0]}–${t.pallets[1]} pallets a truck (≈${Math.round(meanPallets(t))})`,
    trucks: trucksText(t.truckKinds),
    // an order's window runs to the exit gate: its truck must pull out of the dock the drive out of the yard sooner
    windows: `unload within ${fmtDuration(t.unloadWindow)} · orders leave within ${fmtDuration(t.loadWindow - gameMinutes(EXIT_ALLOWANCE))} · both +${STANDARD.perPallet} min a pallet over ${STANDARD.basePallets}${t.expressShare >= 0.05 ? ` · ${Math.round(t.expressShare * 100)}% express` : ''}`,
    pay: `$${t.rateIn} in · $${t.rateOut} out per pallet`,
    daily: fmtMoney(dailyValue(t)),
    // the share and the count it asks for over the shipments judged (8 of the last 10)
    sla: `${Math.round(t.sla * 100)}% on time (${Math.round(t.sla * SLA.window)} of the last ${SLA.window})`,
  };
}

export interface OfferCard {
  id: string;
  client: string;
  category: string;
  /** "Medium", or "Renewal". */
  badge: string;
  renewal: boolean;
  products: string[];
  flows: string;
  pallets: string;
  trucks: string;
  windows: string;
  pay: string;
  daily: string;
  /** "≈1,100 XP a day on time". */
  xp: string;
  sla: string;
  term: string;
  expiresIn: string;
  /** Urgent when it expires within the hour. */
  expiring: boolean;
  /** What the site lacks to take it ('' when nothing). */
  missing: string;
  /** The capacity forecast now and if accepted (a renewal: on its new terms), and a line on what it does. */
  capacity: CapacityView;
  impact: string;
  impactTone: Tone;
}

export interface ContractCard {
  id: string;
  /** Off-peak deliveries (systems/offPeak): where they stand, what is asked for, the change waiting for midnight; null for a client with no deliveries. */
  offPeak: { on: boolean; wants: boolean; text: string; change: string; hint: string } | null;
  client: string;
  category: string;
  starter: boolean;
  products: string[];
  flows: string;
  pay: string;
  daily: string;
  slaTarget: number;
  /** Recent shipments on time / judged, and the share (whole percent). */
  recentOnTime: number;
  recentTotal: number;
  recentShare: number;
  /** The service level is below target: a warning is open. */
  warned: boolean;
  /**
   * "On target", "Slipping", "Unhappy", and before anything is judged (in a neutral tone) "Settling in" (an opening
   * client's first hours), "Not judged yet" (an opening client after them) or "New" (a client you signed).
   */
  status: string;
  /** Clock time an opening client starts judging the service, while it has not yet (null otherwise). */
  judgedFrom: string | null;
  /** Shipments the client still allows to put it right (when warned). */
  graceLeft: number;
  /** An opening client in its first term: poor service costs the renewal, and the client stays to the end of the term. */
  staysTerm: boolean;
  tone: Tone;
  shipments: number;
  revenue: string;
  penalties: string;
  endsIn: string;
  renewalOffered: boolean;
  cancelFee: string;
}

export interface PastCard {
  id: string;
  client: string;
  outcome: string;
  tone: Tone;
}

export interface ContractsView {
  load: CapacityView;
  offers: OfferCard[];
  active: ContractCard[];
  past: PastCard[];
  /** Daily value of the running contracts. */
  dailyTotal: string;
  /** "Level 2 · offers up to Medium". */
  reach: string;
  /** "New clients pay 7% more (reputation 72)". */
  payNote: string;
  /** When the next offer is likely ('' when the table is full). */
  nextOffer: string;
}

const productNames = (skus: string[]) => skus.map((k) => product(k).name);

/** Time left: minutes and hours, or days and hours from two days up ("under a minute" at the very end, never "0 min"). */
export function remaining(simDelta: number): string {
  const m = Math.max(0, gameMinutes(simDelta));
  if (Math.round(m) < 1) return 'under a minute';
  if (m < 48 * 60) return fmtDuration(m);
  const h = Math.round(m / 60);
  return h % 24 ? `${Math.floor(h / 24)} d ${h % 24} h` : `${h / 24} d`;
}

export function offerCard(s: GameState, o: ContractOffer, now: CapacityForecast = capacityForecast(s)): OfferCard {
  const lines = termsLines(o.terms);
  const renewalOf = o.renewalOf ? s.contracts.active[o.renewalOf] : undefined;
  // a renewal replaces the running terms rather than adding to them
  const weighed = offerCapacity(s, renewalOf ? { replace: { contractId: renewalOf.id, terms: o.terms } } : { add: { terms: o.terms, skus: o.skus } }, now);
  return {
    id: o.id,
    client: o.client,
    category: o.category,
    badge: o.renewalOf ? 'Renewal' : tierDef(o.tier).label,
    renewal: !!o.renewalOf,
    products: productNames(o.skus),
    flows: flowsText(o.terms),
    ...lines,
    // what the client is worth towards the next network level, the way the money is shown: every shipment on time
    xp: `≈${fmtInt(Math.round(dailyXp(o.terms) / 10) * 10)} XP a day on time`,
    term: `term ${plural(o.terms.termDays, 'day')}`,
    expiresIn: remaining(o.expiresAt - s.time),
    expiring: gameMinutes(o.expiresAt - s.time) < 60,
    missing: missingFor(s, o.skus),
    capacity: weighed.view,
    impact: weighed.summary,
    impactTone: weighed.tone,
  };
}

export function contractCard(s: GameState, c: Contract): ContractCard {
  const share = onTimeShare(c);
  const recentOnTime = c.record.filter(Boolean).length;
  const judged = c.record.length;
  const warned = c.warnedAt >= 0;
  const settling = inStarterGrace(s, c);
  // nothing judged yet is not on target either: a neutral pill until the first judged shipment
  const tone: Tone = warned ? 'bad' : judged >= 4 && share < c.terms.sla ? 'warn' : judged ? 'good' : 'neutral';
  // an opening client past its first hours has run since the site opened: not new while its first judged shipment is to come
  const status = warned ? 'Unhappy' : tone === 'warn' ? 'Slipping' : judged ? 'On target' : settling ? 'Settling in' : c.starter ? 'Not judged yet' : 'New';
  return {
    id: c.id,
    client: c.client,
    category: c.category,
    starter: c.starter,
    products: productNames(c.skus),
    flows: flowsText(c.terms),
    pay: termsLines(c.terms).pay,
    daily: fmtMoney(dailyValue(c.terms)),
    slaTarget: Math.round(c.terms.sla * 100),
    recentOnTime,
    recentTotal: judged,
    recentShare: Math.round(share * 100),
    warned,
    status,
    judgedFrom: settling ? clockString(judgedFrom(c)) : null,
    graceLeft: warned ? Math.max(0, SLA.grace - c.sinceWarning) : 0,
    staysTerm: inStarterTerm(s, c),
    tone,
    shipments: c.shipments,
    revenue: fmtMoney(c.revenue),
    penalties: fmtMoney(c.penalties),
    endsIn: remaining(c.endsAt - s.time),
    renewalOffered: s.contracts.offers.some((o) => o.renewalOf === c.id),
    cancelFee: fmtMoney(cancelFee(c)),
    offPeak: offPeakLine(c),
  };
}

/** The client's delivery agreement in words, what the player can ask for, and when a change takes effect. */
function offPeakLine(c: Contract): ContractCard['offPeak'] {
  if (c.terms.inPerDay <= 0) return null;
  const pct = Math.round(OFF_PEAK.discount * 100);
  const on = !!c.terms.offPeak;
  const change = c.offPeakChange ? `from midnight: ${c.offPeakChange.on ? `off-peak (−${pct}%)` : 'any time'}` : '';
  return {
    on,
    wants: c.offPeakChange ? c.offPeakChange.on : on,
    text: on ? `Deliveries off-peak, outside ${rushWords()} (−${pct}% a pallet in)` : 'Deliveries at any time',
    change,
    hint: `Off-peak: the client books no delivery that would arrive ${rushWords()}, and sends them at the other hours instead, for ${pct}% less a pallet delivered. A change starts at midnight and holds for the day.`,
  };
}

const OUTCOME: Record<Exclude<Contract['status'], 'active'>, { text: string; tone: Tone }> = {
  ended: { text: 'Term ended', tone: 'neutral' },
  terminated: { text: 'Ended by the client (poor service)', tone: 'bad' },
  cancelled: { text: 'Cancelled by you', tone: 'warn' },
};

export function contractsView(s: GameState): ContractsView {
  const now = capacityForecast(s);
  const active = Object.values(s.contracts.active)
    .filter((c) => c.status === 'active')
    .sort((a, b) => Number(b.warnedAt >= 0) - Number(a.warnedAt >= 0) || a.signedAt - b.signedAt);
  const daily = active.reduce((a, c) => a + dailyValue(c.terms), 0);
  const level = s.progress.level;
  const pay = payForReputation(s.reputation) - 1;
  const open = s.contracts.offers.filter((o) => !o.renewalOf).length;
  return {
    load: capacityView(s, now),
    offers: [...s.contracts.offers].sort((a, b) => Number(!!b.renewalOf) - Number(!!a.renewalOf) || a.expiresAt - b.expiresAt).map((o) => offerCard(s, o, now)),
    active: active.map((c) => contractCard(s, c)),
    past: s.contracts.past.map((c) => {
      const o = c.status === 'active' ? OUTCOME.ended : OUTCOME[c.status];
      return { id: c.id, client: c.client, outcome: o.text, tone: o.tone };
    }),
    dailyTotal: fmtMoney(daily),
    // a building smaller than a distribution centre caps the offers below what the level would bring
    reach: `Level ${level} · offers up to ${tierDef(siteTier(s, level)).label}${siteTier(s, level) < Math.min(level, 4) ? ` (grow the ${sizeDef(siteSize(s)).name.toLowerCase()} for bigger)` : ''}`,
    payNote: `New clients pay ${Math.abs(Math.round(pay * 100))}% ${pay >= 0 ? 'more' : 'less'} (reputation ${Math.round(s.reputation)})`,
    nextOffer: open < OFFERS.maxOpen && !s.tutorial.active ? `about ${remaining(Math.max(s.contracts.nextOfferAt - s.time, minutesToSim(15)))}` : '',
  };
}
