import { test } from 'node:test';
import assert from 'node:assert/strict';
import { FAST_FORWARD_DECISION_SPEED, Network } from '../src/game/simulation/Network';
import { triggerEvent } from '../src/game/systems/eventSystem';
import { createInitialState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { makeContext } from '../src/game/simulation/context';
import { earn, notify } from '../src/game/simulation/helpers';
import { getLayout } from '../src/game/layout/siteLayout';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { SITE_BY_ID, upgradeLimit } from '../src/game/config/sites';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';
import { LEVELS } from '../src/game/config/levels';
import { CREDIT_LIMIT, TICK } from '../src/game/config/balance';
import type { GameState } from '../src/types/game';

function network(level = 4, cash = 400000): Network {
  const n = new Network([createInitialState({ tutorial: false, seed: 20481 })]);
  n.progress.level = level;
  n.progress.xp = LEVELS[level - 1]!.xp;
  n.active.state.economy.cash = cash;
  n.spread(n.active.state);
  return n;
}

const runFor = (n: Network, seconds: number) => {
  for (let i = 0; i < Math.round(seconds / TICK); i++) {
    n.tick();
    if (i % 60 === 0) n.drainEffects();
    for (const s of n.states) for (const ev of s.events) if (!ev.resolved && s.time - ev.createdAt > 3) ev.expiresAt = s.time;
  }
};

test('a site opens only at its network level and with the cash for it', () => {
  const n = network(1, 25000);
  assert.match(n.openBlocker('riverside')!, /level 2/);
  n.progress.level = 2;
  assert.match(n.openBlocker('riverside')!, /\$30,000/);
  n.active.state.economy.cash = 40000;
  const r = n.openSite('riverside');
  assert.ok(r.ok, r.message);
  assert.equal(n.sites.size, 2);
  for (const s of n.states) assert.equal(s.economy.cash, 10000, `${s.siteId} sees the company cash`);
  assert.match(n.openBlocker('riverside')!, /already open/);
});

test('each site opens with its own fixtures, fleet and stock', () => {
  const n = network();
  for (const id of ['riverside', 'eastport', 'regional'] as const) assert.ok(n.openSite(id).ok);
  for (const id of ['riverside', 'eastport', 'regional'] as const) {
    const def = SITE_BY_ID[id];
    const s = n.sites.get(id)!.state;
    const L = getLayout(s);
    assert.equal(L.docks.length, def.fixtures.docks, `${id} docks`);
    assert.equal(L.rackFaces, def.fixtures.rackFaces, `${id} rack lines`);
    assert.equal(L.coldRoom, def.fixtures.coldRoom, `${id} cold room`);
    assert.equal(Object.keys(s.forklifts).length, def.forklifts, `${id} forklifts`);
    const stored = Object.values(s.pallets).filter((p) => p.loc.kind === 'slot');
    for (const p of stored) {
      const slot = L.slots[(p.loc as { slotId: string }).slotId]!;
      if (p.sku === 'PEA-F') assert.equal(slot.zone, 'cold', 'frozen food is in the cold room');
      if (p.sku === 'SLV-H') assert.equal(slot.zone, 'hazard', 'solvent is in the hazard cage');
      if (p.sku === 'MCH-P') assert.equal(slot.level, 0, 'oversize goods stay on the floor level');
    }
    for (const [sku, units] of Object.entries(def.stock)) {
      const have = stored.filter((p) => p.sku === sku).reduce((a, p) => a + p.units, 0);
      assert.equal(have, units, `${id} ${sku}`);
    }
    assert.ok(Object.values(s.trucks).some((t) => t.direction === 'inbound'), `${id} has a delivery booked`);
    assert.ok(Number(Object.keys(s.trucks)[0]!.slice(4)) > def.counters.truck, 'truck ids from the site range');
  }
  const eastport = n.sites.get('eastport')!.state;
  assert.ok(eastport.activeSkus.includes('PEA-F'), 'Eastport takes frozen contracts from day one');
});

test('open sites run in step and share one company account', () => {
  const n = network();
  n.openSite('riverside');
  runFor(n, 120);
  const [a, b] = n.states as [GameState, GameState];
  assert.equal(a.time, b.time);
  assert.equal(a.economy.cash, b.economy.cash);
  assert.equal(a.reputation, b.reputation);
  // money earned at Riverside is money at Southfield too
  const before = a.economy.cash;
  const sim = n.sites.get('riverside')!;
  earn(makeContext(sim.state, sim.effects, TICK), 5000, 'test');
  n.tick();
  assert.ok(a.economy.cash > before + 4000, `${before} → ${a.economy.cash}`);
  // shared progress
  b.progress.xp += 123;
  assert.equal(a.progress.xp, b.progress.xp);
});

test('commands at the site on screen spend the shared cash', () => {
  const n = network();
  n.openSite('riverside');
  n.switchTo('southfield');
  const cmd = createCommands(n.active);
  const cash = n.active.state.economy.cash;
  assert.ok(cmd.purchaseUpgrade('extraDock').ok);
  n.spread(n.active.state);
  assert.equal(n.sites.get('riverside')!.state.economy.cash, cash - 12000);
  assert.equal(n.sites.get('riverside')!.state.docks.D5, undefined, 'the dock was built at Southfield only');
});

test('bankruptcy at any site ends the game everywhere', () => {
  const n = network();
  n.openSite('riverside');
  n.sites.get('riverside')!.state.economy.cash = CREDIT_LIMIT - 500;
  n.tick();
  assert.ok(n.states.every((s) => s.gameOver));
  const t = n.active.state.time;
  n.advance(0.2);
  assert.equal(n.active.state.time, t, 'nothing moves after the game is over');
});

test('background sites forward only serious alerts, naming the site', () => {
  const n = network();
  n.openSite('riverside');
  n.switchTo('southfield');
  n.drainEffects();
  const sim = n.sites.get('riverside')!;
  const ctx = makeContext(sim.state, sim.effects, TICK);
  notify(ctx, 'info', 'Day 2 begins');
  notify(ctx, 'critical', 'Storage full', 'No room for inbound pallets.');
  notify(ctx, 'warning', 'Low stock: Electronics');
  const toasts = n.drainEffects().filter((e) => e.type === 'toast');
  assert.deepEqual(
    toasts.map((t) => (t.type === 'toast' ? t.title : '')),
    ['Riverside Hub: Storage full'],
    'the info is dropped and the warning straight after a critical alert is held back',
  );
  assert.equal(toasts[0]!.type === 'toast' && toasts[0]!.siteId, 'riverside');
});

test('the building limits what each site can still add', () => {
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, 'southfield'), 2);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, 'riverside'), 1);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, 'regional'), 0);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.coldRoom, 'eastport'), 0);
  assert.equal(upgradeLimit(UPGRADE_BY_ID.expandedStorage, 'regional'), 0);
  const n = network();
  n.openSite('regional');
  const r = createCommands(n.sites.get('regional')!).purchaseUpgrade('extraDock');
  assert.equal(r.ok, false);
});

test('a whole network round-trips through a save', () => {
  const n = network();
  n.openSite('riverside');
  n.openSite('eastport');
  n.switchTo('riverside');
  runFor(n, 60);
  const active = n.active.state;
  const file = JSON.parse(JSON.stringify(makeSaveFile(active, DEFAULT_SETTINGS, n.states.filter((s) => s !== active))));
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.equal(res.selectedSite, 'riverside');
  assert.deepEqual(res.others.map((s) => s.siteId).sort(), ['eastport', 'southfield']);
  const m = new Network([res.state, ...res.others], res.selectedSite);
  assert.equal(m.activeId, 'riverside');
  assert.equal(m.states.length, 3);
  assert.ok(m.states.every((s) => s.progress === m.progress), 'progress is one shared record again');
  assert.ok(m.states.every((s) => s.time === active.time));
  runFor(m, 10);
});

test('a single-site save from version 3 loads as a one-site network', () => {
  const s = createInitialState({ tutorial: false, seed: 3 });
  const file = JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS))) as Record<string, any>;
  file.version = 3;
  delete file.others;
  for (const t of Object.values<Record<string, unknown>>(file.state.trucks)) if (t.waitStartAt === -1e9) t.waitStartAt = -1;
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.deepEqual(res.others, []);
  const t = Object.values(res.state.trucks).find((x) => x.id === 'TRK-2481')!;
  assert.ok(t.waitStartAt < -1e6, 'old -1 timestamps become NOT_SET');
});

test('fast-forward (8×) eases to 2× while a decision is open on screen, and only for the site on screen', () => {
  const n = network();
  for (const ev of n.active.state.events) ev.resolved = true;
  n.speed = 8;
  assert.equal(n.effectiveSpeed(), 8);
  assert.equal(n.advance(0.1), 24, '8× runs 0.8 sim seconds in a tenth of a second');
  const ev = triggerEvent(makeContext(n.active.state, n.active.effects, TICK), 'trafficDelay') ?? triggerEvent(makeContext(n.active.state, n.active.effects, TICK), 'forkliftBreakdown');
  assert.ok(ev, 'a decision is open');
  assert.equal(n.effectiveSpeed(), FAST_FORWARD_DECISION_SPEED);
  assert.equal(n.advance(0.1), 6, 'eased to 2× while it waits');
  n.speed = 4;
  assert.equal(n.effectiveSpeed(), 4, 'the other speeds are left alone');
  n.speed = 8;
  ev.resolved = true;
  assert.equal(n.effectiveSpeed(), 8, 'back to full speed once it is settled');
  // a decision at a site in the background takes its default there; it does not slow the clock
  n.openSite('riverside');
  n.switchTo('riverside');
  for (const e of n.active.state.events) e.resolved = true;
  ev.resolved = false;
  assert.equal(n.effectiveSpeed(), 8);
});
