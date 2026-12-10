using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using WareFlow.Sim.Tests.Ported;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Audit10
{
    /// <summary>
    /// Audit 2.10, spot work: an urgent order or an add-on was offered for the taking whatever the work booked here (2.9.0:
    /// the round 8 player, taking every offer it had stock for, ended about half of them late at the pharma contract).
    /// This test uses only what 2.9.0 had, and fails there.
    /// </summary>
    public class SpotInTimeTests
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

        [Fact(DisplayName = "an urgent order is not taken while orders here are running late: the card says why, and the offer stays")]
        public void UrgentWaitsForTheWork()
        {
            var h = Game();
            var s = h.s;
            var o = SpotWork.ForceOffer(h.Ctx(), SpotKind.urgent);
            Assert.NotNull(o);
            // nothing booked, nothing late: it can be taken
            Assert.Null(SpotWork.Refusal(s, h.L(), o));

            // orders of another product whose leave-by has passed with nothing loaded: one is not enough to turn it down
            var c = s.contracts.active.Values.First();
            string other = c.skus.First(k => k != o.sku && Products.FreightOf(k) == Freight.goods);
            for (int i = 0; i < 2; i++) // SPOT.lateOrders
            {
                Assert.Null(SpotWork.Refusal(s, h.L(), o));
                string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(c), sku = other, pallets = 2, priority = Priority.standard, etaMinutes = 30 });
                var late = s.shipments[id];
                late.deadline = s.time + late.transitTime + EXIT_ALLOWANCE - 60;
                Assert.True(Describe.RunningLate(s, late));
            }

            string why = SpotWork.Refusal(s, h.L(), o);
            Assert.NotNull(why);
            Assert.Contains("late", why);
            Assert.False(h.cmd.AcceptSpot(o.id).ok);
            Assert.Equal(why, Gameplay8Views.Spot(s).offers.Single(x => x.id == o.id).refusal);
            // the offer stays on the board: once the work is through it may be taken
            h.Run(2);
            Assert.Contains(s.spot.offers, x => x.id == o.id);
            Assert.Empty(s.spot.jobs);
        }
    }
}
