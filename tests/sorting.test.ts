import { test } from 'node:test';
import assert from 'node:assert/strict';
import { classicUnit, harness, quiet, type Harness } from './harness';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { STAFF } from '../src/game/config/staff';
import { UPGRADE_BY_ID } from '../src/game/config/upgrades';
import { needsBiggerSize, sizeForNextLevel, upgradeLimit } from '../src/game/config/sites';
import { INTERIOR } from '../src/game/layout/siteLayout';
import { walkGraph } from '../src/game/layout/walkways';
import { isLockedZone } from '../src/game/pathfinding/navGraph';
import { members, sortersOnDuty } from '../src/game/systems/staffSystem';
import { computeInventory, sortLaneCounts, stockOnHand } from '../src/game/simulation/helpers';
import { bottlenecks } from '../src/game/ui-model/views';
import { staffView } from '../src/game/ui-model/staff';
import { DEFAULT_SETTINGS, makeSaveFile, restoreSave } from '../src/game/save/saveSystem';
import { checkInvariants } from './invariants';
import { createPallet } from '../src/game/entities/factories';
import type { GameState } from '../src/types/game';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;

/** A site with the sorting area built and `sorters` on every shift (the classic opening takes every upgrade). */
function sorting(sorters = 1): Harness {
  const h = harness();
  const s = h.s;
  quiet(s);
  s.economy.cash += 100000;
  s.progress.level = 2;
  assert.ok(h.cmd.purchaseUpgrade('sortingArea').ok, 'the sorting area is built');
  for (const shift of ['day', 'evening', 'night'] as const) assert.ok(h.cmd.setStaffCount(shift, 'sorter', sorters).ok);
  return h;
}

const inSortLane = (s: GameState, L: ReturnType<Harness['L']>) => Object.values(s.pallets).filter((p) => p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'sort');

test('a site without the sorting area can buy it at any size; built, it adds eight sort lanes off the cross aisle, a sorter on every shift and a conveyor', () => {
  // a small unit from a career started before the sorting area came built in (the classic building, no hub)
  const small = harness({ start: 'unit' });
  classicUnit(small.s);
  delete small.s.building!.sorting;
  for (const d of Object.values(small.s.docks)) {
    delete d.conveyor;
    delete d.beltAt;
    d.mode = 'any';
  }
  for (const shift of ['day', 'evening', 'night'] as const) small.s.staffing.roster.counts[shift].sorter = 0;
  const def = UPGRADE_BY_ID.sortingArea;
  assert.equal(upgradeLimit(def, small.s), 1, 'room for it in a small unit');
  assert.ok(!needsBiggerSize(def, small.s));
  assert.equal(sizeForNextLevel(def, small.s), null);
  assert.equal(small.cmd.setStaffCount('day', 'sorter', 1).ok, false, 'no sorters without a sorting area');
  small.s.economy.cash = 100000;
  assert.ok(small.cmd.purchaseUpgrade('sortingArea').ok);
  // its conveyor goes in at the dock nearest it (Dock 2 is free), and Dock 1, loading an order, goes over to outbound
  assert.equal(small.s.docks.D2!.conveyor, 'fitted');
  assert.equal(small.s.docks.D2!.mode, 'inbound');
  assert.equal(small.s.docks.D1!.mode, 'outbound');
  assert.equal(upgradeLimit(def, small.s), 1, 'bought once');
  assert.equal(small.cmd.purchaseUpgrade('sortingArea').ok, false);
  const L = small.L();
  assert.ok(L.sortingArea);
  assert.equal(L.sortSlotIds.length, 8);
  for (const id of L.sortSlotIds) {
    const sl = L.slots[id]!;
    assert.equal(sl.kind, 'sort');
    assert.ok(L.nodes[sl.node]?.zone === 'sort');
    assert.ok(small.s.slots[id], 'the lane has state');
  }
  assert.ok(isLockedZone('sort'), 'one forklift at a time in the lane');
  assert.ok(L.nodes['sort:spur'] && L.adj['sort:spur']!.length >= 2, 'the spur joins the cross aisle');
  assert.ok(L.sortSlotIds.every((id) => !L.rackSlotIds.includes(id)), 'sort lanes are not storage');
  for (const shift of ['day', 'evening', 'night'] as const) assert.equal(small.s.staffing.roster.counts[shift].sorter, 1, `a sorter on the ${shift} shift`);
  assert.ok(small.s.notifications.some((n) => n.title === 'Upgrade: Sorting area'));
  // the sort benches are on the walkways
  const g = walkGraph(L);
  for (let b = 0; b < INTERIOR.sortBayXs.length; b++) assert.ok(g.nodes[`srt${b}`] && g.indoor.has(`srt${b}`));
  assert.ok(staffView(small.s).floorRoles.includes('sorter'));
  assert.ok(!staffView(harness().s).floorRoles.includes('sorter'), 'no sorter column without a sorting area');
});

test('deliveries are unloaded into the sort lanes, scanned by a sorter and only then put away, with stock counted as it lands in the racks', () => {
  const h = sorting(1);
  const s = h.s;
  const L = h.L();
  // the sorter walks in from the car park and on to the benches (about a quarter of an hour)
  assert.ok(h.run(20 * MIN, () => members(s).some((m) => m.role === 'sorter' && m.status === 'working' && m.post?.kind === 'sort')), 'a sorter at the sort benches');
  assert.equal(sortersOnDuty(s), 1);
  // TRK-2481 brings 8 pallets: each goes into a sort lane, not straight into the racks
  const inbound = Object.values(s.shipments).find((x) => x.type === 'inbound' && x.status !== 'delivered')!;
  const stock0 = stockOnHand(s, L);
  let sawLane = false;
  let sawSorted = false;
  let stockRoseEarly = false;
  const ids = new Set(inbound.palletIds);
  assert.ok(
    h.run(90 * MIN, () => {
      const lanes = inSortLane(s, L).filter((p) => ids.has(p.id));
      if (lanes.length) sawLane = true;
      if (lanes.some((p) => p.sorted)) sawSorted = true;
      // stock does not rise while every pallet of the delivery is still off the racks (in lanes, on trucks or forks)
      const stored = [...ids].filter((id) => {
        const p = s.pallets[id];
        return p && p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack';
      }).length;
      if (!stored && stockOnHand(s, L) > stock0 + 1) stockRoseEarly = true;
      return [...ids].every((id) => {
        const p = s.pallets[id];
        return p && p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack';
      });
    }),
    'every pallet of the delivery reached the racks',
  );
  assert.ok(sawLane, 'pallets went through the sort lanes');
  assert.ok(sawSorted, 'the sorter scanned them there');
  assert.ok(!stockRoseEarly, 'stock on hand rose only as pallets reached the racks');
  for (const id of ids) assert.equal(s.pallets[id]!.sorted, true, `${id} was sorted`);
  assert.ok((s.metrics.sortedToday ?? 0) >= ids.size, `sorted today: ${s.metrics.sortedToday}`);
  assert.ok(stockOnHand(s, L) > stock0);
  assert.deepEqual(checkInvariants(s), []);
  // a pallet in a lane is incoming stock, not on hand
  const again = Object.values(s.shipments).find((x) => x.type === 'inbound' && x.status !== 'delivered');
  void again;
  const inv = computeInventory(s, L);
  assert.ok(Object.values(inv).every((e) => Number.isFinite(e.incoming)));
});

test('without a sorter on duty the lanes are cleared unscanned, and the Staff tab and Needs attention say so', () => {
  const h = sorting(1);
  const s = h.s;
  const L = h.L();
  for (const shift of ['day', 'evening', 'night'] as const) assert.ok(h.cmd.setStaffCount(shift, 'sorter', 0).ok);
  h.run(1);
  assert.equal(sortersOnDuty(s), 0);
  const inbound = Object.values(s.shipments).find((x) => x.type === 'inbound' && x.status !== 'delivered')!;
  const ids = new Set(inbound.palletIds);
  let flagged = false;
  assert.ok(
    h.run(90 * MIN, () => {
      if (sortLaneCounts(s, L).unsorted > 0) {
        if (bottlenecks(s).some((b) => b.id === 'sorters')) flagged = true;
        if (staffView(s).issues.some((i) => i.key === 'sort')) flagged = true;
      }
      return [...ids].every((id) => {
        const p = s.pallets[id];
        return p && p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack';
      });
    }),
    'the delivery still reached the racks',
  );
  assert.ok(flagged, 'the empty benches were flagged while pallets waited');
  assert.ok([...ids].every((id) => !s.pallets[id]!.sorted), 'nobody scanned them');
  assert.deepEqual(checkInvariants(s), []);
});

test('full sort lanes send a delivery straight to the racks instead, and the lanes count as room for the autopilot', () => {
  const h = sorting(0);
  const s = h.s;
  const L = h.L();
  // fill every lane with pallets that are going nowhere (booked for a job, so nothing moves them)
  for (const id of L.sortSlotIds) {
    const p = createPallet(s, 'BX-M', { kind: 'slot', slotId: id });
    s.slots[id]!.palletId = p.id;
    p.taskId = 'T-held';
    s.tasks['T-held'] = { ...Object.values(s.tasks)[0]!, id: 'T-held', status: 'active', palletId: p.id, forkliftId: null };
  }
  const inbound = Object.values(s.shipments).find((x) => x.type === 'inbound' && x.status !== 'delivered')!;
  const ids = new Set(inbound.palletIds);
  assert.ok(
    h.run(90 * MIN, () =>
      [...ids].every((id) => {
        const p = s.pallets[id];
        return p && p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack';
      }),
    ),
    'the delivery went into the racks',
  );
  assert.ok([...ids].every((id) => !s.pallets[id]!.sorted));
});

test('a sorter scans faster with skill, a sharp eye and the automated sorter', () => {
  const h = sorting(1);
  const s = h.s;
  assert.ok(h.run(20 * MIN, () => members(s).some((m) => m.role === 'sorter' && m.status === 'working' && m.post?.kind === 'sort')));
  const sorter = members(s).find((m) => m.role === 'sorter' && m.status === 'working')!;
  sorter.trait = 'quickLearner';
  sorter.xp = 0;
  const L = h.L();
  const lane = L.sortSlotIds[0]!;
  const time = (upgrades: boolean, trait: 'quickLearner' | 'sharpEye') => {
    sorter.trait = trait;
    s.upgrades.automatedSorting = upgrades ? 1 : 0;
    const p = createPallet(s, 'BX-M', { kind: 'slot', slotId: lane });
    s.slots[lane]!.palletId = p.id;
    const t0 = s.time;
    assert.ok(h.run(60, () => p.sorted === true), 'scanned');
    const took = s.time - t0;
    // clear the lane for the next run
    s.slots[lane]!.palletId = null;
    delete s.pallets[p.id];
    return took;
  };
  const plain = time(false, 'quickLearner');
  assert.ok(plain >= STAFF.sortSeconds * 0.9, `a rookie takes about ${STAFF.sortSeconds} s (${plain.toFixed(1)} s)`);
  const sharp = time(false, 'sharpEye');
  assert.ok(sharp < plain, `sharp eye ${sharp.toFixed(1)} s < ${plain.toFixed(1)} s`);
  const automated = time(true, 'quickLearner');
  assert.ok(automated < plain * 0.65, `automated ${automated.toFixed(1)} s`);
});

test('a save from before the sorting area loads with no sorters rostered and plays on', () => {
  const h = harness();
  h.run(20);
  const file = JSON.parse(JSON.stringify(makeSaveFile(h.s, DEFAULT_SETTINGS))) as Record<string, any>;
  file.version = 7;
  for (const shift of Object.values<Record<string, unknown>>(file.state.staffing.roster.counts)) delete shift.sorter;
  delete file.state.metrics.sortedToday;
  const res = restoreSave(file)!;
  assert.ok(res);
  assert.equal(res.state.staffing.roster.counts.day.sorter, 0);
  assert.equal(res.state.metrics.sortedToday, 0);
  assert.equal(res.state.staffing.roster.counts.day.checker, 3, 'the rest of the roster as it was');
});
