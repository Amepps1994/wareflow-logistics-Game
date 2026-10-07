import { test } from 'node:test';
import assert from 'node:assert/strict';
import { harness, quiet, fillRacks } from './harness';
import { computeInventory, stockOnHand } from '../src/game/simulation/helpers';

test('stock rises only when a pallet lands in a rack', () => {
  const h = harness({ tutorial: true });
  h.run(60, () => !!h.s.trucks['TRK-2481']?.checkedIn);
  h.cmd.assignDock('TRK-2481', 'D2');
  const shipId = h.s.trucks['TRK-2481']!.shipmentId;
  const ids = [...h.s.shipments[shipId]!.palletIds];
  let stock = stockOnHand(h.s, h.L());
  let rises = 0;
  let rogue = 0;
  const where = () => new Map(ids.map((id) => [id, h.s.pallets[id]?.loc.kind ?? 'gone']));
  let prev = where();
  const allStored = () => ids.every((id) => {
    const p = h.s.pallets[id];
    return p?.loc.kind === 'slot' && h.L().slots[p.loc.slotId]?.kind === 'rack';
  });
  for (let i = 0; i < 30 * 400 && !allStored(); i++) {
    h.sim.tick();
    const now = stockOnHand(h.s, h.L());
    const cur = where();
    if (now > stock) {
      rises++;
      // some pallet of this delivery must have gone from the forks into a slot this very tick
      const landed = ids.some((id) => prev.get(id) === 'forklift' && cur.get(id) === 'slot');
      if (!landed) rogue++;
    }
    stock = now;
    prev = cur;
  }
  assert.equal(h.s.shipments[shipId]!.status, 'delivered');
  assert.equal(rises, 8, 'one rise per pallet');
  assert.equal(rogue, 0);
});

test('inventory view separates stored, incoming and staged units', () => {
  const h = harness();
  const inv = computeInventory(h.s, h.L());
  // TRK-2481 carries 5 pallets of BX-M and 3 of HLM-Y
  assert.ok(inv['BX-M']!.incoming >= 5 * 60, `incoming BX-M ${inv['BX-M']!.incoming}`);
  assert.ok(inv['HLM-Y']!.incoming > 0);
  // TRK-2489's order is staged at Dock 3: GLV-N and BX-M
  assert.ok(inv['GLV-N']!.staged > 0);
  assert.equal(inv['BX-M']!.quantity, 334);
});

test('when racks and staging are full, unloading stops with a reason', () => {
  const h = harness({ tutorial: true });
  quiet(h.s);
  // wait until the opening load at Dock 1 has gone, then fill racks and staging lanes
  h.run(180, () => !!h.s.trucks['TRK-2481']?.checkedIn && !h.s.trucks['TRK-2206']);
  fillRacks(h);
  const L = h.L();
  for (const d of L.docks) for (const sid of d.stageSlots) {
    const st = h.s.slots[sid]!;
    if (!st.palletId && !st.reservedBy) st.reservedBy = 'blocked-for-test';
  }
  h.cmd.assignDock('TRK-2481', 'D2');
  h.run(150, () => h.s.trucks['TRK-2481']?.status === 'unloading' || h.s.trucks['TRK-2481']?.status === 'waiting');
  h.run(10);
  const unloads = Object.values(h.s.tasks).filter((k) => k.type === 'unload' && k.truckId === 'TRK-2481');
  assert.ok(unloads.length > 0);
  assert.ok(unloads.every((k) => k.status === 'pending'), 'nothing could start');
  assert.ok(unloads.some((k) => /Storage full/.test(k.blockedReason)), unloads.map((k) => k.blockedReason).join('; '));
  assert.equal(h.s.trucks['TRK-2481']!.cargo.length, 8);
});

test('a low-stock warning is raised once per product until it recovers', () => {
  const h = harness();
  quiet(h.s);
  const L = h.L();
  // remove all but one pallet of plastic containers
  const plc = Object.values(h.s.pallets).filter((p) => p.sku === 'PLC-40' && p.loc.kind === 'slot' && L.slots[p.loc.slotId]?.kind === 'rack');
  for (const p of plc.slice(1)) {
    if (p.loc.kind === 'slot') h.s.slots[p.loc.slotId]!.palletId = null;
    delete h.s.pallets[p.id];
  }
  const count = () => h.s.notifications.filter((n) => n.title === 'Low stock: Plastic Container').length;
  h.run(5);
  assert.equal(count(), 1);
  h.run(30);
  assert.equal(count(), 1, 'not repeated');
  assert.ok(h.s.lowStockAlerted.includes('PLC-40'));
});
