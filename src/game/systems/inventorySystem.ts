/**
 * InventorySystem — keeps stock flowing between staging and racks and raises
 * stock/capacity alerts. Inventory numbers themselves are derived from pallet
 * locations (see computeInventory), so they only move when a pallet
 * physically lands somewhere.
 */
import { product } from '../../data/products';
import { createTask } from '../entities/factories';
import type { SimContext } from '../simulation/context';
import { computeInventory, notify, storageCounts } from '../simulation/helpers';
import { STORAGE } from '../config/balance';
import { taskPriority } from './taskSystem';
import { sortersOnDuty } from './staffSystem';

export function inventorySystem(ctx: SimContext): void {
  const { s, L } = ctx;
  if (s.tick % 30 !== 7) return;

  // Pallets in the sort lanes go into the racks once a sorter has scanned them (or straight away, unsorted,
  // when nobody is at the sort benches this shift: the lanes must not fill up with nobody to clear them).
  if (L.sortSlotIds.length) {
    const nobody = sortersOnDuty(s) === 0;
    for (const sid of L.sortSlotIds) {
      const pid = s.slots[sid]?.palletId;
      if (!pid) continue;
      const p = s.pallets[pid];
      if (!p || p.taskId || (!p.sorted && !nobody)) continue;
      const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
      createTask(s, 'putaway', { kind: 'slot', slotId: sid }, { kind: 'storage' }, {
        palletId: pid,
        shipmentId: sh?.type === 'inbound' ? sh.id : null,
        priority: taskPriority(s, 'putaway', null, null),
      });
    }
  }

  // Pallets parked in a staging lane with no outbound order go (back) into the racks.
  for (const d of L.docks) {
    for (const sid of d.stageSlots) {
      const pid = s.slots[sid]?.palletId;
      if (!pid) continue;
      const p = s.pallets[pid];
      if (!p || p.taskId) continue;
      const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
      if (sh && sh.type === 'outbound' && sh.status !== 'inTransit' && sh.status !== 'delivered') continue;
      if (sh && sh.type === 'inbound') p.shipmentId = sh.id;
      createTask(s, 'putaway', { kind: 'slot', slotId: sid }, { kind: 'storage' }, {
        palletId: pid,
        shipmentId: sh?.type === 'inbound' ? sh.id : null,
        priority: taskPriority(s, 'putaway', null, null),
      });
    }
  }

  // Allocated pallets that ended up back in a rack (manual moves) need a new pick.
  for (const p of Object.values(s.pallets)) {
    if (!p.shipmentId || p.taskId || p.loc.kind !== 'slot') continue;
    const sh = s.shipments[p.shipmentId];
    if (!sh || sh.type !== 'outbound' || (sh.status !== 'orderConfirmed' && sh.status !== 'picked' && sh.status !== 'loading')) continue;
    if (L.slots[p.loc.slotId]?.kind !== 'rack') continue;
    const truck = sh.truckId ? s.trucks[sh.truckId] ?? null : null;
    createTask(s, 'pick', { kind: 'slot', slotId: p.loc.slotId }, { kind: 'outbound', shipmentId: sh.id }, {
      palletId: p.id,
      shipmentId: sh.id,
      truckId: sh.truckId,
      priority: taskPriority(s, 'pick', truck, sh),
    });
  }

  // Low-stock alerts (once per SKU until it recovers).
  const inv = computeInventory(s, L);
  for (const sku of s.activeSkus) {
    const e = inv[sku];
    if (!e) continue;
    const pr = product(sku);
    const low = e.quantity < pr.reorderThreshold;
    const flagged = s.lowStockAlerted.includes(sku);
    if (low && !flagged) {
      s.lowStockAlerted.push(sku);
      notify(ctx, 'warning', `Low stock: ${pr.name}`, `${e.quantity} units left (reorder point ${pr.reorderThreshold}).`, { kind: 'site', id: sku });
    } else if (!low && flagged && e.quantity > pr.reorderThreshold * 1.25) {
      s.lowStockAlerted = s.lowStockAlerted.filter((x) => x !== sku);
    }
  }

  // Capacity alert with a cooldown.
  const c = storageCounts(s, L);
  const util = c.capacity ? (c.used + c.reserved) / c.capacity : 0;
  if (util >= STORAGE.nearFull && s.time - s.lastCapacityAlert > 240) {
    s.lastCapacityAlert = s.time;
    // stock left by clients who have gone cannot be shipped out: they collect it, or a new client for it would use it
    const left = leftoverPallets(ctx);
    notify(
      ctx,
      util >= 0.99 ? 'critical' : 'warning',
      util >= 0.99 ? 'Storage full' : `Storage ${Math.round(util * 100)}% full`,
      `Put-aways slow down and inbound pallets will back up in the staging lanes. ${
        left >= c.capacity * STORAGE.leftoverShare
          ? `${left} pallets in the racks were left by clients who have gone: they collect them a truckload at a time, or sign a client who stocks those products. Expand storage meanwhile.`
          : 'Expand storage or ship more out.'
      }`,
      { kind: 'warehouse', id: 'site' },
      true,
      'upgrades',
    );
  }
}

/** Pallets in the general racks that no client orders any more (its client has gone: see contractSystem). */
function leftoverPallets(ctx: SimContext): number {
  const { s, L } = ctx;
  let n = 0;
  for (const p of Object.values(s.pallets)) {
    const def = p.loc.kind === 'slot' ? L.slots[p.loc.slotId] : undefined;
    if (def?.kind === 'rack' && def.zone === 'general' && !s.activeSkus.includes(p.sku)) n++;
  }
  return n;
}
