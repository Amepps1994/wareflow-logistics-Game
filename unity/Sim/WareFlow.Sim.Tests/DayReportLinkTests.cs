using System.Collections.Generic;
using WareFlow.Sim.Config;
using WareFlow.Sim.Systems;
using WareFlow.Sim.UiModel;
using Xunit;
using static WareFlow.Sim.Config.Balance;
using static WareFlow.Sim.Tests.Ported.Harness;

namespace WareFlow.Sim.Tests
{
    /// <summary>
    /// The way back to the newest day report once its card is closed (DayReports.LastReportLink: the Performance tab's
    /// button and the report key's note), and the report it opens: built again from the day records alone (any day still
    /// on record, none trimmed away), the same each time, with nothing in the game changed by building it.
    /// </summary>
    public class DayReportLinkTests
    {
        static GameState SiteWith(string siteId, params int[] days)
        {
            var s = InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 });
            s.siteId = siteId;
            s.economy.days = new List<DayRecord>();
            foreach (int d in days)
                s.economy.days.Add(new DayRecord { day = d, revenue = 10000, costs = 6000, shipments = 40, delays = new Dictionary<DelayCause, double>() });
            return s;
        }

        [Fact(DisplayName = "before the first midnight there is no report to open, and the note says when the first comes")]
        public void BeforeTheFirstMidnightThereIsNoReportToOpen()
        {
            var s = SiteWith("southfield");
            var link = DayReports.LastReportLink(new List<GameState> { s }, "Y");
            Assert.False(link.enabled);
            Assert.Equal(-1, link.day);
            Assert.Equal("Day report", link.label);
            Assert.Equal($"The first report comes at midnight, when day {s.day} closes.", link.note);
        }

        [Fact(DisplayName = "the link opens the newest day on record at any site, with the key in its note")]
        public void TheLinkOpensTheNewestDayAtAnySite()
        {
            var states = new List<GameState> { SiteWith("southfield", 2, 3), SiteWith("riverside", 3, 4) };
            var link = DayReports.LastReportLink(states, "Y");
            Assert.True(link.enabled);
            Assert.Equal(4, link.day);
            Assert.Equal("Day 4 report", link.label);
            Assert.Equal("How day 4 went: money, shipments and what to fix first (Y).", link.note);
            Assert.Equal(4, DayReports.DayReportOf(states, link.day).day);
            Assert.Equal("How day 4 went: money, shipments and what to fix first.", DayReports.LastReportLink(states).note);
        }

        [Fact(DisplayName = "a card on screen is said to be there, unless it is an older day's")]
        public void ACardOnScreenIsSaidToBeThere()
        {
            var states = new List<GameState> { SiteWith("southfield", 1, 2) };
            Assert.Equal("The day 2 report is open on the left; Y closes it.", DayReports.LastReportLink(states, "Y", 2).note);
            Assert.Equal("The day 2 report is open on the left.", DayReports.LastReportLink(states, null, 2).note);
            Assert.Equal("How day 2 went: money, shipments and what to fix first (Y).", DayReports.LastReportLink(states, "Y", 1).note);
        }

        [Fact(DisplayName = "any day still on record is built again, the same each time; a day trimmed away is not")]
        public void AnyDayStillOnRecordIsBuiltAgain()
        {
            // the economy keeps a site's last 14 days (EconomySystem): days 5 to 18 here
            var days = new int[14];
            for (int i = 0; i < days.Length; i++) days[i] = 5 + i;
            var states = new List<GameState> { SiteWith("southfield", days) };
            Assert.Null(DayReports.DayReportOf(states, 4));
            string first = Fixture.ToJson(DayReports.DayReportOf(states, 5)).ToString();
            Assert.Equal(first, Fixture.ToJson(DayReports.DayReportOf(states, 5)).ToString());
            Assert.Equal(18, DayReports.LastReportLink(states).day);
            Assert.Equal(14, states[0].economy.days.Count);
        }

        [Fact(DisplayName = "an older day's card opened again leaves out today's off-peak terms, and a services line the full log may have cut short")]
        public void AnOlderDaysCardLeavesOutWhatTodaysStateCannotTell()
        {
            var s = SiteWith("southfield", 3, 4);
            var states = new List<GameState> { s };
            Contract deal = null;
            foreach (var c in s.contracts.active.ValuesInPlace)
                if (deal == null && c.status == ContractStatus.active && c.terms.inPerDay > 0) deal = c;
            Assert.NotNull(deal);
            // off-peak deliveries agreed now: the newest day's card names them, an older day's does not (no record of then)
            deal.terms.offPeak = true;
            Assert.Contains(DayReports.YourChoices(states, 4), x => x.StartsWith("Off-peak deliveries"));
            Assert.DoesNotContain(DayReports.YourChoices(states, 3, false), x => x.StartsWith("Off-peak deliveries"));
            deal.terms.offPeak = null;
            // a full maintenance log of day 3 only: services that day may have dropped out of it before the first kept
            double at = WeatherSystem.DayStartTime(3) + 600;
            for (int i = 0; i < SERVICE.logSize; i++)
                s.maintenance.log.Add(new MaintenanceEntry { at = at + i, forkliftId = "FL-01", kind = MaintenanceKind.serviced, cost = 100 });
            Assert.Contains(DayReports.YourChoices(states, 3), x => x.StartsWith("Services"));
            Assert.DoesNotContain(DayReports.YourChoices(states, 3, false), x => x.StartsWith("Services"));
            // the newest day's card opened again the next day, once that day's own entries push the full log on: cut short too
            s.maintenance.log.RemoveAt(0);
            s.maintenance.log.Add(new MaintenanceEntry { at = WeatherSystem.DayStartTime(4) + 600, forkliftId = "FL-02", kind = MaintenanceKind.serviced, cost = 100 });
            Assert.DoesNotContain(DayReports.YourChoices(states, 3, true, true), x => x.StartsWith("Services"));
            // (the original's reading, which the recordings compare, keeps it)
            Assert.Contains(DayReports.YourChoices(states, 3), x => x.StartsWith("Services"));
        }

        [Fact(DisplayName = "the first midnight in the simulation gives the link its day, and building the report again changes nothing")]
        public void TheFirstMidnightGivesTheLinkItsDay()
        {
            var h = Create();
            Quiet(h.s);
            var states = new List<GameState> { h.s };
            Assert.False(DayReports.LastReportLink(states).enabled);
            h.s.time = DAY_SIM_SECONDS - (8 * 3600) / 10.0 - 2; // 23:59 on day 1
            h.Run(4);
            var link = DayReports.LastReportLink(states, "Y");
            Assert.True(link.enabled);
            Assert.Equal(1, link.day);
            string before = Fingerprint(h.s);
            for (int k = 0; k < 3; k++)
            {
                Assert.NotNull(DayReports.DayReportOf(states, link.day));
                DayReports.YourChoices(states, link.day);
                DayReports.AfterAction(states, new List<DecisionNote>(), 1, link.day);
            }
            Assert.Equal(before, Fingerprint(h.s));
        }
    }
}
