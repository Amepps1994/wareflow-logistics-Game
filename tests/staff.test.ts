import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { FORKLIFT, SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { BREAK_SLOTS } from '../src/game/layout/walkways';
import { SKILL, STAFF, memberWage, nextShiftChange, shiftAt, wageRate } from '../src/game/config/staff';
import { canWork, checkerAt, clerksAtGate, crewed, driverOf, gateFactor, members, shiftWagePerHour } from '../src/game/systems/staffSystem';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { Network } from '../src/game/simulation/Network';
import { Simulation } from '../src/game/simulation/Simulation';
import { clockString } from '../src/utils/format';
import type { GameState } from '../src/types/game';
import { sendToCharger } from '../src/game/systems/forkliftSystem';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;
/** Sim time of a clock time on day 1 (a new game starts at 08:00). */
const at = (h: number, m = 0) => (h - 8) * HOUR + m * SIM_SECONDS_PER_GAME_MINUTE;

function onSite(s: GameState) {
  return members(s).filter((m) => m.status !== 'offsite');
}

/** No two people aboard one forklift, and every driver is the one on the forklift. */
function oneDriverEach(s: GameState): string | null {
  const aboard = new Map<string, string>();
  for (const m of members(s)) {
    if (m.post?.kind !== 'forklift' || (m.status !== 'working' && m.status !== 'handover')) continue;
    if (aboard.has(m.post.id)) return `${m.post.id}: ${aboard.get(m.post.id)} and ${m.id}`;
    aboard.set(m.post.id, m.id);
    if (s.forklifts[m.post.id]?.driverId !== m.id) return `${m.id} thinks they drive ${m.post.id}`;
  }
  return null;
}

test('shifts run 06–14, 14–22 and 22–06 with evening and night premiums', () => {
  assert.equal(shiftAt(at(6)), 'day');
  assert.equal(shiftAt(at(13, 59)), 'day');
  assert.equal(shiftAt(at(14)), 'evening');
  assert.equal(shiftAt(at(21, 59)), 'evening');
  assert.equal(shiftAt(at(22)), 'night');
  assert.equal(shiftAt(at(29, 59)), 'night'); // 05:59 next day
  assert.deepEqual(nextShiftChange(at(8)), { shift: 'evening', at: at(14) });
  assert.equal(wageRate('operator', 'evening'), wageRate('operator', 'day') * 1.1);
  assert.equal(wageRate('clerk', 'night'), wageRate('clerk', 'day') * 1.3);
});

test('a new game starts with the day crew at work', () => {
  const h = harness();
  const s = h.s;
  assert.equal(driverOf(s, s.forklifts['FL-01']!)?.name, 'Dana Brooks');
  assert.equal(driverOf(s, s.forklifts['FL-02']!)?.name, 'Leo Park');
  assert.ok(crewed(s, s.forklifts['FL-01']!) && crewed(s, s.forklifts['FL-02']!));
  assert.equal(clerksAtGate(s), 1);
  assert.ok(checkerAt(s, 'D1'), 'a checker stands at Dock 1, where a truck is loading');
  const here = onSite(s);
  assert.ok(here.every((m) => m.shift === 'day'));
  assert.equal(here.length, 2 + 3 + 1, 'two operators, a checker for each of the three doors, one clerk');
  assert.equal(members(s).length, 3 * 6, 'three crews on the payroll');
});

test('a forklift with nobody aboard takes no work and stays parked', () => {
  const h = harness();
  const s = h.s;
  assert.ok(h.cmd.setAutoCrew(false).ok);
  assert.ok(h.cmd.setStaffCount('day', 'operator', 1).ok);
  const f2 = s.forklifts['FL-02']!;
  // Leo finishes the job in hand, parks and goes home
  assert.ok(h.run(240, () => !crewed(s, f2)), 'FL-02 lost its operator');
  assert.equal(f2.operator, 'No operator');
  h.run(3);
  const x = f2.x;
  const z = f2.z;
  let jobs = 0;
  h.run(300, () => {
    if (f2.taskId) jobs++;
    return false;
  });
  assert.equal(jobs, 0, 'no jobs for an uncrewed forklift');
  assert.ok(Math.abs(f2.x - x) < 0.01 && Math.abs(f2.z - z) < 0.01, 'it did not move');
  assert.ok(!canWork(s, f2));
  assert.equal(h.cmd.forkliftCharge('FL-02').ok, false, 'orders need an operator');
  // FL-01 carries on
  assert.ok(crewed(s, s.forklifts['FL-01']!));
});

test('a forklift that finishes its charge with nobody aboard is free for the next operator', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  const f = s.forklifts['FL-01']!;
  f.battery = s.settings.chargeThreshold - 5;
  assert.ok(h.run(120, () => f.status === 'charging'), `plugged in (${f.status})`);
  // its operator climbs off mid-charge (a shift change, say) and waits in the break area; the charge ends before they are back
  const m = driverOf(s, f)!;
  f.driverId = null;
  f.operator = 'No operator';
  const seat = BREAK_SLOTS[0]!;
  Object.assign(m, { post: { kind: 'break', slot: 0 }, status: 'idle', path: [], speed: 0, indoor: true, x: seat.x, z: seat.z, prevX: seat.x, prevZ: seat.z });
  f.battery = FORKLIFT.chargeTarget - 0.1;
  // it used to keep its finished charge steps with nobody to clear them, so the operator beside it waited for good
  assert.ok(h.run(240, () => crewed(s, f)), `back aboard (${m.status}, steps ${f.stepIndex}/${f.steps.length})`);
  assert.equal(driverOf(s, f), m);
  assert.ok(h.run(10, () => !f.steps.length), 'its finished steps cleared');
});

/** Seconds from the first truck reversing onto a dock until it is unloaded. */
function unloadTime(h: Harness): number {
  quiet(h.s);
  let id = '';
  let start = 0;
  h.run(900, () => {
    const t = id ? h.s.trucks[id] : Object.values(h.s.trucks).find((x) => x.direction === 'inbound' && (x.status === 'unloading' || x.status === 'docking'));
    if (!t) return false;
    if (!id) {
      id = t.id;
      start = h.s.time;
    }
    return t.cargo.length === 0;
  });
  assert.ok(id, 'a truck unloaded');
  return h.s.time - start;
}

test('without a dock checker each pallet at the door takes about 50 game seconds longer', () => {
  const withChecker = unloadTime(harness());
  const h = harness();
  h.cmd.setStaffCount('day', 'checker', 0);
  h.run(1);
  const without = unloadTime(h);
  const pallets = 6;
  assert.ok(without - withChecker > pallets * STAFF.paperworkSeconds * 0.6, `unloading took ${without.toFixed(0)}s without a checker, ${withChecker.toFixed(0)}s with one`);
});

/** Make everyone a rookie with a trait that does not change the pace of their work. */
function rookies(s: GameState): void {
  for (const m of members(s)) {
    m.trait = 'quickLearner';
    m.xp = 0;
  }
}

test('gate clerks set the check-in speed: kiosk, one clerk, fast lane', () => {
  const h = harness();
  const s = h.s;
  rookies(s);
  assert.equal(gateFactor(s), 1);
  h.cmd.setStaffCount('day', 'clerk', 0);
  h.run(1);
  assert.equal(clerksAtGate(s), 0);
  assert.equal(gateFactor(s), STAFF.gateNoClerk);
  h.cmd.setStaffCount('day', 'clerk', 2);
  rookies(s);
  assert.ok(h.run(240, () => clerksAtGate(s) === 2), 'two clerks walked in to the gate');
  assert.equal(gateFactor(s), STAFF.gateTwoClerks);
});

test('at the shift change the evening crew takes over the forklifts without a gap in the work', () => {
  const h = harness();
  const s = h.s;
  h.run(at(13, 30));
  const dayDrivers = Object.values(s.forklifts).map((f) => f.driverId);
  let problem: string | null = null;
  let leftEarly = false;
  h.run(at(14, 40) - s.time, () => {
    problem ??= oneDriverEach(s);
    for (const m of members(s)) {
      // nobody from the day crew walks out of a forklift before its relief is beside it
      if (m.shift === 'day' && m.role === 'operator' && m.status === 'leaving' && s.time < at(14)) leftEarly = true;
    }
    return false;
  });
  assert.equal(problem, null);
  assert.ok(!leftEarly, 'nobody left before 14:00');
  for (const f of Object.values(s.forklifts)) {
    const d = driverOf(s, f);
    assert.ok(d && d.shift === 'evening', `${f.id} is driven by the evening crew at ${clockString(s.time)}`);
    assert.ok(!dayDrivers.includes(d.id));
  }
  assert.ok(onSite(s).every((m) => m.shift === 'evening' || m.status === 'leaving'), 'the day crew has gone home');
  const moves = Object.values(s.forklifts).reduce((a, f) => a + f.movesToday, 0);
  h.run(HOUR);
  assert.ok(Object.values(s.forklifts).reduce((a, f) => a + f.movesToday, 0) > moves, 'work goes on');
});

test('wages are paid by the hour for the people on site', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  h.run(HOUR / 2);
  const before = s.staffing.wagesToday;
  h.run(HOUR);
  const paid = s.staffing.wagesToday - before;
  const expected = onSite(s).reduce((a, m) => a + memberWage(m), 0);
  assert.ok(Math.abs(paid - expected) < 1, `paid $${paid.toFixed(2)}, expected $${expected}`);
  assert.equal(expected, shiftWagePerHour(s, 'day'), 'only the day crew is paid at 09:00');
  assert.ok(s.economy.ledger.some((e) => e.label === 'Wages'));
});

test('buying a forklift brings an operator in to drive it', () => {
  const h = harness();
  const s = h.s;
  s.economy.cash += 50000;
  s.progress.level = 5;
  const r = h.cmd.purchaseUpgrade('buyForklift');
  assert.ok(r.ok, r.message);
  const f3 = s.forklifts['FL-03']!;
  assert.ok(!crewed(s, f3));
  // the new operator walks in from the car park (about ten game minutes) and climbs aboard
  assert.ok(h.run(15 * SIM_SECONDS_PER_GAME_MINUTE, () => crewed(s, f3)), 'an operator walked in and climbed aboard within a quarter of an hour');
  assert.equal(driverOf(s, f3)?.shift, 'day');
});

test('a save from before staff existed gets the crew of the shift on duty', () => {
  const h = harness();
  h.run(20);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as { state: Record<string, unknown> & { forklifts: Record<string, Record<string, unknown>> } };
  delete file.state.staff;
  delete file.state.staffing;
  for (const f of Object.values(file.state.forklifts)) delete f.driverId;
  const s = restoreSave(file)!.state;
  for (const f of Object.values(s.forklifts)) assert.ok(crewed(s, f), `${f.id} crewed`);
  assert.equal(clerksAtGate(s), 1);
  assert.equal(s.staffing.roster.counts.night.checker, 3);
  // and it plays on
  const sim = new Simulation(s);
  for (let i = 0; i < 30 * 60; i++) sim.tick();
  assert.ok(Object.values(sim.state.forklifts).every((f) => crewed(sim.state, f)));
});

test('a newly opened site starts with its crew at work', () => {
  const h = harness();
  const s = h.s;
  s.progress.level = 2;
  s.economy.cash = 100000;
  const net = new Network([s]);
  const r = net.openSite('riverside');
  assert.ok(r.ok, r.message);
  const rs = net.sites.get('riverside')!.state;
  assert.ok(Object.values(rs.forklifts).every((f) => crewed(rs, f)));
  assert.equal(clerksAtGate(rs), 1);
  assert.equal(rs.staffing.roster.counts.day.checker, Object.keys(rs.docks).length, 'a checker for each of its doors');
});

test('cutting an off-duty shift keeps the people on the books; enlarging it again brings back the most experienced, not a rookie', () => {
  const h = harness();
  const s = h.s;
  // 08:00: the evening crew is at home, all rookies
  const evening = () => members(s).filter((m) => m.shift === 'evening' && m.role === 'checker').sort((a, b) => a.id.localeCompare(b.id));
  const [first, second, third] = evening();
  assert.equal(evening().length, 3);
  assert.ok(evening().every((m) => m.status === 'offsite'));
  for (const m of evening()) m.xp = 0;
  const payroll = members(s).length;
  const seq = s.staffing.seq;
  assert.ok(h.cmd.setStaffCount('evening', 'checker', 1).ok);
  // the two newest were let go, but nobody was struck off
  assert.deepEqual(evening().filter((m) => m.dismissed).map((m) => m.id), [second!.id, third!.id]);
  assert.ok(!first!.dismissed);
  assert.equal(second!.dismissedAt, s.time);
  assert.equal(members(s).length, payroll);
  h.run(60);
  assert.ok(evening().every((m) => m.status === 'offsite'), 'nobody was called in');
  // one more: the expert among those let go comes back, nobody new is hired
  third!.xp = SKILL.xpFor[2]!;
  assert.ok(h.cmd.setStaffCount('evening', 'checker', 2).ok);
  assert.ok(!third!.dismissed && third!.dismissedAt < 0, `${third!.name} is back on the roster`);
  assert.ok(second!.dismissed);
  assert.equal(s.staffing.seq, seq, 'nobody new was hired');
  assert.equal(members(s).length, payroll);
  // and it is those two who walk in for the evening shift
  h.run(at(14, 30) - s.time);
  assert.deepEqual(
    evening()
      .filter((m) => m.status !== 'offsite')
      .map((m) => m.id),
    [first!.id, third!.id],
  );
});

test('someone let go on duty goes home, stays on the books and is called back if the count goes up again', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  assert.ok(h.cmd.setStaffCount('day', 'checker', 2).ok);
  const gone = members(s).find((m) => m.shift === 'day' && m.role === 'checker' && m.dismissed)!;
  assert.ok(gone, 'one checker was let go');
  assert.ok(h.run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => gone.status === 'offsite'), 'they walked home');
  assert.equal(s.staff[gone.id], gone, 'still on the books');
  assert.ok(gone.dismissed);
  assert.ok(h.cmd.setStaffCount('day', 'checker', 3).ok);
  assert.ok(!gone.dismissed);
  // the same person walks back in (and waits in the break area until a door needs them)
  assert.ok(h.run(20 * SIM_SECONDS_PER_GAME_MINUTE, () => gone.status !== 'offsite'), 'the same person came back');
  assert.ok(gone.onSiteSince >= 0 && members(s).filter((m) => m.shift === 'day' && m.role === 'checker' && !m.dismissed).length === 3);
});

test('someone let go is struck off after a day at home', () => {
  const h = harness();
  const s = h.s;
  assert.ok(h.cmd.setStaffCount('night', 'clerk', 0).ok);
  const m = members(s).find((x) => x.shift === 'night' && x.role === 'clerk')!;
  assert.ok(m.dismissed && m.status === 'offsite');
  h.run(HOUR);
  assert.equal(s.staff[m.id], m, 'still on the books an hour later');
  m.dismissedAt -= STAFF.rehireHours * HOUR; // let go a day ago
  h.run(1);
  assert.equal(s.staff[m.id], undefined, 'struck off');
  assert.ok(!members(s).includes(m));
  // a save from before people let go stayed on the books loads with nobody let go, and someone let go in it
  // (still walking out) gets the same day of grace from the moment it loads
  const file = JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))) as { state: { time: number; staff: Record<string, Record<string, unknown>> } };
  for (const v of Object.values(file.state.staff)) delete v.dismissedAt;
  const leaving = Object.values(file.state.staff)[0]!;
  leaving.dismissed = true;
  const restored = restoreSave(file)!.state;
  for (const v of Object.values(restored.staff)) assert.equal(v.dismissedAt, v.dismissed ? file.state.time : -1, v.name);
  assert.ok(Object.values(restored.staff).some((v) => v.dismissed), 'the one walking out is still on the books');
});

test('a forklift nobody drives on the next shift is unplugged and parked at the change, so the chargers stay free for the crew', () => {
  // with crews set by hand, one evening operator for the two forklifts: one forklift stands without an operator all evening
  const h = harness();
  const s = h.s;
  quiet(s);
  assert.ok(h.cmd.setAutoCrew(false).ok);
  assert.ok(h.cmd.setStaffCount('evening', 'operator', 1).ok);
  h.run(at(13, 40));
  // both day drivers plug in near the end of the shift, one mid-charge at the change
  const [a, b] = Object.values(s.forklifts);
  const chargers = Object.keys(s.chargers);
  assert.ok(a && b && chargers.length >= 2, 'the set-up: two forklifts and two chargers');
  a.battery = 50;
  b.battery = 95;
  assert.ok(sendToCharger(h.ctx(), a, chargers[0]!), 'plugged in');
  assert.ok(sendToCharger(h.ctx(), b, chargers[1]!), 'plugged in');
  h.run(at(15) - s.time);
  const idle = Object.values(s.forklifts).filter((f) => !crewed(s, f));
  assert.equal(idle.length, 1, 'one forklift without an operator this evening');
  const f = idle[0]!;
  // it used to stay plugged in all shift with nobody to drive it off
  assert.equal(f.chargerId, null, `${f.id} is off the charger`);
  assert.ok(Object.values(s.chargers).every((c) => c.forkliftId !== f.id), 'no charger booked for it');
  assert.ok(f.parkedAt, `${f.id} parked in a bay`);
  // a charge that was under way at the change was finished first
  assert.ok(f.battery >= 90, `${f.id} at ${Math.round(f.battery)}%`);
  // the operator on shift has the chargers to themselves
  for (const c of Object.values(s.chargers)) if (c.forkliftId) assert.ok(crewed(s, s.forklifts[c.forkliftId]!), `${c.id} held by a crewed forklift`);
});

test('a forklift with relief coming is handed over at the charger, as before', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  h.run(at(13, 40));
  const f = Object.values(s.forklifts)[0]!;
  const c = Object.keys(s.chargers)[0]!;
  f.battery = 50;
  assert.ok(sendToCharger(h.ctx(), f, c));
  h.run(at(14, 40) - s.time);
  assert.equal(driverOf(s, f)?.shift, 'evening', 'the evening operator took it over');
});
