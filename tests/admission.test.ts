/**
 * Dispatch admission: a lane takes work for as many forklifts as it can (the one inside it and one on its way or
 * queueing at its mouth); further jobs for it wait in the list, saying why, while the spare forklifts take other work.
 * A lane shut by a forklift broken down inside it takes none, and one queueing for it without a pallet hands its job
 * back. A charger's bay with a forklift standing in it is not free, booked or not.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, fillRacks, type Harness } from './harness';
import { checkInvariants } from './invariants';
import { LANE_ADMIT, laneClaims, laneHold, plannedLanes } from '../src/game/systems/taskSystem';
import { freeCharger, sendToCharger } from '../src/game/systems/forkliftSystem';
import { breakDown } from '../src/game/systems/eventSystem';
import { createPallet, createTask } from '../src/game/entities/factories';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import type { Forklift, Pallet, Task } from '../src/types/game';

/** Three crewed forklifts at Southfield standing idle, no other work, no new work coming in. */
function threeIdle(): Harness {
  const h = harness({ tutorial: true, seed: 11 });
  quiet(h.s);
  h.cmd.skipTutorial();
  h.s.economy.cash += 60000;
  h.cmd.purchaseUpgrade('buyForklift');
  assert.ok(h.run(400, () => Object.values(h.s.forklifts).every((f) => f.driverId && h.s.staff[f.driverId]?.status === 'working')), 'all three forklifts crewed');
  h.cmd.setAutopilot(false);
  assert.ok(h.run(600, () => Object.values(h.s.forklifts).every((f) => !f.taskId) && !Object.values(h.s.trucks).some((t) => t.assignedDock)), 'the opening truck done');
  for (const k of Object.values(h.s.tasks)) delete h.s.tasks[k.id];
  for (const p of Object.values(h.s.pallets)) p.taskId = null;
  return h;
}

/** Pallets in the racks of one aisle, and a recount job for each of `n` of them (a forklift drives in and scans it). */
function recounts(h: Harness, aisle: string, n: number): Task[] {
  const L = h.L();
  const inAisle = (p: Pallet) => p.loc.kind === 'slot' && L.nodes[L.slots[p.loc.slotId]!.node]?.zone === aisle;
  fillRacks(h);
  const pallets = Object.values(h.s.pallets)
    .filter((p) => inAisle(p) && !p.taskId)
    .slice(0, n);
  assert.equal(pallets.length, n, `${n} pallets in ${aisle}`);
  return pallets.map((p) => {
    const at = { kind: 'slot' as const, slotId: p.loc.kind === 'slot' ? p.loc.slotId : '' };
    return createTask(h.s, 'recount', at, at, { palletId: p.id, priority: 66 });
  });
}

/** Forklifts in `zone` or with it still to queue for. */
const claiming = (h: Harness, zone: string) => Object.values(h.s.forklifts).filter((f) => f.locks.includes(zone) || plannedLanes(f).includes(zone)).length;

test('a forklift plans the lanes it still has to queue for, once each, and the claims count the one inside too', () => {
  const h = harness();
  const f = h.s.forklifts['FL-01']!;
  const o = h.s.forklifts['FL-02']!;
  f.steps = [
    { op: 'drive', path: [{ x: 0, z: 0 }, { x: 1, z: 0 }] },
    { op: 'acquire', zone: 'aisle:A1', wait: { x: 0, z: 0 } },
    { op: 'release', zone: 'aisle:A1' },
    { op: 'acquire', zone: 'dock:D2', wait: { x: 0, z: 0 } },
    { op: 'acquire', zone: 'aisle:A1', wait: { x: 0, z: 0 } },
  ];
  f.stepIndex = 0;
  f.locks = [];
  assert.deepEqual(plannedLanes(f), ['aisle:A1', 'dock:D2']);
  // one it already holds is not ahead of it
  f.locks = ['aisle:A1'];
  assert.deepEqual(plannedLanes(f), ['dock:D2']);
  f.locks = [];
  h.s.locks = { 'aisle:A1': o.id };
  o.locks = ['aisle:A1'];
  o.steps = [];
  const claims = laneClaims(h.s);
  assert.equal(claims['aisle:A1'], 2, 'the one inside and the one on its way');
  assert.equal(claims['dock:D2'], 1);
});

test(`three recounts in one aisle: never more than ${LANE_ADMIT} forklifts on it at once, the third job says why it waits, and all three get done`, () => {
  const h = threeIdle();
  const jobs = recounts(h, 'aisle:A1', 3);
  let most = 0;
  let held: string | null = null;
  const done = h.run(900, () => {
    most = Math.max(most, claiming(h, 'aisle:A1'));
    for (const t of jobs) if (h.s.tasks[t.id]?.heldBy === 'aisle:A1' && !held) held = h.s.tasks[t.id]!.blockedReason;
    return jobs.every((t) => !h.s.tasks[t.id]);
  });
  assert.ok(done, 'all three recounts done');
  assert.ok(most <= LANE_ADMIT, `at most ${LANE_ADMIT} forklifts in or heading for the aisle (saw ${most})`);
  assert.ok(held, 'a job was held back while the aisle was full');
  assert.match(held, /^Aisle 1 has 2 forklifts in it or on their way, all it takes at once: the job starts when one is through$/);
  assert.deepEqual(checkInvariants(h.s), []);
});

test("a player's own order is not held back by the stricter rule: it goes while the lane has room to queue", () => {
  const h = threeIdle();
  const [a, b] = recounts(h, 'aisle:A1', 2);
  assert.ok(h.run(2, () => [a, b].every((t) => h.s.tasks[t!.id]?.status === 'active')), 'two jobs under way');
  // the aisle has its two (both still on their way): an automatic job would wait, the player's order for the free forklift goes
  const free = Object.values(h.s.forklifts).find((f) => !f.taskId)!;
  const [auto] = recounts(h, 'aisle:A1', 1);
  const [mine] = recounts(h, 'aisle:A1', 1);
  Object.assign(h.s.tasks[mine!.id]!, { manual: true, forkliftId: free.id });
  h.run(1);
  assert.equal(h.s.tasks[mine!.id]?.status, 'active', "the player's order started");
  assert.equal(h.s.tasks[mine!.id]?.heldBy, undefined);
  assert.equal(h.s.tasks[auto!.id]?.status, 'pending');
  assert.equal(h.s.tasks[auto!.id]?.heldBy, 'aisle:A1');
});

test('a lane shut by a breakdown takes no work, and one queueing for it with no pallet aboard hands its job back and is free for other work', () => {
  const h = threeIdle();
  const [first, second] = recounts(h, 'aisle:A1', 2);
  // the first forklift drives into the aisle and the second queues for it
  let inside: Forklift | undefined;
  let queued: Forklift | undefined;
  assert.ok(
    h.run(120, () => {
      inside = Object.values(h.s.forklifts).find((f) => h.s.locks['aisle:A1'] === f.id && f.taskId === first!.id && f.z < -27);
      queued = Object.values(h.s.forklifts).find((f) => f.taskId === second!.id && f.waitingFor === 'aisle:A1');
      return !!inside && !!queued;
    }),
    'one in the aisle, one queueing for it',
  );
  breakDown(h.ctx(), inside!, 90);
  const third = recounts(h, 'aisle:A1', 3)[2]!;
  h.run(3);
  // the queueing one has let its job go and stands free; both jobs wait in the list, saying why
  assert.equal(queued!.taskId, null, 'the queueing forklift handed its job back');
  assert.equal(h.s.tasks[second!.id]?.status, 'pending');
  for (const t of [first!, second!, third]) {
    const k = h.s.tasks[t.id]!;
    assert.equal(k.status, 'pending');
    assert.equal(k.heldBy, 'aisle:A1');
    assert.match(k.blockedReason, new RegExp(`^Aisle 1 is shut: ${inside!.id} has broken down in it \\(back in service at \\d\\d:\\d\\d\\)$`));
  }
  // once repaired and out of the aisle the jobs go again, and all get done
  assert.ok(h.run(1200, () => [first, second, third].every((t) => !h.s.tasks[t!.id])), 'all three done after the repair');
  assert.deepEqual(checkInvariants(h.s), []);
});

test('a job held back by a full lane loads from a save held back the same way, and the run carries on identically', () => {
  const h = threeIdle();
  recounts(h, 'aisle:A1', 3);
  assert.ok(h.run(60, () => Object.values(h.s.tasks).some((t) => t.heldBy)), 'a job held back');
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  const loaded = restoreSave(file)!;
  assert.ok(loaded, 'the save loads');
  const copy = new Simulation(loaded.state);
  assert.deepEqual(
    Object.values(copy.state.tasks).map((t) => [t.id, t.heldBy ?? null, t.blockedReason]),
    Object.values(h.s.tasks).map((t) => [t.id, t.heldBy ?? null, t.blockedReason]),
  );
  for (let i = 0; i < 30 * 120; i++) {
    h.sim.tick();
    copy.tick();
  }
  assert.equal(JSON.stringify(copy.state.forklifts), JSON.stringify(h.s.forklifts));
  assert.equal(JSON.stringify(copy.state.tasks), JSON.stringify(h.s.tasks));
});

test('a save from before held jobs (no heldBy on its jobs) loads, and its jobs are judged afresh', () => {
  const h = threeIdle();
  recounts(h, 'aisle:A1', 3);
  assert.ok(h.run(60, () => Object.values(h.s.tasks).some((t) => t.heldBy)));
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  // as 1.9 wrote it: no heldBy, and the old lane rule left no reason on the job
  for (const t of Object.values(file.state.tasks as Record<string, Task>)) {
    delete t.heldBy;
    t.blockedReason = '';
  }
  const loaded = restoreSave(file)!;
  assert.ok(loaded, 'the save loads');
  const sim = new Simulation(loaded.state);
  for (let i = 0; i < 12; i++) sim.tick();
  assert.ok(Object.values(sim.state.tasks).some((t) => t.heldBy === 'aisle:A1' && /Aisle 1 has 2 forklifts/.test(t.blockedReason)), 'held again, with its reason');
});

test('busy Regional traffic with ten forklifts runs the same tick for tick at 1x and at 8x', () => {
  const make = () => {
    const base = createInitialState({ tutorial: false, seed: 1000 });
    const sim = new Simulation(createSiteState('regional', { seed: 1000, time: 0, tick: 0, day: 1, cash: 400000, reputation: 80, progress: { ...base.progress, level: 4 } }));
    const cmd = createCommands(sim);
    for (let k = 0; k < 6; k++) assert.ok(cmd.purchaseUpgrade('buyForklift').ok);
    return { sim, cmd };
  };
  const slow = make();
  const fast = make();
  slow.sim.speed = 1;
  fast.sim.speed = 8;
  // 120 sim seconds: 60 fps for 120 s at 1x, for 15 s at 8x (four ticks a frame)
  for (let i = 0; i < 60 * 120; i++) slow.sim.advance(1 / 60);
  for (let i = 0; i < 60 * 15; i++) fast.sim.advance(1 / 60);
  assert.equal(fast.sim.state.tick, slow.sim.state.tick);
  assert.ok(Object.values(slow.sim.state.tasks).some((t) => t.status === 'active'), 'the forklifts are at work');
  assert.equal(JSON.stringify(fast.sim.state.forklifts), JSON.stringify(slow.sim.state.forklifts));
  assert.equal(JSON.stringify(fast.sim.state.tasks), JSON.stringify(slow.sim.state.tasks));
});

test("a charger's bay with a forklift standing in it is not free, booked or not; its own bay is free to that forklift", () => {
  const h = harness();
  quiet(h.s);
  const L = h.L();
  const c = L.chargers[0]!;
  const f = h.s.forklifts['FL-01']!;
  const o = h.s.forklifts['FL-02']!;
  for (const st of Object.values(h.s.chargers)) st.forkliftId = null;
  for (const k of Object.values(h.s.forklifts)) k.chargerId = null;
  // FL-02 stands in the first charger's bay without a booking (its driver went home after a job let the charger go)
  Object.assign(o, { x: c.x, z: c.z, heading: c.heading, steps: [], parkedAt: null });
  f.steps = [];
  const ctx = h.ctx();
  assert.notEqual(freeCharger(ctx, f), c.id);
  assert.equal(sendToCharger(ctx, f, c.id), false, 'not sent into the occupied bay');
  assert.equal(h.s.chargers[c.id]!.forkliftId, null);
  assert.equal(freeCharger(ctx, o), c.id, 'the one standing in it may charge there');
});

test("work for a truck at its door goes while its own door's lane has room to queue; other work for that lane waits for the stricter rule", () => {
  // 1.10 held a docked truck's own loads back once two forklifts were in or heading for its door's lane on any errand
  // (picks into that door's staging lane for later orders, put-aways out of it): at a grown site's evening peak the
  // trucks stood at their doors, the next ones found no free door, and reputation fell from about 80 to under 40 in an
  // evening (sim:career seeds 1, 42, 555, 777; on 1.9.0 and with this rule all ended at 82-92)
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2206']!;
  assert.equal(t.assignedDock, 'D1', 'the set-up: TRK-2206 loading at Dock 1');
  const load = Object.values(h.s.tasks).find((k) => k.truckId === t.id && k.type === 'load')!;
  Object.assign(load, { status: 'pending', forkliftId: null });
  for (const f of Object.values(h.s.forklifts)) Object.assign(f, { taskId: null, steps: [], locks: [], waitingFor: null });
  h.s.locks = {};
  h.s.lockQueue = {};
  // a pallet in Dock 1's staging lane with no order: its put-away is ordinary work for that lane
  const stage = h.L().docks[0]!.stageSlots.find((id) => !h.s.slots[id]!.palletId && !h.s.slots[id]!.reservedBy)!;
  const p = createPallet(h.s, 'BX-M', { kind: 'slot', slotId: stage });
  h.s.slots[stage]!.palletId = p.id;
  const away = createTask(h.s, 'putaway', { kind: 'slot', slotId: stage }, { kind: 'storage' }, { palletId: p.id, priority: 42 });
  const ctx = h.ctx();
  // two forklifts in or on their way to Dock 1's lane, nobody queueing there yet
  const claims = { 'dock:D1': LANE_ADMIT };
  assert.equal(laneHold(ctx, claims, load), null, "the truck's own load goes");
  assert.equal(laneHold(ctx, claims, away)?.zone, 'dock:D1', 'the put-away waits');
  // one forklift inside and another queueing at the mouth: the load waits too (as a player's own order would)
  const [a, b] = Object.values(h.s.forklifts);
  h.s.locks['dock:D1'] = a!.id;
  a!.locks = ['dock:D1'];
  h.s.lockQueue['dock:D1'] = [b!.id];
  b!.waitingFor = 'dock:D1';
  assert.match(laneHold(ctx, claims, load)?.why ?? '', /^Dock 1's lane has a forklift in it and another queueing: the job starts when one is through$/);
  // a pick going straight onto a docked truck from a full aisle still waits: only its own door's lane is eased
  assert.equal(laneHold(ctx, { 'aisle:A1': LANE_ADMIT }, { ...load, type: 'pick', truckId: t.id, from: { kind: 'slot', slotId: h.L().rackSlotIds.find((id) => h.L().nodes[h.L().slots[id]!.node]!.zone === 'aisle:A1')! } })?.zone, 'aisle:A1');
});

test('a truck sent away while its jobs wait for a lane takes them with it: no job, slot booking or hold is left behind', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2206']!;
  const load = Object.values(h.s.tasks).find((k) => k.truckId === t.id && k.type === 'load')!;
  Object.assign(load, { status: 'pending', forkliftId: null });
  for (const f of Object.values(h.s.forklifts)) Object.assign(f, { taskId: null, steps: [], locks: [], waitingFor: null });
  // Dock 1's lane: one forklift inside, another queueing at its mouth, so the load is held there
  const [a, b] = Object.values(h.s.forklifts);
  h.s.locks = { 'dock:D1': a!.id };
  a!.locks = ['dock:D1'];
  h.s.lockQueue = { 'dock:D1': [b!.id] };
  b!.waitingFor = 'dock:D1';
  b!.steps = [{ op: 'acquire', zone: 'dock:D1', wait: { x: b!.x, z: b!.z } }];
  h.run(0.25);
  assert.equal(h.s.tasks[load.id]?.heldBy, 'dock:D1', 'the set-up: the load is held for its lane');
  assert.ok(h.cmd.departTruck(t.id).ok, 'sent away part-loaded');
  h.run(0.5);
  assert.ok(!Object.values(h.s.tasks).some((k) => k.truckId === t.id), 'none of its jobs is left in the list');
  assert.ok(!Object.values(h.s.slots).some((st) => st.reservedBy && !h.s.tasks[st.reservedBy]), 'no slot booked for a job that is gone');
  assert.deepEqual(checkInvariants(h.s), []);
});

test('equal jobs held for one aisle start oldest first and none waits forever', () => {
  const h = threeIdle();
  // six recounts for aisle 1, made a few seconds apart, with only two forklifts admitted at a time
  const jobs: Task[] = [];
  for (const t of recounts(h, 'aisle:A1', 6)) {
    jobs.push(t);
    t.createdAt = h.s.time;
    h.run(2);
  }
  const started: string[] = [];
  const done = h.run(1800, () => {
    for (const t of jobs) if (h.s.tasks[t.id]?.status === 'active' && !started.includes(t.id)) started.push(t.id);
    return jobs.every((t) => !h.s.tasks[t.id]);
  });
  assert.ok(done, 'all six done');
  for (const t of jobs) if (!started.includes(t.id)) started.push(t.id); // one that started and finished between samples
  const order = [...jobs].sort((a, b) => a.createdAt - b.createdAt).map((t) => t.id);
  assert.deepEqual(started, order, 'they start in the order they were made');
  assert.deepEqual(checkInvariants(h.s), []);
});
