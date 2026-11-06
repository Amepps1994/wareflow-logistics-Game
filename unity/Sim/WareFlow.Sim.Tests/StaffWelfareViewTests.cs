using WareFlow.Sim.Config;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Welfare;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The Staff tab's welfare straight after a command that changes it: the welfare is cached for the tick
    /// (StaffSystem.SiteWelfare), and the commands that change what it reads clear it, so the tab never shows the score
    /// from before the purchase until the next tick.
    /// </summary>
    public class StaffWelfareViewTests
    {
        [Fact(DisplayName = "buying the breakroom changes the Staff view's welfare at once, with no tick between")]
        public void BuyingTheBreakroomChangesTheStaffViewsWelfareAtOnceWithNoTickBetween()
        {
            var h = Create(start: "unit");
            var s = h.s;
            Quiet(s);
            s.building = new BuildingState { size = 2, expansions = 1 };
            s.economy.cash = 100000;
            // the tab read first, as the HUD does every few frames: this tick's welfare is now cached
            var before = StaffViews.View(s).welfare;
            Assert.Equal(WELFARE.@base, before.score);
            long tick = s.tick;
            Assert.True(h.cmd.PurchaseUpgrade(UpgradeId.breakroom).ok);
            Assert.Equal(tick, s.tick);
            var after = StaffViews.View(s).welfare;
            Assert.Equal(WELFARE.@base + WELFARE.breakroom[1], after.score);
            Assert.True(after.pacePct > before.pacePct);
            Assert.Contains(after.reasons, r => r.label == "Staff breakroom");
        }

        [Fact(DisplayName = "an operations manager put in the office shows in the Staff view's welfare at once, with no tick between")]
        public void AnOperationsManagerPutInTheOfficeShowsInTheStaffViewsWelfareAtOnceWithNoTickBetween()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.Equal(WELFARE.@base, StaffViews.View(s).welfare.score);
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 1).ok);
            var after = StaffViews.View(s).welfare;
            Assert.Equal(WELFARE.@base + WELFARE.manager, after.score);
            Assert.Contains(after.reasons, r => r.label == "Operations manager");
            // and gone again as soon as the desk is emptied
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.manager, 0).ok);
            Assert.Equal(WELFARE.@base, StaffViews.View(s).welfare.score);
        }
    }
}
