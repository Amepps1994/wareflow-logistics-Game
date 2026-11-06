/**
 * The capacity forecast (systems/capacityForecast): the sorting area, door lanes, crews per shift, chargers and racks
 * on top of the 1.12 estimate's forklifts and doors. It must name the real limit, change only the limits an upgrade
 * or a crew change touches, read "not applicable" where a site has no such limit, stay finite at the extremes, and
 * never touch the game (no state change, no random draw).
 */
import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { capacityForecast, coverStock, doorRemedy, type CapacityForecast, type CapacityId } from '../src/game/systems/capacityForecast';
import { makeOffer, workload } from '../src/game/systems/contractSystem';
import { createInitialState, createSiteState } from '../src/game/simulation/createInitialState';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import type { ContractTerms, GameState } from '../src/types/game';

const dim = (f: CapacityForecast, id: CapacityId) => f.dimensions.find((d) => d.id === id)!;
const u = (f: CapacityForecast, id: CapacityId) => dim(f, id).utilisation;

/** A big client: many deliveries and orders of full artics. */
function heavy(scale = 1): ContractTerms {
  return {
    inPerDay: 18 * scale,
    outPerDay: 22 * scale,
    pallets: [8, 12],
    truckKinds: ['semi'],
    expressShare: 0,
    unloadWindow: 120,
    loadWindow: 150,
    rateIn: 20,
    rateOut: 30,
    sla: 0.9,
    termDays: 5,
  };
}

/** Regional as the network opens it at level 4: five doors (deliveries ride the conveyors), eight rack lines, a sorting area. */
function regional(): { s: GameState; sim: Simulation } {
  const base = createInitialState({ tutorial: false, seed: 7 });
  const s = createSiteState('regional', { seed: 7, time: 0, tick: 0, day: 1, cash: 500000, reputation: 80, progress: { ...base.progress, level: 4 } });
  quiet(s);
  return { s, sim: new Simulation(s) };
}

/**
 * A career from before the hub: the classic three-dock building at level 4 with its sorting area bought, whose lane
 * the forklifts go into one at a time.
 */
function classicRegional(): { s: GameState; sim: Simulation } {
  const s = createInitialState({ tutorial: false, seed: 7, start: 'classic' });
  s.progress.level = 4;
  s.economy.cash = 500000;
  quiet(s);
  const sim = new Simulation(s);
  assert.ok(createCommands(sim).purchaseUpgrade('sortingArea').ok);
  return { s, sim };
}

test('no contracts and nothing weighed: no figure, status unknown (not 0% and not "room to grow")', () => {
  const h = harness();
  quiet(h.s);
  for (const c of Object.values(h.s.contracts.active)) c.status = 'ended';
  const f = capacityForecast(h.s);
  assert.equal(f.overall, null);
  assert.equal(f.status, 'unknown');
  assert.equal(f.bottleneck, null);
});

test('the forklift and door figures are the 1.12 estimate’s while every forklift is crewed', () => {
  const h = harness();
  quiet(h.s);
  const w = workload(h.s);
  const f = capacityForecast(h.s);
  assert.ok(Math.abs(u(f, 'forklifts')! - w.peakForklifts) < 1e-9, `${u(f, 'forklifts')} vs ${w.peakForklifts}`);
  assert.ok(Math.abs(u(f, 'docks')! - w.peakDocks) < 1e-9);
  const offer = makeOffer(h.s)!;
  const wo = workload(h.s, offer.terms);
  const fo = capacityForecast(h.s, { add: { terms: offer.terms, skus: offer.skus } });
  assert.ok(Math.abs(u(fo, 'forklifts')! - wo.peakForklifts) < 1e-9);
  assert.ok(Math.abs(u(fo, 'docks')! - wo.peakDocks) < 1e-9);
  assert.ok(f.overall! >= w.peak - 1e-9, 'never more comfortable than the 1.12 estimate');
});

test('a site without a sorting area reads "not applicable" for the sorting area and the sorters, not 0%', () => {
  const h = harness();
  quiet(h.s);
  assert.equal(h.L().sortingArea, false, 'the set-up: the classic warehouse');
  const f = capacityForecast(h.s);
  for (const id of ['sorting', 'sorters'] as const) {
    assert.equal(dim(f, id).applicable, false);
    assert.equal(dim(f, id).utilisation, null);
  }
  // with the sorting area bought it applies, and every delivery a forklift unloads goes through its lane twice
  h.s.economy.cash += 100000;
  h.s.progress.level = 2;
  assert.ok(h.cmd.purchaseUpgrade('sortingArea').ok);
  const g = capacityForecast(h.s);
  assert.equal(dim(g, 'sorting').applicable, true);
  assert.ok(u(g, 'sorting')! > 0);
  assert.ok(u(g, 'forklifts')! > u(f, 'forklifts')!, 'the second trip a delivery takes');
});

test('more demand never makes any limit easier: each offer added raises or keeps every figure', () => {
  const { s } = regional();
  let prev = capacityForecast(s);
  for (let k = 1; k <= 6; k++) {
    const next = capacityForecast(s, { add: { terms: heavy(k * 0.5), skus: ['BX-M'] } });
    for (const d of next.dimensions) {
      const a = dim(prev, d.id).utilisation;
      if (a === null || d.utilisation === null) continue;
      assert.ok(d.utilisation >= a - 1e-9, `${d.id} ${a} → ${d.utilisation} at ×${k * 0.5}`);
    }
    if (prev.overall !== null) assert.ok(next.overall! >= prev.overall - 1e-9);
    prev = next;
  }
});

test('a saturated sorting area is named the bottleneck, and another forklift leaves it as it is', () => {
  // the classic building with eight forklifts: plenty of forklifts for its one sorting area
  const { s, sim } = classicRegional();
  const cmd = createCommands(sim);
  for (let i = 0; i < 6; i++) assert.ok(cmd.purchaseUpgrade('buyForklift').ok);
  const terms = heavy(1.3);
  const f = capacityForecast(s, { add: { terms, skus: ['BX-M'] } });
  assert.equal(f.bottleneck, 'sorting', JSON.stringify(f.dimensions.map((d) => [d.id, d.utilisation])));
  assert.equal(f.status, 'overloaded');
  // the old estimate's aggregate called this site comfortable or stretched
  assert.ok(workload(s, terms).peak < u(f, 'sorting')!);
  const more = capacityForecast(s, { add: { terms, skus: ['BX-M'] }, upgrade: 'buyForklift' });
  assert.equal(u(more, 'sorting'), u(f, 'sorting'), 'one forklift at a time in the sorting area, however many there are');
  assert.ok(u(more, 'forklifts')! < u(f, 'forklifts')!);
  assert.equal(more.bottleneck, 'sorting');
  // the speed kit shortens each visit a little: the one upgrade here that eases the lane itself
  const kit = capacityForecast(s, { add: { terms, skus: ['BX-M'] }, upgrade: 'forkliftSpeed' });
  assert.ok(u(kit, 'sorting')! < u(f, 'sorting')!);
  // at the hub no forklift goes into the sort hall (the sorters push the cages to the holding rows): the lane is not
  // a limit there, and a shift with no sorter has no supply
  const hub = regional();
  const fh = capacityForecast(hub.s, { add: { terms, skus: ['BX-M'] } });
  assert.equal(dim(fh, 'sorting').applicable, false);
  assert.notEqual(fh.bottleneck, 'sorting');
  assert.ok(u(fh, 'sorters')! > 0);
  hub.s.staffing.roster.counts.night.sorter = 0;
  const none = capacityForecast(hub.s, { add: { terms, skus: ['BX-M'] } });
  assert.equal(dim(none, 'sorters').noSupply, true);
  assert.equal(dim(none, 'sorters').shift, 'night');
});

test('a conveyor takes the drop into the sort lane off the forklifts and out of the sorting area’s lane, counted once', () => {
  const h = harness();
  quiet(h.s);
  h.s.economy.cash += 200000;
  h.s.progress.level = 2;
  assert.ok(h.cmd.purchaseUpgrade('sortingArea').ok);
  // the purchase fits a conveyor at a door: take it off to see the site without one
  const belt = Object.values(h.s.docks).find((d) => d.conveyor);
  if (belt) delete belt.conveyor;
  const without = capacityForecast(h.s);
  assert.equal(without.pallets.conveyedShare, 0);
  const d = Object.values(h.s.docks).find((x) => x.mode !== 'outbound')!;
  // a conveyor fitted there (the dock panel's command fits it over a few game minutes; the forecast reads the result)
  d.conveyor = 'fitted';
  const withBelt = capacityForecast(h.s);
  assert.ok(withBelt.pallets.conveyedShare > 0);
  assert.ok(u(withBelt, 'sorting')! < u(without, 'sorting')!, 'fewer forklift visits to the sorting area');
  assert.ok(u(withBelt, 'forklifts')! < u(without, 'forklifts')!, 'fewer forklift moves');
  // the sorters scan every delivery either way
  assert.equal(u(withBelt, 'sorters'), u(without, 'sorters'));
});

test('a short evening crew shows at the evening rush, named, with a risk note; an operator added there eases it', () => {
  const { s, sim } = regional();
  const cmd = createCommands(sim);
  const terms = heavy(0.8);
  const auto = capacityForecast(s, { add: { terms } });
  assert.ok(cmd.setAutoCrew(false).ok);
  const n = Object.keys(s.forklifts).length;
  assert.ok(cmd.setStaffCount('day', 'operator', n).ok);
  assert.ok(cmd.setStaffCount('evening', 'operator', 1).ok);
  assert.ok(cmd.setStaffCount('night', 'operator', n).ok);
  const short = capacityForecast(s, { add: { terms } });
  assert.equal(dim(short, 'forklifts').shift, 'evening');
  assert.ok(u(short, 'forklifts')! > u(auto, 'forklifts')!);
  assert.ok(short.risks.some((r) => r.kind === 'shiftShort' && r.shift === 'evening'));
  const plus = capacityForecast(s, { add: { terms }, crew: [{ shift: 'evening', role: 'operator', delta: 2 }] });
  assert.ok(u(plus, 'forklifts')! < u(short, 'forklifts')!);
  // a forklift bought with crews set by hand gets nobody aboard: the forklift figure stays where it is
  const bought = capacityForecast(s, { add: { terms }, upgrade: 'buyForklift' });
  assert.equal(u(bought, 'forklifts'), u(short, 'forklifts'));
});

test('nobody to do the work: a finite, overloaded figure flagged as no supply (no NaN, no Infinity)', () => {
  const { s, sim } = regional();
  const cmd = createCommands(sim);
  assert.ok(cmd.setAutoCrew(false).ok);
  for (const sh of ['day', 'evening', 'night'] as const) assert.ok(cmd.setStaffCount(sh, 'operator', 0).ok);
  const f = capacityForecast(s, { add: { terms: heavy() } });
  const fl = dim(f, 'forklifts');
  assert.equal(fl.noSupply, true);
  assert.ok(Number.isFinite(fl.utilisation!) && fl.utilisation! > 1);
  assert.equal(f.status, 'overloaded');
  for (const d of f.dimensions) if (d.utilisation !== null) assert.ok(Number.isFinite(d.utilisation), d.id);
  // extreme terms stay finite too
  const wild = capacityForecast(s, { add: { terms: { ...heavy(), inPerDay: 1e6, outPerDay: 1e-9, pallets: [0, 1e4] } } });
  for (const d of wild.dimensions) if (d.utilisation !== null) assert.ok(Number.isFinite(d.utilisation) && d.utilisation >= 0, `${d.id} ${d.utilisation}`);
  assert.ok(Number.isFinite(wild.overall!));
});

test('a renewal’s forecast puts its new terms in place of the old (not on top), without touching the contract', () => {
  const h = harness();
  quiet(h.s);
  const c = Object.values(h.s.contracts.active).find((x) => x.status === 'active')!;
  const before = JSON.stringify(c.terms);
  const same = capacityForecast(h.s, { replace: { contractId: c.id, terms: c.terms } });
  assert.deepEqual(same, capacityForecast(h.s), 'the same terms: the same forecast');
  const bigger = { ...c.terms, inPerDay: c.terms.inPerDay * 1.5, outPerDay: c.terms.outPerDay * 1.5 };
  const renewed = capacityForecast(h.s, { replace: { contractId: c.id, terms: bigger } });
  const added = capacityForecast(h.s, { add: { terms: bigger } });
  assert.ok(u(renewed, 'forklifts')! > u(same, 'forklifts')!);
  assert.ok(u(renewed, 'forklifts')! < u(added, 'forklifts')!, 'a renewal replaces, an offer adds');
  assert.equal(JSON.stringify(c.terms), before);
});

test('the forecast is pure: no state change, no random draw, the same answer twice', () => {
  const { s } = regional();
  const snapshot = JSON.stringify(s);
  const rng = s.rng;
  const a = capacityForecast(s, { add: { terms: heavy(), skus: ['PEA-F', 'BX-M'] }, upgrade: 'buyForklift', crew: [{ shift: 'night', role: 'sorter', delta: 1 }] });
  const b = capacityForecast(s, { add: { terms: heavy(), skus: ['PEA-F', 'BX-M'] }, upgrade: 'buyForklift', crew: [{ shift: 'night', role: 'sorter', delta: 1 }] });
  assert.deepEqual(a, b);
  for (const id of ['extraDock', 'forkliftSpeed', 'automatedSorting', 'fastCharger', 'forkliftBattery', 'sortingArea', 'expandedStorage', 'coldRoom', 'opsSoftware'] as const) capacityForecast(s, { upgrade: id });
  assert.equal(s.rng, rng);
  assert.equal(JSON.stringify(s), snapshot);
});

test('upgrades move the limits they touch: a dock the doors, a charger the chargers, automated sorting the sorters, racks the racks', () => {
  const { s } = regional();
  const add = { terms: heavy(0.9), skus: ['BX-M'] };
  const f = capacityForecast(s, { add });
  const pairs: [Parameters<typeof capacityForecast>[1], CapacityId][] = [
    [{ add, upgrade: 'extraDock' }, 'docks'],
    [{ add, upgrade: 'fastCharger' }, 'charging'],
    [{ add, upgrade: 'forkliftBattery' }, 'charging'],
    [{ add, upgrade: 'automatedSorting' }, 'sorters'],
    [{ add, crew: [{ shift: 'day', role: 'sorter', delta: 1 }, { shift: 'evening', role: 'sorter', delta: 1 }, { shift: 'night', role: 'sorter', delta: 1 }] }, 'sorters'],
  ];
  for (const [change, id] of pairs) {
    const g = capacityForecast(s, change);
    if (u(f, id) === 0) continue;
    assert.ok(u(g, id)! < u(f, id)!, `${JSON.stringify(change?.upgrade ?? change?.crew)} should ease ${id}: ${u(f, id)} → ${u(g, id)}`);
  }
  // an upgrade the forecast does not model changes nothing in it
  assert.deepEqual(capacityForecast(s, { add, upgrade: 'opsSoftware' }), f);
});

test('a client’s stock needs rack room in the zone its products need: frozen goods at a site without a cold room have none', () => {
  const h = harness();
  quiet(h.s);
  assert.equal(h.L().coldRoom, false);
  const terms = heavy(0.3);
  const general = capacityForecast(h.s, { add: { terms, skus: ['BX-M'] } });
  const frozen = capacityForecast(h.s, { add: { terms, skus: ['PEA-F'] } });
  assert.ok(u(general, 'storage')! > u(capacityForecast(h.s), 'storage')!, `the stock a client keeps (${coverStock(terms).toFixed(0)} pallets)`);
  assert.equal(dim(frozen, 'storage').noSupply, true);
  assert.equal(frozen.status, 'overloaded');
});

test('a full hazard cage is a risk note, not the site’s status; it counts against an offer whose goods need it', () => {
  const h = harness();
  quiet(h.s);
  const L = h.L();
  const cage = L.rackSlotIds.filter((id) => L.slots[id]!.zone === 'hazard');
  assert.ok(cage.length > 0, 'the set-up: a hazard cage');
  // fill it (slots taken by pallets of a hazardous product)
  for (const id of cage) h.s.slots[id]!.reservedBy = 'TEST';
  const f = capacityForecast(h.s);
  assert.ok(u(f, 'storage')! < 0.85, `the general racks decide the figure (${u(f, 'storage')})`);
  assert.notEqual(f.bottleneck, 'storage');
  assert.ok(f.risks.some((r) => r.kind === 'zoneFull' && r.zone === 'hazard'));
  // an offer bringing hazardous goods has nowhere to put them
  const g = capacityForecast(h.s, { add: { terms: heavy(0.2), skus: ['SLV-H'] } });
  assert.ok(u(g, 'storage')! >= 1, `hazardous stock into a full cage: ${u(g, 'storage')}`);
});

test('at a hub the door that gives is named by its side: an inbound door for the deliveries’ doors, a loading dock for the orders’', () => {
  // Southfield grown to a distribution centre: four loading docks of five, three inbound doors of four
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  s.economy.cash = 500000;
  s.progress.level = 4;
  s.reputation = 90;
  for (const want of ['Dock 3, Inbound door 2 and 2 more rack lines built', 'Dock 4, Inbound door 3 and 1 more rack line built']) {
    const r = h.cmd.expandWarehouse();
    assert.ok(r.ok, r.message);
    assert.match(r.message, new RegExp(want), r.message);
  }
  assert.equal(Object.values(s.docks).filter((d) => d.side === 'north').length, 3);
  const skus = ['PCL-M'];
  const deliveries = { ...heavy(0.6), inPerDay: 40, outPerDay: 3 };
  const orders = { ...heavy(0.6), inPerDay: 3, outPerDay: 40 };
  const fIn = capacityForecast(s, { add: { terms: deliveries, skus } });
  assert.equal(dim(fIn, 'docks').side, 'inbound');
  assert.equal(doorRemedy(s, dim(fIn, 'docks')), 'inboundDock');
  const fOut = capacityForecast(s, { add: { terms: orders, skus } });
  assert.equal(dim(fOut, 'docks').side, 'outbound');
  assert.equal(doorRemedy(s, dim(fOut, 'docks')), 'extraDock');
  // each remedy eases the doors it is for, and only an inbound door eases the deliveries' doors
  assert.ok(u(capacityForecast(s, { add: { terms: deliveries, skus }, upgrade: 'inboundDock' }), 'docks')! < u(fIn, 'docks')!, 'an inbound door eases the deliveries’ doors');
  assert.equal(u(capacityForecast(s, { add: { terms: deliveries, skus }, upgrade: 'extraDock' }), 'docks'), u(fIn, 'docks'), 'a loading dock does not');
  assert.ok(u(capacityForecast(s, { add: { terms: orders, skus }, upgrade: 'extraDock' }), 'docks')! < u(fOut, 'docks')!, 'a loading dock eases the orders’ doors');
  // the classic building's dock is open to both: always that
  const classic = regional();
  classic.s.building = { size: classic.s.building!.size, expansions: 0, sorting: true };
  assert.equal(doorRemedy(classic.s, dim(capacityForecast(classic.s, { add: { terms: deliveries, skus } }), 'docks')), 'extraDock');
});
