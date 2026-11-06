/**
 * InventorySystem — keeps stock flowing between staging and racks and raises
 * stock/capacity alerts. Inventory numbers themselves are derived from pallet
 * locations (see computeInventory), so they only move when a pallet
 * physically lands somewhere.
 */
import type { Pallet, Shipment } from '../../types/game';
import { product } from '../../data/products';
import { createTask } from '../entities/factories';
import type { SimContext } from '../simulation/context';
import { computeInventory, leaveBy, notify, slotFree, storageCounts } from '../simulation/helpers';
import { stockedInbound } from './forkliftSystem';
import { STORAGE } from '../config/balance';
import { taskPriority } from './taskSystem';
import { sortersOnDuty } from './staffSystem';

export function inventorySystem(ctx: SimContext): void {
  const { s, L } = ctx;
  if (s.tick % 30 !== 7) return;

  // Pallets in the sort lanes go into the racks once a sorter has scanned them (or straight away, unsorted,
  // when nobody is at the sort benches this shift: the lanes must not fill up with nobody to clear them). At the hub
  // a scanned cage that arrived damaged goes to the repack bench first, when it has a free position and a sorter to
  // work it; a repacked one leaves the bench the way a sorted cage leaves a lane.
  if (L.sortSlotIds.length) {
    const nobody = sortersOnDuty(s) === 0;
    for (const sid of [...L.sortSlotIds, ...L.repackSlotIds]) {
      const pid = s.slots[sid]?.palletId;
      if (!pid) continue;
      const p = s.pallets[pid];
      if (!p || p.taskId || (!p.sorted && !nobody)) continue;
      // the hub's chute bank is the sorters' ground: a sorted cage an open order is short of goes on that order's
      // books here, and the sorter pushes every sorted cage to a holding row (staffSystem), where the pick finds it
      if (L.hub) {
        if (p.sorted && !p.damaged && L.slots[sid]!.kind === 'sort') crossDock(ctx, p, sid, false);
        continue;
      }
      const atBench = L.slots[sid]!.kind === 'repack';
      if (atBench && p.damaged) continue; // waiting for the sorter to repack it
      if (!atBench && p.sorted && p.damaged && !nobody) {
        const bench = L.repackSlotIds.find((id) => slotFree(s, id));
        if (bench) {
          const k = createTask(s, 'move', { kind: 'slot', slotId: sid }, { kind: 'slot', slotId: bench }, { palletId: pid, destSlot: bench, priority: taskPriority(s, 'move', null, null) });
          s.slots[bench]!.reservedBy = k.id;
          continue;
        }
      }
      // a parcel hub cross-docks: what an open order is short of goes straight from the sort lane to that order
      if (p.sorted && crossDock(ctx, p, sid)) continue;
      const sh = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
      createTask(s, 'putaway', { kind: 'slot', slotId: sid }, { kind: 'storage' }, {
        palletId: pid,
        shipmentId: sh?.type === 'inbound' ? sh.id : null,
        priority: taskPriority(s, 'putaway', null, null),
      });
    }
  }

  // Pallets parked in a staging lane (or the hub's holding strip) with no outbound order go (back) into the racks.
  for (const d of [...L.docks, { stageSlots: L.holdSlotIds }]) {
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

/**
 * Cross-docking, as a parcel hub does it: a sorted cage or pallet that an open outbound order is short of is allocated
 * to that order (the one that must leave soonest) and picked straight from the sort lane to its staging lane, never
 * into the racks: one forklift trip instead of a put-away and a pick. False when no order wants it.
 */
export function crossDock(ctx: SimContext, p: Pallet, slotId: string, pick = true): boolean {
  const { s } = ctx;
  const from = p.shipmentId ? s.shipments[p.shipmentId] : undefined;
  if (from?.type === 'outbound') return false;
  let best: Shipment | null = null;
  for (const sh of Object.values(s.shipments)) {
    if (sh.type !== 'outbound' || !sh.released || sh.short <= 0 || sh.collection) continue;
    if (sh.status !== 'orderConfirmed' && sh.status !== 'picked' && sh.status !== 'loading') continue;
    const line = sh.lines.find((l) => l.sku === p.sku);
    if (!line) continue;
    const have = sh.palletIds.filter((id) => s.pallets[id]?.sku === p.sku).length;
    if (have >= line.pallets) continue;
    if (!best || leaveBy(sh) < leaveBy(best)) best = sh;
  }
  if (!best) return false;
  // off the delivery's books (it counts as stocked), onto the order's
  if (from?.type === 'inbound') {
    from.crossDocked = (from.crossDocked ?? 0) + 1;
    stockedInbound(s, from);
  }
  p.shipmentId = best.id;
  best.palletIds.push(p.id);
  best.short = Math.max(0, best.short - 1);
  if (best.short === 0) best.steps.replenished ??= s.time;
  const truck = best.truckId ? (s.trucks[best.truckId] ?? null) : null;
  s.metrics.crossDockedToday = (s.metrics.crossDockedToday ?? 0) + 1;
  // (at the hub the sorter pushes it to a holding row first, and the pick is made from there)
  if (!pick) return true;
  createTask(s, 'pick', { kind: 'slot', slotId }, { kind: 'outbound', shipmentId: best.id }, {
    palletId: p.id,
    shipmentId: best.id,
    truckId: best.truckId,
    priority: taskPriority(s, 'pick', truck, best),
  });
  return true;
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
