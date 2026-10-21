/**
 * Dock appointments (systems/appointments.ts, systems/doorTimeline.ts, the Dock schedule's commands): a booked truck
 * moves a quarter-hour at a time before it sets off, once, keeping its deadline, load and identity; a move the game
 * cannot honour is refused at the command, whatever the screen showed; nothing changes the game without a move; the
 * free changes, the fees, undo, saves and the 1×/8× clock all hold.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { fingerprint, harness, quiet, type Harness } from './harness';
import { APPOINTMENTS } from '../src/game/config/appointments';
import { SIM_SECONDS_PER_GAME_MINUTE, DAY_SIM_SECONDS } from '../src/game/config/balance';
import { bookToday, checkMove, doorsFor, freeAllowance, freeLeft, moveBlock, slotOf } from '../src/game/systems/appointments';
import { doorTimeline, planSpread } from '../src/game/systems/doorTimeline';
import { scheduleInbound, scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { checkInvariants } from './invariants';
import type { GameState, Truck } from '../src/types/game';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

/** A quiet site (no bookings, events or offers of its own), with its clients' flows stopped. */
function site(start: 'unit' | 'classic' = 'classic', seed = 20481): Harness {
  const h = harness({ start, seed });
  quiet(h.s);
  return h;
}

/** Book a delivery arriving in `eta` game minutes (an even load, so its door time is known). */
function delivery(h: Harness, eta: number, pallets = 4): Truck {
  const id = scheduleInbound(h.ctx(), { etaMinutes: eta, pallets, sku: h.s.activeSkus[0] });
  assert.ok(id, 'the delivery was booked');
  return h.s.trucks[h.s.shipments[id]!.truckId!]!;
}

function order(h: Harness, eta: number, priority: 'standard' | 'express' = 'standard'): Truck {
  const id = scheduleOutbound(h.ctx(), { etaMinutes: eta, pallets: 2, sku: h.s.activeSkus[0], priority });
  assert.ok(id, 'the order was booked');
  return h.s.trucks[h.s.shipments[id]!.truckId!]!;
}

test('no move asked for: reading the schedule and planning a spread change nothing in the game', () => {
  const a = new Simulation(createInitialState({ tutorial: false, seed: 777, start: 'unit' }));
  const b = new Simulation(createInitialState({ tutorial: false, seed: 777, start: 'unit' }));
  for (let i = 0; i < 6 * 60 * MIN * 30; i++) {
    a.tick();
    b.tick();
    if (i % 300 === 0) {
      // the screen's reads, every ten sim seconds: pure
      doorTimeline(b.state);
      planSpread(b.state);
      planSpread(b.state, { paid: true });
      for (const t of Object.values(b.state.trucks)) checkMove(b.state, t, 15);
    }
    if (i % 60 === 0) {
      a.drainEffects();
      b.drainEffects();
    }
  }
  assert.equal(fingerprint(b.state), fingerprint(a.state));
});

test('a delivery moved a quarter-hour later arrives once, at the new time, with its deadline, load and client unchanged', () => {
  const h = site();
  const t = delivery(h, 30);
  const sh = h.s.shipments[t.shipmentId]!;
  const before = { eta: t.eta, spawnAt: t.spawnAt, deadline: t.deadline, shDeadline: sh.deadline, cargo: [...t.cargo], lines: JSON.stringify(sh.lines), revenue: sh.revenue, penalty: sh.penalty, customer: sh.customer };
  const trucks = Object.keys(h.s.trucks).length;
  const r = h.cmd.rebookArrival(t.id, 15);
  assert.ok(r.ok, r.message);
  assert.equal(t.eta, before.eta + 15 * MIN);
  assert.equal(t.spawnAt, before.spawnAt + 15 * MIN);
  assert.equal(sh.eta, t.eta, 'the shipment shows the new arrival');
  assert.equal(t.deadline, before.deadline, 'the deadline never moves');
  assert.equal(sh.deadline, before.shDeadline);
  assert.deepEqual(t.cargo, before.cargo);
  assert.equal(JSON.stringify(sh.lines), before.lines);
  assert.equal(sh.revenue, before.revenue);
  assert.equal(sh.penalty, before.penalty);
  assert.equal(sh.customer, before.customer);
  assert.equal(Object.keys(h.s.trucks).length, trucks, 'no truck added or lost');
  assert.equal(t.appointment?.bookedEta, before.eta);
  assert.equal(bookToday(h.s).free, 1);
  assert.equal(bookToday(h.s).later, 1);
  // it sets off at the new time, not the old one
  h.run(before.spawnAt - h.s.time + 2);
  assert.equal(t.spawned, false, 'still off the map at its old time');
  h.run(t.spawnAt - h.s.time + 2);
  assert.equal(h.s.trucks[t.id]?.spawned, true, 'on the road at its new time');
  assert.deepEqual(checkInvariants(h.s), []);
});

test('earlier: only with the notice the driver needs; never past the first booking by more than allowed', () => {
  const h = site();
  const t = delivery(h, 34);
  assert.ok(h.cmd.rebookArrival(t.id, -15).ok, 'a quarter-hour earlier with time to spare');
  const again = h.cmd.rebookArrival(t.id, -15);
  assert.equal(again.ok, false, 'not twice: the carrier comes at most a quarter-hour sooner');
  const u = delivery(h, 20);
  assert.equal(h.cmd.rebookArrival(u.id, -15).ok, false, 'too little notice to set off earlier');
  assert.match(checkMove(h.s, u, -15).reason, /notice/);
});

test('later: never beyond the furthest the carrier comes, nor so late the deadline cannot be met', () => {
  const h = site();
  const t = delivery(h, 30, 4);
  for (const m of [15, 15, 15]) assert.ok(h.cmd.rebookArrival(t.id, m).ok);
  const far = h.cmd.rebookArrival(t.id, 15);
  assert.equal(far.ok, false);
  assert.match(far.message, /more than 45 minutes after/);
  // a big load with a tight window: the deadline stays, so a long move is refused
  const big = delivery(h, 30, 12);
  big.deadline = big.eta + 40 * MIN;
  h.s.shipments[big.shipmentId]!.deadline = big.deadline;
  const tight = checkMove(h.s, big, 15);
  assert.equal(tight.ok, false);
  assert.match(tight.reason, /deadline stays/);
});

test('what keeps its booking: express, a collection, a truck held up on the road, one already on its way, a guided-shift truck, an unknown id', () => {
  const h = site();
  const ex = order(h, 30, 'express');
  assert.match(moveBlock(h.s, ex) ?? '', /express/);
  const col = order(h, 30);
  h.s.shipments[col.shipmentId]!.collection = true;
  assert.match(moveBlock(h.s, col) ?? '', /collecting/);
  const late = delivery(h, 30);
  late.status = 'delayed';
  assert.match(moveBlock(h.s, late) ?? '', /held up/);
  const near = delivery(h, 30);
  near.spawnAt = h.s.time + 2 * MIN;
  assert.match(moveBlock(h.s, near) ?? '', /about to set off/);
  const guided = delivery(h, 30);
  guided.tutorial = true;
  assert.match(moveBlock(h.s, guided) ?? '', /guided/);
  const gone = h.cmd.rebookArrival('TRK-0000', 15);
  assert.equal(gone.ok, false);
  assert.match(gone.message, /not booked at this site/);
  const road = delivery(h, 22);
  h.run(road.spawnAt - h.s.time + 2);
  assert.equal(road.spawned, true);
  assert.equal(h.cmd.rebookArrival(road.id, 15).ok, false, 'on the road: no rebooking');
  for (const [id, m] of [[ex.id, 15], [col.id, 15], [late.id, 15], [near.id, 15], [guided.id, 15], [ex.id, 7], [ex.id, Number.NaN]] as const) {
    const r = h.cmd.rebookArrival(id, m);
    assert.equal(r.ok, false, `${id} by ${m} is refused at the command`);
  }
  assert.equal(h.cmd.rebookArrival(delivery(h, 30).id, 7).ok, false, 'only quarter-hour steps');
});

test('a slot takes no more booked arrivals of a direction than the doors that take them', () => {
  const h = site('unit');
  const inDoors = doorsFor(h.s, 'inbound');
  const outDoors = doorsFor(h.s, 'outbound');
  assert.equal(inDoors, 1, 'the unit: one door for deliveries');
  assert.equal(outDoors, 1, 'and one for orders (a conveyor door never takes one)');
  const a = delivery(h, 30);
  const b = delivery(h, 30);
  b.eta = a.eta + 15 * MIN;
  b.spawnAt = a.spawnAt + 15 * MIN;
  assert.notEqual(slotOf(a.eta), slotOf(b.eta));
  const r = h.cmd.rebookArrival(a.id, 15);
  assert.equal(r.ok, false, 'its slot is taken by the other delivery');
  assert.match(r.message, /already has 1 deliveries? booked for 1 door/);
  // an order is counted apart: its own doors
  const o = order(h, 30);
  o.eta = b.eta - 15 * MIN;
  o.spawnAt = b.spawnAt - 15 * MIN;
  assert.ok(h.cmd.rebookArrival(o.id, 15).ok, 'an order in a slot with a delivery: different doors');
});

test('the free changes, then the carrier fee, booked in the ledger; undo gives back the free change, never the fee', () => {
  const h = site();
  const allowed = freeAllowance(h.s);
  assert.equal(allowed, APPOINTMENTS.freePerDay, 'no logistics coordinators yet');
  const trucks: Truck[] = [];
  for (let i = 0; i < allowed + 1; i++) {
    const t = delivery(h, 30);
    t.eta += i * 15 * MIN;
    t.spawnAt += i * 15 * MIN;
    trucks.push(t);
  }
  const cash = h.s.economy.cash;
  for (let i = 0; i < allowed; i++) assert.ok(h.cmd.rebookArrival(trucks[i]!.id, 15).ok);
  assert.equal(freeLeft(h.s), 0);
  assert.equal(h.s.economy.cash, cash, 'free ones cost nothing');
  const paid = h.cmd.rebookArrival(trucks[allowed]!.id, 15);
  assert.ok(paid.ok, paid.message);
  assert.match(paid.message, /charged \$60/);
  assert.equal(h.s.economy.cash, cash - APPOINTMENTS.fee);
  assert.equal(h.s.economy.feesToday, APPOINTMENTS.fee);
  assert.equal(h.s.economy.ledger.at(-1)?.label, `Rebooking ${trucks[allowed]!.id}`);
  assert.equal(bookToday(h.s).charged, 1);
  // undo the paid one: back in its slot, the fee stays paid; undo a free one: the change comes back
  assert.ok(h.cmd.undoRebooking(trucks[allowed]!.id).ok);
  assert.equal(h.s.economy.cash, cash - APPOINTMENTS.fee);
  assert.ok(h.cmd.undoRebooking(trucks[0]!.id).ok);
  assert.equal(freeLeft(h.s), 1);
  assert.equal(trucks[0]!.appointment, undefined);
  assert.equal(h.cmd.undoRebooking(trucks[0]!.id).ok, false, 'nothing left to undo');
});

test('a logistics coordinator in the office adds free changes', () => {
  const h = site();
  const base = freeAllowance(h.s);
  const m = Object.values(h.s.staff)[0]!;
  const role = m.role;
  m.role = 'logistics';
  assert.equal(freeAllowance(h.s), base + APPOINTMENTS.perCoordinator);
  m.role = role;
});

test('a new day starts the free changes again; a booking moved across midnight keeps its identity and deadline', () => {
  const h = site();
  // to 23:40 on day 1
  h.run(DAY_SIM_SECONDS - 8 * 60 * MIN - 20 * MIN - h.s.time);
  const t = delivery(h, 30);
  const deadline = t.deadline;
  assert.ok(h.cmd.rebookArrival(t.id, 15).ok);
  assert.equal(bookToday(h.s).free, 1);
  assert.equal(t.deadline, deadline);
  h.run(60 * MIN);
  assert.equal(h.s.day, 2, 'past midnight');
  assert.equal(bookToday(h.s).free, 0, 'a new day: free changes again');
  assert.equal(h.s.trucks[t.id]?.spawned ?? true, true);
  assert.deepEqual(checkInvariants(h.s), []);
});

test('saved and loaded with a booking moved: the move, the free changes and undo carry over; an old save has none', () => {
  const h = site();
  const t = delivery(h, 34);
  assert.ok(h.cmd.rebookArrival(t.id, 30).ok);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS, [])));
  const back = restoreSave(file);
  assert.ok(back);
  const s2 = back.state;
  assert.equal(s2.trucks[t.id]!.eta, t.eta);
  assert.equal(s2.trucks[t.id]!.appointment?.bookedEta, t.appointment!.bookedEta);
  assert.equal(bookToday(s2).free, 1);
  const sim2 = new Simulation(s2);
  const cmd2 = createCommands(sim2);
  assert.ok(cmd2.undoRebooking(t.id).ok, 'undo after a load');
  assert.equal(s2.trucks[t.id]!.eta, t.appointment!.bookedEta);
  // a save from before the Dock schedule: no book, no appointments
  const old = JSON.parse(JSON.stringify(file));
  delete old.state.appointments;
  for (const tr of Object.values<Record<string, unknown>>(old.state.trucks)) delete tr.appointment;
  const loaded = restoreSave(old);
  assert.ok(loaded);
  assert.deepEqual(loaded.state.appointments, { day: 1, free: 0, charged: 0, fees: 0, later: 0, earlier: 0 });
  // a damaged appointment is dropped, the truck kept
  const bad = JSON.parse(JSON.stringify(file));
  bad.state.trucks[t.id].appointment = { bookedEta: 'x' };
  const fixed = restoreSave(bad);
  assert.ok(fixed?.state.trucks[t.id]);
  assert.equal(fixed?.state.trucks[t.id]?.appointment, undefined);
});

test('the same move at 1× and 8× gives the same game', () => {
  const make = () => {
    const sim = new Simulation(createInitialState({ tutorial: false, seed: 4242, start: 'classic' }));
    return { sim, cmd: createCommands(sim) };
  };
  // find a tick and a booking that can move a quarter-hour later
  const a = make();
  let at = -1;
  let id = '';
  while (a.sim.state.tick < 8000 && at < 0) {
    a.sim.tick();
    if (a.sim.state.time > 60) {
      const t = Object.values(a.sim.state.trucks).find((x) => checkMove(a.sim.state, x, 15).ok);
      if (t) {
        at = a.sim.state.tick;
        id = t.id;
      }
    }
  }
  assert.ok(at > 0, 'a booking that can move');
  assert.ok(a.cmd.rebookArrival(id, 15).ok);
  // the same at 8×: whole frames to just before that tick, single ticks to it, the move, then whole frames again
  const b = make();
  b.sim.speed = 8;
  while (b.sim.state.tick < at - 16) b.sim.advance(1 / 30);
  while (b.sim.state.tick < at) b.sim.tick();
  assert.ok(b.cmd.rebookArrival(id, 15).ok);
  while (b.sim.state.tick < 9000) b.sim.advance(1 / 30);
  while (a.sim.state.tick < b.sim.state.tick) a.sim.tick();
  a.sim.drainEffects();
  b.sim.drainEffects();
  assert.equal(fingerprint(b.sim.state), fingerprint(a.sim.state));
});
test('the door timeline: a conveyor door takes deliveries only, a queue grows with bunched arrivals, the spread plan helps and stays legal', () => {
  const h = site('unit');
  const conveyor = Object.values(h.s.docks).find((d) => d.conveyor === 'fitted');
  assert.ok(conveyor, 'the unit opens with a conveyor door');
  // four orders in one quarter-hour at one order door
  const orders: Truck[] = [];
  for (let i = 0; i < 4; i++) {
    const o = order(h, 30);
    o.eta = h.s.time + (30 + i) * MIN;
    o.spawnAt = o.eta - 3 * MIN;
    orders.push(o);
  }
  const tl = doorTimeline(h.s);
  for (const o of orders) assert.notEqual(tl.byId[o.id]?.dockId, conveyor.id, 'an order is never sent to the conveyor door');
  assert.ok(tl.waitTotal > 20, `bunched orders wait in the yard (${tl.waitTotal.toFixed(1)} min)`);
  // the planner moves a truck later only on a long expected wait with time to spare: give these orders slack windows
  for (const o of orders) {
    o.deadline = o.eta + 150 * MIN;
    const sh = h.s.shipments[o.shipmentId]!;
    sh.deadline = o.deadline + sh.transitTime;
  }
  const plan = planSpread(h.s);
  assert.ok(plan.moves.length > 0, 'a spread is proposed');
  assert.ok(plan.moves.length <= freeLeft(h.s), 'within the free changes');
  assert.ok(plan.after.waitTotal < plan.before.waitTotal - 5, 'it saves yard waiting');
  for (const e of plan.after.entries) {
    const was = plan.before.byId[e.truckId]!;
    assert.ok(e.start <= was.start + 2 * MIN + 1e-6, `${e.truckId} reaches its door no later`);
  }
  const before = JSON.stringify(h.s);
  planSpread(h.s, { paid: true });
  assert.equal(JSON.stringify(h.s), before, 'planning changes nothing');
  const r = h.cmd.applyArrivalPlan(plan.moves);
  assert.ok(r.ok, r.message);
  for (const m of plan.moves) assert.ok(h.s.trucks[m.truckId]!.appointment, `${m.truckId} was moved`);
  assert.deepEqual(checkInvariants(h.s), []);
  // applying it again finds nothing that may move the same way (the slots it filled, the limits)
  const again = h.cmd.applyArrivalPlan([{ truckId: 'TRK-0000', minutes: 15 }]);
  assert.equal(again.ok, false);
});

test('a moved delivery is judged against its first deadline when it is unloaded', () => {
  const h = site();
  const t = delivery(h, 30, 2);
  const deadline = t.deadline;
  assert.ok(h.cmd.rebookArrival(t.id, 45).ok);
  const sh = h.s.shipments[t.shipmentId]!;
  h.run(4 * 60 * MIN, () => sh.status === 'delivered');
  assert.equal(sh.status, 'delivered');
  assert.equal(sh.deadline, deadline, 'still the first deadline');
  assert.deepEqual(checkInvariants(h.s), []);
});

test('the site office state: a book from an earlier day reads as empty without the tick touching it', () => {
  const s: GameState = createInitialState({ tutorial: false, seed: 1 });
  s.appointments = { day: 1, free: 2, charged: 1, fees: 60, later: 3, earlier: 0 };
  s.day = 2;
  assert.deepEqual(bookToday(s), { day: 2, free: 0, charged: 0, fees: 0, later: 0, earlier: 0 });
  assert.equal(s.appointments.free, 2, 'the stored book is untouched until a change is made');
});
