/**
 * Client contracts: the opening clients, offers to accept or decline, bookings
 * from each contract, the service level (warning, then termination),
 * renewals, the end of a term, cancelling, storage requirements, the workload
 * estimate and saves.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import type { Contract, ContractOffer, Shipment } from '../src/types/game';
import { COVER_HOURS, COVER_SKIP, RENEWAL, SLA, STANDARD, TIERS, tierDef } from '../src/game/config/contracts';
import { contractBooking, loadAllowance, scheduleInbound, scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { CREDIT_LIMIT, DAY_SIM_SECONDS, SAVE, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { gameMinutes } from '../src/utils/format';
import { cancelFee, makeOffer, onTimeShare, recordContractOutcome, signStarters, workload } from '../src/game/systems/contractSystem';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { contractsView, remaining } from '../src/game/ui-model/contracts';
import { bottlenecks } from '../src/game/ui-model/views';

const min = (m: number) => m * SIM_SECONDS_PER_GAME_MINUTE;

/** A finished shipment of contract `id` (only what the service judgement reads). */
const outcome = (id: string) => ({ contractId: id, revenueEarned: 100, penaltyCharged: 0 }) as Shipment;

/** An opening client past its first hours, so every outcome counts towards its service level. */
const judging = (c: Contract) => {
  c.signedAt -= min(SLA.starterGrace);
  return c;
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
  assert.ok(h.s.notifications.some((n) => n.title === `Contract offer: ${offer.client}`));
  const w0 = workload(h.s);
  const r = h.cmd.acceptOffer(offer.id);
  assert.ok(r.ok, r.message);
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
  const c = judging(Object.values(h.s.contracts.active)[0]!);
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
  assert.equal(card.judgedFrom, '20:00', 'judged from twelve hours after the 08:00 start');
  // from then on every outcome counts
  h.s.time = c.signedAt + min(SLA.starterGrace);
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
  for (const ok of [true, true, false, true, true, true, false, true, true, true]) recordContractOutcome(h.ctx(), outcome(c.id), ok);
  assert.equal(c.warnedAt, -1, '8 of the last 10 on time is what a tier-4 client agreed');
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

test('the Contracts tab shows what an offer adds to the workload; unhappy clients and offers need attention', () => {
  const h = harness();
  quiet(h.s);
  const offer = makeOffer(h.s)!;
  h.s.contracts.offers.push(offer);
  const v = contractsView(h.s);
  assert.equal(v.active.length, 2);
  const card = v.offers[0]!;
  assert.equal(card.id, offer.id);
  assert.ok(card.after.forklifts > card.before.forklifts, `${card.before.forklifts}% → ${card.after.forklifts}%`);
  assert.match(card.flows, /^\d+ deliveries \+ \d+ orders a day$/);
  let items = bottlenecks(h.s);
  assert.ok(items.some((b) => b.id === 'offers' && b.contracts), 'an offer is waiting');
  const c = Object.values(h.s.contracts.active)[0]!;
  c.record = [true, false, false, true, false, false, true, false];
  c.warnedAt = h.s.time;
  c.sinceWarning = 3;
  items = bottlenecks(h.s);
  const unhappy = items.find((b) => b.id === `sla:${c.id}`)!;
  assert.ok(unhappy && unhappy.tone === 'bad' && unhappy.contracts);
  assert.match(unhappy.detail, new RegExp(`${SLA.grace - 3} more shipments`));
  const cc = contractsView(h.s).active[0]!;
  assert.equal(cc.client, c.client, 'the unhappy client is listed first');
  assert.equal(cc.status, 'Unhappy');
  assert.equal(cc.graceLeft, SLA.grace - 3);
});

test('time left reads in days and hours from two days up', () => {
  const hours = (n: number) => min(n * 60);
  assert.equal(remaining(hours(3.5)), '3 h 30 min');
  assert.equal(remaining(hours(50)), '2 d 2 h');
  assert.equal(remaining(hours(72) - min(0.4)), '3 d');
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
