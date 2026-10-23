import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { ECONOMY, SIM_SECONDS_PER_GAME_MINUTE, TRUCK } from '../src/game/config/balance';
import { OFFICE } from '../src/game/config/office';
import { SKILL } from '../src/game/config/staff';
import { OFFICE_DESKS } from '../src/game/layout/officeDesks';
import { members } from '../src/game/systems/staffSystem';
import { officeEffects, officeStrength } from '../src/game/systems/officeEffects';
import { contractBooking, scheduleInbound, scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { deliverOutbound } from '../src/game/systems/shipmentSystem';
import { computeModifiers } from '../src/game/simulation/context';
import { trackingView } from '../src/game/ui-model/views';
import { officeView } from '../src/game/ui-model/office';
import { staffView } from '../src/game/ui-model/staff';
import type { GameState } from '../src/types/game';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

/** A small unit with its office rented and `n` logistics coordinators at their desks. */
function withCoordinators(n: number): Harness {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  s.upgrades.siteOffice = 2;
  if (n) assert.ok(h.cmd.setOfficeCount('logistics', n).ok);
  return h;
}

const coordinators = (s: GameState) => members(s).filter((m) => m.role === 'logistics' && !m.dismissed);

test('logistics coordinators book deliveries in from the suppliers’ shipping notices: recorded ahead, a quicker check-in and no wait for a door', () => {
  const h = withCoordinators(1);
  const s = h.s;
  const fx = officeEffects(s);
  assert.equal(fx.advised, true);
  // (the cut scales with the coordinator's weight: a rookie organiser counts a fifth more than a plain rookie)
  assert.equal(fx.checkIn, Math.max(OFFICE.checkInFloor, 1 - OFFICE.checkInCut * officeStrength(s, 'logistics')), 'a coordinator cuts check-in by 30% of their weight');
  const mods = computeModifiers(s, h.L());
  assert.equal(mods.advised, true);
  assert.equal(mods.planned, true, 'orders are planned as the operations software does');
  // the opening delivery has been and gone, so the conveyor door is free
  assert.ok(h.run(40 * MIN, () => !s.trucks['TRK-2481'] && !s.docks.N1!.truckId), 'the opening delivery has been and gone (round to the north yard and back)');
  const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
  const id = scheduleInbound(h.ctx(), { booking: contractBooking(post), etaMinutes: 2 })!;
  const sh = s.shipments[id]!;
  assert.equal(sh.advised, true, 'booked in from its shipping notice');
  assert.equal(sh.steps.transit, s.time);
  assert.equal(s.office.advisedToday, 1);
  assert.equal(trackingView(s, sh).steps.find((x) => x.key === 'notice')!.label, 'Booked in');
  const t = s.trucks[sh.truckId!]!;
  const spawned = t.spawnAt;
  assert.ok(h.run(10 * MIN, () => t.checkedIn));
  assert.equal(sh.steps.arrived, t.gateInAt);
  void spawned;
  // it was expected: sent to its conveyor door as soon as it is in, with no autopilot wait at the gate
  assert.ok(h.run(TRUCK.gateDecisionWindow, () => !!t.assignedDock), 'a door at once');
  assert.equal(t.assignedDock, 'N1');
});

test('without a logistics coordinator a delivery is not booked in: it checks in at the normal pace and waits for the autopilot', () => {
  const h = withCoordinators(0);
  const s = h.s;
  assert.equal(officeEffects(s).advised, false);
  assert.equal(computeModifiers(s, h.L()).advisedCheckIn, 1);
  const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
  const id = scheduleInbound(h.ctx(), { booking: contractBooking(post), etaMinutes: 2 })!;
  const sh = s.shipments[id]!;
  assert.equal(sh.advised, undefined);
  assert.equal(sh.steps.recorded, sh.steps.confirmed, 'its order, invoice and receipt are on record all the same');
  assert.equal(trackingView(s, sh).steps.find((x) => x.key === 'notice')!.label, 'Shipped');
});

test('a delivery booked in ahead checks in quicker than one that is not', () => {
  const checkIn = (n: number): number => {
    const h = withCoordinators(n);
    const s = h.s;
    const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
    const sh = s.shipments[scheduleInbound(h.ctx(), { booking: contractBooking(post), etaMinutes: 2 })!]!;
    const t = s.trucks[sh.truckId!]!;
    let atGate = -1;
    h.run(10 * MIN, () => {
      if (atGate < 0 && t.status === 'waitingAtGate') atGate = s.time;
      return t.checkedIn;
    });
    return t.gateInAt - atGate;
  };
  const plain = checkIn(0);
  const booked = checkIn(1);
  assert.ok(booked < plain * 0.8, `checked in in ${booked.toFixed(1)} s booked in, ${plain.toFixed(1)} s not`);
});

test('an order is processed and replenished as it is booked, and with a coordinator it leaves tracked: the customer pays more for it', () => {
  const h = withCoordinators(1);
  const s = h.s;
  const northgate = Object.values(s.contracts.active).find((c) => c.client === 'Northgate Retail')!;
  const id = scheduleOutbound(h.ctx(), { booking: contractBooking(northgate), etaMinutes: 20 })!;
  const sh = s.shipments[id]!;
  assert.equal(sh.steps.processed, s.time, 'processed: checked, given its door and its stock allocated');
  if (sh.short === 0) assert.equal(sh.steps.replenished, s.time, 'all of it in stock');
  // shipped with its documents and tracking
  assert.ok(h.run(120 * MIN, () => sh.status === 'inTransit' || sh.status === 'delivered'), 'it left');
  assert.equal(sh.tracking, true);
  const v = trackingView(s, sh);
  assert.deepEqual(
    v.steps.map((x) => x.key),
    ['order', 'processed', 'replenished', 'picked', 'loaded', 'shipped', 'delivered'],
  );
  assert.equal(v.steps.find((x) => x.key === 'shipped')!.label, 'Tracked');
  assert.match(v.steps.find((x) => x.key === 'shipped')!.hint, /Shipping and documenting/);
  // the tracking premium on delivery
  sh.deadline = s.time + 1000;
  const loaded = sh.loaded / sh.totalPallets;
  deliverOutbound(h.ctx(), sh);
  const expected = Math.round(sh.revenue * loaded * (1 + ECONOMY.onTimeBonusShare) * (1 + officeEffects(s).tracking));
  assert.equal(sh.revenueEarned, expected);
  assert.ok((s.office.trackingToday ?? 0) > 0);
  assert.ok(officeView(s).trackingToday > 0);
});

test('the inbound steps run from the purchase order to receiving', () => {
  const h = harness({ start: 'unit' });
  quiet(h.s);
  const sh = h.s.shipments['SHP-78466']!;
  const keys = () => trackingView(h.s, sh).steps.map((x) => `${x.key}:${x.state}`);
  assert.deepEqual(keys(), ['order:done', 'recorded:done', 'notice:done', 'arrived:current', 'received:pending']);
  assert.ok(h.run(30 * MIN, () => sh.status === 'delivered'));
  assert.deepEqual(trackingView(h.s, sh).steps.map((x) => x.state), ['done', 'done', 'done', 'done', 'done']);
  assert.equal(trackingView(h.s, sh).steps.at(-1)!.label, 'Received');
});

test('training an office worker makes their work go further: skilled 1.3, expert 1.6', () => {
  const h = withCoordinators(1);
  const s = h.s;
  const m = coordinators(s)[0]!;
  m.trait = 'quickLearner';
  m.xp = 0;
  assert.equal(officeStrength(s, 'logistics'), 1);
  s.economy.cash = 10000;
  assert.ok(h.cmd.trainStaff(m.id).ok);
  h.run(1);
  assert.equal(officeStrength(s, 'logistics'), OFFICE.skill[1]);
  assert.ok(officeEffects(s).tracking > OFFICE.trackingShare, 'more paid for tracking');
  assert.ok(officeEffects(s).checkIn < 1 - OFFICE.checkInCut, 'a quicker check-in');
  m.xp = SKILL.xpFor[2]!;
  h.run(1);
  assert.equal(officeStrength(s, 'logistics'), OFFICE.skill[2]);
  // the Staff tab lists them by their role with their training
  const team = staffView(s).officeTeam;
  assert.ok(team.some((r) => r.id === m.id && r.level === 3));
});

test('office staff work at their own desks in the office block, and walk out through its door at the end of the day', () => {
  const h = withCoordinators(2);
  const s = h.s;
  assert.ok(h.cmd.setOfficeCount('manager', 1).ok);
  assert.ok(h.cmd.setOfficeCount('accountant', 1).ok);
  const office = () => members(s).filter((m) => m.post?.kind === 'office');
  assert.ok(h.run(20 * MIN, () => office().length === 4 && office().every((m) => m.status === 'working')), 'all four at work');
  const slots = office().map((m) => (m.post as { slot: number }).slot);
  assert.equal(new Set(slots).size, 4, 'a desk each');
  for (const m of office()) {
    const desk = OFFICE_DESKS[(m.post as { slot: number }).slot]!;
    assert.deepEqual([m.x, m.z, m.heading], [desk.x, desk.z, desk.heading], `${m.name} at their desk`);
    assert.equal(m.indoor, false, 'the office block is not the warehouse');
  }
  // at the end of the day shift they leave by the door
  const one = office()[0]!;
  h.run(7 * 60 * MIN);
  assert.ok(h.run(30 * MIN, () => one.status === 'leaving' || one.status === 'offsite'), 'going home');
});
