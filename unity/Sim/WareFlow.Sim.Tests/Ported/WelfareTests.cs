using System;
using WareFlow.Sim.Config;
using WareFlow.Sim.Layout;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Welfare;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/welfare.test.ts: the breakroom, the welfare score (config/welfare) and the pace it sets on the floor.</summary>
    public class WelfareTests
    {
        /// <summary>Everyone a rookie with a trait that does not change the pace of their work.</summary>
        static void Plain(GameState s)
        {
            foreach (var m in StaffSystem.Members(s))
            {
                m.trait = StaffTraitId.quickLearner;
                m.xp = 0;
            }
        }

        [Fact(DisplayName = "the breakroom is built in two stages as the building grows, and seats more people")]
        public void TheBreakroomIsBuiltInTwoStagesAsTheBuildingGrowsAndSeatsMorePeople()
        {
            Assert.Equal(8, BREAK_SEATS[0]);
            Assert.True(Walkways.BREAK_SLOTS.Length >= BreakSeats(2)); // a seat position for every seat
            var h = Create(start: "unit");
            var def = Upgrades.UPGRADE_BY_ID[UpgradeId.breakroom];
            Assert.Equal(0, Sites.UpgradeLimit(def, h.s)); // no room for it in a small unit
            h.s.economy.cash = 100000;
            Assert.False(h.cmd.PurchaseUpgrade(UpgradeId.breakroom).ok);
            h.s.building = new BuildingState { size = 2, expansions = 1 };
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.breakroom).ok);
            Assert.Equal(BREAKROOM_LEVELS[0].seats, BreakSeats(h.s.upgrades[UpgradeId.breakroom]));
            Assert.False(h.cmd.PurchaseUpgrade(UpgradeId.breakroom).ok); // the welfare suite needs a distribution centre
            h.s.building = new BuildingState { size = 3, expansions = 2 };
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.breakroom).ok);
            Assert.Equal(BREAKROOM_LEVELS[1].seats, BreakSeats(2));
            Assert.True(h.s.notifications.Any(n => n.title == "Upgrade: Staff breakroom"));
        }

        [Fact(DisplayName = "welfare starts neutral, the breakroom and a manager raise it, a full car park and a crowded break area lower it")]
        public void WelfareStartsNeutralTheBreakroomAndAManagerRaiseItAFullCarParkAndACrowdedBreakAreaLowerIt()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var w0 = StaffSystem.SiteWelfare(s);
            Assert.Equal(WELFARE.@base, w0.score);
            Assert.Equal(1, w0.pace); // a new site works at the pace the game was built on
            Assert.Equal(1, WelfarePaceOf(WELFARE.neutral));
            Assert.Equal(WELFARE.paceMax, WelfarePaceOf(100));
            Assert.Equal(WELFARE.paceMin, WelfarePaceOf(0));
            s.upgrades[UpgradeId.breakroom] = 1;
            h.Run(1);
            Assert.Equal(WELFARE.@base + WELFARE.breakroom[1], StaffSystem.SiteWelfare(s).score);
            s.upgrades[UpgradeId.breakroom] = 2;
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 1).ok);
            h.Run(1);
            Assert.Equal(WELFARE.@base + WELFARE.breakroom[2] + WELFARE.manager, StaffSystem.SiteWelfare(s).score);
            Assert.True(StaffSystem.SiteWelfare(s).pace > 1);
            // the car park ran out today
            s.carPark.overflowToday = 2;
            h.Run(1);
            Assert.Equal(WELFARE.@base + WELFARE.breakroom[2] + WELFARE.manager - 2 * WELFARE.roadEach, StaffSystem.SiteWelfare(s).score);
            s.carPark.overflowToday = 20;
            h.Run(1);
            Assert.Equal(WELFARE.@base + WELFARE.breakroom[2] + WELFARE.manager - WELFARE.roadCap, StaffSystem.SiteWelfare(s).score);
            Assert.True(StaffSystem.SiteWelfare(s).reasons.Any(r => r.label.Contains("parked on the road")));
            // more people on break than seats (set by hand: the staff system would send them to their posts)
            s.carPark.overflowToday = 0;
            s.upgrades[UpgradeId.breakroom] = 0;
            foreach (var m in StaffSystem.Members(s))
            {
                m.status = StaffStatus.idle;
                m.post = new PostBreak(0);
            }
            StaffSystem.WelfareChanged(s);
            Assert.True(StaffSystem.SiteWelfare(s).reasons.Any(r => r.delta == -WELFARE.crowded)); // crowded
            var v = StaffViews.View(s);
            Assert.True(v.issues.Any(i => i.key == "seats"));
            Assert.Equal(8, v.welfare.seats);
        }

        [Fact(DisplayName = "welfare sets the pace of the work on the floor")]
        public void WelfareSetsThePaceOfTheWorkOnTheFloor()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            Plain(s);
            var f = s.forklifts["FL-01"];
            double pace0 = StaffSystem.WelfarePace(s);
            Assert.Equal(1, pace0);
            Assert.True(Math.Abs(StaffSystem.OperatorPace(s, f).drive - pace0) < 1e-9);
            Assert.True(Math.Abs(StaffSystem.DoorPace(s, "D1") - pace0) < 1e-9); // the checker at Dock 1 works at the welfare pace
            Assert.True(Math.Abs(StaffSystem.GateFactor(s) - 1 / pace0) < 1e-9);
            s.upgrades[UpgradeId.breakroom] = 2;
            h.Run(1);
            double pace1 = StaffSystem.WelfarePace(s);
            Assert.True(pace1 > pace0);
            Assert.True(Math.Abs(StaffSystem.OperatorPace(s, f).drive - pace1) < 1e-9);
            Assert.True(Math.Abs(StaffSystem.OperatorPace(s, f).handling - pace1) < 1e-9);
            Assert.True(StaffSystem.GateFactor(s) < 1 / pace0);
        }
    }
}
