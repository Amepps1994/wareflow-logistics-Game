using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using WareFlow.Sim.Tests.Ported;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Vehicles;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// Audit 2.10, the overflow store (found in 2.9.0 with the round 8 player: at the pharma contract, which starts at 78,
    /// its mean reputation over 6 seeds was 36.1). The store took what the orders wanted next, so it came straight back:
    /// two trips, two visits to a door and four forklift moves a pallet; a send that took a product below its reorder level booked and paid for a
    /// supplier delivery of it at once; and a trip took whatever was asked on one truck made as big (sixty pallets on a
    /// van), whatever room the racks had. These tests use only what 2.9.0 had, and fail there.
    /// </summary>
    public class OverflowStoreRulesTests
    {
        /// <summary>A quiet game (no bookings, events or offers but the test's own), cash to spare.</summary>
        static SimHarness Game(string start = null)
        {
            var h = Create(start: start);
            Quiet(h.s);
            h.Run(5);
            h.s.economy.cash += 100000;
            return h;
        }

        /// <summary>The running clients' products kept in the general racks, in the products' order.</summary>
        static string[] General(GameState s) =>
            s.activeSkus.Where(k => OverflowStore.Storable(k) && Products.Product(k).storage == StorageType.general).OrderBy(k => k, System.StringComparer.Ordinal).ToArray();

        /// <summary>Exactly `n` free pallets of a product in the racks, and no supplier delivery of it on its way.</summary>
        static void SetFree(SimHarness h, string sku, int n)
        {
            var s = h.s;
            var L = h.L();
            foreach (var p in s.pallets.Values.Where(p => p.sku == sku && string.IsNullOrEmpty(p.shipmentId) && string.IsNullOrEmpty(p.taskId) && p.loc is PalletInSlot).ToList())
            {
                s.slots[((PalletInSlot)p.loc).slotId].palletId = null;
                s.pallets.Remove(p.id);
            }
            foreach (var sh in s.shipments.Values.Where(x => x.type == ShipmentType.inbound && x.overflow == null && x.lines.Any(l => l.sku == sku)).ToList()) sh.status = ShipmentStatus.cancelled;
            int added = 0;
            foreach (var id in L.rackSlotIds)
            {
                if (added >= n) break;
                if (!Helpers.SlotFree(s, id) || !Helpers.SlotAccepts(L.slots[id], sku)) continue;
                var p = Factories.CreatePallet(s, sku, new PalletInSlot(id));
                p.receivedAt = s.time - DAY_SIM_SECONDS;
                s.slots[id].palletId = p.id;
                added++;
            }
            Assert.Equal(n, OverflowStore.FreeInRacks(s, L, sku));
            Assert.False(SupplierDelivery(s, sku));
        }

        static bool SupplierDelivery(GameState s, string sku) =>
            s.shipments.Values.Any(x => x.type == ShipmentType.inbound && x.overflow == null && x.status != ShipmentStatus.cancelled && x.lines.Any(l => l.sku == sku));

        [Fact(DisplayName = "the store takes only what the orders will not want: never a product an order is short of, never the few pallets its orders want kept")]
        public void WantedStockStays()
        {
            var h = Game();
            var skus = General(h.s);
            Assert.True(skus.Length >= 2);
            string a = skus[0], b = skus[1];

            // four free of a product its clients order every day: the orders want them
            SetFree(h, a, 4);
            var r = h.cmd.SendToOverflow(a, 4);
            Assert.False(r.ok, "four free pallets of a product in daily orders went to the store");
            Assert.Contains("orders", r.message);

            // plenty of it: some can go
            SetFree(h, a, 40);
            Assert.True(h.cmd.SendToOverflow(a, 4).ok);

            // an order here short of a product: none of it goes, however much more comes in, while the order waits for it
            SetFree(h, b, 0);
            var c = h.s.contracts.active.Values.First(k => k.skus.Contains(b));
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), sku = b, pallets = 4, priority = Priority.standard, etaMinutes = 30 });
            Assert.True(h.s.shipments[id].@short > 0);
            SetFree(h, b, 40);
            r = h.cmd.SendToOverflow(b, 4);
            Assert.False(r.ok, "a product an order was short of went to the store");
            Assert.Contains("short", r.message);
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a send to the store books no paid reorder: none below its reorder level, and a level calls its product back from the store before buying more")]
        public void NoPaidReorder()
        {
            var h = Game();
            string sku = General(h.s)[0];

            // twelve free, a level of eight: sending eight would take it to four, and a supplier delivery would be paid for
            SetFree(h, sku, 12);
            Assert.True(h.cmd.SetReorderLevel(sku, 8).ok);
            h.Run(3);
            Assert.False(SupplierDelivery(h.s, sku));
            var r = h.cmd.SendToOverflow(sku, 8);
            h.Run(10);
            Assert.False(r.ok, "the send took the product below its reorder level");
            Assert.Contains("reorder level", r.message);
            Assert.Equal(0, h.s.reorders.fees);
            Assert.False(SupplierDelivery(h.s, sku), "a supplier delivery was booked for a product sent to the store");

            // two free, a level of four, eight of it in the store: it comes back from there, for no level fee
            SetFree(h, sku, 2);
            Assert.True(h.cmd.SetReorderLevel(sku, 4).ok);
            h.s.overflow = new OverflowBook { day = h.s.day };
            h.s.overflow.held[sku] = 8;
            h.Run(10);
            var back = h.s.shipments.Values.SingleOrDefault(x => x.overflow == OverflowTrip.recall);
            Assert.NotNull(back);
            Assert.Equal(sku, back.lines[0].sku);
            Assert.Equal(0, h.s.reorders.fees);
            Assert.False(SupplierDelivery(h.s, sku), "a supplier delivery was booked with the product in the store");
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a trip to or from the store is a truckload of the biggest truck the site takes at most, and a call-back no more than the racks have room for")]
        public void TripsFitTheTrucksAndTheRacks()
        {
            // a small unit: vans only (five pallets)
            var h = Game(start: "unit");
            var s = h.s;
            var L = h.L();
            int van = TRUCK_SPECS[TruckKind.van].capacity[1];
            Assert.All(Warehouse.SiteTrucks(s), k => Assert.Equal(TruckKind.van, k));
            string sku = General(s)[0];
            s.overflow = new OverflowBook { day = s.day };
            s.overflow.held[sku] = 60;

            // sixty at once: not on one van
            Assert.False(h.cmd.RecallFromOverflow(sku, 60).ok, "sixty pallets came back on one van");
            var row = Gameplay8Views.Store(s).rows.Single(x => x.sku == sku);
            Assert.InRange(row.recall, 1, van);
            Assert.Null(row.recallRefusal);
            Assert.True(h.cmd.RecallFromOverflow(sku, row.recall).ok);
            var back = s.shipments.Values.Single(x => x.overflow == OverflowTrip.recall);
            var t = s.trucks[back.truckId];
            Assert.Equal(TRUCK_SPECS[t.kind].capacity[1], t.capacity);
            Assert.True(back.totalPallets <= t.capacity);

            // a send of eight from a van-only site: no
            SetFree(h, sku, 0);
            int room = L.rackSlotIds.Count(id => Helpers.SlotFree(s, id) && Helpers.SlotAccepts(L.slots[id], sku));
            if (room >= 16)
            {
                SetFree(h, sku, 16);
                var send = h.cmd.SendToOverflow(sku, 8);
                Assert.False(send.ok, "eight pallets went to the store on one van");
                Assert.Contains("at most", send.message);
            }

            // the racks with room for two of it: a call-back of four waits
            var g = Game();
            string sku2 = General(g.s)[0];
            g.s.overflow = new OverflowBook { day = g.s.day };
            g.s.overflow.held[sku2] = 8;
            var L2 = g.L();
            var free = L2.rackSlotIds.Where(id => Helpers.SlotFree(g.s, id) && Helpers.SlotAccepts(L2.slots[id], sku2)).ToList();
            string filler = General(g.s).First(k => k != sku2);
            foreach (var id in free.Skip(2)) g.s.slots[id].palletId = Factories.CreatePallet(g.s, filler, new PalletInSlot(id)).id;
            var r = g.cmd.RecallFromOverflow(sku2, 4);
            Assert.False(r.ok, "four pallets were called back into racks with room for two");
            Assert.Contains("room", r.message);
        }
    }
}
