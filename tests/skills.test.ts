import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { ROLES, SHIFT_IDS, SKILL, STAFF, TRAITS, TRAIT_BY_ID, memberWage, skillLevel, traitFor, wageRate } from '../src/game/config/staff';
import { isOfficeRole } from '../src/game/config/office';
import { checkerAt, doorPace, driverOf, gateFactor, members, operatorPace, trainingCost } from '../src/game/systems/staffSystem';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import type { GameState, StaffMember, StaffTraitId } from '../src/types/game';

const HOUR = 60 * SIM_SECONDS_PER_GAME_MINUTE;

const dayCrew = (s: GameState, role: StaffMember['role']) => members(s).filter((m) => m.shift === 'day' && m.role === role && !m.dismissed);

/** Give everyone a trait that does not change the pace of their work, and set their experience. */
function crewAs(s: GameState, xp: number, trait: StaffTraitId = 'quickLearner'): void {
  for (const m of members(s)) {
    m.trait = trait;
    m.xp = xp;
  }
}

/** Sim seconds the first inbound truck at a door takes to unload, once it is on the dock. */
function unloadTime(h: Harness): number {
  quiet(h.s);
  let id = '';
  let start = 0;
  h.run(900, () => {
    const t = id ? h.s.trucks[id] : Object.values(h.s.trucks).find((x) => x.direction === 'inbound' && x.status === 'unloading');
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

test('everyone has a trait for their role and shift, the same one every time', () => {
  const a = harness().s;
  const b = harness().s;
  for (const m of members(a)) {
    const def = TRAIT_BY_ID[m.trait];
    assert.ok(def, `${m.id} has a trait`);
    assert.ok(def.roles.includes(m.role), `${m.id}: ${def.label} suits a ${m.role}`);
    assert.ok(!def.shift || def.shift === m.shift, `${m.id}: ${def.label} is for the ${def.shift} shift`);
    assert.equal(b.staff[m.id]!.trait, m.trait, 'the same crew in every game with this seed');
  }
  // every trait turns up somewhere across many hires, and only where it belongs
  const seen = new Set<StaffTraitId>();
  for (let n = 1; n <= 600; n++) {
    for (const shift of SHIFT_IDS) {
      for (const role of ROLES) {
        const id = traitFor(7, n, role, shift);
        seen.add(id);
        assert.ok(TRAIT_BY_ID[id].roles.includes(role));
        if (id === 'nightOwl') assert.equal(shift, 'night');
        if (id === 'organiser') assert.ok(isOfficeRole(role), 'organisers work in the office');
      }
    }
  }
  assert.equal(seen.size, TRAITS.length);
});

test('experience comes from hours at the post, and a new level raises the pace and the pay', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  crewAs(s, 0);
  const op = driverOf(s, s.forklifts['FL-01']!)!;
  const offDuty = members(s).find((m) => m.shift === 'night')!;
  op.xp = SKILL.xpFor[1]! - 0.5;
  assert.equal(skillLevel(op.xp), 1);
  const rookiePay = memberWage(op);
  h.run(HOUR);
  assert.ok(op.xp >= SKILL.xpFor[1]! + 0.4, `an hour aboard counts (${op.xp.toFixed(2)} h)`);
  assert.equal(offDuty.xp, 0, 'nobody learns at home');
  assert.equal(skillLevel(op.xp), 2);
  assert.equal(memberWage(op), rookiePay + SKILL.payRise[1]!);
  assert.equal(operatorPace(s, s.forklifts['FL-01']!).drive, SKILL.pace[1]);
  assert.ok(s.notifications.some((n) => n.title === `${op.name} is now Skilled`), 'the promotion is announced');
});

test('quick learners and the training centre speed up experience', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  crewAs(s, 0, 'briskWalker');
  const [a, b] = dayCrew(s, 'operator');
  b!.trait = 'quickLearner';
  h.run(HOUR);
  assert.ok(Math.abs(b!.xp - 2 * a!.xp) < 0.05, `quick learner ${b!.xp.toFixed(2)} h against ${a!.xp.toFixed(2)} h`);
  s.upgrades.trainingCentre = 1;
  const before = a!.xp;
  h.run(HOUR);
  assert.ok(Math.abs(a!.xp - before - 1.5) < 0.05, `with the training centre an hour counts as 1.5 (${(a!.xp - before).toFixed(2)})`);
});

test('skilled operators unload a truck faster than rookies', () => {
  const rookie = harness();
  crewAs(rookie.s, 0);
  const expert = harness();
  crewAs(expert.s, SKILL.xpFor[2]!);
  const slow = unloadTime(rookie);
  const fast = unloadTime(expert);
  assert.ok(fast < slow * 0.93, `experts took ${fast.toFixed(0)} s, rookies ${slow.toFixed(0)} s`);
});

test('operator traits change driving, fork work and the battery', () => {
  const h = harness();
  const s = h.s;
  const f = s.forklifts['FL-01']!;
  const d = driverOf(s, f)!;
  d.xp = 0;
  d.trait = 'leadFoot';
  assert.deepEqual(operatorPace(s, f), { drive: 1.1, handling: 1, drain: 1.1 });
  d.trait = 'steadyHands';
  assert.deepEqual(operatorPace(s, f), { drive: 1, handling: 1.2, drain: 1 });
  d.trait = 'ecoDriver';
  assert.equal(operatorPace(s, f).drain, 0.75);
  // nobody aboard: the forklift as specified
  f.driverId = null;
  assert.deepEqual(operatorPace(s, f), { drive: 1, handling: 1, drain: 1 });
});

test('a quick or skilled dock checker speeds the pallets at their door', () => {
  const h = harness();
  const s = h.s;
  crewAs(s, 0);
  const c = checkerAt(s, 'D1')!;
  assert.ok(c, 'a checker stands at Dock 1');
  assert.equal(doorPace(s, 'D1'), 1);
  assert.equal(doorPace(s, 'D2'), 1, 'no checker, no help');
  c.trait = 'quickCounter';
  c.xp = SKILL.xpFor[2]!;
  assert.equal(doorPace(s, 'D1'), SKILL.pace[2]! * 1.2);
});

test('a fast or skilled gate clerk checks trucks in sooner', () => {
  const h = harness();
  const s = h.s;
  crewAs(s, 0);
  assert.equal(gateFactor(s), STAFF.gateOneClerk);
  const clerk = dayCrew(s, 'clerk')[0]!;
  clerk.trait = 'fastTypist';
  assert.equal(gateFactor(s), STAFF.gateOneClerk / 1.25);
  clerk.trait = 'quickLearner';
  clerk.xp = SKILL.xpFor[2]!;
  assert.equal(gateFactor(s), STAFF.gateOneClerk / SKILL.pace[2]!);
});

test('training costs cash and moves someone up a level, cheaper with the training centre', () => {
  const h = harness();
  const s = h.s;
  crewAs(s, 0);
  const m = dayCrew(s, 'checker')[0]!;
  const cash = s.economy.cash;
  assert.equal(trainingCost(s, m), SKILL.trainCost[1]);
  let r = h.cmd.trainStaff(m.id);
  assert.ok(r.ok, r.message);
  assert.equal(skillLevel(m.xp), 2);
  assert.equal(s.economy.cash, cash - SKILL.trainCost[1]!);
  assert.ok(s.economy.ledger.some((e) => e.label === `Training: ${m.name}`));
  s.upgrades.trainingCentre = 1;
  assert.equal(trainingCost(s, m), SKILL.trainCost[2]! * 0.75);
  r = h.cmd.trainStaff(m.id);
  assert.ok(r.ok, r.message);
  assert.equal(skillLevel(m.xp), 3);
  assert.equal(trainingCost(s, m), null);
  assert.equal(h.cmd.trainStaff(m.id).ok, false, 'an expert has nothing left to learn');
  // not without the cash
  const other = dayCrew(s, 'checker')[1]!;
  s.economy.cash = 100;
  assert.equal(h.cmd.trainStaff(other.id).ok, false);
  assert.equal(skillLevel(other.xp), 1);
});

test('a whole shift can be trained at once', () => {
  const h = harness();
  const s = h.s;
  crewAs(s, 0);
  const crew = members(s).filter((m) => m.shift === 'night');
  crew[0]!.xp = SKILL.xpFor[1]!;
  const total = crew.reduce((a, m) => a + trainingCost(s, m)!, 0);
  assert.equal(total, (crew.length - 1) * SKILL.trainCost[1]! + SKILL.trainCost[2]!);
  const cash = s.economy.cash;
  const r = h.cmd.trainShift('night');
  assert.ok(r.ok, r.message);
  assert.equal(s.economy.cash, cash - total);
  assert.equal(skillLevel(crew[0]!.xp), 3);
  assert.ok(crew.slice(1).every((m) => skillLevel(m.xp) === 2));
  assert.ok(members(s).filter((m) => m.shift === 'day').every((m) => skillLevel(m.xp) === 1), 'other shifts are untouched');
});

test('the second training centre level has new hires start skilled', () => {
  const h = harness();
  const s = h.s;
  crewAs(s, 0);
  s.upgrades.trainingCentre = 2;
  h.cmd.setStaffCount('evening', 'clerk', 2);
  const hired = members(s).filter((m) => m.shift === 'evening' && m.role === 'clerk').sort((a, b) => b.id.localeCompare(a.id))[0]!;
  assert.ok(skillLevel(hired.xp) >= 2, 'the new clerk is skilled');
});

test('cutting a shift keeps its most skilled people', () => {
  const h = harness();
  const s = h.s;
  crewAs(s, 0);
  const checkers = members(s).filter((m) => m.shift === 'evening' && m.role === 'checker');
  checkers[0]!.xp = SKILL.xpFor[2]!;
  checkers[1]!.xp = SKILL.xpFor[1]!;
  h.cmd.setStaffCount('evening', 'checker', 2);
  // the rookie is let go (and stays on the books at home for a day)
  const left = members(s).filter((m) => m.shift === 'evening' && m.role === 'checker' && !m.dismissed);
  assert.deepEqual(left.map((m) => m.id).sort(), [checkers[0]!.id, checkers[1]!.id].sort());
});

test('a save from before traits gives everyone the trait their staff number brings', () => {
  const h = harness();
  h.run(20);
  const expected = Object.fromEntries(members(h.s).map((m) => [m.id, m.trait]));
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as { version: number; state: { staff: Record<string, Record<string, unknown>> } };
  file.version = 6;
  for (const m of Object.values(file.state.staff)) {
    delete m.trait;
    delete m.xp;
  }
  const s = restoreSave(file)!.state;
  for (const m of members(s)) {
    assert.equal(m.trait, expected[m.id], `${m.id} keeps the trait their number brings`);
    assert.equal(m.xp, TRAIT_BY_ID[m.trait].startXp ?? 0);
  }
  // and it plays on
  const sim = new Simulation(s);
  for (let i = 0; i < 30 * 60; i++) sim.tick();
  assert.ok(members(sim.state).every((m) => Number.isFinite(m.xp)));
});

test('the roster prices each shift at what its people are paid', () => {
  const h = harness();
  const s = h.s;
  crewAs(s, 0);
  const night = members(s).filter((m) => m.shift === 'night');
  const rookies = night.reduce((a, m) => a + wageRate(m.role, 'night'), 0);
  night[0]!.xp = SKILL.xpFor[2]!;
  const expert = night.reduce((a, m) => a + memberWage(m), 0);
  assert.ok(Math.abs(expert - rookies - SKILL.payRise[2]! * 1.3) < 1e-9);
});
