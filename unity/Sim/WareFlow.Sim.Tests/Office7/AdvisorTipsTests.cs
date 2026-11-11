using System.Collections.Generic;
using System.Linq;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Office7
{
    /// <summary>Round 7: the advisor's two tips, shift leads and the people office, each when its moment comes and gone once acted on.</summary>
    public class AdvisorTipsTests
    {
        [Fact(DisplayName = "the shift-lead tip comes from day 3 with someone Skilled and no lead, and goes once a shift is led")]
        public void ShiftLeadTip()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var states = new List<GameState> { s };
            s.day = 3;
            foreach (var m in StaffSystem.Members(s)) m.xp = 0;
            Assert.Null(Advisor.Make("shift-lead", states, s.progress, s));
            var a = StaffSystem.Members(s).First(m => m.shift == ShiftId.day && StaffRoles.IsFloor(m.role));
            a.xp = Config.Staff.SKILL.xpFor[1];
            var tip = Advisor.Make("shift-lead", states, s.progress, s);
            Assert.NotNull(tip);
            Assert.Equal("staff", tip.tab);
            Assert.True(h.cmd.MakeLead(a.id).ok);
            Assert.Null(Advisor.Make("shift-lead", states, s.progress, s));
            Assert.Contains("shift-lead", Advisor.IDS);
        }

        [Fact(DisplayName = "the people-office tip comes with both floors rented, and goes once HR or safety is in")]
        public void PeopleOfficeTip()
        {
            var h = Create();
            var s = h.s;
            Quiet(s);
            var states = new List<GameState> { s };
            Assert.Null(Advisor.Make("people-office", states, s.progress, s));
            s.upgrades[UpgradeId.siteOffice] = 3;
            Assert.NotNull(Advisor.Make("people-office", states, s.progress, s));
            Assert.True(h.cmd.SetOfficeCount(OfficeRole.safety, 1).ok);
            Assert.Null(Advisor.Make("people-office", states, s.progress, s));
        }
    }
}
