import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { SAFETY } from '../src/game/config/safety';
import { safetyRoll, safetySystem, siteSafety } from '../src/game/systems/safetySystem';
import { members } from '../src/game/systems/staffSystem';
import { staffView } from '../src/game/ui-model/staff';
import { bottlenecks } from '../src/game/ui-model/views';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import type { Forklift, StaffMember } from '../src/types/game';

/** Someone on the move right beside a forklift that is driving. */
function closePass(h: ReturnType<typeof harness>): { m: StaffMember; f: Forklift } {
  const f = Object.values(h.s.forklifts)[0]!;
  f.speed = 3;
  const m = members(h.s).find((x) => x.status !== 'offsite' && x.post?.kind !== 'forklift')!;
  m.status = 'walking';
  m.speed = 1.2;
  m.yieldTo = null;
  m.x = f.x + 0.6;
  m.z = f.z + 0.4;
  m.nearMissAt = -1e9;
  return { m, f };
}

test('a forklift driving fast past someone on foot is a near miss, counted once per person for a while; a parked one is not', () => {
  const h = harness();
  quiet(h.s);
  const { m, f } = closePass(h);
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 1);
  assert.equal(m.nearMissAt, h.s.time);
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 1, 'not again within the cooldown');
  h.s.time += SAFETY.cooldown + 1;
  f.speed = 0;
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 1, 'a forklift standing still is no danger');
  f.speed = 3;
  m.x = f.x + 5;
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 1, 'nor one five metres away');
  m.x = f.x + 0.6;
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 2);
  const score = siteSafety(h.s);
  assert.equal(score.score, SAFETY.base + 2 * SAFETY.nearMiss);
  assert.ok(score.reasons.some((r) => r.label.startsWith('2 near misses')));
});

test('someone who stops in good time for a forklift is safe; one who has to pull up short with it already close is a near miss', () => {
  const h = harness();
  quiet(h.s);
  const { m, f } = closePass(h);
  // stopped to give way, well before the forklift reached them: the close pass is nothing
  m.speed = 0;
  m.yieldTo = f.id;
  m.yieldSince = h.s.time - 2;
  f.speed = 4;
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 0, 'waiting at the crossing');
  // pulled up short this tick with the forklift flat out two metres away
  m.yieldSince = h.s.time;
  m.x = f.x + 2;
  m.z = f.z;
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 1, 'stopped short');
  // a slow forklift that close is not one
  m.nearMissAt = -1e9;
  f.speed = SAFETY.nearSpeed - 0.1;
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 1, 'easing up to the dock');
  // nor one further off than the stop distance
  f.speed = 4;
  m.x = f.x + SAFETY.stopDistance + 0.3;
  safetySystem(h.ctx());
  assert.equal(h.s.safety.nearMissesToday, 1, 'seen in time');
});

test('pedestrian barriers make most close passes nothing, and the rolls are fixed by the seed and the tick', () => {
  assert.equal(safetyRoll(1, 2, 'ST-001', 1), safetyRoll(1, 2, 'ST-001', 1));
  assert.notEqual(safetyRoll(1, 2, 'ST-001', 1), safetyRoll(1, 3, 'ST-001', 1));
  assert.notEqual(safetyRoll(1, 2, 'ST-001', 1), safetyRoll(1, 2, 'ST-002', 1));
  const count = (barriers: boolean) => {
    const h = harness();
    quiet(h.s);
    if (barriers) h.s.upgrades.pedestrianBarriers = 1;
    const { m } = closePass(h);
    for (let i = 0; i < 200; i++) {
      h.s.tick = i;
      m.nearMissAt = -1e9;
      m.status = 'walking';
      m.speed = 1.2;
      m.injuredUntil = -1;
      safetySystem(h.ctx());
    }
    return h.s.safety.nearMissesToday;
  };
  const plain = count(false);
  const railed = count(true);
  assert.equal(plain, 200);
  assert.ok(railed > 40 && railed < 110, `${railed} of 200 behind barriers`);
  const h = harness();
  h.s.upgrades.pedestrianBarriers = 1;
  h.s.upgrades.safetyTraining = 1;
  assert.equal(siteSafety(h.s).score, SAFETY.base + SAFETY.barriers + SAFETY.training);
});

test('an accident takes the person off work for a day, costs the claim and reputation, and is told with the upgrade that helps', () => {
  const h = harness();
  quiet(h.s);
  const { m, f } = closePass(h);
  const cash = h.s.economy.cash;
  const rep = h.s.reputation;
  let i = 0;
  for (; i < 400 && !h.s.safety.accidents; i++) {
    h.s.tick = i;
    m.nearMissAt = -1e9;
    m.status = 'walking';
    m.speed = 1.2;
    safetySystem(h.ctx());
  }
  assert.equal(h.s.safety.accidents, 1, `an accident within ${i} near misses`);
  assert.equal(m.status, 'offsite');
  assert.ok((m.injuredUntil ?? 0) > h.s.time);
  assert.equal(m.post, null);
  assert.equal(h.s.economy.cash, cash - SAFETY.claim);
  assert.equal(h.s.reputation, rep + SAFETY.reputation);
  assert.equal(h.s.metrics.repToday?.safety, SAFETY.reputation);
  const n = h.s.notifications.find((x) => x.title === 'Accident on the floor')!;
  assert.ok(n, 'told');
  assert.ok(n.body.includes(m.name) && n.body.includes(f.id) && n.body.includes('Pedestrian barriers'), n.body);
  assert.deepEqual(n.entity, { kind: 'forklift', id: f.id });
  assert.ok(siteSafety(h.s).accidentsRecent === 1);
  assert.ok(siteSafety(h.s).score <= SAFETY.base + SAFETY.accident);
  // off the shift until tomorrow: the staff system does not call them back in
  h.run(2);
  assert.equal(m.status, 'offsite', 'stays at home');
  const v = staffView(h.s);
  assert.ok(v.issues.some((x) => x.key === `hurt:${m.id}`), 'the Staff tab says so');
  assert.ok(v.safety.accidents === 1 && v.safety.accidentsRecent === 1);
  assert.ok(bottlenecks(h.s).some((b) => b.id === 'safety' && b.tone === 'bad' && b.upgrade === 'pedestrianBarriers'), 'Needs attention points at the barriers');
  // the morning after, they are back on the roster
  h.s.time = m.injuredUntil! + 1;
  const back = members(h.s).find((x) => x.id === m.id)!;
  assert.equal((back.injuredUntil ?? -1) > h.s.time, false);
});

test('the near misses of the day and the accidents survive a save, and a save from before safety starts clean', () => {
  const h = harness();
  quiet(h.s);
  closePass(h);
  safetySystem(h.ctx());
  h.s.safety.accidentDays.push(h.s.day);
  const res = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))));
  assert.ok(res);
  assert.equal(res.state.safety.nearMissesToday, 1);
  assert.deepEqual(res.state.safety.accidentDays, [h.s.day]);
  const raw = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as { state: Record<string, unknown> };
  delete raw.state.safety;
  const old = restoreSave(raw);
  assert.ok(old);
  assert.equal(old.state.safety.nearMissesToday, 0);
  assert.deepEqual(old.state.safety.accidentDays, []);
});
