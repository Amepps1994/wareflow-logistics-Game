/**
 * ContractSystem — the site's clients. Offers arrive every few game hours
 * (more often, and better paid, with a good reputation); the player accepts
 * or declines them. Active contracts book their deliveries and orders through
 * the schedule system, are judged on their recent on-time record (a warning,
 * then termination if service stays poor), offer to renew near the end of a
 * term when they are happy, and can be cancelled for a fee. A client who has
 * gone collects the stock no remaining client orders.
 */
import type { Contract, ContractBook, ContractOffer, ContractTerms, GameState, Shipment, Truck } from '../../types/game';
import { CLIENTS, clientDef, type ClientDef } from '../../data/clients';
import { SUPPLIERS } from '../../data/carriers';
import { product } from '../../data/products';
import { FIRST_DELIVERY, FIRST_ORDER, OFFERS, PEAK_LOAD, RENEWAL, SLA, STANDARD, STARTERS, UNIT_STARTERS, WORKLOAD, CAPACITY, inboundPallets, loadMinutes, outboundPallets, payForReputation, tierDef, unloadMinutes } from '../config/contracts';
import { OFF_PEAK } from '../config/appointments';
import { officeEffects } from './officeEffects';
import { fitToSite, siteTier, siteTrucks } from '../config/warehouse';
import { COLLECTION, DAY_SIM_SECONDS } from '../config/balance';
import { XP_PER_PALLET } from '../config/levels';
import { effectiveFixtures, siteDef, type SiteId } from '../config/sites';
import type { SimContext } from '../simulation/context';
import { adjustReputation, computeInventory, notify, record, slotAccepts, slotFree, spend } from '../simulation/helpers';
import { chance, rand, randInt, weightedPick } from '../simulation/rng';
import { clamp } from '../../utils/math';
import { clockString, gameMinutes, plural, simSecondsFromGameMinutes } from '../../utils/format';
import { wanted } from './staffSystem';
import { bookingInterval, contractBooking, scheduleInbound, scheduleOutbound, spotBooking } from './scheduleSystem';
import { finishAtDock } from './dockSystem';
import { sendToExit, truckAtRest } from './truckSystem';
import { cancelTask } from './taskSystem';

const minutes = simSecondsFromGameMinutes;

export function emptyContracts(time = 0): ContractBook {
  return { active: {}, offers: [], past: [], nextOfferAt: time + minutes(OFFERS.firstAfter), seq: 100, offerSeq: 0 };
}

// ---------------------------------------------------------------------------
// Terms
// ---------------------------------------------------------------------------

/** Deliveries or orders a day as offers state them (the notice and the Contracts tab alike): whole, at least one. */
export function perDay(n: number): number {
  return Math.max(1, Math.round(n));
}

/** Mean pallets per delivery. */
export function meanPallets(t: ContractTerms): number {
  return inboundPallets(t);
}

/** Expected revenue per day at these terms (on time, before bonuses and penalties). */
export function dailyValue(t: ContractTerms): number {
  const express = 1 + t.expressShare * (STANDARD.expressPay - 1);
  // deliveries follow the orders once the client's stock is in (see COVER_HOURS)
  const outPallets = t.outPerDay * outboundPallets(t);
  const inPallets = Math.min(t.inPerDay * inboundPallets(t), outPallets);
  // off-peak deliveries agreed: a little less a pallet in (systems/offPeak)
  const rateIn = t.offPeak ? t.rateIn * (1 - OFF_PEAK.discount) : t.rateIn;
  return Math.round(inPallets * rateIn + outPallets * t.rateOut * express);
}

/** XP a day at these terms when every delivery and order is on time (the same pallets as dailyValue). */
export function dailyXp(t: ContractTerms): number {
  const outPallets = t.outPerDay * outboundPallets(t);
  const inPallets = Math.min(t.inPerDay * inboundPallets(t), outPallets);
  return Math.round((inPallets + outPallets) * XP_PER_PALLET.onTime);
}

/** Can this site store every product of the contract? */
export function canStore(s: GameState, skus: string[]): boolean {
  const cold = effectiveFixtures(s).coldRoom;
  return skus.every((k) => product(k).storage !== 'cold' || cold);
}

/** What a site lacks to take these products ('' when nothing). */
export function missingFor(s: GameState, skus: string[]): string {
  return canStore(s, skus) ? '' : 'Needs a cold room for frozen goods';
}

function buildTerms(s: GameState, tier: number, client: ClientDef | undefined, volume: number): ContractTerms {
  const def = tierDef(tier);
  const style = client?.style ?? 'steady';
  const perDay = rand(s, def.perDay[0], def.perDay[1]) * volume * (style === 'bulk' ? 0.8 : 1);
  // bulk clients send the biggest trucks the building takes, with fuller loads
  const fit = fitToSite(
    style === 'bulk' ? def.truckKinds.filter((k) => k !== 'van').concat(['semi']) : def.truckKinds,
    style === 'bulk' ? [def.pallets[0] + 1, def.pallets[1] + 2] : [...def.pallets],
    siteTrucks(s),
  );
  const pallets = fit.pallets;
  const kinds = fit.truckKinds;
  const pay = def.value * payForReputation(s.reputation) * rand(s, 0.95, 1.08);
  const express = style === 'express' ? Math.min(0.5, def.expressShare * 1.8) : style === 'bulk' ? def.expressShare * 0.5 : def.expressShare;
  return {
    inPerDay: round1(perDay * rand(s, 0.9, 1.05)),
    outPerDay: round1(perDay * rand(s, 0.95, 1.12)),
    pallets,
    truckKinds: kinds,
    expressShare: round2(express),
    unloadWindow: Math.round(STANDARD.unloadWindow * def.slack),
    loadWindow: Math.round(STANDARD.loadWindow * def.slack * (style === 'express' ? 0.92 : 1)),
    rateIn: Math.round(STANDARD.rateIn * pay * (style === 'bulk' ? 0.95 : 1)),
    rateOut: Math.round(STANDARD.rateOut * pay * (style === 'express' ? 1.06 : style === 'bulk' ? 0.95 : 1)),
    sla: def.sla,
    termDays: randInt(s, OFFERS.termDays[0], OFFERS.termDays[1]),
  };
}

const round1 = (x: number) => Math.round(x * 10) / 10;
const round2 = (x: number) => Math.round(x * 100) / 100;

// ---------------------------------------------------------------------------
// Starters and signing
// ---------------------------------------------------------------------------

function newContract(s: GameState, src: { client: string; category: string; skus: string[]; destinations: string[]; terms: ContractTerms }, starter: boolean): Contract {
  const book = s.contracts;
  const id = `CT-${++book.seq}`;
  const c: Contract = {
    id,
    client: src.client,
    category: src.category,
    skus: [...src.skus],
    destinations: [...src.destinations],
    terms: src.terms,
    status: 'active',
    signedAt: s.time,
    endsAt: s.time + src.terms.termDays * DAY_SIM_SECONDS,
    endedAt: -1,
    nextInAt: s.time + minutes(rand(s, FIRST_DELIVERY[0], FIRST_DELIVERY[1])),
    nextOutAt: s.time + minutes(rand(s, FIRST_ORDER[0], FIRST_ORDER[1])),
    record: [],
    shipments: 0,
    onTime: 0,
    revenue: 0,
    penalties: 0,
    warnedAt: -1,
    sinceWarning: 0,
    renewalOffered: false,
    starter,
  };
  book.active[id] = c;
  return c;
}

/**
 * The site's opening clients, already running: their first trucks are due within the hour. A new career's small
 * unit at Southfield opens with its own smaller clients, who send vans.
 */
export function signStarters(s: GameState, siteId: SiteId): Contract[] {
  const def = s.building && siteId === 'southfield' && s.building.size === 1 ? UNIT_STARTERS : STARTERS[siteId];
  const tier = tierDef(def.tier);
  const fit = fitToSite(tier.truckKinds, tier.pallets, siteTrucks(s));
  const out: Contract[] = [];
  def.clients.forEach((st, i) => {
    const client = clientDef(st.client);
    const terms: ContractTerms = {
      inPerDay: st.inPerDay,
      outPerDay: st.outPerDay,
      pallets: fit.pallets,
      truckKinds: fit.truckKinds,
      expressShare: tier.expressShare,
      unloadWindow: Math.round(STANDARD.unloadWindow * tier.slack),
      loadWindow: Math.round(STANDARD.loadWindow * tier.slack),
      rateIn: Math.round(STANDARD.rateIn * tier.value),
      rateOut: Math.round(STANDARD.rateOut * tier.value),
      sla: tier.sla,
      termDays: def.termDays,
    };
    const c = newContract(s, { client: st.client, category: client?.category ?? 'General', skus: st.skus, destinations: client?.destinations ?? [], terms }, true);
    c.nextInAt = s.time + starterStagger(i).in;
    c.nextOutAt = s.time + starterStagger(i).out;
    out.push(c);
  });
  return out;
}

/** The opening flows are staggered so the first hour is not one burst: sim seconds until the i-th client's first booking of each kind. */
function starterStagger(i: number): { in: number; out: number } {
  return { in: minutes(16 + i * 9), out: minutes(22 + i * 11) };
}

/**
 * The guided shift has ended: the opening clients' flows start as they would at a fresh site, never sooner than
 * already due. Straight after a skip the opening trucks still keep the yard busy. After a finished shift the yard is
 * empty, so, as at a newly opened site, a first delivery is already on its way and a first order is booked with the
 * usual time to pick it before its truck arrives; those two flows then run at their usual pace. (Every client's
 * first delivery and order at once, the order's truck due within minutes, jammed the docks within the hour.)
 */
export function restartStarterFlows(ctx: SimContext): void {
  const { s } = ctx;
  const yardEmpty = Object.values(s.trucks).every((t) => t.status === 'leaving' || t.status === 'inTransit' || t.status === 'completed');
  const active = Object.values(s.contracts.active).filter((c) => c.status === 'active');
  active.forEach((c, i) => {
    c.nextInAt = Math.max(c.nextInAt, s.time + starterStagger(i).in);
    c.nextOutAt = Math.max(c.nextOutAt, s.time + starterStagger(i).out);
  });
  const first = active[0];
  if (!yardEmpty || !first) return;
  const second = active[1] ?? first;
  scheduleInbound(ctx, { booking: contractBooking(first), etaMinutes: 2 });
  scheduleOutbound(ctx, { booking: contractBooking(second) });
  first.nextInAt = Math.max(first.nextInAt, s.time + bookingInterval(s, first.terms.inPerDay));
  second.nextOutAt = Math.max(second.nextOutAt, s.time + bookingInterval(s, second.terms.outPerDay));
}

/** Bill shipments booked outside the contract flows (the opening scenario) to the client whose products they carry. */
export function adoptShipments(s: GameState): void {
  const active = Object.values(s.contracts.active).filter((c) => c.status === 'active');
  for (const sh of Object.values(s.shipments)) {
    if (sh.contractId || sh.status === 'delivered' || sh.status === 'cancelled') continue;
    let best: Contract | null = null;
    let bestPallets = 0;
    for (const c of active) {
      const n = sh.lines.reduce((a, l) => a + (c.skus.includes(l.sku) ? l.pallets : 0), 0);
      if (n > bestPallets) {
        best = c;
        bestPallets = n;
      }
    }
    if (best) sh.contractId = best.id;
  }
}

/** Products the site handles: every active contract's (that it can store). */
export function contractSkus(s: GameState): string[] {
  const set = new Set<string>();
  for (const c of Object.values(s.contracts.active)) if (c.status === 'active') for (const k of c.skus) set.add(k);
  return [...set].filter((k) => canStore(s, [k]));
}

// ---------------------------------------------------------------------------
// Offers
// ---------------------------------------------------------------------------

/** Reputation shortens the wait between offers (0.7× at 100, 1.6× near 0), and so do account managers in the office. */
export function offerPace(s: GameState): number {
  return clamp(1.45 - s.reputation / 125, 0.7, 1.6) * officeEffects(s).offerPace;
}

/** Shipments an unhappy client allows after its warning before it walks away: the agreed grace, and more with account managers. */
export function graceFor(s: GameState): number {
  return SLA.grace + officeEffects(s).grace;
}

/** A new offer for this site at the network level, or null when no client fits. */
export function makeOffer(s: GameState): ContractOffer | null {
  const level = s.progress.level;
  const site = siteDef(s.siteId);
  const taken = new Set([...Object.values(s.contracts.active).filter((c) => c.status === 'active').map((c) => c.client), ...s.contracts.offers.map((o) => o.client)]);
  const pool = CLIENTS.filter((c) => c.minLevel <= level && !taken.has(c.name) && c.skus.some((k) => product(k).unlockLevel <= level));
  if (!pool.length) return null;
  // the site's specialities come up more often
  const weight = (c: ClientDef) => c.skus.reduce((a, k) => a + (site.demand[k] ?? 1), 0) / c.skus.length + (c.minLevel === level ? 0.6 : 0);
  const client = weightedPick(s, pool, weight);
  // mostly the top tier on offer (as big as the building takes), sometimes a smaller one
  const top = siteTier(s, level);
  const tier = Math.max(1, top - (chance(s, 0.35) ? 1 : 0) - (chance(s, 0.12) ? 1 : 0));
  const skus = client.skus.filter((k) => product(k).unlockLevel <= level);
  const book = s.contracts;
  return {
    id: `OF-${++book.offerSeq}`,
    client: client.name,
    category: client.category,
    skus,
    destinations: client.destinations,
    terms: buildTerms(s, tier, client, 1),
    tier,
    expiresAt: s.time + minutes(rand(s, OFFERS.expires[0], OFFERS.expires[1])),
    renewalOf: null,
  };
}

function renewalOffer(s: GameState, c: Contract): ContractOffer {
  const t = c.terms;
  return {
    id: `OF-${++s.contracts.offerSeq}`,
    client: c.client,
    category: c.category,
    skus: c.skus,
    destinations: c.destinations,
    terms: {
      ...t,
      inPerDay: round1(t.inPerDay * RENEWAL.volume),
      outPerDay: round1(t.outPerDay * RENEWAL.volume),
      rateIn: Math.round(t.rateIn * RENEWAL.pay),
      rateOut: Math.round(t.rateOut * RENEWAL.pay),
    },
    tier: 0,
    expiresAt: c.endsAt,
    renewalOf: c.id,
  };
}

/** Accept an offer: a new contract starts (or a renewal extends one). */
export function acceptOffer(ctx: SimContext, offerId: string): { ok: boolean; message: string; contract?: Contract } {
  const { s } = ctx;
  const book = s.contracts;
  const i = book.offers.findIndex((o) => o.id === offerId);
  const offer = book.offers[i];
  if (!offer) return { ok: false, message: 'That offer is no longer open.' };
  const missing = missingFor(s, offer.skus);
  if (missing) return { ok: false, message: `${missing}.` };
  book.offers.splice(i, 1);
  if (offer.renewalOf) {
    const c = book.active[offer.renewalOf];
    if (!c || c.status !== 'active') return { ok: false, message: 'That contract has already ended.' };
    c.terms = offer.terms;
    c.endsAt += offer.terms.termDays * DAY_SIM_SECONDS;
    c.renewalOffered = false;
    record(ctx, 'success', `${c.client} renewed`, `${offer.terms.termDays} more days at the new terms.`);
    ctx.fx.push({ type: 'sound', id: 'cash' });
    return { ok: true, message: `Renewed ${c.client} for ${offer.terms.termDays} days.`, contract: c };
  }
  const c = newContract(s, offer, false);
  refreshSkus(s);
  record(ctx, 'success', `Contract signed: ${c.client}`, `First delivery in about ${Math.round(gameMinutes(c.nextInAt - s.time))} min; orders start once their stock is in.`);
  ctx.fx.push({ type: 'sound', id: 'cash' });
  return { ok: true, message: `Signed ${c.client}: ${perDay(c.terms.inPerDay)} deliveries and ${perDay(c.terms.outPerDay)} orders a day.`, contract: c };
}

export function declineOffer(ctx: SimContext, offerId: string): { ok: boolean; message: string } {
  const book = ctx.s.contracts;
  const i = book.offers.findIndex((o) => o.id === offerId);
  const offer = book.offers[i];
  if (!offer) return { ok: false, message: 'That offer is no longer open.' };
  book.offers.splice(i, 1);
  if (offer.renewalOf) return { ok: true, message: `${offer.client}'s contract will end with its term.` };
  return { ok: true, message: `Declined ${offer.client}.` };
}

/** Cancel fee for a contract: half a day of its expected revenue, at least the minimum. */
export function cancelFee(c: Contract): number {
  return Math.max(SLA.cancelFeeMin, Math.round((dailyValue(c.terms) * SLA.cancelFeeDays) / 50) * 50);
}

export function cancelContract(ctx: SimContext, id: string): { ok: boolean; message: string } {
  const { s } = ctx;
  const c = s.contracts.active[id];
  if (!c || c.status !== 'active') return { ok: false, message: 'That contract is not running.' };
  const fee = cancelFee(c);
  spend(ctx, fee, `Cancelled ${c.client}`, 'fee');
  adjustReputation(s, SLA.cancelledRep, 'clients');
  endContract(ctx, c, 'cancelled');
  return { ok: true, message: `Cancelled ${c.client}: $${fee.toLocaleString('en-US')} fee. Booked trucks still come.` };
}

function endContract(ctx: SimContext, c: Contract, status: Exclude<Contract['status'], 'active'>): void {
  const { s } = ctx;
  const book = s.contracts;
  c.status = status;
  c.endedAt = s.time;
  delete book.active[c.id];
  book.past.unshift(c);
  if (book.past.length > 6) book.past.length = 6;
  book.offers = book.offers.filter((o) => o.renewalOf !== c.id);
  refreshSkus(s);
}

/** Keep the active product list in line with the contracts (new products start without a low-stock alarm). */
export function refreshSkus(s: GameState): void {
  const want = contractSkus(s);
  for (const sku of want) if (!s.activeSkus.includes(sku) && !s.lowStockAlerted.includes(sku)) s.lowStockAlerted.push(sku);
  s.activeSkus = want;
}

// ---------------------------------------------------------------------------
// Service level
// ---------------------------------------------------------------------------

export function onTimeShare(c: Contract): number {
  return c.record.length ? c.record.filter(Boolean).length / c.record.length : 1;
}

/**
 * Below the agreed service: more misses than the agreed share allows over the last SLA.window (8 of 10 allows 2),
 * so the count an offer states holds while the record is still filling up.
 */
export function belowService(c: Contract): boolean {
  return c.record.filter((x) => !x).length > SLA.window - Math.round(c.terms.sla * SLA.window);
}

/** Sim time an opening client starts judging the service (SLA.starterGrace after it was signed). */
export function judgedFrom(c: Contract): number {
  return c.signedAt + minutes(SLA.starterGrace);
}

/** An opening client still in its first hours, when no outcome counts towards its service level. */
export function inStarterGrace(s: GameState, c: Contract): boolean {
  return c.starter && s.time < judgedFrom(c);
}

/**
 * An opening client in its first term: poor service brings a warning and costs the renewal, but the client stays
 * to the end of the term. A renewal extends the same contract at the same term length, so the first term still
 * ends termDays after signing.
 */
export function inStarterTerm(s: GameState, c: Contract): boolean {
  return c.starter && s.time < c.signedAt + c.terms.termDays * DAY_SIM_SECONDS;
}

/** A shipment of a contract finished: judge the client's service level. */
export function recordContractOutcome(ctx: SimContext, sh: Shipment, onTime: boolean): void {
  const { s } = ctx;
  if (!sh.contractId) return;
  const c = s.contracts.active[sh.contractId] ?? s.contracts.past.find((k) => k.id === sh.contractId);
  if (!c) return;
  c.shipments++;
  if (onTime) c.onTime++;
  c.revenue += sh.revenueEarned;
  c.penalties += sh.penaltyCharged;
  if (c.status !== 'active') return;
  // an opening client gives the site time to settle in: nothing before then is judged
  if (inStarterGrace(s, c)) return;
  c.record.push(onTime);
  if (c.record.length > SLA.window) c.record.shift();
  if (c.record.length < SLA.minShipments) return;
  const pct = Math.round(onTimeShare(c) * 100);
  if (belowService(c)) {
    if (c.warnedAt < 0) {
      c.warnedAt = s.time;
      c.sinceWarning = 0;
      const then = inStarterTerm(s, c) ? 'They stay to the end of this term, but will not renew unless service improves.' : `Improve within ${graceFor(s)} shipments or they walk away.`;
      notify(
        ctx,
        'warning',
        `${c.client} is unhappy with the service`,
        `Only ${pct}% of their recent shipments were on time; the contract asks for ${Math.round(c.terms.sla * 100)}%. ${then}`,
        null,
        true,
        'contracts',
      );
      return;
    }
    // an opening client sees its first term out: the shipments it allows to put things right count from then
    if (inStarterTerm(s, c)) return;
    if (++c.sinceWarning >= graceFor(s)) {
      adjustReputation(s, SLA.terminatedRep, 'clients');
      notify(ctx, 'critical', `${c.client} ended the contract`, `Service stayed below ${Math.round(c.terms.sla * 100)}% on time. Reputation ${SLA.terminatedRep}.`, null, true, 'contracts');
      endContract(ctx, c, 'terminated');
    }
  } else if (c.warnedAt >= 0) {
    c.warnedAt = -1;
    c.sinceWarning = 0;
    notify(ctx, 'success', `${c.client} is satisfied again`, `${pct}% of their recent shipments on time.`, null, false);
  }
}

// ---------------------------------------------------------------------------
// The system
// ---------------------------------------------------------------------------

export function contractSystem(ctx: SimContext): void {
  const { s } = ctx;
  if (s.tick % 30 !== 7) return;
  const book = s.contracts;
  // offers expire; new ones arrive while there is room
  const expired = book.offers.filter((o) => s.time >= o.expiresAt && !o.renewalOf);
  if (expired.length) book.offers = book.offers.filter((o) => !expired.includes(o));
  if (s.tutorial.active) return;
  const open = book.offers.filter((o) => !o.renewalOf).length;
  if (s.time >= book.nextOfferAt) {
    book.nextOfferAt = s.time + minutes(rand(s, OFFERS.every[0], OFFERS.every[1]) * offerPace(s));
    if (open < OFFERS.maxOpen) {
      const offer = makeOffer(s);
      if (offer) {
        book.offers.push(offer);
        notify(ctx, 'info', `Contract offer: ${offer.client}`, `${perDay(offer.terms.inPerDay)} deliveries and ${perDay(offer.terms.outPerDay)} orders a day, about $${dailyValue(offer.terms).toLocaleString('en-US')} a day.`, null, true, 'contracts');
      }
    }
  }
  // terms: renewals for happy clients, then the end of the term
  for (const c of Object.values(book.active)) {
    if (c.status !== 'active') continue;
    if (!c.renewalOffered && s.time >= c.endsAt - minutes(RENEWAL.lead)) {
      c.renewalOffered = true;
      if (c.warnedAt < 0 && !belowService(c)) {
        book.offers.push(renewalOffer(s, c));
        notify(ctx, 'info', `${c.client} would like to renew`, `Their contract ends in ${Math.round(RENEWAL.lead / 60)} h.`, null, true, 'contracts');
      }
    }
    if (s.time >= c.endsAt) {
      notify(ctx, 'info', `${c.client}'s contract has ended`, 'No more trucks will be booked for them.', null, false, 'contracts');
      endContract(ctx, c, 'ended');
    }
  }
  collectLeftovers(ctx);
}

// ---------------------------------------------------------------------------
// Stock left by clients who have gone
// ---------------------------------------------------------------------------

/** A collection still to be loaded here: booked, being picked or at a door, not yet on the road. */
export function collecting(sh: Shipment): boolean {
  return sh.collection && sh.status !== 'inTransit' && sh.status !== 'delivered' && sh.status !== 'cancelled';
}

/**
 * Stock nobody orders any more (its client has gone and no client left stocks the product) goes back to the
 * client who owned it, a truckload at a time (to its supplier when no client on the books had it). Once that
 * contract has been over for COLLECTION.afterMinutes, none of the product is still on its way into racks with
 * room for it and no order still waits for some, a collection is booked for what stands free in the racks: the
 * product with the most first, a few at a time, their trucks spaced out. A product under contract again keeps its
 * stock, so a collection not yet loading is called off.
 */
function collectLeftovers(ctx: SimContext): void {
  const { s, L } = ctx;
  const book = s.contracts;
  const under = new Set(contractSkus(s));
  const open: Shipment[] = [];
  for (const sh of Object.values(s.shipments)) {
    // one called off while its truck was driving: the truck goes once it stops
    if (sh.collection && sh.status === 'cancelled' && sh.truckId && s.trucks[sh.truckId]) sendOffEmpty(ctx, s.trucks[sh.truckId]!);
    if (!collecting(sh)) continue;
    if (sh.lines.some((l) => under.has(l.sku)) && callOffCollection(ctx, sh)) continue;
    open.push(sh);
  }
  if (open.length >= COLLECTION.maxOpen) return;
  // what an order could take: in a rack, on no order, not being moved
  const free = new Map<string, number>();
  for (const p of Object.values(s.pallets)) {
    if (under.has(p.sku) || p.shipmentId || p.taskId || p.loc.kind !== 'slot' || L.slots[p.loc.slotId]?.kind !== 'rack') continue;
    free.set(p.sku, (free.get(p.sku) ?? 0) + 1);
  }
  if (!free.size) return;
  const waiting = new Set(open.flatMap((sh) => sh.lines.map((l) => l.sku)));
  // the client's last orders still short of the product take what comes in
  for (const sh of Object.values(s.shipments)) {
    if (sh.type !== 'outbound' || sh.short <= 0 || sh.status === 'delivered' || sh.status === 'cancelled') continue;
    for (const l of sh.lines) if (sh.palletIds.filter((id) => s.pallets[id]?.sku === l.sku).length < l.pallets) waiting.add(l.sku);
  }
  // and its last deliveries come in first, so one truck takes the lot: unless no rack has room for them (in racks
  // full of the client's stock, or a full cold room, they could only go in once the collection has made room)
  const inv = computeInventory(s, L);
  const room = (sku: string) => L.rackSlotIds.some((id) => slotFree(s, id) && slotAccepts(L.slots[id]!, sku));
  const owner = (sku: string) => book.past.find((c) => c.skus.includes(sku));
  const next = [...free]
    .filter(([sku]) => {
      if (waiting.has(sku) || ((inv[sku]?.incoming ?? 0) > 0 && room(sku))) return false;
      const c = owner(sku);
      return !c || s.time - c.endedAt >= minutes(COLLECTION.afterMinutes);
    })
    .sort((a, b) => b[1] - a[1] || a[0].localeCompare(b[0]))[0];
  if (!next) return;
  const [sku, pallets] = next;
  const c = owner(sku);
  // spaced out behind a collection already on its way
  const after = open.reduce((t, sh) => Math.max(t, sh.eta), s.time);
  // the owner's trucks and places, at the handling fee; stock whose contract has dropped off the books (or from a
  // save before contracts) has no client to name, so it goes back to its supplier on spot terms
  const booking = c ? contractBooking(c) : { ...spotBooking(s), client: SUPPLIERS[product(sku).category]?.[0] ?? 'Generic Supply' };
  const id = scheduleOutbound(ctx, {
    booking: { ...booking, rateOut: COLLECTION.feePerPallet, expressShare: 0 },
    sku,
    pallets,
    priority: 'standard',
    etaMinutes: open.length ? gameMinutes(after - s.time) + COLLECTION.stagger : undefined,
    allowanceMinutes: COLLECTION.windowMinutes,
    collection: true,
  });
  const sh = id ? s.shipments[id] : undefined;
  if (!sh) return;
  const who = c ? `${sh.customer} takes it away and pays` : `it goes back to its supplier, ${sh.customer}, which pays`;
  notify(
    ctx,
    'info',
    `Collection booked: ${plural(sh.totalPallets, 'pallet')} of ${product(sku).name}`,
    `No client here orders it any more, so ${who} $${COLLECTION.feePerPallet} a pallet for the handling. Truck due ${clockString(sh.eta)}.`,
    { kind: 'shipment', id: sh.id },
    false,
  );
}

/**
 * The product is under contract again, so its stock stays: a collection that has not started loading is called
 * off. A truck not yet on the road never comes, one in the yard or at a door leaves empty, one still driving
 * leaves empty once it stops, and what was picked for it goes back into the racks. One already loading leaves
 * with what it has (false).
 */
function callOffCollection(ctx: SimContext, sh: Shipment): boolean {
  const { s } = ctx;
  if (sh.loaded > 0 || Object.values(s.tasks).some((k) => k.shipmentId === sh.id && k.status === 'active' && k.to.kind === 'truck')) return false;
  const t = sh.truckId ? s.trucks[sh.truckId] : undefined;
  if (t && !t.spawned) delete s.trucks[t.id];
  sh.status = 'cancelled';
  for (const pid of sh.palletIds) {
    const p = s.pallets[pid];
    if (p && p.shipmentId === sh.id && p.loc.kind !== 'truck') p.shipmentId = null;
  }
  // so a truck that reaches its door before it is sent off is given none of them to load
  sh.palletIds = sh.palletIds.filter((pid) => s.pallets[pid]?.loc.kind === 'truck');
  for (const k of Object.values(s.tasks)) if (k.shipmentId === sh.id && k.status === 'pending') cancelTask(s, k);
  if (t?.spawned) sendOffEmpty(ctx, t);
  const names = sh.lines.map((l) => product(l.sku).name).join(' and ');
  record(ctx, 'info', `Collection ${sh.id} called off`, `A client here orders ${names} again, so the stock stays.`, { kind: 'shipment', id: sh.id });
  return true;
}

/** A called-off collection's truck leaves empty from the gate, staging or its door (nothing yet while it drives). */
function sendOffEmpty(ctx: SimContext, t: Truck): void {
  const rest = truckAtRest(t);
  if (rest === 'dock') finishAtDock(ctx, t);
  else if (rest) sendToExit(ctx, t);
}

// ---------------------------------------------------------------------------
// Workload estimate
// ---------------------------------------------------------------------------

export interface Workload {
  /** Share of forklift capacity the contracts need on an average day (1 = flat out). */
  forklifts: number;
  /** Share of dock time they need. */
  docks: number;
  /** The doors each kind of truck may use: the deliveries' share of theirs, and the orders' of theirs (0 with none of that traffic). */
  docksIn: number;
  docksOut: number;
  /** A hub's sorters, who push every cage from the chute bank to a holding row: the share of what the thinnest shift's crew can do (0 elsewhere). */
  sorters: number;
  /** The tightest of them. */
  overall: number;
  /** The same in the rush hours, which bring about 40% more trucks than the day's average. */
  peakForklifts: number;
  peakDocks: number;
  peak: number;
  movesPerHour: number;
  capacityPerHour: number;
}

/** Forklifts crewed in the rush hours: the thinner of the day and evening rosters (every forklift when every one is crewed). */
function workingFleet(s: GameState): number {
  const all = Object.keys(s.forklifts).length;
  if (s.staffing.roster.autoCrew) return all;
  return Math.max(1, Math.min(all, wanted(s, 'day', 'operator'), wanted(s, 'evening', 'operator')));
}

/** How busy the site's contracts keep it (plus `extra` terms being considered). */
export function workload(s: GameState, extra?: ContractTerms | null): Workload {
  const terms = Object.values(s.contracts.active)
    .filter((c) => c.status === 'active')
    .map((c) => c.terms);
  if (extra) terms.push(extra);
  let moves = 0;
  // With a sorting area a delivery a forklift unloads goes into a sort lane and is put away from there: two trips a
  // pallet. One that rides a conveyor takes only the put-away, and its truck turns round in a fraction of the time.
  // Deliveries go to the conveyor docks and to docks open to both, in proportion.
  const docksNow = Object.values(s.docks);
  const belts = docksNow.filter((d) => d.conveyor === 'fitted').length;
  const both = docksNow.filter((d) => !d.conveyor && d.mode === 'any').length;
  const conveyed = belts ? belts / (belts + both) : 0;
  const forkliftIn = effectiveFixtures(s).sortingArea ? WORKLOAD.sortedInboundMoves : 1;
  // at the hub the sorters push every cage from the chute bank to a holding row: no forklift move until the pick
  const inboundMoves = s.building?.hub ? 0 : conveyed + (1 - conveyed) * forkliftIn;
  const inPerPallet = conveyed * WORKLOAD.conveyorPerPallet + (1 - conveyed) * WORKLOAD.dockPerPallet;
  let inMinutes = 0;
  let outMinutes = 0;
  for (const t of terms) {
    const pOut = outboundPallets(t);
    // in steady state deliveries carry what the orders take (smaller loads, same number of trucks)
    const pIn = Math.min(inboundPallets(t), (t.outPerDay * pOut) / Math.max(0.1, t.inPerDay));
    moves += (t.inPerDay * pIn * inboundMoves + t.outPerDay * pOut * WORKLOAD.outboundMoves) / 24;
    inMinutes += t.inPerDay * unloadMinutes(!!s.building?.hub, pIn, inPerPallet);
    outMinutes += t.outPerDay * loadMinutes(!!s.building?.hub, pOut);
  }
  const dockMinutes = inMinutes + outMinutes;
  const n = workingFleet(s);
  const speed = (1 + 0.04 * (s.upgrades.forkliftSpeed ?? 0)) * ((s.upgrades.automatedSorting ?? 0) > 0 ? 1.05 : 1);
  const capacity = WORKLOAD.movesPerHour * Math.pow(n, WORKLOAD.fleetExponent) * speed;
  const fixtures = effectiveFixtures(s);
  const docks = fixtures.docks + (fixtures.inDocks ?? 0);
  const forklifts = capacity > 0 ? moves / capacity : 1;
  // the doors as a whole, and each kind of truck at the doors it may use (separate inbound and outbound docks: the
  // fewer outbound doors there are, the sooner the orders queue for them)
  const day = 24 * 60 * WORKLOAD.dockUsable;
  const takesIn = docksNow.filter((d) => d.conveyor === 'fitted' || (!d.conveyor && d.mode !== 'outbound')).length;
  const takesOut = docksNow.filter((d) => !d.conveyor && d.mode !== 'inbound').length;
  const docksIn = inMinutes ? inMinutes / (Math.max(1, takesIn) * day) : 0;
  const docksOut = outMinutes ? outMinutes / (Math.max(1, takesOut) * day) : 0;
  const dockShare = Math.max(dockMinutes / (docks * day), docksIn, docksOut);
  // a hub's sorters push every cage to a holding row as well as scan it: the thinnest shift's crew against the day's
  // deliveries (CAPACITY.hubSorterPerHour is the audit's pace), the limit a hub runs into first at its evening peaks
  let sorters = 0;
  if (s.building?.hub) {
    const crew = Math.max(1, Math.min(...Object.values(s.staffing.roster.counts).map((c) => c.sorter)));
    const cagesPerDay = terms.reduce((a, t) => a + t.inPerDay * Math.min(inboundPallets(t), (t.outPerDay * outboundPallets(t)) / Math.max(0.1, t.inPerDay)), 0);
    sorters = cagesPerDay / (crew * CAPACITY.hubSorterPerHour * 24 * WORKLOAD.dockUsable);
  }
  const overall = Math.max(forklifts, dockShare, sorters);
  return {
    forklifts,
    docks: dockShare,
    docksIn,
    docksOut,
    sorters,
    overall,
    peakForklifts: forklifts * PEAK_LOAD,
    peakDocks: dockShare * PEAK_LOAD,
    peak: overall * PEAK_LOAD,
    movesPerHour: moves,
    capacityPerHour: capacity,
  };
}

/** For the tests and debug tools: pick an open offer (the first). */
export function firstOffer(s: GameState): ContractOffer | undefined {
  return s.contracts.offers[0];
}

/** Debug: put a fresh offer on the table now. */
export function forceOffer(ctx: SimContext): ContractOffer | null {
  const offer = makeOffer(ctx.s);
  if (offer) ctx.s.contracts.offers.push(offer);
  return offer;
}

