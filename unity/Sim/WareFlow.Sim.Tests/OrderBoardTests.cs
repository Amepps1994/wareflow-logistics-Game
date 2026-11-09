using System;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The Overview's Orders list (UiModel/OrderViews.cs Board): every open order and nothing else, the late ones first,
    /// then the ones held up, then by the time left; each row's hold the same sentence as the order's own panel; and
    /// reading it leaves the state as it was.
    /// </summary>
    public class OrderBoardTests
    {
        static bool Open(Shipment sh) => sh.status != ShipmentStatus.delivered && sh.status != ShipmentStatus.cancelled;

        /// <summary>0 late and still here, 1 held up, 2 on track here, 3 on the road (late or not).</summary>
        static int Group(OrderBoardRow r) => r.onWay ? 3 : r.late ? 0 : r.hold != null ? 1 : 2;

        /// <summary>The rows in the board's order: by group, then by the time left (an infinite one last).</summary>
        static void InOrder(OrderBoard b)
        {
            for (int i = 1; i < b.rows.Count; i++)
            {
                var a = b.rows[i - 1];
                var c = b.rows[i];
                Assert.True(Group(a) <= Group(c), $"{a.id} (group {Group(a)}) before {c.id} (group {Group(c)})");
                if (Group(a) == Group(c)) Assert.True(a.left <= c.left, $"{a.id} ({a.left} min left) before {c.id} ({c.left} min left)");
            }
        }

        [Theory(DisplayName = "{start}: the Orders list has every open order once, in order of urgency, and its counts add up")]
        [InlineData("classic")]
        [InlineData("unit")]
        public void TheOrdersListHasEveryOpenOrderOnceInOrderOfUrgency(string start)
        {
            var h = Create(start: start);
            foreach (var hours in new[] { 0, 2, 5 })
            {
                if (hours > 0) h.Run(hours * 60 * SIM_SECONDS_PER_GAME_MINUTE);
                var s = h.s;
                var b = OrderViews.Board(s);
                int open = s.shipments.CountWhere(Open);
                Assert.Equal(open, b.rows.Count);
                Assert.Equal(Views.KpisOf(s).activeShipments, b.rows.Count);
                var seen = new System.Collections.Generic.HashSet<string>();
                foreach (var r in b.rows)
                {
                    Assert.True(seen.Add(r.id), $"{r.id} listed twice");
                    var sh = s.shipments[r.id];
                    Assert.True(Open(sh), $"{r.id} is {sh.status}");
                    Assert.Equal(sh.type == ShipmentType.inbound, r.inbound);
                    Assert.Equal(Describe.RunningLate(s, sh), r.late);
                    Assert.Equal(Describe.OnItsWay(s, sh), r.onWay);
                    Assert.Equal(Group(r), OrderViews.Group(r));
                    // the chip: the order's own status, but "Order confirmed" short for a row ("Picking" once released)
                    Assert.Equal(sh.status == ShipmentStatus.orderConfirmed && !r.late ? (sh.released ? "Picking" : "Confirmed") : Describe.ShipmentStatusText(sh, s), r.status);
                    Assert.Equal(OrderViews.Lines(s, sh).hold?.text, r.hold);
                    Assert.InRange(r.progress, 0, 1);
                }
                Assert.Equal(b.rows.Count(r => r.late), b.late);
                Assert.Equal(b.rows.Count(r => !r.late && r.hold != null), b.held);
                InOrder(b);
            }
        }

        [Fact(DisplayName = "a delivery past its deadline heads the list, said to be late, and an order short of stock comes before the ones on track")]
        public void ALateDeliveryHeadsTheListAndAShortOrderComesBeforeTheOnesOnTrack()
        {
            var h = Create();
            Quiet(h.s);
            var s = h.s;
            // nothing in the racks yet: safety helmets only arrive on TRK-2481, so this order is short and says so
            var shortId = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "HLM-Y", pallets = 2 });
            // the delivery due last made late: its deadline already passed
            Shipment lateOne = null;
            foreach (var sh in s.shipments.ValuesInPlace)
                if (sh.type == ShipmentType.inbound && Open(sh) && (lateOne == null || sh.deadline > lateOne.deadline)) lateOne = sh;
            Assert.NotNull(lateOne);
            lateOne.deadline = s.time - 12 * SIM_SECONDS_PER_GAME_MINUTE;
            var b = OrderViews.Board(s);
            Assert.Equal(lateOne.id, b.rows[0].id);
            Assert.True(b.rows[0].late);
            Assert.EndsWith("late", b.rows[0].clock);
            Assert.Equal("Delayed", b.rows[0].status);
            Assert.Equal(Tone.bad, b.rows[0].tone);
            Assert.True(b.late >= 1);
            var shortRow = b.rows.Find(r => r.id == shortId);
            Assert.NotNull(shortRow);
            Assert.StartsWith($"2 pallets short of {Products.Product("HLM-Y").name}", shortRow.hold);
            Assert.Equal(Tone.warn, shortRow.holdTone);
            int at = b.rows.FindIndexOf(r => r.id == shortId);
            for (int i = at + 1; i < b.rows.Count; i++) Assert.False(b.rows[i].late && !b.rows[i].onWay, $"{b.rows[i].id} is late at the site but listed after a held-up order");
            InOrder(b);
        }

        [Fact(DisplayName = "an order's row says who it is for, how many of its pallets have moved and its door")]
        public void AnOrdersRowSaysWhoItIsForHowManyPalletsHaveMovedAndItsDoor()
        {
            var h = Create(tutorial: true, start: "classic");
            var s = h.s;
            var sh = s.shipments[OrderViews.FIRST_ORDER];
            var row = OrderViews.Board(s).rows.Find(r => r.id == sh.id);
            Assert.NotNull(row);
            Assert.False(row.inbound);
            Assert.Equal(!string.IsNullOrEmpty(sh.customer) ? sh.customer : sh.destination, row.party);
            Assert.Equal($"{sh.loaded}/{sh.totalPallets}", row.pallets);
            // its pallets are staged at its planned door, and its truck has none yet
            Assert.Equal(Describe.DoorName(s, sh.plannedDock), row.door);
            Assert.Equal(Describe.Clock(s, sh).countdown, row.clock);
            Assert.EndsWith("left", row.clock);
        }

        [Fact(DisplayName = "reading the Orders list leaves the state exactly as it was")]
        public void ReadingTheOrdersListLeavesTheStateAsItWas()
        {
            var h = Create();
            for (int i = 0; i < 4; i++)
            {
                string before = Fingerprint(h.s);
                OrderViews.Board(h.s);
                Assert.Equal(before, Fingerprint(h.s));
                h.Run(90 * SIM_SECONDS_PER_GAME_MINUTE);
            }
        }
    }
}
