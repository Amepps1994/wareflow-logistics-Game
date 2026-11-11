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
    /// Asking a customer for a later time (round 7, Config.PROMISE, Systems/Promises): an outbound order still at the site has
    /// its time moved once for a discount; made, it is on time without the bonus, at half the reputation and no perfect order.
    /// </summary>
    public class PromiseTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A quiet classic game with one fresh outbound order of a running client's (its truck booked, not yet in).</summary>
        static (Ported.SimHarness h, Shipment sh, Contract c) Order(Priority priority = Priority.standard)
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            var c = h.s.contracts.active.Values.First();
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = priority, pallets = 3, etaMinutes = 30 });
            Assert.NotNull(id);
            return (h, h.s.shipments[id], c);
        }

        [Fact(DisplayName = "agreed: the deadline and its truck's move on by the minutes asked, the discount comes off its value, the day's book counts it")]
        public void Agreed()
        {
            var (h, sh, _) = Order();
            var t = h.s.trucks[sh.truckId];
            double was = sh.deadline, truckWas = t.deadline, value = sh.revenue;
            var r = h.cmd.AgreeLaterTime(sh.id, 60);
            Assert.True(r.ok, r.message);
            Assert.Equal(was + 60 * MIN, sh.deadline, 6);
            Assert.Equal(truckWas + 60 * MIN, t.deadline, 6);
            double cut = JsMath.Round(value * 0.10);
            Assert.Equal(value - cut, sh.revenue, 6);
            Assert.Equal(was, sh.agreed.was);
            Assert.Equal(60, sh.agreed.minutes);
            Assert.Equal(cut, sh.agreed.discount);
            Assert.Equal(1, h.s.promises.byClient[sh.customer]);
            Assert.Equal(1, h.s.promises.count);
            Assert.Contains(h.s.notifications, n => n.title.Contains("agreed a later time") && n.title.Contains(sh.id));
            // once only
            Assert.False(h.cmd.AgreeLaterTime(sh.id, 30).ok);
        }

        [Fact(DisplayName = "an express order's customer takes twice as much off; only the offered later times can be asked for")]
        public void Express()
        {
            var (h, sh, _) = Order(Priority.express);
            double value = sh.revenue;
            Assert.False(h.cmd.AgreeLaterTime(sh.id, 45).ok);
            Assert.True(h.cmd.AgreeLaterTime(sh.id, 30).ok);
            Assert.Equal(value - JsMath.Round(value * 0.05 * PROMISE.expressFactor), sh.revenue, 6);
        }

        [Fact(DisplayName = "refused: a rush order, a client under a service warning, a client's third ask of the day, an order on its way, a delivery")]
        public void Refused()
        {
            var (h, sh, c) = Order(Priority.rush);
            Assert.Contains("rush", h.cmd.AgreeLaterTime(sh.id, 30).message);
            sh.priority = Priority.standard;
            c.warnedAt = h.s.time;
            Assert.Contains("unhappy", h.cmd.AgreeLaterTime(sh.id, 30).message);
            c.warnedAt = -1;
            Assert.True(h.cmd.AgreeLaterTime(sh.id, 30).ok);
            string second = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, pallets = 2 });
            string third = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, pallets = 2 });
            Assert.True(h.cmd.AgreeLaterTime(second, 30).ok);
            Assert.Contains("before tomorrow", h.cmd.AgreeLaterTime(third, 30).message);
            // a new day starts the count again
            h.s.day++;
            Assert.True(h.cmd.AgreeLaterTime(third, 30).ok);
            Assert.Equal(1, h.s.promises.count);
            // on its way, and an inbound delivery
            string fourth = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, pallets = 2 });
            h.s.shipments[fourth].status = ShipmentStatus.inTransit;
            Assert.Contains("on its way", h.cmd.AgreeLaterTime(fourth, 30).message);
            var inbound = h.s.shipments.Values.First(x => x.type == ShipmentType.inbound);
            Assert.False(h.cmd.AgreeLaterTime(inbound.id, 30).ok);
        }

        [Fact(DisplayName = "made, an agreed order is on time for its client but earns no bonus, half the reputation and no perfect order")]
        public void Delivered()
        {
            var (h, plain, c) = Order();
            string otherId = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), priority = Priority.standard, pallets = plain.totalPallets });
            var agreed = h.s.shipments[otherId];
            agreed.revenue = plain.revenue;
            Assert.True(h.cmd.AgreeLaterTime(agreed.id, 60).ok);
            // both on time (past the agreed order's first deadline, within its new one)
            h.s.time = agreed.agreed.was + 10 * MIN;
            plain.deadline = h.s.time + MIN;
            foreach (var x in new[] { plain, agreed }) x.loaded = x.totalPallets;
            int record = c.record.Count, perfect = h.s.metrics.perfectToday ?? 0;
            h.s.reputation = 50;
            ShipmentSystem.DeliverOutbound(h.Ctx(), plain);
            double plainGain = h.s.reputation - 50;
            h.s.reputation = 50;
            ShipmentSystem.DeliverOutbound(h.Ctx(), agreed);
            double agreedGain = h.s.reputation - 50;
            Assert.False(agreed.late);
            Assert.Equal(JsMath.Round(plain.revenue * (1 + ECONOMY.onTimeBonusShare)), plain.revenueEarned);
            Assert.Equal(JsMath.Round(agreed.revenue), agreed.revenueEarned);
            Assert.Equal(0, agreed.penaltyCharged);
            Assert.True(plainGain > 0);
            Assert.Equal(plainGain * PROMISE.reputationShare, agreedGain, 6);
            Assert.Equal(perfect + 1, h.s.metrics.perfectToday ?? 0);
            // the client's service level (once out of its opening grace) counts both on time
            Assert.True(c.onTime >= 2);
        }

        [Fact(DisplayName = "missed anyway, an agreed order is late against its new time and the discount stands")]
        public void MissedAnyway()
        {
            var (h, sh, _) = Order();
            Assert.True(h.cmd.AgreeLaterTime(sh.id, 30).ok);
            double value = sh.revenue;
            sh.loaded = sh.totalPallets;
            h.s.time = sh.deadline + 5 * MIN;
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            Assert.True(sh.late);
            Assert.Equal(JsMath.Round(value), sh.revenueEarned);
            Assert.True(sh.penaltyCharged > 0);
        }

        [Fact(DisplayName = "the order panel offers the call once the leave-by time is near or past, and says why the customer refuses")]
        public void Panel()
        {
            var (h, sh, c) = Order();
            Assert.False(Gameplay7Views.Promise(h.s, sh).show);
            h.s.time = Helpers.LeaveBy(sh) - 20 * MIN;
            var v = Gameplay7Views.Promise(h.s, sh);
            Assert.True(v.show);
            Assert.Null(v.refusal);
            Assert.Equal(PROMISE.minutes.Length, v.buttons.Count);
            Assert.Contains("+30 min", v.buttons[0].label);
            c.warnedAt = h.s.time;
            v = Gameplay7Views.Promise(h.s, sh);
            Assert.NotNull(v.refusal);
            Assert.Equal(v.refusal, v.text);
            c.warnedAt = -1;
            Assert.True(h.cmd.AgreeLaterTime(sh.id, 60).ok);
            v = Gameplay7Views.Promise(h.s, sh);
            Assert.True(v.show);
            Assert.Empty(v.buttons);
            Assert.Contains("agreed a later time", v.text);
        }

        [Fact(DisplayName = "saved and loaded, an agreed time and the day's book come back; a game that never asks saves neither")]
        public void Saved()
        {
            var (h, sh, _) = Order();
            string before = SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null));
            Assert.DoesNotContain("\"agreed\"", before);
            Assert.DoesNotContain("\"promises\"", before);
            Assert.True(h.cmd.AgreeLaterTime(sh.id, 30).ok);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            var b = back.state.shipments[sh.id];
            Assert.Equal(sh.agreed.was, b.agreed.was);
            Assert.Equal(sh.agreed.discount, b.agreed.discount);
            Assert.Equal(1, back.state.promises.byClient[sh.customer]);
        }
    }
}
