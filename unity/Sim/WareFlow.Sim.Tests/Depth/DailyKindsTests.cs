using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using WareFlow.Sim.Config;
using Xunit;
using static WareFlow.Sim.Config.Daily;

namespace WareFlow.Sim.Tests.Depth
{
    /// <summary>
    /// More kinds of daily target (the proposal's deeper-management item 16): a clean day and a takings day join the
    /// rotation after the first three kinds, so days 1 to 3 ask what they always did.
    /// </summary>
    public class DailyKindsTests
    {
        static List<GameState> Company() => new List<GameState> { InitialState.CreateInitialState(new NewGameOptions { tutorial = false, seed = 20481 }) };

        [Fact(DisplayName = "days 1 to 3 ask what they always did; days 4 and 5 a clean day and a takings day; then round again")]
        public void TheRotation()
        {
            Assert.Equal(DailyKind.shipments, DailyKindOf(1));
            Assert.Equal(DailyKind.punctual, DailyKindOf(2));
            Assert.Equal(DailyKind.profit, DailyKindOf(3));
            Assert.Equal(DailyKind.clean, DailyKindOf(4));
            Assert.Equal(DailyKind.revenue, DailyKindOf(5));
            Assert.Equal(DailyKind.shipments, DailyKindOf(6));
            Assert.Equal("Clean day", DAILY_KIND_NAME[DailyKind.clean]);
            Assert.Equal("Takings day", DAILY_KIND_NAME[DailyKind.revenue]);
        }

        [Fact(DisplayName = "a clean day asks a punctual day's shipments with penalties at most 3% of the revenue")]
        public void ACleanDay()
        {
            var states = Company();
            var t = MakeDailyTarget(states, 4, 24, 0, 0);
            Assert.Equal(DailyKind.clean, t.kind);
            Assert.Equal(DAILY.cleanShare, t.penaltyShare);
            var punctual = MakeDailyTarget(states, 2, 24, 0, 0);
            Assert.Equal(punctual.shipments, t.shipments);
            Assert.True(DailyMet(t, new DailyProgressInfo { shipments = t.shipments, revenue = 20000, penalties = 600 }));
            Assert.False(DailyMet(t, new DailyProgressInfo { shipments = t.shipments, revenue = 20000, penalties = 601 }));
            Assert.False(DailyMet(t, new DailyProgressInfo { shipments = t.shipments - 1, revenue = 20000, penalties = 0 }));
            Assert.True(t.reward > MakeDailyTarget(states, 1, 24, 0, 0).reward);
        }

        [Fact(DisplayName = "a takings day asks revenue of 90% of what the clients pay in a day, in steps of $250")]
        public void ATakingsDay()
        {
            var states = Company();
            var t = MakeDailyTarget(states, 5, 24, 0, 0);
            Assert.Equal(DailyKind.revenue, t.kind);
            double want = Math.Max(500, JsMath.Round(BookedValue(states) * DAILY.revenueShare / 250) * 250);
            Assert.Equal(want, t.revenue);
            Assert.True(DailyMet(t, new DailyProgressInfo { revenue = want }));
            Assert.False(DailyMet(t, new DailyProgressInfo { revenue = want - 1 }));
            // set with half the day left, half the takings
            var half = MakeDailyTarget(states, 5, 12, 0, 0);
            Assert.InRange(half.revenue.Value, want / 2 - 250, want / 2 + 250);
        }

        [Fact(DisplayName = "the new targets read back from a save, and one missing its figure is set afresh")]
        public void ReadBack()
        {
            var states = Company();
            foreach (var day in new[] { 4, 5 })
            {
                var t = MakeDailyTarget(states, day, 24, 2, 3);
                var back = ReadDaily(t);
                Assert.Equal(t.kind, back.kind);
                Assert.Equal(t.revenue, back.revenue);
                Assert.Equal(t.penaltyShare, back.penaltyShare);
                Assert.Equal(t.shipments, back.shipments);
            }
            var j = JObject.FromObject(MakeDailyTarget(states, 5, 24, 0, 0), Newtonsoft.Json.JsonSerializer.Create(Json.Settings));
            j.Remove("revenue");
            Assert.Null(ReadDaily(j));
            var k = JObject.FromObject(MakeDailyTarget(states, 4, 24, 0, 0), Newtonsoft.Json.JsonSerializer.Create(Json.Settings));
            k.Remove("penaltyShare");
            Assert.Null(ReadDaily(k));
        }

        [Fact(DisplayName = "the network judges a clean day and a takings day at midnight and says why")]
        public void TheNetworkJudgesThem()
        {
            var n = new Network(Company());
            var s = n.Active.state;
            s.tutorial.active = false;
            // a clean day met: day 4 closed with enough shipments and penalties of 2% of revenue
            n.progress.daily = MakeDailyTarget(n.States, 4, 24, 0, 0);
            var t = n.progress.daily;
            s.economy.days.Add(new DayRecord { day = 4, shipments = t.shipments, late = 3, revenue = 30000, penalties = 600, costs = 10000 });
            s.day = 5;
            n.CheckDaily();
            Assert.Equal("Day 4 target met", s.notifications[0].title);
            Assert.Contains("penalties 2% of revenue", s.notifications[0].body);
            Assert.Contains("Today: takings day.", s.notifications[0].body);
            // a takings day missed
            var r = n.progress.daily;
            Assert.Equal(DailyKind.revenue, r.kind);
            s.economy.days.Add(new DayRecord { day = 5, shipments = 40, revenue = (r.revenue ?? 0) - 1000 });
            s.day = 6;
            n.CheckDaily();
            Assert.Equal("Day 5 target missed", s.notifications[0].title);
            Assert.Contains("of revenue of the", s.notifications[0].body);
            Assert.Contains("The 1-day streak starts again.", s.notifications[0].body);
        }
    }
}
