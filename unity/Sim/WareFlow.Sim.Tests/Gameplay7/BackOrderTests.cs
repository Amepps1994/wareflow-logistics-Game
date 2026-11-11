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
    /// Back orders (round 7, Config.BACK_ORDER, Systems/BackOrders): a client that has them on has what a short order left
    /// without follow as a new order on a second truck; the short order costs half the reputation and is judged on time.
    /// </summary>
    public class BackOrderTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet classic game with a 4-pallet order of a running client's first product, its truck at the site with one pallet aboard.</summary>
        static (Ported.SimHarness h, Shipment sh, Truck t, Contract c) ShortOrder()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            var c = h.s.contracts.active.Values.First();
            string sku = c.skus[0];
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, sku = sku, pallets = 4, etaMinutes = 5 });
            var sh = h.s.shipments[id];
            sh.lines = new System.Collections.Generic.List<ShipmentLine> { new ShipmentLine(sku, 4) };
            sh.totalPallets = 4;
            var t = h.s.trucks[sh.truckId];
            var p = Factories.CreatePallet(h.s, sku, new PalletOnTruck(t.id));
            p.shipmentId = sh.id;
            t.cargo.Add(p.id);
            sh.loaded = 1;
            return (h, sh, t, c);
        }

        [Fact(DisplayName = "the pallets an order went without: each line less what is aboard its truck")]
        public void Missing()
        {
            var (h, sh, t, _) = ShortOrder();
            var m = BackOrders.Missing(h.s, sh, t);
            Assert.Single(m);
            Assert.Equal(sh.lines[0].sku, m[0].sku);
            Assert.Equal(3, m[0].pallets);
        }

        [Fact(DisplayName = "off (as built): a short order leaves short and nothing follows")]
        public void Off()
        {
            var (h, sh, t, c) = ShortOrder();
            int orders = h.s.shipments.Count;
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            Assert.Null(sh.backOrder);
            Assert.Equal(orders, h.s.shipments.Count);
            Assert.False(BackOrders.On(c));
        }

        [Fact(DisplayName = "on: the rest follows as a back order for the same customer at the same rate, on a second truck paid for, the game's draws untouched")]
        public void Booked()
        {
            var (h, sh, t, c) = ShortOrder();
            Assert.True(h.cmd.SetBackOrders(c.id, true).ok);
            double cash = h.s.economy.cash;
            int rng = h.s.rng;
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            Assert.NotNull(sh.backOrder);
            var b = h.s.shipments[sh.backOrder];
            Assert.Equal(sh.id, b.backOrderOf);
            Assert.Equal(sh.customer, b.customer);
            Assert.Equal(sh.destination, b.destination);
            Assert.Equal(sh.contractId, b.contractId);
            Assert.Equal(3, b.totalPallets);
            Assert.Equal(JsMath.Round(sh.revenue * 3 / 4.0), b.revenue);
            Assert.Equal(Priority.standard, b.priority);
            Assert.True(b.released);
            var bt = h.s.trucks[b.truckId];
            Assert.NotNull(bt);
            Assert.Equal(b.id, bt.shipmentId);
            Assert.True(bt.capacity >= 3);
            Assert.True(b.eta >= h.s.time + BACK_ORDER.soonestMinutes * MIN - 1e-6);
            Assert.True(b.eta <= h.s.time + BACK_ORDER.latestMinutes * MIN + 1e-6);
            Assert.Equal(cash - BACK_ORDER.fee, h.s.economy.cash, 6);
            Assert.Equal(rng, h.s.rng);
            Assert.Contains(h.s.notifications, n => n.title == $"{sh.id} back-ordered");
            // once only, and never a back order of a back order
            int orders = h.s.shipments.Count;
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            b.loaded = 0;
            BackOrders.OnDeparture(h.Ctx(), b, bt);
            Assert.Equal(orders, h.s.shipments.Count);
            Assert.Null(b.backOrder);
            // off again
            Assert.True(h.cmd.SetBackOrders(c.id, false).ok);
            Assert.Null(c.backOrders);
        }

        [Fact(DisplayName = "the back order's truck is booked once the missing stock is due in, never sooner than the soonest")]
        public void AfterTheStock()
        {
            var (h, sh, t, c) = ShortOrder();
            h.cmd.SetBackOrders(c.id, true);
            string sku = sh.lines[0].sku;
            string due = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(c), sku = sku, pallets = 4, etaMinutes = 150 });
            Assert.NotNull(due);
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            var b = h.s.shipments[sh.backOrder];
            Assert.Equal(h.s.shipments[due].eta + BACK_ORDER.afterStockMinutes * MIN, b.eta, 6);
        }

        [Fact(DisplayName = "past the credit line the back order is not booked, and the player is told")]
        public void NoCredit()
        {
            var (h, sh, t, c) = ShortOrder();
            h.cmd.SetBackOrders(c.id, true);
            h.s.economy.cash = CREDIT_LIMIT + 10;
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            Assert.Null(sh.backOrder);
            Assert.Contains(h.s.notifications, n => n.title == $"No back order for {sh.id}");
        }

        [Fact(DisplayName = "delivered short with a back order behind it: half the short reputation, and on time for the client's service level")]
        public void Outcome()
        {
            var (h, sh, t, c) = ShortOrder();
            string otherId = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, pallets = 4 });
            var plain = h.s.shipments[otherId];
            plain.totalPallets = 4;
            plain.loaded = 1;
            h.cmd.SetBackOrders(c.id, true);
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            // past the opening clients' grace, so the service level counts
            h.s.time = 3 * DAY_SIM_SECONDS;
            sh.deadline = plain.deadline = h.s.time + 10 * MIN;
            c.record.Clear();
            // (the hourly cap on losses starts afresh for each)
            h.s.reputation = 50;
            h.s.repHour = null;
            ShipmentSystem.DeliverOutbound(h.Ctx(), plain);
            double plainLoss = h.s.reputation - 50;
            var plainRecord = c.record.ToList();
            h.s.reputation = 50;
            h.s.repHour = null;
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            double backLoss = h.s.reputation - 50;
            var onTimeGain = Balance.OnTimeReputation(50) * ResearchSystem.OnTimeReputationFactor(h.s);
            Assert.Equal(onTimeGain + REPUTATION.partial * 0.75, plainLoss, 6);
            Assert.Equal(onTimeGain + REPUTATION.partial * 0.75 * BACK_ORDER.partialShare, backLoss, 6);
            Assert.NotEmpty(plainRecord);
            Assert.False(plainRecord.Last());
            Assert.True(c.record.Last());
        }

        [Fact(DisplayName = "the client card's switch and the order panel's links say what is on and what follows what")]
        public void Views()
        {
            var (h, sh, t, c) = ShortOrder();
            var v = Gameplay7Views.BackOrder(h.s, c.id);
            Assert.False(v.on);
            Assert.Contains("off", v.text);
            Assert.Null(Gameplay7Views.BackOrderOf(h.s, sh));
            h.cmd.SetBackOrders(c.id, true);
            Assert.True(Gameplay7Views.BackOrder(h.s, c.id).on);
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            var link = Gameplay7Views.BackOrderOf(h.s, sh);
            Assert.Equal("Back order", link.label);
            Assert.Equal(sh.backOrder, link.id);
            Assert.True(link.listed);
            var back = Gameplay7Views.BackOrderOf(h.s, h.s.shipments[sh.backOrder]);
            Assert.Equal("Back order of", back.label);
            Assert.Equal(sh.id, back.id);
        }

        [Fact(DisplayName = "saved and loaded, the client's choice and the two orders' links come back; a game that never uses them saves none")]
        public void Saved()
        {
            var (h, sh, t, c) = ShortOrder();
            string before = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            Assert.DoesNotContain("\"backOrder", before);
            h.cmd.SetBackOrders(c.id, true);
            BackOrders.OnDeparture(h.Ctx(), sh, t);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.True(back.state.contracts.active[c.id].backOrders);
            Assert.Equal(sh.backOrder, back.state.shipments[sh.id].backOrder);
            Assert.Equal(sh.id, back.state.shipments[sh.backOrder].backOrderOf);
        }

        [Fact(DisplayName = "played: an order the autopilot sends off short at its leave-by time is followed by its back order, which ships once stock is in")]
        public void Played()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            var c = h.s.contracts.active.Values.First();
            string sku = c.skus[0];
            h.cmd.SetBackOrders(c.id, true);
            // none of the product left free to pick
            foreach (var p in h.s.pallets.Values.Where(x => x.sku == sku && x.loc is PalletInSlot && string.IsNullOrEmpty(x.shipmentId)).ToList())
            {
                var ps = (PalletInSlot)p.loc;
                h.s.slots[ps.slotId].palletId = null;
                h.s.pallets.Remove(p.id);
            }
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, sku = sku, pallets = 3, etaMinutes = 2 });
            var sh = h.s.shipments[id];
            Assert.True(sh.@short > 0);
            Assert.True(h.Run(4 * 60 * MIN, () => sh.status == ShipmentStatus.inTransit || sh.status == ShipmentStatus.delivered));
            Assert.NotNull(sh.backOrder);
            var b = h.s.shipments[sh.backOrder];
            Assert.Equal(sh.totalPallets - sh.loaded, b.totalPallets);
            // stock arrives; the back order is picked, loaded and sent
            ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(c), sku = sku, pallets = 6, etaMinutes = 10 });
            Assert.True(h.Run(10 * 60 * MIN, () => b.status == ShipmentStatus.inTransit || b.status == ShipmentStatus.delivered));
            Assert.Equal(b.totalPallets, b.loaded);
        }
    }
}
