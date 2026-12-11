using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;

namespace WareFlow.Sim.Systems
{
    /// <summary>
    /// InventorySystem (the original `systems/inventorySystem.ts`): keeps stock flowing between staging and racks and
    /// raises stock/capacity alerts. Inventory numbers themselves are derived from pallet locations (ComputeInventory),
    /// so they only move when a pallet physically lands somewhere.
    /// </summary>
    public static class InventorySystem
    {
        public static void Run(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            if (s.tick % 30 != 7) return;
            // frozen goods out of the cold chain too long (ColdChain)
            ColdChain.Run(ctx);
            // round 5: the racking (knocks found, bays offloaded and repaired) and the next cycle count in a quiet moment
            Racking.Run(ctx);
            StockSystem.BookCount(ctx);

            // Pallets in the sort lanes go into the racks once a sorter has scanned them (or straight away, unsorted, when
            // nobody is at the sort benches this shift). At the hub a scanned cage that arrived damaged goes to the repack
            // bench first; a repacked one leaves the bench the way a sorted cage leaves a lane.
            if (L.sortSlotIds.Count > 0)
            {
                bool nobody = StaffSystem.SortersOnDuty(s) == 0;
                var ids = new List<string>(L.sortSlotIds);
                ids.AddRange(L.repackSlotIds);
                foreach (var sid in ids)
                {
                    string pid = s.slots[sid]?.palletId;
                    if (string.IsNullOrEmpty(pid)) continue;
                    var p = s.pallets[pid];
                    if (p == null || !string.IsNullOrEmpty(p.taskId) || (p.sorted != true && !nobody)) continue;
                    // the hub's chute bank is the sorters' ground: a sorted cage an open order is short of goes on that
                    // order's books here, and the sorter pushes every sorted cage to a holding row (StaffSystem)
                    if (L.hub)
                    {
                        if (p.sorted == true && !p.damaged && L.slots[sid].kind == SlotKind.sort)
                        {
                            // ...but only while a holding row position can take it, since the pick is made from the row. One
                            // booked with the rows full left its order short of nothing, so the truck at the door neither left
                            // part-loaded at its time nor gave the door up to a truck with its load staged, and the rows,
                            // emptied only by those loads, stayed full: every door held for good (Audit 10). Off the books
                            // again, the order is short as it really is, and waits, gives way or leaves the way a short one does.
                            if (StaffSystem.HasRowSlot(ctx, p.sku)) CrossDock(ctx, p, sid, false);
                            else Unbook(s, p);
                        }
                        continue;
                    }
                    bool atBench = L.slots[sid].kind == SlotKind.repack;
                    if (atBench && p.damaged) continue; // waiting for the sorter to repack it
                    if (!atBench && p.sorted == true && p.damaged && !nobody)
                    {
                        string bench = L.repackSlotIds.FindFirst(id => Helpers.SlotFree(s, id));
                        if (bench != null)
                        {
                            var k = Factories.CreateTask(s, TaskType.move, new EndpointSlot(sid), new EndpointSlot(bench), new TaskOpts { palletId = pid, destSlot = bench, priority = TaskSystem.TaskPriority(s, TaskType.move, null, null) });
                            s.slots[bench].reservedBy = k.id;
                            continue;
                        }
                    }
                    // a parcel hub cross-docks: what an open order is short of goes straight from the sort lane to that order
                    if (p.sorted == true && CrossDock(ctx, p, sid)) continue;
                    var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
                    Factories.CreateTask(s, TaskType.putaway, new EndpointSlot(sid), new EndpointStorage(), new TaskOpts
                    {
                        palletId = pid,
                        shipmentId = sh?.type == ShipmentType.inbound ? sh.id : null,
                        priority = TaskSystem.TaskPriority(s, TaskType.putaway, null, null),
                    });
                }
            }

            // Pallets parked in a staging lane (or the hub's holding strip) with no outbound order go (back) into the racks.
            var lanes = new List<List<string>>();
            foreach (var d in L.docks) lanes.Add(d.stageSlots);
            lanes.Add(L.holdSlotIds);
            foreach (var stageSlots in lanes)
            {
                foreach (var sid in stageSlots)
                {
                    string pid = s.slots[sid]?.palletId;
                    if (string.IsNullOrEmpty(pid)) continue;
                    var p = s.pallets[pid];
                    if (p == null || !string.IsNullOrEmpty(p.taskId)) continue;
                    var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
                    if (sh != null && sh.type == ShipmentType.outbound && sh.status != ShipmentStatus.inTransit && sh.status != ShipmentStatus.delivered) continue;
                    if (sh != null && sh.type == ShipmentType.inbound) p.shipmentId = sh.id;
                    Factories.CreateTask(s, TaskType.putaway, new EndpointSlot(sid), new EndpointStorage(), new TaskOpts
                    {
                        palletId = pid,
                        shipmentId = sh?.type == ShipmentType.inbound ? sh.id : null,
                        priority = TaskSystem.TaskPriority(s, TaskType.putaway, null, null),
                    });
                }
            }

            // Allocated pallets that ended up back in a rack (manual moves) need a new pick.
            foreach (var p in s.pallets.Values)
            {
                if (string.IsNullOrEmpty(p.shipmentId) || !string.IsNullOrEmpty(p.taskId) || !(p.loc is PalletInSlot ps)) continue;
                var sh = s.shipments[p.shipmentId];
                if (sh == null || sh.type != ShipmentType.outbound || (sh.status != ShipmentStatus.orderConfirmed && sh.status != ShipmentStatus.picked && sh.status != ShipmentStatus.loading)) continue;
                if (L.slots[ps.slotId]?.kind != SlotKind.rack) continue;
                var truck = !string.IsNullOrEmpty(sh.truckId) ? s.trucks[sh.truckId] : null;
                Factories.CreateTask(s, TaskType.pick, new EndpointSlot(ps.slotId), new EndpointOutbound(sh.id), new TaskOpts
                {
                    palletId = p.id,
                    shipmentId = sh.id,
                    truckId = sh.truckId,
                    priority = TaskSystem.TaskPriority(s, TaskType.pick, truck, sh),
                });
            }

            // Low-stock alerts (once per SKU until it recovers).
            var inv = Helpers.ComputeInventory(s, L);
            foreach (var sku in s.activeSkus)
            {
                var e = inv[sku];
                if (e == null) continue;
                var pr = Products.Product(sku);
                bool low = e.quantity < pr.reorderThreshold;
                bool flagged = s.lowStockAlerted.Contains(sku);
                if (low && !flagged)
                {
                    s.lowStockAlerted.Add(sku);
                    Helpers.Notify(ctx, NotificationSeverity.warning, $"Low stock: {pr.name}", $"{Js.S(e.quantity)} units left (reorder point {Js.S(pr.reorderThreshold)}).", new EntityRef(EntityKind.site, sku));
                }
                else if (!low && flagged && e.quantity > pr.reorderThreshold * 1.25)
                {
                    s.lowStockAlerted = s.lowStockAlerted.Filter(x => x != sku);
                }
            }

            // Capacity alert with a cooldown.
            var c = Helpers.StorageCounts(s, L);
            double util = c.capacity != 0 ? (double)(c.used + c.reserved) / c.capacity : 0;
            if (util >= STORAGE.nearFull && s.time - s.lastCapacityAlert > 240)
            {
                s.lastCapacityAlert = s.time;
                // stock left by clients who have gone cannot be shipped out: they collect it, or a new client for it would use it
                int left = LeftoverPallets(ctx);
                string tail = left >= c.capacity * STORAGE.leftoverShare
                    ? $"{left} pallets in the racks were left by clients who have gone: they collect them a truckload at a time, or sign a client who stocks those products. Expand storage meanwhile."
                    : "Expand storage or ship more out.";
                Helpers.Notify(
                    ctx,
                    util >= 0.99 ? NotificationSeverity.critical : NotificationSeverity.warning,
                    util >= 0.99 ? "Storage full" : $"Storage {Js.S(JsMath.Round(util * 100))}% full",
                    $"Put-aways slow down and inbound pallets will back up in the staging lanes. {tail}",
                    new EntityRef(EntityKind.warehouse, "site"),
                    true,
                    NotificationLink.upgrades);
            }
        }

        /// <summary>
        /// A cage at the hub's chute bank taken off the outbound order it was booked to (InventorySystem.Run: no holding row
        /// position can take it). It counts as stock again, as it did before it was booked, and the order is short of it.
        /// </summary>
        static void Unbook(GameState s, Pallet p)
        {
            var sh = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
            if (sh == null || sh.type != ShipmentType.outbound) return;
            sh.palletIds.Remove(p.id);
            sh.@short++;
            p.shipmentId = null;
        }

        /// <summary>
        /// Cross-docking, as a parcel hub does it: a sorted cage or pallet that an open outbound order is short of is
        /// allocated to that order (the one that must leave soonest) and picked straight from the sort lane to its staging
        /// lane, never into the racks. False when no order wants it.
        /// </summary>
        public static bool CrossDock(SimContext ctx, Pallet p, string slotId, bool pick = true)
        {
            var s = ctx.s;
            var from = !string.IsNullOrEmpty(p.shipmentId) ? s.shipments[p.shipmentId] : null;
            if (from?.type == ShipmentType.outbound) return false;
            Shipment best = null;
            foreach (var sh in s.shipments.ValuesInPlace)
            {
                if (sh.type != ShipmentType.outbound || !sh.released || sh.@short <= 0 || sh.collection) continue;
                if (sh.status != ShipmentStatus.orderConfirmed && sh.status != ShipmentStatus.picked && sh.status != ShipmentStatus.loading) continue;
                var line = sh.lines.FindFirst(l => l.sku == p.sku);
                if (line == null) continue;
                int have = sh.palletIds.Count(id => s.pallets[id]?.sku == p.sku);
                if (have >= line.pallets) continue;
                if (best == null || Helpers.LeaveBy(sh) < Helpers.LeaveBy(best)) best = sh;
            }
            if (best == null) return false;
            // off the delivery's books (it counts as stocked), onto the order's
            if (from?.type == ShipmentType.inbound)
            {
                from.crossDocked = (from.crossDocked ?? 0) + 1;
                ForkliftSystem.StockedInbound(s, from);
            }
            p.shipmentId = best.id;
            best.palletIds.Add(p.id);
            best.@short = Math.Max(0, best.@short - 1);
            if (best.@short == 0) best.steps.replenished ??= s.time;
            var truck = !string.IsNullOrEmpty(best.truckId) ? s.trucks[best.truckId] : null;
            s.metrics.crossDockedToday = (s.metrics.crossDockedToday ?? 0) + 1;
            // (at the hub the sorter pushes it to a holding row first, and the pick is made from there)
            if (!pick) return true;
            Factories.CreateTask(s, TaskType.pick, new EndpointSlot(slotId), new EndpointOutbound(best.id), new TaskOpts
            {
                palletId = p.id,
                shipmentId = best.id,
                truckId = best.truckId,
                priority = TaskSystem.TaskPriority(s, TaskType.pick, truck, best),
            });
            return true;
        }

        /// <summary>Pallets in the general racks that no client orders any more (its client has gone: see contractSystem).</summary>
        static int LeftoverPallets(SimContext ctx)
        {
            var s = ctx.s;
            var L = ctx.L;
            int n = 0;
            foreach (var p in s.pallets.ValuesInPlace)
            {
                var def = p.loc is PalletInSlot ps ? L.slots[ps.slotId] : null;
                if (def?.kind == SlotKind.rack && def.zone == SlotZone.general && !s.activeSkus.Contains(p.sku)) n++;
            }
            return n;
        }
    }
}
