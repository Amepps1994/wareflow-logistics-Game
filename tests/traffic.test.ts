/**
 * Forklift traffic under load: the invariants the fleet must keep however
 * busy the cross aisle gets. scripts/traffic.ts measures the same things
 * over many seeds and sites.
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { autoResolve, harness, quiet } from './harness';
import { checkInvariants, footprintsOverlap } from './invariants';
import { INTERIOR } from '../src/game/layout/siteLayout';
import { inAnyBox } from '../src/game/systems/junctions';
import { trafficTrace } from '../src/game/systems/forkliftSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';

/** Four forklifts working one small site, where the cross aisle gets busy. */
function busyFleet(seed = 9) {
  const h = harness({ seed });
  h.s.economy.cash += 50000;
  h.cmd.purchaseUpgrade('buyForklift');
  h.cmd.purchaseUpgrade('buyForklift');
  return h;
}

test('a busy fleet keeps every lane lock, pallet, task and charger consistent', () => {
  const h = busyFleet();
  const bad: string[] = [];
  h.run(1200, () => {
    if (h.s.tick % 30 === 0) for (const v of checkInvariants(h.s)) if (bad.length < 10) bad.push(`${h.s.time.toFixed(0)}s ${v}`);
    autoResolve(h);
    return false;
  });
  assert.deepEqual(bad, []);
});

test('forklifts wait for a lane outside the junctions, never standing in one', () => {
  const h = busyFleet();
  const L = h.L();
  const inBox: string[] = [];
  let waits = 0;
  h.run(1200, () => {
    for (const f of Object.values(h.s.forklifts)) {
      const st = f.steps[f.stepIndex];
      if (!f.waitingFor || st?.op !== 'acquire' || st.hold || Math.abs(f.z - INTERIOR.crossZ) > 1.3) continue;
      waits++;
      if (f.speed < 0.05 && f.blockedFor > 1.5 && inAnyBox(L, f) && inBox.length < 5) inBox.push(`${f.id} waits for ${f.waitingFor} at (${f.x.toFixed(1)}, ${f.z.toFixed(1)}) heading ${f.heading.toFixed(2)}`);
    }
    autoResolve(h);
    return false;
  });
  assert.ok(waits > 0, 'some forklift had to queue');
  assert.deepEqual(inBox, []);
});

test('forklifts never end up standing inside one another', () => {
  const h = busyFleet();
  const stacked: string[] = [];
  const since = new Map<string, number>();
  h.run(1800, () => {
    const all = Object.values(h.s.forklifts);
    for (let a = 0; a < all.length; a++) {
      for (let b = a + 1; b < all.length; b++) {
        const fa = all[a]!;
        const fb = all[b]!;
        const key = `${fa.id}+${fb.id}`;
        // two bodies at rest on the same spot for more than a moment (one pulling up behind another
        // on its spot picks another spot within a second; a jam broken by driving through is over in two)
        const onTop = fa.speed < 0.05 && fb.speed < 0.05 && h.s.time >= fa.ghostUntil && h.s.time >= fb.ghostUntil && Math.hypot(fa.x - fb.x, fa.z - fb.z) < 1.0;
        if (!onTop) since.delete(key);
        else {
          if (!since.has(key)) since.set(key, h.s.time);
          if (h.s.time - since.get(key)! > 2 && stacked.length < 5 && !stacked.some((x) => x.includes(key))) stacked.push(`${h.s.time.toFixed(0)}s ${key} at (${fa.x.toFixed(1)}, ${fa.z.toFixed(1)})`);
        }
      }
    }
    autoResolve(h);
    return false;
  });
  assert.deepEqual(stacked, []);
});

test('jams are broken by driving through another forklift only rarely, and only in a ring of forklifts', () => {
  const h = busyFleet();
  const ghosts: string[] = [];
  trafficTrace.ghost = (f, o, why) => ghosts.push(`${h.s.time.toFixed(0)}s ${f.id} through ${o.id}: ${why.split(' [')[0]}`);
  try {
    h.run(1800, () => {
      autoResolve(h);
      return false;
    });
  } finally {
    trafficTrace.ghost = null;
  }
  // 15 for this seed with junction right-of-way and overtaking (about 100 before forklifts queued clear of lane mouths)
  assert.ok(ghosts.length <= 20, `${ghosts.length} forklifts drove through another:\n${ghosts.join('\n')}`);
  for (const g of ghosts) assert.ok(/deadlock|stuck/.test(g), g);
});

test('a newly bought forklift never appears inside another one', () => {
  const h = harness();
  quiet(h.s);
  h.s.economy.cash += 1e6;
  for (let i = 0; i < 6; i++) assert.ok(h.cmd.purchaseUpgrade('buyForklift').ok);
  const all = Object.values(h.s.forklifts);
  assert.equal(all.length, 8);
  for (let a = 0; a < all.length; a++) for (let b = a + 1; b < all.length; b++) assert.ok(!footprintsOverlap(all[a]!, all[b]!), `${all[a]!.id} and ${all[b]!.id} overlap`);
  for (const f of all.slice(2)) assert.ok(f.parkedAt || f.chargerId || Math.abs(f.z - INTERIOR.crossZ) < 1.3, `${f.id} is parked, plugged in or on the cross aisle`);
  for (const v of checkInvariants(h.s)) assert.fail(v);
});

test('an idle forklift pulls all the way into its parking bay', () => {
  const h = harness();
  quiet(h.s);
  h.run(400, () => Object.values(h.s.forklifts).every((f) => !f.taskId && !f.steps.length && f.parkedAt));
  const L = h.L();
  for (const f of Object.values(h.s.forklifts)) {
    const spot = L.parkSpots.find((p) => `P:${p.x}` === f.parkedAt);
    assert.ok(spot, `${f.id} is parked (${f.parkedAt})`);
    assert.ok(Math.abs(f.z - spot.z) < 0.15 && Math.abs(f.x - spot.x) < 0.15, `${f.id} is in its bay: (${f.x.toFixed(2)}, ${f.z.toFixed(2)}) vs (${spot.x}, ${spot.z})`);
  }
});

test('a save in the thick of traffic restores and the game carries on identically', () => {
  const h = busyFleet();
  h.run(150, () => {
    autoResolve(h);
    return false;
  });
  assert.ok(Object.values(h.s.forklifts).some((f) => f.junctions?.length || f.junctionWait), 'some forklift holds or waits for a junction');
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  const back = restoreSave(file)!;
  const copy = new Simulation(back.state);
  for (let i = 0; i < 600; i++) {
    h.sim.tick();
    copy.tick();
  }
  h.sim.drainEffects();
  copy.drainEffects();
  assert.equal(JSON.stringify(copy.state.forklifts), JSON.stringify(h.s.forklifts));
  assert.equal(JSON.stringify(copy.state.locks), JSON.stringify(h.s.locks));
  assert.equal(JSON.stringify(copy.state.tasks), JSON.stringify(h.s.tasks));
});
