import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { Simulation } from '../src/game/simulation/Simulation';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { TRUCK } from '../src/game/config/balance';
import { TRACTOR, dockGaps, inYard, placeTractor, tractorAssisting, tractorBox, truckBoxes } from '../src/game/systems/yardSystem';
import { makeSaveFile, restoreSave, DEFAULT_SETTINGS } from '../src/game/save/saveSystem';
import { boxGap } from '../src/utils/math';
import type { GameState } from '../src/types/game';

function buyTractor(h: Harness): void {
  h.s.progress.level = Math.max(h.s.progress.level, 2);
  h.s.economy.cash += 20000;
  const r = h.cmd.purchaseUpgrade('yardTractor');
  assert.ok(r.ok, r.message);
}

/** Seconds the first truck to reverse onto a dock spends reversing (status 'docking'). */
function firstReverse(h: Harness): { id: string; dock: string; secs: number } {
  let id = '';
  let dock = '';
  let start = 0;
  h.run(120, () => {
    const t = id ? h.s.trucks[id] : Object.values(h.s.trucks).find((x) => x.status === 'docking');
    if (!t) return false;
    if (!id) {
      id = t.id;
      dock = t.assignedDock!;
      start = h.s.time;
    }
    return t.status !== 'docking';
  });
  assert.ok(id, 'a truck reversed onto a dock');
  return { id, dock, secs: h.s.time - start };
}

test('buying the yard tractor parks YT-1 in its bay', () => {
  const h = harness();
  assert.equal(h.s.yard.tractor, null);
  buyTractor(h);
  const y = h.s.yard.tractor!;
  assert.ok(y);
  assert.equal(y.id, 'YT-1');
  assert.equal(y.at, 'bay');
  assert.ok(y.pts[0]!.x > 2, 'the bay is east of the building');
  assert.ok(inYard(y.pts[0]!) && inYard(y.pts[1]!));
});

test('YT-1 only helps from the gap beside the door', () => {
  const h = harness();
  buyTractor(h);
  const s = h.s;
  assert.ok(!tractorAssisting(s, 'D1'), 'not from its bay');
  placeTractor(s, 'G1');
  assert.ok(tractorAssisting(s, 'D1') && tractorAssisting(s, 'D2'), 'G1 lies between Docks 1 and 2');
  assert.ok(!tractorAssisting(s, 'D3'));
  assert.deepEqual(dockGaps('D3'), ['G2', 'G3']);
  s.yard.tractor!.plan = [{ kind: 'driveTo', to: 'G3' }];
  assert.ok(!tractorAssisting(s, 'D2'), 'not while it is about to drive off');
});

test('a truck reverses onto the dock at least 35% faster with YT-1 beside the door', () => {
  const base = firstReverse(harness());
  const h = harness();
  buyTractor(h);
  // the first truck heads for Dock 2 from staging (approaching from the east): wait on the west side
  placeTractor(h.s, dockGaps(base.dock)[0]);
  const helped = firstReverse(h);
  assert.equal(helped.id, base.id, 'the same truck docks first');
  assert.ok(helped.secs <= base.secs * 0.65, `reverse took ${helped.secs.toFixed(1)}s with YT-1, ${base.secs.toFixed(1)}s without`);
  const y = h.s.yard.tractor!;
  assert.equal(y.helpedToday, 1);
  assert.ok(y.savedToday > 2, `saved ${y.savedToday.toFixed(1)}s`);
});

test('without the upgrade there is no tractor and docking is unchanged', () => {
  const a = harness();
  const b = harness();
  a.run(240);
  b.run(240);
  assert.equal(a.s.yard.tractor, null);
  assert.equal(JSON.stringify(a.s), JSON.stringify(b.s));
});

test('in a busy yard YT-1 never touches a truck, never holds one up for long and keeps to the yard', () => {
  const base = createInitialState({ tutorial: false, seed: 20481 });
  const st = createSiteState('regional', { seed: 20481, time: 0, tick: 0, day: 1, cash: 200000, reputation: 80, progress: { ...base.progress, level: 4 } });
  st.upgrades.yardTractor = 1;
  // a yard busier than any opening day: every client sends 80% more trucks
  for (const c of Object.values(st.contracts.active)) c.terms = { ...c.terms, inPerDay: c.terms.inPerDay * 1.8, outPerDay: c.terms.outPerDay * 1.8 };
  const sim = new Simulation(st);
  const s = (): GameState => sim.state;
  let worst = 0;
  let longest = 0;
  let ghosts = 0;
  let outside = 0;
  for (let i = 0; i < 1200 * 30; i++) {
    sim.tick();
    if (i % 60 === 0) sim.drainEffects();
    for (const ev of s().events) if (!ev.resolved) ev.expiresAt = s().time; // defaults, straight away
    const y = s().yard.tractor!;
    if (s().time < y.ghostUntil) ghosts++;
    if (!inYard(y.pts[0]!) || !inYard(y.pts[1]!)) outside++;
    const body = tractorBox(y);
    for (const t of Object.values(s().trucks)) {
      if (!t.spawned || t.pts.length < 2) continue;
      if (t.blockedBy === TRACTOR.id) longest = Math.max(longest, t.blockedFor);
      if (t.ghostOf === TRACTOR.id && s().time < t.ghostUntil) ghosts++;
      for (const b of truckBoxes(t)) worst = Math.max(worst, -boxGap(body, b));
    }
  }
  const y = s().yard.tractor!;
  assert.ok(worst <= 0.02, `bodies overlapped by ${worst.toFixed(2)} m`);
  assert.equal(ghosts, 0, 'nobody had to pass through anybody');
  assert.ok(longest < TRUCK.ghostAfter, `a truck waited ${longest.toFixed(1)}s for YT-1`);
  assert.equal(outside, 0);
  assert.ok(y.helpedToday >= 8, `helped ${y.helpedToday} trucks`);
});

test('YT-1 goes back to its bay when the yard is quiet', () => {
  const h = harness();
  buyTractor(h);
  quiet(h.s);
  for (const t of Object.values(h.s.trucks)) {
    for (const pid of t.cargo) delete h.s.pallets[pid];
    delete h.s.trucks[t.id];
  }
  for (const d of Object.values(h.s.docks)) {
    d.truckId = null;
    d.queue = [];
    d.status = 'available';
  }
  h.s.stalls = h.s.stalls.map(() => null);
  placeTractor(h.s, 'G2');
  const y = h.s.yard.tractor!;
  y.quietSince = h.s.time;
  h.run(TRACTOR.quietBeforeBay - 2);
  assert.equal(y.at, 'G2', 'it waits by the docks for a while first');
  assert.ok(h.run(90, () => y.at === 'bay'), 'it parked in its bay');
  h.run(1);
  assert.equal(y.status, 'parked');
});

test('player orders: send YT-1 to a dock, then back to its bay', () => {
  const h = harness();
  buyTractor(h);
  quiet(h.s);
  assert.ok(h.cmd.sendTractor('D3').ok);
  const y = h.s.yard.tractor!;
  assert.ok(h.run(90, () => !!y.at && dockGaps('D3').includes(y.at)), `it reached Dock 3 (at ${y.at})`);
  assert.equal(y.manual, true);
  assert.equal(h.cmd.sendTractor('D9').ok, false);
  assert.ok(h.cmd.returnTractorToBay().ok);
  assert.ok(h.run(90, () => y.at === 'bay'), 'it parked in its bay');
});

test('a save keeps YT-1 mid-drive and the game carries on identically', () => {
  const h = harness();
  buyTractor(h);
  h.cmd.sendTractor('D3');
  h.run(4);
  assert.ok(h.s.yard.tractor!.leg, 'it is on the move');
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  const back = restoreSave(file)!;
  const copy = new Simulation(back.state);
  for (let i = 0; i < 300; i++) {
    h.sim.tick();
    copy.tick();
  }
  h.sim.drainEffects();
  copy.drainEffects();
  assert.equal(JSON.stringify(copy.state.yard), JSON.stringify(h.s.yard));
  assert.equal(JSON.stringify(copy.state.trucks), JSON.stringify(h.s.trucks));
});

test('an older save with the upgrade bought gets YT-1 in its bay', () => {
  const h = harness();
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as { state: Record<string, unknown> & { upgrades: Record<string, number> } };
  delete file.state.yard;
  assert.equal(restoreSave(JSON.parse(JSON.stringify(file)))!.state.yard.tractor, null);
  file.state.upgrades.yardTractor = 1;
  const y = restoreSave(file)!.state.yard.tractor;
  assert.ok(y);
  assert.equal(y.at, 'bay');
});
