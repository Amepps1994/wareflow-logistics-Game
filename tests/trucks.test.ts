import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, type Harness } from './harness';
import { ECONOMY, EXIT_ALLOWANCE, REPUTATION, TICK, TRUCK, onTimeReputation } from '../src/game/config/balance';
import { scheduleOutbound } from '../src/game/systems/scheduleSystem';
import { truckAtRest } from '../src/game/systems/truckSystem';
import { leaveBy } from '../src/game/simulation/helpers';
import { trackingView } from '../src/game/ui-model/views';
import { clockString } from '../src/utils/format';
import type { Truck } from '../src/types/game';

test('an arriving truck drives to the gate and checks in', () => {
  const h = harness({ tutorial: true });
  const t = () => h.s.trucks['TRK-2481']!;
  assert.equal(t().status, 'approaching');
  const ok = h.run(60, () => t().status === 'waitingAtGate' && t().checkedIn);
  assert.ok(ok, `status ${t().status}`);
  assert.equal(t().assignedDock, null, 'the tutorial truck waits for the player');
});

test('an assigned truck drives and reverses onto its dock without teleporting', () => {
  const h = harness({ tutorial: true });
  const t = () => h.s.trucks['TRK-2481']!;
  h.run(60, () => t().checkedIn);
  const r = h.cmd.assignDock('TRK-2481', 'D2');
  assert.ok(r.ok, r.message);
  assert.equal(h.s.docks.D2!.status, 'reserved');
  const seen = new Set<string>();
  let maxStep = 0;
  for (let i = 0; i < 30 * 120 && t().status !== 'unloading'; i++) {
    const before = t().pts.map((p) => ({ ...p }));
    h.sim.tick();
    seen.add(t().status);
    t().pts.forEach((p, k) => (maxStep = Math.max(maxStep, Math.hypot(p.x - before[k]!.x, p.z - before[k]!.z))));
  }
  assert.equal(t().status, 'unloading');
  assert.ok(seen.has('movingToDock') && seen.has('docking'), [...seen].join(', '));
  assert.equal(h.s.docks.D2!.status, 'occupied');
  // the fastest any chain point may move in one tick, with a small margin for trailer swing
  assert.ok(maxStep < TRUCK.roadSpeed * TICK * 1.6, `largest step ${maxStep.toFixed(3)} m`);
});

test('a truck assigned to a busy dock queues and docks when it frees up', () => {
  const h = harness({ tutorial: true });
  const t = () => h.s.trucks['TRK-2481'];
  // TRK-2489 (waiting in staging) takes Dock 2 first
  assert.ok(h.cmd.assignDock('TRK-2489', 'D2').ok);
  h.run(60, () => !!t()?.checkedIn);
  const r = h.cmd.assignDock('TRK-2481', 'D2');
  assert.ok(r.ok);
  assert.match(r.message, /queued/);
  assert.ok(h.s.docks.D2!.queue.includes('TRK-2481'));
  const docked = h.run(900, () => t()?.assignedDock === 'D2' && t()?.status === 'unloading');
  assert.ok(docked, `TRK-2481 is ${t()?.status}`);
  const first = h.s.trucks['TRK-2489'];
  assert.ok(!first || first.status === 'leaving' || first.status === 'inTransit', `the first truck loaded and pulled away (${first?.status})`);
});

test('trucks due at the same moment enter the road one at a time', () => {
  const h = harness();
  quiet(h.s);
  for (let i = 0; i < 4; i++) h.cmd.debug.spawnTruck(i % 2 ? 'outbound' : 'inbound');
  let minGap = Infinity;
  h.run(240, () => {
    const live = Object.values(h.s.trucks).filter((x) => x.spawned && (x.status === 'approaching' || x.status === 'waitingAtGate'));
    for (let a = 0; a < live.length; a++)
      for (let b = a + 1; b < live.length; b++) {
        const pa = live[a]!.pts[0]!;
        const pb = live[b]!.pts[0]!;
        minGap = Math.min(minGap, Math.hypot(pa.x - pb.x, pa.z - pb.z));
      }
    return false;
  });
  assert.ok(minGap > 3, `closest approach ${minGap.toFixed(2)} m`);
});

test('hold parks a truck in staging and depart sends it off site', () => {
  const h = harness({ tutorial: true });
  const id = 'TRK-2481';
  h.run(60, () => !!h.s.trucks[id]?.checkedIn);
  assert.ok(h.cmd.holdTruck(id, true).ok);
  assert.ok(h.run(90, () => h.s.trucks[id]?.status === 'queued' && !h.s.trucks[id]?.motion), `status ${h.s.trucks[id]?.status}`);
  const stall = h.s.trucks[id]!.stall;
  assert.notEqual(stall, null);
  assert.equal(h.s.stalls[stall!], id);
  const r = h.cmd.departTruck(id);
  assert.ok(r.ok, r.message);
  assert.ok(h.run(240, () => !h.s.trucks[id]), 'the truck left the map');
  assert.ok(!h.s.stalls.includes(id), 'its staging bay is free again');
});

/** The tutorial's inbound truck docked at Dock 2 by the player, with nothing off it yet. */
function unloadingAtDock2(): Harness {
  const h = harness({ tutorial: true });
  quiet(h.s);
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  assert.ok(h.cmd.assignDock('TRK-2481', 'D2').ok);
  assert.ok(h.run(200, () => h.s.trucks['TRK-2481']?.status === 'unloading'), 'docked');
  return h;
}

test('sending a part-unloaded truck away pays for what came off and turns back the forklifts heading for it', () => {
  const h = unloadingAtDock2();
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  const heading = () =>
    Object.values(h.s.tasks).find((k) => k.truckId === t.id && k.status === 'active' && k.from.kind === 'truck' && k.forkliftId && !h.s.forklifts[k.forkliftId]!.carried);
  assert.ok(h.run(600, () => sh.picked >= 2 && !!heading()), `pallets off and a forklift on its way (picked ${sh.picked})`);
  const f = h.s.forklifts[heading()!.forkliftId!]!;
  const picked = sh.picked;
  const total = sh.totalPallets;
  const cash = h.s.economy.cash;
  const completed = h.s.metrics.completedToday;
  const r = h.cmd.departTruck(t.id);
  assert.ok(r.ok, r.message);
  assert.equal(f.taskId, null, 'the forklift on its way turned back');
  assert.equal(sh.status, 'delivered');
  assert.equal(sh.totalPallets, total, 'the order size is not rewritten');
  assert.equal(sh.revenueEarned, Math.round(sh.revenue * (picked / total) * (1 + ECONOMY.onTimeBonusShare)), 'paid pro rata');
  assert.ok(h.s.economy.cash > cash, 'the money is in');
  assert.equal(h.s.metrics.completedToday, completed + 1);
  assert.equal(h.s.metrics.onTimeWindow.at(-1), false, 'a part delivery is not an on-time one');
  assert.ok(h.run(240, () => !h.s.trucks[t.id]), 'it left');
  assert.equal(sh.picked, picked, 'nothing more came off the departing truck');
  assert.equal(sh.palletIds.filter((id) => h.s.pallets[id]).length, picked, 'only the pallets that came off stay on site');
});

test('a late delivery sent away part-unloaded still pays its penalty and counts as late', () => {
  const h = unloadingAtDock2();
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  assert.ok(h.run(600, () => sh.picked >= 2), 'pallets off');
  sh.deadline = h.s.time - 60;
  const rep = h.s.reputation;
  const late = h.s.metrics.lateToday;
  assert.ok(h.cmd.departTruck(t.id).ok);
  assert.equal(sh.late, true);
  assert.ok(sh.penaltyCharged > 0, 'penalised');
  assert.equal(h.s.metrics.lateToday, late + 1);
  assert.ok(h.s.reputation < rep);
});

test('sending a truck away before anything came off refuses the delivery', () => {
  const h = unloadingAtDock2();
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  assert.equal(sh.picked, 0);
  const rep = h.s.reputation;
  const cash = h.s.economy.cash;
  assert.ok(h.cmd.departTruck(t.id).ok);
  assert.equal(sh.status, 'cancelled');
  assert.equal(h.s.reputation, rep - 3);
  assert.equal(h.s.economy.cash, cash);
  assert.ok(h.run(240, () => !h.s.trucks[t.id]), 'it left');
  assert.ok(Object.values(h.s.tasks).every((k) => k.truckId !== t.id), 'no job for it is left');
  assert.ok(Object.values(h.s.forklifts).every((f) => !f.carried), 'nothing was taken off it');
});

test('an inbound truck part-unloaded and moved to staging is sent away like from its door: paid for what came off', () => {
  const h = unloadingAtDock2();
  const t = h.s.trucks['TRK-2481']!;
  const sh = h.s.shipments[t.shipmentId]!;
  const busy = () => Object.values(h.s.tasks).some((k) => k.truckId === t.id && k.status === 'active');
  // once two pallets are off, both forklifts are called away ("Drive here"), so the truck can be moved
  assert.ok(
    h.run(900, () => {
      if (sh.picked < 2) return false;
      for (const f of Object.values(h.s.forklifts)) if (!f.manual && !f.carried) h.cmd.forkliftMoveTo(f.id, f.x, f.z);
      return !busy();
    }),
    `pallets off and the forklifts called away (picked ${sh.picked})`,
  );
  const r0 = h.cmd.moveTruckToStaging(t.id);
  assert.ok(r0.ok, r0.message);
  assert.ok(h.run(120, () => truckAtRest(t) === 'stall'), `in staging (${t.status})`);
  const picked = sh.picked;
  const total = sh.totalPallets;
  const aboard = t.cargo.length;
  const cash = h.s.economy.cash;
  const rep = h.s.reputation;
  const completed = h.s.metrics.completedToday;
  const r = h.cmd.departTruck(t.id);
  assert.ok(r.ok, r.message);
  assert.equal(sh.status, 'delivered');
  assert.equal(sh.revenueEarned, Math.round(sh.revenue * (picked / total) * (1 + ECONOMY.onTimeBonusShare)), 'paid pro rata');
  assert.ok(h.s.economy.cash > cash, 'the money is in');
  assert.equal(h.s.metrics.completedToday, completed + 1);
  const record = rep + onTimeReputation(rep) + REPUTATION.partial * (1 - picked / total);
  assert.ok(Math.abs(h.s.reputation - record) < 1e-9, `the delivery’s own record (${record}), not a refusal (${h.s.reputation})`);
  assert.ok(h.s.notifications.some((n) => n.title === `${t.id} sent away with ${aboard} pallets`), 'told what went back');
  assert.ok(h.run(240, () => !h.s.trucks[t.id]), 'it left');
  assert.equal(sh.picked, picked, 'nothing more came off it');
  assert.ok(Object.values(h.s.tasks).every((k) => k.truckId !== t.id), 'no job for it is left');
  assert.equal(sh.palletIds.filter((id) => h.s.pallets[id]).length, picked, 'only the pallets that came off stay on site');
});

/** An outbound truck short of stock, docked and part-loaded, with no forklift working it. */
function partLoadedAndStalled(h: Harness): { t: () => Truck; shId: string } {
  quiet(h.s);
  h.cmd.holdTruck('TRK-2481', true); // the inbound delivery stays out of the way
  const id = scheduleOutbound(h.ctx(), { sku: 'PLC-40', pallets: 8, etaMinutes: 1 })!;
  const sh = h.s.shipments[id]!;
  assert.equal(sh.short, 2, 'six in stock, so the order is two short');
  sh.deadline += 3000; // nothing gives up on it during the test
  const t = () => h.s.trucks[sh.truckId!]!;
  const busy = () => Object.values(h.s.tasks).some((k) => k.truckId === t().id && k.status === 'active');
  assert.ok(h.run(900, () => truckAtRest(t()) === 'dock' && sh.loaded === 6 && !busy()), `loaded what there is (${sh.loaded}/${sh.totalPallets}, ${t().status})`);
  return { t, shId: id };
}

test('an outbound truck moved to staging part-loaded is dispatched with its pallets rather than turned away', () => {
  const h = harness();
  const { t, shId } = partLoadedAndStalled(h);
  const sh = h.s.shipments[shId]!;
  assert.ok(h.cmd.moveTruckToStaging(t().id).ok);
  assert.ok(h.run(120, () => truckAtRest(t()) === 'stall'), 'in staging');
  const onBoard = t().cargo.length;
  const r = h.cmd.departTruck(t().id);
  assert.ok(r.ok, r.message);
  assert.notEqual(sh.status, 'cancelled', 'not cancelled');
  assert.ok(h.s.notifications.some((n) => n.title === `${t().id} dispatched part-loaded`), 'told it left part-loaded');
  assert.ok(h.run(900, () => sh.status === 'delivered'), `delivered (${sh.status})`);
  assert.equal(sh.loaded, onBoard);
  assert.equal(sh.revenueEarned, Math.round(sh.revenue * (onBoard / sh.totalPallets) * (1 + ECONOMY.onTimeBonusShare)), 'paid for the pallets on board');
});

test('holding or re-assigning a truck does not bring its offline dock back', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  const t = h.s.trucks['TRK-2481']!;
  const d2 = h.s.docks.D2!;
  const d3 = h.s.docks.D3!;
  // booked on Dock 2 while still on the road, then the door fails
  assert.ok(h.cmd.assignDock(t.id, 'D2').ok);
  assert.equal(d2.status, 'reserved');
  d2.status = 'offline';
  d2.offlineUntil = h.s.time + 600;
  assert.ok(h.cmd.holdTruck(t.id, true).ok);
  assert.equal(d2.truckId, null);
  assert.equal(d2.status, 'offline', 'a hold does not repair the door');
  d2.status = 'available';
  d2.offlineUntil = 0;
  assert.ok(h.cmd.assignDock(t.id, 'D3').ok);
  d3.status = 'offline';
  d3.offlineUntil = h.s.time + 600;
  assert.ok(h.cmd.assignDock(t.id, 'D2').ok);
  assert.equal(d3.truckId, null);
  assert.equal(d3.status, 'offline', 'nor does moving the booking');
});

test('releasing a hold hands the truck back to the autopilot', () => {
  const h = harness();
  quiet(h.s);
  const t = h.s.trucks['TRK-2489']!; // outbound, waiting in staging
  assert.ok(h.cmd.holdTruck(t.id, true).ok);
  assert.equal(t.manual, true);
  h.run(60);
  assert.equal(t.assignedDock, null, 'held');
  assert.ok(h.cmd.holdTruck(t.id, false).ok);
  assert.equal(t.manual, false, 'back with the autopilot');
  assert.ok(h.run(60, () => !!t.assignedDock), 'the autopilot docks it again');
});

test('a short outbound truck under the player’s orders is told once that it has missed its departure', () => {
  const h = harness();
  quiet(h.s);
  // nothing in stock and nothing coming: the order stays short
  const id = scheduleOutbound(h.ctx(), { sku: 'TPE-48', pallets: 2, etaMinutes: 1 })!;
  const sh = h.s.shipments[id]!;
  assert.equal(sh.short, 2);
  const t = () => h.s.trucks[sh.truckId!]!;
  assert.ok(h.run(120, () => t().checkedIn), 'at the gate');
  assert.ok(h.cmd.assignDock(t().id, 'D3').ok);
  assert.ok(h.run(200, () => truckAtRest(t()) === 'dock'), 'docked by hand');
  const title = `${t().id} has missed its departure`;
  sh.deadline = h.s.time + sh.transitTime + EXIT_ALLOWANCE - 1; // its leave-by time has just passed
  h.run(30);
  assert.equal(h.s.notifications.filter((n) => n.title === title).length, 1, 'one warning');
  assert.deepEqual(h.s.notifications.find((n) => n.title === title)!.entity, { kind: 'truck', id: t().id }, 'linked to the truck');
  assert.equal(truckAtRest(t()), 'dock', 'still the player’s to dispatch');
  h.run(60);
  assert.equal(h.s.notifications.filter((n) => n.title === title).length, 1, 'said once');
  // handed back to the autopilot, it leaves with what it has
  t().manual = false;
  assert.ok(h.run(30, () => truckAtRest(t()) !== 'dock'), 'the autopilot dispatched it');
  assert.ok(h.s.notifications.some((n) => n.title === `${t().id} left part-loaded`));
});

test('the autopilot sends a short outbound truck off part-loaded at its leave-by time, so it still reaches the customer on time', () => {
  const h = harness();
  quiet(h.s);
  h.cmd.holdTruck('TRK-2481', true); // the inbound delivery stays out of the way
  const id = scheduleOutbound(h.ctx(), { sku: 'PLC-40', pallets: 8, etaMinutes: 1 })!;
  const sh = h.s.shipments[id]!;
  assert.equal(sh.short, 2, 'six in stock, so the order is two short');
  const t = () => h.s.trucks[sh.truckId!]!;
  let delayed = false;
  const watch = (until: () => boolean) => () => {
    delayed ||= trackingView(h.s, sh).status === 'Delayed';
    return until();
  };
  assert.ok(h.run(900, watch(() => t().status === 'leaving')), `the autopilot gave up on the missing pallets (${t().status}, ${sh.loaded}/${sh.totalPallets})`);
  assert.equal(sh.loaded, 6, 'with what there is');
  assert.ok(h.s.notifications.some((n) => n.title === `${t().id} left part-loaded`));
  const after = h.s.time - leaveBy(sh);
  assert.ok(after > 0 && after <= TICK + 1e-9, `pulled out as its leave-by time passed (${after.toFixed(3)} s after)`);
  assert.ok(h.run(900, watch(() => sh.status === 'delivered')), `delivered (${sh.status})`);
  assert.equal(sh.late, false, `delivered ${clockString(sh.steps.delivered!)}, due ${clockString(sh.deadline)}`);
  assert.equal(sh.penaltyCharged, 0);
  assert.equal(delayed, false, 'never shown as Delayed: it left in time');
});
