using System;
using WareFlow.Sim.Config;
using WareFlow.Sim.Data;
using WareFlow.Sim.Systems;
using WareFlow.Sim.Tests.Ported;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Tutorial;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The order panel's lines and what holds an order up (UiModel/OrderViews.cs Lines), and the guided shift's express
    /// order once it has left (FirstOrder): what each line has against the order's own allocation, the delivery or the
    /// reorder a short order is told about, the payday's words, and that reading them leaves the state as it was.
    /// </summary>
    public class OrderViewTests
    {
        /// <summary>Every pallet of the order's lines counted against its own list of pallets (those still in the game).</summary>
        static void LinesAgreeWithTheOrder(GameState s, Shipment sh, OrderLinesView v)
        {
            int listed = sh.palletIds.Count(id => s.pallets[id] != null && sh.lines.Any(l => l.sku == s.pallets[id].sku));
            Assert.Equal(listed, v.allocated);
            int sum = 0;
            foreach (var row in v.lines)
            {
                Assert.Equal(sh.palletIds.Count(id => s.pallets[id]?.sku == row.sku), row.allocated);
                Assert.True(row.staged + row.loaded <= row.allocated, $"{row.sku}: {row.staged} staged and {row.loaded} loaded of {row.allocated}");
                Assert.Equal(Math.Max(0, row.needed - row.allocated), row.@short);
                sum += row.allocated;
            }
            Assert.Equal(sum, v.allocated);
            Assert.Equal(sh.@short, v.@short);
        }

        [Theory(DisplayName = "{start}: the guided shift's express order has every pallet allocated and staged at its door, nothing short, and its truck waiting for a door")]
        [InlineData("unit")]
        [InlineData("classic")]
        public void TheGuidedShiftsExpressOrderHasEveryPalletAllocated(string start)
        {
            var h = Create(tutorial: true, start: start);
            var sh = h.s.shipments[OrderViews.FIRST_ORDER];
            Assert.Equal(TUTORIAL_OUTBOUND_TRUCK, sh.truckId);
            var v = OrderViews.Lines(h.s, sh);
            Assert.False(v.inbound);
            Assert.False(v.gone);
            Assert.Equal(sh.lines.Count, v.lines.Count);
            foreach (var row in v.lines)
            {
                Assert.Equal(row.needed, row.allocated);
                Assert.Equal(row.needed, row.staged);
                Assert.Equal(0, row.loaded);
                Assert.Equal(0, row.@short);
                Assert.Equal(Products.Product(row.sku).name, row.name);
            }
            Assert.Equal(sh.totalPallets, v.needed);
            LinesAgreeWithTheOrder(h.s, sh, v);
            // nothing short: what holds it is its truck in staging, waiting for the player to give it a door
            Assert.NotNull(v.hold);
            Assert.Equal(OrderHoldKind.door, v.hold.kind);
            Assert.Equal($"{TUTORIAL_OUTBOUND_TRUCK} is waiting in staging for you to give it a door.", v.hold.text);
            Assert.Contains(Describe.DoorName(h.s, sh.plannedDock), v.hold.hint);
            Assert.Null(v.hold.reorderSku);
            Assert.Null(v.hold.inboundId);
            Assert.Equal(EntityKind.truck, v.hold.cause.kind);
            Assert.Equal(TUTORIAL_OUTBOUND_TRUCK, v.hold.cause.id);
            // the delivery the shift starts with: every pallet expected, none off the truck yet
            var inbound = h.s.shipments[h.s.trucks[TUTORIAL_TRUCK].shipmentId];
            var iv = OrderViews.Lines(h.s, inbound);
            Assert.True(iv.inbound);
            foreach (var row in iv.lines) Assert.Equal(0, row.received);
            Assert.Equal(0, iv.received);
            Assert.Equal(inbound.totalPallets, iv.needed);
        }

        [Fact(DisplayName = "an order for stock the warehouse does not have names the delivery that brings it and when")]
        public void AnOrderForStockTheWarehouseDoesNotHaveNamesTheDeliveryThatBringsIt()
        {
            var h = Create();
            Quiet(h.s);
            // nothing in the racks yet: safety helmets only arrive on TRK-2481
            var id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = "HLM-Y", pallets = 2 });
            var sh = h.s.shipments[id];
            Assert.Equal(2, sh.@short);
            var v = OrderViews.Lines(h.s, sh);
            var row = Assert.Single(v.lines);
            Assert.True(row.allocated < row.needed, $"{row.allocated} allocated of {row.needed}");
            Assert.Equal(2, row.@short);
            LinesAgreeWithTheOrder(h.s, sh, v);
            var booked = Helpers.InboundFor(h.s, "HLM-Y");
            Assert.NotNull(booked);
            Assert.Equal(OrderHoldKind.stock, v.hold.kind);
            Assert.Equal(booked.id, v.hold.inboundId);
            Assert.Null(v.hold.reorderSku);
            var truck = h.s.trucks[booked.truckId];
            Assert.Equal($"2 pallets short of {Products.Product("HLM-Y").name}: {booked.id} brings it at {Format.ClockString(truck.eta)}.", v.hold.text);
            Assert.Equal(Tone.warn, v.hold.tone);
            // no promise that this order gets the delivery: short orders share stock as it comes in
            Assert.Equal("Short orders share its pallets as they come in, so this one may wait for a later delivery.", v.hold.hint);
        }

        /// <summary>A product in the racks that nothing is bringing in, with the fewest pallets free (so an order fits on one truck).</summary>
        static (string sku, int free) StockedWithNothingComing(SimHarness h)
        {
            var inv = Helpers.ComputeInventory(h.s, h.L());
            string sku = null;
            int free = int.MaxValue;
            foreach (var k in h.s.activeSkus)
            {
                var e = inv[k];
                int avail = e.pallets - e.reserved;
                if (avail <= 0 || Helpers.InboundFor(h.s, k) != null || e.incoming > 0 || Products.Product(k).storage == StorageType.cold) continue;
                if (avail < free)
                {
                    free = avail;
                    sku = k;
                }
            }
            Assert.True(sku != null, "a product in stock with nothing on its way");
            return (sku, free);
        }

        [Fact(DisplayName = "near the credit line a short order says why it cannot be reordered and offers no Reorder the command would refuse")]
        public void NearTheCreditLineAShortOrderOffersNoReorder()
        {
            var h = Create();
            Quiet(h.s);
            var (sku, free) = StockedWithNothingComing(h);
            var id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = sku, pallets = free + 2 });
            var sh = h.s.shipments[id];
            Assert.True(sh.@short > 0);
            // $100 of credit left: less than the reorder's fee
            h.s.economy.cash = Balance.CREDIT_LIMIT + 100;
            var v = OrderViews.Lines(h.s, sh);
            Assert.Equal(OrderHoldKind.stock, v.hold.kind);
            Assert.Null(v.hold.reorderSku);
            Assert.Equal($"{Format.Plural(sh.@short, "pallet")} short of {Products.Product(sku).name}, and no delivery of it is booked.", v.hold.text);
            Assert.Equal($"Reordering it costs ${Js.S(ECONOMY.reorderFee)}. {Blockers.CreditBlocker(Helpers.CreditLeft(h.s), ECONOMY.reorderFee)}", v.hold.hint);
            // and the command agrees
            Assert.False(h.cmd.ReorderSku(sku).ok);
        }

        [Fact(DisplayName = "an order bigger than the stock is short by the difference, offers the reorder with its fee, and names the delivery once it is booked")]
        public void AnOrderBiggerThanTheStockOffersTheReorder()
        {
            var h = Create();
            Quiet(h.s);
            var inv = Helpers.ComputeInventory(h.s, h.L());
            // a product in the racks that nothing is bringing in, with the fewest pallets free (so the order fits on one truck)
            string sku = null;
            int free = int.MaxValue;
            foreach (var k in h.s.activeSkus)
            {
                var e = inv[k];
                int avail = e.pallets - e.reserved;
                if (avail <= 0 || Helpers.InboundFor(h.s, k) != null || e.incoming > 0 || Products.Product(k).storage == StorageType.cold) continue;
                if (avail < free)
                {
                    free = avail;
                    sku = k;
                }
            }
            Assert.True(sku != null, "a product in stock with nothing on its way");
            var id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { sku = sku, pallets = free + 2 });
            var sh = h.s.shipments[id];
            Assert.True(sh.@short > 0, $"{sh.id} short by {sh.@short} ({free} of {sku} free, {sh.totalPallets} ordered)");
            var v = OrderViews.Lines(h.s, sh);
            var row = Assert.Single(v.lines);
            Assert.Equal(sh.totalPallets, row.needed);
            Assert.Equal(sh.totalPallets - sh.@short, row.allocated);
            Assert.True(row.allocated < row.needed);
            LinesAgreeWithTheOrder(h.s, sh, v);
            Assert.Equal(OrderHoldKind.stock, v.hold.kind);
            Assert.Null(v.hold.inboundId);
            Assert.Equal(sku, v.hold.reorderSku);
            Assert.Equal($"{Format.Plural(sh.@short, "pallet")} short of {Products.Product(sku).name}, and no delivery of it is booked.", v.hold.text);
            Assert.Contains($"${Js.S(ECONOMY.reorderFee)}", v.hold.hint);
            // the panel's Reorder runs the command; the order then waits for that delivery
            double cash = h.s.economy.cash;
            var r = h.cmd.ReorderSku(v.hold.reorderSku);
            Assert.True(r.ok, r.message);
            Assert.Equal(cash - ECONOMY.reorderFee, h.s.economy.cash);
            var after = OrderViews.Lines(h.s, sh);
            var booked = Helpers.InboundFor(h.s, sku);
            Assert.NotNull(booked);
            Assert.Equal(booked.id, after.hold.inboundId);
            Assert.Null(after.hold.reorderSku);
            Assert.StartsWith($"{Format.Plural(sh.@short, "pallet")} short of {Products.Product(sku).name}: {booked.id} brings it", after.hold.text);
        }

        [Fact(DisplayName = "reading the order views and the payday news leaves the state exactly as it was")]
        public void ReadingTheOrderViewsLeavesTheStateAsItWas()
        {
            void ReadAll(SimHarness h)
            {
                string before = Fingerprint(h.s);
                foreach (var sh in h.s.shipments.Values) OrderViews.Lines(h.s, sh);
                OrderViews.FirstOrder(h.s);
                Assert.Equal(before, Fingerprint(h.s));
            }
            var quick = Create();
            Quiet(quick.s);
            ReadAll(quick);
            ScheduleSystem.ScheduleOutbound(quick.Ctx(), new OutboundOpts { sku = "HLM-Y", pallets = 2 });
            ReadAll(quick);
            quick.Run(240);
            ReadAll(quick);
            var guided = Create(tutorial: true, start: "unit");
            ReadAll(guided);
            guided.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.True(guided.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, guided.s.shipments[OrderViews.FIRST_ORDER].plannedDock).ok);
            Assert.True(guided.Run(1800, () => Describe.OnItsWay(guided.s, guided.s.shipments[OrderViews.FIRST_ORDER])), "the express order left");
            ReadAll(guided);
        }

        [Fact(DisplayName = "the express order's news says when it should arrive while it is on its way, and what it paid once delivered")]
        public void TheExpressOrdersNewsSaysWhenItIsDueThenWhatItPaid()
        {
            var h = Create(tutorial: true);
            var sh = h.s.shipments[OrderViews.FIRST_ORDER];
            // still at the site: the order panel and the guided shift's card speak for it
            Assert.Null(OrderViews.FirstOrder(h.s));
            h.cmd.TutorialAdvance(TUTORIAL_STEP.load);
            Assert.True(h.cmd.AssignDock(TUTORIAL_OUTBOUND_TRUCK, sh.plannedDock).ok);
            Assert.True(h.Run(1800, () => Describe.OnItsWay(h.s, sh)), "the express order left");
            var going = OrderViews.FirstOrder(h.s);
            Assert.NotNull(going);
            Assert.False(going.paid);
            var eta = Describe.Clock(h.s, sh).eta;
            Assert.NotNull(eta);
            Assert.Equal($"{sh.id} is on its way, arriving about {Format.ClockString(eta.Value)}", going.title);
            Assert.Contains(sh.customer, going.detail);
            Assert.Equal(sh.id, going.shipmentId);
            Assert.True(h.Run(3600, () => sh.status == ShipmentStatus.delivered), "the express order was delivered");
            var paid = OrderViews.FirstOrder(h.s);
            Assert.NotNull(paid);
            Assert.True(paid.paid);
            Assert.True(paid.onTime, "sent as soon as the shift allowed, it is on time");
            Assert.Equal($"+${Format.FmtInt(sh.revenueEarned)} for {sh.id}, on time", paid.title);
            Assert.Equal(sh.revenueEarned, paid.earned);
            double xp = ShipmentSystem.ShipmentXp(sh, true, 1);
            Assert.True(xp > 0);
            Assert.Equal(xp, paid.xp);
            Assert.EndsWith($" +{Format.FmtInt(xp)} XP.", paid.detail);
            Assert.Empty(Invariants.CheckInvariants(h.s));
        }

        [Fact(DisplayName = "a late express order's payday says how late it was and what came off")]
        public void ALateExpressOrdersPaydaySaysHowLate()
        {
            var h = Create(tutorial: true);
            Quiet(h.s);
            var sh = h.s.shipments[OrderViews.FIRST_ORDER];
            // as if it had left at the loading step and will reach the customer 20 game minutes past its deadline
            h.s.tutorial.step = TUTORIAL_STEP.staff;
            sh.status = ShipmentStatus.inTransit;
            sh.loaded = sh.totalPallets;
            sh.deadline = h.s.time + Format.SimSecondsFromGameMinutes(10);
            sh.deliverAt = h.s.time + Format.SimSecondsFromGameMinutes(30);
            var going = OrderViews.FirstOrder(h.s);
            Assert.False(going.onTime);
            Assert.Equal($"{sh.id} is on its way, arriving about {Format.ClockString(sh.deliverAt)}", going.title);
            Assert.Contains("late penalty", going.detail);
            h.Run(Format.SimSecondsFromGameMinutes(31), () => sh.status == ShipmentStatus.delivered);
            Assert.Equal(ShipmentStatus.delivered, sh.status);
            var paid = OrderViews.FirstOrder(h.s);
            Assert.True(paid.paid);
            Assert.False(paid.onTime);
            double late = JsMath.Round(Format.GameMinutes(sh.steps.delivered.Value - sh.deadline));
            Assert.True(late >= 20, $"{Js.S(late)} min late");
            Assert.Equal($"+${Format.FmtInt(sh.revenueEarned)} for {sh.id}, {Js.S(late)} min late", paid.title);
            Assert.True(sh.penaltyCharged > 0);
            Assert.Contains($"−${Format.FmtInt(sh.penaltyCharged)}", paid.detail);
        }

        [Fact(DisplayName = "a quick start and a guided shift skipped before its loading step have no express order news")]
        public void AQuickStartHasNoExpressOrderNews()
        {
            var h = Create();
            var sh = h.s.shipments[OrderViews.FIRST_ORDER];
            bool seen = false;
            Assert.True(h.Run(3600, () =>
            {
                if (OrderViews.FirstOrder(h.s) != null) seen = true;
                return sh.status == ShipmentStatus.delivered;
            }), "the autopilot delivered the express order");
            Assert.False(seen, "never any news on a quick start");
            Assert.Null(OrderViews.FirstOrder(h.s));
            var skipped = Create(tutorial: true);
            skipped.cmd.TutorialAdvance(TUTORIAL_STEP.arrival);
            Assert.True(skipped.cmd.SkipTutorial().ok);
            var order = skipped.s.shipments[OrderViews.FIRST_ORDER];
            Assert.True(skipped.Run(3600, () => order.status == ShipmentStatus.delivered), "the autopilot delivered the express order");
            Assert.Null(OrderViews.FirstOrder(skipped.s));
        }
    }
}
