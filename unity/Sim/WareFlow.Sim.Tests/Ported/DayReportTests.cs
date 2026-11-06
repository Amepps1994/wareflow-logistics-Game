using System.Collections.Generic;
using Xunit;
using WareFlow.Sim.UiModel;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Group3Helpers;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests.Ported
{
    /// <summary>tests/dayReport.test.ts: the report on the day that closed at midnight (ui-model/dayReport).</summary>
    public class DayReportTests
    {
        const double MIN = SIM_SECONDS_PER_GAME_MINUTE;

        static GameState SiteWith(string siteId, List<DayRecord> days)
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            s.siteId = siteId;
            s.economy.days = days;
            return s;
        }

        static List<DayRecord> Days(params DayRecord[] r) => new List<DayRecord>(r);

        static Dictionary<DelayCause, double> Delays(params (DelayCause cause, double seconds)[] xs)
        {
            var o = new Dictionary<DelayCause, double>();
            foreach (var (c, v) in xs) o[c] = v;
            return o;
        }

        /// <summary><c>rec(day, over)</c>: a day of $10,000 revenue, $6,000 costs and 40 shipments, all on time.</summary>
        static DayRecord Rec(int day, double? revenue = null, double? costs = null, double? penalties = null, int? late = null, Dictionary<DelayCause, double> delays = null, double? xp = null) => new DayRecord
        {
            day = day,
            revenue = revenue ?? 10000,
            costs = costs ?? 6000,
            penalties = penalties ?? 0,
            shipments = 40,
            late = late ?? 0,
            delays = delays ?? new Dictionary<DelayCause, double>(),
            xp = xp,
        };

        static List<GameState> One(GameState s) => new List<GameState> { s };

        [Fact(DisplayName = "no report before the first midnight")]
        public void NoReportBeforeTheFirstMidnight()
        {
            Assert.Equal(-1, DayReports.LastRecordedDay(One(SiteWith("southfield", Days()))));
            Assert.Null(DayReports.DayReportOf(One(SiteWith("southfield", Days()))));
        }

        [Fact(DisplayName = "the report sums the closed day and compares it with the day before")]
        public void TheReportSumsTheClosedDayAndComparesItWithTheDayBefore()
        {
            var s = SiteWith("southfield", Days(Rec(1, revenue: 8000), Rec(2, revenue: 12000, penalties: 500, late: 2)));
            var r = DayReports.DayReportOf(One(s));
            Assert.Equal(2, r.day);
            Assert.Equal(12000 - 6000 - 500, r.net);
            Assert.Equal(5500 - 2000, r.vsPrevious);
            Assert.Equal(38.0 / 40, r.onTime);
            Assert.Equal(Tone.good, r.tone);
            Assert.True(r.sites.Count == 0, "one site needs no breakdown");
            Assert.True(DayReports.DayReportOf(One(s), 1).vsPrevious == null, "nothing to compare day 1 with");
        }

        [Fact(DisplayName = "a loss or many late shipments change the headline")]
        public void ALossOrManyLateShipmentsChangeTheHeadline()
        {
            Assert.Equal(Tone.bad, DayReports.DayReportOf(One(SiteWith("southfield", Days(Rec(3, costs: 11000))))).tone);
            var late = DayReports.DayReportOf(One(SiteWith("southfield", Days(Rec(3, late: 8)))));
            Assert.Equal(Tone.warn, late.tone);
            Match(late.headline, "8 shipments late");
            Match(DayReports.DayReportOf(One(SiteWith("southfield", Days(Rec(3))))).headline, "every shipment on time");
        }

        [Fact(DisplayName = "the biggest fixable delay is named, with the site it mostly happened at")]
        public void TheBiggestFixableDelayIsNamed()
        {
            var a = SiteWith("southfield", Days(Rec(4, delays: Delays((DelayCause.dock, 30 * MIN), (DelayCause.road, 300 * MIN)))));
            var b = SiteWith("riverside", Days(Rec(4, revenue: 3000, delays: Delays((DelayCause.dock, 90 * MIN), (DelayCause.forklift, 50 * MIN)))));
            var r = DayReports.DayReportOf(new List<GameState> { a, b });
            Assert.True(r.advice?.cause == DelayCause.dock, "road delays are outside the site’s control");
            Match(r.advice?.title ?? "", "2\\.0 h lost, mostly at Riverside Hub");
            Assert.Equal(UpgradeId.extraDock, r.advice?.upgrade);
            Assert.Equal(2, r.sites.Count);
            Assert.Equal("southfield", r.sites[0].siteId);
            Assert.Equal(4000, r.sites[0].net);
            Assert.Equal("riverside", r.sites[1].siteId);
            Assert.Equal(-3000, r.sites[1].net);
            Assert.Equal(1000, r.net);
            Assert.True(DayReports.DayReportOf(One(SiteWith("southfield", Days(Rec(4, delays: Delays((DelayCause.gate, 10 * MIN))))))).advice == null, "small delays need no advice");
        }

        [Fact(DisplayName = "midnight in the simulation produces the report for the day that closed")]
        public void MidnightInTheSimulationProducesTheReportForTheDayThatClosed()
        {
            var h = Create();
            Quiet(h.s);
            h.s.economy.revenueToday = 4200;
            h.s.economy.costsToday = 1800;
            h.s.time = DAY_SIM_SECONDS - (8 * 3600) / 10.0 - 2; // 23:59 on day 1
            h.Run(4);
            var r = DayReports.DayReportOf(One(h.s));
            Assert.Equal(1, r.day);
            Assert.Equal(1, DayReports.LastRecordedDay(One(h.s)));
            Ok(r.revenue >= 4200, "the day’s revenue is in the report");
            Ok(r.costs >= 1800, "the day’s running costs are in the report");
        }

        [Fact(DisplayName = "the report adds up the XP each site’s shipments earned that day; a day saved before it was kept has none")]
        public void TheReportAddsUpTheXpEachSitesShipmentsEarned()
        {
            var r = DayReports.DayReportOf(new List<GameState> { SiteWith("southfield", Days(Rec(3, xp: 2400))), SiteWith("riverside", Days(Rec(3, xp: 600))) });
            Assert.Equal(3000, r.xp);
            Assert.Null(DayReports.DayReportOf(One(SiteWith("southfield", Days(Rec(3))))).xp);
            // the day closes with the XP its shipments earned, and the next starts from none
            var h = Create();
            Quiet(h.s);
            h.s.metrics.xpToday = 1234;
            h.s.time = DAY_SIM_SECONDS - (8 * 3600) / 10.0 - 0.05; // a tick before midnight
            h.Run(0.2);
            // (the jump to midnight lands the order already on the road, which adds its own)
            Ok(h.s.economy.days.Last().xp.Value >= 1234);
            Assert.Equal(0, h.s.metrics.xpToday);
        }

        [Fact(DisplayName = "the day report never advises a dock the building has no room for: it says growing makes room")]
        public void TheDayReportNeverAdvisesADockTheBuildingHasNoRoomFor()
        {
            var unit = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481, unit = true });
            unit.economy.days = Days(Rec(2, delays: Delays((DelayCause.dock, 120 * MIN))));
            var r = DayReports.DayReportOf(One(unit));
            Assert.Equal(DelayCause.dock, r.advice?.cause);
            Match(r.advice.detail, "^This building has no room for another dock: growing it");
            NoMatch(r.advice.detail, "^Add a dock");
        }
    }
}
