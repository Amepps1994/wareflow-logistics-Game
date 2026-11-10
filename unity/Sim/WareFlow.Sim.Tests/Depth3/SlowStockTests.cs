using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.SlowStock;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>
    /// Slow stock (Config.SlowStock, SlowStockSystem): a running client's product sitting unordered in the racks for a
    /// day, and asking the client to take it back at the handling fee, keeping a couple of pallets.
    /// </summary>
    public class SlowStockTests
    {
        /// <summary>A quiet classic game with the racks full of one running client's product, in for two days, never picked.</summary>
        static (Ported.SimHarness h, string sku, Contract c) Slow()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            var c = h.s.contracts.active.Values.First();
            string sku = c.skus[0];
            var placed = FillRacks(h, sku);
            Assert.True(placed.Count >= SLOW.minPallets);
            foreach (var p in h.s.pallets.Values.Where(x => x.sku == sku)) p.receivedAt = h.s.time - 2 * DAY_SIM_SECONDS;
            h.s.slotting.demand[sku] = 0;
            return (h, sku, c);
        }

        [Fact(DisplayName = "a running client's product in the racks two days with no orders is slow stock; one still ordered or just in is not")]
        public void Found()
        {
            var (h, sku, c) = Slow();
            var line = SlowStockSystem.Lines(h.s).Single(l => l.sku == sku);
            Assert.Equal(c.client, line.client);
            // all but SLOW.keep, a truckload at most
            Assert.Equal(System.Math.Min(line.pallets - SLOW.keep, c.terms.truckKinds.Max(k => Vehicles.TRUCK_SPECS[k].capacity[1])), line.back);
            Assert.False(line.booked);
            Assert.Contains(PolicyViews.Slow(h.s), r => r.sku == sku && r.action != null);
            h.s.slotting.demand[sku] = 1;
            Assert.DoesNotContain(SlowStockSystem.Lines(h.s), l => l.sku == sku);
            h.s.slotting.demand[sku] = 0;
            foreach (var p in h.s.pallets.Values.Where(x => x.sku == sku)) p.receivedAt = h.s.time;
            Assert.DoesNotContain(SlowStockSystem.Lines(h.s), l => l.sku == sku);
        }

        [Fact(DisplayName = "asked back: a collection for all but two pallets at the handling fee, which stays booked although the product is under contract")]
        public void SentBack()
        {
            var (h, sku, c) = Slow();
            var line = SlowStockSystem.Lines(h.s).Single(l => l.sku == sku);
            var r = h.cmd.ReturnSlowStock(sku);
            Assert.True(r.ok, r.message);
            var sh = h.s.shipments.Values.Single(x => x.returned == true);
            Assert.True(sh.collection);
            Assert.Equal(line.back, sh.totalPallets);
            Assert.Equal(c.client, sh.customer);
            Assert.True(SlowStockSystem.Lines(h.s).Single(l => l.sku == sku).booked);
            Assert.False(h.cmd.ReturnSlowStock(sku).ok);
            // the contract system does not call it off for being under contract
            h.Run(30);
            Assert.NotEqual(ShipmentStatus.cancelled, sh.status);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.True(back.state.shipments[sh.id].returned);
        }

        [Fact(DisplayName = "nothing slow, nothing to ask: the command refuses a product that is not slow stock")]
        public void NotSlow()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            Assert.False(h.cmd.ReturnSlowStock(h.s.contracts.active.Values.First().skus[0]).ok);
        }
    }
}
