using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Office;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/logistics.test.ts: the office's logistics coordinators and the shipments' logistics steps.</summary>
    public class LogisticsTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        /// <summary>A small unit with its office rented and `n` logistics coordinators at their desks.</summary>
        static SimHarness WithCoordinators(int n)
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 2;
            if (n != 0) Assert.True(h.cmd.SetOfficeCount(OfficeRole.logistics, n).ok);
            return h;
        }

        static List<StaffMember> Coordinators(GameState s) => StaffSystem.Members(s).Filter(m => m.role == StaffRole.logistics && !m.dismissed);

        static Contract ContractOf(GameState s, string client) => s.contracts.active.Find(c => c.client == client);

        [Fact]
        public void LogisticsCoordinatorsBookDeliveriesInFromTheSuppliersShippingNoticesRecordedAheadAQuickerCheckInAndNoWaitForADoor()
        {
            var h = WithCoordinators(1);
            var s = h.s;
            var fx = OfficeEffects.Of(s);
            Assert.True(fx.advised);
            // (the cut scales with the coordinator's weight: a rookie organiser counts a fifth more than a plain rookie)
            Assert.True(fx.checkIn == Math.Max(OFFICE.checkInFloor, 1 - OFFICE.checkInCut * OfficeEffects.OfficeStrength(s, OfficeRole.logistics)), "a coordinator cuts check-in by 30% of their weight");
            var mods = SimContext.ComputeModifiers(s, h.L());
            Assert.True(mods.advised);
            Assert.True(mods.planned, "orders are planned as the operations software does");
            // the opening delivery has been and gone, so the conveyor door is free
            Assert.True(h.Run(40 * MIN, () => s.trucks["TRK-2481"] == null && string.IsNullOrEmpty(s.docks["N1"].truckId)), "the opening delivery has been and gone (round to the north yard and back)");
            var post = ContractOf(s, "Larkspur Post");
            string id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(post), etaMinutes = 2 });
            var sh = s.shipments[id];
            Assert.True(sh.advised == true, "booked in from its shipping notice");
            Assert.Equal(s.time, sh.steps.transit);
            Assert.Equal(1, s.office.advisedToday);
            Assert.Equal("Booked in", Views.Tracking(s, sh).steps.FindFirst(x => x.key == "notice").label);
            var t = s.trucks[sh.truckId];
            Assert.True(h.Run(10 * MIN, () => t.checkedIn));
            Assert.Equal(t.gateInAt, sh.steps.arrived);
            // it was expected: sent to its conveyor door as soon as it is in, with no autopilot wait at the gate
            Assert.True(h.Run(TRUCK.gateDecisionWindow, () => !string.IsNullOrEmpty(t.assignedDock)), "a door at once");
            Assert.Equal("N1", t.assignedDock);
        }

        [Fact]
        public void WithoutALogisticsCoordinatorADeliveryIsNotBookedInItChecksInAtTheNormalPaceAndWaitsForTheAutopilot()
        {
            var h = WithCoordinators(0);
            var s = h.s;
            Assert.False(OfficeEffects.Of(s).advised);
            Assert.Equal(1, SimContext.ComputeModifiers(s, h.L()).advisedCheckIn);
            var post = ContractOf(s, "Larkspur Post");
            string id = ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(post), etaMinutes = 2 });
            var sh = s.shipments[id];
            Assert.Null(sh.advised);
            Assert.True(sh.steps.recorded == sh.steps.confirmed, "its order, invoice and receipt are on record all the same");
            Assert.Equal("Shipped", Views.Tracking(s, sh).steps.FindFirst(x => x.key == "notice").label);
        }

        [Fact]
        public void ADeliveryBookedInAheadChecksInQuickerThanOneThatIsNot()
        {
            double CheckIn(int n)
            {
                var h = WithCoordinators(n);
                var s = h.s;
                var post = ContractOf(s, "Larkspur Post");
                var sh = s.shipments[ScheduleSystem.ScheduleInbound(h.Ctx(), new InboundOpts { booking = ScheduleSystem.ContractBooking(post), etaMinutes = 2 })];
                var t = s.trucks[sh.truckId];
                double atGate = -1;
                h.Run(10 * MIN, () =>
                {
                    if (atGate < 0 && t.status == TruckStatus.waitingAtGate) atGate = s.time;
                    return t.checkedIn;
                });
                return t.gateInAt - atGate;
            }
            double plain = CheckIn(0);
            double booked = CheckIn(1);
            Assert.True(booked < plain * 0.8, $"checked in in {Format.ToFixed(booked, 1)} s booked in, {Format.ToFixed(plain, 1)} s not");
        }

        [Fact]
        public void AnOrderIsProcessedAndReplenishedAsItIsBookedAndWithACoordinatorItLeavesTrackedTheCustomerPaysMoreForIt()
        {
            var h = WithCoordinators(1);
            var s = h.s;
            var northgate = ContractOf(s, "Northgate Retail");
            string id = ScheduleSystem.ScheduleOutbound(h.Ctx(), new OutboundOpts { booking = ScheduleSystem.ContractBooking(northgate), etaMinutes = 20 });
            var sh = s.shipments[id];
            Assert.True(sh.steps.processed == s.time, "processed: checked, given its door and its stock allocated");
            if (sh.@short == 0) Assert.True(sh.steps.replenished == s.time, "all of it in stock");
            // shipped with its documents and tracking
            Assert.True(h.Run(120 * MIN, () => sh.status == ShipmentStatus.inTransit || sh.status == ShipmentStatus.delivered), "it left");
            Assert.True(sh.tracking == true);
            var v = Views.Tracking(s, sh);
            Assert.Equal(new[] { "order", "processed", "replenished", "picked", "loaded", "shipped", "delivered" }, v.steps.Map(x => x.key));
            Assert.Equal("Tracked", v.steps.FindFirst(x => x.key == "shipped").label);
            Assert.Matches(new Regex("Shipping and documenting"), v.steps.FindFirst(x => x.key == "shipped").hint);
            // the tracking premium on delivery
            sh.deadline = s.time + 1000;
            double loaded = (double)sh.loaded / sh.totalPallets;
            ShipmentSystem.DeliverOutbound(h.Ctx(), sh);
            double expected = JsMath.Round(sh.revenue * loaded * (1 + ECONOMY.onTimeBonusShare) * (1 + OfficeEffects.Of(s).tracking));
            Assert.Equal(expected, sh.revenueEarned);
            Assert.True(s.office.trackingToday > 0);
            Assert.True(StaffViews.OfficeOf(s).trackingToday > 0);
        }

        [Fact]
        public void TheInboundStepsRunFromThePurchaseOrderToReceiving()
        {
            var h = Create(start: "unit");
            Quiet(h.s);
            var sh = h.s.shipments["SHP-78466"];
            List<string> Keys() => Views.Tracking(h.s, sh).steps.Map(x => $"{x.key}:{x.state}");
            Assert.Equal(new[] { "order:done", "recorded:done", "notice:done", "arrived:current", "received:pending" }, Keys());
            Assert.True(h.Run(30 * MIN, () => sh.status == ShipmentStatus.delivered));
            Assert.Equal(new[] { StepState.done, StepState.done, StepState.done, StepState.done, StepState.done }, Views.Tracking(h.s, sh).steps.Map(x => x.state));
            Assert.Equal("Received", Views.Tracking(h.s, sh).steps.Last().label);
        }

        [Fact]
        public void TrainingAnOfficeWorkerMakesTheirWorkGoFurtherSkilled13Expert16()
        {
            var h = WithCoordinators(1);
            var s = h.s;
            var m = Coordinators(s)[0];
            m.trait = StaffTraitId.quickLearner;
            m.xp = 0;
            Assert.Equal(1, OfficeEffects.OfficeStrength(s, OfficeRole.logistics));
            s.economy.cash = 10000;
            Assert.True(h.cmd.TrainStaff(m.id).ok);
            h.Run(1);
            Assert.Equal(OFFICE.skill[1], OfficeEffects.OfficeStrength(s, OfficeRole.logistics));
            Assert.True(OfficeEffects.Of(s).tracking > OFFICE.trackingShare, "more paid for tracking");
            Assert.True(OfficeEffects.Of(s).checkIn < 1 - OFFICE.checkInCut, "a quicker check-in");
            m.xp = SKILL.xpFor[2];
            h.Run(1);
            Assert.Equal(OFFICE.skill[2], OfficeEffects.OfficeStrength(s, OfficeRole.logistics));
            // the Staff tab lists them by their role with their training
            var team = StaffViews.View(s).officeTeam;
            Assert.True(team.Any(r => r.id == m.id && r.level == 3));
        }

        [Fact]
        public void OfficeStaffWorkAtTheirOwnDesksInTheOfficeBlockAndWalkOutThroughItsDoorAtTheEndOfTheDay()
        {
            var h = WithCoordinators(2);
            var s = h.s;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 1).ok);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.accountant, 1).ok);
            List<StaffMember> InOffice() => StaffSystem.Members(s).Filter(m => m.post is PostOffice);
            Assert.True(h.Run(20 * MIN, () => InOffice().Count == 4 && InOffice().All(m => m.status == StaffStatus.working)), "all four at work");
            var slots = new HashSet<int>(InOffice().Map(m => ((PostOffice)m.post).slot));
            Assert.True(slots.Count == 4, "a desk each");
            foreach (var m in InOffice())
            {
                var desk = Layout.OfficeDesks.OFFICE_DESKS[((PostOffice)m.post).slot];
                Assert.True(m.x == desk.x && m.z == desk.z && m.heading == desk.heading, $"{m.name} at their desk");
                Assert.True(!m.indoor, "the office block is not the warehouse");
            }
            // at the end of the day shift they leave by the door
            var one = InOffice()[0];
            h.Run(7 * 60 * MIN);
            Assert.True(h.Run(30 * MIN, () => one.status == StaffStatus.leaving || one.status == StaffStatus.offsite), "going home");
        }
    }
}
