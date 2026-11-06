import { test } from 'node:test';
import assert from 'node:assert/strict';
import { classicUnit, fillRacks, harness, quiet } from './harness';
import { checkInvariants } from './invariants';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { CONVEYOR, LOOP, ROOT, conveyorDocks, conveyorNet } from '../src/game/layout/conveyors';
import { onConveyors, siteConveyor } from '../src/game/systems/conveyorSystem';
import { choosePlannedDock } from '../src/game/systems/shipmentSystem';
import { scheduleInbound, contractBooking } from '../src/game/systems/scheduleSystem';
import { computeInventory, findStageSlot } from '../src/game/simulation/helpers';
import { goalFacts } from '../src/game/config/goals';
import { workload } from '../src/game/systems/contractSystem';
import { bottlenecks } from '../src/game/ui-model/views';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { TUTORIAL_OUTBOUND_TRUCK, TUTORIAL_TRUCK } from '../src/game/systems/progressionSystem';
import { Simulation } from '../src/game/simulation/Simulation';
import { createCommands } from '../src/game/simulation/commands';
import type { GameState } from '../src/types/game';
import { createPallet } from '../src/game/entities/factories';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

/** The pallets on the line, by segment, nearest the end first. */
function bySegment(s: GameState): Map<string, number[]> {
  const out = new Map<string, number[]>();
  for (const p of onConveyors(s)) {
    if (p.loc.kind !== 'conveyor') continue;
    out.set(p.loc.seg, [...(out.get(p.loc.seg) ?? []), p.loc.s]);
  }
  for (const list of out.values()) list.sort((a, b) => b - a);
  return out;
}

/** The kind of slot a pallet stands in (rack, sort lane, staging), or null when it is not in one. */
function slotKind(s: GameState, h: ReturnType<typeof harness>, id: string): string | null {
  const loc = s.pallets[id]?.loc;
  return loc?.kind === 'slot' ? (h.L().slots[loc.slotId]?.kind ?? null) : null;
}

/** No two consignments on a segment closer than the belt's gap. */
function spacingOk(s: GameState): boolean {
  for (const list of bySegment(s).values()) for (let i = 1; i < list.length; i++) if (list[i - 1]! - list[i]! < CONVEYOR.gap - 1e-6) return false;
  return true;
}

test('a new career opens as a parcel hub: its sort hall built in, the inbound door in the north wall with its conveyor, both van doors loading orders; none of it counts as a bought upgrade', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  const L = h.L();
  assert.ok(L.sortingArea);
  assert.ok(L.hub, 'a parcel hub');
  assert.equal(s.upgrades.sortingArea, undefined, 'the sorting area came with the building');
  assert.equal(s.building?.sorting, true);
  assert.equal(s.building?.hub, true);
  assert.equal(s.docks.N1!.conveyor, 'fitted');
  assert.equal(s.docks.N1!.mode, 'inbound');
  assert.equal(s.docks.N1!.side, 'north');
  for (const id of ['D1', 'D2'] as const) {
    assert.equal(s.docks[id]!.conveyor, undefined, `${id} loads orders`);
    assert.equal(s.docks[id]!.mode, 'outbound');
    assert.equal(s.docks[id]!.side, 'south');
  }
  assert.equal(L.sortSlotIds.length, 16, 'the chute bank: sixteen chutes, a cage at the foot of each');
  assert.equal(L.holdSlotIds.length, 0, 'no holding strip: the holding rows are the storage');
  assert.ok(L.rackSlotIds.length >= 32 && L.rackSlotIds.every((id) => L.slots[id]!.level === 0), 'holding rows on the floor');
  assert.match(L.slots[L.rackSlotIds[0]!]!.label, /^Holding row 1 · position 1$/);
  assert.equal(L.repackSlotIds.length, 2, 'the repack bench');
  for (const shift of ['day', 'evening', 'night'] as const) assert.equal(s.staffing.roster.counts[shift].sorter, 3, 'three sorters a shift at the unit: they push the cages as well as scan them');
  const net = siteConveyor(s, L)!;
  assert.ok(net, 'the line is there');
  assert.deepEqual(net.docks, ['N1']);
  assert.equal(net.segments[net.feeder.N1!]!.next, ROOT, 'the door over the sort hall feeds the line straight');
  assert.equal(Object.keys(net.chutes).length, 16, 'a chute to every sort lane');
  // the line climbs from the door to run high behind the north wall, and comes down to the sort lanes
  const feeder = net.segments[net.feeder.N1!]!;
  assert.ok(feeder.pts[0]!.y < 2.2 && feeder.pts.at(-1)!.y > 5, 'up from the door to the overhead run');
  assert.ok(feeder.pts[0]!.z < L.building.z0 + 1, 'from inside the north wall');
  assert.equal(goalFacts([s], s.progress).upgrades, 0, 'the "Buy an upgrade" goal still waits for a purchase');
  assert.deepEqual(checkInvariants(s), []);
});

test('a delivery at a conveyor door is unloaded by the dock crew with no forklift job there, rides to the sorting area and drops into the sort lanes', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  const truck = s.trucks[TUTORIAL_TRUCK]!;
  const cargo = [...truck.cargo];
  assert.equal(cargo.length, 5);
  // (round the west end of the building to the north yard: a longer drive than to a door on the yard)
  assert.ok(
    h.run(16 * MIN, () => s.trucks[TUTORIAL_TRUCK]?.status === 'unloading'),
    'the autopilot sends the post van to the inbound door',
  );
  assert.equal(s.trucks[TUTORIAL_TRUCK]!.assignedDock, 'N1');
  const rode = new Set<string>();
  let incoming = 0;
  let forkliftAtDoor = false;
  let spaced = true;
  h.run(20 * MIN, () => {
    for (const p of onConveyors(s)) rode.add(p.id);
    if (Object.values(s.tasks).some((k) => k.dockId === 'N1' || k.truckId === TUTORIAL_TRUCK)) forkliftAtDoor = true;
    if (!spacingOk(s)) spaced = false;
    if (onConveyors(s).length) incoming = Math.max(incoming, computeInventory(s, h.L())['PCL-M']?.incoming ?? 0);
    return cargo.every((id) => slotKind(s, h, id) === 'sort');
  });
  assert.equal(rode.size, 5, 'every cage rode the conveyor');
  assert.equal(forkliftAtDoor, false, 'no forklift worked the conveyor door');
  assert.ok(spaced, 'the belt kept its gap');
  assert.ok(incoming > 0, 'on the belt it counts as incoming stock');
  const sh = s.shipments['SHP-78466']!;
  assert.equal(sh.status, 'delivered', 'received once the last cage was off the van');
  assert.equal(sh.picked, 5);
  assert.ok((s.metrics.conveyedToday ?? 0) >= 5);
  assert.deepEqual(checkInvariants(s), []);
  // then the sorter scans them and the forklifts put them away
  assert.ok(
    h.run(90 * MIN, () => cargo.every((id) => slotKind(s, h, id) === 'rack')),
    'all put away',
  );
  assert.ok(cargo.every((id) => s.pallets[id]!.sorted), 'each was scanned on the way');
});

test('with every sort lane full the line backs up to the door: the crew stops unloading and the truck waits for the sorting area', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  // racks and sort lanes full, so nothing in the lanes can be put away and nothing on the line can drop
  fillRacks(h);
  for (const id of h.L().sortSlotIds) {
    const p = createPallet(s, 'BX-M', { kind: 'slot', slotId: id });
    s.slots[id]!.palletId = p.id;
  }
  // the post van and eight more behind it, each to the conveyor door: more than the line and the loop sorter can hold
  const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
  const more = [1, 2, 3, 4, 5, 6, 7, 8].map(() => scheduleInbound(h.ctx(), { booking: contractBooking(post), etaMinutes: 1, pallets: 5 })!);
  const trucks = [TUTORIAL_TRUCK, ...more.map((id) => s.shipments[id]!.truckId!)];
  let waiter = '';
  let spaced = true;
  h.run(120 * MIN, () => {
    for (const id of trucks) {
      const t = s.trucks[id];
      if (t?.status === 'waiting' && t.waitCause === 'sorting') waiter = id;
    }
    if (!spacingOk(s)) spaced = false;
    return !!waiter;
  });
  assert.ok(waiter, 'a truck waited at the door for the sorting area');
  h.run(2); // a delay is booked every half second
  const t2 = waiter;
  const big = s.trucks[t2]!.shipmentId;
  assert.ok(spaced, 'the belt kept its gap as it backed up');
  const lanes = h.L().sortSlotIds.filter((id) => s.slots[id]!.palletId).length;
  assert.equal(lanes, 16, 'every sort lane is full');
  assert.ok(onConveyors(s).length > 0, 'and the line is holding the rest');
  assert.ok(s.trucks[t2]!.cargo.length > 0, 'still some aboard');
  assert.ok(onConveyors(s).length >= 12, `the line is full (${onConveyors(s).length} on it)`);
  assert.match(s.trucks[t2]!.note, /backed up/);
  assert.ok((s.shipments[big]!.delays.sorting ?? 0) > 0, 'the wait is booked to the sorting area');
  assert.deepEqual(checkInvariants(s), []);
});

test('at a hub, what finds no free chute goes round the loop sorter and drops into the first chute that frees as it comes past', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  const L = h.L();
  const net = siteConveyor(s, L)!;
  assert.ok(net.loop && net.segments[LOOP], 'the hub has a loop sorter');
  // the holding rows full, so the sorters have nowhere to push to, and every chute's cage taken by a stand-in: the post
  // van's cages find no chute
  fillRacks(h);
  const fillers = L.sortSlotIds.map((id) => {
    const p = createPallet(s, 'BX-M', { kind: 'slot', slotId: id });
    s.slots[id]!.palletId = p.id;
    return p;
  });
  let round = '';
  let spaced = true;
  h.run(60 * MIN, () => {
    const on = Object.values(s.pallets).find((p) => p.loc.kind === 'conveyor' && p.loc.seg === LOOP);
    if (on) round = on.id;
    if (!spacingOk(s)) spaced = false;
    return !!round;
  });
  assert.ok(round, 'a cage went round the return leg');
  assert.ok(spaced, 'the belt kept its gap round the loop');
  // a chute frees: one going round takes it, and nothing is lost
  const freed = fillers[7]!;
  const lane = L.sortSlotIds[7]!;
  s.slots[lane]!.palletId = null;
  delete s.pallets[freed.id];
  assert.ok(
    h.run(10 * MIN, () => !!s.slots[lane]!.palletId),
    'a cage going round dropped into the freed chute',
  );
  assert.equal(s.pallets[s.slots[lane]!.palletId!]?.sku.startsWith('BX'), false, 'it is one of the van’s, not a stand-in');
  assert.deepEqual(checkInvariants(s), []);
});

test('two conveyor doors share the line: their loads take turns where the lines join, and all of both reach the sort lanes', () => {
  const h = harness();
  const s = h.s;
  quiet(s);
  s.economy.cash += 200000;
  s.progress.level = 3;
  for (const u of ['extraDock', 'extraDock'] as const) assert.ok(h.cmd.purchaseUpgrade(u).ok);
  assert.ok(h.cmd.purchaseUpgrade('sortingArea').ok);
  // the first conveyor goes in at Dock 4, by the sorting area; a second at Dock 5, east of it
  assert.equal(s.docks.D4!.conveyor, 'fitted');
  const r = h.cmd.fitConveyor('D5');
  assert.ok(r.ok, r.message);
  assert.equal(s.docks.D5!.conveyor, 'fitted');
  const net = conveyorNet(h.L(), conveyorDocks(s.docks))!;
  assert.deepEqual(net.docks, ['D4', 'D5']);
  assert.ok(net.inputs[ROOT]!.length >= 2, 'both lines feed the line over the sort lanes');
  // a delivery to each door at once
  const c = Object.values(s.contracts.active)[0]!;
  const ids = [1, 2].map(() => scheduleInbound(h.ctx(), { booking: contractBooking(c), etaMinutes: 1, pallets: 4 })!);
  const trucks = ids.map((id) => s.shipments[id]!.truckId!);
  // booked onto the doors before they reach the gate
  assert.ok(h.cmd.assignDock(trucks[0]!, 'D4').ok);
  assert.ok(h.cmd.assignDock(trucks[1]!, 'D5').ok);
  const pallets = ids.flatMap((id) => [...s.shipments[id]!.palletIds]);
  let spaced = true;
  let bothOnRoot = false;
  assert.ok(
    h.run(40 * MIN, () => {
      if (!spacingOk(s)) spaced = false;
      const docks = new Set(onConveyors(s).flatMap((p) => (p.loc.kind === 'conveyor' && p.loc.seg === ROOT ? [p.loc.dockId] : [])));
      if (docks.size === 2) bothOnRoot = true;
      return pallets.every((id) => s.pallets[id]?.loc.kind === 'slot');
    }),
    'every cage and pallet left the line',
  );
  assert.ok(spaced, 'the belt kept its gap at the join');
  assert.ok(bothOnRoot, 'loads from both doors shared the line into the sorting area');
  assert.deepEqual(checkInvariants(s), []);
});

test('a conveyor is fitted once its door is clear: no new trucks or orders go there meanwhile, then the other doors load orders', () => {
  const h = harness();
  const s = h.s;
  s.economy.cash += 100000;
  // the classic opening stages TRK-2489's order at Dock 3, the dock nearest the sorting area
  assert.ok(s.slots['S-D3-0']!.palletId);
  assert.ok(h.cmd.purchaseUpgrade('sortingArea').ok);
  assert.equal(s.docks.D3!.conveyor, 'fitting', 'its staged order has to go first');
  assert.equal(choosePlannedDock(h.ctx(), Object.values(s.shipments)[0]!) === 'D3', false, 'new orders are planned elsewhere');
  assert.equal(h.cmd.assignDock(TUTORIAL_TRUCK, 'D3').ok, false, 'no delivery is sent there meanwhile');
  assert.ok(h.run(90 * MIN, () => s.docks.D3!.conveyor === 'fitted'), 'fitted once the order has gone');
  assert.equal(s.docks.D3!.mode, 'inbound');
  assert.equal(s.docks.D1!.mode, 'outbound');
  assert.equal(s.docks.D2!.mode, 'outbound');
  assert.ok(s.notifications.some((n) => n.title === 'Conveyor working at Dock 3'));
  assert.deepEqual(checkInvariants(s), []);
});

test('a conveyor door takes no outbound truck and no order, and its lane is never used for staging', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  const r = h.cmd.assignDock(TUTORIAL_OUTBOUND_TRUCK, 'N1');
  assert.equal(r.ok, false);
  assert.match(r.message, /conveyor/);
  assert.equal(h.cmd.setDockMode('N1', 'any').ok, false, 'its mode stays inbound');
  assert.equal(h.cmd.setDockMode('D1', 'any').ok, false, "a hub's loading door keeps to orders too");
  for (const sh of Object.values(s.shipments)) if (sh.type === 'outbound') assert.notEqual(choosePlannedDock(h.ctx(), sh), 'N1');
  const stage = findStageSlot(h.ctx(), 'N1');
  assert.ok(stage?.startsWith('S-D2-'), `staging near the inbound door goes to the nearest loading door (${stage})`);
  // and a delivery is never sent to a loading door
  const inbound = h.cmd.assignDock(TUTORIAL_TRUCK, 'D1');
  assert.equal(inbound.ok, false);
  assert.match(inbound.message, /inbound doors/);
});

test('a save keeps the cages on the conveyor and the sort lanes they are heading for', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  assert.ok(h.run(20 * MIN, () => onConveyors(s).some((p) => p.loc.kind === 'conveyor' && p.loc.lane)), 'a cage has its lane');
  const file = JSON.parse(JSON.stringify(makeSaveFile(s, DEFAULT_SETTINGS)));
  const res = restoreSave(file)!;
  assert.ok(res);
  const before = onConveyors(s).map((p) => JSON.stringify([p.id, p.loc]));
  const after = onConveyors(res.state).map((p) => JSON.stringify([p.id, p.loc]));
  assert.deepEqual(after, before);
  for (const p of onConveyors(res.state)) if (p.loc.kind === 'conveyor' && p.loc.lane) assert.equal(res.state.slots[p.loc.lane]!.reservedBy, `belt:${p.id}`);
  assert.deepEqual(checkInvariants(res.state), []);
  // and it plays on: everything on the line reaches the sort lanes
  const sim = new Simulation(res.state);
  const ids = onConveyors(res.state).map((p) => p.id);
  for (let i = 0; i < 30 * 60 * 5 && ids.some((id) => sim.state.pallets[id]?.loc.kind === 'conveyor'); i++) sim.tick();
  assert.ok(ids.every((id) => sim.state.pallets[id]?.loc.kind !== 'conveyor'));
  void createCommands;
});

test('at the classic unit, taking a conveyor out waits for its line to run empty; then forklifts load and unload at the door again', () => {
  const h = harness({ start: 'unit' });
  const s = classicUnit(h.s);
  quiet(s);
  assert.ok(h.run(20 * MIN, () => onConveyors(s).length > 0));
  // the van may still be at the door, or its last cages on the line
  assert.equal(h.cmd.removeConveyor('D2').ok, false);
  assert.ok(h.run(30 * MIN, () => !onConveyors(s).length && !s.docks.D2!.truckId));
  const r = h.cmd.removeConveyor('D2');
  assert.ok(r.ok, r.message);
  assert.equal(s.docks.D2!.conveyor, undefined);
  assert.equal(s.docks.D2!.mode, 'any');
  assert.equal(siteConveyor(s, h.L()), null);
  // and a conveyor can go back in, at once at a clear door
  s.economy.cash += 10000;
  assert.ok(h.cmd.fitConveyor('D2').ok);
  assert.equal(s.docks.D2!.conveyor, 'fitted');
  assert.equal(h.cmd.fitConveyor('D1').ok, false, 'one door stays for the forklifts');
});

test("a hub's inbound door keeps its conveyor, and no loading door gets one: the deliveries come in at the north wall", () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  s.economy.cash += 10000;
  const out = h.cmd.removeConveyor('N1');
  assert.equal(out.ok, false);
  assert.match(out.message, /conveyor door/);
  const fit = h.cmd.fitConveyor('D1');
  assert.equal(fit.ok, false);
  assert.match(fit.message, /inbound doors/);
  assert.equal(s.docks.N1!.conveyor, 'fitted');
  assert.equal(s.docks.D1!.conveyor, undefined);
});

test('the workload counts one forklift move for a conveyed pallet, and judges the outbound doors on their own', () => {
  const h = harness({ start: 'unit' });
  const s = classicUnit(h.s);
  const split = workload(s);
  // the same site with both doors open to both and no conveyor
  for (const d of Object.values(s.docks)) {
    delete d.conveyor;
    d.mode = 'any';
  }
  const shared = workload(s);
  assert.ok(split.movesPerHour < shared.movesPerHour, `fewer forklift moves with the conveyor (${split.movesPerHour.toFixed(1)} < ${shared.movesPerHour.toFixed(1)})`);
  assert.ok(split.docks > shared.docks, 'the one outbound door is busier than two shared ones');
});

test('a site whose sorting area has no conveyor (bought before they came with it) is told where to fit one', () => {
  const h = harness({ start: 'unit' });
  const s = classicUnit(h.s);
  assert.ok(!bottlenecks(s).some((b) => b.id === 'conveyor'), 'nothing to say with the conveyor in');
  for (const d of Object.values(s.docks)) {
    delete d.conveyor;
    d.mode = 'any';
  }
  const hint = bottlenecks(s).find((b) => b.id === 'conveyor');
  assert.ok(hint, 'Needs attention suggests it');
  assert.equal(hint.title, 'Fit a conveyor at Dock 2');
  assert.deepEqual(hint.entity, { kind: 'dock', id: 'D2' });
});
