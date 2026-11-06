/**
 * Spare forklifts with nowhere to park (forkliftSystem's standBySteps): with every parking bay and charger taken, a
 * forklift that comes to rest on another one on the cross aisle stands by at the nearest legal spot instead (clear of
 * the lane mouths, room ahead to pull forward, nobody there); one alone stays where it is; a bay is never claimed by two.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import { makeContext } from '../src/game/simulation/context';
import { getLayout, INTERIOR } from '../src/game/layout/siteLayout';
import { FORKLIFT, TICK } from '../src/game/config/balance';
import { standBySteps } from '../src/game/systems/forkliftSystem';
import { canHoldHere } from '../src/game/systems/taskSystem';
import { checkInvariants, footprintsOverlap } from './invariants';
import { quiet } from './harness';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import type { Forklift } from '../src/types/game';
import { crewed } from '../src/game/systems/staffSystem';

/** Regional with ten forklifts, quiet, every bay and charger taken by a forklift standing in it, and two left over. */
function crowdedRegional() {
  const base = createInitialState({ tutorial: false, seed: 1000 });
  const sim = new Simulation(createSiteState('regional', { seed: 1000, time: 0, tick: 0, day: 1, cash: 400000, reputation: 80, progress: { ...base.progress, level: 4 } }));
  const cmd = createCommands(sim);
  for (let k = 0; k < 6; k++) assert.ok(cmd.purchaseUpgrade('buyForklift').ok);
  const s = sim.state;
  // the day shift's operators aboard, then no new work: the jobs in hand finish and the forklifts stand idle
  quiet(s);
  for (let i = 0; i < Math.round(1800 / TICK); i++) {
    sim.tick();
    if (i % 60 === 0) sim.drainEffects();
    if (s.time > 60 && !Object.keys(s.tasks).length && Object.values(s.forklifts).every((f) => !f.carried && !f.locks.length && !f.steps.length)) break;
  }
  assert.equal(Object.keys(s.tasks).length, 0, 'the set-up: the work in hand is done');
  const L = getLayout(s);
  // the two left over have drivers (one without would stay where it is, as a parked forklift does)
  const fl = Object.values(s.forklifts).sort((a, b) => Number(crewed(s, a)) - Number(crewed(s, b)) || (a.id < b.id ? -1 : 1));
  assert.ok(crewed(s, fl[fl.length - 1]!) && crewed(s, fl[fl.length - 2]!), 'the set-up: two crewed forklifts');
  const still = (f: Forklift, x: number, z: number, heading: number) =>
    Object.assign(f, { x, z, prevX: x, prevZ: z, heading, prevHeading: heading, speed: 0, steps: [], stepIndex: 0, stepProgress: 0, taskId: null, locks: [], waitingFor: null, battery: 95, manual: false, holdX: null });
  let k = 0;
  for (const p of L.parkSpots) {
    const f = fl[k++]!;
    still(f, p.x, p.z, -Math.PI / 2);
    Object.assign(f, { parked: Math.abs(p.z - INTERIOR.crossZ), parkedAt: `P:${p.x}`, chargerId: null });
  }
  for (const c of L.chargers) {
    const f = fl[k++]!;
    still(f, c.x, c.z, c.heading);
    Object.assign(f, { parked: 0, parkedAt: null, chargerId: c.id });
    s.chargers[c.id]!.forkliftId = f.id;
  }
  const [a, b] = [fl[fl.length - 2]!, fl[fl.length - 1]!];
  assert.equal(k, fl.length - 2, 'the set-up: ten forklifts, eight places');
  // both came to rest at the first spot clear of the mouths going east, the dead end of the aisle (as in the traffic
  // check): past the cold room's door at the hub's longer aisle, by the east wall of the classic building
  const z = INTERIOR.crossZ + FORKLIFT.laneOffset;
  const X = L.hub ? 30.0 : -2.6;
  still(a, X, z, 0);
  still(b, X - 0.05, z, 0);
  Object.assign(a, { parked: 0, parkedAt: null, chargerId: null, idleSince: s.time });
  Object.assign(b, { parked: 0, parkedAt: null, chargerId: null, idleSince: s.time });
  return { sim, s, L, a, b, X };
}

test('a forklift standing on another, with no bay or charger free, stands by at a legal spot of its own', () => {
  const { sim, s, L, a, b, X } = crowdedRegional();
  assert.ok(footprintsOverlap(a, b), 'the set-up: the two stand inside each other');
  const steps = standBySteps(makeContext(s, sim.effects, TICK), a, Object.values(s.forklifts));
  assert.ok(steps?.length, 'it has somewhere to go');
  // and in play: a few seconds later they stand apart, at places a forklift may wait, and nothing else moved
  for (let i = 0; i < Math.round(20 / TICK); i++) sim.tick();
  assert.ok(!footprintsOverlap(a, b), 'no longer inside each other');
  const moved = [a, b].find((f) => Math.abs(f.x - X) > 0.5)!;
  assert.ok(moved && canHoldHere(L, moved), 'the one that moved waits square to the aisle, clear of the lane mouths');
  assert.ok(!moved.steps.length || !moved.taskId, 'it moved to stand by, not on a job');
  for (const f of Object.values(s.forklifts)) for (const o of Object.values(s.forklifts)) if (f !== o) assert.ok(!footprintsOverlap(f, o) || (f !== a && f !== b && o !== a && o !== b), `${f.id} and ${o.id} apart`);
  assert.deepEqual(checkInvariants(s), []);
  // a bay is booked by one forklift at most
  const booked = Object.values(s.forklifts).map((f) => f.parkedAt).filter((p): p is string => !!p);
  assert.equal(new Set(booked).size, booked.length);
});

test('a forklift alone where its job left it stays there; a reload does not move it', () => {
  const { sim, s, a, b, X } = crowdedRegional();
  // the other one is away on the far side of the building
  Object.assign(b, { x: -33.8, prevX: -33.8 });
  assert.equal(standBySteps(makeContext(s, sim.effects, TICK), a, Object.values(s.forklifts)), null);
  for (let i = 0; i < Math.round(5 / TICK); i++) sim.tick();
  assert.ok(Math.abs(a.x - X) < 0.05 && !a.steps.length, 'it stays put');
  const loaded = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))));
  assert.ok(loaded);
  const again = loaded.state.forklifts[a.id]!;
  assert.equal(again.x, a.x);
  assert.equal(again.z, a.z);
});

test('a forklift left idle inside a lane, holding it, with no bay or charger free, drives out and lets the lane go', () => {
  const { sim, s, L, a, b } = crowdedRegional();
  Object.assign(b, { x: -33.8, prevX: -33.8 });
  // its job was handed back while it stood in aisle 3 (as a forklift waiting there for a shut lane does)
  const node = Object.values(L.nodes)
    .filter((n) => n.zone === 'aisle:A3')
    .sort((p, q) => p.z - q.z)[0]!;
  Object.assign(a, { x: node.x, z: node.z, prevX: node.x, prevZ: node.z, heading: -Math.PI / 2, prevHeading: -Math.PI / 2, locks: ['aisle:A3'] });
  s.locks['aisle:A3'] = a.id;
  assert.ok(standBySteps(makeContext(s, sim.effects, TICK), a, Object.values(s.forklifts))?.length, 'it has somewhere to go');
  for (let i = 0; i < Math.round(40 / TICK); i++) sim.tick();
  assert.equal(s.locks['aisle:A3'], undefined, 'the aisle is free again');
  assert.deepEqual(a.locks, []);
  assert.ok(canHoldHere(L, a), 'it stands by on the cross aisle, clear of the lane mouths');
  assert.deepEqual(checkInvariants(s), []);
});
