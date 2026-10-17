/**
 * Forklift dispatch: spare forklifts spread over the dock doors instead of
 * queueing at one lane, and a truck standing at its door is never starved.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, autoResolve } from './harness';
import { DOCKED_AGING, effectivePriority, laneOf, lanePenalty } from '../src/game/systems/taskSystem';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';

test('work at a door ranks lower from the second forklift serving it', () => {
  assert.equal(lanePenalty(0), 0);
  assert.equal(lanePenalty(1), 0);
  assert.ok(lanePenalty(2) > 0);
  assert.equal(lanePenalty(3), lanePenalty(2) * 2);
});

test('with two trucks unloading, no door gets a third forklift while the other has work', () => {
  const h = harness({ tutorial: true, seed: 11 });
  quiet(h.s);
  h.cmd.skipTutorial();
  h.s.economy.cash += 60000;
  h.cmd.purchaseUpgrade('buyForklift');
  h.cmd.purchaseUpgrade('buyForklift');
  // operators walk in and board the new forklifts
  assert.ok(h.run(400, () => Object.values(h.s.forklifts).every((f) => f.driverId && h.s.staff[f.driverId]?.status === 'working')), 'all four forklifts crewed');
  const second = h.cmd.debug.spawnTruck('inbound');
  assert.ok(second.ok);
  const a = h.s.trucks['TRK-2481']!;
  const b = Object.values(h.s.trucks).find((t) => t.direction === 'inbound' && t.id !== a.id)!;
  // the yard autopilot (on once the tutorial is skipped) gives them doors
  assert.ok(
    h.run(400, () => a.status === 'unloading' && b.status === 'unloading'),
    'both trucks unloading',
  );
  const da = a.assignedDock!;
  const db = b.assignedDock!;
  assert.notEqual(da, db);
  // every dispatch decision: a job that starts at a door already served by two forklifts
  // must not leave queued work at the other door (served by fewer than two) behind
  let crowded = 0;
  let both = 0;
  let prevActive = new Set<string>();
  let prevPending: Record<string, number> = {};
  h.run(150, () => {
    autoResolve(h);
    const active: Record<string, number> = {};
    const pending: Record<string, number> = {};
    const nowActive = new Set<string>();
    for (const k of Object.values(h.s.tasks)) {
      const lane = laneOf(h.s, k);
      if (!lane) continue;
      if (k.status === 'active') {
        active[lane] = (active[lane] ?? 0) + 1;
        nowActive.add(k.id);
      }
      if (k.status === 'pending' && k.type === 'unload') pending[lane] = (pending[lane] ?? 0) + 1;
    }
    for (const id of nowActive) {
      if (prevActive.has(id)) continue;
      const lane = laneOf(h.s, h.s.tasks[id]!)!;
      const other = lane === da ? db : da;
      if ((active[lane] ?? 0) >= 3 && (prevPending[other] ?? 0) > 0 && (active[other] ?? 0) < 2) crowded++;
    }
    if ((active[da] ?? 0) > 0 && (active[db] ?? 0) > 0) both++;
    prevActive = nowActive;
    prevPending = pending;
    return false;
  });
  assert.equal(crowded, 0, 'a third forklift queued at one door while the other door waited');
  assert.ok(both > 0, 'both doors were worked at the same time');
});

for (const per of [2, 1]) {
  test(`a door with ${per === 1 ? 'one forklift' : 'two forklifts'} on its work takes no more (the forklifts-per-door setting), however much is waiting there`, () => {
    const h = harness({ tutorial: true, seed: 11 });
    quiet(h.s);
    h.cmd.skipTutorial();
    h.s.economy.cash += 60000;
    h.cmd.purchaseUpgrade('buyForklift');
    h.cmd.purchaseUpgrade('buyForklift');
    assert.ok(h.cmd.setForkliftsPerDoor(per).ok);
    assert.ok(h.run(400, () => Object.values(h.s.forklifts).every((f) => f.driverId && h.s.staff[f.driverId]?.status === 'working')), 'all four forklifts crewed');
    const a = h.s.trucks['TRK-2481']!;
    assert.ok(h.run(400, () => a.status === 'unloading'), 'the delivery is at a door');
    // its eight pallets are the only work: four forklifts used to be sent for them and three stood on the cross aisle
    // by the door, where there is no room to wait, until they drove through each other
    let most = 0;
    h.run(400, () => {
      autoResolve(h);
      let n = 0;
      for (const k of Object.values(h.s.tasks)) if (k.status === 'active' && laneOf(h.s, k) === a.assignedDock) n++;
      most = Math.max(most, n);
      return a.cargo.length === 0;
    });
    assert.equal(most, per, `at most ${per} on the door's work at once (saw ${most})`);
    assert.equal(a.cargo.length, 0, 'the truck was still unloaded');
  });
}

test('a docked truck’s jobs gain priority the longer it waits at the door', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  h.cmd.assignDock('TRK-2481', 'D2');
  h.run(200, () => h.s.trucks['TRK-2481']?.status === 'unloading');
  const t = h.s.trucks['TRK-2481']!;
  const task = Object.values(h.s.tasks).find((k) => k.truckId === t.id && k.status === 'pending')!;
  assert.ok(task, 'an unload job is queued');
  t.dockedAt = h.s.time;
  const fresh = effectivePriority(h.ctx(), task);
  t.dockedAt = h.s.time - 10 * SIM_SECONDS_PER_GAME_MINUTE;
  const tenMin = effectivePriority(h.ctx(), task);
  t.dockedAt = h.s.time - 600 * SIM_SECONDS_PER_GAME_MINUTE;
  const longWait = effectivePriority(h.ctx(), task);
  assert.ok(Math.abs(tenMin - fresh - 10 * DOCKED_AGING.perMinute) < 1e-9);
  assert.equal(longWait - fresh, DOCKED_AGING.max);
});
