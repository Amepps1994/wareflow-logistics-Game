/**
 * View models for the Contracts tab: the site's workload, open offers (with
 * what each would add to it) and running contracts with their service level.
 */
import type { Contract, ContractOffer, ContractTerms, GameState, TruckKind } from '../../types/game';
import { product } from '../../data/products';
import { tierDef } from '../config/contracts';
import { cancelFee, dailyValue, meanPallets, missingFor, onTimeShare, workload, type Workload } from '../systems/contractSystem';
import { fmtDuration, fmtMoney, gameMinutes } from '../../utils/format';
import type { Tone } from './describe';

export interface LoadView {
  /** Whole percent. */
  forklifts: number;
  docks: number;
  overall: number;
  tone: Tone;
  /** One-word reading of the overall load. */
  label: string;
}

/** Comfortable below 70%, stretched to 88%, overloaded above. */
export function loadTone(share: number): Tone {
  return share < 0.7 ? 'good' : share < 0.88 ? 'warn' : 'bad';
}

export function loadView(w: Workload): LoadView {
  const tone = loadTone(w.overall);
  return {
    forklifts: Math.round(w.forklifts * 100),
    docks: Math.round(w.docks * 100),
    overall: Math.round(w.overall * 100),
    tone,
    label: tone === 'good' ? 'Room to grow' : tone === 'warn' ? 'Busy' : 'Overloaded',
  };
}

const KIND_NAME: Record<TruckKind, string> = { van: 'vans', box: 'box trucks', semi: 'tractor-trailers' };

function trucksText(kinds: TruckKind[]): string {
  const uniq = [...new Set(kinds)];
  return uniq.map((k) => KIND_NAME[k]).join(', ');
}

/** "9 deliveries + 10 orders a day". */
export function flowsText(t: ContractTerms): string {
  const n = (x: number) => (x >= 10 ? Math.round(x) : Math.round(x * 10) / 10);
  return `${n(t.inPerDay)} deliveries + ${n(t.outPerDay)} orders a day`;
}

function termsLines(t: ContractTerms): { pallets: string; trucks: string; windows: string; pay: string; daily: string; sla: string } {
  return {
    pallets: `${t.pallets[0]}–${t.pallets[1]} pallets a truck (≈${Math.round(meanPallets(t))})`,
    trucks: trucksText(t.truckKinds),
    windows: `unload within ${fmtDuration(t.unloadWindow)} · orders leave within ${fmtDuration(t.loadWindow)}${t.expressShare >= 0.05 ? ` · ${Math.round(t.expressShare * 100)}% express` : ''}`,
    pay: `$${t.rateIn} in · $${t.rateOut} out per pallet`,
    daily: fmtMoney(dailyValue(t)),
    sla: `${Math.round(t.sla * 100)}% on time`,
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
  sla: string;
  term: string;
  expiresIn: string;
  /** Urgent when it expires within the hour. */
  expiring: boolean;
  /** What the site lacks to take it ('' when nothing). */
  missing: string;
  /** Workload now and if accepted. */
  before: LoadView;
  after: LoadView;
}

export interface ContractCard {
  id: string;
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
  /** Shipments the client still allows to put it right (when warned). */
  graceLeft: number;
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
  load: LoadView;
  offers: OfferCard[];
  active: ContractCard[];
  past: PastCard[];
  /** Daily value of the running contracts. */
  dailyTotal: string;
}

const productNames = (skus: string[]) => skus.map((k) => product(k).name);

function remaining(simDelta: number): string {
  const m = Math.max(0, gameMinutes(simDelta));
  if (m >= 48 * 60) return `${Math.floor(m / 1440)} d ${Math.round((m % 1440) / 60)} h`;
  return fmtDuration(m);
}

export function offerCard(s: GameState, o: ContractOffer, before: Workload): OfferCard {
  const lines = termsLines(o.terms);
  const renewalOf = o.renewalOf ? s.contracts.active[o.renewalOf] : undefined;
  // a renewal replaces the running terms rather than adding to them
  const after = renewalOf ? workloadReplacing(s, renewalOf, o.terms) : workload(s, o.terms);
  return {
    id: o.id,
    client: o.client,
    category: o.category,
    badge: o.renewalOf ? 'Renewal' : tierDef(o.tier).label,
    renewal: !!o.renewalOf,
    products: productNames(o.skus),
    flows: flowsText(o.terms),
    ...lines,
    term: `${o.terms.termDays} days`,
    expiresIn: remaining(o.expiresAt - s.time),
    expiring: gameMinutes(o.expiresAt - s.time) < 60,
    missing: missingFor(s, o.skus),
    before: loadView(before),
    after: loadView(after),
  };
}

/** Workload with one contract's terms swapped for new ones (a renewal). */
function workloadReplacing(s: GameState, c: Contract, terms: ContractTerms): Workload {
  const old = c.terms;
  c.terms = terms;
  try {
    return workload(s);
  } finally {
    c.terms = old;
  }
}

export function contractCard(s: GameState, c: Contract): ContractCard {
  const share = onTimeShare(c);
  const recentOnTime = c.record.filter(Boolean).length;
  const judged = c.record.length;
  const warned = c.warnedAt >= 0;
  const tone: Tone = warned ? 'bad' : judged >= 4 && share < c.terms.sla ? 'warn' : 'good';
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
    graceLeft: warned ? Math.max(0, 8 - c.sinceWarning) : 0,
    tone,
    shipments: c.shipments,
    revenue: fmtMoney(c.revenue),
    penalties: fmtMoney(c.penalties),
    endsIn: remaining(c.endsAt - s.time),
    renewalOffered: s.contracts.offers.some((o) => o.renewalOf === c.id),
    cancelFee: fmtMoney(cancelFee(c)),
  };
}

const OUTCOME: Record<Exclude<Contract['status'], 'active'>, { text: string; tone: Tone }> = {
  ended: { text: 'Term ended', tone: 'neutral' },
  terminated: { text: 'Ended by the client (poor service)', tone: 'bad' },
  cancelled: { text: 'Cancelled by you', tone: 'warn' },
};

export function contractsView(s: GameState): ContractsView {
  const now = workload(s);
  const active = Object.values(s.contracts.active)
    .filter((c) => c.status === 'active')
    .sort((a, b) => Number(b.warnedAt >= 0) - Number(a.warnedAt >= 0) || a.signedAt - b.signedAt);
  const daily = active.reduce((a, c) => a + dailyValue(c.terms), 0);
  return {
    load: loadView(now),
    offers: [...s.contracts.offers].sort((a, b) => Number(!!b.renewalOf) - Number(!!a.renewalOf) || a.expiresAt - b.expiresAt).map((o) => offerCard(s, o, now)),
    active: active.map((c) => contractCard(s, c)),
    past: s.contracts.past.map((c) => {
      const o = c.status === 'active' ? OUTCOME.ended : OUTCOME[c.status];
      return { id: c.id, client: c.client, outcome: o.text, tone: o.tone };
    }),
    dailyTotal: fmtMoney(daily),
  };
}
