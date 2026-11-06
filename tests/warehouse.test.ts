import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { Network } from '../src/game/simulation/Network';
import { createInitialState, syncLayoutState } from '../src/game/simulation/createInitialState';
import { createCommands } from '../src/game/simulation/commands';
import { makeContext } from '../src/game/simulation/context';
import { makeOffer } from '../src/game/systems/contractSystem';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { effectiveFixtures, upgradeLimit } from '../src/game/config/sites';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';
import { SIZES, fitToSite, growBlocker, siteTrucks } from '../src/game/config/warehouse';
import { GROWTH_GOALS } from '../src/game/config/goals';
import { LEVELS } from '../src/game/config/levels';
import { TICK } from '../src/game/config/balance';
import { getLayout, ownedEdge, HUB, forkliftDocks } from '../src/game/layout/siteLayout';
import { simSecondsFromGameMinutes } from '../src/utils/format';

const unit = (seed = 20481) => harness({ tutorial: false, seed, start: 'unit' });

test('a new career starts in a small unit that only takes vans', () => {
  const h = unit();
  assert.deepEqual(h.s.building, { size: 1, expansions: 0, sorting: true, hub: true });
  const L = h.L();
  assert.equal(forkliftDocks(L).length, 2, 'two van doors for the orders');
  assert.equal(L.docks.length, 3, 'and the inbound door');
  assert.equal(L.rackFaces, 3);
  assert.equal(Object.keys(h.s.forklifts).length, 2);
  assert.equal(h.s.staffing.roster.counts.day.checker, 3, 'a dock checker for each door');
  assert.deepEqual(siteTrucks(h.s), ['van']);
  for (const c of Object.values(h.s.contracts.active)) {
    assert.deepEqual(c.terms.truckKinds, ['van'], c.client);
    assert.ok(c.terms.pallets[1] <= 5, `${c.client}: van loads`);
  }
  for (const t of Object.values(h.s.trucks)) assert.equal(t.kind, 'van', t.id);
  assert.equal(ownedEdge(h.s), HUB.building.x1, 'a hub is laid out whole (the classic small unit left the east end empty)');
  // a couple of hours of the clients' own traffic: vans only
  h.run(simSecondsFromGameMinutes(150));
  for (const t of Object.values(h.s.trucks)) assert.equal(t.kind, 'van', t.id);
});

test('a small unit is offered small van contracts whatever the network level', () => {
  const h = unit();
  h.s.progress.level = 4;
  const ctx = makeContext(h.s, [], TICK);
  for (let i = 0; i < 30; i++) {
    const o = makeOffer(ctx.s);
    if (!o) continue;
    h.s.contracts.offers = [];
    assert.equal(o.tier, 1, 'small contracts at a small unit');
    assert.ok(o.terms.truckKinds.every((k) => k === 'van'), o.terms.truckKinds.join(','));
    assert.ok(o.terms.pallets[1] <= 5);
  }
});

test('growing the unit needs the level, the reputation and the cash, then builds a dock and racks and lets lorries in', () => {
  const h = unit();
  quiet(h.s);
  const docks = () => Object.keys(h.s.docks).length;
  assert.equal(h.cmd.expandWarehouse().message, 'Opens at network level 2.');
  h.s.progress.level = 2;
  h.s.reputation = 60;
  assert.equal(h.cmd.expandWarehouse().message, 'Needs 65 reputation (you have 60).');
  h.s.reputation = 70;
  h.s.economy.cash = 1000;
  assert.match(h.cmd.expandWarehouse().message, /Not enough cash/);
  h.s.economy.cash = 100000;
  const r = h.cmd.expandWarehouse();
  assert.equal(r.ok, true, r.message);
  assert.equal(h.s.economy.cash, 100000 - SIZES[1]!.cost);
  assert.deepEqual(h.s.building, { size: 2, expansions: 1, sorting: true, hub: true }, 'growing keeps the sort hall it was built with');
  assert.equal(docks(), 5, 'Dock 3 and a second inbound door are built');
  assert.equal(h.s.docks.N2!.conveyor, 'fitted', 'the new inbound door comes with its conveyor');
  assert.equal(h.L().rackFaces, 5, 'two more rack lines');
  assert.deepEqual(siteTrucks(h.s), ['van', 'box']);
  assert.ok(h.s.notifications.some((n) => n.title === 'Southfield Distribution Center is now a warehouse'));
  assert.equal(upgradeLimit(UPGRADE_BY_ID.extraDock, h.s), 1, 'room for a fourth dock now');
  // offers grow with the building: medium contracts with lorries at level 2
  const tiers = new Set<number>();
  for (let i = 0; i < 40; i++) {
    const o = makeOffer(h.s);
    if (o) tiers.add(o.tier);
    if (o) assert.ok(!o.terms.truckKinds.includes('semi'), 'no artics at a warehouse');
  }
  assert.ok(tiers.has(2), `medium offers (${[...tiers].join(',')})`);
  // and on to a distribution centre
  assert.equal(h.cmd.expandWarehouse().message, 'Opens at network level 3.');
  h.s.progress.level = 3;
  h.s.reputation = 80;
  assert.equal(h.cmd.expandWarehouse().ok, true);
  assert.deepEqual(h.s.building, { size: 3, expansions: 2, sorting: true, hub: true });
  assert.equal(docks(), 7, 'four loading doors and three inbound doors');
  // the new doors load orders, like the rest of a site whose deliveries ride the conveyor
  assert.equal(h.s.docks.D3!.mode, 'outbound');
  assert.equal(h.s.docks.D4!.mode, 'outbound');
  assert.equal(h.L().rackFaces, 6);
  assert.deepEqual(siteTrucks(h.s), ['van', 'box', 'semi']);
  assert.equal(ownedEdge(h.s), HUB.building.x1, 'the whole building is the company’s');
  assert.equal(h.cmd.expandWarehouse().message, 'Already a distribution centre, the largest size.');
  // the yard still runs after the building has grown around it
  h.run(60);
});

test('a forklift bought for the small unit is based at its two doors', () => {
  const h = unit();
  h.s.economy.cash = 100000;
  assert.ok(h.cmd.purchaseUpgrade('buyForklift').ok);
  assert.ok(h.cmd.purchaseUpgrade('buyForklift').ok);
  // they used to be based at "Docks 1–3" and "Docks 4–6"
  for (const f of Object.values(h.s.forklifts)) assert.equal(f.homeZone, 'Docks 1–2', f.id);
});

test('docks and racks bought before growing carry over', () => {
  const h = unit();
  quiet(h.s);
  h.s.economy.cash = 500000;
  assert.equal(h.cmd.purchaseUpgrade('extraDock').ok, false, 'no room for a third door in the unit');
  assert.equal(h.cmd.purchaseUpgrade('expandedStorage').ok, true);
  assert.equal(h.L().rackFaces, 4);
  h.s.progress.level = 3;
  h.s.reputation = 90;
  h.cmd.expandWarehouse();
  assert.equal(h.L().rackFaces, 6, 'five for the warehouse and the one bought');
  assert.equal(h.cmd.purchaseUpgrade('extraDock').ok, true);
  assert.equal(forkliftDocks(h.L()).length, 4);
  h.cmd.expandWarehouse();
  assert.equal(forkliftDocks(h.L()).length, 5, 'the distribution centre’s dock on top of the one bought');
  assert.equal(h.L().docks.filter((d) => d.side === 'north').length, 3, 'and its inbound doors');
  assert.equal(effectiveFixtures(h.s).rackFaces, 7);
});

test('a bigger building costs more to run', () => {
  const run = (size: 1 | 2 | 3) => {
    const h = unit();
    quiet(h.s);
    h.s.building = { size, expansions: size - 1 };
    syncLayoutState(h.s);
    const before = h.s.economy.costsTotal + h.s.economy.costAccumulator;
    h.run(simSecondsFromGameMinutes(60));
    return h.s.economy.costsTotal + h.s.economy.costAccumulator - before;
  };
  const small = run(1);
  const mid = run(2);
  const big = run(3);
  assert.ok(small < mid && mid < big, `${small} < ${mid} < ${big}`);
});

test('a site from before warehouse sizes keeps its building and every truck, and counts the growth goals as met', () => {
  const st = createInitialState({ tutorial: false, seed: 9 });
  assert.equal(st.building, undefined);
  const file = JSON.parse(JSON.stringify(makeSaveFile(st, DEFAULT_SETTINGS)));
  const back = restoreSave(file)!.state;
  assert.equal(back.building, undefined);
  assert.equal(getLayout(back).docks.length, 3);
  assert.equal(getLayout(back).rackFaces, 5);
  assert.deepEqual(siteTrucks(back), ['van', 'box', 'semi']);
  assert.equal(growBlocker(back, 4, 100), 'This site was built before warehouse sizes: it already takes every truck.');
  const cash = back.economy.cash;
  const n = new Network([back]);
  for (const id of GROWTH_GOALS) {
    assert.ok(n.progress.goals!.includes(id), id);
    assert.ok(n.progress.goalsCarried!.includes(id), `${id} is carried, not paid`);
  }
  n.checkGoals();
  assert.equal(n.active.state.economy.cash, cash);
});

test('a grown building survives a save, and a broken size reads as a site from before sizes', () => {
  const h = unit();
  h.s.progress.level = 2;
  h.s.reputation = 80;
  h.s.economy.cash = 100000;
  h.cmd.expandWarehouse();
  const back = restoreSave(JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))))!.state;
  assert.deepEqual(back.building, { size: 2, expansions: 1, sorting: true, hub: true });
  assert.equal(getLayout(back).docks.length, 5);
  assert.equal(back.docks.N1!.side, 'north', 'a door keeps its wall');
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS)));
  file.state.building = { size: 7, expansions: 'lots' };
  assert.equal(restoreSave(file)!.state.building, undefined);
});

test('growing pays the growth goals in a new career', () => {
  const n = new Network([createInitialState({ tutorial: false, seed: 4, start: 'unit' })]);
  n.checkGoals();
  assert.ok(!n.progress.goals!.includes('grow-warehouse'));
  n.progress.level = 2;
  n.progress.xp = LEVELS[1]!.xp;
  const s = n.active.state;
  s.reputation = 80;
  s.economy.cash = 100000;
  n.spread(s);
  assert.equal(createCommands(n.active).expandWarehouse().ok, true);
  const cash = s.economy.cash;
  n.checkGoals();
  assert.ok(n.progress.goals!.includes('grow-warehouse'));
  assert.ok(!n.progress.goalsCarried?.includes('grow-warehouse'));
  assert.equal(s.economy.cash, cash + 2500);
});

test('a client’s trucks are cut down to what the building takes', () => {
  assert.deepEqual(fitToSite(['van', 'box', 'box'], [3, 7], ['van']), { truckKinds: ['van'], pallets: [3, 5] });
  assert.deepEqual(fitToSite(['box', 'semi'], [6, 14], ['van']), { truckKinds: ['van'], pallets: [5, 5] });
  assert.deepEqual(fitToSite(['box', 'semi', 'semi'], [6, 14], ['van', 'box']), { truckKinds: ['box'], pallets: [6, 10] });
  assert.deepEqual(fitToSite(['van', 'box'], [4, 9], ['van', 'box', 'semi']), { truckKinds: ['van', 'box'], pallets: [4, 9] });
});
