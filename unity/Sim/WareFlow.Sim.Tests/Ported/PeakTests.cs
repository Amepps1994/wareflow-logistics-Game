using System;
using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Save;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Peak;
using static WareFlow.Sim.Config.Staff;
using static WareFlow.Sim.Tests.Ported.Group4Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/peak.test.ts: the peak season (config/peak), its agency crews, the network's notices and the Overview's view of it.</summary>
    public class PeakTests
    {
        [Fact]
        public void ThePeakRunsFromLateNovemberIntoDecemberWithNoticeBeforeItAndComesRoundEveryYear()
        {
            Assert.Equal(PeakPhase.none, PeakInfoOf(1).phase);
            int first = PEAK.startDoy;
            var coming = PeakInfoOf(first - PEAK.notice);
            Assert.Equal(PeakPhase.coming, coming.phase);
            Assert.Equal(PEAK.notice, coming.daysToStart);
            Assert.Equal(PeakPhase.none, PeakInfoOf(first - PEAK.notice - 1).phase);
            var start = PeakInfoOf(first);
            Assert.Equal(PeakPhase.peak, start.phase);
            Assert.Equal(1, start.dayIndex);
            Assert.Equal(PEAK.days, start.daysLeft);
            Assert.Equal(first, start.firstDay);
            Assert.Equal(first + PEAK.days - 1, start.lastDay);
            var last = PeakInfoOf(first + PEAK.days - 1);
            Assert.Equal(PeakPhase.peak, last.phase);
            Assert.Equal(1, last.daysLeft);
            Assert.Equal(PeakPhase.none, PeakInfoOf(first + PEAK.days).phase);
            var nextYear = PeakInfoOf(YEAR_DAYS + first + 2);
            Assert.Equal(PeakPhase.peak, nextYear.phase);
            Assert.Equal(1, nextYear.year);
            Assert.Equal(3, nextYear.dayIndex);
        }

        [Fact]
        public void DuringThePeakThePostAndParcelCarriersBookFarMoreTrucksEveryoneElseAFewMoreAndEveryPalletPaysMore()
        {
            Assert.True(ParcelClient(new[] { "PCL-M" }));
            Assert.True(ParcelClient(new[] { "MAIL-B", "BX-M" }));
            Assert.False(ParcelClient(new[] { "BX-M", "WTR-24" }));
            Assert.Equal(1, PeakVolume(1, new[] { "PCL-M" }));
            Assert.Equal(PEAK.volumeParcels, PeakVolume(PEAK.startDoy, new[] { "PCL-M" }));
            Assert.Equal(PEAK.volumeGoods, PeakVolume(PEAK.startDoy, new[] { "BX-M" }));
            Assert.Equal(1, PeakPay(1));
            Assert.Equal(PEAK.pay, PeakPay(PEAK.startDoy + 1));
            // the same order books for more on a peak day
            var a = Create();
            var b = Create();
            Quiet(a.s);
            Quiet(b.s);
            b.s.day = PEAK.startDoy;
            double ra = a.s.shipments[ScheduleSystem.ScheduleOutbound(a.Ctx(), new OutboundOpts { pallets = 4, priority = Priority.standard })].revenue;
            double rb = b.s.shipments[ScheduleSystem.ScheduleOutbound(b.Ctx(), new OutboundOpts { pallets = 4, priority = Priority.standard })].revenue;
            Assert.True(Math.Abs(rb / ra - PEAK.pay) < 0.02, $"{Js.S(rb)} against {Js.S(ra)}");
        }

        [Fact]
        public void AgencyCrewsAddASorterToEveryShiftAndASecondGateClerkAtAPremiumOnlyAroundThePeakAndGoFirstWhenCut()
        {
            var h = Create(start: "unit");
            Quiet(h.s);
            Assert.True(!h.cmd.SetAgencyCrews(1).ok, "not in October");
            h.s.day = PEAK.startDoy - 1;
            int sortersBefore = StaffSystem.Wanted(h.s, ShiftId.day, StaffRole.sorter);
            int clerksBefore = StaffSystem.Wanted(h.s, ShiftId.evening, StaffRole.clerk);
            Assert.Equal(1, clerksBefore);
            Assert.Contains("sorter", StaffSystem.AgencyCrewAdds(h.s));
            Assert.True(h.cmd.SetAgencyCrews(1).ok, "in the run-up");
            Assert.Equal(1, h.s.staffing.agency);
            Assert.Equal(sortersBefore + 1, StaffSystem.Wanted(h.s, ShiftId.day, StaffRole.sorter));
            Assert.Equal(2, StaffSystem.Wanted(h.s, ShiftId.evening, StaffRole.clerk));
            Assert.True(StaffSystem.AgencyExtra(h.s, StaffRole.@operator, 2) == 0, "operators are never agency");
            var temps = StaffSystem.Members(h.s).Filter(m => m.agency == true && !m.dismissed);
            Assert.True(temps.Count == 3 + 3, "a sorter and a clerk on each of three shifts");
            foreach (var m in temps)
            {
                Assert.True(m.role == StaffRole.sorter || m.role == StaffRole.clerk);
                Assert.True(Math.Abs(MemberWage(m) - WageRate(m.role, m.shift, SkillLevel(m.xp)) * PEAK.crewPremium) < 1e-9, "the premium");
            }
            int own = StaffSystem.Members(h.s).Count(m => m.agency != true && !m.dismissed);
            Assert.True(h.cmd.SetAgencyCrews(2).ok);
            Assert.True(StaffSystem.Wanted(h.s, ShiftId.night, StaffRole.sorter) == Math.Min(STAFF.maxSorters, sortersBefore + 2), "two crews, within the most sorters a shift can have");
            Assert.True(StaffSystem.Wanted(h.s, ShiftId.night, StaffRole.clerk) == 2, "the second crew adds no clerk");
            Assert.True(h.cmd.SetAgencyCrews(5).ok);
            Assert.True(h.s.staffing.agency == PEAK.maxCrews, "capped");
            Assert.True(h.cmd.SetAgencyCrews(0).ok);
            Assert.True(StaffSystem.Members(h.s).Count(m => m.agency == true && !m.dismissed) == 0, "the temps are let go");
            Assert.True(StaffSystem.Members(h.s).Count(m => m.agency != true && !m.dismissed) == own, "the roster's own people stay");
            Assert.True(h.cmd.SetAgencyCrews(1).ok, "and can be taken on again");
            h.s.day = PEAK.startDoy + PEAK.days + 2;
            Assert.True(!h.cmd.SetAgencyCrews(2).ok, "not once it is over");
            Assert.True(h.cmd.SetAgencyCrews(0).ok, "but they can always be let go");
        }

        [Fact]
        public void TheNetworkAnnouncesThePeakAheadWhenItBeginsAndReportsItWithTheCrewsReleasedWhenItIsOver()
        {
            var state = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
            Quiet(state);
            var net = new Network(new List<GameState> { state });
            var s = net.Active.state;
            List<string> Titles() => s.notifications.Map(n => n.title);
            s.day = PEAK.startDoy - PEAK.notice;
            net.CheckPeak();
            Assert.True(Titles().Any(t => t.StartsWith("Peak season in 3 days", StringComparison.Ordinal)), "announced");
            net.CheckPeak();
            Assert.True(Titles().Count(t => t.StartsWith("Peak season in", StringComparison.Ordinal)) == 1, "once");
            s.day = PEAK.startDoy;
            net.CheckPeak();
            Assert.Contains("Peak season has begun", Titles());
            s.staffing.agency = 1;
            // nine days of records
            for (int d = PEAK.startDoy; d < PEAK.startDoy + PEAK.days; d++) s.economy.days.Add(new DayRecord { day = d, revenue = 1000, costs = 400, penalties = 0, shipments = 10, late = 1 });
            s.day = PEAK.startDoy + PEAK.days;
            net.CheckPeak();
            // the C# game grades the peak in its report title (the 2.3 plan): 90% on time is a B
            var report = s.notifications.FindFirst(n => n.title == "Peak season is over: grade B");
            Assert.True(report != null, "reported");
            Assert.True(report.body.Contains($"{10 * PEAK.days} shipments"), report.body);
            Assert.True(report.body.Contains("90% on time"), report.body);
            Assert.True(report.body.Contains("released"), report.body);
            Assert.True(s.staffing.agency == 0, "crews released");
            net.CheckPeak();
            Assert.True(s.notifications.Count(n => n.title.StartsWith("Peak season is over", StringComparison.Ordinal)) == 1, "reported once");
            // the view during the peak
            s.day = PEAK.startDoy + 2;
            s.metrics.completedToday = 4;
            s.economy.revenueToday = 300;
            var v = SiteViews.PeakOf(net.States, s);
            Assert.Equal(PeakPhase.peak, v.phase);
            Assert.Equal(3, v.dayIndex);
            Assert.Equal(10 * PEAK.days + 4, v.shipments);
            Assert.Equal(1000 * PEAK.days + 300, v.revenue);
            s.day = 1;
            Assert.Null(SiteViews.PeakOf(net.States, s));
        }

        [Fact]
        public void AgencyCrewsAndTheTempsSurviveASave()
        {
            var h = Create(start: "unit");
            Quiet(h.s);
            h.s.day = PEAK.startDoy;
            Assert.True(h.cmd.SetAgencyCrews(1).ok);
            var temp = StaffSystem.Members(h.s).FindFirst(m => m.agency == true);
            var res = SaveSystem.RestoreSave(SaveJson(h.s));
            Assert.NotNull(res);
            Assert.Equal(1, res.state.staffing.agency);
            Assert.True(res.state.staff[temp.id]?.agency == true);
        }
    }
}
