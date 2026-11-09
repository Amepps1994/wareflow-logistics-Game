using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/shipments.test.ts: outbound orders, deliveries on time and late, and what they do to reputation.</summary>
    public class ShipmentsTests
    {
        [Fact(DisplayName = "an outbound order reserves stored pallets and creates pick jobs")]
        public void AnOutboundOrderReservesStoredPalletsAndCreatesPickJobs()
        {
            var h = Create();
            Quiet(h.s);
            var id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "WTR-24", pallets = 3 });
            var sh = h.s.shipments[id];
            Assert.Equal(0, sh.@short);
            Assert.Equal(3, sh.palletIds.Count);
            var picks = h.s.tasks.Values.Filter(k => k.type == TaskType.pick && k.shipmentId == id);
            Assert.Equal(3, picks.Count);
            foreach (var pid in sh.palletIds) Assert.Equal(id, h.s.pallets[pid].shipmentId);
        }

        [Fact(DisplayName = "an order for stock the warehouse does not have is counted short")]
        public void AnOrderForStockTheWarehouseDoesNotHaveIsCountedShort()
        {
            var h = Create();
            Quiet(h.s);
            // nothing in the racks yet: safety helmets only arrive on TRK-2481
            var id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "HLM-Y", pallets = 2 });
            var sh = h.s.shipments[id];
            Assert.Equal(2, sh.@short);
            Assert.True(h.s.notifications.Any(n => n.title == $"{id} is short of stock"));
        }

        [Fact(DisplayName = "a delivery on time earns its revenue and improves the record")]
        public void ADeliveryOnTimeEarnsItsRevenueAndImprovesTheRecord()
        {
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments["SHP-78431"];
            double cash = h.s.economy.cash;
            int window = h.s.metrics.onTimeWindow.Count;
            Assert.True(h.Run(120, () => sh.status == ShipmentStatus.delivered), sh.status.ToString());
            Assert.False(sh.late);
            Assert.True(h.s.economy.cash > cash, "revenue booked");
            Assert.True(sh.revenueEarned >= sh.revenue);
            Assert.True(h.s.metrics.onTimeWindow.Count >= window);
            Assert.True(h.s.metrics.onTimeWindow[h.s.metrics.onTimeWindow.Count - 1]);
        }

        [Fact(DisplayName = "a late delivery is penalised and hurts reputation")]
        public void ALateDeliveryIsPenalisedAndHurtsReputation()
        {
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments["SHP-78437"];
            sh.deadline = h.s.time - 10;
            double rep = h.s.reputation;
            double rate = MetricsSystem.OnTimeRate(h.s);
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            Assert.Equal(ShipmentStatus.delivered, sh.status);
            Assert.True(sh.late);
            Assert.True(sh.penaltyCharged > 0);
            Assert.True(h.s.reputation < rep);
            Assert.True(MetricsSystem.OnTimeRate(h.s) < rate);
        }

        [Fact(DisplayName = "an on-time shipment adds less to reputation the nearer it is to the top")]
        public void AnOnTimeShipmentAddsLessToReputationTheNearerItIsToTheTop()
        {
            Assert.True(OnTimeReputation(50) == REPUTATION.onTime, "the full gain with plenty of room");
            Assert.Equal(REPUTATION.onTime, OnTimeReputation(100 - REPUTATION.onTimeHeadroom));
            Assert.True(OnTimeReputation(90) < OnTimeReputation(80));
            Assert.True(OnTimeReputation(99) < 0.05);
            Assert.Equal(0, OnTimeReputation(100));
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments["SHP-78431"];
            sh.deadline = h.s.time + 1000;
            h.s.reputation = 95;
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            Assert.True(Math.Abs(h.s.reputation - (95 + OnTimeReputation(95))) < 1e-9, "a delivery adds what the curve gives");
        }

        [Fact(DisplayName = "each change to reputation is booked to its cause for the day, as far as it really moved")]
        public void EachChangeToReputationIsBookedToItsCauseForTheDayAsFarAsItReallyMoved()
        {
            var h = Create();
            Quiet(h.s);
            h.s.metrics.repToday = new Dictionary<ReputationCause, double>();
            h.s.reputation = 80;
            var late = h.s.shipments["SHP-78437"];
            late.deadline = h.s.time - 10;
            ShipmentSystem.DeliverOutbound(h.Ctx(), late);
            var onTime = h.s.shipments["SHP-78431"];
            onTime.deadline = h.s.time + 1000;
            ShipmentSystem.DeliverOutbound(h.Ctx(), onTime);
            // the C# game grades lateness (Balance.LateReputation, the 2.3 plan): 10 sim seconds late costs about a third of the full loss
            double lateLoss = LateReputation(Format.GameMinutes(10));
            Assert.True(Math.Abs(lateLoss - h.s.metrics.repToday[ReputationCause.late]) < 1e-9, $"booked {Js.S(h.s.metrics.repToday[ReputationCause.late])}, the loss {Js.S(lateLoss)}");
            Assert.True(Math.Abs(h.s.metrics.repToday[ReputationCause.onTime] - OnTimeReputation(80 + lateLoss)) < 1e-9);
            // at the floor a loss moves nothing, so nothing is booked
            h.s.reputation = 0;
            Helpers.AdjustReputation(h.s, -3, ReputationCause.road);
            Assert.False(h.s.metrics.repToday.ContainsKey(ReputationCause.road));
            // the Performance tab lists them biggest first
            Assert.Equal(new[] { ReputationCause.late, ReputationCause.onTime }, Views.ReputationToday(h.s).Map(r => r.cause));
        }

        [Fact(DisplayName = "reputation settles close to the on-time share instead of filling up")]
        public void ReputationSettlesCloseToTheOnTimeShareInsteadOfFillingUp()
        {
            // Reputation after `n` shipments from `start`, one in every `every` late (0: none), and its average over the last 100.
            (double end, double mean) Play(double start, int n, int every)
            {
                double r = start;
                double sum = 0;
                for (int i = 1; i <= n; i++)
                {
                    r = Math.Max(0, Math.Min(100, r + (every != 0 && i % every == 0 ? REPUTATION.late : OnTimeReputation(r))));
                    if (i > n - 100) sum += r;
                }
                return (r, sum / Math.Min(100, n));
            }
            // a new career's 72 still reaches the 90 goal within a day's work of shipments on time
            Assert.True(Play(72, 35, 0).end >= 90, Js.S(Play(72, 35, 0).end));
            Assert.True(Play(72, 300, 0).end < 100, "never quite full");
            // a long run at a steady on-time share hovers a little above it (balance.ts: 83 at 80%, 92 at 90%, 96 at 95%)
            foreach (var (every, share, settles) in new[] { (5, 80, 83), (10, 90, 92), (20, 95, 96) })
            {
                var (_, mean) = Play(72, 600, every);
                Assert.True(Math.Abs(mean - settles) < 1.5, $"{share}% on time settles at {Js.Fixed(mean, 1)}");
            }
        }

        [Fact(DisplayName = "a delivery that leaves short is paid pro rata but is not an on-time one for the record or the client")]
        public void ADeliveryThatLeavesShortIsPaidProRataButIsNotAnOnTimeOneForTheRecordOrTheClient()
        {
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments["SHP-78437"]; // a client's order, in transit
            var c = h.s.contracts.active[sh.contractId];
            // past the opening client's first hours, when it starts judging
            h.s.time = ContractSystem.JudgedFrom(c);
            sh.totalPallets = 4;
            sh.loaded = 1;
            sh.deadline = h.s.time + 600;
            double rep = h.s.reputation;
            int late = h.s.metrics.lateToday;
            int record = c.record.Count;
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            Assert.True(!sh.late, "not late");
            Assert.Equal(JsMath.Round(sh.revenue * 0.25 * (1 + ECONOMY.onTimeBonusShare)), sh.revenueEarned);
            Assert.True(h.s.metrics.onTimeWindow.Last() == false, "not on time and in full");
            Assert.Equal(record + 1, c.record.Count);
            Assert.True(c.record.Last() == false, "the client does not count it as served");
            Assert.True(h.s.metrics.lateToday == late, "but it was not late");
            Assert.True(Math.Abs(h.s.reputation - (rep + OnTimeReputation(rep) + REPUTATION.partial * 0.75)) < 1e-9, "reputation: on time, less the missing share");
            var notice = h.s.notifications.Find(n => n.title.StartsWith($"{sh.id} delivered", StringComparison.Ordinal));
            Assert.Equal(NotificationSeverity.warning, notice.severity);
            Assert.Matches(new Regex("1/4 pallets"), notice.body);
        }

        [Fact(DisplayName = "a picked order moves through loading to in transit and delivered")]
        public void APickedOrderMovesThroughLoadingToInTransitAndDelivered()
        {
            var h = Create();
            Quiet(h.s);
            var sh = h.s.shipments["SHP-78450"]; // TRK-2489's order, staged at Dock 3
            var seen = new List<ShipmentStatus>();
            h.Run(900, () =>
            {
                if (!seen.Contains(sh.status)) seen.Add(sh.status);
                // for (const ev of h.s.events) if (!ev.resolved) h.cmd.resolveEvent(ev.id, ev.defaultOption)
                AutoResolve(h);
                return sh.status == ShipmentStatus.delivered;
            });
            Assert.Equal(ShipmentStatus.delivered, sh.status);
            foreach (var st in new[] { ShipmentStatus.loading, ShipmentStatus.inTransit, ShipmentStatus.delivered })
                Assert.True(seen.Contains(st), $"went through {st}: {string.Join(", ", seen)}");
            Assert.True(sh.steps.loaded != null && sh.steps.transit != null && sh.steps.delivered != null);
        }
    }
}
