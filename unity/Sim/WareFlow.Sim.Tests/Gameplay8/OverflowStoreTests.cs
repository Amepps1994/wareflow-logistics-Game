using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay8
{
    /// <summary>
    /// The overflow store (round 8, Config.OVERFLOW, Systems/OverflowStore): free pallets sent out on a trip of the site's
    /// own, held there at a nightly rent, and called back by hand or for a short order.
    /// </summary>
    public class OverflowStoreTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet classic game and the running client's general product with the most free pallets in the racks.</summary>
        static (Ported.SimHarness h, string sku) Game()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            var L = h.L();
            string sku = h.s.activeSkus.Where(k => OverflowStore.Storable(k) && Data.Products.Product(k).storage == StorageType.general).OrderByDescending(k => OverflowStore.FreeInRacks(h.s, L, k)).First();
            // twelve more pallets of it in the racks, received a day ago
            int added = 0;
            foreach (var id in L.rackSlotIds)
            {
                if (added >= 12) break;
                if (L.slots[id].zone != SlotZone.general || !Helpers.SlotFree(h.s, id)) continue;
                var p = Factories.CreatePallet(h.s, sku, new PalletInSlot(id));
                p.receivedAt = h.s.time - DAY_SIM_SECONDS;
                h.s.slots[id].palletId = p.id;
                added++;
            }
            Assert.True(OverflowStore.FreeInRacks(h.s, L, sku) >= 12);
            return (h, sku);
        }

        /// <summary>Run until the send to the store has got there.</summary>
        static Shipment Arrive(Ported.SimHarness h, string sku)
        {
            var trip = h.s.shipments.Values.Single(sh => sh.overflow == OverflowTrip.send && sh.lines[0].sku == sku);
            h.Run(6 * 60 / Format.GameMinutes(1), () => { AutoResolve(h); return trip.status == ShipmentStatus.delivered; });
            Assert.Equal(ShipmentStatus.delivered, trip.status);
            return trip;
        }

        [Fact(DisplayName = "never used (as built): no book, and nothing in the save")]
        public void Unused()
        {
            var (h, _) = Game();
            Assert.Null(h.s.overflow);
            Assert.DoesNotContain("\"overflow\"", SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
        }

        [Fact(DisplayName = "a send: a trip of the site's own for the pallets, paid for, no deadline, the game's draws untouched")]
        public void Send()
        {
            var (h, sku) = Game();
            double cash = h.s.economy.cash;
            int rng = h.s.rng;
            Assert.True(h.cmd.SendToOverflow(sku, 8).ok);
            Assert.Equal(rng, h.s.rng);
            Assert.Equal(cash - OverflowStore.TripFee(8), h.s.economy.cash, 6);
            var trip = h.s.shipments.Values.Single(sh => sh.overflow == OverflowTrip.send);
            Assert.True(trip.collection);
            Assert.Equal(0, trip.revenue);
            Assert.Equal(8, trip.totalPallets);
            Assert.Equal(OVERFLOW.place, trip.destination);
            Assert.Equal(8, trip.palletIds.Count);
            Assert.Equal(8, OverflowStore.OnTheWay(h.s));
            // a second trip of it waits for the first
            Assert.False(h.cmd.SendToOverflow(sku, 4).ok);
        }

        [Fact(DisplayName = "the refusals: a cold or hazardous product, more than is free, a product no client keeps, the store's room")]
        public void Refusals()
        {
            var (h, sku) = Game();
            int free = OverflowStore.FreeInRacks(h.s, h.L(), sku);
            Assert.False(h.cmd.SendToOverflow(sku, free + 1).ok);
            Assert.False(h.cmd.SendToOverflow("PEA-F", 4).ok);
            Assert.False(h.cmd.SendToOverflow("SLV-H", 4).ok);
            var gone = Data.Products.PRODUCTS.First(p => !h.s.activeSkus.Contains(p.sku) && OverflowStore.Storable(p.sku)).sku;
            Assert.False(h.cmd.SendToOverflow(gone, 4).ok);
            h.s.overflow = new OverflowBook { day = h.s.day };
            h.s.overflow.held["BX-M"] = OVERFLOW.capacity - 2;
            Assert.False(h.cmd.SendToOverflow(sku, 4).ok);
        }

        [Fact(DisplayName = "the trip there puts the pallets in the store, no shipment counted; a night there pays the rent")]
        public void HeldAndRent()
        {
            var (h, sku) = Game();
            h.cmd.SendToOverflow(sku, 8);
            var trip = Arrive(h, sku);
            Assert.Equal(trip.loaded, OverflowStore.Held(h.s, sku));
            Assert.True(trip.loaded >= 1);
            Assert.Equal(0, trip.revenueEarned);
            double fees = h.s.overflow.fees;
            int held = OverflowStore.HeldTotal(h.s);
            h.Run(26 * 60 / Format.GameMinutes(1), () => h.s.overflow.fees > fees);
            Assert.Equal(fees + held * OVERFLOW.perPalletNight, h.s.overflow.fees, 6);
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a call-back: a delivery from the store that pays nothing and goes on no record, the pallets back in stock")]
        public void Recall()
        {
            var (h, sku) = Game();
            h.cmd.SendToOverflow(sku, 8);
            Arrive(h, sku);
            int held = OverflowStore.Held(h.s, sku);
            Assert.False(h.cmd.RecallFromOverflow(sku, held + 1).ok);
            double revenue = h.s.economy.revenueToday;
            int stock = h.s.pallets.Values.Count(p => p.sku == sku);
            Assert.True(h.cmd.RecallFromOverflow(sku, held).ok);
            Assert.Equal(0, OverflowStore.Held(h.s, sku));
            var back = h.s.shipments.Values.Single(sh => sh.overflow == OverflowTrip.recall);
            Assert.Equal(ShipmentType.inbound, back.type);
            Assert.Equal(h.s.time + OVERFLOW.recallMinutes * MIN, back.eta, 3);
            Assert.Same(back, Helpers.InboundFor(h.s, sku));
            h.Run(6 * 60 / Format.GameMinutes(1), () => { AutoResolve(h); return back.status == ShipmentStatus.delivered; });
            Assert.Equal(ShipmentStatus.delivered, back.status);
            Assert.Equal(0, back.revenueEarned);
            Assert.Equal(stock + held, h.s.pallets.Values.Count(p => p.sku == sku));
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "the automatic call-back: an order short of a product in the store brings it back, once")]
        public void Auto()
        {
            var (h, sku) = Game();
            h.cmd.SendToOverflow(sku, 8);
            Arrive(h, sku);
            Assert.True(h.cmd.SetOverflowAuto(true).ok);
            // every free pallet of it goes on orders' books: then an order for more is short
            var c = h.s.contracts.active.Values.First(k => k.skus.Contains(sku));
            int free = OverflowStore.FreeInRacks(h.s, h.L(), sku);
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, sku = sku, pallets = free + 2, etaMinutes = 30 });
            var order = h.s.shipments[id];
            Assert.True(order.@short > 0 || free + 2 > h.s.trucks[order.truckId].capacity);
            h.Run(10, () => h.s.shipments.Values.Any(sh => sh.overflow == OverflowTrip.recall));
            var back = h.s.shipments.Values.SingleOrDefault(sh => sh.overflow == OverflowTrip.recall);
            Assert.NotNull(back);
            Assert.True(back.totalPallets >= System.Math.Min(OVERFLOW.autoMin, 8));
            h.Run(10);
            Assert.Single(h.s.shipments.Values, sh => sh.overflow == OverflowTrip.recall);
        }

        [Fact(DisplayName = "a product no client keeps any more leaves the store to its owner")]
        public void Gone()
        {
            var (h, sku) = Game();
            h.cmd.SendToOverflow(sku, 4);
            Arrive(h, sku);
            Assert.True(OverflowStore.Held(h.s, sku) > 0);
            // the client stops keeping it
            foreach (var k in h.s.contracts.active.Values) k.skus = k.skus.Where(x => x != sku).ToList();
            ContractSystem.RefreshSkus(h.s);
            Assert.DoesNotContain(sku, h.s.activeSkus);
            h.Run(3);
            Assert.Equal(0, OverflowStore.Held(h.s, sku));
        }

        [Fact(DisplayName = "the Stock tab's view: a line per product with its sends, the racks' fill, and a save that loads back the same")]
        public void ViewAndSave()
        {
            var (h, sku) = Game();
            var v = Gameplay8Views.Store(h.s);
            Assert.True(v.show);
            var row = v.rows.Single(r => r.sku == sku);
            Assert.Contains(4, row.sends);
            Assert.Null(row.sendRefusals[0]);
            Assert.Equal(0, row.recall);
            h.cmd.SendToOverflow(sku, 8);
            Arrive(h, sku);
            row = Gameplay8Views.Store(h.s).rows.Single(r => r.sku == sku);
            Assert.True(row.recall > 0);
            Assert.Null(row.recallRefusal);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.Equal(Fingerprint(h.s.overflow), Fingerprint(back.state.overflow));
        }
    }
}
