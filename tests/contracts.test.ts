/**
 * Client contracts: the opening clients, offers to accept or decline, bookings
 * from each contract, the service level (warning, then termination),
 * renewals, the end of a term, cancelling, storage requirements, the workload
 * estimate, saves, and the stock a client who has gone collects.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fillRacks, harness, quiet, type Harness } from './harness';
import type { Contract, ContractOffer, GameState, Shipment } from '../src/types/game';
import { COVER_HOURS, COVER_SKIP, RENEWAL, SLA, STANDARD, TIERS, tierDef } from '../src/game/config/contracts';
import { contractBooking, loadAllowance, scheduleInbound, scheduleOutbound, spotBooking } from '../src/game/systems/scheduleSystem';
import { COLLECTION, CREDIT_LIMIT, DAY_SIM_SECONDS, ECONOMY, SAVE, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { gameMinutes } from '../src/utils/format';
import { cancelFee, dailyXp, makeOffer, onTimeShare, recordContractOutcome, signStarters, workload } from '../src/game/systems/contractSystem';
import { inboundPallets, outboundPallets } from '../src/game/config/contracts';
import { XP_PER_PALLET } from '../src/game/config/levels';
import { fmtInt } from '../src/utils/format';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { contractsView, remaining } from '../src/game/ui-model/contracts';
import { bottlenecks, inventoryRows } from '../src/game/ui-model/views';
import { deliverOutbound } from '../src/game/systems/shipmentSystem';
import { createPallet } from '../src/game/entities/factories';
import { computeInventory } from '../src/game/simulation/helpers';

const min = (m: number) => m * SIM_SECONDS_PER_GAME_MINUTE;

/** A finished shipment of contract `id` (only what the service judgement reads). */
const outcome = (id: string) => ({ contractId: id, revenueEarned: 100, penaltyCharged: 0 }) as Shipment;

/** An opening client past its first hours, so every outcome counts towards its service level. */
const judging = (c: Contract) => {
  c.signedAt -= min(SLA.starterGrace);
  return c;
};

/** A client the player signs now: judged from its first shipment, and free to walk away. */
const signClient = (h: Harness) => {
  assert.ok(h.cmd.debug.contractOffer().ok);
  const offer = h.s.contracts.offers.at(-1)!;
  assert.ok(h.cmd.acceptOffer(offer.id).ok);
  return Object.values(h.s.contracts.active).find((k) => k.client === offer.client)!;
};

test('a new game starts with Southfield’s two clients, their products and the opening trucks billed to them', () => {
  const h = harness();
  const active = Object.values(h.s.contracts.active);
  assert.deepEqual(
    active.map((c) => c.client).sort(),
    ['Metro Builders', 'Northgate Retail'],
  );
  assert.ok(active.every((c) => c.starter && c.status === 'active'));
  for (const c of active) for (const k of c.skus) assert.ok(h.s.activeSkus.includes(k), k);
  const opening = Object.values(h.s.shipments).filter((sh) => sh.status !== 'delivered');
  assert.ok(opening.length >= 3);
  assert.ok(opening.every((sh) => sh.contractId && h.s.contracts.active[sh.contractId]), 'every open shipment belongs to a client');
  assert.equal(h.s.contracts.offers.length, 0, 'no offers on the first minute');
});

test('each client books its own deliveries and orders', () => {
  const h = harness();
  const before = new Set(Object.keys(h.s.shipments));
  h.run(min(150), () => false);
  const fresh = Object.values(h.s.shipments).filter((sh) => !before.has(sh.id));
  for (const c of Object.values(h.s.contracts.active)) {
    const mine = fresh.filter((sh) => sh.contractId === c.id);
    assert.ok(mine.some((sh) => sh.type === 'inbound'), `${c.client} sent a delivery`);
    assert.ok(mine.some((sh) => sh.type === 'outbound'), `${c.client} placed an order`);
    for (const sh of mine) assert.ok(sh.lines.every((l) => c.skus.includes(l.sku)), `${c.client} only ships its own products`);
  }
});

test('an offer arrives after a while; accepting it signs the client, declining drops it', () => {
  const h = harness();
  assert.ok(
    h.run(min(400), () => h.s.contracts.offers.length > 0),
    'an offer came in',
  );
  const offer = h.s.contracts.offers[0]!;
  const notice = h.s.notifications.find((n) => n.title === `Contract offer: ${offer.client}`)!;
  // the notice gives the whole numbers a day the card does, not the terms' fractions (5.8 deliveries)
  const card = contractsView(h.s).offers.find((o) => o.id === offer.id)!;
  const flows = card.flows.replace(' + ', ' and ');
  assert.ok(!Number.isInteger(offer.terms.inPerDay) || !Number.isInteger(offer.terms.outPerDay), 'the terms have fractions to round');
  assert.ok(notice.body.startsWith(`${flows}, about `), `${notice.body} / ${card.flows}`);
  assert.equal(card.term, `term ${offer.terms.termDays} days`);
  // and what it is worth towards the next level: every pallet in and out on time (deliveries follow the orders)
  const t = offer.terms;
  const out = t.outPerDay * outboundPallets(t);
  assert.equal(dailyXp(t), Math.round((Math.min(t.inPerDay * inboundPallets(t), out) + out) * XP_PER_PALLET.onTime));
  assert.equal(card.xp, `≈${fmtInt(Math.round(dailyXp(t) / 10) * 10)} XP a day on time`);
  const w0 = workload(h.s);
  const r = h.cmd.acceptOffer(offer.id);
  assert.ok(r.ok, r.message);
  assert.equal(r.message, `Signed ${offer.client}: ${flows}.`);
  const c = Object.values(h.s.contracts.active).find((k) => k.client === offer.client)!;
  assert.ok(c && !c.starter);
  assert.deepEqual(c.terms, offer.terms);
  assert.equal(h.s.contracts.offers.includes(offer), false);
  for (const k of c.skus) assert.ok(h.s.activeSkus.includes(k));
  assert.ok(workload(h.s).forklifts > w0.forklifts, 'the new client adds work');
  assert.ok(c.nextInAt - h.s.time < min(30), 'its first delivery comes soon');
  assert.ok(c.nextOutAt > c.nextInAt, 'orders start after the stock arrives');
  // a second offer, declined
  assert.ok(h.cmd.debug.contractOffer().ok);
  const second = h.s.contracts.offers[h.s.contracts.offers.length - 1]!;
  assert.ok(h.cmd.declineOffer(second.id).ok);
  assert.equal(h.s.contracts.offers.some((o) => o.id === second.id), false);
  assert.equal(h.cmd.acceptOffer(second.id).ok, false, 'a declined offer is gone');
});

test('an offer nobody takes expires', () => {
  const h = harness();
  quiet(h.s);
  const offer = makeOffer(h.s)!;
  offer.expiresAt = h.s.time + 5;
  h.s.contracts.offers.push(offer);
  h.run(8);
  assert.equal(h.s.contracts.offers.length, 0);
});

test('poor service brings a warning, then the client walks away', () => {
  const h = harness();
  quiet(h.s);
  const c = signClient(h);
  const rep = h.s.reputation;
  for (let i = 0; i < SLA.minShipments; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.ok(c.warnedAt >= 0, 'warned');
  assert.ok(h.s.notifications.some((n) => n.title === `${c.client} is unhappy with the service`));
  for (let i = 0; i < SLA.grace; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.equal(c.status, 'terminated');
  assert.equal(h.s.contracts.active[c.id], undefined);
  assert.equal(h.s.contracts.past[0], c);
  assert.equal(h.s.reputation, Math.max(0, rep + SLA.terminatedRep));
  assert.ok(h.s.notifications.some((n) => n.title === `${c.client} ended the contract`));
});

test('good service after a warning clears it', () => {
  const h = harness();
  quiet(h.s);
  const c = judging(Object.values(h.s.contracts.active)[0]!);
  // five on time, then three late: below the target once judged
  for (const ok of [true, true, true, true, true, false, false, false]) recordContractOutcome(h.ctx(), outcome(c.id), ok);
  assert.ok(c.warnedAt >= 0, 'warned');
  // back on track within the grace period
  for (let i = 0; i < SLA.grace; i++) recordContractOutcome(h.ctx(), outcome(c.id), true);
  assert.equal(c.warnedAt, -1);
  assert.equal(c.status, 'active');
  assert.ok(onTimeShare(c) >= c.terms.sla);
});

test('an opening client judges nothing in its first twelve hours; a client you sign judges from the first shipment', () => {
  const h = harness();
  quiet(h.s);
  const c = Object.values(h.s.contracts.active)[0]!;
  assert.ok(c.starter);
  assert.ok(h.cmd.debug.contractOffer().ok);
  const offer = h.s.contracts.offers.at(-1)!;
  assert.ok(h.cmd.acceptOffer(offer.id).ok);
  const signed = Object.values(h.s.contracts.active).find((k) => k.client === offer.client)!;
  // a bad first half-day: every shipment late
  for (let i = 0; i < SLA.minShipments + SLA.grace; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.equal(c.status, 'active');
  assert.equal(c.warnedAt, -1, 'the opening client is not warned in its first hours');
  assert.deepEqual(c.record, [], 'nothing judged yet');
  assert.equal(c.shipments, SLA.minShipments + SLA.grace, 'the shipments still count in its totals');
  for (let i = 0; i < SLA.minShipments; i++) recordContractOutcome(h.ctx(), outcome(signed.id), false);
  assert.ok(signed.warnedAt >= 0, 'the client signed at the same moment is');
  let card = contractsView(h.s).active.find((k) => k.id === c.id)!;
  assert.equal(card.status, 'Settling in');
  assert.equal(card.tone, 'neutral', 'nothing judged: not on target either');
  assert.equal(card.judgedFrom, '20:00', 'judged from twelve hours after the 08:00 start');
  // from then on every outcome counts
  h.s.time = c.signedAt + min(SLA.starterGrace);
  card = contractsView(h.s).active.find((k) => k.id === c.id)!;
  assert.deepEqual([card.status, card.tone], ['Not judged yet', 'neutral'], 'running since the morning, it is not new while its first judged shipment is to come');
  assert.equal(card.judgedFrom, null);
  recordContractOutcome(h.ctx(), outcome(c.id), true);
  card = contractsView(h.s).active.find((k) => k.id === c.id)!;
  assert.deepEqual([card.status, card.tone], ['On target', 'good'], 'on target from its first judged shipment');
  for (let i = 0; i < SLA.minShipments; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.ok(c.warnedAt >= 0, 'warned once its opening hours are over');
  card = contractsView(h.s).active.find((k) => k.id === c.id)!;
  assert.equal(card.judgedFrom, null);
  assert.equal(card.status, 'Unhappy');
});

test('a newly opened site’s clients get the same opening hours', () => {
  const h = harness();
  quiet(h.s);
  h.s.time += DAY_SIM_SECONDS;
  for (const c of signStarters(h.s, 'regional')) {
    for (let i = 0; i < SLA.minShipments; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
    assert.equal(c.warnedAt, -1, c.client);
  }
});

test('an opening client warns in its first term but stays to its end: poor service costs the renewal', () => {
  const h = harness();
  quiet(h.s);
  const c = judging(Object.values(h.s.contracts.active)[0]!);
  const rep = h.s.reputation;
  for (let i = 0; i < SLA.minShipments + 2 * SLA.grace; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.equal(c.status, 'active', 'it does not walk away in its first term');
  assert.ok(c.warnedAt >= 0, 'but it does warn');
  assert.equal(h.s.reputation, rep);
  const notice = h.s.notifications.find((n) => n.title === `${c.client} is unhappy with the service`)!;
  assert.match(notice.body, /They stay to the end of this term, but will not renew unless service improves\.$/);
  const card = contractsView(h.s).active.find((k) => k.id === c.id)!;
  assert.equal(card.staysTerm, true);
  // near the end of the term no renewal comes, and the contract simply ends
  c.endsAt = h.s.time + min(RENEWAL.lead) - 3;
  h.run(5);
  assert.ok(!h.s.contracts.offers.some((o) => o.renewalOf === c.id), 'no renewal for an unhappy client');
  c.endsAt = h.s.time + 1;
  h.run(2);
  assert.equal(c.status, 'ended');
});

test('an opening client renewed after its first term is judged like any other client', () => {
  const h = harness();
  quiet(h.s);
  const c = judging(Object.values(h.s.contracts.active)[0]!);
  // late all through its first term: warned, and the shipments it allows have not started counting
  for (let i = 0; i < SLA.minShipments + 2 * SLA.grace; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.equal(c.sinceWarning, 0);
  // renewed, and the first term is over: the usual grace, then it walks away
  c.endsAt += c.terms.termDays * DAY_SIM_SECONDS;
  h.s.time = c.signedAt + c.terms.termDays * DAY_SIM_SECONDS;
  for (let i = 0; i < SLA.grace - 1; i++) recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.equal(c.status, 'active', `${SLA.grace} more shipments to put it right`);
  recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.equal(c.status, 'terminated');
});

test('every tier asks for a whole number of its last shipments, and an offer says how many', () => {
  for (const t of TIERS) {
    const count = t.sla * SLA.window;
    assert.ok(Math.abs(count - Math.round(count)) < 1e-9, `tier ${t.tier}: ${t.sla} of ${SLA.window} is not a whole number of shipments`);
  }
  const h = harness();
  quiet(h.s);
  h.s.progress.level = 4;
  const offer = makeOffer(h.s)!;
  h.s.contracts.offers.push(offer);
  const card = contractsView(h.s).offers.find((o) => o.id === offer.id)!;
  const want = Math.round(offer.terms.sla * SLA.window);
  assert.equal(card.sla, `${Math.round(offer.terms.sla * 100)}% on time (${want} of the last ${SLA.window})`);
  // what the share says is what is judged: at the top tier, 8 of 10 on time keeps the client, 7 of 10 does not
  const c = judging(Object.values(h.s.contracts.active)[0]!);
  c.terms = { ...c.terms, sla: tierDef(4).sla };
  assert.equal(Math.round(c.terms.sla * SLA.window), 8);
  // two misses are allowed however few shipments have been judged so far, not only once there are ten
  for (const ok of [true, true, false, true, true, true, false, true, true, true]) {
    recordContractOutcome(h.ctx(), outcome(c.id), ok);
    assert.equal(c.warnedAt, -1, `8 of the last 10 on time is what a tier-4 client agreed (${c.record.filter((x) => !x).length} late of ${c.record.length})`);
  }
  recordContractOutcome(h.ctx(), outcome(c.id), false);
  assert.ok(c.warnedAt >= 0, '7 of the last 10 is not');
});

test('a happy client offers to renew near the end of the term; renewing extends it on better terms', () => {
  const h = harness();
  quiet(h.s);
  const c = Object.values(h.s.contracts.active)[0]!;
  const ends = h.s.time + min(RENEWAL.lead) - 3;
  c.endsAt = ends;
  h.run(5);
  const renewal = h.s.contracts.offers.find((o) => o.renewalOf === c.id)!;
  assert.ok(renewal, 'a renewal is on the table');
  assert.ok(renewal.terms.inPerDay > c.terms.inPerDay && renewal.terms.rateOut > c.terms.rateOut);
  assert.ok(h.cmd.acceptOffer(renewal.id).ok);
  assert.equal(c.endsAt, ends + renewal.terms.termDays * DAY_SIM_SECONDS);
  assert.deepEqual(c.terms, renewal.terms);
});

test('a contract ends with its term unless it is renewed, and its products leave the list', () => {
  const h = harness();
  quiet(h.s);
  const c = Object.values(h.s.contracts.active).find((k) => k.client === 'Metro Builders')!;
  c.renewalOffered = true;
  c.endsAt = h.s.time + 2;
  h.run(4);
  assert.equal(c.status, 'ended');
  assert.equal(h.s.contracts.active[c.id], undefined);
  assert.ok(!h.s.activeSkus.includes('HLM-Y'), 'helmets were only Metro Builders’');
});

test('cancelling a contract costs a fee and some reputation', () => {
  const h = harness();
  quiet(h.s);
  const c = Object.values(h.s.contracts.active)[0]!;
  const cash = h.s.economy.cash;
  const rep = h.s.reputation;
  const fee = cancelFee(c);
  assert.ok(fee >= SLA.cancelFeeMin);
  const r = h.cmd.cancelContract(c.id);
  assert.ok(r.ok, r.message);
  assert.equal(c.status, 'cancelled');
  assert.equal(h.s.economy.cash, cash - fee);
  assert.equal(h.s.reputation, rep + SLA.cancelledRep);
  assert.equal(h.cmd.cancelContract(c.id).ok, false);
});

test('cancelling is refused when its fee would pass the credit line', () => {
  const h = harness();
  quiet(h.s);
  const c = Object.values(h.s.contracts.active)[0]!;
  const cash = CREDIT_LIMIT + cancelFee(c) - 1;
  h.s.economy.cash = cash;
  const r = h.cmd.cancelContract(c.id);
  assert.equal(r.ok, false);
  assert.match(r.message, /^That would pass the \$15,000 credit line; \$[\d,]+ of credit is left\.$/);
  assert.equal(c.status, 'active', 'the contract runs on');
  assert.equal(h.s.economy.cash, cash, 'no fee was taken');
  h.s.economy.cash = cash + 1;
  assert.ok(h.cmd.cancelContract(c.id).ok, 'with exactly the fee left it goes through');
});

test('frozen-food clients need a cold room before they can be signed', () => {
  const h = harness();
  quiet(h.s);
  h.s.progress.level = 3;
  let found: ContractOffer | null = null;
  for (let i = 0; i < 60 && !found?.skus.includes('PEA-F'); i++) found = makeOffer(h.s);
  assert.ok(found?.skus.includes('PEA-F'), 'a frozen-food client made an offer');
  const offer = found!;
  h.s.contracts.offers.push(offer);
  const refused = h.cmd.acceptOffer(offer.id);
  assert.equal(refused.ok, false);
  assert.match(refused.message, /cold room/);
  h.s.economy.cash += 50000;
  assert.ok(h.cmd.purchaseUpgrade('coldRoom').ok);
  assert.ok(h.cmd.acceptOffer(offer.id).ok);
  assert.ok(h.s.activeSkus.includes('PEA-F'));
});

test('the workload estimate grows with the contracts and eases with another forklift', () => {
  const h = harness();
  quiet(h.s);
  const base = workload(h.s);
  assert.ok(base.forklifts > 0.3 && base.forklifts < 1, `opening forklift workload ${base.forklifts.toFixed(2)}`);
  assert.ok(base.docks > 0 && base.docks < 1);
  const extra = makeOffer(h.s)!.terms;
  assert.ok(workload(h.s, extra).forklifts > base.forklifts);
  h.s.economy.cash += 50000;
  h.cmd.purchaseUpgrade('buyForklift');
  assert.ok(workload(h.s).forklifts < base.forklifts);
});

test('the workload estimate counts the second trip every delivery takes once the site has a sorting area', () => {
  const h = harness();
  quiet(h.s);
  const before = workload(h.s);
  h.s.economy.cash += 100000;
  h.s.progress.level = 2;
  assert.ok(h.cmd.purchaseUpgrade('sortingArea').ok);
  const after = workload(h.s);
  // it used to read the same, so a site near its limit signed clients it could not clear the sort lanes for
  assert.ok(after.forklifts > before.forklifts * 1.2, `forklift load ${before.forklifts.toFixed(2)} → ${after.forklifts.toFixed(2)}`);
  assert.equal(after.docks, before.docks, 'the docks see the same trucks');
  assert.ok(after.movesPerHour > before.movesPerHour);
});

test('a supplier sends no more hazardous or frozen pallets than the cage or cold room has room for', () => {
  const h = harness({ seed: 3 });
  quiet(h.s);
  const s = h.s;
  const L = h.L();
  const cage = L.rackSlotIds.filter((id) => L.slots[id]!.zone === 'hazard');
  assert.equal(cage.length, 4, 'the set-up: a four-position hazard cage');
  const booking = { ...spotBooking(s), skus: ['SLV-H'], pallets: [6, 8] as [number, number] };
  const first = s.shipments[scheduleInbound(h.ctx(), { booking })!]!;
  assert.equal(first.totalPallets, 4, 'a load the cage can take (it used to send 6–8, and the rest stood in the lanes)');
  // the pallets on the way count: nothing more until they are in and some are ordered out
  assert.equal(scheduleInbound(h.ctx(), { booking }), null);
  // a load of two products still brings the other one
  const mixed = s.shipments[scheduleInbound(h.ctx(), { booking: { ...booking, skus: ['SLV-H', 'BX-M'] }, pallets: undefined })!];
  if (mixed) assert.ok(mixed.lines.every((l) => l.sku === 'BX-M'), 'only the boxes come');
  // a load asked for outright (a reorder, a rush order) is sent as asked
  assert.ok(scheduleInbound(h.ctx(), { booking, pallets: 2 }));
});

test('with crews set by hand, the rush-hour workload follows the day and evening rosters, not who is aboard now', () => {
  const h = harness();
  quiet(h.s);
  const auto = workload(h.s).forklifts;
  assert.ok(h.cmd.setAutoCrew(false).ok);
  assert.equal(workload(h.s).forklifts, auto, 'the same crews, the same estimate');
  // a driver off the forklift right now (a handover, a thin night) changes nothing
  for (const f of Object.values(h.s.forklifts)) if (f.driverId) h.s.staff[f.driverId]!.status = 'offsite';
  assert.equal(workload(h.s).forklifts, auto);
  assert.ok(h.cmd.setStaffCount('night', 'operator', 1).ok);
  assert.equal(workload(h.s).forklifts, auto);
  // a thinner evening crew does: the rush hours are day and evening work
  assert.ok(h.cmd.setStaffCount('evening', 'operator', 1).ok);
  assert.ok(workload(h.s).forklifts > auto);
});

test('a version 5 save gets its site’s opening clients; contracts and offers survive a save', () => {
  const h = harness();
  h.run(30);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  file.version = 5;
  delete file.state.contracts;
  for (const sh of Object.values<Record<string, unknown>>(file.state.shipments)) delete sh.contractId;
  file.state.scheduler.nextInboundAt = 100;
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.equal(res.state.schema, SAVE.version);
  assert.equal(Object.keys(res.state.contracts.active).length, 2);
  assert.equal('nextInboundAt' in res.state.scheduler, false, 'the old booking timers are gone');
  // a round trip keeps everything
  h.cmd.debug.contractOffer();
  const again = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))))!;
  assert.deepEqual(again.state.contracts, h.s.contracts);
});

test('a contract saved asking for a share between whole shipments asks for the count its share shows', () => {
  const h = harness();
  quiet(h.s);
  assert.ok(h.cmd.debug.contractOffer().ok);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  // from before the tiers changed: 82% and 85% over the last 10 asked for 9 of 10
  const [a, b] = Object.values<Contract>(file.state.contracts.active);
  a!.terms.sla = 0.82;
  b!.terms.sla = 0.85;
  file.state.contracts.offers[0].terms.sla = 0.82;
  const res = restoreSave(file)!;
  for (const c of Object.values(res.state.contracts.active)) assert.equal(c.terms.sla, 0.8, c.client);
  assert.equal(res.state.contracts.offers[0]!.terms.sla, 0.8);
  // a whole count is kept as it was
  const again = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(res.state, DEFAULT_SETTINGS))))!;
  assert.deepEqual(again.state.contracts, res.state.contracts);
});

test('a save from before the opening hours forgets what an opening client judged in them', () => {
  const h = harness();
  quiet(h.s);
  const [c, d] = Object.values(h.s.contracts.active) as [Contract, Contract];
  const signed = signClient(h);
  // as the previous version left it nine hours in: misses judged, a warning, three shipments since
  h.s.time = c.signedAt + min(540);
  judging(d);
  for (const k of [c, d, signed]) {
    k.record = [true, false, true, false, false, true, false, false, false, true];
    k.warnedAt = h.s.time - 600;
    k.sinceWarning = 3;
  }
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))))!;
  const book = res.state.contracts.active;
  assert.deepEqual(book[c.id]!.record, [], 'nothing before its opening hours were over counts');
  assert.equal(book[c.id]!.warnedAt, -1);
  assert.equal(book[c.id]!.sinceWarning, 0);
  assert.equal(contractsView(res.state).active.find((k) => k.id === c.id)!.status, 'Settling in');
  // a client already judging keeps its record
  for (const k of [d, signed]) {
    assert.deepEqual(book[k.id]!.record, k.record, k.client);
    assert.equal(book[k.id]!.warnedAt, k.warnedAt, k.client);
    assert.equal(book[k.id]!.sinceWarning, 3, k.client);
  }
});

test('the Contracts tab shows what an offer adds to the workload; unhappy clients and offers need attention', () => {
  const h = harness();
  quiet(h.s);
  const offer = makeOffer(h.s)!;
  h.s.contracts.offers.push(offer);
  const v = contractsView(h.s);
  assert.equal(v.active.length, 2);
  const card = v.offers[0]!;
  assert.equal(card.id, offer.id);
  const fl = card.capacity.rows.find((r) => r.id === 'forklifts')!;
  assert.ok(fl.after! > fl.pct!, `${fl.pct}% → ${fl.after}%`);
  assert.ok(card.impact.length > 0, 'a line on what it does to the limits');
  assert.match(card.flows, /^\d+ deliveries \+ \d+ orders a day$/);
  let items = bottlenecks(h.s);
  assert.ok(items.some((b) => b.id === 'offers' && b.contracts), 'an offer is waiting');
  const c = Object.values(h.s.contracts.active)[0]!;
  c.record = [true, false, false, true, false, false, true, false];
  c.warnedAt = h.s.time;
  c.sinceWarning = 3;
  items = bottlenecks(h.s);
  let unhappy = items.find((b) => b.id === `sla:${c.id}`)!;
  assert.ok(unhappy && unhappy.tone === 'bad' && unhappy.contracts);
  assert.match(unhappy.detail, /Put it right, or they will not renew\.$/, 'an opening client in its first term stays to its end');
  let cc = contractsView(h.s).active[0]!;
  assert.equal(cc.client, c.client, 'the unhappy client is listed first');
  assert.equal(cc.status, 'Unhappy');
  assert.equal(cc.staysTerm, true);
  // past its first term (renewed), it is a client like any other
  c.signedAt -= c.terms.termDays * DAY_SIM_SECONDS;
  unhappy = bottlenecks(h.s).find((b) => b.id === `sla:${c.id}`)!;
  assert.match(unhappy.detail, new RegExp(`${SLA.grace - 3} more shipments to put it right, or they leave`));
  cc = contractsView(h.s).active[0]!;
  assert.equal(cc.staysTerm, false);
  assert.equal(cc.graceLeft, SLA.grace - 3);
});

test('time left reads in days and hours from two days up', () => {
  const hours = (n: number) => min(n * 60);
  assert.equal(remaining(hours(3.5)), '3 h 30 min');
  assert.equal(remaining(hours(50)), '2 d 2 h');
  assert.equal(remaining(hours(72) - min(0.4)), '3 d');
  // at the very end, never "0 min"
  assert.equal(remaining(min(0.3)), 'under a minute');
  assert.equal(remaining(-min(5)), 'under a minute');
  assert.equal(remaining(min(1)), '1 min');
});

test('a client holding plenty of stock skips its routine delivery (extra loads do not overfill the racks)', () => {
  const h = harness();
  quiet(h.s);
  const c = Object.values(h.s.contracts.active)[0]!;
  const b = contractBooking(c);
  b.cover = { ...b.cover!, target: 0.5 }; // what it holds is far above this target
  assert.equal(scheduleInbound(h.ctx(), { booking: b, routine: true }), null, 'routine delivery skipped');
  assert.ok(scheduleInbound(h.ctx(), { booking: b }), 'a booking that is not routine still comes');
  assert.ok(COVER_SKIP >= 1.5 && COVER_HOURS > 0);
});

test('windows grow with the load: the biggest tier-4 load fits its window, even as an express order', () => {
  const h = harness();
  quiet(h.s);
  // the tightest base windows and the biggest loads there are
  const t = tierDef(4);
  const c = Object.values(h.s.contracts.active)[0]!;
  c.terms = { ...c.terms, pallets: [...t.pallets], truckKinds: t.truckKinds, unloadWindow: Math.round(STANDARD.unloadWindow * t.slack), loadWindow: Math.round(STANDARD.loadWindow * t.slack) };
  const pallets = t.pallets[1];
  // a truck takes about 9 game minutes to reach a door, then at least 3 a pallet
  const service = 9 + pallets * 3;
  const close = (a: number, b: number) => Math.abs(a - b) < 1e-6;
  const order = h.s.shipments[scheduleOutbound(h.ctx(), { booking: contractBooking(c), pallets, priority: 'express' })!]!;
  const loadMinutes = gameMinutes(order.deadline - order.eta - order.transitTime);
  assert.ok(loadMinutes >= service, `a ${pallets}-pallet express order gets ${loadMinutes} min for ${service} min of work`);
  assert.ok(close(loadMinutes, c.terms.loadWindow * STANDARD.expressWindow + loadAllowance(pallets)), 'the express share applies to the base window only');
  const delivery = h.s.shipments[scheduleInbound(h.ctx(), { booking: contractBooking(c), pallets })!]!;
  const unloadMinutes = gameMinutes(delivery.deadline - delivery.eta);
  assert.ok(unloadMinutes >= service, `a ${pallets}-pallet delivery gets ${unloadMinutes} min for ${service} min of work`);
  assert.ok(close(unloadMinutes, c.terms.unloadWindow + loadAllowance(pallets)));
  // a small load keeps the plain window (so the lower tiers' usual loads are as they were)
  const small = Object.values(h.s.contracts.active)[1]!;
  const sh = h.s.shipments[scheduleOutbound(h.ctx(), { booking: contractBooking(small), pallets: STANDARD.basePallets, priority: 'standard' })!]!;
  assert.ok(close(gameMinutes(sh.deadline - sh.eta - sh.transitTime), small.terms.loadWindow));
  assert.equal(loadAllowance(STANDARD.basePallets - 1), 0);
});

// ---------------------------------------------------------------------------
// Stock left by a client who has gone
// ---------------------------------------------------------------------------

const collections = (s: GameState) => Object.values(s.shipments).filter((sh) => sh.collection);
const metroOf = (s: GameState) => Object.values(s.contracts.active).find((k) => k.client === 'Metro Builders')!;
/** A new client for these products, on Metro Builders' terms. */
const offerFor = (s: GameState, id: string, client: string, skus: string[]): ContractOffer => ({
  id,
  client,
  category: 'Hardware',
  skus,
  destinations: [],
  terms: { ...Object.values(s.contracts.active)[0]!.terms },
  tier: 1,
  expiresAt: s.time + min(600),
  renewalOf: null,
});

test('a client who has gone collects the stock no other client orders: after a while, a truckload at a time, for a handling fee', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const metro = metroOf(s);
  const L = h.L();
  const racked = (sku: string) => Object.values(s.pallets).filter((p) => p.sku === sku && p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack').length;
  assert.ok(racked('GLV-N') > 0, 'gloves in the racks from the opening stock');
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  const row = (sku: string) => inventoryRows(s).find((r) => r.sku === sku)!;
  assert.equal(row('GLV-N').status, 'No client');
  assert.equal(row('GLV-N').note, 'Awaiting collection');
  assert.equal(row('BX-M').note, '', 'Northgate Retail still orders boxes');
  // nothing goes straight away: its last trucks come in, and the player can sign someone who stocks it
  h.run(min(COLLECTION.afterMinutes) - 2);
  assert.equal(collections(s).length, 0);
  assert.ok(h.run(min(10), () => collections(s).length > 0), 'a collection is booked once the contract has been over a while');
  const first = collections(s)[0]!;
  const sku = first.lines[0]!.sku;
  assert.equal(first.lines.length, 1, 'one product a truck');
  assert.ok(metro.skus.includes(sku));
  assert.equal(first.customer, 'Metro Builders');
  assert.equal(first.contractId, metro.id);
  assert.equal(first.revenue, first.totalPallets * COLLECTION.feePerPallet, 'the handling fee, not an order’s pay');
  assert.equal(first.penalty, 0);
  assert.equal(first.palletIds.length, first.totalPallets, 'its pallets are allocated');
  assert.equal(row(sku).note, 'Collection booked');
  // a few at a time, their trucks spaced out
  h.run(5);
  const open = collections(s);
  assert.ok(open.length >= 2 && open.length <= COLLECTION.maxOpen, `${open.length} collections open`);
  assert.ok(open[1]!.eta - open[0]!.eta >= min(COLLECTION.stagger) - 1e-6);
  // the stock goes and the fee is paid
  assert.ok(
    h.run(min(360), () => collections(s).every((sh) => sh.status === 'delivered') && racked('GLV-N') + racked('HLM-Y') + racked('TPE-48') === 0),
    'Metro Builders’ stock has gone',
  );
  for (const sh of collections(s)) assert.equal(sh.revenueEarned, sh.revenue);
  assert.ok(s.economy.ledger.some((e) => e.label === `Collected ${first.id}` && e.amount === first.revenue));
  assert.ok(!inventoryRows(s).some((r) => metro.skus.includes(r.sku)), 'nothing of theirs left to list');
});

test('stock no client on the books ever had goes back to its supplier, not to a client who never stored it', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const L = h.L();
  // electronics no client here stocks (as a save from before contracts could hold)
  const slots = L.rackSlotIds.filter((id) => L.slots[id]!.zone === 'general' && !s.slots[id]!.palletId && !s.slots[id]!.reservedBy).slice(0, 3);
  for (const id of slots) s.slots[id]!.palletId = createPallet(s, 'ELC-T', { kind: 'slot', slotId: id }).id;
  assert.ok(h.run(3, () => collections(s).length > 0));
  const sh = collections(s)[0]!;
  assert.equal(sh.contractId, null);
  assert.equal(sh.customer, 'Brightline Components', 'the electronics supplier');
  assert.equal(sh.revenue, 3 * COLLECTION.feePerPallet);
  const n = s.notifications.find((x) => x.title === 'Collection booked: 3 pallets of Electronics')!;
  assert.match(n.body, /^No client here orders it any more, so it goes back to its supplier, Brightline Components, which pays \$\d+ a pallet for the handling\. Truck due \d\d:\d\d\.$/);
});

test('a collection pays its fee and stays out of the on-time record, the client’s service level, XP and the day’s shipment counts', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const metro = metroOf(s);
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  metro.endedAt -= min(COLLECTION.afterMinutes);
  assert.ok(h.run(3, () => collections(s).length > 0));
  const sh = collections(s)[0]!;
  // on the road, and well past its window
  sh.status = 'inTransit';
  sh.loaded = sh.totalPallets;
  sh.deadline = s.time - min(60);
  assert.ok(!bottlenecks(s).some((b) => b.id === 'late'), 'nothing late to point at: a collection has no penalty to pay');
  const before = { cash: s.economy.cash, m: structuredClone(s.metrics), xp: s.progress.xp, done: s.progress.shipmentsCompleted, rep: s.reputation, c: structuredClone(metro) };
  deliverOutbound(h.ctx(), sh);
  assert.equal(sh.status, 'delivered');
  assert.equal(sh.late, false);
  assert.equal(sh.revenueEarned, sh.totalPallets * COLLECTION.feePerPallet, 'the fee, with no on-time bonus');
  assert.equal(sh.penaltyCharged, 0);
  assert.equal(s.economy.cash, before.cash + sh.revenueEarned);
  assert.equal(s.reputation, before.rep);
  assert.deepEqual(s.metrics.onTimeWindow, before.m.onTimeWindow);
  assert.equal(s.metrics.completedToday, before.m.completedToday, 'the day report counts the site’s own shipments');
  assert.equal(s.metrics.lateToday, before.m.lateToday);
  assert.deepEqual(s.metrics.lateByCause, before.m.lateByCause);
  assert.equal(s.progress.xp, before.xp);
  assert.equal(s.progress.shipmentsCompleted, before.done, 'no shipment towards the goals');
  assert.equal(metro.shipments, before.c.shipments);
  assert.deepEqual(metro.record, before.c.record);
  assert.equal(metro.revenue, before.c.revenue);
  const n = s.notifications[0]!;
  assert.equal(n.title, `${sh.id} collected`);
  assert.match(n.body, /^Metro Builders took \d+ pallets? of .+\. Handling fee \+\$\d+$/);
});

test('without operations software a collection’s picks wait behind a paying order’s, even one booked after it', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  assert.ok(!(s.upgrades.opsSoftware ?? 0));
  const fleet = Object.values(s.forklifts);
  for (const f of fleet) f.brokenUntil = s.time + 1e6; // nobody picks yet
  const metro = metroOf(s);
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  metro.endedAt -= min(COLLECTION.afterMinutes);
  assert.ok(h.run(3, () => collections(s).length > 0));
  const col = collections(s)[0]!;
  const northgate = Object.values(s.contracts.active).find((k) => k.client === 'Northgate Retail')!;
  const order = s.shipments[scheduleOutbound(h.ctx(), { booking: contractBooking(northgate), sku: 'BX-M', pallets: 2 })!]!;
  const picks = (sh: Shipment) => Object.values(s.tasks).filter((k) => k.type === 'pick' && k.shipmentId === sh.id);
  assert.ok(picks(col).length > 0 && picks(order).length > 0, 'both are released');
  assert.ok(picks(col)[0]!.priority < picks(order)[0]!.priority);
  fleet[0]!.brokenUntil = 0; // one forklift back at work
  const started = (sh: Shipment) => picks(sh).some((k) => k.status === 'active');
  assert.ok(h.run(min(30), () => started(col) || started(order)));
  assert.ok(started(order) && !started(col), 'the order is picked first');
});

test('a collection’s truck kept waiting in the yard is billed no detention', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  s.settings.autopilot = false; // nobody sends it to a door
  const metro = metroOf(s);
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  metro.endedAt -= min(COLLECTION.afterMinutes);
  assert.ok(h.run(3, () => collections(s).length > 0));
  const sh = collections(s)[0]!;
  const truck = s.trucks[sh.truckId!]!;
  assert.ok(h.run(min(90), () => truck.status === 'queued' || (truck.status === 'waitingAtGate' && truck.checkedIn)), 'the truck waits in the yard');
  truck.gateInAt = s.time - min(ECONOMY.detentionFreeMinutes + 60);
  h.run(2);
  assert.equal(truck.detentionCharged, 0);
  assert.ok(!s.economy.ledger.some((e) => e.label === `Detention ${truck.id}`));
});

test('a client signed for the product keeps its stock: a collection not yet loading is called off and its truck never comes', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const metro = metroOf(s);
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  metro.endedAt -= min(COLLECTION.afterMinutes);
  assert.ok(h.run(3, () => collections(s).length > 0));
  const sh = collections(s).find((x) => x.lines[0]!.sku === 'GLV-N')!;
  assert.ok(sh, 'the gloves are being collected');
  const truck = s.trucks[sh.truckId!]!;
  assert.equal(truck.spawned, false, 'its truck is not on the road yet');
  assert.ok(Object.values(s.tasks).some((k) => k.shipmentId === sh.id), 'picking has started');
  const offer = offerFor(s, 'OF-T1', 'Clearwater Clinic', ['GLV-N', 'HLM-Y']);
  s.contracts.offers.push(offer);
  assert.ok(h.cmd.acceptOffer(offer.id).ok);
  h.run(2);
  assert.equal(sh.status, 'cancelled');
  assert.equal(s.trucks[truck.id], undefined, 'a truck not yet on the road never comes');
  assert.ok(!Object.values(s.pallets).some((p) => p.shipmentId === sh.id), 'its pallets are stock again');
  assert.ok(!Object.values(s.tasks).some((k) => k.shipmentId === sh.id && k.status === 'pending'));
  assert.equal(inventoryRows(s).find((r) => r.sku === 'GLV-N')!.note, '');
  assert.match(s.notifications.find((n) => n.title === `Collection ${sh.id} called off`)!.body, /orders Nitrile Gloves again/);
  h.run(5);
  assert.ok(!collections(s).some((x) => x.status !== 'cancelled' && x.lines.some((l) => l.sku === 'GLV-N' || l.sku === 'HLM-Y')), 'and none is booked again');
});

test('a collection called off with its truck already in the yard sends the truck away empty', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  s.settings.autopilot = false; // nobody sends it to a door
  const metro = metroOf(s);
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  metro.endedAt -= min(COLLECTION.afterMinutes);
  assert.ok(h.run(3, () => collections(s).length > 0));
  const sh = collections(s)[0]!;
  const truck = s.trucks[sh.truckId!]!;
  assert.ok(h.run(min(90), () => truck.status === 'queued' || (truck.status === 'waitingAtGate' && truck.checkedIn)), 'the truck waits in the yard');
  const offer = offerFor(s, 'OF-T2', 'Lakeview Hardware', [sh.lines[0]!.sku]);
  s.contracts.offers.push(offer);
  assert.ok(h.cmd.acceptOffer(offer.id).ok);
  h.run(2);
  assert.equal(sh.status, 'cancelled');
  assert.equal(truck.status, 'leaving');
  assert.equal(truck.cargo.length, 0);
  assert.ok(!Object.values(s.pallets).some((p) => p.shipmentId === sh.id));
});

test('a collection called off while its truck drives to its door loads nothing: the truck leaves empty once it stops', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const metro = metroOf(s);
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  metro.endedAt -= min(COLLECTION.afterMinutes);
  assert.ok(h.run(3, () => collections(s).length > 0));
  const sh = collections(s)[0]!;
  const truck = s.trucks[sh.truckId!]!;
  assert.ok(h.run(min(120), () => truck.status === 'movingToDock'), 'the truck drives to its door');
  assert.ok(sh.picked > 0, 'some of its stock is already staged');
  const offer = offerFor(s, 'OF-T3', 'Lakeview Hardware', [sh.lines[0]!.sku]);
  s.contracts.offers.push(offer);
  assert.ok(h.cmd.acceptOffer(offer.id).ok);
  // the next pass of the contracts, before the truck has stopped
  h.run(2, () => s.tick % 30 === 8);
  assert.ok(truck.status === 'movingToDock' || truck.status === 'docking', truck.status);
  assert.equal(sh.status, 'cancelled');
  assert.ok(!Object.values(s.pallets).some((p) => p.shipmentId === sh.id), 'its pallets are stock again');
  assert.ok(!Object.values(s.tasks).some((k) => k.shipmentId === sh.id && k.status === 'pending'));
  assert.ok(h.run(min(30), () => truck.status === 'leaving'), 'it leaves from its door');
  assert.equal(sh.status, 'cancelled');
  assert.equal(sh.loaded, 0);
  assert.equal(truck.cargo.length, 0, 'with nothing aboard');
  assert.equal(s.notifications.filter((n) => n.title === `Collection ${sh.id} called off`).length, 1);
});

test('the client’s deliveries still on their way come in first, and one collection takes the lot', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const metro = metroOf(s);
  const L = h.L();
  // three pallets of tape in the racks, and four more on a truck due after the wait
  const slots = L.rackSlotIds.filter((id) => L.slots[id]!.zone === 'general' && !s.slots[id]!.palletId && !s.slots[id]!.reservedBy).slice(0, 3);
  for (const id of slots) s.slots[id]!.palletId = createPallet(s, 'TPE-48', { kind: 'slot', slotId: id }).id;
  const inbound = s.shipments[scheduleInbound(h.ctx(), { booking: contractBooking(metro), sku: 'TPE-48', pallets: 4, etaMinutes: COLLECTION.afterMinutes + 10 })!]!;
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  const tape = () => collections(s).find((sh) => sh.lines[0]!.sku === 'TPE-48');
  h.run(min(COLLECTION.afterMinutes) + 30);
  assert.ok(collections(s).length > 0, 'the gloves are already being collected');
  assert.equal(tape(), undefined, 'the tape waits for its delivery');
  assert.ok(h.run(min(240), () => !!tape()), 'then it is collected');
  assert.equal(inbound.status, 'delivered');
  assert.equal(tape()!.totalPallets, 7, 'what was racked and what came in, on one truck');
});

test('a last delivery that cannot get into racks full of the client’s stock does not hold up its collection', () => {
  const h = harness();
  quiet(h.s);
  const s = h.s;
  const metro = metroOf(s);
  scheduleInbound(h.ctx(), { booking: contractBooking(metro), sku: 'TPE-48', pallets: 4, etaMinutes: 5 });
  assert.ok(h.cmd.cancelContract(metro.id).ok);
  // every free rack taken by tape nobody orders now
  fillRacks(h, 'TPE-48');
  h.run(min(COLLECTION.afterMinutes) + 5);
  assert.ok(computeInventory(s, h.L())['TPE-48']!.incoming > 0, 'the delivery’s tape still waits for rack space');
  assert.ok(collections(s).some((sh) => sh.lines[0]!.sku === 'TPE-48'), 'the tape is collected all the same, which makes room');
});
