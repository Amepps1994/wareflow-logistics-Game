import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet } from './harness';
import { checkInvariants } from './invariants';
import { SIM_SECONDS_PER_GAME_MINUTE } from '../src/game/config/balance';
import { OFFICE_CORRIDOR, OFFICE_DESKS, OFFICE_DOOR_IN, deskRoute, pickDesk } from '../src/game/layout/officeDesks';
import { members, paceOf } from '../src/game/systems/staffSystem';
import { accident } from '../src/game/systems/safetySystem';
import { STAFF } from '../src/game/config/staff';
import { contractBooking, scheduleInbound, scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { truckAtRest } from '../src/game/systems/truckSystem';
import { isDockedStatus } from '../src/game/simulation/helpers';
import { HUB, dockX } from '../src/game/layout/siteLayout';
import { bottlenecks, perfView } from '../src/game/ui-model/views';
import { personView, staffView } from '../src/game/ui-model/staff';
import { causeAdvice, sortingAdvice } from '../src/game/ui-model/delays';
import { TUTORIAL_TRUCK } from '../src/game/systems/progressionSystem';
import type { GameState } from '../src/types/game';

const MIN = SIM_SECONDS_PER_GAME_MINUTE;
const HOUR = 60 * MIN;

test('a sorted cage an open order is short of is cross-docked: on the order’s books at the scan, pushed to a holding row by the sorter and picked from there for the van', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  // an order for more parcels than the racks hold: it is short until the post van's cages come in
  const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
  const id = scheduleOutbound(h.ctx(), { booking: contractBooking(post), sku: 'PCL-M', pallets: 5, etaMinutes: 60 })!;
  const order = s.shipments[id]!;
  assert.ok(order.short > 0, `short of parcels (${order.short})`);
  const all = [...s.trucks[TUTORIAL_TRUCK]!.cargo].filter((pid) => s.pallets[pid]!.sku === 'PCL-M');
  assert.equal(all.length, 3);
  // as many of the cages as the order is short of ride the conveyor, are sorted, and go to the order rather than the racks
  const want = Math.min(order.short, all.length);
  const taken = () => all.filter((pid) => s.pallets[pid]?.shipmentId === order.id);
  assert.ok(
    h.run(60 * MIN, () => taken().length >= want),
    `${want} cages of parcels allocated to the order (${taken().length})`,
  );
  const cages = taken();
  for (const pid of cages) {
    const p = s.pallets[pid]!;
    assert.equal(p.sorted, true, 'scanned by the sorter first');
    // on its way: at the bank, pushed by the sorter, in a holding row (its pick made from there), picked, staged or aboard
    const kind = p.loc.kind === 'slot' ? h.L().slots[p.loc.slotId]?.kind : undefined;
    const onItsWay = p.loc.kind === 'staff' || p.loc.kind === 'forklift' || p.loc.kind === 'truck' || kind === 'sort' || kind === 'rack' || kind === 'stage';
    assert.ok(onItsWay, `${pid}: on its way from the bank to the van (${p.loc.kind} ${kind ?? ''})`);
  }
  assert.ok((s.metrics.pushedToday ?? 0) >= 1, 'the sorter pushed cages from the bank');
  assert.ok((s.metrics.crossDockedToday ?? 0) >= want, `${s.metrics.crossDockedToday} cross-docked`);
  assert.equal(perfView(s).crossDocked, s.metrics.crossDockedToday);
  // it reaches the order's door
  assert.ok(
    h.run(60 * MIN, () => cages.every((pid) => s.pallets[pid]?.loc.kind === 'truck' || (s.pallets[pid]?.loc.kind === 'slot' && h.L().slots[(s.pallets[pid].loc as { slotId: string }).slotId]?.kind === 'stage'))),
    'at the door or aboard',
  );
  assert.ok(order.short < 5, 'the order is less short for it');
  assert.deepEqual(checkInvariants(s), []);
});

test('a delivery books its dock-to-stock time once its last pallet is stocked, and the day counts perfect orders and labour hours', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  assert.equal(perfView(s).dockToStock, null, 'nothing stocked yet');
  const sh = s.shipments['SHP-78466']!;
  assert.ok(h.run(90 * MIN, () => sh.stocked === true), "the post van's delivery is stocked");
  const d2s = perfView(s).dockToStock!;
  assert.ok(d2s > 0 && d2s < 120, `dock to stock ${d2s} min`);
  assert.ok(s.metrics.dockToStockSamples!.length >= 1);
  // the opening order left on time, in full and undamaged: a perfect order
  assert.ok((s.metrics.completedToday ?? 0) >= 1);
  assert.ok((s.metrics.perfectToday ?? 0) >= 1, 'a perfect order');
  const rate = perfView(s).perfectRate!;
  assert.ok(rate > 0 && rate <= 100);
  // labour hours: everyone on site, by the hour
  const hours = s.staffing.hoursToday ?? 0;
  const here = members(s).filter((m) => m.status !== 'offsite').length;
  assert.ok(hours > 0, 'hours worked today');
  assert.ok(Math.abs(hours - (here * s.time) / HOUR) < here * 0.5, `${hours.toFixed(2)} h for ${here} people over ${(s.time / HOUR).toFixed(2)} h`);
  assert.ok(perfView(s).movesPerLabourHour! > 0);
});

test('office staff take the desk of their role, walk in through the reception and along the corridor to it, and leave the same way', () => {
  // the rooms by level: a pod by the reception, then the manager's office and the IT room
  const none = new Set<number>();
  assert.equal(pickDesk('manager', 2, none), 0, 'at the first level the manager sits in the pod');
  assert.equal(pickDesk('manager', 7, none), 4, 'with both floors rented, in their own office');
  assert.equal(pickDesk('it', 7, none), 5, 'IT in the IT room');
  assert.equal(pickDesk('accountant', 7, none), 0);
  assert.equal(pickDesk('accountant', 7, new Set([0, 1, 2, 3, 6])), 4, 'with the pods full, any free desk');
  assert.equal(pickDesk('accountant', 2, new Set([0, 1])), -1, 'none left');
  // the way in: along the corridor, never through a wall
  const toManager = deskRoute(OFFICE_DESKS[4]!);
  assert.deepEqual(toManager[0], { x: OFFICE_CORRIDOR.x, z: OFFICE_CORRIDOR.z1 });
  assert.ok(toManager.some((p) => Math.abs(p.x - OFFICE_CORRIDOR.x) < 1e-9 && Math.abs(p.z - OFFICE_CORRIDOR.z0) < 1e-9), "to the corridor's north end");
  // in the game: an accountant and a manager walk in and sit at their desks
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  s.upgrades.siteOffice = 3;
  assert.ok(h.cmd.setOfficeCount('manager', 1).ok);
  assert.ok(h.cmd.setOfficeCount('accountant', 1).ok);
  const office = () => members(s).filter((m) => m.post?.kind === 'office');
  let walkedCorridor = false;
  let throughDoor = false;
  assert.ok(
    h.run(25 * MIN, () => {
      for (const m of office()) {
        if (m.status === 'walking' && Math.abs(m.x - OFFICE_CORRIDOR.x) < 0.2 && m.z < OFFICE_CORRIDOR.z1 - 0.5) walkedCorridor = true;
        if (m.status === 'walking' && Math.hypot(m.x - OFFICE_DOOR_IN.x, m.z - OFFICE_DOOR_IN.z) < 0.4) throughDoor = true;
      }
      return office().length === 2 && office().every((m) => m.status === 'working');
    }),
    'both at work',
  );
  assert.ok(throughDoor, 'in through the door');
  assert.ok(walkedCorridor, 'along the corridor');
  const manager = office().find((m) => m.role === 'manager')!;
  assert.equal((manager.post as { slot: number }).slot, 4, "the manager in the manager's office");
  const desk = OFFICE_DESKS[4]!;
  assert.ok(Math.hypot(manager.x - desk.x, manager.z - desk.z) < 0.05);
  // home time (the day shift ends at 14:00): back along the corridor and out of the door
  h.run(6 * HOUR - s.time - 5 * MIN);
  let outOfDoor = false;
  assert.ok(
    h.run(40 * MIN, () => {
      if (manager.status === 'leaving' && Math.hypot(manager.x - OFFICE_DOOR_IN.x, manager.z - OFFICE_DOOR_IN.z) < 0.4) outOfDoor = true;
      return manager.status === 'offsite';
    }) || manager.status === 'leaving',
    'home',
  );
  assert.ok(outOfDoor, 'out through the door');
  assert.deepEqual(checkInvariants(s), []);
});

/** The number of the staff member at a desk slot, or null. */
function atDesk(s: GameState, slot: number): string | null {
  return members(s).find((m) => m.post?.kind === 'office' && m.post.slot === slot)?.id ?? null;
}

test('two people never share a desk', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  s.upgrades.siteOffice = 3;
  for (const [r, n] of [['manager', 1], ['logistics', 2], ['accountant', 2], ['it', 1], ['sales', 1]] as const) assert.ok(h.cmd.setOfficeCount(r, n).ok);
  assert.ok(h.run(25 * MIN, () => members(s).filter((m) => m.post?.kind === 'office' && m.status === 'working').length === 7), 'all seven at work');
  const slots = members(s).filter((m) => m.post?.kind === 'office').map((m) => (m.post as { slot: number }).slot);
  assert.equal(new Set(slots).size, 7);
  assert.ok(atDesk(s, 4) && s.staff[atDesk(s, 4)!]!.role === 'manager');
  assert.ok(atDesk(s, 5) && s.staff[atDesk(s, 5)!]!.role === 'it');
});

test('at a hub, the delivery next for a busy inbound door drives round behind the first, waits on the north lane, and backs in when the door is handed on', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
  const id = scheduleInbound(h.ctx(), { booking: contractBooking(post), etaMinutes: 1, pallets: 4 })!;
  const t2 = s.shipments[id]!.truckId!;
  const first = s.trucks[TUTORIAL_TRUCK]!;
  const n1 = s.docks.N1!;
  // the next delivery is queued for the door and sets off while the first still has it, rather than waiting at the gate
  assert.ok(h.run(30 * MIN, () => s.trucks[t2]!.status === 'movingToDock' && s.trucks[t2]!.assignedDock === 'N1'), 'the next delivery heads round while the door is busy');
  assert.deepEqual(n1.queue, [t2], 'queued for the door');
  assert.equal(n1.truckId, TUTORIAL_TRUCK, 'which the first still holds');
  assert.ok(first.status === 'movingToDock' || first.status === 'docking' || isDockedStatus(first), `the first is on its way or at the door (${first.status})`);
  assert.match(s.trucks[t2]!.note, /round to queue/);
  // the crew is held up: the first delivery stays on the door a good while
  assert.ok(h.run(30 * MIN, () => first.status === 'unloading' && first.assignedDock === 'N1'), 'the post van is unloading at the inbound door');
  n1.beltAt = s.time + 30 * MIN;
  // the follower reaches the north dock lane and waits there, at its reverse start east of the door, with the first still on it
  assert.ok(h.run(20 * MIN, () => truckAtRest(s.trucks[t2]!) === 'approach'), 'waiting on the north lane');
  const t = s.trucks[t2]!;
  assert.ok(isDockedStatus(first), 'the first is still at the door');
  assert.ok(t.pts[0]!.z < HUB.building.z0 - 10 && t.pts[0]!.x > dockX('N1'), `on the north dock lane east of the door (${t.pts[0]!.x.toFixed(1)}, ${t.pts[0]!.z.toFixed(1)})`);
  assert.match(t.note, /north lane/);
  assert.equal(t.status, 'queued');
  assert.equal(t.stall, null);
  // the crew gets going again: the first finishes and leaves, the door is handed on to the one waiting, and it backs in
  n1.beltAt = s.time;
  let overlap = false;
  assert.ok(
    h.run(40 * MIN, () => {
      if (t.status === 'docking' && first.assignedDock === 'N1' && isDockedStatus(first)) overlap = true;
      return t.status === 'unloading';
    }),
    'the follower unloads at the inbound door in its turn',
  );
  assert.ok(!overlap, 'it never backs onto the door while the first is still at it');
  assert.equal(t.assignedDock, 'N1');
  assert.deepEqual(n1.queue, []);
  assert.deepEqual(checkInvariants(s), []);
});

test('at a hub a sorter pushes a train of cages to the holding rows, three a trip, and sets them down side by side', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
  // a delivery of nine cages: the bank fills faster than one sorter clears it, so trains form
  const id = scheduleInbound(h.ctx(), { booking: contractBooking(post), etaMinutes: 1, pallets: 9 })!;
  assert.ok(id);
  // one sorter on the floor today: the others stay out of it
  const sorters = members(s).filter((m) => m.role === 'sorter' && m.status !== 'offsite');
  for (const m of sorters.slice(1)) m.dismissed = true;
  let longest = 0;
  let trips = 0;
  let pushedBefore = 0;
  assert.ok(
    h.run(120 * MIN, () => {
      for (const m of members(s)) {
        if (m.role !== 'sorter' || !m.pushing) continue;
        longest = Math.max(longest, 1 + (m.train?.length ?? 0));
      }
      const pushed = s.metrics.pushedToday ?? 0;
      if (pushed > pushedBefore) {
        if (pushed - pushedBefore >= 2) trips++;
        pushedBefore = pushed;
      }
      return pushed >= 9;
    }),
    `nine cages pushed to the rows (${s.metrics.pushedToday})`,
  );
  assert.ok(longest >= 2 && longest <= STAFF.cageTrain, `a train of up to ${STAFF.cageTrain} cages at a time (longest ${longest})`);
  assert.ok(trips >= 1, 'at least one trip set down more than one cage');
  // a few minutes on, with no more deliveries coming: every cage sits in a holding row, none in hand
  h.run(15 * MIN);
  for (const p of Object.values(s.pallets)) assert.notEqual(p.loc.kind, 'staff', `${p.id} is still in hand`);
  assert.deepEqual(checkInvariants(s), []);
});

test('a sorter struck by a forklift mid-push sets the train down first: nothing leaves the floor in their hands, no position stays booked', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  const post = Object.values(s.contracts.active).find((c) => c.client === 'Larkspur Post')!;
  assert.ok(scheduleInbound(h.ctx(), { booking: contractBooking(post), etaMinutes: 1, pallets: 9 }));
  const sorters = members(s).filter((m) => m.role === 'sorter' && m.status !== 'offsite');
  for (const m of sorters.slice(1)) m.dismissed = true;
  const pusher = () => members(s).find((m) => m.role === 'sorter' && m.pushing && (m.train?.length ?? 0) >= 1 && m.path.length > 2);
  assert.ok(h.run(120 * MIN, () => !!pusher()), 'a sorter on the way to the rows with a train of two or more');
  const m = pusher()!;
  const held = Object.values(s.pallets).filter((p) => p.loc.kind === 'staff' && p.loc.memberId === m.id);
  assert.ok(held.length >= 2);
  const before = Object.keys(s.pallets).length;
  // (before 24 October 2026 the train stayed in the injured sorter's hands off site, and left the books with a dismissal)
  accident(h.ctx(), m, 'FL-01');
  assert.equal(m.status, 'offsite');
  assert.equal(m.pushing, null);
  assert.deepEqual(m.train, []);
  for (const p of held) assert.equal(p.loc.kind, 'slot', `${p.id} set down`);
  assert.ok(!Object.values(s.slots).some((st) => st.reservedBy === `push:${m.id}`), 'no position stays booked for them');
  assert.equal(Object.keys(s.pallets).length, before, 'no stock lost');
  assert.deepEqual(checkInvariants(s), []);
  // and the day goes on: the cages are picked from the rows like any others
  h.run(10 * MIN);
  assert.deepEqual(checkInvariants(s), []);
});

test('at the hub, the Staff tab, Needs attention and the delay advice say what no sorter means: the cages wait at the chutes and nothing reaches the holding rows', () => {
  const h = harness({ start: 'unit' });
  const s = h.s;
  quiet(s);
  const L = h.L();
  assert.equal(L.hub, true);
  // an unscanned cage at the chute bank, and every sorter off site
  const sid = L.sortSlotIds[0]!;
  const pid = Object.keys(s.pallets).find((id) => {
    const loc = s.pallets[id]!.loc;
    return loc.kind === 'slot' && L.slots[loc.slotId]?.kind === 'rack';
  })!;
  const p = s.pallets[pid]!;
  s.slots[(p.loc as { slotId: string }).slotId]!.palletId = null;
  s.slots[sid]!.palletId = pid;
  p.loc = { kind: 'slot', slotId: sid };
  p.sorted = false;
  for (const m of members(s)) if (m.role === 'sorter') m.status = 'offsite';
  const sv = staffView(s);
  assert.equal(sv.hub, true);
  const issue = sv.issues.find((i) => i.key === 'sort');
  assert.ok(issue, 'the Staff tab flags it');
  assert.match(issue.text, /sort hall: 1 cage waits at the chutes unscanned/);
  assert.ok(!issue.text.includes('racks'), 'a hub has holding rows, not racks');
  const item = bottlenecks(s).find((b) => b.id === 'sorters');
  assert.ok(item, 'Needs attention flags it');
  assert.equal(item.title, 'Nobody in the sort hall');
  assert.match(item.detail, /holding rows/);
  // a hub's sorter pushes the cages as well: a skilled one's pace reads so
  const sorters = members(s).filter((m) => m.role === 'sorter');
  for (const m of sorters) m.xp = 1_000_000;
  const sorter = sorters.sort((a, b) => paceOf(b) - paceOf(a))[0]!;
  assert.ok(paceOf(sorter) > 1, 'an expert sorter works faster than the standard pace');
  assert.match(personView(s, sorter.id)!.skillText, /pushes them to the holding rows \d+% faster/);
  // the conveyor backing up: the advice names the chutes and the holding rows, not sort lanes, racks or forklifts
  const advice = causeAdvice(s, 'sorting');
  assert.match(advice.detail, /chute in the sort hall/);
  assert.equal(advice.upgrade, undefined);
  assert.equal(sortingAdvice(s), null, 'the forecast reading (forklift lane, put-away) is a classic site\u2019s');
});
