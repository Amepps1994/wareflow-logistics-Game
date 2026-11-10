using System.Linq;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Config.Morale;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Depth3
{
    /// <summary>
    /// Pay against the local market and the crews' pallet bonus (gameplay depth, round 3: Config.Pay, PolicySystem). The
    /// market rate keeps the game exactly as it was; below it saves wages and costs welfare, sick calls and Experts; above it
    /// the other way round; the bonus buys pace with money and near misses.
    /// </summary>
    public class PayTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;
        const double HOUR = 60 * MIN;

        static Ported.SimHarness Game()
        {
            var h = Create();
            Quiet(h.s);
            h.Run(5);
            return h;
        }

        [Fact(DisplayName = "a site at the market rate keeps nothing new: no policy in its state or its save")]
        public void MarketKeepsNothing()
        {
            var h = Game();
            Assert.Null(h.s.policy);
            Assert.Same(Pay.MARKET, Pay.Of(h.s));
            Assert.DoesNotContain("\"policy\"", SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.DoesNotContain(StaffSystem.SiteWelfare(h.s).reasons, r => r.label == Pay.BELOW.label || r.label == Pay.ABOVE.label);
            foreach (var m in h.s.staff.Values) Assert.Equal(MemberWage(m), Pay.Wage(h.s, m));
        }

        [Fact(DisplayName = "below the market: a tenth off the site's own wages (agency temps as they were), welfare down ten, and back to the market clears it")]
        public void BelowMarket()
        {
            var h = Game();
            double day = PolicySystem.DailyWages(h.s);
            double welfare = StaffSystem.SiteWelfare(h.s).score;
            var m = h.s.staff.Values.First(x => StaffRoles.IsFloor(x.role));
            Assert.True(h.cmd.SetPay(PayLevel.below).ok);
            Assert.Equal(PayLevel.below, h.s.policy.pay);
            Assert.Equal(MemberWage(m) * 0.9, Pay.Wage(h.s, m), 9);
            m.agency = true;
            Assert.Equal(MemberWage(m), Pay.Wage(h.s, m), 9);
            m.agency = null;
            Assert.Equal(JsMath.Round(day * 0.9), PolicySystem.DailyWages(h.s), 0);
            Assert.Equal(welfare - 10, StaffSystem.SiteWelfare(h.s).score, 9);
            Assert.Contains(StaffSystem.SiteWelfare(h.s).reasons, r => r.label == "Below market" && r.delta == -10);
            Assert.False(h.cmd.SetPay(PayLevel.below).ok);
            Assert.True(h.cmd.SetPay(PayLevel.market).ok);
            Assert.Null(h.s.policy);
        }

        [Fact(DisplayName = "the wages paid follow the pay: an hour below the market books a tenth less than the same hour at it")]
        public void WagesPaidFollowThePay()
        {
            var a = Game();
            var b = Game();
            Assert.True(b.cmd.SetPay(PayLevel.below).ok);
            double wa = a.s.staffing.wagesToday, wb = b.s.staffing.wagesToday;
            a.Run(HOUR);
            b.Run(HOUR);
            double paidA = a.s.staffing.wagesToday - wa, paidB = b.s.staffing.wagesToday - wb;
            Assert.True(paidA > 0);
            Assert.Equal(paidA * 0.9, paidB, 0);
        }

        [Fact(DisplayName = "above the market: welfare up eight, new floor hires join with eight hours' experience (office hires do not), fewer sick calls")]
        public void AboveMarket()
        {
            var h = Game();
            double welfare = StaffSystem.SiteWelfare(h.s).score;
            Assert.True(h.cmd.SetPay(PayLevel.above).ok);
            Assert.Equal(welfare + 8, StaffSystem.SiteWelfare(h.s).score, 9);
            int before = h.s.staff.Count;
            Assert.True(h.cmd.SetStaffCount(ShiftId.night, FloorRole.checker, h.s.staffing.roster.counts[ShiftId.night][FloorRole.checker] + 1).ok);
            h.Run(1);
            var hired = h.s.staff.Values.Skip(before).ToList();
            Assert.NotEmpty(hired);
            Assert.All(hired, m => Assert.True(m.xp >= Pay.ABOVE.hireXp));
            Assert.True(Pay.ABOVE.sick < 1 && Pay.BELOW.sick > 1);
        }

        [Fact(DisplayName = "a pay cut stings: every Expert on the floor is strained a step for each level it falls, and may hand in their notice")]
        public void ACutStrainsExperts()
        {
            var h = Game();
            Assert.True(h.cmd.SetPay(PayLevel.above).ok);
            var experts = h.s.staff.Values.Where(m => StaffRoles.IsFloor(m.role) && !m.dismissed).Take(3).ToList();
            foreach (var m in experts) m.xp = SKILL.xpFor[2];
            var rookie = h.s.staff.Values.First(m => StaffRoles.IsFloor(m.role) && !experts.Contains(m) && SkillLevel(m.xp) < 3);
            // a rise strains nobody
            Assert.All(experts, m => Assert.Null(m.strain));
            var r = h.cmd.SetPay(PayLevel.below);
            Assert.True(r.ok);
            Assert.Contains("took the cut badly", r.message);
            Assert.All(experts, m => Assert.Equal(2 * Pay.cutStrain, m.strain));
            Assert.Null(rookie.strain);
            // one step more and an Expert hands in their notice (from the day the morale system starts looking)
            experts[0].strain = MORALE.notice;
            Assert.True(MoraleSystem.Counts(experts[0]));
        }

        [Fact(DisplayName = "the Staff tab's pay view: three levels with a day's wages at each, the one in force marked")]
        public void PayView()
        {
            var h = Game();
            var v = PolicyViews.PayAndBonus(h.s);
            Assert.Equal(3, v.options.Count);
            Assert.Single(v.options, o => o.current);
            Assert.True(v.options.Single(o => o.current).id == PayLevel.market);
            var below = v.options.Single(o => o.id == PayLevel.below).perDay;
            var at = v.options.Single(o => o.id == PayLevel.market).perDay;
            var above = v.options.Single(o => o.id == PayLevel.above).perDay;
            Assert.True(below < at && at < above);
            Assert.Equal(PolicySystem.DailyWages(h.s), at);
            Assert.StartsWith("At the market rate", v.summary);
        }

        // -------------------------------------------------------------------------------------------------------------
        // The pallet bonus
        // -------------------------------------------------------------------------------------------------------------

        [Fact(DisplayName = "the pallet bonus: the crew on a bonus shift works six per cent faster; the other shifts as they were")]
        public void BonusPace()
        {
            var h = Game();
            var now = ShiftAt(h.s.time);
            var other = SHIFT_IDS.First(x => x != now);
            double pace = PolicySystem.CrewPace(h.s);
            Assert.Equal(StaffSystem.WelfarePace(h.s), pace, 12);
            Assert.True(h.cmd.SetBonus(other, true).ok);
            Assert.Equal(pace, PolicySystem.CrewPace(h.s), 12);
            Assert.True(h.cmd.SetBonus(now, true).ok);
            Assert.Equal(pace * Pay.BONUS.pace, PolicySystem.CrewPace(h.s), 12);
            Assert.True(PolicySystem.NearMissCooldown(h.s) < SAFETY.cooldown);
            Assert.Equal(new[] { ShiftId.day, ShiftId.evening, ShiftId.night }.Where(x => x == now || x == other).ToList(), h.s.policy.bonus);
            Assert.False(h.cmd.SetBonus(now, true).ok);
            Assert.True(h.cmd.SetBonus(now, false).ok);
            Assert.True(h.cmd.SetBonus(other, false).ok);
            Assert.Null(h.s.policy);
        }

        [Fact(DisplayName = "the bonus is paid with the wages for every pallet a forklift sets down while a bonus shift is on")]
        public void BonusPaid()
        {
            var h = Create();
            h.Run(5);
            Assert.True(h.cmd.SetBonus(ShiftAt(h.s.time), true).ok);
            double moves = h.s.forklifts.Values.Sum(f => f.movesToday);
            double wages = h.s.staffing.wagesToday;
            h.Run(HOUR);
            double moved = h.s.forklifts.Values.Sum(f => f.movesToday) - moves;
            Assert.True(moved > 0);
            Assert.Equal(moved * Pay.BONUS.perPallet, PolicySystem.BonusToday(h.s), 6);
            Assert.True(h.s.staffing.wagesToday - wages > moved * Pay.BONUS.perPallet);
            var v = PolicyViews.PayAndBonus(h.s);
            Assert.Equal(JsMath.Round(moved * Pay.BONUS.perPallet), v.bonusToday);
            Assert.Contains("$1.50", v.bonusText);
        }

        [Fact(DisplayName = "pay and the bonus are kept in the save and come back on loading")]
        public void SavedAndLoaded()
        {
            var h = Game();
            Assert.True(h.cmd.SetPay(PayLevel.above).ok);
            Assert.True(h.cmd.SetBonus(ShiftId.evening, true).ok);
            var back = SaveSystem.RestoreSave(SaveSystem.Serialize(SaveSystem.MakeSaveFile(h.s, null)));
            Assert.NotNull(back);
            Assert.Equal(PayLevel.above, back.state.policy.pay);
            Assert.Equal(new[] { ShiftId.evening }, back.state.policy.bonus);
        }
    }
}
