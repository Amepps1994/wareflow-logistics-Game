using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Gameplay7
{
    /// <summary>
    /// Reorder levels (round 7, Config.REORDER_LEVEL, Systems/ReorderLevels): a product whose free pallets fall below its
    /// level, with no delivery coming, gets a standard delivery booked for the fee.
    /// </summary>
    public class ReorderLevelTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet classic game with a running client's product emptied out of storage and nothing booked to bring it.</summary>
        static (Ported.SimHarness h, string sku) Empty()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            var c = h.s.contracts.active.Values.First();
            string sku = c.skus.First(k => Data.Products.Product(k).storage != StorageType.cold);
            foreach (var p in h.s.pallets.Values.Where(x => x.sku == sku && x.loc is PalletInSlot && string.IsNullOrEmpty(x.shipmentId)).ToList())
            {
                h.s.slots[((PalletInSlot)p.loc).slotId].palletId = null;
                h.s.pallets.Remove(p.id);
            }
            foreach (var sh in h.s.shipments.Values.Where(x => x.type == ShipmentType.inbound && x.lines.Any(l => l.sku == sku)).ToList()) sh.status = ShipmentStatus.cancelled;
            Assert.Null(Helpers.InboundFor(h.s, sku));
            return (h, sku);
        }

        [Fact(DisplayName = "only the offered levels, and only for a product a client here keeps; 0 takes a level off")]
        public void Set()
        {
            var (h, sku) = Empty();
            Assert.False(h.cmd.SetReorderLevel(sku, 3).ok);
            var gone = Data.Products.PRODUCTS.First(p => !h.s.activeSkus.Contains(p.sku)).sku;
            Assert.False(h.cmd.SetReorderLevel(gone, 4).ok);
            Assert.True(h.cmd.SetReorderLevel(sku, 4).ok);
            Assert.Equal(4, ReorderLevels.LevelOf(h.s, sku));
            Assert.True(h.cmd.SetReorderLevel(sku, 0).ok);
            Assert.Equal(0, ReorderLevels.LevelOf(h.s, sku));
        }

        [Fact(DisplayName = "below its level with nothing coming: one standard delivery booked for the fee, the game's draws untouched; none while it comes")]
        public void Books()
        {
            var (h, sku) = Empty();
            h.cmd.SetReorderLevel(sku, 4);
            double cash = h.s.economy.cash;
            int rng = h.s.rng;
            // the next look at the levels
            ReorderLevels.Run(h.Ctx());
            for (int i = 0; i < REORDER_LEVEL.checkTicks && Helpers.InboundFor(h.s, sku) == null; i++) { h.s.tick++; ReorderLevels.Run(h.Ctx()); }
            var due = Helpers.InboundFor(h.s, sku);
            Assert.NotNull(due);
            Assert.Equal(h.s.time + REORDER_LEVEL.etaMinutes * MIN, due.eta, 3);
            Assert.True(due.totalPallets >= 4);
            Assert.Equal(cash - REORDER_LEVEL.fee, h.s.economy.cash, 6);
            Assert.Equal(rng, h.s.rng);
            Assert.Equal(1, h.s.reorders.booked);
            Assert.Contains(h.s.notifications, n => n.title.EndsWith("delivery booked"));
            int inbound = h.s.shipments.Values.Count(x => x.type == ShipmentType.inbound);
            for (int i = 0; i < 3 * REORDER_LEVEL.checkTicks; i++) { h.s.tick++; ReorderLevels.Run(h.Ctx()); }
            Assert.Equal(inbound, h.s.shipments.Values.Count(x => x.type == ShipmentType.inbound));
        }

        [Fact(DisplayName = "at or over its level, or with no level, nothing is booked")]
        public void Enough()
        {
            var (h, sku) = Empty();
            int inbound = h.s.shipments.Values.Count(x => x.type == ShipmentType.inbound);
            for (int i = 0; i < 2 * REORDER_LEVEL.checkTicks; i++) { h.s.tick++; ReorderLevels.Run(h.Ctx()); }
            Assert.Equal(inbound, h.s.shipments.Values.Count(x => x.type == ShipmentType.inbound));
            // a product with plenty free
            var plenty = h.s.activeSkus.Select(k => (k, n: h.s.pallets.Values.Count(p => p.sku == k && p.loc is PalletInSlot && p.shipmentId == null))).OrderByDescending(x => x.n).First();
            if (plenty.n >= 2)
            {
                h.cmd.SetReorderLevel(plenty.k, 2);
                for (int i = 0; i < 2 * REORDER_LEVEL.checkTicks; i++) { h.s.tick++; ReorderLevels.Run(h.Ctx()); }
                Assert.Equal(inbound, h.s.shipments.Values.Count(x => x.type == ShipmentType.inbound));
            }
        }

        [Fact(DisplayName = "while trucks queue for a door the levels book nothing, and say so; once the queue clears they book")]
        public void HeldForTheYard()
        {
            var (h, sku) = Empty();
            h.cmd.SetReorderLevel(sku, 4);
            // two trucks waiting at the gate with no door
            var waiting = h.s.trucks.Values.Where(t => string.IsNullOrEmpty(t.assignedDock)).Take(REORDER_LEVEL.holdQueue).ToList();
            if (waiting.Count < REORDER_LEVEL.holdQueue)
            {
                var c = h.s.contracts.active.Values.First();
                for (int i = waiting.Count; i < REORDER_LEVEL.holdQueue; i++)
                    waiting.Add(h.s.trucks[h.s.shipments[ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), pallets = 2 })].truckId]);
            }
            var was = waiting.Select(t => (t.status, t.assignedDock)).ToList();
            foreach (var t in waiting) { t.status = TruckStatus.waitingAtGate; t.assignedDock = null; }
            Assert.True(ReorderLevels.YardBacked(h.s));
            for (int i = 0; i < 2 * REORDER_LEVEL.checkTicks; i++) { h.s.tick++; ReorderLevels.Run(h.Ctx()); }
            Assert.Null(Helpers.InboundFor(h.s, sku));
            Assert.Contains("held", Gameplay7Views.Reorders(h.s).rows.Single(r => r.sku == sku).text);
            for (int i = 0; i < waiting.Count; i++) { waiting[i].status = was[i].status; waiting[i].assignedDock = was[i].assignedDock; }
            Assert.False(ReorderLevels.YardBacked(h.s));
            for (int i = 0; i < 2 * REORDER_LEVEL.checkTicks; i++) { h.s.tick++; ReorderLevels.Run(h.Ctx()); }
            Assert.NotNull(Helpers.InboundFor(h.s, sku));
        }

        [Fact(DisplayName = "past the credit line nothing is booked, and the player is told once")]
        public void NoCredit()
        {
            var (h, sku) = Empty();
            h.cmd.SetReorderLevel(sku, 4);
            h.s.economy.cash = CREDIT_LIMIT + 10;
            for (int i = 0; i < 3 * REORDER_LEVEL.checkTicks; i++) { h.s.tick++; ReorderLevels.Run(h.Ctx()); }
            Assert.Null(Helpers.InboundFor(h.s, sku));
            Assert.Single(h.s.notifications, n => n.title.EndsWith("reorder level not met"));
        }

        [Fact(DisplayName = "the Stock tab lists every product kept here with its free pallets and what its level is doing")]
        public void Views()
        {
            var (h, sku) = Empty();
            var v = Gameplay7Views.Reorders(h.s);
            Assert.Equal(h.s.activeSkus.Count(ReorderLevels.Levelled), v.rows.Count);
            var row = v.rows.Single(r => r.sku == sku);
            Assert.Equal(0, row.free);
            Assert.Contains("no level", row.text);
            h.cmd.SetReorderLevel(sku, 2);
            row = Gameplay7Views.Reorders(h.s).rows.Single(r => r.sku == sku);
            Assert.Equal(2, row.level);
            Assert.Contains("booking", row.text);
        }

        [Fact(DisplayName = "played: a level books its delivery, the delivery comes in, and the product is back over its level")]
        public void Played()
        {
            var (h, sku) = Empty();
            h.cmd.SetReorderLevel(sku, 2);
            Assert.True(h.Run(3 * 60 * MIN, () =>
            {
                var inv = Helpers.ComputeInventory(h.s, h.L());
                var e = inv[sku];
                return e != null && e.pallets - e.reserved >= 2;
            }));
            Assert.True(h.s.reorders.booked >= 1);
        }

        [Fact(DisplayName = "saved and loaded, the levels come back; a game that sets none saves none")]
        public void Saved()
        {
            var (h, sku) = Empty();
            Assert.DoesNotContain("\"reorders\"", SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            h.cmd.SetReorderLevel(sku, 8);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.Equal(8, back.state.reorders.levels[sku]);
        }
    }
}
