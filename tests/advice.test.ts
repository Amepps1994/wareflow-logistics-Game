/**
 * The decision aids added after 1.15 (ui-model/serviceAdvice, offPeakAdvice, trafficCause, the Dock schedule's plan
 * details, the day report's choices): pure (the state, its random stream included, is the same after reading them as
 * before), honest about doing nothing, and never acting on their own.
 *
 *  - service: none to advise with one forklift, no work, cash too tight or everyone covered; none to a player who waits
 *    breakdowns out (forklift minutes for forklift minutes) or on a night that needs every forklift; one a night when it
 *    does; never a forklift already booked or in service; the panel line for each forklift;
 *  - off-peak: the cost a day is exactly 5 % of the client's delivered pallets' pay; only deliveries move (orders keep
 *    the rush); a change waiting for midnight counts as made; a client already off is shown as such; no benefit is a
 *    normal answer; a site late at its doors (not for stock) is said on the cards but never turns into advice;
 *  - the heat map's cause: a fresh record is still collecting (never "all clear"); a lane in use with nobody waiting
 *    is flowing, not blocked; a blocked one-forklift lane says another forklift would only join the queue;
 *  - the Dock schedule: each proposed move keeps its deadline and says what it leaves; an order short of stock says a
 *    move would not help;
 *  - the day report names the services, the faults caught and the moves of the day, and nothing on a day without.
 */
import './fakeCanvas';
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness } from './harness';
import { ADVICE, coverLeft, serviceAdvice, servicePriority } from '../src/game/ui-model/serviceAdvice';
import { PRESSED_FROM, offPeakAdvice } from '../src/game/ui-model/offPeakAdvice';
import { zoneCause } from '../src/game/ui-model/trafficCause';
import { trafficZones } from '../src/game/systems/trafficMeter';
import { scheduleView } from '../src/game/ui-model/schedule';
import { yourChoices } from '../src/game/ui-model/dayReport';
import { dailyValue } from '../src/game/systems/contractSystem';
import { OFF_PEAK } from '../src/game/config/appointments';
import { SERVICE } from '../src/game/config/maintenance';
import { FORKLIFT_REPAIR, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { getLayout } from '../src/game/layout/siteLayout';
import { dayOf } from '../src/utils/format';
import type { GameState } from '../src/types/game';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

/** Reading must change nothing: the whole state, the random stream with it. */
function pure<T>(s: GameState, read: (s: GameState) => T): T {
  const before = JSON.stringify(s);
  const a = read(s);
  const b = read(s);
  assert.equal(JSON.stringify(s), before, 'reading it changed the game');
  assert.deepEqual(a, b, 'the same state, the same answer');
  return a;
}

/** A grown site with work: the classic start, run for a game hour so the floor is busy. */
function busySite() {
  const h = harness({ start: 'classic' });
  h.run(HOUR);
  return h;
}

test('service advice is pure, and says no service with one forklift, no work, tight cash or everyone covered', () => {
  const h = busySite();
  const s = h.s;
  const a = pure(s, serviceAdvice);
  assert.ok(['advise', 'weigh', 'none'].includes(a.verdict));
  assert.ok(a.caveats.length >= 2, 'it says what it leaves out');
  // tight cash: nothing advised
  const cash = s.economy.cash;
  s.economy.cash = ADVICE.cashFloor + SERVICE.feeNight - 1;
  const tight = serviceAdvice(s);
  if (a.verdict !== 'none') assert.equal(tight.verdict, 'none');
  s.economy.cash = cash;
  // every forklift serviced an hour ago: covered, nothing to book
  for (const f of Object.values(s.forklifts)) f.servicedAt = s.time - HOUR;
  const covered = serviceAdvice(s);
  assert.equal(covered.verdict, 'none');
  assert.equal(covered.picks.length, 0);
  for (const f of Object.values(s.forklifts)) {
    assert.ok(coverLeft(s, f) > SERVICE.coverHours - 2);
    delete f.servicedAt;
  }
  // no contracts: no work in the forecast, nothing to protect
  const active = s.contracts.active;
  s.contracts.active = {};
  assert.equal(serviceAdvice(s).verdict, 'none');
  s.contracts.active = active;
});

/** A ledger line for a breakdown call-out paid on forklift `id` (what resolveEvent books for 'repair'). */
function paidCallOut(s: GameState, id: string): void {
  s.economy.ledger.push({ t: s.time, kind: 'fee', amount: -FORKLIFT_REPAIR.cost, label: `Repair ${id}` });
}

test('service advice: a player who waits breakdowns out is told a service costs more than it saves, with what it would save paid', () => {
  const h = busySite();
  const s = h.s;
  const fleet = Object.keys(s.forklifts).length;
  const a = pure(s, serviceAdvice);
  assert.equal(a.callOuts, 0);
  assert.match(a.reason, /wait breakdowns out/);
  for (const p of a.picks) assert.equal(p.savedCash, 0, 'no call-outs paid: nothing to save but forklift minutes');
  // on a fleet of three or more a service takes more minutes than it saves: never worth it to a player who waits
  if (fleet >= 3 || a.picks.every((p) => p.savedMinutes <= SERVICE.minutes)) {
    assert.equal(a.verdict, 'none');
    assert.match(a.reason, /call-outs, it would save about \$/);
  } else assert.ok(a.verdict !== 'advise', 'only ever worth weighing on minutes alone');
  // the same site paying its call-outs: money to save, judged against the fee and the night
  paidCallOut(s, Object.keys(s.forklifts)[0]!);
  const paid = serviceAdvice(s);
  assert.equal(paid.callOuts, 1);
  assert.ok(paid.picks.every((p) => Math.abs(p.savedCash - p.caught * FORKLIFT_REPAIR.cost) < 1e-9));
  if (paid.verdict !== 'none') assert.ok(paid.night.load < ADVICE.busyFrom, 'never advised on a night that needs every forklift');
  // a busy night: not tonight, whatever the call-outs
  const was = ADVICE.busyFrom;
  ADVICE.busyFrom = -1;
  try {
    const busy = serviceAdvice(s);
    assert.equal(busy.verdict, 'none');
    if (paid.verdict !== 'none') assert.match(busy.headline, /Not tonight/);
  } finally {
    ADVICE.busyFrom = was;
  }
});

test('service advice books one forklift a night, never one already booked, and gives each forklift its line', () => {
  const h = busySite();
  const s = h.s;
  // a player who pays call-outs, every saving worth weighing and every night with room
  paidCallOut(s, Object.keys(s.forklifts)[0]!);
  const was = { weigh: ADVICE.weighFrom, busy: ADVICE.busyFrom };
  ADVICE.weighFrom = 0;
  ADVICE.busyFrom = Infinity;
  try {
    const a = serviceAdvice(s);
    if (a.verdict === 'none') return; // a site with one forklift crewed at its rush: nothing to show here
    const tonight = a.picks.filter((p) => p.night === a.picks[0]!.night);
    assert.ok(tonight.length >= 1 && tonight.length <= (Object.keys(s.forklifts).length >= ADVICE.twoANightFrom ? 2 : 1), 'one a night');
    for (const p of a.picks) assert.ok(p.caught >= 0 && p.caught <= p.faults, 'catches no more than half the faults it might see');
    // book tonight's: the advice moves on to the next one, tomorrow night, and never re-offers the booked one
    const id = tonight[0]!.id;
    s.forklifts[id]!.serviceAt = s.time + HOUR;
    const next = serviceAdvice(s);
    assert.ok(!next.picks.some((p) => p.id === id), 'the booked one is not offered again');
    if (Object.keys(s.forklifts).length < ADVICE.twoANightFrom) assert.ok(next.picks.every((p) => p.night > tonight[0]!.night), 'the next one waits for tomorrow night');
    assert.match(servicePriority(s, s.forklifts[id]!).text, /Booked/);
    // done tonight already (back on the floor): its turn is used, the next one still waits for tomorrow night
    if (Object.keys(s.forklifts).length < ADVICE.twoANightFrom) {
      const f = s.forklifts[id]!;
      const night = tonight[0]!.night;
      delete f.serviceAt;
      s.time = night + HOUR;
      f.servicedAt = night + SERVICE.minutes * SIM_SECONDS_PER_GAME_MINUTE;
      const after = serviceAdvice(s);
      assert.ok(after.verdict === 'none' || after.picks.every((p) => p.night > s.time + 12 * HOUR), 'one a night: not another the same night');
    }
  } finally {
    ADVICE.weighFrom = was.weigh;
    ADVICE.busyFrom = was.busy;
  }
});

test('off-peak advice: the cost is exactly the 5 % on delivered pallets, a pending change counts, and no benefit is an answer', () => {
  const h = busySite();
  const s = h.s;
  const a = pure(s, offPeakAdvice);
  const clients = Object.values(s.contracts.active).filter((c) => c.status === 'active' && c.terms.inPerDay > 0);
  assert.equal(a.cards.length, clients.length, 'a card for each client with deliveries');
  for (const k of a.cards) {
    const c = s.contracts.active[k.contractId]!;
    assert.equal(k.costPerDay, dailyValue({ ...c.terms, offPeak: false }) - dailyValue({ ...c.terms, offPeak: true }), 'the exact daily cost');
    assert.ok(k.costPerDay > 0 && k.costPerDay < c.terms.rateIn * c.terms.inPerDay * c.terms.pallets[1] * OFF_PEAK.discount + 1);
    assert.ok(k.rushTrucks[1] <= k.rushTrucks[0] + 1e-9, 'fewer deliveries at the rush, never more');
    assert.ok(['helps', 'moves', 'none', 'already'].includes(k.verdict));
    assert.ok(k.why.length > 20);
  }
  assert.ok(a.best.length <= 3);
  assert.ok(a.summary.length > 10);
  // asked for, waiting for midnight: counted as made
  const first = clients[0]!;
  first.offPeakChange = { on: true, at: s.time + HOUR };
  const pending = offPeakAdvice(s).cards.find((k) => k.contractId === first.id)!;
  assert.equal(pending.status, 'toOff');
  assert.equal(pending.verdict, 'already');
  // the orders keep the rush: an all off-peak site still has its orders' trucks at the doors
  for (const c of clients) c.terms.offPeak = true;
  delete first.offPeakChange;
  const all = offPeakAdvice(s);
  for (const k of all.cards) assert.equal(k.rushTrucks[1], 0, 'no deliveries left at the rush');
  for (const c of clients) delete c.terms.offPeak;
});

test('off-peak advice: a site late at its doors says so on the cards, without turning it into advice; lates for stock do not count', () => {
  const h = busySite();
  const s = h.s;
  s.metrics.lateByCause = {};
  const calm = offPeakAdvice(s);
  assert.equal(calm.lateAtDoors, 0);
  // late for stock and picking: off-peak deliveries free no door for those
  s.metrics.lateByCause = { stock: 4, picking: 3 };
  const stock = offPeakAdvice(s);
  assert.equal(stock.lateAtDoors, 0);
  assert.deepEqual(stock.cards, calm.cards, 'lates a door would not have saved change nothing');
  // late waiting for a door and a forklift: the same verdicts, and a card that sends its share of the rush says what the day showed
  s.metrics.lateByCause = { assign: PRESSED_FROM - 1, forklift: 1 };
  const pressed = pure(s, offPeakAdvice);
  assert.equal(pressed.lateAtDoors, PRESSED_FROM);
  assert.deepEqual(pressed.best, calm.best, 'the day’s lates never make a client advised');
  for (const k of pressed.cards) {
    const was = calm.cards.find((x) => x.contractId === k.contractId)!;
    assert.equal(k.verdict, was.verdict);
    if (k.why !== was.why) {
      assert.equal(k.verdict, 'none');
      assert.match(k.why, /late today for want of a door or a forklift/);
      assert.match(k.why, /Your call/);
    }
  }
  s.metrics.lateByCause = {};
});

test('the heat map’s cause: a fresh record is still collecting, a busy lane with nobody waiting flows, a blocked one says why', () => {
  const h = busySite();
  const s = h.s;
  const zones = trafficZones(getLayout(s));
  const aisle = zones.find((z) => z.kind === 'aisle')!;
  // a record a few minutes old: collecting, never "quiet" or "all clear"
  s.traffic = { buckets: [{ at: Math.floor(s.time / 60), secs: 30, zones: {} }], holders: {} };
  const fresh = pure(s, (x) => zoneCause(x, aisle.id))!;
  assert.equal(fresh.state, 'collecting');
  // two hours in use most of the time, nobody waiting: flowing
  const buckets = (zone: [number, number, number, number]) => Array.from({ length: 12 }, (_, k) => ({ at: Math.floor(s.time / 60) - 11 + k, secs: 60, zones: { [aisle.id]: zone } }));
  s.traffic = { buckets: buckets([50, 0, 0, 2]), holders: {} };
  const flowing = zoneCause(s, aisle.id)!;
  assert.equal(flowing.state, 'flowing');
  // the same with forklifts queueing and jobs held back: blocked, and another forklift would only join the queue
  s.traffic = { buckets: buckets([58, 40, 30, 2]), holders: {} };
  const blocked = zoneCause(s, aisle.id)!;
  assert.equal(blocked.state, 'blocked');
  assert.match(blocked.caution ?? '', /join the queue/);
  assert.ok(blocked.actions.length >= 1 && blocked.actions.every((x) => x.text.length > 20), 'choices the game has');
  // the storage strategy lives on the Stock tab: its choices open that tab and say so
  const storage = blocked.actions.filter((x) => /by demand|by product/.test(x.text));
  assert.ok(storage.length >= 1);
  for (const a of storage) assert.equal(a.tab, 'stock', a.text);
  assert.ok(!blocked.actions.some((x) => /Overview → Storage/.test(x.text)));
  // the sorting area points at the sorters, not more forklifts
  const sort = zones.find((z) => z.kind === 'sort');
  if (sort) {
    s.traffic = { buckets: buckets([58, 40, 30, 2]).map((b) => ({ ...b, zones: { [sort.id]: [58, 40, 30, 2] as [number, number, number, number] } })), holders: {} };
    const c = zoneCause(s, sort.id)!;
    assert.match(c.actions[0]!.text, /sorters/);
  }
});

test('the Dock schedule’s plan keeps each deadline and says what a move leaves; reading it moves nothing', () => {
  const h = busySite();
  const s = h.s;
  const v = pure(s, scheduleView);
  for (const plan of [v.spread, v.spreadPaid]) {
    if (!plan) continue;
    for (const m of plan.moves) {
      assert.ok(m.from && m.to && m.due, 'arrival now, after, and the deadline');
      assert.ok(m.spare >= 0);
      assert.equal(m.tight, m.spare < 15 && m.label.includes('+'), 'a later move with little to spare is flagged');
    }
  }
  // an order short of stock: rebooking would not help, and the row says so
  const t = Object.values(s.trucks).find((x) => x.direction === 'outbound' && x.status === 'scheduled');
  if (t) {
    const sh = s.shipments[t.shipmentId]!;
    const was = sh.short;
    sh.short = 2;
    const row = scheduleView(s)
      .slots.flatMap((x) => x.trucks)
      .find((x) => x.id === t.id);
    assert.match(row?.note ?? '', /stock/);
    sh.short = was;
  }
});

test('the day report names the services, the faults caught and the moves of the day, and nothing on a quiet day', () => {
  const h = busySite();
  const s = h.s;
  const day = s.day;
  s.economy.days.push({ day, revenue: 1000, costs: 500, penalties: 0, shipments: 4, late: 0, delays: {} });
  assert.deepEqual(yourChoices([s], day), [], 'no choice made: no line');
  s.maintenance.log.push({ at: s.time, forkliftId: 'FL-01', kind: 'serviced', cost: SERVICE.feeNight }, { at: s.time, forkliftId: 'FL-01', kind: 'caught', cost: 0 });
  assert.equal(dayOf(s.time), day);
  const lines = yourChoices([s], day);
  assert.equal(lines.length, 1);
  assert.match(lines[0]!, /FL-01 at \d\d:\d\d \(\$250\)/, 'when it began, and its fee');
  assert.match(lines[0]!, /not known/, 'a caught fault’s cost is not claimed');
});
