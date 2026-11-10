using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Layout;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.SlowStock;
using static WareFlow.Sim.Layout.Site;

namespace WareFlow.Sim.Systems
{
    /// <summary>One running client's product sitting in the racks with next to no orders for it (Config.SlowStock).</summary>
    public sealed class SlowLine
    {
        public string sku;
        public string contractId;
        public string client;
        /// <summary>Pallets free in the racks (on no order, not moving), and how many would go back (all but SLOW.keep).</summary>
        public int pallets;
        public int back;
        /// <summary>Game days the oldest of them has been in.</summary>
        public double days;
        /// <summary>A collection of it the player asked for is booked and not yet on the road.</summary>
        public bool booked;
    }

    /// <summary>
    /// Slow stock (Config.SlowStock): finds a running client's products that sit in the racks unordered, and books the
    /// collection when the player asks the client to take them back (a Shipment.collection marked returned, at the
    /// collection's handling fee, which ContractSystem leaves booked although the product is under contract). Read-only
    /// apart from that booking; nothing runs on its own.
    /// </summary>
    public static class SlowStockSystem
    {
        /// <summary>Free pallets in the racks by product: in a rack slot, on no order, not being moved; and the oldest's arrival.</summary>
        static Dictionary<string, (int n, double oldest)> FreeInRacks(GameState s, SiteLayout L)
        {
            var o = new Dictionary<string, (int, double)>();
            foreach (var p in s.pallets.ValuesInPlace)
            {
                if (!string.IsNullOrEmpty(p.shipmentId) || !string.IsNullOrEmpty(p.taskId) || !(p.loc is PalletInSlot ps) || L.slots[ps.slotId]?.kind != SlotKind.rack) continue;
                o.TryGetValue(p.sku, out var have);
                o[p.sku] = (have.Item1 + 1, have.Item1 == 0 ? p.receivedAt : Math.Min(have.Item2, p.receivedAt));
            }
            return o;
        }

        /// <summary>A collection of this product the player asked for, still to leave the site.</summary>
        static bool Booked(GameState s, string sku)
        {
            foreach (var sh in s.shipments.ValuesInPlace)
                if (sh.returned == true && ContractSystem.Collecting(sh) && sh.lines.Any(l => l.sku == sku)) return true;
            return false;
        }

        /// <summary>The site's slow products now, the most pallets first.</summary>
        public static List<SlowLine> Lines(GameState s)
        {
            var o = new List<SlowLine>();
            if (s.contracts?.active == null) return o;
            var L = GetLayout(s);
            var free = FreeInRacks(s, L);
            var seen = new HashSet<string>();
            foreach (var c in s.contracts.active.ValuesInPlace)
            {
                if (c.status != ContractStatus.active) continue;
                foreach (var sku in c.skus)
                {
                    if (!seen.Add(sku) || !free.TryGetValue(sku, out var f)) continue;
                    double demand = s.slotting?.demand?[sku] ?? 0;
                    double days = (s.time - f.oldest) / DAY_SIM_SECONDS;
                    bool booked = Booked(s, sku);
                    if (!booked && (f.n < SLOW.minPallets || days < SLOW.minDays || demand >= SLOW.demandBelow)) continue;
                    // one truckload goes at a time: the largest of the client's trucks
                    int load = 0;
                    foreach (var k in c.terms.truckKinds) load = Math.Max(load, Vehicles.TRUCK_SPECS[k].capacity[1]);
                    if (load == 0) load = Vehicles.TRUCK_SPECS[TruckKind.semi].capacity[1];
                    o.Add(new SlowLine { sku = sku, contractId = c.id, client = c.client, pallets = f.n, back = Math.Min(load, Math.Max(0, f.n - SLOW.keep)), days = days, booked = booked });
                }
            }
            o.StableSort((a, b) => b.pallets - a.pallets != 0 ? b.pallets - a.pallets : string.CompareOrdinal(a.sku, b.sku));
            return o;
        }

        /// <summary>Ask the client to take this product's slow pallets back: a collection booked at the handling fee, SLOW.keep left.</summary>
        public static ServiceResult Return(SimContext ctx, string sku)
        {
            var s = ctx.s;
            var line = Lines(s).FindFirst(l => l.sku == sku);
            if (line == null) return new ServiceResult { ok = false, message = $"{Products.Product(sku)?.name ?? sku} is not slow stock now: it is ordered, or too little of it is in the racks." };
            if (line.booked) return new ServiceResult { ok = false, message = $"{line.client} is already taking {Products.Product(sku).name} back." };
            if (line.back <= 0) return new ServiceResult { ok = false, message = "Nothing to send back beyond what the site keeps." };
            var c = s.contracts.active[line.contractId];
            var booking = ScheduleSystem.ContractBooking(c).Copy();
            booking.rateOut = COLLECTION.feePerPallet;
            booking.expressShare = 0;
            string id = ScheduleSystem.ScheduleOutbound(ctx, new OutboundOpts
            {
                booking = booking,
                sku = sku,
                pallets = line.back,
                priority = Priority.standard,
                allowanceMinutes = COLLECTION.windowMinutes,
                collection = true,
            });
            var sh = id != null ? s.shipments[id] : null;
            if (sh == null) return new ServiceResult { ok = false, message = "No truck could be booked for it now." };
            sh.returned = true;
            string msg = $"{c.client} takes {Format.Plural(sh.totalPallets, "pallet")} of {Products.Product(sku).name} back and pays ${Js.S(COLLECTION.feePerPallet)} a pallet for the handling; truck due {Format.ClockString(sh.eta)}. {Format.Plural(Math.Min(SLOW.keep, line.pallets), "pallet")} stay for the odd order.";
            Helpers.Record(ctx, NotificationSeverity.info, $"Slow stock going back: {Products.Product(sku).name}", msg, new EntityRef(EntityKind.shipment, sh.id), NotificationLink.contracts);
            return new ServiceResult { ok = true, message = msg };
        }
    }
}
